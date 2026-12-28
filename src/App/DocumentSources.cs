using System.Diagnostics;
using System.Windows.Automation;
using Proofreader.Core;

namespace Proofreader.App;

/// <summary>可以直接顯示給使用者看的錯誤。</summary>
public sealed class UserException(string message) : Exception(message);

public static class DocumentSource
{
    /// <summary>讀取前景視窗的文字。必須在 OfficeWorker 執行緒上呼叫。</summary>
    public static IDocumentSource Read(nint window)
    {
        int pid = Native.ProcessId(window);
        if (window == 0 || pid == Environment.ProcessId) throw new UserException("請先點一下要檢查的文件，再按「校」按鈕。");
        string process;
        using (var p = Process.GetProcessById(pid)) process = p.ProcessName;

        if (process.ToUpperInvariant() is "WINWORD" or "OUTLOOK")
        {
            nint editor = Native.FindWordEditor(window);
            if (editor != 0 && Native.WordWindowObject(editor) is { } w) return new WordSource(w, process.Equals("WINWORD", StringComparison.OrdinalIgnoreCase) ? "Word" : "Outlook");
            throw new UserException(process.Equals("WINWORD", StringComparison.OrdinalIgnoreCase)
                ? "讀不到 Word 文件。若上方有「受保護的檢視」，請先按「啟用編輯」。"
                : "請先開啟一封信（撰寫、回覆或閱讀），再按「校」按鈕。");
        }
        return new AutomationSource(window, process);
    }
}

/// <summary>其他程式：透過 Windows UI Automation 讀取文字，只提供建議、不寫回。</summary>
public sealed class AutomationSource : IDocumentSource
{
    const int MaxLength = 200_000;
    public const string CopyNotice = "這個程式不能直接修改。點建議會複製，請自行貼上。";

    public string Name { get; }
    public string Text { get; }
    public string? Notice { get; }
    public bool CanApply => false;

    public AutomationSource(nint window, string process)
    {
        var element = FindText(window) ?? throw new UserException($"讀不到「{process}」的文字。請先把游標點進文字區；這個程式也可能不支援讀取。");
        var (text, selected) = Read(element);
        if (string.IsNullOrWhiteSpace(text)) throw new UserException($"「{process}」目前的文字區是空的。");
        Text = text;
        Name = (process.Equals("olk", StringComparison.OrdinalIgnoreCase) ? "新版 Outlook" : process) + (selected ? "（選取範圍）" : "");
        Notice = CopyNotice
            + (text.Length >= MaxLength ? $"文字太長，只檢查前 {MaxLength:N0} 字。" : "");
    }

    static AutomationElement? FindText(nint window)
    {
        try
        {
            var e = AutomationElement.FocusedElement;
            for (int depth = 0; e is not null && depth < 8; depth++, e = TreeWalker.ControlViewWalker.GetParent(e))
            {
                if (e.Current.IsPassword) throw new UserException("這是密碼欄位，不會讀取。");
                if (HasText(e)) return e;
            }
        }
        catch (ElementNotAvailableException) { }
        var root = AutomationElement.FromHandle(window);
        return root.FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.IsTextPatternAvailableProperty, true),
            new PropertyCondition(AutomationElement.IsPasswordProperty, false),
            new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit))));
    }

    static bool HasText(AutomationElement e) =>
        e.TryGetCurrentPattern(TextPattern.Pattern, out _) ||
        e.Current.ControlType == ControlType.Edit && e.TryGetCurrentPattern(ValuePattern.Pattern, out _);

    static (string Text, bool Selected) Read(AutomationElement e)
    {
        if (e.TryGetCurrentPattern(TextPattern.Pattern, out object? p) && p is TextPattern tp)
        {
            if (tp.SupportedTextSelection != SupportedTextSelection.None)
            {
                string selected = string.Join("\r", tp.GetSelection().Select(r => r.GetText(MaxLength)));
                if (!string.IsNullOrWhiteSpace(selected)) return (selected, true);
            }
            return (tp.DocumentRange.GetText(MaxLength), false);
        }
        return (((ValuePattern)e.GetCurrentPattern(ValuePattern.Pattern)).Current.Value, false);
    }

    public IReadOnlyList<bool> Apply(IReadOnlyList<TextEdit> edits, string checkedText) => edits.Select(_ => false).ToList();
    public void Select(int start, int length, string checkedText) { }
}

/// <summary>不需要 Office 就能試用介面：--demo 一般文件、--demo-copy 只能複製、--demo-long 長文件、--demo-clean 沒有問題。</summary>
public sealed class DemoSource(string kind) : IDocumentSource
{
    public string Name => "示範文件";
    public string Text => kind switch
    {
        "--demo-copy" => "附件請您在次確認，這個軟體以經部署完成。",
        "--demo-long" => string.Concat(Enumerable.Range(1, 40).Select(i => $"第{i}項：伺服器上，用戶反映速度變慢，請提醒用戶更新密碼，並在Word裡記錄。\r")),
        "--demo-clean" => "附件是本週的會議紀錄，請您確認。",
        _ => Standard
    };
    const string Standard = "王經理您好,\r附件是Q3營收報告(初稿)，因該可以在本週五前完成，請您在次確認。\r我們使用Microsoft Word撰寫，檔案大小約10GB。這個軟件以經部署完成，操作视频放在服务器上，用戶反饋質量不錯，系統穩定性做的很好。\r我們會儘快提供相資關料，並持續持續改善。若有任何問，歡迎與我們聯絡。\rPlease definately check the seperate budget before Friday.\r";
    public string? Notice => CanApply ? null : AutomationSource.CopyNotice;
    public bool CanApply => kind != "--demo-copy";
    public IReadOnlyList<bool> Apply(IReadOnlyList<TextEdit> edits, string checkedText) => edits.Select(_ => true).ToList();
    public void Select(int start, int length, string checkedText) { }
}
