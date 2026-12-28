using System.IO;
using System.Windows;
using Proofreader.Core;

namespace Proofreader.App;

public partial class App : Application
{
    public static string SettingsPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OfficeProofreader", "rules.json");

    public static Settings Settings { get; set; } = new();

    public static string ModelGuard { get; } = Path.Combine(Path.GetDirectoryName(SettingsPath)!, "model.starting");

    /// <summary>離線語言模型：放在執行檔旁邊或設定資料夾裡就會啟用。</summary>
    static Task<(SentenceModel? Model, string? Error)>? _model;
    public static Task<(SentenceModel? Model, string? Error)> Model => _model ??= Task.Run(() =>
    {
        string? error = null;
        foreach (string? folder in new[] { Path.GetDirectoryName(Environment.ProcessPath), Path.GetDirectoryName(SettingsPath) })
            if (folder is not null && SentenceModel.TryLoad(Path.Combine(folder, SentenceModel.FileName), out error, ModelGuard) is { } model) return (model, null);
            else if (error is not null) break;
        return ((SentenceModel?)null, error);
    });

    public static async Task<ProofEngine> CreateEngineAsync()
    {
        var settings = Settings;
        var model = settings is { CheckChinese: true, UseModel: true } ? (await Model).Model : null;
        return await Task.Run(() => new ProofEngine(settings, model));
    }
    Mutex? _mutex;
    EventWaitHandle? _reveal;
    TrayIcon? _tray;

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose(); // 不清掉的話，圖示會殘留在工作列
        base.OnExit(e);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _mutex = new Mutex(true, @"Local\OfficeProofreader", out bool first);
        _reveal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\OfficeProofreader.Reveal");
        if (!first)
        {
            // 已經在執行：請原本那一個把按鈕叫回來
            _reveal.Set();
            MessageBox.Show("文字校對已經在執行，已把「校」按鈕移回螢幕側邊的預設位置。\n\n如果還是看不到，或剛更新版本，請在工作列右下角的「校」圖示上按右鍵 →「結束」，再重新開啟。", "文字校對");
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, a) =>
        {
            MessageBox.Show("發生未預期的錯誤：" + a.Exception.Message, "文字校對");
            a.Handled = true;
        };
        try { Settings = Settings.Load(SettingsPath); }
        catch (Exception ex)
        {
            // 保留壞掉的檔案，不要被之後的存檔蓋掉
            string backup = SettingsPath + ".bad";
            try { File.Copy(SettingsPath, backup, true); } catch { }
            MessageBox.Show($"規則檔無法讀取，先使用預設規則。\n原檔已備份到：{backup}\n\n{ex.Message}", "文字校對");
        }
        Task.Run(() => new ProofEngine(new Settings()).Check("暖機 warmup")); // 先載入字典，第一次檢查才不用等

        if (Settings is { CheckChinese: true, UseModel: true }) _ = Model;

        var bubble = new BubbleWindow();
        bubble.Show();
        bubble.Reveal();
        _tray = new TrayIcon(bubble);
        ThreadPool.RegisterWaitForSingleObject(_reveal, (_, _) => Dispatcher.BeginInvoke(() => bubble.Reveal(reset: false)), null, -1, false);
        if (e.Args.FirstOrDefault(a => a.StartsWith("--demo")) is { } demo) bubble.ShowDemo(demo);
        if (e.Args.Contains("--settings")) new SettingsWindow().Show();
    }
}
