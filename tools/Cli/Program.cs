using System.Text;
using System.Text.RegularExpressions;
using Proofreader.Core;

// 開發用工具：
//   Cli check <檔案>                          列出檔案中的所有問題
//   Cli eval <輸入檔> <答案檔> [-v]   用 SIGHAN 格式評測中文錯字偵測
//   Cli pack <模型.onnx> <輸出檔>            壓縮模型檔，程式只認壓縮後的檔案（大小與雜湊寫在 SentenceModel.cs）
//   以上都可加 --model <模型檔> 啟用語言模型
Console.OutputEncoding = Encoding.UTF8;
SentenceModel? model = null;
if (Array.IndexOf(args, "--model") is var mi and >= 0 && (model = SentenceModel.TryLoad(args[mi + 1], out var modelError)) is null) { Console.WriteLine(modelError ?? "找不到模型檔"); return; }
if (args.Length < 2) { Console.WriteLine("用法：check <檔案> | eval <輸入檔> <答案檔> [-v]"); return; }

if (args[0] == "pack")
{
    var raw = File.ReadAllBytes(args[1]);
    var packed = new byte[System.IO.Compression.BrotliEncoder.GetMaxCompressedLength(raw.Length)];
    System.IO.Compression.BrotliEncoder.TryCompress(raw, packed, out int size, 9, 22);
    File.WriteAllBytes(args[2], packed[..size]);
    Console.WriteLine($"{raw.Length} → {size}，SHA-256 {Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(packed.AsSpan(0, size)))}");
}
else if (args[0] == "eval")
{
    var truth = File.ReadLines(args[2]).Where(l => l.Trim() != "").Select(l => l.Split(',').Select(x => x.Trim()).ToArray())
        .ToDictionary(p => p[0], p => p);
    var evalEngine = new ProofEngine(new Settings { CheckEnglish = false, CheckTerms = false, CheckContextTerms = false, CheckSimplified = false, CustomRules = [], BuiltIn = BuiltInRules.All.ToDictionary(r => r.Id, _ => false) }, model);
    int tp = 0, corrected = 0, flagged = 0, total = 0, clean = 0, cleanFlagged = 0, chars = 0;
    foreach (var line in File.ReadLines(args[1]))
    {
        var m = Regex.Match(line, @"^\((?:pid|NID|id)=(.+?)\)\s*(.*)$");
        if (!m.Success || !truth.TryGetValue(m.Groups[1].Value, out var t)) continue;
        string text = m.Groups[2].Value;
        chars += text.Length;
        var gold = new Dictionary<int, char>();
        for (int i = 1; i + 1 < t.Length && t[i + 1] != ""; i += 2) if (int.TryParse(t[i], out int at)) gold[at - 1] = t[i + 1][0];
        var got = new Dictionary<int, char>();
        foreach (var i in evalEngine.Check(text))
            for (int k = 0; k < Math.Min(i.Length, i.Best!.Length); k++) if (i.Best![k] != i.Original[k]) { got[i.Start + k] = i.Best[k];
                if (args.Contains("-v") && !gold.ContainsKey(i.Start + k)) Console.WriteLine($"誤報 {i.Original}→{i.Best}  {text}"); }
        if (args.Contains("-m")) foreach (var (p, c) in gold) if (!got.ContainsKey(p) && p < text.Length)
            Console.WriteLine($"漏報 {text[Math.Max(0, p - 2)..p]}[{text[p]}→{c}]{text[(p + 1)..Math.Min(text.Length, p + 3)]}");
        if (gold.Count == 0) { clean++; if (got.Count > 0) cleanFlagged++; }
        total += gold.Count; flagged += got.Count;
        foreach (var (p, c) in got) if (gold.TryGetValue(p, out char g)) { tp++; if (g == c) corrected++; }
    }
    Console.WriteLine($"錯字 {total}  標示 {flagged}  精確率 {(double)tp / flagged:P1}  召回率 {(double)tp / total:P1}  改法正確 {(double)corrected / Math.Max(tp, 1):P1}  正確句被誤報 {cleanFlagged}/{clean}  字數 {chars}");
}
else
{
    var text = File.ReadAllText(args[1]);
    foreach (var i in new ProofEngine(new Settings(), model).Check(text)) Console.WriteLine($"{i.Start}\t{i.Category}\t「{i.Original}」→「{i.Best}」\t{i.Reason}");
}
