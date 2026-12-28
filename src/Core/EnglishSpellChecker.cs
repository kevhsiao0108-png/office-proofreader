using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using WeCantSpell.Hunspell;

namespace Proofreader.Core;

/// <summary>美式英文拼字（Hunspell，離線）。</summary>
public sealed partial class EnglishSpellChecker(Func<string, bool>? isUserWord = null) : IChecker
{
    static readonly Lazy<WordList> Dictionary = new(() =>
    {
        using var dic = Resources.Open("en_US.dic");
        using var aff = Resources.Open("en_US.aff");
        return WordList.CreateFromStreams(dic, aff);
    });
    static readonly Lazy<HashSet<string>> Extra = new(() =>
    {
        using var reader = new StreamReader(Resources.Open("en_extra.txt"), Encoding.UTF8);
        return reader.ReadToEnd().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
    });
    static readonly ConcurrentDictionary<string, string[]> SuggestionCache = new();

    [GeneratedRegex(@"(?<![A-Za-z0-9_\u00c0-\u024f'’])[A-Za-z]+(?:['’][A-Za-z]+)*(?![A-Za-z0-9_\u00c0-\u024f])")]
    private static partial Regex Word();

    [GeneratedRegex(@"\b([A-Za-z]+)[ ]+\1\b", RegexOptions.IgnoreCase)]
    private static partial Regex Repeated();

    public IEnumerable<Issue> Check(string text)
    {
        var mask = CharUtil.ProtectedMask(text);
        foreach (Match m in Word().Matches(text))
        {
            string word = m.Value.Replace('’', '\'');
            if (word.Length < 3 || mask[m.Index] || word.Skip(1).Any(char.IsUpper)) continue; // 縮寫、駝峰式產品名稱
            if (Extra.Value.Contains(word) || isUserWord?.Invoke(word) == true || Dictionary.Value.Check(word)) continue;

            var suggestions = SuggestionCache.GetOrAdd(word, w => Dictionary.Value.Suggest(w)
                .OrderBy(x => Distance(w, x)).ThenByDescending(x => x.Length).Take(4).ToArray());
            // 大寫開頭多半是人名或專有名詞，只有非常接近某個字時才提示
            if (char.IsUpper(word[0])
                && (word.Length < 5 || suggestions.Length == 0 || Distance(word, suggestions[0]) > 1)) continue;

            yield return new Issue(m.Index, m.Length, m.Value, suggestions, "英文拼字",
                suggestions.Length > 0 ? "字典裡沒有這個字，可能拼錯了" : "字典裡沒有這個字，請確認拼法", IssueKind.Typo, 10);
        }
        foreach (Match m in Repeated().Matches(text))
            if (!mask[m.Index] && m.Groups[1].Value.ToLowerInvariant() is not ("that" or "had" or "bye" or "ha"))
                yield return new Issue(m.Index, m.Length, m.Value, [m.Groups[1].Value], "英文拼字", "重複的字", IssueKind.Typo, 20);
    }

    /// <summary>編輯距離，相鄰兩字母對調算一次。</summary>
    internal static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
            {
                d[i, j] = Math.Min(Math.Min(d[i - 1, j], d[i, j - 1]) + 1, d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }
}
