using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Tells where a window is, and puts it back there: on a screen that is there now, and never without a title bar to take hold of. For the main window and those of pages.</summary>
internal sealed class WindowSpot
{
    private readonly Window window;
    private readonly Func<Size> least;
    private readonly Func<IReadOnlyList<ScreenNow>> screens;

    /// Larger text needs more, so the least size is asked for each time.
    public WindowSpot(Window window, Func<Size> least, Func<IReadOnlyList<ScreenNow>> screens)
    {
        (this.window, this.least, this.screens) = (window, least, screens);
        window.StateChanged += (_, _) => { if (window.WindowState != WindowState.Minimized) Before = window.WindowState; };
    }

    /// How it was before it went to the taskbar.
    public WindowState Before { get; set; } = WindowState.Normal;

    /// Where it is, or goes back to from the taskbar or from filling its screen. The other place counts when Windows doesn't tell.
    public WindowPlace? Now(WindowPlace? otherwise = null)
    {
        if (window.WindowState == WindowState.Normal) return Of(Box(), window.ActualWidth, window.ActualHeight, false);
        var bounds = window.RestoreBounds;
        if (bounds.IsEmpty) return otherwise;
        var scale = Scale();
        var box = new ScreenBox((int)Math.Round(bounds.Left * scale), (int)Math.Round(bounds.Top * scale), (int)Math.Round(bounds.Width * scale), (int)Math.Round(bounds.Height * scale));
        var isMaximized = Before == WindowState.Maximized;
        // It fills the screen it is on now, also when it was moved there meanwhile.
        if (window.WindowState == WindowState.Maximized && Box().On(Areas()) is var screen && screen != box.On(Areas())) box = box with { Left = screen.Left, Top = screen.Top };
        return Of(box, bounds.Width, bounds.Height, isMaximized);
    }

    private WindowPlace Of(ScreenBox box, double width, double height, bool isMaximized) => new(box.Left, box.Top, width, height, isMaximized)
    {
        Scale = Scale(), On = string.Join(';', screens().Where(s => s.Whole.And(box) is { Width: > 0, Height: > 0 }).Select(s => s.Name)),
    };

    private IReadOnlyList<ScreenBox> Areas() => [.. screens().Select(s => s.Area)];

    /// Its screens are as they were, and enough of its title bar is on one of them to take hold of it. So it can also reach over two screens or an edge.
    public static bool CanStay(WindowPlace place, IReadOnlyList<ScreenNow> there)
    {
        const int title = 32, hold = 100;
        if (place.On.Length == 0 || place.On.Split(';').Except(there.Select(s => s.Name)).Any()) return false;
        return there.Any(s => (place.Box with { Height = (int)(title * s.Scale) }).And(s.Area) is var bar && bar.Height >= title * s.Scale / 2 && bar.Width >= hold * s.Scale);
    }

    /// Wholly on the screen that has most of it, or else the nearest, and as large there as it was, but no larger than that screen.
    private ScreenBox Moved(WindowPlace place, IReadOnlyList<ScreenNow> there)
    {
        var screen = ScreenNow.Of(place.Box, there);
        var (room, scale) = (screen.Room, screen.Scale);
        return new ScreenBox(place.Left, place.Top, (int)Math.Round(Math.Max(place.Width, least().Width) * scale), (int)Math.Round(Math.Max(place.Height, least().Height) * scale)).Inside(room);
    }

    /// In real pixels, because the screens may be scaled differently.
    public void Put(WindowPlace place)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        const uint keepSize = 0x1, keepOrderAndFocus = 0x4 | 0x10;
        var there = screens();
        var box = CanStay(place, there) ? place.Box : Moved(place, there);
        // It takes the scale of the screen it is on, so it goes there first.
        SetWindowPos(handle, 0, box.Left, box.Top, 0, 0, keepSize | keepOrderAndFocus);
        var screen = ScreenNow.Of(box, there);
        // A new window can be so wide that most of it still lies on the next screen. A small one doesn't.
        if (Scale() != screen.Scale)
        {
            (window.MinWidth, window.MinHeight) = (0, 0);
            var (part, small) = (box.And(screen.Area), (int)(100 * screen.Scale));
            var inside = new ScreenBox(part.Left, part.Top, small, small).Inside(screen.Area);
            SetWindowPos(handle, 0, inside.Left, inside.Top, inside.Width, inside.Height, keepOrderAndFocus);
        }
        var scale = Scale();
        (window.MinWidth, window.MinHeight) = (Math.Min(least().Width, screen.Area.Width / scale), Math.Min(least().Height, screen.Area.Height / scale));
        // Saved with smaller text. Windows would let it grow from its corner, off the screen.
        if (GrowingWindow.AtLeast(window, box, scale) is var larger && larger != box) box = larger.Inside(screen.Room);
        (window.Width, window.Height) = (box.Width / scale, box.Height / scale);
        window.UpdateLayout();
        SetWindowPos(handle, 0, box.Left, box.Top, box.Width, box.Height, keepOrderAndFocus);
    }

    private double Scale() => GetDpiForWindow(new WindowInteropHelper(window).EnsureHandle()) / 96.0;
    public ScreenBox Box() => GetWindowRect(new WindowInteropHelper(window).Handle, out var r) ? new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) : default;

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
