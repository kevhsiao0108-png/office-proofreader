namespace Proofreader.Core;

/// <summary>
/// 離線中文錯字偵測。先用詞頻做最佳斷詞，再嘗試把每個字換成同音、近音或形近字；
/// 若換字後整句斷詞的機率大幅提高，就判定可能是錯字。
/// </summary>
public sealed class ChineseTypoChecker : IChecker
{
    const int MaxWord = 6;
    internal static readonly string[] Lookalikes =
        // 形近、常打錯的字組
        ["己已巳", "未末", "侯候", "戍戌戊", "士土", "千干", "人入", "日曰", "免兔", "辦辨辯瓣", "拔撥", "治冶", "住往", "因困", "代伐", "析折拆", "貨貸", "准淮", "崇祟", "采釆", "栽裁載", "遣遺", "緣綠", "師帥", "績積", "燥躁操", "幣弊蔽", "密蜜", "復複覆", "晴睛", "狠很", "很恨", "佈怖", "拘抱", "徒徙", "即既", "興與", "買賣"];

    // 異體字或同義寫法，互換不算錯字
    internal static readonly string[] Variants = ["台臺檯抬", "她他它牠妳你祂", "姐姊", "裏裡", "瞭了暸", "份分", "佔占", "佛彿", "紀記", "週周", "迴回", "計記", "佈布", "聯連", "慾欲", "闢辟", "籤簽", "游遊", "菸煙", "羣群", "啟啓", "那哪", "唯惟", "餘余", "畫劃", "竿杆桿", "象像", "煉鍊練", "証證", "洩泄", "嚐嘗", "的地得", "致緻", "兇凶", "甚什", "倆兩"];

    readonly Lexicon _lex = Lexicon.Shared;
    readonly Func<string, bool> _isUserWord;

    public double Threshold2 { get; set; } = 6.5;
    public double Threshold3 { get; set; } = 5.0;

    public ChineseTypoChecker(Func<string, bool>? isUserWord = null) => _isUserWord = isUserWord ?? (_ => false);

    public IEnumerable<Issue> Check(string text)
    {
        for (int i = 0; i < text.Length;)
        {
            if (!CharUtil.IsCjk(text[i])) { i++; continue; }
            int j = i;
            while (j < text.Length && CharUtil.IsCjk(text[j])) j++;
            foreach (var issue in CheckRun(text[i..j], i)) yield return issue;
            i = j;
        }
    }

    List<Issue> CheckRun(string s, int offset)
    {
        int n = s.Length;
        var result = new List<Issue>();
        if (n < 2) return result;

        // before[i]：s[..i] 的最低成本；after[i]：s[i..] 的最低成本
        var before = new double[n + 1];
        var after = new double[n + 1];
        var prev = new int[n + 1];
        for (int i = 1; i <= n; i++)
        {
            before[i] = double.MaxValue;
            for (int len = 1; len <= Math.Min(MaxWord, i); len++)
            {
                double c = before[i - len] + Cost(s.Substring(i - len, len));
                if (c < before[i]) { before[i] = c; prev[i] = i - len; }
            }
        }
        for (int i = n - 1; i >= 0; i--)
        {
            after[i] = double.MaxValue;
            for (int len = 1; len <= Math.Min(MaxWord, n - i); len++)
                after[i] = Math.Min(after[i], after[i + len] + Cost(s.Substring(i, len)));
        }

        // 只在斷詞結果出現「落單的字」的地方找錯字
        var single = new bool[n];
        for (int i = n; i > 0; i = prev[i]) if (i - prev[i] == 1) single[prev[i]] = true;

        var found = new List<(int Start, string Word, int At, double Margin)>();
        for (int start = 0; start < n; start++)
            for (int len = 2; len <= Math.Min(4, n - start); len++)
            {
                if (!single.AsSpan(start, len).Contains(true)) continue;
                var window = s.ToCharArray(start, len);
                double budget = before[n] - before[start] - after[start + len] - (len == 2 ? Threshold2 : Threshold3);
                if (budget <= 0) continue;
                for (int k = 0; k < len; k++)
                {
                    char original = window[k];
                    foreach (var (c, penalty) in _lex.Confusable(original))
                    {
                        window[k] = c;
                        if (_lex.TryCost(window, out double cost) && cost + penalty < budget)
                            found.Add((start, new string(window), start + k, budget - cost - penalty));
                    }
                    window[k] = original;
                }
            }

        var used = new bool[n];
        foreach (var f in found.OrderByDescending(f => f.Margin))
        {
            var span = used.AsSpan(f.Start, f.Word.Length);
            if (span.Contains(true)) continue;
            string original = s.Substring(f.Start, f.Word.Length);
            if (_isUserWord(original)) continue;
            span.Fill(true);
            result.Add(new Issue(offset + f.Start, original.Length, original, [f.Word], "中文錯字",
                $"「{s[f.At]}」可能是「{f.Word[f.At - f.Start]}」的誤寫", IssueKind.Typo, 10));
        }
        return result;
    }

    double Cost(string w)
    {
        if (_lex.TryCost(w, out double c)) return c;
        if (w.Length == 1) return _lex.UnknownCost;
        return _isUserWord(w) ? 6 : 1e6;
    }
}
