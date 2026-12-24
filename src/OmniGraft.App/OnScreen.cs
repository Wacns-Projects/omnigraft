using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace OmniGraft.App;

internal static class OnScreen
{
    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Box box);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    /// In the middle of a window that doesn't own it, and whole on the same screen. In real pixels, because the same Left can be a place on two screens of different scale.
    public static void Centre(Window window, Window over)
    {
        if (PresentationSource.FromVisual(over) is not HwndSource source) return;
        var area = Forms.Screen.FromHandle(source.Handle).WorkingArea;
        // A window that fills the screen, or is only in the taskbar, names the place it had before.
        if (over.WindowState != WindowState.Normal || !GetWindowRect(source.Handle, out var its)) its = new() { Left = area.Left, Top = area.Top, Right = area.Right, Bottom = area.Bottom };
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        var handle = new WindowInteropHelper(window).EnsureHandle();
        const uint keepSizeOrderAndFocus = 0x0001 | 0x0004 | 0x0010;
        // Twice, as coming to a screen of another scale changes its size.
        for (var i = 0; i < 2 && GetWindowRect(handle, out var own); i++)
        {
            var (width, height) = (own.Right - own.Left, own.Bottom - own.Top);
            SetWindowPos(handle, 0, Math.Max(area.Left, Math.Min((its.Left + its.Right - width) / 2, area.Right - width)), Math.Max(area.Top, Math.Min((its.Top + its.Bottom - height) / 2, area.Bottom - height)), 0, 0, keepSizeOrderAndFocus);
        }
    }

    /// A window grows downwards when it has more to show, so it moves up before its end leaves the screen.
    public static void Keep(Window window)
    {
        if (PresentationSource.FromVisual(window) is not HwndSource { CompositionTarget: { } target } source) return;
        var area = Forms.Screen.FromHandle(source.Handle).WorkingArea;
        var (start, end) = (target.TransformFromDevice.Transform(new Point(area.Left, area.Top)), target.TransformFromDevice.Transform(new Point(area.Right, area.Bottom)));
        window.MaxHeight = Math.Min(window.MaxHeight, end.Y - start.Y);
        if (window.Top + window.ActualHeight > end.Y) window.Top = Math.Max(start.Y, end.Y - window.ActualHeight);
    }
}
