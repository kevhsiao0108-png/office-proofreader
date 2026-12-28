namespace Proofreader.Core;

public enum IssueKind { Typo, Term, Rule }

/// <summary>檢查到的一個問題。Start/Length 是在被檢查文字中的位置；Length 可為 0（純插入）。Group 是合併顯示時的名稱，沒有就用類別。</summary>
public sealed record Issue(
    int Start, int Length, string Original, IReadOnlyList<string> Suggestions,
    string Category, string Reason, IssueKind Kind, int Priority = 0, string? Group = null)
{
    public int End => Start + Length;
    public string? Best => Suggestions.Count > 0 ? Suggestions[0] : null;

    public bool Overlaps(Issue o) =>
        Length == 0 || o.Length == 0
            ? Start < o.End && o.Start < End || Start == o.Start && Length == o.Length
            : Start < o.End && o.Start < End;
}

public interface IChecker
{
    IEnumerable<Issue> Check(string text);
}
