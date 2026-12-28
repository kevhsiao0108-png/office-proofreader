using Proofreader.Core;

namespace Tests;

public class TermTests
{
    static List<Issue> Terms(string text, Settings? s = null) =>
        new ProofEngine(s ?? new Settings()).Check(text).Where(i => i.Kind == IssueKind.Term).ToList();

    [Theory]
    [InlineData("請觀看視頻", "視頻", "影片")]
    [InlineData("請觀看视频", "视频", "影片")]
    [InlineData("复杂的数据库", "数据库", "資料庫")]
    [InlineData("這個軟件", "軟件", "軟體")]
    [InlineData("加強信息安全", "信息安全", "資訊安全")]
    [InlineData("請項目經理確認", "項目經理", "專案經理")]
    [InlineData("存到U盤裡", "U盤", "隨身碟")]
    [InlineData("產品支持藍牙", "支持", "支援")]
    [InlineData("這個产品質量很好", "产品質量", "產品品質")]
    public void 辨別中國用語(string text, string word, string fix) =>
        Assert.Contains(Terms(text), i => i.Original == word && i.Suggestions.Contains(fix));

    [Theory]
    [InlineData("電視頻道與衛視頻率")]
    [InlineData("國內存款利率，他抓手機")]
    [InlineData("核對標準與多數組織")]
    [InlineData("官網關閉，官網卡住")]
    [InlineData("這封信息息相關")]
    [InlineData("在線上開會，使用戶外設備")]
    [InlineData("簡短信件，相同比例")]
    [InlineData("感謝您的支持，方案已順利通過，水平線")]
    [InlineData("以後在這裡面談，王后與皇后，拮据")]
    public void 台灣正常文字不誤報(string text) => Assert.Empty(Terms(text));

    [Theory]
    [InlineData("明天用視頻聊天討論", "視頻", "視訊")]
    [InlineData("把視頻上傳到雲端", "視頻", "影片")]
    [InlineData("收到您的信息後回覆", "信息", "訊息")]
    [InlineData("這份信息不完整", "信息", "資訊")]
    [InlineData("拓展海外渠道", "渠道", "通路")]
    [InlineData("請投遞簡歷", "簡歷", "履歷")]
    public void 依前後文決定首選建議(string text, string word, string first) =>
        Assert.Equal(first, Terms(text).Single(i => i.Original == word).Best);

    [Theory]
    [InlineData("太陽的質量約為地球的三十三萬倍")]
    [InlineData("請向承辦窗口領取申請表")]
    [InlineData("這道菜的菜單由主廚設計")]
    [InlineData("申請程序請參考附件")]
    [InlineData("股票代碼請填在第二欄")]
    [InlineData("他今年高考及格，分發到市政府")]
    [InlineData("期中考試安排在十一月")]
    [InlineData("他們有結婚證書，在全屏東都有分店")]
    [InlineData("步道全長三千公尺，他的個性很招人嫌")]
    public void 前後文說明是台灣用法就不提示(string text) => Assert.Empty(Terms(text));

    [Fact]
    public void 簡體字依前後文換字()
    {
        Assert.Equal("頭髮", Terms("头发").Single().Best);
        Assert.Equal("發", Terms("发展").Single().Best);
        Assert.Equal("請確認", Terms("请确认").Single().Best);
    }

    [Fact]
    public void 可分別關閉也可加入字典()
    {
        Assert.Empty(Terms("視頻", new Settings { CheckTerms = false }));
        Assert.Empty(Terms("質量很好", new Settings { CheckContextTerms = false }));
        Assert.Empty(Terms("请", new Settings { CheckSimplified = false }));
        Assert.Empty(Terms("視頻", new Settings { Dictionary = ["視頻"] }));
        Assert.True(Settings.FromJson("{}").CheckTerms); // 0.1 版的規則檔升級後預設開啟
    }

    [Fact]
    public void 建議不會又被當成中國用語()
    {
        // 確定級的建議再檢查一次，不可出現同級的新問題（避免來回打轉）
        var checker = new TermChecker(true, false);
        foreach (string word in new[] { "視頻", "信息", "默認", "服務器", "激活", "網絡", "打印", "存儲", "渠道商", "卸載", "屏幕", "短信", "質量管理" })
            foreach (var i in checker.Check(word)) foreach (var s in i.Suggestions) Assert.Empty(checker.Check(s));
    }
}

public class DockTests
{
    static ScreenArea S(string name, bool primary, int l, int t, int r, int b) => new(name, primary, new(l, t, r, b), new(l, t, r, b - 40));

    [Theory]
    [InlineData(1920, 1080, 46)]
    [InlineData(3840, 2160, 92)]
    [InlineData(2880, 1800, 69)]
    public void 單螢幕貼齊右緣(int w, int h, int size)
    {
        var (s, d) = DockPosition.Resolve([S("A", true, 0, 0, w, h)], null);
        var (x, y) = d.Place(s, size, size);
        Assert.Equal(w, x + size);
        Assert.InRange(y, h / 2, h - 40 - size);
    }

    [Fact]
    public void 雙螢幕不會停在兩個螢幕中間()
    {
        ScreenArea[] rightSide = [S("A", true, 0, 0, 1920, 1080), S("B", false, 1920, 0, 3840, 1080)];
        var (s, d) = DockPosition.Resolve(rightSide, null);
        Assert.Equal(0, d.Place(s, 46, 46).X);
        ScreenArea[] leftSide = [S("A", true, 0, 0, 1920, 1080), S("B", false, -1920, 0, 0, 1080)];
        (s, d) = DockPosition.Resolve(leftSide, null);
        Assert.Equal(1920 - 46, d.Place(s, 46, 46).X);
    }

    [Fact]
    public void 拖曳後吸附較近的邊並可還原()
    {
        var b = S("B", false, 1920, 0, 3840, 1080);
        var d = DockPosition.Snap(b, 3500, 300, 46, 46);
        Assert.True(d.Right);
        Assert.Equal((3840 - 46, 300), d.Place(b, 46, 46));
        Assert.False(DockPosition.Snap(b, 2000, 300, 46, 46).Right);
        Assert.Equal("A", DockPosition.Resolve([S("A", true, 0, 0, 1920, 1080)], d).Screen.Name); // 螢幕拔掉
    }

    static readonly ScreenArea[] Two = [S("A", true, 0, 0, 1920, 1080), S("B", false, 1920, 0, 3840, 1080)];

    [Fact]
    public void 每個螢幕都能選左側或右側()
    {
        var one = DockPosition.Choices([Two[0]], 0.3);
        Assert.Equal(["左側", "右側"], one.Select(c => c.Label));
        Assert.Equal([0, 1920 - 46], one.Select(c => c.Dock.Place(Two[0], 46, 46).X));
        var both = DockPosition.Choices(Two, 0.3);
        Assert.Equal(["螢幕 1（主螢幕）左側", "螢幕 1（主螢幕）右側", "螢幕 2　左側", "螢幕 2　右側"], both.Select(c => c.Label));
        Assert.Equal([0, 1920 - 46, 1920, 3840 - 46], both.Select(c => { var (s, d) = DockPosition.Resolve(Two, c.Dock); return d.Place(s, 46, 46).X; }));
    }

    [Theory]
    [InlineData(1870, "A", true)]  // 靠近右緣
    [InlineData(1925, "A", true)]  // 稍微拖過頭
    [InlineData(2100, "B", false)] // 確實拖到第二個螢幕
    [InlineData(3700, "B", true)]
    [InlineData(100, "A", false)]
    public void 雙螢幕拖到相接處停在原螢幕右側(int x, string screen, bool right)
    {
        var at = x + 23 < 1920 ? Two[0] : Two[1];
        var d = DockPosition.Drop(Two, Two[0], at, x, 300, 46, 46);
        Assert.Equal((screen, right), (d.Screen, d.Right));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void 螢幕編號改變後仍記得左右側(bool right)
    {
        var (s, d) = DockPosition.Resolve(Two, new DockPosition("舊編號", right, 0.4));
        Assert.Equal(("A", right, 0.4), (s.Name, d.Right, d.Ratio));
    }
}
