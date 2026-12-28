using System.Text.RegularExpressions;

namespace Proofreader.Core;

public sealed record BuiltInRule(string Id, string Name, string Example, bool DefaultOn, Func<string, bool[], IEnumerable<Issue>> Run);

/// <summary>內建格式規則。要新增規則，在 All 加一筆即可，設定畫面會自動出現。</summary>
public static partial class BuiltInRules
{
    const string Cjk = @"\u4e00-\u9fff\u3400-\u4dbf";

    public static readonly IReadOnlyList<BuiltInRule> All =
    [
        new("space-cjk-latin", "中文與英文之間空一格", "使用Word寫 → 使用 Word 寫", true, (t, _) => Spacing(t, latin: true)),
        new("space-cjk-digit", "中文與數字之間空一格", "共3個 → 共 3 個", false, (t, _) => Spacing(t, latin: false)),
        new("space-unit", "數字與單位之間空一格", "10GB → 10 GB", true, (t, mask) =>
            Replace(Unit(), t, mask, m => $"{m.Groups[1].Value} {m.Groups[2].Value}", "數字與單位", "數字與單位之間要空一格")),
        new("fullwidth-punct", "中文句子用全形標點", "你好,世界 → 你好，世界", true, FullWidthPunctuation),
        new("halfwidth-alnum", "英文與數字用半形", "ＡＢＣ１２３ → ABC123", true, (t, mask) =>
            Replace(FullWidthAlnum(), t, mask, m => new string(m.Value.Select(c => (char)(c - 0xFEE0)).ToArray()), "全形／半形", "英文與數字請用半形")),
        new("no-space-punct", "全形標點前後不加空格", "你好， 世界 → 你好，世界", true, (t, mask) =>
            Replace(PunctSpace(), t, mask, m => m.Value.Replace(" ", ""), "多餘空格", "全形標點前後不需要空格")),
        new("repeat-punct", "重複的標點", "謝謝。。 → 謝謝。", true, (t, mask) =>
            Replace(RepeatedPunct(), t, mask, m => m.Groups[1].Value, "重複標點", "標點重複了")),
    ];

    [GeneratedRegex(@"(?<![A-Za-z0-9.])(\d+(?:[.,]\d+)*)(TB|GB|MB|KB|kg|mg|km|cm|mm|ml|mL|kWh|kW|GHz|MHz|kHz|Hz|Gbps|Mbps|Kbps|px|fps|ms|hr|hrs|mins?)(?![A-Za-z0-9])")]
    private static partial Regex Unit();

    [GeneratedRegex(@"[Ａ-Ｚａ-ｚ０-９]+")]
    private static partial Regex FullWidthAlnum();

    [GeneratedRegex(@"[，。、；：！？」）] +(?=\S)|(?<=\S)[^\s] +[，。、；：！？」）]|[（「] +(?=\S)")]
    private static partial Regex PunctSpace();

    [GeneratedRegex(@"([，。、；：])\1+")]
    private static partial Regex RepeatedPunct();

    // 半形標點：前面是中文（或中文右括號、引號），或前面是英數而後面是中文
    [GeneratedRegex($@"(?<=[{Cjk}」）])[,;:!?](?: +(?=[{Cjk}A-Za-z0-9「（]))?|(?<=[A-Za-z0-9])[,;:!?] *(?=[{Cjk}])|(?<=[{Cjk}」）])\.(?![.\w])")]
    private static partial Regex HalfPunct();

    [GeneratedRegex($@"\([^()\r\n]*[{Cjk}][^()\r\n]*\)")]
    private static partial Regex HalfParens();

    static IEnumerable<Issue> Spacing(string t, bool latin)
    {
        for (int i = 1; i < t.Length; i++)
        {
            bool cjkFirst = CharUtil.IsCjk(t[i - 1]) && IsAlnum(t[i]);
            if (!cjkFirst && !(IsAlnum(t[i - 1]) && CharUtil.IsCjk(t[i]))) continue;
            // 整串英數裡只要有字母（如 Q3、B2B）就算英文
            bool hasLetter = false;
            for (int k = cjkFirst ? i : i - 1; k >= 0 && k < t.Length && IsAlnum(t[k]); k += cjkFirst ? 1 : -1)
                hasLetter |= CharUtil.IsLatin(t[k]);
            if (cjkFirst && Unit().Match(t, i) is { Success: true } u && u.Index == i) hasLetter = false; // 「量10GB」前半是數字
            if (hasLetter != latin) continue;
            string kind = latin ? "英文" : "數字";
            yield return new Issue(i - 1, 2, t.Substring(i - 1, 2), [$"{t[i - 1]} {t[i]}"], $"中{(latin ? "英" : "數")}空格", $"中文與{kind}之間要空一格", IssueKind.Rule);
        }
    }

    static bool IsAlnum(char c) => CharUtil.IsLatin(c) || char.IsAsciiDigit(c);

    static IEnumerable<Issue> FullWidthPunctuation(string t, bool[] mask)
    {
        const string half = ",;:!?.()", full = "，；：！？。（）";
        foreach (var i in Replace(HalfPunct(), t, mask, m => full[half.IndexOf(m.Value[0])].ToString(), "全形標點", "中文句子請用全形標點"))
            yield return i;
        foreach (Match m in HalfParens().Matches(t))
            foreach (int p in new[] { m.Index, m.Index + m.Length - 1 })
                if (!mask[p]) yield return new Issue(p, 1, t[p].ToString(), [full[half.IndexOf(t[p])].ToString()], "全形標點", "中文句子請用全形括號（左右兩個都要改）", IssueKind.Rule);
    }

    static IEnumerable<Issue> Replace(Regex pattern, string t, bool[] mask, Func<Match, string> fix, string category, string reason)
    {
        foreach (Match m in pattern.Matches(t))
            if (!mask[m.Index])
                yield return new Issue(m.Index, m.Length, m.Value, [fix(m)], category, reason, IssueKind.Rule);
    }
}
