using System.Text.RegularExpressions;

namespace Proofreader.Core;

public sealed class CustomRuleChecker(IEnumerable<CustomRule> rules, Action<string>? warn = null) : IChecker
{
    public IEnumerable<Issue> Check(string text)
    {
        foreach (var rule in rules)
        {
            if (!rule.Enabled) continue;
            if (rule.Validate() is { } error) { warn?.Invoke(error); continue; }
            foreach (var issue in Run(rule, text)) yield return issue;
        }
    }

    List<Issue> Run(CustomRule rule, string text)
    {
        var result = new List<Issue>();
        string group = !rule.IsRegex ? rule.Replace == "" ? rule.Find : $"{rule.Find} → {rule.Replace}" : rule.Note != "" ? rule.Note : rule.Find;
        string pattern = rule.IsRegex ? rule.Find : Literal(rule.Find);
        try
        {
            foreach (Match m in Regex.Matches(text, pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(500)))
            {
                if (m.Length == 0) continue;
                string fix = rule.IsRegex ? m.Result(rule.Replace) : rule.Replace;
                if (fix == m.Value || !rule.IsRegex && AlreadyCorrect(text, m.Index, rule)) continue;
                result.Add(new Issue(m.Index, m.Length, m.Value, rule.Replace == "" ? [] : [fix], "自訂規則",
                    rule.Note != "" ? rule.Note : rule.Replace == "" ? "自訂的禁用詞" : "自訂用語", IssueKind.Rule, 30, group));
            }
        }
        catch (RegexMatchTimeoutException) { warn?.Invoke($"規則「{rule.Find}」執行太久，已略過"); }
        return result;
    }

    /// <summary>英數開頭或結尾時要求完整單字，避免 "app" 比對到 "apple"。</summary>
    static string Literal(string find) =>
        (char.IsAsciiLetterOrDigit(find[0]) ? "(?<![A-Za-z0-9])" : "") + Regex.Escape(find) +
        (char.IsAsciiLetterOrDigit(find[^1]) ? "(?![A-Za-z0-9])" : "");

    /// <summary>例如「台積 → 台積電」：原文已經是「台積電」就不提示。</summary>
    static bool AlreadyCorrect(string text, int at, CustomRule rule)
    {
        for (int k = rule.Replace.IndexOf(rule.Find, StringComparison.Ordinal); k >= 0; k = rule.Replace.IndexOf(rule.Find, k + 1, StringComparison.Ordinal))
            if (at - k >= 0 && string.CompareOrdinal(text, at - k, rule.Replace, 0, rule.Replace.Length) == 0) return true;
        return false;
    }
}
