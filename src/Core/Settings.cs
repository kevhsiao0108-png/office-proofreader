using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Proofreader.Core;

/// <summary>使用者自訂規則。Replace 留空代表「只提醒、不建議改法」（禁用詞）。</summary>
public sealed class CustomRule
{
    public bool Enabled { get; set; } = true;
    public string Find { get; set; } = "";
    public string Replace { get; set; } = "";
    public bool IsRegex { get; set; }
    public string Note { get; set; } = "";

    /// <summary>規則無法使用時回傳原因，正常則為 null。</summary>
    public string? Validate()
    {
        if (string.IsNullOrEmpty(Find)) return "「尋找」不可空白";
        if (!IsRegex) return null;
        try { _ = new Regex(Find); return null; }
        catch (ArgumentException e) { return $"正規表示式「{Find}」有誤：{e.Message}"; }
    }
}

public sealed class Settings
{
    public bool CheckChinese { get; set; } = true;
    /// <summary>有語言模型檔時，用它看整句判斷中文錯字。</summary>
    public bool UseModel { get; set; } = true;
    public bool CheckEnglish { get; set; } = true;
    /// <summary>中國用語：台灣幾乎不這樣說的詞。</summary>
    public bool CheckTerms { get; set; } = true;
    /// <summary>兩岸都用、但意思或習慣不同，要看上下文的詞。</summary>
    public bool CheckContextTerms { get; set; } = true;
    public bool CheckSimplified { get; set; } = true;
    /// <summary>只記錄使用者改過的開關，其餘用預設值。</summary>
    public Dictionary<string, bool> BuiltIn { get; set; } = [];
    public List<CustomRule> CustomRules { get; set; } = [];
    public List<string> Dictionary { get; set; } = [];

    public bool IsOn(BuiltInRule rule) => BuiltIn.TryGetValue(rule.Id, out bool on) ? on : rule.DefaultOn;

    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static Settings FromJson(string json)
    {
        var s = JsonSerializer.Deserialize<Settings>(json, Json) ?? throw new JsonException("檔案是空的");
        s.BuiltIn ??= []; s.CustomRules ??= []; s.Dictionary ??= [];
        s.CustomRules.RemoveAll(r => r is null || string.IsNullOrEmpty(r.Find));
        foreach (var r in s.CustomRules) { r.Replace ??= ""; r.Note ??= ""; }
        s.Dictionary.RemoveAll(string.IsNullOrWhiteSpace);
        return s;
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, ToJson());
        File.Move(temp, path, overwrite: true); // 寫到一半當機也不會弄壞原檔
    }

    public static Settings Load(string path) => File.Exists(path) ? FromJson(File.ReadAllText(path)) : new Settings();
}
