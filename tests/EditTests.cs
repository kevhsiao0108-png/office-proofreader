using System.Text;
using Proofreader.Core;

namespace Tests;

public class EditTests
{
    [Theory]
    [InlineData("用W", "用 W", 11, "", " ")]
    [InlineData("因該", "應該", 10, "因", "應")]
    [InlineData("的的", "的", 11, "的", "")]
    public void 只改真正不同的字(string a, string b, int start, string old, string @new) =>
        Assert.Equal(new TextEdit(start, old, @new), TextEdit.Minimal(10, a, b));

    [Fact]
    public void 文件被改過仍能找到位置()
    {
        string before = "第一段文字內容。這個問題因該可以解決，謝謝大家。";
        var e = TextEdit.Minimal(before.IndexOf("因該"), "因該", "應該");
        string after = "使用者在前面插入一些字。" + before;
        Assert.Equal(after.IndexOf("因該"), TextLocator.Find(after, before, e));
    }

    [Fact]
    public void 找不到或不確定就放棄()
    {
        string before = "這個問題因該可以解決，謝謝大家。";
        var e = TextEdit.Minimal(before.IndexOf("因該"), "因該", "應該");
        Assert.Equal(-1, TextLocator.Find("這個問題應該可以解決，謝謝大家。", before, e));
        Assert.Equal(-1, TextLocator.Find(before + before, before, e)); // 出現兩次
        Assert.Equal(-1, TextLocator.Find("別的字因該", "因該", TextEdit.Minimal(0, "因該", "應該")));
    }

    /// <summary>模擬 Word：表格儲存格結尾佔 1 個位置、但文字是兩個字元；隱藏的欄位代碼佔位置、但沒有文字。</summary>
    [Fact]
    public void 表格與欄位後面的位置換算()
    {
        string[] cells = ["甲", "\r\a", "乙", "\r\a", "", "", "", "因", "該", "好"];
        const int start = 5;
        int Length(int pos) => string.Concat(cells[..(pos - start)]).Length;
        string text = string.Concat(cells);
        int offset = text.IndexOf("因該");
        Assert.Contains(start + 7, TextLocator.Positions(offset, start, start + cells.Length, Length));
    }

    [Fact]
    public void 一般文字直接換算()
    {
        Assert.Equal(3, TextLocator.Positions(3, 0, 10, p => p).First());
    }
}
