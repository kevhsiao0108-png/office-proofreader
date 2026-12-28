namespace Proofreader.Core;

/// <summary>面板上的一張卡片：單一問題，或合併起來的同一類問題。</summary>
/// <param name="Key">重新檢查後仍能認出同一張卡片，用來記住展開狀態。</param>
public sealed record ReviewCard(string Key, IssueKind Kind, string Title, string Note, IReadOnlyList<Issue> Issues)
{
    /// <summary>格式規則一律合併；錯字與用語在同一個詞出現兩次以上時合併。</summary>
    public bool IsGroup => Kind == IssueKind.Rule || Issues.Count > 1;
    public int Fixable => Issues.Count(i => i.Best is not null);

    public static List<ReviewCard> Build(IEnumerable<Issue> issues, IssueKind kind) => issues.Where(i => i.Kind == kind)
        .GroupBy(i => kind == IssueKind.Rule ? $"{i.Category}|{i.Group}" : $"{i.Category}|{i.Original}|{string.Join('|', i.Suggestions)}")
        .Select(g => new ReviewCard(g.Key, kind, g.First().Group ?? (kind == IssueKind.Rule ? g.First().Category : g.First().Original), NoteOf(g.First()), g.ToList()))
        .OrderByDescending(c => kind == IssueKind.Rule ? c.Issues.Count : 0) // 規則依數量排，其他依文件順序
        .ToList();

    static string NoteOf(Issue i) => i.Category switch
    {
        "中英空格" => "中文與英文之間加一個空格（黃色是要加的位置）",
        "中數空格" => "中文與數字之間加一個空格（黃色是要加的位置）",
        "數字與單位" => "數字與單位之間加一個空格，例如 10 GB",
        "全形標點" => "半形標點改成全形標點",
        "中國用語（看上下文）" => "看上下文：" + i.Reason,
        _ => i.Reason
    };
}

/// <summary>從全文摘出問題附近的文字。</summary>
public static class Excerpt
{
    static readonly char[] Breaks = ['\r', '\n', '\v', '\a', '\f'];

    /// <summary>前後文只取同一段落，太長時用「…」表示。寬度以一個中文字為 1。</summary>
    public static (string Before, string After) Around(string text, int start, int end, double before, double after)
    {
        int left = start == 0 ? 0 : text.LastIndexOfAny(Breaks, start - 1) + 1;
        int right = text.IndexOfAny(Breaks, end);
        if (right < 0) right = text.Length;

        int from = start, to = end;
        for (double w = 0; from > left && (w += Width(text[from - 1])) <= before;) from--;
        for (double w = 0; to < right && (w += Width(text[to])) <= after;) to++;
        // 不把英文單字從中間切斷；整段都在同一個單字裡時才保留
        if (from > left) from = WordEdge(text, from, start, 1);
        if (to < right) to = WordEdge(text, to, end, -1);
        return ((from > left ? "…" : "") + Clean(text[from..start]), Clean(text[end..to]) + (to < right ? "…" : ""));
    }

    static int WordEdge(string t, int at, int stop, int step)
    {
        int k = at;
        while (k != stop && IsWord(t[k - 1]) && IsWord(t[k])) k += step;
        return k;
        static bool IsWord(char c) => char.IsAsciiLetterOrDigit(c) || c is '\'' or '’';
    }

    /// <summary>問題所在的完整句子，滑鼠停留時顯示。</summary>
    public static string Sentence(string text, int start, int end)
    {
        const int max = 150;
        int from = start, to = end;
        while (from > 0 && start - from < max && !Ends(text[from - 1])) from--;
        while (to < text.Length && to - end < max && !(to > end && Ends(text[to - 1])) && !Breaks.Contains(text[to])) to++;
        return Clean(text[from..to]).Trim();
        static bool Ends(char c) => c is '。' or '！' or '？' || Breaks.Contains(c);
    }

    public static double Width(string s) => s.Sum(Width);
    static double Width(char c) => c < 0x2000 ? 0.55 : 1;
    static string Clean(string s) => new(s.Where(c => !char.IsControl(c)).ToArray());
}
