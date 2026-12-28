namespace Proofreader.Core;

public interface IDocumentSource
{
    string Name { get; }
    string Text { get; }
    string? Notice { get; }
    bool CanApply { get; }
    /// <summary>套用修改，傳回每一筆是否成功。checkedText 會隨成功的修改更新。</summary>
    IReadOnlyList<bool> Apply(IReadOnlyList<TextEdit> edits, string checkedText);
    void Select(int start, int length, string checkedText);
}

/// <summary>桌面版 Word 與傳統版 Outlook。用 COM 晚期繫結，不綁定 Office 版本。</summary>
public sealed class WordSource : IDocumentSource
{
    readonly dynamic _window, _document;
    readonly dynamic _scope;
    readonly bool _whole;
    int _drift; // 上一次「文件位置 − 文字位置」的差，通常可以直接沿用

    public string Name { get; }
    public string Text { get; }
    public string? Notice { get; }
    public bool CanApply => true;

    public WordSource(object window, string app)
    {
        _window = window;
        _document = _window.Document;
        dynamic selection = _window.Selection;
        const int normalSelection = 2;
        _whole = !((int)selection.Type == normalSelection && (int)selection.End > (int)selection.Start);
        _scope = _whole ? _document.Content : selection.Range;
        Name = app + (_whole ? "" : "（選取範圍）");
        Text = (string?)_scope.Text ?? "";
        try
        {
            if ((bool)_document.TrackRevisions || (int)_document.Revisions.Count > 0)
                Notice = "這份文件有追蹤修訂。已刪除的文字也可能被檢查到，建議先把檢視切換成「無標記」。";
        }
        catch { /* Outlook 的編輯器不一定支援，不影響檢查 */ }
    }

    dynamic Scope => _whole ? _document.Content : _scope;

    static dynamic Slice(dynamic scope, int from, int to)
    {
        dynamic r = scope.Duplicate;
        r.SetRange(from, to);
        return r;
    }

    static string TextOf(dynamic scope, int from, int to) => from >= to ? "" : (string?)Slice(scope, from, to).Text ?? "";

    public IReadOnlyList<bool> Apply(IReadOnlyList<TextEdit> edits, string checkedText)
    {
        var results = new List<bool>();
        dynamic? undo = null;
        try { undo = _window.Application.UndoRecord; undo.StartCustomRecord("文字校對"); } catch { undo = null; }
        try
        {
            foreach (var e in edits)
            {
                bool ok = ApplyOne(e, checkedText);
                if (ok) checkedText = string.Concat(checkedText.AsSpan(0, e.Start), e.New, checkedText.AsSpan(e.Start + e.Old.Length));
                results.Add(ok);
            }
        }
        finally { try { undo?.EndCustomRecord(); } catch { } }
        return results;
    }

    bool ApplyOne(TextEdit e, string checkedText)
    {
        dynamic scope = Scope;
        string current = (string?)scope.Text ?? "";
        int offset = TextLocator.Find(current, checkedText, e);
        if (offset < 0) return false;
        if (e.Old.Length > 0)
        {
            int p = Locate(scope, offset, e.Old);
            if (p < 0) return false;
            Slice(scope, p, p + e.Old.Length).Text = e.New;
            return true;
        }

        // 純插入：貼著中文那一側插入，避免把空格塞進超連結裡
        bool afterFirst = offset > 0 && CharUtil.IsCjk(current[offset - 1]);
        return afterFirst ? InsertAfter() || InsertBefore() : InsertBefore() || InsertAfter();

        bool InsertAfter()
        {
            int p = offset > 0 ? Locate(scope, offset - 1, current.Substring(offset - 1, 1)) : -1;
            if (p >= 0) Slice(scope, p, p + 1).InsertAfter(e.New);
            return p >= 0;
        }
        bool InsertBefore()
        {
            int p = offset < current.Length ? Locate(scope, offset, current.Substring(offset, 1)) : -1;
            if (p >= 0) Slice(scope, p, p + 1).InsertBefore(e.New);
            return p >= 0;
        }
    }

    /// <summary>找出文字第 offset 個字在文件中的位置，並確認那裡的內容就是 expected；對不上就回傳 -1。</summary>
    int Locate(dynamic scope, int offset, string expected)
    {
        int start = scope.Start, end = scope.End;
        Func<int, int> textLength = p => TextOf(scope, start, p).Length;
        int hint = start + offset + _drift;
        if (hint >= start && hint + expected.Length <= end && TextOf(scope, hint, hint + expected.Length) == expected && textLength(hint) == offset) return hint;
        foreach (int p in TextLocator.Positions(offset, start, end, textLength))
        {
            if (TextOf(scope, p, p + expected.Length) != expected) continue;
            _drift = p - start - offset;
            return p;
        }
        return -1;
    }

    public void Select(int start, int length, string checkedText)
    {
        dynamic scope = Scope;
        string old = checkedText.Substring(start, length), current = (string?)scope.Text ?? "";
        int offset = TextLocator.Find(current, checkedText, new TextEdit(start, old, old));
        int p = offset < 0 ? -1 : Locate(scope, offset, old);
        if (p < 0) return;
        dynamic r = Slice(scope, p, p + length);
        r.Select();
        try { _window.ScrollIntoView(r, true); } catch { }
    }
}
