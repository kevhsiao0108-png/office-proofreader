using System.Text;
using System.Text.RegularExpressions;

namespace Proofreader.Core;

/// <summary>常見誤用詞表（含 在／再、的／得 等看前後文的規則）。資料在 Data/zh_phrases.tsv。</summary>
public sealed class PhraseChecker(Func<string, bool>? isUserWord = null) : IChecker
{
    static readonly Lazy<List<(Regex Pattern, string Fix, string Reason)>> Rules = new(() =>
    {
        using var reader = new StreamReader(Resources.Open("zh_phrases.tsv"), Encoding.UTF8);
        var list = new List<(Regex, string, string)>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var f = line.Split('\t');
            list.Add((new Regex(f[0], RegexOptions.CultureInvariant), f[1], f.Length > 2 && f[2] != "" ? f[2] : "常見錯別字"));
        }
        return list;
    });

    public IEnumerable<Issue> Check(string text)
    {
        foreach (var (pattern, fix, reason) in Rules.Value)
            foreach (Match m in pattern.Matches(text))
                if (isUserWord?.Invoke(m.Value) != true) yield return new Issue(m.Index, m.Length, m.Value, [fix], "中文錯字", reason, IssueKind.Typo, 20);
    }
}
