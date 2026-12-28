using Proofreader.Core;

namespace Tests;

// 模擬 Word 物件模型：每個「位置」對應一段文字。
// 表格儲存格結尾 = 1 個位置、2 個字元；欄位（超連結）代碼 = 佔位置、但沒有文字。
public class FakeDoc
{
    public List<string> Cells = [];
    public bool TrackRevisions => false;
    public FakeRevisions Revisions { get; } = new();
    public FakeRange Content => new(this, 0, Cells.Count);
    public string Text => string.Concat(Cells);

    public FakeDoc Add(string s) { Cells.AddRange(s.Select(c => c.ToString())); return this; }
    public FakeDoc EndCell() { Cells.Add("\r\a"); return this; }
    public FakeDoc Link(string shown) { Cells.AddRange(Enumerable.Repeat("", 12)); Add(shown); Cells.Add(""); return this; }
}
public class FakeRevisions { public int Count => 0; }
public class FakeRange(FakeDoc doc, int start, int end)
{
    public int Start => start;
    public int End => end;
    public int Type => 2;
    public FakeRange Duplicate => new(doc, start, end);
    public FakeRange Range => Duplicate;
    public void SetRange(int a, int b) { start = Math.Clamp(a, 0, doc.Cells.Count); end = Math.Clamp(b, start, doc.Cells.Count); }
    public string? Text
    {
        get => start == end ? null : string.Concat(doc.Cells[start..end]);
        set { doc.Cells.RemoveRange(start, end - start); doc.Cells.InsertRange(start, value!.Select(c => c.ToString())); }
    }
    public void InsertAfter(string s) => doc.Cells.InsertRange(end, s.Select(c => c.ToString()));
    public void InsertBefore(string s) => doc.Cells.InsertRange(start, s.Select(c => c.ToString()));
    public void Select() => Selected = Text;
    public static string? Selected;
}
public class FakeWindow(FakeDoc doc, int a = 0, int b = 0)
{
    public FakeDoc Document => doc;
    public FakeRange Selection => new(doc, a, b);
}

public class WordSourceTests
{
    static readonly ProofEngine Engine = new(new Settings());

    static (WordSource, ReviewSession) Open(FakeDoc d, int a = 0, int b = 0)
    {
        var w = new WordSource(new FakeWindow(d, a, b), "Word");
        return (w, new ReviewSession(w.Text, Engine));
    }

    static void ApplyAll(WordSource w, ReviewSession s)
    {
        for (int round = 0; round < 5; round++)
        {
            var edits = s.BulkEdits(s.Issues);
            if (edits.Count == 0) return;
            var ok = w.Apply(edits, s.Text);
            Assert.All(ok, Assert.True);
            foreach (var e in edits) s.Commit(e);
            s.Recheck();
        }
    }

    [Fact]
    public void 表格與超連結文件全部套用()
    {
        var d = new FakeDoc().Add("使用Word撰寫,因該可以").EndCell().Add("請在次確認").EndCell().EndCell()
            .Add("詳見").Link("https://example.com/a").Add("這個網址，做的很好\r");
        var (w, s) = Open(d);
        ApplyAll(w, s);
        Assert.Equal("使用 Word 撰寫，應該可以\r\a請再次確認\r\a\r\a詳見 https://example.com/a 這個網址，做得很好\r", d.Text);
        Assert.Equal(d.Text, s.Text);
        int link = d.Cells.IndexOf("");
        Assert.Equal(" ", d.Cells[link - 1]);                    // 空格在超連結外面
        Assert.Equal(" ", d.Cells[d.Cells.LastIndexOf("") + 1]);
    }

    [Fact]
    public void 只檢查並修改選取範圍()
    {
        var d = new FakeDoc().Add("第一句因該不改。").EndCell().Add("第二句因該要改。");
        var (w, s) = Open(d, 9, d.Cells.Count);
        Assert.Equal("Word（選取範圍）", w.Name);
        ApplyAll(w, s);
        Assert.Equal("第一句因該不改。\r\a第二句應該要改。", d.Text);
    }

    [Fact]
    public void 使用者改稿後仍改對位置或拒絕修改()
    {
        var d = new FakeDoc().Add("這是文件的第一段內容。這個問題因該可以解決，謝謝大家的協助。\r");
        var (w, s) = Open(d);
        var edits = s.BulkEdits(s.Issues);
        d.Content.InsertBefore("新加的開頭。");
        Assert.True(w.Apply(edits, s.Text).Single());
        Assert.Contains("新加的開頭。這是文件的第一段內容。這個問題應該可以", d.Text);

        string before = d.Text;
        Assert.False(w.Apply(edits, s.Text).Single()); // 已經改過，不可重複套用
        Assert.Equal(before, d.Text);
    }

    [Fact]
    public void 全部套用後可以復原_期間改稿也不會改錯位置()
    {
        FakeDoc New() => new FakeDoc().Add("使用Word撰寫,因該可以。。").EndCell().Add("詳見").Link("https://example.com/a").Add("這個網址，做的很好\r");
        foreach (bool typed in new[] { false, true })
        {
            var d = New();
            string before = d.Text;
            var (w, s) = Open(d);
            var edits = s.BulkEdits(s.Issues);
            Assert.True(edits.Count > 4);
            Assert.All(w.Apply(edits, s.Text), Assert.True);
            foreach (var e in edits) s.Commit(e);
            Assert.NotEqual(before, d.Text);
            if (typed) d.Content.InsertBefore("後來加的字。");
            Assert.All(w.Apply(ReviewSession.Inverse(edits), s.Text), Assert.True);
            Assert.Equal((typed ? "後來加的字。" : "") + before, d.Text);
        }
    }

    [Fact]
    public void 在文件中選取問題文字()
    {
        var d = new FakeDoc().Add("表格").EndCell().Add("這裡因該修改");
        var (w, s) = Open(d);
        w.Select(s.Issues[0].Start, s.Issues[0].Length, s.Text);
        Assert.Equal("因該", FakeRange.Selected);
    }
}
