using Proofreader.Core;

namespace Tests;

public class ReviewTests
{
    static string Run(string text, IEnumerable<TextEdit> edits) =>
        edits.Aggregate(text, (t, e) => { Assert.Equal(e.Old, t.Substring(e.Start, e.Old.Length)); return t[..e.Start] + e.New + t[(e.Start + e.Old.Length)..]; });

    [Theory]
    [InlineData("您好,\r附件是Q3營收報告(初稿)，大小約10GB。我們用Word寫。")]
    [InlineData("用A寫B做C，謝謝。。 再見")]
    public void 全部規則一次修完並能完整復原(string text)
    {
        var s = new ReviewSession(text, new ProofEngine(new Settings()));
        var edits = s.BulkEdits(s.Issues.Where(i => i.Kind == IssueKind.Rule));
        string after = Run(text, edits);
        Assert.DoesNotContain(new ProofEngine(new Settings()).Check(after), i => i.Kind == IssueKind.Rule);
        Assert.Equal(text, Run(after, ReviewSession.Inverse(edits)));
    }

    [Fact]
    public void 復原時其中一處失敗不影響其他處()
    {
        string text = "甲A乙B丙";
        TextEdit[] applied = [new(4, "", " "), new(2, "", " "), new(1, "", " ")]; // 由後往前
        string after = Run(text, applied);
        var undo = ReviewSession.Inverse(applied);
        Assert.Equal("甲A 乙B丙", Run(after, [undo[0], undo[2]]));
    }

    [Fact]
    public void 同位置先取代再插入也能復原()
    {
        TextEdit[] applied = [new(1, "g", "G"), new(1, "", " ")];
        Assert.Equal("用 Git", Run("用git", applied));
        Assert.Equal("用git", Run("用 Git", ReviewSession.Inverse(applied)));
    }

    [Fact]
    public void 忽略後可以取消()
    {
        var s = new ReviewSession("用戶很多，用戶很好。", new ProofEngine(new Settings()));
        int n = s.Issues.Count;
        Assert.Equal(2, n);
        var keys = s.Ignore(s.Issues);
        s.Recheck();
        Assert.Empty(s.Issues);
        s.Unignore(keys);
        s.Recheck();
        Assert.Equal(n, s.Issues.Count);
    }

    [Fact]
    public void 同一個詞與同類規則合併成一張()
    {
        var settings = new Settings { CustomRules = { new() { Find = "客戶", Replace = "貴賓" }, new() { Find = "內部機密" } } };
        var s = new ReviewSession("用戶A說,用戶B說,软件。客戶、客戶、內部機密", new ProofEngine(settings));
        var terms = ReviewCard.Build(s.Issues, IssueKind.Term);
        Assert.Equal([2, 1], terms.Select(c => c.Issues.Count));
        Assert.StartsWith("看上下文：", terms[0].Note);
        var rules = ReviewCard.Build(s.Issues, IssueKind.Rule);
        Assert.All(rules, c => Assert.True(c.IsGroup));
        Assert.Contains(rules, c => c.Title == "全形標點" && c.Issues.Count == 2);
        Assert.Contains(rules, c => c.Title == "客戶 → 貴賓" && c.Fixable == 2);
        Assert.Contains(rules, c => c.Title == "內部機密" && c.Fixable == 0);
        Assert.Equal(2, Run2(s, terms[0]));
        static int Run2(ReviewSession s, ReviewCard c) => s.BulkEdits(c.Issues, "使用者").Count;
    }

    [Theory]
    [InlineData("第一段。\r這個軟件以經部署完成，操作影片放在這裡", "以經", 5, 5, "這個軟件", "部署完成，…")]
    [InlineData("一二三四五六七八錯九", "錯", 3, 3, "…六七八", "九")]
    [InlineData("Please definately check the budget", "definately", 5, 5, "Please ", " check …")]
    [InlineData("錯", "錯", 5, 5, "", "")]
    public void 前後文只取同一段且不切斷英文(string text, string word, double b, double a, string before, string after)
    {
        int at = text.IndexOf(word);
        Assert.Equal((before, after), Excerpt.Around(text, at, at + word.Length, b, a));
    }

    [Fact]
    public void 完整句子()
    {
        string t = "前一句。這個軟件以經部署完成，很好。下一句。\r下一段";
        Assert.Equal("這個軟件以經部署完成，很好。", Excerpt.Sentence(t, t.IndexOf("以經"), t.IndexOf("以經") + 2));
    }
}
