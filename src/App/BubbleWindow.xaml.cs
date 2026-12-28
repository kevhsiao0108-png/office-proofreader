using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Proofreader.Core;

namespace Proofreader.App;

/// <summary>貼在螢幕邊緣的小標籤：平時是小標籤，滑鼠移上去才展開成按鈕。</summary>
public partial class BubbleWindow : Window
{
    static readonly string PositionPath = Path.Combine(Path.GetDirectoryName(App.SettingsPath)!, "position.json");

    readonly OfficeWorker _worker = new();
    readonly PanelWindow _panel;
    DockPosition? _dock;
    ScreenArea? _screen;
    (Native.Point Cursor, PixelRect Window)? _press;
    bool _dragged, _busy;
    nint _lastTarget;
    DateTime _attentionUntil;

    nint Handle => new WindowInteropHelper(this).Handle;

    public BubbleWindow()
    {
        InitializeComponent();
        try { if (File.Exists(PositionPath)) _dock = JsonSerializer.Deserialize<DockPosition>(File.ReadAllText(PositionPath)); } catch { }
        _panel = new PanelWindow(_worker, () => _screen is { } s && _dock is { } d ? (s, d) : null);
        _panel.RecheckRequested += async () => await CheckAsync();
        _panel.CleanChanged += Caption;

        SourceInitialized += (_, _) => { Native.MakeNonActivating(this); Dock(); };
        Loaded += (_, _) => Dock();
        DpiChanged += (_, _) => { if (_press is null) Dispatcher.BeginInvoke(Dock, DispatcherPriority.Loaded); };
        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(Dock, DispatcherPriority.Background);
        SystemEvents.UserPreferenceChanged += (_, e) => { if (e.Category == UserPreferenceCategory.Desktop) Dispatcher.BeginInvoke(Dock, DispatcherPriority.Background); };

        // 每秒確認按鈕真的看得到：在螢幕邊緣、有顯示、在最上層。同時記住使用者最後使用的程式
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            if (Native.UserWindow() is var w and not 0) _lastTarget = w;
            if (_press is null) EnsureVisible();
        };
        timer.Start();

        Tab.ContextMenu!.Opened += (_, _) =>
        {
            DockMenu.Items.Clear();
            foreach (var (label, dock, current) in DockChoices())
            {
                var item = new System.Windows.Controls.MenuItem { Header = label, IsChecked = current };
                item.Click += (_, _) => DockTo(dock);
                DockMenu.Items.Add(item);
            }
        };
        MouseEnter += (_, _) => Look();
        MouseLeave += (_, _) => Look();
        Tab.MouseLeftButtonDown += (_, e) =>
        {
            var at = PointToScreen(e.GetPosition(this)); // 按下那一刻的位置；程式忙碌時游標可能已經移走
            _press = (new Native.Point { X = (int)at.X, Y = (int)at.Y }, Native.Bounds(Handle));
            _dragged = false;
            Tab.CaptureMouse();
        };
        Tab.MouseMove += (_, _) =>
        {
            if (_press is not { } start) return;
            Native.GetCursorPos(out var p);
            int dx = p.X - start.Cursor.X, dy = p.Y - start.Cursor.Y;
            if (!_dragged && Math.Abs(dx) + Math.Abs(dy) < 6) return;
            _dragged = true;
            Native.Move(Handle, start.Window.Left + dx, start.Window.Top + dy);
        };
        Tab.MouseLeftButtonUp += async (_, _) =>
        {
            if (_press is null) return;
            _press = null;
            Tab.ReleaseMouseCapture();
            if (_dragged) SnapToEdge();
            else await CheckAsync();
        };
        Tab.LostMouseCapture += (_, _) => { if (_press is null) return; _press = null; if (_dragged) SnapToEdge(); };
    }

    void Dock()
    {
        var screens = Native.Screens();
        if (screens.Count == 0) return;
        (_screen, var dock) = DockPosition.Resolve(screens, _dock);
        // 螢幕暫時拔除時不覆寫使用者存下的位置，接回來就會回去
        if (_dock is null || dock == _dock) _dock = dock;
        Look(dock.Right);
        // 移到另一個縮放比例的螢幕時視窗大小會變，所以移兩次
        for (int i = 0; i < 2; i++)
        {
            var size = Native.Bounds(Handle);
            var (x, y) = dock.Place(_screen, size.Width, size.Height);
            Native.Move(Handle, x, y);
        }
    }

    void EnsureVisible()
    {
        if (!IsVisible || !Native.Visible(Handle)) Show();
        if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        var r = Native.Bounds(Handle);
        var (screen, dock) = DockPosition.Resolve(Native.Screens(), _dock);
        if ((r.Left, r.Top) != dock.Place(screen, r.Width, r.Height)) Dock();
        Native.BringToTop(Handle);
        Look();
    }

    /// <summary>展開幾秒，讓使用者找得到。</summary>
    public void Reveal() { _attentionUntil = DateTime.Now.AddSeconds(6); EnsureVisible(); }

    /// <summary>移到主螢幕並展開；reset 時連左右側也回到預設。</summary>
    public void Reveal(bool reset)
    {
        if (reset) ResetPosition();
        else if (Native.Screens().FirstOrDefault(s => s.Primary) is { } main && _dock is { } d) DockTo(new(main.Name, d.Right, DockPosition.DefaultRatio));
        _attentionUntil = DateTime.Now.AddSeconds(6);
        EnsureVisible();
    }

    /// <summary>只有螢幕與視窗位置，不含任何文件內容。</summary>
    public string Diagnostics()
    {
        var sb = new StringBuilder($"文字校對 {GetType().Assembly.GetName().Version}　{Environment.OSVersion}\n");
        foreach (var s in Native.Screens()) sb.AppendLine($"螢幕 {s.Name} 主螢幕={s.Primary} 範圍={s.Bounds} 工作區={s.Work}");
        sb.AppendLine($"按鈕 位置={Native.Bounds(Handle)} 顯示={IsVisible}/{Native.Visible(Handle)} 縮放={VisualTreeHelper.GetDpi(this).DpiScaleX} 狀態={WindowState} 最上層={Topmost}");
        sb.AppendLine($"語言模型 {(App.Model is { IsCompletedSuccessfully: true } m ? m.Result.Model is not null ? "已啟用" : m.Result.Error ?? "沒有模型檔" : "載入中")}");
        sb.AppendLine($"停靠 {_dock}　標籤 {Tab.ActualWidth}x{Tab.ActualHeight}");
        sb.AppendLine($"目前程式視窗類別 {Native.WindowClass(Native.GetForegroundWindow())}");
        return sb.ToString();
    }

    void SnapToEdge()
    {
        if (Native.ScreenOf(Handle) is not { } screen) return;
        var r = Native.Bounds(Handle);
        DockTo(DockPosition.Drop(Native.Screens(), _screen ?? screen, screen, r.Left, r.Top, r.Width, r.Height));
    }

    public IEnumerable<(string Label, DockPosition Dock, bool Current)> DockChoices()
    {
        var screens = Native.Screens();
        if (screens.Count == 0) return [];
        var now = DockPosition.Resolve(screens, _dock).Dock;
        return DockPosition.Choices(screens, now.Ratio).Select(c => (c.Label, c.Dock, c.Dock == now));
    }

    /// <summary>停到指定的一側並記住。</summary>
    public void DockTo(DockPosition dock)
    {
        _dock = dock;
        Dock();
        _panel.Follow();
        try { Directory.CreateDirectory(Path.GetDirectoryName(PositionPath)!); File.WriteAllText(PositionPath, JsonSerializer.Serialize(_dock)); } catch { }
    }

    void Look() => Look(_dock?.Right ?? true);

    void Look(bool right)
    {
        bool open = IsMouseOver || _busy || _press is not null || DateTime.Now < _attentionUntil;
        Tab.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        Tab.Width = open ? 42 : 28;
        Tab.Height = open ? 42 : 40;
        Tab.Opacity = open ? 1 : 0.85;
        Tab.CornerRadius = right ? new(10, 0, 0, 10) : new(0, 10, 10, 0);
        Tab.BorderThickness = right ? new(1, 1, 0, 1) : new(0, 1, 1, 1);
        Label.FontSize = open ? 20 : 16;
        Logo.Width = open ? 32 : 24;
    }

    void Caption()
    {
        bool tick = !_busy && _panel.Clean;
        Label.Visibility = _busy ? Visibility.Visible : Visibility.Collapsed;
        Logo.Visibility = _busy || tick ? Visibility.Collapsed : Visibility.Visible;
        Tick.Visibility = tick ? Visibility.Visible : Visibility.Collapsed;
    }

    public async Task CheckAsync()
    {
        if (_busy) return;
        _busy = true;
        Caption();
        Look();
        try
        {
            nint target = Native.UserWindow() is var w and not 0 ? w : _lastTarget;
            var source = await _worker.Run(() => DocumentSource.Read(target));
            await _panel.StartAsync(source);
        }
        catch (UserException e) { _panel.ShowMessage(e.Message); }
        catch (COMException e) { _panel.ShowMessage("無法讀取文件。請關閉文件裡開著的對話方塊後再試一次。\n（" + e.Message + "）"); }
        catch (Exception e) { _panel.ShowMessage("讀取文字時發生錯誤：" + e.Message); }
        finally { _busy = false; Caption(); Look(); }
    }

    public async void ShowDemo(string kind) => await _panel.StartAsync(new DemoSource(kind));

    public void OpenSettings() => _panel.OpenSettings();

    async void OnCheck(object s, RoutedEventArgs e) => await CheckAsync();

    void OnSettings(object s, RoutedEventArgs e) => _panel.OpenSettings();

    void OnResetPosition(object s, RoutedEventArgs e) => Reveal(reset: true);

    void ResetPosition()
    {
        _dock = null;
        try { File.Delete(PositionPath); } catch { }
        Dock();
        _panel.Follow();
    }

    void OnExit(object s, RoutedEventArgs e) => Application.Current.Shutdown();
}
