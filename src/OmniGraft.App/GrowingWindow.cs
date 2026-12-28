using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A window whose least size grows with the text. It fits the screen it is on, by the same rule as WindowKeeper, and stays inside it when it has to grow.</summary>
internal static class GrowingWindow
{
    /// As TextSize.Follow does, for a window of any size that has a least one.
    public static void Follow(Window window, FrameworkElement root, Func<Size> least, Action? then = null)
    {
        // It fills its screen or is in the taskbar, and Windows lets it grow from its old corner when it comes back.
        var waits = false;
        TextSize.Follow(window, root, _ =>
        {
            var before = window.WindowState == WindowState.Normal ? Rect.Empty : window.RestoreBounds;
            Fit(window, least());
            waits |= !before.IsEmpty && (before.Width < window.MinWidth || before.Height < window.MinHeight);
            then?.Invoke();
        });
        window.StateChanged += (_, _) =>
        {
            if (!waits || window.WindowState != WindowState.Normal) return;
            waits = false;
            window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => KeepInside(window));
        };
    }

    /// The least size, or what its screen has room for. A window that was large enough stays where the person put it, also over an edge.
    internal static void Fit(Window window, Size least, IReadOnlyList<ScreenNow>? screens = null)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0 || !GetWindowRect(handle, out var r))
        {
            // Not made yet. It opens on the main screen, or WindowKeeper places it.
            (window.MinWidth, window.MinHeight) = (Math.Min(least.Width, SystemParameters.WorkArea.Width), Math.Min(least.Height, SystemParameters.WorkArea.Height));
            return;
        }
        var (box, scale) = (Of(r), GetDpiForWindow(handle) / 96.0);
        var screen = ScreenNow.Of(box, screens ?? ScreenNow.All());
        (window.MinWidth, window.MinHeight) = (Math.Min(least.Width, screen.Area.Width / scale), Math.Min(least.Height, screen.Area.Height / scale));
        if (window.WindowState != WindowState.Normal) return;
        if (AtLeast(window, box, scale) is var wanted && wanted != box) Put(handle, wanted.Inside(screen.Room));
    }

    /// The same place, as large as the window has to be.
    internal static ScreenBox AtLeast(Window window, ScreenBox box, double scale) =>
        box with { Width = Math.Max(box.Width, (int)Math.Round(window.MinWidth * scale)), Height = Math.Max(box.Height, (int)Math.Round(window.MinHeight * scale)) };

    /// For a window with another size than before: back inside the screen that has most of it.
    internal static void KeepInside(Window window)
    {
        window.UpdateLayout();
        var handle = new WindowInteropHelper(window).Handle;
        if (window.WindowState != WindowState.Normal || !GetWindowRect(handle, out var r)) return;
        var box = Of(r);
        if (box.Inside(ScreenNow.Of(box, ScreenNow.All()).Room) is var inside && inside != box) Put(handle, inside);
    }

    private static void Put(nint handle, ScreenBox box)
    {
        const uint keepOrderAndFocus = 0x4 | 0x10;
        SetWindowPos(handle, 0, box.Left, box.Top, box.Width, box.Height, keepOrderAndFocus);
    }

    private static ScreenBox Of(Edges r) => new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);

    [StructLayout(LayoutKind.Sequential)] private struct Edges { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Edges edges);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}

/// <summary>Dialogs and questions read the text size once, as most are gone before it changes. This carries it to those that are open when it does.</summary>
internal static class OpenDialogs
{
    /// After every window that follows by itself, which are told by having the new size already.
    public static void Follow()
    {
        foreach (var source in PresentationSource.CurrentSources.OfType<HwndSource>().Where(s => s.CheckAccess()).ToList())
            if (source.RootVisual is Window window && window.FindName("Root") is FrameworkElement { LayoutTransform: ScaleTransform old } root && old.ScaleX != TextSize.Scale)
                Resize(window, root, old.ScaleX);
    }

    /// The sizes of a window without any zoom, and how large it was made last. The screen can have cut that, so the next zoom doesn't begin there.
    private sealed class Own
    {
        public double MostHeight, LeastWidth, LeastHeight, Width, Height;
        public Size Made = Size.Empty;
    }
    private static readonly DependencyProperty OwnProperty = DependencyProperty.RegisterAttached(nameof(Own), typeof(object), typeof(OpenDialogs));

    /// Makes a dialog as large as it should be at this text size. Its own size is kept, because the screen can have cut it here.
    public static void Fit(Window window, double width, double height = 0, double mostHeight = double.PositiveInfinity, double leastWidth = 0, double leastHeight = 0)
    {
        var (room, now) = (SystemParameters.WorkArea, TextSize.Scale);
        window.Width = Math.Min(width * now, room.Width);
        if (height > 0) window.Height = Math.Min(height * now, room.Height);
        if (double.IsFinite(mostHeight)) window.MaxHeight = Math.Min(mostHeight * now, room.Height);
        (window.MinWidth, window.MinHeight) = (Math.Min(leastWidth * now, room.Width), Math.Min(leastHeight * now, room.Height));
        window.SetValue(OwnProperty, new Own
        {
            MostHeight = mostHeight, LeastWidth = leastWidth, LeastHeight = leastHeight, Width = width, Height = height,
            Made = new(window.Width, height > 0 ? window.Height : 0),
        });
    }

    private static void Resize(Window window, FrameworkElement root, double before)
    {
        var room = SystemParameters.WorkArea;
        if (window.GetValue(OwnProperty) is not Own own)
            window.SetValue(OwnProperty, own = new()
            {
                // As high as the screen is no size of its own, and stays.
                MostHeight = window.MaxHeight < room.Height ? window.MaxHeight / before : double.PositiveInfinity,
                LeastWidth = window.MinWidth / before, LeastHeight = window.MinHeight / before,
            });
        // For the first time, or the person made it another size since.
        if (own.Made.IsEmpty || Math.Abs(own.Made.Width - window.ActualWidth) > 1) own.Width = window.ActualWidth / before;
        if (own.Made.IsEmpty || Math.Abs(own.Made.Height - window.ActualHeight) > 1) own.Height = window.ActualHeight / before;
        var now = TextSize.Scale;
        root.LayoutTransform = new ScaleTransform(now, now);
        if (double.IsFinite(own.MostHeight)) window.MaxHeight = Math.Min(own.MostHeight * now, room.Height);
        (window.MinWidth, window.MinHeight) = (Math.Min(own.LeastWidth * now, room.Width), Math.Min(own.LeastHeight * now, room.Height));
        if (window.SizeToContent is SizeToContent.Manual or SizeToContent.Height) window.Width = Math.Min(own.Width * now, room.Width);
        if (window.SizeToContent is SizeToContent.Manual or SizeToContent.Width) window.Height = Math.Min(own.Height * now, room.Height);
        GrowingWindow.KeepInside(window);
        own.Made = new(window.ActualWidth, window.ActualHeight);
    }
}
