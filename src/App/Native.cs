using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using Proofreader.Core;

namespace Proofreader.App;

internal static partial class Native
{
    delegate bool EnumProc(nint hwnd, nint state);

    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(nint parent, EnumProc proc, nint state);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(nint hwnd, StringBuilder name, int max);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DllImport("oleacc.dll")] static extern int AccessibleObjectFromWindow(nint hwnd, uint id, ref Guid iid, [MarshalAs(UnmanagedType.IDispatch)] out object? obj);
    [DllImport("ole32.dll")] public static extern int CoRegisterMessageFilter(IOleMessageFilter? filter, out IOleMessageFilter? old);

    [StructLayout(LayoutKind.Sequential)]
    struct GuiThreadInfo
    {
        public int Size; public int Flags;
        public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }

    public static int ProcessId(nint hwnd) { GetWindowThreadProcessId(hwnd, out uint pid); return (int)pid; }

    static string ClassName(nint hwnd)
    {
        var sb = new StringBuilder(64);
        GetClassName(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>找到 Word 或 Outlook 視窗裡的 Word 編輯區（類別名稱 _WwG），優先選目前有輸入焦點的那一個。</summary>
    public static nint FindWordEditor(nint top)
    {
        var info = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        uint thread = GetWindowThreadProcessId(top, out _);
        if (GetGUIThreadInfo(thread, ref info) && info.Focus != 0 && ClassName(info.Focus) == "_WwG") return info.Focus;
        nint found = 0;
        EnumChildWindows(top, (h, _) =>
        {
            if (!IsWindowVisible(h) || ClassName(h) != "_WwG") return true;
            found = h;
            return false;
        }, 0);
        return found;
    }

    /// <summary>取得編輯區背後的 Word.Window 物件，確保拿到的正是使用者正在看的那份文件。</summary>
    public static object? WordWindowObject(nint editor)
    {
        const uint nativeOm = 0xFFFFFFF0;
        var dispatch = new Guid("00020400-0000-0000-C000-000000000046");
        return AccessibleObjectFromWindow(editor, nativeOm, ref dispatch, out var obj) >= 0 ? obj : null;
    }

    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; public readonly PixelRect ToPixels() => new(Left, Top, Right, Bottom); }
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorInfo
    {
        public int Size; public Rect Monitor, Work; public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }
    delegate bool MonitorProc(nint monitor, nint dc, nint rect, nint state);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorProc proc, nint state);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] static extern nint MonitorFromWindow(nint hwnd, int flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point p);

    public static List<ScreenArea> Screens()
    {
        var list = new List<ScreenArea>();
        EnumDisplayMonitors(0, 0, (m, _, _, _) => { if (Screen(m) is { } s) list.Add(s); return true; }, 0);
        return list;
    }

    static ScreenArea? Screen(nint monitor)
    {
        var i = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(monitor, ref i) ? new(i.Device, (i.Flags & 1) != 0, i.Monitor.ToPixels(), i.Work.ToPixels()) : null;
    }

    public static ScreenArea? ScreenOf(nint hwnd) => Screen(MonitorFromWindow(hwnd, 2));
    public static PixelRect Bounds(nint hwnd) => GetWindowRect(hwnd, out var r) ? r.ToPixels() : default;

    /// <summary>用實際像素移動視窗，不受各螢幕縮放比例影響；不改大小、不搶焦點。</summary>
    public static void Move(nint hwnd, int x, int y) => SetWindowPos(hwnd, 0, x, y, 0, 0, 0x1 | 0x4 | 0x10);

    /// <summary>重新放到最上層，避免被其他「永遠在最上層」的程式蓋住；不移動、不搶焦點。</summary>
    public static void BringToTop(nint hwnd) => SetWindowPos(hwnd, -1, 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x40); // 0x40：被外部隱藏時重新顯示

    public static bool Visible(nint hwnd) => IsWindowVisible(hwnd);

    /// <summary>使用者正在操作的程式視窗；本程式、桌面與工作列不算，回傳 0。</summary>
    public static nint UserWindow()
    {
        nint h = GetForegroundWindow();
        return h == 0 || ProcessId(h) == Environment.ProcessId || ClassName(h) is "Progman" or "WorkerW" or "Shell_TrayWnd"
            or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow" or "TopLevelWindowForOverflowXamlIsland" or "#32769" ? 0 : h;
    }

    public static string WindowClass(nint hwnd) => ClassName(hwnd);

    /// <summary>讓視窗被點擊時不搶走焦點，使用者的游標留在原本的文件裡。</summary>
    public static void MakeNonActivating(Window w)
    {
        const int exStyle = -20, noActivate = 0x08000000, toolWindow = 0x80;
        nint h = new WindowInteropHelper(w).EnsureHandle();
        SetWindowLongPtr(h, exStyle, GetWindowLongPtr(h, exStyle) | noActivate | toolWindow);
    }
}

[ComImport, Guid("00000016-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IOleMessageFilter
{
    [PreserveSig] int HandleInComingCall(int type, nint caller, int tick, nint info);
    [PreserveSig] int RetryRejectedCall(nint callee, int tick, int reject);
    [PreserveSig] int MessagePending(nint callee, int tick, int pending);
}

/// <summary>Office 忙碌時自動重試，最多 5 秒。</summary>
internal sealed class RetryFilter : IOleMessageFilter
{
    public int HandleInComingCall(int type, nint caller, int tick, nint info) => 0;
    public int RetryRejectedCall(nint callee, int tick, int reject) => reject == 2 && tick < 5000 ? 150 : -1;
    public int MessagePending(nint callee, int tick, int pending) => 2;
}
