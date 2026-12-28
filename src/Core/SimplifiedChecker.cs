using System.Text;

namespace Proofreader.Core;

/// <summary>找出混在文件裡的簡體字，並換成繁體。</summary>
public sealed class SimplifiedChecker : IChecker
{
    static readonly Lazy<Dictionary<char, (string Options, bool Flag)>> Map = new(() =>
    {
        using var reader = new StreamReader(Resources.Open("zh_simplified.tsv"), Encoding.UTF8);
        var map = new Dictionary<char, (string, bool)>();
        while (reader.ReadLine() is { } line)
            if (line.Length > 0 && line[0] != '#' && line.Split('\t') is [var s, var t, var flag]) map[s[0]] = (t, flag == "1");
        return map;
    });

    static bool IsSimplified(char c) => Map.Value.TryGetValue(c, out var m) && m.Flag;

    /// <summary>換掉「一定是簡體」的字；「后、里、据」這類繁體也有的字，只有緊鄰簡體字時才換。字數不變。</summary>
    public static string ToTraditional(string text)
    {
        if (!text.Any(IsSimplified)) return text;
        var result = text.ToCharArray();
        for (int i = 0; i < result.Length; i++) if (IsSimplified(text[i]) || Map.Value.ContainsKey(text[i]) && NearSimplified(text, i)) result[i] = Pick(text, i);
        return new string(result);
    }

    static bool NearSimplified(string text, int i) =>
        i > 0 && IsSimplified(text[i - 1]) || i + 1 < text.Length && IsSimplified(text[i + 1]);

    /// <summary>一對多的字（发→發／髮）看前後字組成哪個常用詞來決定。</summary>
    static char Pick(string text, int i)
    {
        string options = Map.Value[text[i]].Options;
        if (options.Length == 1) return options[0];
        char best = options[0];
        double bestCost = double.MaxValue;
        foreach (char c in options)
            foreach (string pair in Pairs(c))
                if (Lexicon.Shared.TryCost(pair, out double cost) && cost < bestCost) (best, bestCost) = (c, cost);
        return best;

        IEnumerable<string> Pairs(char c)
        {
            if (i > 0) foreach (char l in Options(text[i - 1])) yield return $"{l}{c}";
            if (i + 1 < text.Length) foreach (char r in Options(text[i + 1])) yield return $"{c}{r}";
        }
        static string Options(char c) => Map.Value.TryGetValue(c, out var m) ? m.Options : c.ToString();
    }

    public IEnumerable<Issue> Check(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (!IsSimplified(text[i])) continue;
            // 相隔兩個字以內的簡體字併成一條，避免整段簡體變成幾百條
            int last = i;
            for (int k = i + 1; k < text.Length && k - last <= 3 && CharUtil.IsCjk(text[k]); k++) if (IsSimplified(text[k])) last = k;
            int end = last + 1;
            var fix = new StringBuilder();
            for (int k = i; k < end; k++) fix.Append(Map.Value.ContainsKey(text[k]) ? Pick(text, k) : text[k]);
            yield return new Issue(i, end - i, text[i..end], [fix.ToString()], "簡體字", "簡體字，建議改成繁體", IssueKind.Term, 15);
            i = last;
        }
    }
}
