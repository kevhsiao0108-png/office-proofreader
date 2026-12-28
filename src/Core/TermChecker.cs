using System.Text;
using System.Text.RegularExpressions;

namespace Proofreader.Core;

/// <summary>辨別中國用語並提供台灣說法。詞表在 Data/tw_terms.tsv，可直接增修。</summary>
public sealed class TermChecker(bool certain = true, bool context = true) : IChecker
{
    /// <param name="Skip">附近出現這些詞就不提示（例如「質量」旁邊有「公斤」）。</param>
    /// <param name="Only">附近出現這些詞才提示。</param>
    sealed record Term(Regex Pattern, Suggestion[] Suggestions, string Note, string[] Skip, string[] Only, bool Certain);

    /// <param name="Cues">附近出現這些詞時，優先建議這個說法（例如「視頻會議」建議「視訊」）。</param>
    sealed record Suggestion(string Text, string[] Cues);

    static readonly Lazy<List<Term>> Terms = new(() =>
    {
        using var reader = new StreamReader(Resources.Open("tw_terms.tsv"), Encoding.UTF8);
        var list = new List<Term>();
        bool certain = true;
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith('[')) certain = line == "[確定]";
            if (line.Length == 0 || line[0] is '#' or '[') continue;
            var f = line.Split('\t');
            string cue = f.Length > 3 ? f[3] : "";
            var suggestions = f[1].Split('|').Select(x => x.Split('@')).Select(x => new Suggestion(x[0], x.Length > 1 ? x[1].Split('/') : [])).ToArray();
            list.Add(new Term(new Regex(f[0], RegexOptions.CultureInvariant), suggestions, f.Length > 2 ? f[2] : "",
                cue.StartsWith("略:") ? cue[2..].Split('/') : [], cue.StartsWith("限:") ? cue[2..].Split('/') : [], certain));
        }
        return list;
    });

    /// <summary>把比對到的詞當成一個詞的成本；約等於詞庫裡的中低頻詞。</summary>
    const double TermCost = 12;

    public static int Count => Terms.Value.Count;

    public IEnumerable<Issue> Check(string text)
    {
        var found = new List<Issue>();
        foreach (var t in Terms.Value)
        {
            if (!(t.Certain ? certain : context)) continue;
            foreach (Match m in t.Pattern.Matches(text))
            {
                string near = t.Skip.Length + t.Only.Length + t.Suggestions.Sum(s => s.Cues.Length) > 0 ? Sentence(text, m.Index, m.Length) : "";
                if (t.Skip.Any(near.Contains) || t.Only.Length > 0 && !t.Only.Any(near.Contains)) continue;
                if (t.Suggestions.Any(s => AlreadySays(text, m, s.Text))) continue;
                if (SplitsOtherWords(text, m.Index, m.Length)) continue;
                var ranked = t.Suggestions.OrderByDescending(s => s.Cues.Any(near.Contains)).Select(s => s.Text).ToArray();
                if (ranked[0] == m.Value) continue; // 依前後文，原本的說法就是對的
                var fixes = ranked.Where(s => s != m.Value).ToArray();
                found.Add(new Issue(m.Index, m.Length, m.Value, fixes, t.Certain ? "中國用語" : "中國用語（看上下文）",
                    t.Note != "" ? t.Note : $"台灣通常說「{string.Join("」或「", fixes)}」", IssueKind.Term, 25));
            }
        }
        // 「信息安全」優先於「信息」：長的詞先佔位置
        var taken = new bool[text.Length];
        foreach (var i in found.OrderByDescending(i => i.Length))
        {
            if (taken.AsSpan(i.Start, i.Length).Contains(true)) continue;
            taken.AsSpan(i.Start, i.Length).Fill(true);
            yield return i;
        }
    }

    /// <summary>原文已經是建議的說法，只是比對到其中幾個字，例如「結婚證書」裡的「結婚證」。</summary>
    static bool AlreadySays(string text, Match m, string suggestion)
    {
        int at = suggestion.Length > m.Length ? suggestion.IndexOf(m.Value, StringComparison.Ordinal) : -1;
        return at >= 0 && m.Index >= at && string.CompareOrdinal(text, m.Index - at, suggestion, 0, suggestion.Length) == 0;
    }

    /// <summary>同一句、前後各 25 字以內的文字。</summary>
    static string Sentence(string text, int start, int length)
    {
        int from = start, to = start + length;
        while (from > 0 && start - from < 25 && !IsBreak(text[from - 1])) from--;
        while (to < text.Length && to - start - length < 25 && !IsBreak(text[to])) to++;
        return text[from..to];
        static bool IsBreak(char c) => c is '。' or '！' or '？' or '；' or '\r' or '\n' or '\v' or '\a';
    }

    /// <summary>
    /// 這幾個字其實是別的詞的一部分嗎？例如「並發展」裡的「並發」、「電視頻道」裡的「視頻」。
    /// 比較兩種斷詞：把它當成一個詞，或照一般台灣詞彙來斷；後者明顯更合理且會切開它，就不提示。
    /// </summary>
    static bool SplitsOtherWords(string text, int start, int length)
    {
        const int reach = 5, maxWord = 6;
        int from = start, to = start + length;
        while (from > 0 && start - from < reach && CharUtil.IsCjk(text[from - 1])) from--;
        while (to < text.Length && to - start - length < reach && CharUtil.IsCjk(text[to])) to++;
        int n = to - from, a = start - from, b = a + length;
        var free = new double[n + 1];
        var kept = new double[n + 1]; // 不跨越詞界，且中間視為一個詞
        var prev = new int[n + 1];
        for (int i = 1; i <= n; i++)
        {
            free[i] = kept[i] = double.MaxValue;
            for (int len = 1; len <= Math.Min(maxWord, i); len++)
            {
                int s = i - len;
                double c = Lexicon.Shared.WordCost(text.AsSpan(from + s, len));
                if (free[s] + c < free[i]) (free[i], prev[i]) = (free[s] + c, s);
                if ((i <= a || s >= b) && kept[s] + c < kept[i]) kept[i] = kept[s] + c;
            }
            if (i == b) kept[i] = kept[a] + TermCost;
            else if (i > a && i < b) kept[i] = double.MaxValue / 4;
        }
        bool crosses = false;
        for (int i = n; i > 0; i = prev[i]) crosses |= prev[i] < a && i > a || prev[i] < b && i > b;
        return crosses && free[n] < kept[n];
    }
}
