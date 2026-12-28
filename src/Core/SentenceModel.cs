using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.ML.OnnxRuntime;

namespace Proofreader.Core;

/// <summary>
/// 離線語言模型：看整句文意判斷哪個字不合理。模型是獨立檔案 zh-model.onnx，沒有這個檔案時程式照常運作。
/// 為了少占硬碟，模型檔以 Brotli 壓縮存放，使用時才在記憶體裡解開（tools/Cli 的 pack 指令產生）。
/// 每句先整句看一遍，挑出可疑的字，再把可疑的字遮住重看一次，連同詞庫引擎的意見一起評分。
/// 模型另有一個分支專門標出重複、顛倒、漏字的位置；改好後會再看一次，確定變通順才提示。
/// </summary>
public sealed partial class SentenceModel : IDisposable
{
    public const string FileName = "zh-model.onnx";
    const long FileSize = 76630563;
    /// <summary>解開後的大小。</summary>
    const int ModelSize = 133523920;
    const string FileHash = "d315997ed146d1254d86fd586d8a3f9eb43aa727b12275afe06d29ef79234917";
    /// <summary>分數超過這個值才提示；在開發資料上選定。</summary>
    const double Threshold = -0.6;
    /// <summary>
    /// 只看一句時，分數在 UnsureLow 到 UnsureHigh 之間算沒把握，再連前後各 Around 個字看一次，以第二次的分數為準。
    /// 全部的字都看前後文，效果差不多，時間卻要 2.5 倍。
    /// </summary>
    const double UnsureLow = -4, UnsureHigh = 0;
    const int Around = 40;
    /// <summary>最常混用、模型判斷又可靠的字，門檻放寬多少。</summary>
    static readonly Dictionary<string, double> Easier = new() { ["在再"] = 1.7, ["再在"] = 1.7, ["做作"] = 0.8, ["作做"] = 0.8 };
    /// <summary>第一遍看時，替代字比原字差超過這個值就不必再看第二遍。</summary>
    const float Suspicious = -5;
    const int MaxSentence = 120, Batch = 8, CacheLimit = 5000;
    static readonly TimeSpan IdleLimit = TimeSpan.FromMinutes(3);

    /// <summary>評分權重（邏輯迴歸，用 SIGHAN 2013／2014 與植入錯字的文章調整；程式在 tools/train）。</summary>
    static readonly double[] Weights = [0.1937741000582914, -0.30240986538805076, 1.1022063098146633, 0.33414180816826394, -0.028833591469693956, 0.3030814639012184, -1.340149525344688, -0.6781819464971885];
    const double Bias = -2.1820939357990525;

    // 詞庫引擎分不出來、所以平常當成同義的字；模型看得懂前後文，可以多檢查這幾組
    static readonly string[] ExtraPairs = ["的得地", "那哪", "份分", "象像", "作做", "帶戴", "須需"];

    static readonly Lazy<(Dictionary<char, int> Ids, int Unknown, int Start, int End, int Mask)> Vocab = new(() =>
    {
        using var reader = new StreamReader(Resources.Open("zh_model_vocab.txt"), Encoding.UTF8);
        var ids = new Dictionary<char, int>();
        var special = new Dictionary<string, int>();
        for (int i = 0; reader.ReadLine() is { } w; i++)
            if (w.Length == 1) ids[w[0]] = i; else special[w] = i;
        return (ids, special["[UNK]"], special["[CLS]"], special["[SEP]"], special["[MASK]"]);
    });
    /// <summary>形近字：用字型圖像比對，每個字各取最像的 10 個，再補成雙向（tools/train/shape.py 產生）。</summary>
    static readonly Lazy<Dictionary<char, string>> Similar = new(() =>
    {
        using var reader = new StreamReader(Resources.Open("zh_similar.tsv"), Encoding.UTF8);
        var result = new Dictionary<char, string>();
        while (reader.ReadLine() is { } line) if (line.Length > 2) result[line[0]] = line[2..];
        // 清單只有單向：「北」像「元」時，看到「元」也要想到「北」
        foreach (var (c, alike) in result.ToArray())
            foreach (char x in alike) if (!(result.GetValueOrDefault(x) ?? "").Contains(c)) result[x] = result.GetValueOrDefault(x) + c;
        return result;
    });
    // 模型會改錯的正確用詞，當成個人字典處理
    static readonly string[] KnownWords = ["起算", "管控", "無家者", "查復", "留停", "教部", "酌參", "伴同", "主成分", "廈大"];

    static readonly Lazy<Dictionary<char, (char Char, float Penalty)[]>> Confusable = new(() =>
    {
        var result = new Dictionary<char, (char, float)[]>();
        foreach (char c in Vocab.Value.Ids.Keys.Where(CharUtil.IsCjk))
        {
            var found = Lexicon.Shared.Confusable(c).ToDictionary(x => x.Char, x => (float)x.Penalty);
            foreach (var g in ExtraPairs) if (g.Contains(c)) foreach (char x in g) if (x != c) found.TryAdd(x, 0);
            if (Similar.Value.TryGetValue(c, out var alike)) foreach (char x in alike) found.TryAdd(x, 2.5f);
            var usable = found.Where(x => Vocab.Value.Ids.ContainsKey(x.Key)).Select(x => (x.Key, x.Value)).ToArray();
            if (usable.Length > 0) result[c] = usable;
        }
        return result;
    });

    enum SlipKind { Repeat = 1, Swap = 2, Missing = 3 }

    /// <summary>重複、字序顛倒或漏字。漏字的 Length 為 0，Fix 是要補的字；Others 是其他可能補的字。</summary>
    sealed record Slip(SlipKind Kind, int Start, int Length, string Fix, string Others = "");

    /// <summary>第一遍的可疑程度低於這個值就不必再看。</summary>
    const double MissingGate = 0.2;
    /// <summary>漏字：便宜線索的分數低於 MissingLook 就不細看；細看後的分數超過 MissingThreshold 才提示。</summary>
    const double MissingLook = -1, MissingThreshold = 0.73;
    /// <summary>重複與顛倒的提示門檻；在開發資料（2000 句正確文章）上每類約誤報 6 到 10 句。</summary>
    const double RepeatThreshold = 1.0, SwapThreshold = 0.4, SwapLook = -3.5, SwapClose = -2;

    readonly string _path;
    readonly object _lock = new();
    readonly Dictionary<string, (List<(int At, char Fix)> Typos, List<Slip> Slips)> _cache = [];
    readonly Timer _idle;
    InferenceSession? _session;

    SentenceModel(string path)
    {
        _path = path;
        _idle = new Timer(_ => { lock (_lock) { _session?.Dispose(); _session = null; } }); // 沒在用就把記憶體還給電腦
    }

    /// <summary>找不到模型檔時回傳 null 且沒有錯誤；檔案有問題或電腦缺少元件時，error 會說明原因。</summary>
    /// <param name="guard">
    /// 記號檔。推論元件若和這台電腦的處理器不相容，會讓整個程式直接結束、無法攔截；
    /// 所以試跑前先留下記號、成功才刪掉，下次啟動看到記號就不再使用模型。
    /// </param>
    public static SentenceModel? TryLoad(string path, out string? error, string? guard = null)
    {
        error = null;
        if (!File.Exists(path)) return null;
        try
        {
            if (new FileInfo(path).Length != FileSize || !HashMatches(path))
            {
                error = $"語言模型檔 {FileName} 不完整或版本不符，請重新下載。目前先用一般檢查。";
                return null;
            }
            if (guard is not null && File.Exists(guard))
            {
                error = "上次啟動語言模型時程式意外結束，這次先用一般檢查。想再試一次，請在「設定」按「儲存」，再重新開啟程式。";
                return null;
            }
            if (guard is not null) { Directory.CreateDirectory(Path.GetDirectoryName(guard)!); File.WriteAllText(guard, ""); }
            var model = new SentenceModel(path);
            model.Review("請在確認一次。", [], []);
            if (guard is not null) File.Delete(guard);
            return model;
        }
        catch (Exception e) when (e is TypeInitializationException or DllNotFoundException or OnnxRuntimeException or IOException or UnauthorizedAccessException or BadImageFormatException or EntryPointNotFoundException or InvalidDataException or InvalidOperationException or OutOfMemoryException)
        {
            error = (e.InnerException ?? e) is DllNotFoundException
                ? "語言模型無法啟動，這台電腦可能缺少「Microsoft Visual C++ 可轉散發套件（x64）」。目前先用一般檢查。"
                : "語言模型無法啟動，目前先用一般檢查。（" + (e.InnerException ?? e).Message + "）";
            return null;
        }
    }

    static bool HashMatches(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(file)) == FileHash;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] // 離開後暫存才能立刻回收
    InferenceSession Open(SessionOptions options)
    {
        var model = GC.AllocateUninitializedArray<byte>(ModelSize);
        using (var file = new BrotliStream(File.OpenRead(_path), CompressionMode.Decompress)) file.ReadExactly(model);
        return new InferenceSession(model, options);
    }

    InferenceSession Session()
    {
        if (_session is null)
        {
            Environment.SetEnvironmentVariable("ORT_DISABLE_TELEMETRY", "1");
            OrtEnv.Instance().DisableTelemetryEvents(); // 不留任何使用紀錄
            using var options = new SessionOptions { IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) };
            options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0"); // 等待時不要空轉吃 CPU
            _session = Open(options);
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true); // 解壓縮用的暫存約 130 MB，載入後立刻還給電腦
        }
        _idle.Change(IdleLimit, Timeout.InfiniteTimeSpan);
        return _session;
    }

    /// <summary>
    /// 重新判斷中文錯字。<paramref name="typos"/> 是詞庫引擎找到的錯字，模型可能同意、否決或另外補上。
    /// 誤用詞表（Priority 20）是人工整理的，一律保留。
    /// </summary>
    public List<Issue> Review(string text, IReadOnlyList<Issue> typos, IReadOnlyCollection<string> userWords, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var opinions = new Dictionary<int, char>();
        foreach (var i in typos.OrderBy(i => i.Priority))
            if (i.Best is { } best && best.Length == i.Length)
                for (int k = 0; k < i.Length; k++) if (best[k] != text[i.Start + k]) opinions[i.Start + k] = best[k];

        var fixes = new Dictionary<int, char>();
        var slips = new List<Slip>();
        foreach (var (start, length) in Sentences(text))
        {
            cancel.ThrowIfCancellationRequested();
            var (found, other) = Judge(text.Substring(start, length), start, opinions, Nearby(text, start, -1), Nearby(text, start + length, 1));
            foreach (var (at, fix) in found) fixes[start + at] = fix;
            slips.AddRange(other.Select(x => x with { Start = start + x.Start }));
            progress?.Report((start + length) / (double)text.Length);
        }
        foreach (string w in userWords.Concat(KnownWords).Where(w => w.Length > 0))
            for (int at = text.IndexOf(w, StringComparison.Ordinal); at >= 0; at = text.IndexOf(w, at + 1, StringComparison.Ordinal))
            {
                for (int k = 0; k < w.Length; k++) fixes.Remove(at + k);
                slips.RemoveAll(x => x.Start < at + w.Length && x.Start + x.Length > at && (x.Length > 0 || x.Start > at));
            }

        var result = new List<Issue>();
        foreach (var i in typos.OrderByDescending(i => i.Priority))
        {
            var changed = Enumerable.Range(i.Start, i.Length).Where(k => i.Best is { } b && b.Length == i.Length && b[k - i.Start] != text[k]).ToList();
            if (i.Priority <= 10 && !(changed.Count > 0 && changed.All(k => fixes.TryGetValue(k, out char c) && c == i.Best![k - i.Start]))) continue;
            result.Add(i);
            for (int k = i.Start; k < i.End; k++) fixes.Remove(k);
        }
        var corrected = text.ToCharArray();
        foreach (var (at, c) in fixes) corrected[at] = c;
        foreach (var (start, length) in fixes.Keys.Select(at => Lexicon.Shared.WordAround(corrected, at)).Distinct())
        {
            string original = text.Substring(start, length), better = new(corrected, start, length);
            var at = Enumerable.Range(0, length).Where(k => original[k] != better[k]).ToList();
            result.Add(new Issue(start, length, original, [better], "中文錯字",
                $"依整句文意，「{string.Concat(at.Select(k => original[k]))}」可能是「{string.Concat(at.Select(k => better[k]))}」的誤寫", IssueKind.Typo, 10));
        }
        // 誤用詞表已經指出的地方不重複提示
        result.AddRange(slips.Select(x => Describe(text, x)).Where(i => !result.Any(o => o.Priority > i.Priority && o.Overlaps(i))));
        return result;
    }

    /// <summary>把找到的位置擴大成完整的詞，建議才看得懂，例如「確一認」顯示成「一認下」→「認一下」。</summary>
    static Issue Describe(string text, Slip x)
    {
        string old = text.Substring(x.Start, x.Length);
        if (x.Kind == SlipKind.Repeat)
            return new Issue(x.Start, x.Length, old, [x.Fix], "中文錯字", $"「{x.Fix}」重複了", IssueKind.Typo, SlipPriority);

        // 在改好的文字裡斷詞，涵蓋改到的字所在的詞
        var better = string.Concat(text.AsSpan(0, x.Start), x.Fix, text.AsSpan(x.Start + x.Length)).ToCharArray();
        int from = x.Start, to = x.Start + x.Fix.Length;
        for (int at = x.Start; at < x.Start + x.Fix.Length; at++)
        {
            var (s, n) = Lexicon.Shared.WordAround(better, at);
            (from, to) = (Math.Min(from, s), Math.Max(to, s + n));
        }
        // 漏字至少要帶一個前後的字，否則沒有原文可以標示
        if (x.Kind == SlipKind.Missing && to - from == 1)
            if (from > 0 && CharUtil.IsCjk(better[from - 1])) from--; else if (to < better.Length) to++; else from--;
        int length = to - from - x.Fix.Length + x.Length;
        string original = text.Substring(from, length), fix = new(better, from, to - from);
        var fixes = x.Others.Select(c => fix[..(x.Start - from)] + c + fix[(x.Start - from + 1)..]).Prepend(fix).ToArray();
        return new Issue(from, length, original, fixes, "中文錯字",
            x.Kind == SlipKind.Swap ? $"「{old}」的順序可能顛倒了" : $"可能漏了「{x.Fix}」字", IssueKind.Typo, SlipPriority);
    }

    const int SlipPriority = 12;

    /// <summary>切成句子；太長的在逗號處再切開。</summary>
    internal static IEnumerable<(int Start, int Length)> Sentences(string text)
    {
        for (int start = 0; start < text.Length;)
        {
            int end = start, comma = -1;
            while (end < text.Length && end - start < MaxSentence)
            {
                char c = text[end++];
                if (c is '。' or '！' or '？' or '\r' or '\n' or '\v' or '\a' or '\f') { comma = -1; break; }
                if (c is '，' or '；' or '、' or '：') comma = end;
            }
            if (end < text.Length && end - start == MaxSentence && comma > start) end = comma;
            int from = start, to = end;
            while (from < to && (char.IsWhiteSpace(text[from]) || char.IsControl(text[from]))) from++;
            while (to > from && (char.IsWhiteSpace(text[to - 1]) || char.IsControl(text[to - 1]))) to--;
            if (to - from >= 2) yield return (from, to - from);
            start = end;
        }
    }

    (List<(int At, char Fix)> Typos, List<Slip> Slips) Judge(string s, int offset, Dictionary<int, char> opinions, string left = "", string right = "")
    {
        var (ids, _, _, _, mask) = Vocab.Value;
        var suspects = Enumerable.Range(0, s.Length).Where(j => ids.ContainsKey(s[j]) && Confusable.Value.ContainsKey(s[j])).ToList();
        string key = left + "\0" + s + "\0" + right + "\0" + string.Concat(Enumerable.Range(0, s.Length).Select(j => opinions.TryGetValue(offset + j, out char c) ? $"{j}{c}" : ""));
        lock (_lock)
        {
            if (_cache.TryGetValue(key, out var known)) return known;
            var tokens = Encode(s);

            // 第一遍：整句照原樣看，找出「換個字會更合理」的位置
            var (seen, signs) = Look(tokens, Enumerable.Range(1, s.Length).ToArray());
            int size = seen.Length / s.Length;
            var second = new List<(int At, int Row)>();
            foreach (int j in suspects)
            {
                int row = j * size;
                float best = Confusable.Value[s[j]].Max(c => seen[row + ids[c.Char]] - c.Penalty);
                if (best - seen[row + ids[s[j]]] > Suspicious || opinions.ContainsKey(offset + j)) second.Add((j, row));
            }

            // 第二遍：遮住可疑的字，只憑前後文猜
            var result = new List<(int At, char Fix)>();
            var unsure = new List<int>();
            foreach (var part in second.Chunk(Batch))
            {
                var guess = Guess(tokens, part.Select(p => p.At + 1));
                for (int r = 0; r < part.Length; r++)
                {
                    var (fix, score) = Pick(s[part[r].At], opinions.GetValueOrDefault(offset + part[r].At), seen.AsSpan(part[r].Row, size), guess.AsSpan(r * size, size));
                    if (score > UnsureLow && score < UnsureHigh && left.Length + right.Length > 0) unsure.Add(part[r].At);
                    else if (score > Threshold) result.Add((part[r].At, fix));
                }
            }

            // 第三遍：猜得到但沒把握的字，連前後句一起再看一次
            if (unsure.Count > 0)
            {
                var wide = Encode(left + s + right);
                int[] at = unsure.Select(j => left.Length + j + 1).ToArray();
                var seenWide = Run([wide], at);
                foreach (var part in Enumerable.Range(0, at.Length).Chunk(Batch))
                {
                    var guess = Guess(wide, part.Select(k => at[k]));
                    for (int r = 0; r < part.Length; r++)
                    {
                        int j = unsure[part[r]];
                        var (fix, score) = Pick(s[j], opinions.GetValueOrDefault(offset + j), seenWide.AsSpan(part[r] * size, size), guess.AsSpan(r * size, size));
                        if (score > Threshold) result.Add((j, fix));
                    }
                }
            }
            foreach (var (at, word) in FindWrongWords(s, seen))
            {
                result.RemoveAll(x => x.At == at || x.At == at + 1);
                result.Add((at, word[0]));
                result.Add((at + 1, word[1]));
            }
            if (_cache.Count >= CacheLimit) _cache.Clear();
            return _cache[key] = (result, FindSlips(s, seen, signs));
        }
    }

    /// <summary>每一列遮住一個位置，傳回模型對那個位置的猜測（一列接一列）。</summary>
    float[] Guess(int[] tokens, IEnumerable<int> positions)
    {
        var at = positions.ToArray();
        var masked = at.Select(p => { var t = (int[])tokens.Clone(); t[p] = Vocab.Value.Mask; return t; }).ToArray();
        return Run(masked, at.Select((p, r) => r * tokens.Length + p).ToArray());
    }

    /// <summary>選出最可能的字，並算出有多大把握；seen 是照原樣看、guess 是遮住後猜的結果。</summary>
    static (char Fix, double Score) Pick(char c, char opinion, ReadOnlySpan<float> seen, ReadOnlySpan<float> guess)
    {
        var ids = Vocab.Value.Ids;
        IEnumerable<(char Char, float Penalty)> options = Confusable.Value[c];
        if (opinion != 0 && ids.ContainsKey(opinion) && !options.Any(o => o.Char == opinion)) options = options.Append((opinion, 2.5f));
        (char Char, float Penalty) pick = default;
        double alternative = double.NegativeInfinity;
        foreach (var o in options) if (guess[ids[o.Char]] - o.Penalty is var v && v > alternative) (pick, alternative) = (o, v);
        double original = guess[ids[c]];
        float top = guess[0];
        foreach (float v in guess) top = Math.Max(top, v);
        double[] x =
        [
            seen[ids[pick.Char]] - pick.Penalty - seen[ids[c]], alternative - original, Math.Min(alternative, 0), top - alternative,
            pick.Penalty, opinion == pick.Char ? 1 : 0, opinion != 0 && opinion != pick.Char ? 1 : 0, Math.Max(original, -15)
        ];
        return (pick.Char, Bias + x.Zip(Weights, (a, b) => a * b).Sum() + Easier.GetValueOrDefault($"{c}{pick.Char}"));
    }

    /// <summary>句子前面（step 為 -1）或後面最近的文字，去掉空白與換行，最多 Around 個字。</summary>
    internal static string Nearby(string text, int at, int step)
    {
        var found = new List<char>(Around);
        for (int i = step < 0 ? at - 1 : at; i >= 0 && i < text.Length && found.Count < Around; i += step)
            if (!char.IsWhiteSpace(text[i]) && !char.IsControl(text[i])) found.Add(text[i]);
        if (step < 0) found.Reverse();
        return string.Concat(found);
    }

    static int[] Encode(string s, int blank = -1)
    {
        var (ids, unknown, first, last, mask) = Vocab.Value;
        var tokens = new int[s.Length + 2];
        tokens[0] = first; tokens[^1] = last;
        for (int j = 0; j < s.Length; j++) tokens[j + 1] = j == blank ? mask : ids.GetValueOrDefault(char.ToLowerInvariant(s[j]), unknown);
        return tokens;
    }

    /// <summary>
    /// 輸入法選錯詞，兩個字一起錯（「教義」應為「交易」）：把整個詞遮住，看同音詞是不是合理得多。
    /// 一次只改一個字時，另一個錯字還在，所以逐字檢查找不到。權重由 tools/train/wfit.py 算出。
    /// </summary>
    List<(int At, string Word)> FindWrongWords(string s, float[] seen)
    {
        var tokens = Encode(s);
        int size = seen.Length / s.Length;
        var ids = Vocab.Value.Ids;
        double Seen(int at, char c) => ids.TryGetValue(c, out int id) ? Math.Max(seen[at * size + id] - seen[at * size + tokens[at + 1]], -16) : -16;

        var look = new List<(int At, IReadOnlyList<string> Words)>();
        for (int i = 0; i + 1 < s.Length; i++)
            if (Lexicon.Shared.SameSound(s.Substring(i, 2)) is { Count: > 0 } words && words.Max(w => Seen(i, w[0]) + Seen(i + 1, w[1])) > WrongWordLook) look.Add((i, words));

        var scored = new List<(double Score, int At, string Word)>();
        foreach (var part in look.Chunk(Batch))
        {
            var guess = ProbeAll(part.Select(p => (s, new[] { p.At, p.At + 1 })).ToArray()).Guess;
            for (int r = 0; r < part.Length; r++)
            {
                var (at, words) = part[r];
                int g = r * 2 * size;
                double Fit(string w) => ids.TryGetValue(w[0], out int a) && ids.TryGetValue(w[1], out int b) ? guess[g + a] + guess[g + size + b] : -99;
                string best = words.MaxBy(Fit)!;
                double sure = Fit(best), more = sure - guess[g + tokens[at + 1]] - guess[g + size + tokens[at + 2]];
                if (more < -1) continue;
                double first = Math.Clamp(seen[at * size + ids[best[0]]] - seen[at * size + tokens[at + 1]], -15, 15), second = Math.Clamp(seen[(at + 1) * size + ids[best[1]]] - seen[(at + 1) * size + tokens[at + 2]], -15, 15);
                double score = 2.2254 + 0.0683 * (first + second) + 0.0072 * Math.Max(-20, sure) + 0.1869 * Math.Clamp(more, -15, 25);
                if (score > WrongWordThreshold) scored.Add((score, at, best));
            }
        }
        var result = new List<(int At, string Word)>();
        foreach (var (_, at, word) in scored.OrderByDescending(x => x.Score)) if (!result.Any(o => Math.Abs(o.At - at) < 2)) result.Add((at, word));
        return result;
    }

    const double WrongWordLook = -22, WrongWordThreshold = 1.6;

    /// <param name="signs">每個字四個數字：正常、重複、和下一個字顛倒、前面漏字的機率。</param>
    List<Slip> FindSlips(string s, float[] seen, float[] signs)
    {
        double Sign(int at, SlipKind kind) => signs[(at + 1) * 4 + (int)kind];
        double Mean(int at, int n) => Enumerable.Range(at, n).Average(k => Sign(k, SlipKind.Repeat));
        bool AllCjk(int at, int n) { for (int k = at; k < at + n; k++) if (!CharUtil.IsCjk(s[k])) return false; return true; }

        var scored = new List<(double Score, Slip Slip)>();
        var repeated = new bool[s.Length];
        for (int n = Math.Min(MaxRepeat, s.Length / 2); n > 0; n--)
            for (int i = 0; i + 2 * n <= s.Length; i++)
                if (string.CompareOrdinal(s, i, s, i + n, n) == 0 && AllCjk(i, n) && !repeated.AsSpan(i, 2 * n).Contains(true) && !IsNatural(s, i, n))
                {
                    repeated.AsSpan(i, 2 * n).Fill(true);
                    if (CheckRepeat(s, i, n, Math.Max(Mean(i, n), Mean(i + n, n))) is { } repeat) scored.Add(repeat);
                }
        for (int i = 0; i + 1 < s.Length; i++)
            if (s[i] != s[i + 1] && AllCjk(i, 2) && CheckSwap(s, i, seen, Sign(i, SlipKind.Swap)) is { } swap) scored.Add(swap);
        // 句首不判斷：文字常在詞的中間換行，看起來就像前面少了字
        foreach (var part in Enumerable.Range(1, Math.Max(0, s.Length - 1)).Where(i => Sign(i, SlipKind.Missing) > MissingGate).Chunk(Batch))
            foreach (var guess in Guess(s, part))
                if (guess.Letters != "" && CheckMissing(s, guess, Sign(guess.At, SlipKind.Missing)) is { } missing) scored.Add(missing);

        // 同一個地方只留最確定的一種說法
        var result = new List<Slip>();
        foreach (var (_, x) in scored.OrderByDescending(f => f.Score))
            if (!result.Any(o => x.Start <= o.Start + o.Length && o.Start <= x.Start + x.Length)) result.Add(x);
        return result;
    }

    /// <summary>
    /// 判斷 at 開始的 n 個字重複一次是不是多打的。每一處重複都細看：
    /// 遮住其中一份，看原文會不會期待這裡是同樣的字；再看刪掉一份之後左右鄰字是不是變得更合理。
    /// 權重由 tools/train/rsfit2.py 算出。
    /// </summary>
    (double Score, Slip Slip)? CheckRepeat(string s, int at, int n, double sign)
    {
        string part = s.Substring(at, n);
        var x = new Slip(SlipKind.Repeat, at, 2 * n, part);
        string better = Apply(s, x);
        var (gain, _) = Segmentation(s, better, x);
        int[] near = new[] { at - 1, at + 2 * n }.Where(k => k >= 0 && k < s.Length).ToArray();
        var second = Enumerable.Range(at + n, n).ToArray();
        var first = Enumerable.Range(at, n).ToArray();
        var (old, tops, _) = Probe([.. near.Select(k => (s, new[] { k })), (s, second)]);
        var (now, _, left) = Probe([.. near.Select(k => (better, new[] { k < at ? k : k - n })), (better, first), (better, [])]);
        int m = near.Length;
        double copy = old.Skip(m).Average(), expected = tops.Skip(m).Average() - copy, single = now.Skip(m).Average();
        double word = Lexicon.Shared.TryCost(part + part, out double cost) ? cost / 10 : 2;
        double score = -11.8862 + 0.3533 * Logit(sign) + 0.3762 * Math.Clamp(gain, -2, 4) - 1.7082 * Leftover(left[^1], at, n) - (n == 1 ? 1.6421 : 0) + 7.6224 * word
            + 0.4793 * Math.Clamp(now.Take(m).Sum() - old.Take(m).Sum(), -10, 20)
            + 0.1075 * Math.Max(-12, now.Take(m).DefaultIfEmpty(-3).Min()) - 0.1577 * Math.Max(-15, old.Take(m).DefaultIfEmpty(-3).Min())
            - 0.3229 * Math.Max(-15, copy) + 0.2469 * Math.Min(15, expected) + 0.1386 * Math.Max(-15, single) - RepeatThreshold;
        return score > 0 ? (score, x) : null;
    }

    /// <summary>判斷 at 和下一個字是否顛倒：先用便宜的線索篩，再比較對調前後這兩個字和左右鄰字的合理程度。</summary>
    (double Score, Slip Slip)? CheckSwap(string s, int at, float[] seen, double sign)
    {
        var x = new Slip(SlipKind.Swap, at, 2, $"{s[at + 1]}{s[at]}");
        string better = Apply(s, x);
        var tokens = Encode(s);
        int size = seen.Length / s.Length, a = tokens[at + 1], b = tokens[at + 2];
        double g1 = Math.Clamp(seen[at * size + b] - seen[at * size + a], -15, 15), g2 = Math.Clamp(seen[(at + 1) * size + a] - seen[(at + 1) * size + b], -15, 15);
        double logit = Logit(sign), word = Lexicon.Shared.TryCost(x.Fix, out _) ? 1 : 0, oldWord = Lexicon.Shared.TryCost(s.AsSpan(at, 2), out _) ? 1 : 0;
        double cheap = -2.2655 + 0.4119 * logit + 0.1316 * g1 + 0.1422 * g2 + 4.0135 * word + 0.1291 * oldWord;
        if (cheap + 3.0942 * 4 < SwapLook) return null; // 斷詞再怎麼改善也不夠
        var (gain, _) = Segmentation(s, better, x);
        gain = Math.Clamp(gain, -2, 4);
        if (cheap + 3.0942 * gain < SwapLook) return null;

        // 兩個字一起遮住，看對調後的順序是不是比較合理；多數情形到這裡就能排除
        var pair = ProbeAll([(s, [at, at + 1])]).Guess;
        double swapped = pair[b] + pair[size + a], kept = pair[a] + pair[size + b], more = Math.Clamp(swapped - kept, -15, 25);
        swapped = Math.Max(-20, swapped);
        if (-3.1189 + 0.3122 * logit + 1.9748 * gain + 0.0772 * g1 + 0.0974 * g2 + 5.0816 * word - 0.4684 * oldWord + 0.2062 * more + 0.089 * swapped < SwapClose) return null;

        int[] near = new[] { at - 1, at + 2 }.Where(k => k >= 0 && k < s.Length).ToArray();
        int m = near.Length;
        var (fit, _, left) = Probe([.. near.Select(k => (s, new[] { k })), (s, [at]), (s, [at + 1]), .. near.Select(k => (better, new[] { k })), (better, [at]), (better, [at + 1]), (better, [])]);
        double old = fit[m] + fit[m + 1], now = fit[2 * m + 2] + fit[2 * m + 3];
        double score = -2.2718 + 0.2195 * logit + 1.4178 * gain - 2.3314 * Leftover(left[^1], at, 2) + 0.0343 * g1 + 0.0376 * g2
            + 0.0942 * more - 0.0724 * swapped - 0.2502 * Math.Max(-30, old) + 0.4594 * Math.Max(-20, now)
            + 0.0553 * Math.Clamp(fit.Skip(m + 2).Take(m).Sum() - fit.Take(m).Sum(), -10, 20)
            - 0.1793 * Math.Max(-12, fit.Skip(m + 2).Take(m).DefaultIfEmpty(-3).Min()) + 0.3125 * Math.Max(-15, fit.Take(m).DefaultIfEmpty(-3).Min())
            + 2.9953 * word - 0.784 * oldWord - SwapThreshold;
        return score > 0 ? (score, x) : null;
    }

    /// <summary>
    /// 判斷 at 前面是否漏了一個字。先用便宜的線索篩（標記、補字把握、斷詞），
    /// 過關的才比較補字前後：把左右鄰字逐一遮住，看補了字之後鄰字是不是變得更合理。
    /// 權重由 tools/train/msfit.py 算出。
    /// </summary>
    (double Score, Slip Slip)? CheckMissing(string s, (int At, string Letters, double First, double Second) guess, double sign)
    {
        var (at, letters, first, second) = guess;
        var x = new Slip(SlipKind.Missing, at, 0, letters[..1], letters[1..]);
        string better = Apply(s, x);
        var (gain, word) = Segmentation(s, better, x);
        double logit = Logit(sign), sure = Math.Log(Math.Exp(first) + 1e-3), lead = Math.Min(6, sure - second), inWord = word > 1 ? 1 : 0;
        if (0.7412 + 0.6765 * logit + 1.381 * sure + 2.3946 * gain - 2.4854 * inWord + 0.4024 * lead < MissingLook) return null;

        int[] near = Enumerable.Range(at - 2, 4).Where(k => k >= 0 && k < s.Length).ToArray();
        int left = near.Count(k => k < at);
        var old = Fit(s, near);
        var now = Fit(better, near.Select(k => k < at ? k : k + 1).ToArray());
        int right = Math.Min(left, near.Length - 1);
        double oldLeft = old[left - 1], oldRight = old[right], nowLeft = now[left - 1], nowRight = now[right];
        double score = -0.2377 + 0.431 * logit + 0.9752 * sure + 2.0369 * gain - 2.9795 * inWord + 0.4143 * lead
            + 0.1001 * Math.Clamp(nowLeft - oldLeft, -3, 12) + 0.074 * Math.Clamp(nowRight - oldRight, -3, 12) + 0.0399 * Math.Clamp(now.Sum() - old.Sum(), -5, 20)
            - 0.0737 * Math.Max(-15, Math.Min(oldLeft, oldRight)) + 0.1931 * Math.Max(-15, Math.Min(nowLeft, nowRight)) - MissingThreshold;
        if (score > 0) score -= 2.0295 * Leftover(Run([Encode(better)], [1], "tag")[0], at, 1);
        return score > 0 ? (score, x) : null;
    }

    static string Apply(string s, Slip x) => string.Concat(s.AsSpan(0, x.Start), x.Fix, s.AsSpan(x.Start + x.Length));
    static double Logit(double p) { p = Math.Clamp(p, 1e-4, 1 - 1e-4); return Math.Log(p / (1 - p)); }

    /// <summary>改好之後附近的斷詞順了多少，以及改的字落在幾個字的詞裡。</summary>
    static (double Gain, int Word) Segmentation(string s, string better, Slip x)
    {
        int from = Math.Max(0, x.Start - 6), to = Math.Min(s.Length, x.Start + x.Length + 6);
        var (before, _) = Lexicon.Shared.Split(s.AsSpan(from, to - from), 0);
        var (now, word) = Lexicon.Shared.Split(better.AsSpan(from, to - from + x.Fix.Length - x.Length), x.Start - from);
        return ((before - now) / 10, word);
    }

    /// <summary>改好之後，改的 n 個字附近還剩多少可疑。</summary>
    static double Leftover(ReadOnlySpan<float> signs, int at, int n)
    {
        double left = 0;
        for (int k = Math.Max(0, at - 2); k < Math.Min(signs.Length / 4 - 2, at + n + 2); k++) left = Math.Max(left, 1 - signs[(k + 1) * 4]);
        return left;
    }

    /// <summary>把 at 各字分別遮住，看原來的字有多合理（對數機率）。</summary>
    double[] Fit(string s, int[] at) => Probe([.. at.Select(k => (s, new[] { k }))]).Fit;

    (double[] Fit, double[] Top, float[][] Signs) Probe((string Text, int[] Blank)[] rows)
    {
        var (fit, top, signs, _) = ProbeAll(rows);
        return (fit, top, signs);
    }

    /// <summary>
    /// 一次看好幾種遮法（每句長度必須相同）。Fit、Top 依序是每個遮住的字的對數機率與該處最高的機率；
    /// Signs 是每一列的異常標記；Guess 是每個遮住的位置所有字的對數機率。
    /// </summary>
    (double[] Fit, double[] Top, float[][] Signs, float[] Guess) ProbeAll((string Text, int[] Blank)[] rows)
    {
        int n = rows[0].Text.Length + 2, mask = Vocab.Value.Mask;
        var tokens = rows.Select(r => Encode(r.Text)).ToArray();
        var own = new List<int>();
        var positions = new List<int>();
        for (int r = 0; r < rows.Length; r++)
            foreach (int k in rows[r].Blank)
            {
                own.Add(tokens[r][k + 1]);
                positions.Add(r * n + k + 1);
                tokens[r][k + 1] = mask;
            }
        var output = Run(tokens, positions.ToArray(), "lp", "tag");
        var guess = output[0];
        int size = guess.Length / own.Count;
        var fit = own.Select((id, i) => (double)guess[i * size + id]).ToArray();
        var top = own.Select((_, i) => (double)System.Numerics.Tensors.TensorPrimitives.Max(guess.AsSpan(i * size, size))).ToArray();
        return (fit, top, Enumerable.Range(0, rows.Length).Select(r => output[1][(r * n * 4)..((r + 1) * n * 4)]).ToArray(), guess);
    }

    /// <summary>
    /// 重複但沒有錯的情形：動詞重疊（問問、跳著跳著、恭喜恭喜、「研究研究再說」），
    /// 或兩個詞剛好相接（所得稅｜稅率、行政院｜院會、責任保險｜保險金）。
    /// 兩個字的動詞後面接受詞時（「討論討論議題」）仍算重複。
    /// </summary>
    static bool IsNatural(string s, int at, int n)
    {
        if (n <= 2 && Reduplicated().Match(s, at) is { Success: true } m && m.Index == at) return true;
        bool Word(int from, int length) => from >= 0 && from + length <= s.Length && "的了是".IndexOf(s[from + length - 1]) < 0
            && Lexicon.Shared.TryCost(s.AsSpan(from, length), out double cost) && cost < CommonWord;
        bool right = Word(at + n, n + 1) || n == 1 && Word(at + n, 3);
        return right && (n > 1 || Word(at - 1, 2) || Word(at - 2, 3) || Word(at - 3, 4));
    }

    /// <summary>詞頻成本低於這個值才當成常用的詞；詞庫裡有「內提」這類極少單獨使用的組合。</summary>
    const double CommonWord = 15.5;

    [GeneratedRegex(@"\G(?:好好|(.)一\1一下|([問聽看想說試走坐玩聊談查找等讀寫學吃跑動笑逛])\2|(.著)\3|(恭喜|謝謝|拜託|哈哈|加油)\4|(研究|討論|了解|瞭解|溝通|商量|考慮|參考|休息|認識|學習|活動|整理|檢查|打聽|關心|觀察|體驗|交流|練習|請教|確認|評估|反省|思考|收拾|準備|琢磨|熱鬧|放鬆)\5(?=$|[^\u4e00-\u9fff]|[再看吧後才就嗎]|一下))")]
    private static partial Regex Reduplicated();

    const int MaxRepeat = 6;

    /// <summary>在每個位置前面各補一個字：最可能的排第一，後面是其他也說得通的；最可能的不是中文字時 Letters 是空字串。</summary>
    List<(int At, string Letters, double First, double Second)> Guess(string s, int[] at)
    {
        int n = s.Length + 3;
        var guess = Run(at.Select(i => Encode(s.Insert(i, "□"), i)).ToArray(), at.Select((i, r) => r * n + i + 1).ToArray());
        int size = guess.Length / at.Length;
        var names = Letters.Value;
        var result = new List<(int, string, double, double)>();
        for (int r = 0; r < at.Length; r++)
        {
            var row = guess.AsSpan(r * size, size);
            Span<int> top = [-1, -1, -1];
            for (int k = 0; k < size; k++)
                for (int t = 0; t < 3; t++)
                    if (top[t] < 0 || row[k] > row[top[t]])
                    {
                        for (int u = 2; u > t; u--) top[u] = top[u - 1];
                        top[t] = k;
                        break;
                    }
            string letters = "";
            if (names.TryGetValue(top[0], out char best) && CharUtil.IsCjk(best))
            {
                letters += best;
                foreach (int k in top[1..]) if (row[k] > OtherGuess && names.TryGetValue(k, out char c) && CharUtil.IsCjk(c)) letters += c;
            }
            result.Add((at[r], letters, row[top[0]], row[top[1]]));
        }
        return result;
    }

    /// <summary>其他補法至少要有這麼高的對數機率（約 10%）才列出。</summary>
    const float OtherGuess = -2.3f;
    static readonly Lazy<Dictionary<int, char>> Letters = new(() => Vocab.Value.Ids.ToDictionary(x => x.Value, x => x.Key));

    /// <summary>整句照原樣看一遍，同時傳回選取位置的對數機率與每個字的異常標記。</summary>
    (float[] Chars, float[] Signs) Look(int[] tokens, int[] positions)
    {
        var r = Run([tokens], positions, "lp", "tag");
        return (r[0], r[1]);
    }

    float[] Run(int[][] rows, int[] positions) => Run(rows, positions, "lp")[0];

    /// <summary>lp 是每個選取位置所有字的對數機率（一列接一列）。每批的長度必須相同。</summary>
    float[][] Run(int[][] rows, int[] positions, params string[] outputs)
    {
        int n = rows[0].Length;
        long[] shape = [rows.Length, n];
        using var ids = OrtValue.CreateTensorValueFromMemory(rows.SelectMany(r => r).Select(x => (long)x).ToArray(), shape);
        using var attention = OrtValue.CreateTensorValueFromMemory(Enumerable.Repeat(1L, rows.Length * n).ToArray(), shape);
        using var selected = OrtValue.CreateTensorValueFromMemory(positions.Select(x => (long)x).ToArray(), [positions.Length]);
        using var options = new RunOptions();
        using var output = Session().Run(options, ["ids", "att", "sel"], [ids, attention, selected], outputs);
        return output.Select(o => o.GetTensorDataAsSpan<float>().ToArray()).ToArray();
    }

    public void Dispose()
    {
        _idle.Dispose();
        lock (_lock) { _session?.Dispose(); _session = null; _cache.Clear(); }
    }
}
