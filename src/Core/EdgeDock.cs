namespace Proofreader.Core;

/// <summary>螢幕資訊，單位一律是實際像素。Work 是扣掉工作列後的範圍。</summary>
public sealed record ScreenArea(string Name, bool Primary, PixelRect Bounds, PixelRect Work);
public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
}

/// <summary>按鈕停靠的位置：哪個螢幕、左側或右側、垂直比例（0 到 1）。</summary>
public sealed record DockPosition(string Screen, bool Right, double Ratio)
{
    public const double DefaultRatio = 0.62; // 避開畫面正中央

    /// <summary>找回上次的位置；找不到那個螢幕時停在主螢幕，但保留使用者選的左右側（重新接上螢幕後，編號可能改變）。</summary>
    public static (ScreenArea Screen, DockPosition Dock) Resolve(IReadOnlyList<ScreenArea> screens, DockPosition? saved)
    {
        if (saved is not null && screens.FirstOrDefault(s => s.Name == saved.Screen) is { } known) return (known, saved);
        var main = screens.FirstOrDefault(s => s.Primary) ?? screens[0];
        if (saved is not null) return (main, saved with { Screen = main.Name });
        // 右邊緊接著另一個螢幕時，主螢幕右緣其實在桌面正中間，改停左側
        bool right = !HasNeighbour(screens, main, right: true) || HasNeighbour(screens, main, right: false);
        return (main, new DockPosition(main.Name, right, DefaultRatio));
    }

    static bool HasNeighbour(IReadOnlyList<ScreenArea> screens, ScreenArea s, bool right) => screens.Any(o => o != s
        && o.Bounds.Top < s.Bounds.Bottom && o.Bounds.Bottom > s.Bounds.Top
        && (right ? Math.Abs(o.Bounds.Left - s.Bounds.Right) : Math.Abs(o.Bounds.Right - s.Bounds.Left)) <= 2);

    /// <summary>視窗左上角座標，水平方向一定緊貼螢幕邊緣。</summary>
    public (int X, int Y) Place(ScreenArea screen, int width, int height)
    {
        var w = screen.Work;
        return (Right ? w.Right - width : w.Left, w.Top + (int)(Math.Clamp(Ratio, 0, 1) * Math.Max(0, w.Height - height)));
    }

    /// <summary>可以停靠的位置，給選單使用；螢幕由左到右排列，保留目前的高度。</summary>
    public static List<(string Label, DockPosition Dock)> Choices(IReadOnlyList<ScreenArea> screens, double ratio) =>
        screens.OrderBy(s => s.Bounds.Left).ThenBy(s => s.Bounds.Top).SelectMany((s, i) =>
        {
            string name = screens.Count == 1 ? "" : s.Primary ? $"螢幕 {i + 1}（主螢幕）" : $"螢幕 {i + 1}　";
            return new[] { (name + "左側", new DockPosition(s.Name, false, ratio)), (name + "右側", new DockPosition(s.Name, true, ratio)) };
        }).ToList();

    /// <summary>
    /// 拖曳放開後決定停靠位置。兩個螢幕相接的地方，稍微拖過頭仍算原來的螢幕，
    /// 否則想停在左邊螢幕的右側，會變成停在右邊螢幕的左側。
    /// </summary>
    public static DockPosition Drop(IReadOnlyList<ScreenArea> screens, ScreenArea from, ScreenArea at, int x, int y, int width, int height)
    {
        int center = x + width / 2;
        if (at.Name != from.Name && y + height > from.Bounds.Top && y < from.Bounds.Bottom)
        {
            if (HasNeighbour(screens, from, right: true) && center >= from.Bounds.Right && center < from.Bounds.Right + 2 * width) at = from;
            else if (HasNeighbour(screens, from, right: false) && center < from.Bounds.Left && center >= from.Bounds.Left - 2 * width) at = from;
        }
        return Snap(at, x, y, width, height);
    }

    /// <summary>吸附到所在螢幕較近的左側或右側。</summary>
    public static DockPosition Snap(ScreenArea screen, int x, int y, int width, int height)
    {
        var w = screen.Work;
        double room = Math.Max(1, w.Height - height);
        return new(screen.Name, x + width / 2 >= (w.Left + w.Right) / 2, Math.Clamp((y - w.Top) / room, 0, 1));
    }
}
