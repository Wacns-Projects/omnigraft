using System.Windows;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace OmniGraft.App;

internal static class OnScreen
{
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
