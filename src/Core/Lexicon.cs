namespace Proofreader.Core;

/// <summary>中文詞頻、讀音與容易混淆的字。</summary>
internal sealed class Lexicon
{
    const double AloneFloor = 0.02;
    static readonly Lazy<Lexicon> Instance = new(() => new Lexicon());
    public static Lexicon Shared => Instance.Value;

    readonly Dictionary<string, double> _cost = new(170_000);
    readonly Dictionary<string, double>.AlternateLookup<ReadOnlySpan<char>> _lookup;
    readonly Dictionary<char, (char, double)[]> _confusable = [];
    readonly Lazy<Dictionary<string, List<string>>> _sameSound;
    public double UnknownCost { get; }

    public Lexicon()
    {
        var counts = Resources.ReadTsvGz("zh_words.tsv.gz").Select(f => (Word: f[0], Count: double.Parse(f[1]))).ToList();
        // 詞庫的單字次數包含該字出現在詞裡的次數，先扣掉，才是「單獨使用」的次數
        var alone = counts.Where(w => w.Word.Length == 1).ToDictionary(w => w.Word[0], w => w.Count);
        foreach (var (word, count) in counts.Where(w => w.Word.Length == 2))
            foreach (char c in word.Distinct())
                if (alone.ContainsKey(c)) alone[c] -= count;
        counts = counts.Select(w => w.Word.Length == 1 ? (w.Word, Math.Max(alone[w.Word[0]], w.Count * AloneFloor)) : w).ToList();
        double log = Math.Log(counts.Sum(w => w.Count + 0.5));
        foreach (var (word, count) in counts) _cost[word] = log - Math.Log(count + 0.5);
        _lookup = _cost.GetAlternateLookup<ReadOnlySpan<char>>();
        UnknownCost = log - Math.Log(0.5);

        // 每個字找出：完全同音（不罰分）、只差聲調、近音；形近字另外列表
        var sounds = Resources.ReadTsvGz("zh_readings.tsv.gz").ToDictionary(f => f[0][0], f => f[1].Split(' '));
        var usable = sounds.Keys.Where(c => _cost.TryGetValue(c.ToString(), out double v) && v < UnknownCost).ToList();
        var levels = new (Func<string, string> Key, double Penalty)[] { (x => x, 0), (Toneless, 1.5), (Normalize, 2.5) }
            .Select(l => (l.Key, l.Penalty, Index: usable.SelectMany(c => sounds[c].Select(x => (Sound: l.Key(x), c))).ToLookup(x => x.Sound, x => x.c)))
            .ToList();
        foreach (var (ch, ss) in sounds)
        {
            var found = new Dictionary<char, double>();
            foreach (var g in ChineseTypoChecker.Lookalikes) if (g.Contains(ch)) foreach (char c in g) found.TryAdd(c, 0);
            foreach (var (key, penalty, index) in levels)
                foreach (var x in ss)
                    foreach (char c in index[key(x)]) found.TryAdd(c, penalty);
            found.Remove(ch);
            foreach (var g in ChineseTypoChecker.Variants) if (g.Contains(ch)) foreach (char c in g) found.Remove(c);
            _confusable[ch] = found.Select(p => (p.Key, p.Value)).ToArray();
        }
        _sameSound = new(() => FindSameSound(counts, sounds, _confusable));
    }

    /// <summary>兩個字都不同的同音詞，例如「教義」和「交易」：輸入法選錯詞時，兩個字會一起錯。</summary>
    public IReadOnlyList<string> SameSound(string word) => _sameSound.Value.GetValueOrDefault(word) ?? [];

    static Dictionary<string, List<string>> FindSameSound(List<(string Word, double Count)> counts, Dictionary<char, string[]> sounds, Dictionary<char, (char Char, double)[]> confusable)
    {
        const double common = 20;
        var alike = confusable.ToDictionary(p => p.Key, p => p.Value.Select(x => x.Char).ToHashSet());
        var result = new Dictionary<string, List<string>>();
        foreach (var group in counts.Where(w => w.Word.Length == 2 && w.Count >= common && w.Word.All(sounds.ContainsKey)).Select(w => w.Word).ToLookup(w => (sounds[w[0]][0], sounds[w[1]][0])))
            foreach (string w in group)
                if (group.Where(x => x[0] != w[0] && x[1] != w[1] && alike[w[0]].Contains(x[0]) && alike[w[1]].Contains(x[1])).ToList() is { Count: > 0 } others)
                    result[w] = others;
        return result;
    }

    static string Toneless(string s) => new(s.Where(c => !"ˇˊˋ˙".Contains(c)).ToArray());

    /// <summary>去掉聲調，並合併台灣常混淆的音（ㄓㄗ、ㄔㄘ、ㄕㄙ、ㄣㄥ）。</summary>
    static string Normalize(string s) => new(Toneless(s).Select(c => c switch
    {
        'ㄓ' => 'ㄗ', 'ㄔ' => 'ㄘ', 'ㄕ' => 'ㄙ', 'ㄥ' => 'ㄣ', _ => c
    }).ToArray());

    /// <summary>用詞頻斷詞，傳回總成本（越低越像通順的詞語）與第 at 個字所在的詞有幾個字。</summary>
    public (double Cost, int WordLength) Split(ReadOnlySpan<char> text, int at)
    {
        const int maxWord = 6;
        var cost = new double[text.Length + 1];
        var prev = new int[text.Length + 1];
        for (int i = 1; i <= text.Length; i++)
        {
            cost[i] = double.MaxValue;
            for (int n = 1; n <= Math.Min(maxWord, i); n++)
                if (cost[i - n] + WordCost(text.Slice(i - n, n)) is var c && c < cost[i]) (cost[i], prev[i]) = (c, i - n);
        }
        int length = 1;
        for (int i = text.Length; i > 0; i = prev[i]) if (at >= prev[i] && at < i) length = i - prev[i];
        return (cost[^1], length);
    }

    /// <summary>斷詞後，某個字所在的詞（位置與長度）。</summary>
    public (int Start, int Length) WordAround(char[] text, int at)
    {
        const int reach = 6, maxWord = 4;
        int from = at, to = at + 1;
        while (from > 0 && at - from < reach && CharUtil.IsCjk(text[from - 1])) from--;
        while (to < text.Length && to - at <= reach && CharUtil.IsCjk(text[to])) to++;
        int n = to - from;
        var cost = new double[n + 1];
        var prev = new int[n + 1];
        for (int i = 1; i <= n; i++)
        {
            cost[i] = double.MaxValue;
            for (int len = 1; len <= Math.Min(maxWord, i); len++)
                if (cost[i - len] + WordCost(text.AsSpan(from + i - len, len)) is var c && c < cost[i]) (cost[i], prev[i]) = (c, i - len);
        }
        for (int i = n; i > 0; i = prev[i]) if (from + prev[i] <= at) return (from + prev[i], i - prev[i]);
        return (at, 1);
    }

    public bool TryCost(ReadOnlySpan<char> w, out double cost) => _lookup.TryGetValue(w, out cost);
    /// <summary>斷詞成本；詞庫沒有的單字給固定成本，沒有的詞不可用。</summary>
    public double WordCost(ReadOnlySpan<char> w) => TryCost(w, out double c) ? c : w.Length == 1 ? UnknownCost : 1e6;
    public (char Char, double Penalty)[] Confusable(char c) => _confusable.GetValueOrDefault(c) ?? [];
}
