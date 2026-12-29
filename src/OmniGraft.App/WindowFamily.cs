using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using OmniGraft.Core;

namespace OmniGraft.App;

/// What stays above our other windows, from the lowest.
internal enum OnTop { Limits, Dictation, Question }

/// <summary>A window and all that belongs to it: its dialogs, the questions and file dialogs of Windows, and their own ones.</summary>
internal static class WindowFamily
{
    public static nint Handle(Window window) => new WindowInteropHelper(window).Handle;

    /// Whether this window is that one, or was opened from it. Not by Windows' root owner, as a window without a button in the taskbar has a hidden one above it.
    public static bool Has(nint family, nint window)
    {
        for (var steps = 0; window != 0 && steps < 32; steps++, window = GetWindow(window, 4 /* GW_OWNER */))
            if (window == family) return true;
        return false;
    }

    /// Those that can be seen, without the first one. Not lists and tips, which have no title bar and go away by themselves.
    public static IReadOnlyList<nint> Others(nint family) => [.. Seen().Where(w => w != family && HasTitle(w) && Has(family, w))];

    /// Whether a restart would take a window from the person, wherever it is now: also a dialog or a page that was put away with the window it belongs to.
    /// Minimized, the main window itself comes back so.
    public static bool AnyOpen(Window main, Window panel, bool butMain = false) => All().Any(handle => (HwndSource.FromHwnd(handle)?.RootVisual as Window) switch
    {
        null => HasTitle(handle) && (IsWindowVisible(handle) || IsPutAway(handle)),
        var its when butMain && (its == main || its == panel) => false,
        var its when its == main && its.WindowState == WindowState.Minimized => false,
        // These are only hidden when they are closed, and kept for the next time.
        var its when its == main || its == panel || its is DictationBar => its.IsVisible,
        // Limits that stay on screen come back by themselves, so they count only while they are used.
        var limits when limits is MiniWindow or EdgeWindow or WidgetWindow => limits.IsVisible && (limits.IsMouseOver || limits.IsKeyboardFocusWithin),
        var its => its.IsLoaded,
    });

    /// A question of Windows that was hidden with the window that waits for its answer.
    private static bool IsPutAway(nint window)
    {
        var name = new char[16];
        return GetWindow(window, 4) is not 0 and var owner && !IsWindowEnabled(owner) && new string(name, 0, GetClassName(window, name, name.Length)) == "#32770";
    }

    public static bool CanBeUsed(nint window) => IsWindowEnabled(window);
    public static nint InFront() => GetForegroundWindow();
    public static void Bring(nint window) { Lift(window); SetActiveWindow(window); SetForegroundWindow(window); }
    /// Above the others, without the keyboard. Windows itself raises neither one that is active already nor always one that can't be used.
    public static void Lift(nint window) => SetWindowPos(window, 0, 0, 0, 0, 0, 0x1 | 0x2 | 0x10);
    public static void Hide(nint window) => ShowWindow(window, 0);
    /// Without the keyboard.
    public static void ShowAgain(nint window) => ShowWindow(window, 8);

    /// The window that has to be answered first, whichever of ours it belongs to: it can be used, and the one it was opened from can't. Or 0.
    public static nint InTheWay() => Seen().FirstOrDefault(w => HasTitle(w) && CanBeUsed(w) && GetWindow(w, 4) is not 0 and var owner && IsWindowVisible(owner) && !CanBeUsed(owner));

    /// The one rule for bringing a window of ours to the front. While a dialog is open, only that can be used, so it always comes before the window that it blocks, whichever window it was
    /// opened from. False when the dialog can't be found, because it went away with a window that is hidden.
    public static bool BringForward(Window window)
    {
        var its = Handle(window);
        if (CanBeUsed(its)) { window.Activate(); return true; }
        if (Others(its).FirstOrDefault(CanBeUsed) is not 0 and var question) { Bring(question); return true; }
        // It is in the taskbar with the window it was opened from.
        if (InTheWay() is 0 && PutAway() is not 0 and var owner) ShowWindow(owner, 9 /* SW_RESTORE */);
        if (InTheWay() is var dialog && dialog == 0) return false;
        // This window was asked for, so it comes as well.
        window.Activate();
        Lift(its);
        Bring(dialog);
        return true;
    }

    /// The window in the taskbar that waits for an answer to its dialog. Or 0.
    private static nint PutAway() => All().Where(w => HasTitle(w) && CanBeUsed(w)).Select(w => GetWindow(w, 4)).FirstOrDefault(o => o is not 0 && !CanBeUsed(o) && IsWindowVisible(o) && IsIconic(o));

    /// Those of this thread, the highest first.
    private static List<nint> All()
    {
        var found = new List<nint>();
        EnumThreadWindows(GetCurrentThreadId(), (window, _) => { found.Add(window); return true; }, 0);
        return found;
    }
    private static List<nint> Seen() => All().FindAll(IsWindowVisible);

    private static bool HasTitle(nint window) { const int title = 0xC00000; return (GetWindowLong(window, -16) & title) == title; }

    // What stays above.

    /// Those that are open now and stay above our other windows, for their thread.
    [ThreadStatic] private static List<(Window Window, OnTop Place)>? kept;
    /// Those that the person can keep above others.
    [ThreadStatic] private static List<Window>? ordinary;
    [ThreadStatic] private static bool raises;

    /// It stays above our other windows, also above those that are kept above others themselves, for as long as it is Topmost.
    public static void KeepOnTop(Window window, OnTop place)
    {
        (kept ??= []).Add((window, place));
        window.Closed += (_, _) => kept?.RemoveAll(k => k.Window == window);
        Watch(window);
    }

    static WindowFamily()
    {
        // A dialog can come above without its window moving, and be moved itself.
        EventManager.RegisterClassHandler(typeof(Window), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, _) => { Watch((Window)s); Raise(); }), true);
        EventManager.RegisterClassHandler(typeof(Window), Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, _) => ((Window)s).Dispatcher.BeginInvoke(Raise)), true);
    }

    /// The window is above others for as long as the person wants that.
    public static void Follow(Window window, MainModel model)
    {
        (ordinary ??= []).Add(window);
        window.Closed += (_, _) => ordinary?.Remove(window);
        window.SetBinding(Window.TopmostProperty, new Binding(nameof(MainModel.WindowOnTop)) { Source = model, Mode = BindingMode.OneWay });
        Watch(window);
    }

    private static readonly DependencyProperty IsWatchedProperty = DependencyProperty.RegisterAttached("IsWatched", typeof(bool), typeof(WindowFamily));

    /// Windows tells each window that it was moved, sized or came to another place in the order, whatever did that: a click, a setting, or a question of Windows that takes it along.
    private static void Watch(Window window)
    {
        if ((bool)window.GetValue(IsWatchedProperty)) return;
        window.SetValue(IsWatchedProperty, true);
        void Listen() => HwndSource.FromHwnd(Handle(window))!.AddHook((nint _, int message, nint _, nint what, ref bool _) =>
        {
            const int positionChanged = 0x47;
            const uint same = 0x1 | 0x2 | 0x4, shown = 0x40;
            if (message == positionChanged && Marshal.PtrToStructure<Position>(what).Flags is var flags && ((flags & same) != same || (flags & shown) != 0)) Raise();
            return 0;
        });
        if (Handle(window) != 0) Listen(); else window.SourceInitialized += (_, _) => Listen();
    }

    /// Puts back what is covered by something of ours that belongs below it, and leaves the rest alone.
    private static void Raise()
    {
        if (raises) return;
        raises = true;
        try
        {
            // One of a window that isn't kept above others can't be answered under one that is, and that can't be used until then.
            if (InTheWay() is not 0 and var dialog && Above(dialog).Any(w => IsTopmost(w) && !CanBeUsed(w) && !Has(w, dialog) && Overlap(w, dialog))) PutOnTop(dialog);
            foreach (var (window, place) in (kept ?? []).Where(k => k.Window.Topmost).OrderBy(k => k.Place).ToList())
            {
                var its = Handle(window);
                if (its != 0 && IsWindowVisible(its) && Above(its).Any(w => Covers(w, its, place))) PutOnTop(its);
            }
        }
        finally { raises = false; }
    }

    private static IEnumerable<nint> Above(nint window) => Seen().TakeWhile(w => w != window);
    private static bool IsTopmost(nint window) => (GetWindowLong(window, -20) & 0x8) != 0;
    private static void PutOnTop(nint window) => SetWindowPos(window, -1 /* HWND_TOPMOST */, 0, 0, 0, 0, 0x1 | 0x2 | 0x10);

    /// Otherwise a click on one screen would put the limits over a film on another.
    private static bool Overlap(nint one, nint other) => Area(one).And(Area(other)) is { Width: > 0, Height: > 0 };

    private static ScreenBox Area(nint window)
    {
        if (!GetWindowRect(window, out var r)) return default;
        var all = new ScreenBox(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        // The frame of a maximized window goes on beyond its screen, where it can't be seen.
        return IsZoomed(window) && System.Windows.Forms.Screen.FromHandle(window).Bounds is var screen ? all.And(new(screen.Left, screen.Top, screen.Width, screen.Height)) : all;
    }

    private static bool Covers(nint above, nint its, OnTop place)
    {
        if (Has(its, above) || !Overlap(above, its)) return false;
        if (kept!.Find(k => Has(Handle(k.Window), above)) is { Window: not null } other) return other.Place < place;
        // An open list or menu may lie over the limits, but nothing over a question.
        return place == OnTop.Question || HasTitle(above) && ordinary?.Exists(o => Has(Handle(o), above)) == true;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Position { public nint Window, After; public int X, Y, Width, Height; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    private delegate bool Look(nint window, nint more);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint thread, Look look, nint more);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern int GetWindowLong(nint window, int what);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")] private static extern int GetClassName(nint window, [Out] char[] name, int most);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int how);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint which);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint SetActiveWindow(nint window);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
