using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace OmniGraft.App;

/// How the window comes back that an update found left behind others.
internal sealed partial class WindowKeeper
{
    /// Null once the window is back, or somebody opened it meanwhile and has it as usual.
    private QuietShow? coming;
    /// Replaced by tests, which have only one desktop.
    public Func<nint, Guid, Func<bool>, Task<bool>> ToDesktop { get; init; } = Desktops.MoveAsync;

    private void EndComing() { coming?.Dispose(); coming = null; }

    /// Where it was and as large, behind the windows it was behind, and never active. So Windows has no reason to flash its button either.
    public async Task ShowBehind(LeftWindow left)
    {
        PlaceAsBefore(asItWas: true);
        wasShown = true;
        StandInTaskbar();
        var fills = window.WindowState == WindowState.Maximized;
        // WPF refuses to open one that fills its screen without making it active.
        window.WindowState = WindowState.Normal;
        var isElsewhere = left.Desktop != default;
        // Alone on another desktop or the first one there, it had none above it.
        var place = isElsewhere && left.Above.Count == 0 ? QuietShow.Top : QuietShow.PlaceIn(left.Above, isElsewhere ? 0 : InFront());
        using var quiet = coming = new QuietShow(new WindowInteropHelper(window).EnsureHandle(), place);
        var activates = window.ShowActivated;
        window.ShowActivated = false;
        window.Show();
        window.ShowActivated = activates;
        // Windows can change its size as it comes on a screen with another scale.
        if (placed is { } saved) spot.Put(saved);
        if (fills) window.WindowState = WindowState.Maximized;
        // On the desktop on screen it would be in the way, and it was nowhere to be seen before.
        if (isElsewhere && !await ToDesktop(Handle, left.Desktop, () => coming == quiet) && coming == quiet && window.IsVisible) window.WindowState = WindowState.Minimized;
        if (coming == quiet) coming = null;
    }
}

/// <summary>For as long as this is held, the window comes and changes at one place behind others, without the keyboard, and is seen only at the end.</summary>
internal sealed class QuietShow : IDisposable
{
    private readonly HwndSource source;
    private readonly nint window, after, hook;
    // Windows calls it, so it has to stay.
    private readonly HookCall refuses;

    public QuietShow(nint window, nint after)
    {
        (this.window, this.after, source) = (window, after, HwndSource.FromHwnd(window)!);
        source.AddHook(Keep);
        const int aboutWindows = 5, activate = 5;
        refuses = (code, what, more) => code == activate && what == window ? 1 : CallNextHookEx(0, code, what, more);
        hook = SetWindowsHookEx(aboutWindows, refuses, 0, GetCurrentThreadId());
        Cloak(true);
    }

    /// The first of the windows that don't stay above others.
    public const nint Top = 0;

    /// Right under the lowest of those that are still there, in the order they have now, as the person can have clicked one meanwhile. Under all when none is there.
    /// When that one stays above others, ours was the first of the rest. Right under it, Windows would keep ours above others too. The window in use stays above ours in any case.
    public static nint PlaceIn(IReadOnlyList<OtherAbove> above, nint inFront)
    {
        const nint bottom = 1;
        nint lowest = 0;
        EnumWindows((window, _) =>
        {
            if (IsWindowVisible(window) && GetWindowThreadProcessId(window, out var process) != 0 && above.Contains(new(window, process))) lowest = window;
            return true;
        }, 0);
        if (lowest == 0) return bottom;
        if (!StaysOnTop(lowest)) return lowest;
        return inFront == 0 || StaysOnTop(inFront) || LeftBehind.IsDesktop(inFront) ? Top : inFront;
    }

    private static bool StaysOnTop(nint window)
    {
        const int extendedStyle = -20, onTop = 8;
        return (GetWindowLongPtr(window, extendedStyle) & onTop) != 0;
    }

    /// Before Windows moves, shows or fills a screen with it.
    private nint Keep(nint _, int message, nint what, nint its, ref bool handled)
    {
        const int positionChanging = 0x46;
        const uint keepOrder = 0x4, withoutKeyboard = 0x10;
        if (message != positionChanging) return 0;
        var place = Marshal.PtrToStructure<Position>(its);
        (place.After, place.Flags) = (after, place.Flags & ~keepOrder | withoutKeyboard);
        Marshal.StructureToPtr(place, its, false);
        return 0;
    }

    private void Cloak(bool on) { var its = on ? 1 : 0; _ = DwmSetWindowAttribute(window, 13, ref its, sizeof(int)); }

    private bool isOver;
    public void Dispose()
    {
        if (isOver) return;
        isOver = true;
        source.RemoveHook(Keep);
        if (hook != 0) UnhookWindowsHookEx(hook);
        Cloak(false);
    }

    private delegate bool Each(nint window, nint _);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Each each, nint _);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int which);
    private delegate nint HookCall(int code, nint what, nint more);
    [StructLayout(LayoutKind.Sequential)] private struct Position { public nint Window, After; public int X, Y, Width, Height; public uint Flags; }
    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW")] private static extern nint SetWindowsHookEx(int kind, HookCall call, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint what, nint more);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
