using System.Diagnostics;
using Proofreader.Core;

namespace Tests;

public class CheckerTests
{
    /// <summary>反覆套用所有建議，得到最後的文字。</summary>
    static string Fix(string text, Settings? s = null)
    {
        var session = new ReviewSession(text, new ProofEngine(s ?? new Settings()));
        for (int round = 0; round < 5; round++)
        {
            var edits = session.BulkEdits(session.Issues);
            if (edits.Count == 0) break;
            foreach (var e in edits)
            {
                Assert.Equal(e.Old, session.Text.Substring(e.Start, e.Old.Length));
                session.Commit(e);
            }
            session.Recheck();
        }
        return session.Text;
    }

    [Theory]
    [InlineData("請稍為等候專人服務", "請稍微等候專人服務")]
    [InlineData("雙方一但簽約即生效", "雙方一旦簽約即生效")]
    [InlineData("佔三分之一但不及三分之二", "佔三分之一但不及三分之二")]
    [InlineData("這個問題因該已經解決", "這個問題應該已經解決")]
    [InlineData("我們以經完成測試", "我們已經完成測試")]
    [InlineData("請您在次確認內容", "請您再次確認內容")]
    [InlineData("這份報告做的很好", "這份報告做得很好")]
    [InlineData("稍後在跟您報告", "稍後再跟您報告")]
    [InlineData("全家陷入火海，燒得面目全飛", "全家陷入火海，燒得面目全非")]
    [InlineData("團隊再接再勵", "團隊再接再厲")]
    [InlineData("詳見付件", "詳見附件")]
    public void 中文錯字(string wrong, string right) => Assert.Equal(right, Fix(wrong));

    [Theory]
    [InlineData("在一次會議中，他提到在次日交貨")]
    [InlineData("他做的很多事情都很重要")]
    [InlineData("需支付件數費用，已及時通知，已免費提供")]
    [InlineData("台積電與聯發科將於明年第一季公布財報，並請法務部門協助審閱相關條款。")]
    [InlineData("為提升客戶滿意度，行銷部規劃舉辦三場線上研討會，主題涵蓋數位轉型、資訊安全與永續發展。")]
    [InlineData("如有任何疑問，歡迎與財務部陳小姐聯繫。林志明先生將擔任新任專案經理。")]
    [InlineData("請使用 Microsoft Word 開啟檔案，金額為 5,000 元，時間 10:30。")]
    [InlineData("Please see https://example.com/a,b.pdf or email kevin.x@example.com for v2.0 details.")]
    [InlineData("GitHub, iPhone and NASA aren't typos. Mr. Hsiao met Ms. Chen online.")]
    public void 正確文字不誤報(string text) => Assert.Empty(new ProofEngine(new Settings()).Check(text));

    [Theory]
    [InlineData("I recieved the the docment.", "I received the document.")]
    [InlineData("Definately seperate", "Definitely separate")]
    public void 英文拼字(string wrong, string right) => Assert.Equal(right, Fix(wrong));

    [Theory]
    [InlineData("使用Word寫B2B合約", "使用 Word 寫 B2B 合約")]
    [InlineData("容量10GB以上", "容量10 GB 以上")]
    [InlineData("你好,世界.", "你好，世界。")]
    [InlineData("使用Word,然後存檔", "使用 Word，然後存檔")]
    [InlineData("報告(初稿)完成", "報告（初稿）完成")]
    [InlineData("型號ＡＢ１２", "型號 AB12")]
    [InlineData("你好， 世界。。", "你好，世界。")]
    [InlineData("第一行\r第二行.\r", "第一行\r第二行。\r")]
    [InlineData("支援5G網路", "支援 5G 網路")]
    public void 格式規則(string wrong, string right) => Assert.Equal(right, Fix(wrong));

    [Fact]
    public void 中文與數字空格預設關閉可開啟()
    {
        Assert.Equal("共3個", Fix("共3個"));
        Assert.Equal("共 3 個", Fix("共3個", new Settings { BuiltIn = { ["space-cjk-digit"] = true } }));
    }

    [Fact]
    public void 自訂規則()
    {
        var s = new Settings
        {
            CustomRules =
            [
                new() { Find = "台積", Replace = "台積電" },
                new() { Find = "Github", Replace = "GitHub" },
                new() { Find = @"第(\d+)季", Replace = "Q$1", IsRegex = true },
                new() { Find = "內部機密", Replace = "" },
                new() { Find = "關閉的規則", Replace = "X", Enabled = false },
                new() { Find = "(壞掉", Replace = "X", IsRegex = true },
            ]
        };
        Assert.Equal("台積電與台積電的 GitHub，Q3 內部機密 關閉的規則", Fix("台積與台積電的 Github，第3季 內部機密 關閉的規則", s));
        var engine = new ProofEngine(s);
        Assert.Empty(engine.Check("內部機密").Single().Suggestions);
        Assert.Single(engine.Warnings);
    }

    [Fact]
    public void 個人字典與忽略()
    {
        Assert.Empty(new ProofEngine(new Settings { Dictionary = ["Zentiko", "zorbly"] }).Check("zorbly zentiko"));
        var session = new ReviewSession("我們以經完成，他們以經離開", new ProofEngine(new Settings()));
        Assert.Equal(2, session.Issues.Count);
        session.Ignore(session.Issues[0]);
        session.Recheck();
        Assert.Single(session.Issues); // 只忽略那一處
    }

    [Fact]
    public void 設定可存檔與讀回()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        var s = new Settings { CheckEnglish = false, BuiltIn = { ["space-unit"] = false }, Dictionary = ["某詞"] };
        s.CustomRules.Add(new CustomRule { Find = "甲", Replace = "乙" });
        s.Save(path);
        var r = Settings.Load(path);
        File.Delete(path);
        Assert.Equal(s.ToJson(), r.ToJson());
        Assert.NotNull(Settings.FromJson("{\"CustomRules\":null,\"Dictionary\":null}").CustomRules);
    }

    [Fact]
    public void 長文件速度()
    {
        string text = string.Concat(Enumerable.Repeat("為提升客戶滿意度，行銷部規劃舉辦三場線上研討會，因該可以使用Word撰寫。\r", 1500));
        var engine = new ProofEngine(new Settings());
        engine.Check("暖機 warm up");
        var sw = Stopwatch.StartNew();
        Assert.True(engine.Check(text).Count >= 4500);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"{text.Length} 字花了 {sw.Elapsed}");
    }
}
