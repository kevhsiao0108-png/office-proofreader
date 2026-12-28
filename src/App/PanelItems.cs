using System.ComponentModel;
using Proofreader.Core;

namespace Proofreader.App;

/// <summary>面板上的一張卡片。滑鼠移過去就選取，選取的那張按鈕用實心顯示。</summary>
public abstract class CardItem(ReviewCard card) : INotifyPropertyChanged
{
    bool _selected;
    public event PropertyChangedEventHandler? PropertyChanged;
    public ReviewCard Card { get; } = card;
    public string Title => Show(Card.Title);
    public string Note => Card.Note;
    public IReadOnlyList<FixOption> Options { get; protected init; } = [];
    /// <summary>放不下的其他建議，收在「▾」選單裡。</summary>
    public IReadOnlyList<FixOption> Others { get; protected init; } = [];
    public bool HasOthers => Others.Count > 0;
    /// <summary>錯字只直接列出最可能的一個；用語有兩種說法、而且一行放得下時兩個都列。</summary>
    protected int Inline => Card.Kind == IssueKind.Term && Excerpt.Width(string.Concat(Card.Issues[0].Suggestions.Take(2))) <= 4 ? 2 : 1;
    public string OthersSpoken => $"「{Card.Title}」的其他建議";
    public string Spoken => $"{Card.Title}，{Card.Note}";
    public string IgnoreSpoken => $"忽略「{Card.Title}」";
    public string DictionarySpoken => $"把「{Card.Title}」加入字典";
    protected bool CanAddWord => Card.Kind != IssueKind.Rule && Card.Issues[0].Length > 1;
    public bool ShowDictionary => CanAddWord && (IsSelected || Card.IsGroup);
    public bool IsSelected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            PropertyChanged?.Invoke(this, new(nameof(IsSelected)));
            PropertyChanged?.Invoke(this, new(nameof(ShowDictionary)));
        }
    }

    public static string Show(string s) => s.Replace(' ', '␣');
}

/// <summary>一個建議按鈕；Issues 是按下去會改到的地方，Value 為 null 時各自套用第一個建議。</summary>
public sealed record FixOption(CardItem Card, IReadOnlyList<Issue> Issues, string? Value, string Label, string Hint, string Spoken, bool First = true, bool Visible = true)
{
    public static List<FixOption> For(CardItem item, bool canApply)
    {
        var card = item.Card;
        int n = card.Issues.Count;
        return card.Issues[0].Suggestions.Select((s, i) => new FixOption(item, card.Issues, s,
            canApply ? CardItem.Show(s) : $"複製「{CardItem.Show(s)}」", !canApply ? "複製到剪貼簿" : n > 1 ? $"點一下，{n} 處全部改" : "點一下就改",
            canApply ? $"把{(n > 1 ? $" {n} 處" : "")}「{card.Title}」改成「{s}」" : $"複製「{s}」", i == 0)).ToList();
    }
}

public sealed class SingleCard : CardItem
{
    public Issue Issue => Card.Issues[0];
    public string Original => Show(Issue.Original);
    public string Before { get; }
    public string After { get; }
    public string Sentence { get; }

    public SingleCard(ReviewCard card, string text, bool canApply) : base(card)
    {
        var all = FixOption.For(this, canApply);
        (Options, Others) = (all.Take(Inline).ToList(), all.Skip(Inline).ToList());
        // 一行大約放得下 15 個字；放不下時會自動換行
        double room = 14.5 - Excerpt.Width(Original) - Options.Sum(o => Excerpt.Width(o.Label) + 1.8) - (HasOthers ? 1.5 : 0);
        double each = Math.Min(room / 2, 7);
        (Before, After) = Excerpt.Around(text, Issue.Start, Issue.End, Math.Max(each, 4), Math.Max(each, 3));
        Sentence = Excerpt.Sentence(text, Issue.Start, Issue.End) + "\n（點一下，在文件中選取）";
    }
}

/// <summary>合併卡片裡的一處，只標出真正不同的字。</summary>
public sealed class RowItem
{
    public Issue Issue { get; }
    public string Before { get; }
    public string Old { get; }
    public string New { get; } = "";
    public string After { get; }
    public bool ShowSpace { get; }
    public string Sentence { get; }
    public bool ShowAction { get; }
    public string ActionLabel { get; }
    public string ActionHint { get; }
    public string IgnoreSpoken { get; }

    public RowItem(Issue issue, string text, bool canApply)
    {
        Issue = issue;
        bool rule = issue.Kind == IssueKind.Rule;
        var e = rule && issue.Best is { } best ? TextEdit.Minimal(issue.Start, issue.Original, best) : new TextEdit(issue.Start, issue.Original, "");
        ShowSpace = e is { Old: "", New: " " };
        Old = CardItem.Show(e.Old);
        if (!ShowSpace) New = CardItem.Show(e.New);
        (Before, After) = Excerpt.Around(text, e.Start, e.Start + e.Old.Length, 6, 6);
        Sentence = Excerpt.Sentence(text, issue.Start, issue.End) + "\n（點一下，在文件中選取）";
        // 規則的每一處都是同樣的改法，用上方按鈕一次修正；不能直接修改的程式才提供複製
        ShowAction = issue.Best is not null && rule != canApply;
        ActionLabel = canApply ? "改" : "複製";
        ActionHint = canApply ? $"只把這一處改成「{issue.Best}」" : $"複製「{issue.Best}」";
        IgnoreSpoken = $"忽略這一處：{Before}{Old}{After}";
    }
}

public sealed class GroupCard : CardItem
{
    public bool IsRule => Card.Kind == IssueKind.Rule;
    public bool IsWord => !IsRule;
    public string CountText => $"　{Card.Issues.Count} 處";
    public IReadOnlyList<RowItem> Rows { get; }
    public FixOption FixAll { get; }
    public string Arrow => Rows.Count > 0 ? "▲" : "▼";
    public string ArrowSpoken => Rows.Count > 0 ? $"收合「{Card.Title}」" : $"展開「{Card.Title}」";
    public bool HasMore => Rows.Count < Card.Issues.Count && (IsWord || Rows.Count > 0);
    public string MoreLabel => $"再看其他 {Card.Issues.Count - Rows.Count} 處 ▼";
    public bool ShowFooter => HasMore || CanAddWord;

    /// <param name="shown">要列出幾處；0 代表收合。</param>
    public GroupCard(ReviewCard card, string text, bool canApply, int shown) : base(card)
    {
        Rows = card.Issues.Take(shown).Select(i => new RowItem(i, text, canApply)).ToList();
        if (IsWord)
        {
            var all = FixOption.For(this, canApply);
            (Options, Others) = (all.Take(Inline).ToList(), all.Skip(Inline).ToList());
        }
        FixAll = new(this, card.Issues, null, $"修正這 {card.Fixable} 處", "", $"修正「{card.Title}」這 {card.Fixable} 處", Visible: IsRule && canApply && card.Fixable > 0);
    }
}
