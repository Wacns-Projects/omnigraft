using System.Runtime.InteropServices;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A window on screen, as far as it matters for whether a program fills the screen.</summary>
internal sealed record OtherWindow(ScreenBox Box, bool HasTitle, bool IsMaximized, bool StaysOnTop = false);

/// <summary>Tells whether a program fills a screen, such as a film, a game or a presentation. Nothing is read of what it shows.</summary>
internal static class FullScreen
{
    /// Replaced by tests, which run where no other program has a window.
    internal static Func<ScreenBox, bool> Fills = screen => FillsNow(All(), screen);

    /// Only the uppermost window on that screen counts, also when the person works on another one. A maximized window with a title covers a screen without a taskbar too.
    internal static bool FillsNow(IEnumerable<OtherWindow> fromTheTop, ScreenBox screen) =>
        fromTheTop.FirstOrDefault(w => Counts(w, screen)) is { } top && top.Box.And(screen) == screen && !(top.IsMaximized && top.HasTitle);

    /// Most of it is on that screen, and it can be what the person works with there. A small one that stays on top is there whatever is behind it,
    /// such as a film in a corner, and some programs keep a window that is too small to see.
    private static bool Counts(OtherWindow window, ScreenBox screen)
    {
        var both = window.Box.And(screen);
        long shown = (long)both.Width * both.Height, all = (long)screen.Width * screen.Height;
        return 2 * shown > Math.Min((long)window.Box.Width * window.Box.Height, all) && shown * (window.StaysOnTop ? 2 : 100) > all;
    }

    private static List<OtherWindow> All()
    {
        var all = new List<OtherWindow>();
        var name = new char[64];
        EnumWindows((window, _) =>
        {
            const int style = -16, extended = -20, cloaked = 14;
            const long hasTitle = 0xC00000, onTop = 0x8, tool = 0x80, clickThrough = 0x20, neverActive = 0x08000000;
            var kind = GetWindowLongPtr(window, extended);
            // The rings, their details and the bar of the dictation are left out by this too. Our other windows count like those of any program.
            if (!IsWindowVisible(window) || IsIconic(window) || (kind & (tool | clickThrough | neverActive)) != 0) return true;
            // Those that Windows keeps ready or on another desktop.
            if (DwmGetWindowAttribute(window, cloaked, out var hidden, sizeof(int)) == 0 && hidden != 0) return true;
            // The desktop itself, and what Windows lays over all of it, such as the start menu.
            if (new string(name, 0, GetClassName(window, name, name.Length)) is "Progman" or "WorkerW" or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow") return true;
            if (!GetWindowRect(window, out var r) || r.Right <= r.Left || r.Bottom <= r.Top) return true;
            all.Add(new(new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top), (GetWindowLongPtr(window, style) & hasTitle) == hasTitle, IsZoomed(window), (kind & onTop) != 0));
            return true;
        }, 0);
        return all;
    }

    private delegate bool Each(nint window, nint _);
    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool EnumWindows(Each each, nint _);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Box box);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, char[] name, int length);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int which);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
}
