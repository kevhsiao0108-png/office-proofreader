using System.Text;
using Proofreader.Core;

namespace Tests;

/// <summary>需要模型檔 model/zh-model.onnx；沒有時略過。</summary>
public sealed class ModelFactAttribute : FactAttribute
{
    public static string? Path { get; } = Find();
    public ModelFactAttribute() { if (Path is null) Skip = "沒有模型檔"; }
    static string? Find()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(System.IO.Path.Combine(d.FullName, "model", SentenceModel.FileName))) return System.IO.Path.Combine(d.FullName, "model", SentenceModel.FileName);
        return null;
    }
}

public class ModelTests
{
    static readonly Lazy<SentenceModel> Model = new(() => SentenceModel.TryLoad(ModelFactAttribute.Path!, out var e) ?? throw new Exception(e));
    static ProofEngine Engine(params string[] words) => new(new Settings { Dictionary = [.. words] }, Model.Value);
    static List<Issue> Typos(string text, params string[] words) => Engine(words).Check(text).Where(i => i.Kind == IssueKind.Typo).ToList();

    [ModelFact]
    public void 看整句找出錯字()
    {
        foreach (var (wrong, right) in new[] {
            ("請於周五前在確認一次報價單內容。", "請於周五前再確認一次報價單內容。"),
            ("預算已經朝過原本的規劃。", "預算已經超過原本的規劃。"),
            ("感謝貴公司長其以來的支持。", "感謝貴公司長期以來的支持。"),
            ("他門下午會到公司拜訪。", "他們下午會到公司拜訪。"),
            ("請至櫃檯零取識別證。", "請至櫃檯領取識別證。") })
        {
            var session = new ReviewSession(wrong, Engine());
            session.Recheck();
            string text = wrong;
            foreach (var e in session.BulkEdits(session.Issues.Where(i => i.Kind == IssueKind.Typo))) text = text[..e.Start] + e.New + text[(e.Start + e.Old.Length)..];
            Assert.Equal(right, text);
        }
    }

    static string FixAll(string text)
    {
        var session = new ReviewSession(text, Engine());
        session.Recheck();
        foreach (var e in session.BulkEdits(session.Issues.Where(i => i.Kind == IssueKind.Typo))) text = text[..e.Start] + e.New + text[(e.Start + e.Old.Length)..];
        return text;
    }

    [ModelFact]
    public void 找出整個選錯的同音詞()
    {
        foreach (var (wrong, right) in new[] {
            ("買賣雙方完成教義後，應於三十日內申報。", "買賣雙方完成交易後，應於三十日內申報。"),
            ("請各單位於本週五前回覆按鍵處理情形。", "請各單位於本週五前回覆案件處理情形。") }) Assert.Equal(right, FixAll(wrong));
        Assert.Empty(Typos("這是基督教的基本教義。"));
        Assert.Empty(Typos("請按鍵盤上的任一按鍵繼續。"));
    }

    [ModelFact]
    public void 形近字清單是雙向的() => Assert.Equal("請洽臺北市政府辦理。", FixAll("請洽臺元市政府辦理。"));

    [ModelFact]
    public void 找出重複字()
    {
        foreach (var (wrong, right) in new[] {
            ("本公司將持續持續提升服務品質。", "本公司將持續提升服務品質。"),
            ("我想跟您確認一下明天明天的行程。", "我想跟您確認一下明天的行程。"),
            ("如有疑問請與我們們聯絡。", "如有疑問請與我們聯絡。"),
            ("本人於約見當日應派員員出席協助解答問題。", "本人於約見當日應派員出席協助解答問題。") }) Assert.Equal(right, FixAll(wrong));
    }

    [ModelFact]
    public void 找出字序顛倒()
    {
        foreach (var (wrong, right) in new[] {
            ("本次會議將討下論一季的預算。", "本次會議將討論下一季的預算。"),
            ("我們會儘快提供相資關料給您。", "我們會儘快提供相關資料給您。"),
            ("駭客利用社交程工手法騙取帳號。", "駭客利用社交工程手法騙取帳號。") }) Assert.Equal(right, FixAll(wrong));
    }

    [ModelFact]
    public void 找出漏字()
    {
        var issue = Assert.Single(Typos("若有任何問，歡迎與我們聯絡。"));
        Assert.Contains("問題", issue.Best);
        Assert.Contains("漏", issue.Reason);
        Assert.Equal("若有任何問題，歡迎與我們聯絡。", FixAll("若有任何問，歡迎與我們聯絡。"));
        foreach (var (wrong, right) in new[] {
            ("請於期限內繳交營利事所得稅申報書。", "請於期限內繳交營利事業所得稅申報書。"),
            ("請各單位協助提供相資料。", "請各單位協助提供相關資料。"),
            ("附件為本次會議紀，請查收。", "附件為本次會議紀錄，請查收。") }) Assert.Equal(right, FixAll(wrong));
    }

    [ModelFact]
    public void 句首不判斷漏字() => Assert.Empty(Typos("罪被害人補償制度實施多年。")); // 像是從「犯罪」中間換行

    [ModelFact]
    public void 正常的疊字與相似詞不算錯()
    {
        foreach (string text in new[] { "他常常提醒大家慢慢來，不要急。", "這個方案我們再研究研究。", "請依所得稅稅率表計算應繳稅額。", "請看看附件，謝謝。", "行政院院會通過修正草案。", "請備妥強制汽車責任保險保險金申請書。", "恭喜恭喜您榮升經理！", "有問題可以問問承辦人。", "請您想一想一下步該怎麼做。", "公園需要大家好好的維護。", "本案業經查復在案，請予酌參。" })
            Assert.Empty(Typos(text));
    }

    [ModelFact]
    public void 重複字可以用字典排除()
    {
        const string text = "本公司將持續持續提升服務品質。";
        Assert.NotEmpty(Typos(text));
        Assert.Empty(Typos(text, "持續持續"));
    }

    [ModelFact]
    public void 找出形近錯字()
    {
        foreach (var (wrong, right) in new[] { ("他是全班的偶象，也是大家學習的對象。", "偶像"), ("因該可以在月底前完成驗收。", "應該"), ("系統提供完整的供應鍊資料。", "供應鏈"), ("持續消弱企業原本所擁有的競爭優勢。", "削弱") })
            Assert.Contains(Typos(wrong), i => i.Best!.Contains(right));
    }

    [ModelFact]
    public void 正確的詞不誤報()
    {
        foreach (string text in new[] { "這項計畫協助無家者重新就業。", "需求資源及調查無家者的居住狀況。" }) Assert.Empty(Typos(text));
    }

    [ModelFact]
    public void 否決詞庫引擎的誤報()
    {
        const string text = "議長湯瑪斯·勃蘭契特隨後宣布休會。";
        Assert.Contains(new ProofEngine(new Settings()).Check(text), i => i.Kind == IssueKind.Typo);
        Assert.Empty(Typos(text));
    }

    [ModelFact]
    public void 個人字典的詞不提示()
    {
        Assert.NotEmpty(Typos("請至櫃檯零取識別證。"));
        Assert.Empty(Typos("請至櫃檯零取識別證。", "零取"));
    }

    [ModelFact]
    public void 位置在多段文字中正確()
    {
        const string text = "第一段沒有問題。\r\r　　他門下午會到公司拜訪，Email: a@b.com。\r";
        var i = Assert.Single(Typos(text));
        Assert.Equal(text.IndexOf("他門"), i.Start);
        Assert.Equal("他門", i.Original);
        Assert.Equal("他們", i.Best);
    }

    [ModelFact]
    public async Task 先顯示用語再補上錯字_期間修改文字也正確()
    {
        const string text = "這個軟件很好用。他門下午會到公司拜訪。";
        var s = new ReviewSession(text, Engine());
        Assert.True(s.Pending);
        Assert.Contains(s.Issues, i => i.Kind == IssueKind.Term);
        Assert.DoesNotContain(s.Issues, i => i.Kind == IssueKind.Typo);
        var judging = s.JudgeAsync();
        s.Commit(TextEdit.Minimal(2, "軟件", "軟體的功能"));
        s.Recheck(full: false);
        await judging;
        var typo = Assert.Single(s.Issues, i => i.Kind == IssueKind.Typo);
        Assert.Equal(s.Text.IndexOf("他門"), typo.Start);
        Assert.False(s.Pending);
    }

    [ModelFact]
    public void 可以取消與關閉()
    {
        Assert.Throws<OperationCanceledException>(() => Engine().Check("他門下午會到公司拜訪。", cancel: new CancellationToken(true)));
        Assert.False(new ProofEngine(new Settings { UseModel = false }, Model.Value).HasModel);
    }

    [ModelFact]
    public void 上次試跑時當掉就先停用()
    {
        string guard = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "model.starting");
        using (var ok = SentenceModel.TryLoad(ModelFactAttribute.Path!, out _, guard)) Assert.NotNull(ok);
        Assert.False(File.Exists(guard));
        File.WriteAllText(guard, "");
        Assert.Null(SentenceModel.TryLoad(ModelFactAttribute.Path!, out var error, guard));
        Assert.Contains("意外結束", error);
        Directory.Delete(Path.GetDirectoryName(guard)!, true);
    }

    [Fact]
    public void 沒有模型檔時照常運作()
    {
        Assert.Null(SentenceModel.TryLoad("沒有這個檔案.onnx", out var error));
        Assert.Null(error);
    }

    [Fact]
    public void 模型檔損壞時說明原因()
    {
        string path = Path.GetTempFileName();
        File.WriteAllText(path, "壞掉的檔案");
        Assert.Null(SentenceModel.TryLoad(path, out var error));
        Assert.Contains("重新下載", error);
        File.Delete(path);
    }

    /// <summary>新版推論元件內建上傳使用紀錄的功能，程式必須完全離線，升級時這裡會擋下來。</summary>
    [Fact]
    public void 推論元件沒有連網功能()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "runtimes");
        var files = Directory.GetFiles(root, "*onnxruntime.*", SearchOption.AllDirectories).Where(f => f.Contains("win-") || f.Contains("linux-x64")).ToList();
        Assert.Contains(files, f => f.Contains("win-x64"));
        foreach (string f in files)
        {
            var bytes = File.ReadAllBytes(f);
            foreach (string word in new[] { "events.data.microsoft", "OneCollector", "ORT_DISABLE_TELEMETRY", "WINHTTP.dll", "WININET.dll" })
                Assert.True(bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(word)) < 0, $"{f} 含有 {word}");
        }
    }

    [Fact]
    public void 切句不遺漏文字()
    {
        string text = string.Concat(Enumerable.Repeat("這是一段很長而且沒有句號的文字，", 30)) + "結尾。\r下一段";
        var parts = SentenceModelSentences(text);
        Assert.All(parts, p => Assert.True(p.Length <= 120));
        Assert.Equal(text.Replace("\r", ""), string.Concat(parts));
        static List<string> SentenceModelSentences(string t) =>
            ((IEnumerable<(int, int)>)typeof(SentenceModel).GetMethod("Sentences", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, [t])!)
            .Select(p => t.Substring(p.Item1, p.Item2)).ToList();
    }

    [Theory]
    [InlineData("前一句。\r本句。後一句。", 5, -1, "前一句。")]
    [InlineData("前一句。\r本句。後 一句。", 8, 1, "後一句。")]
    [InlineData("本句。", 0, -1, "")]
    [InlineData("本句。", 3, 1, "")]
    public void 前後文略過空白與換行(string text, int at, int step, string expected) => Assert.Equal(expected, Nearby(text, at, step));

    [Fact]
    public void 前後文最多四十字()
    {
        string text = string.Concat(Enumerable.Range(0, 100).Select(i => (char)('一' + i)));
        Assert.Equal(text[20..60], Nearby(text, 60, -1));
        Assert.Equal(text[10..50], Nearby(text, 10, 1));
    }

    static string Nearby(string text, int at, int step) =>
        (string)typeof(SentenceModel).GetMethod("Nearby", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, [text, at, step])!;
}
