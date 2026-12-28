using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using OmniGraft.Core;
using Forms = System.Windows.Forms;

namespace OmniGraft.App;

/// <summary>Where the window was: its corner in real pixels, and its size in the units of WPF, as screens may be scaled differently.
/// For one that filled the screen, it is the place it goes back to.</summary>
internal sealed record WindowPlace(int Left, int Top, double Width, double Height, bool IsMaximized = false)
{
    /// Of the screen it was on. The size times this is the size in real pixels.
    public double Scale { get; init; } = 1;
    /// The screens it was on, as ScreenNow.Name has them.
    public string On { get; init; } = "";

    [System.Text.Json.Serialization.JsonIgnore]
    public ScreenBox Box => new(Left, Top, (int)Math.Round(Width * Scale), (int)Math.Round(Height * Scale));
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsUsable => Math.Abs((long)Left) < 1_000_000 && Math.Abs((long)Top) < 1_000_000 && Width is > 0 and < 20_000 && Height is > 0 and < 20_000 && Scale is >= 0.5 and <= 10 && On is not null;
}

/// <summary>A screen that is there: the part of it that the taskbar leaves free, and how large Windows draws on it.</summary>
internal sealed record ScreenNow(ScreenBox Area, double Scale)
{
    public ScreenBox Whole { get; init; } = Area;
    /// Another one after its place, size or scale changed.
    public string Name => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Whole.Left} {Whole.Top} {Whole.Width} {Whole.Height} {Scale}");

    /// Where a window can be. Its frame goes on at the sides and below where it can't be seen, so one beside the edge of a screen is a little beyond it.
    public ScreenBox Room
    {
        get
        {
            const int frame = 32, padding = 92;
            var dpi = (uint)Math.Round(96 * Scale);
            var unseen = Math.Max(0, GetSystemMetricsForDpi(frame, dpi) + GetSystemMetricsForDpi(padding, dpi) - 1);
            return new(Area.Left - unseen, Area.Top, Area.Width + 2 * unseen, Area.Height + unseen);
        }
    }

    /// The one that shows most of it, or else the nearest.
    public static ScreenNow Of(ScreenBox box, IReadOnlyList<ScreenNow> screens) => box.On([.. screens.Select(s => s.Area)]) is var area ? screens.First(s => s.Area == area) : screens[0];

    /// Of the monitor itself, wherever it is placed. Empty when Windows doesn't tell.
    public string Id { get; init; } = "";

    /// The main one first.
    public static IReadOnlyList<ScreenNow> All()
    {
        var all = Forms.Screen.AllScreens;
        return [.. all.OrderByDescending(s => s.Primary).Select(s => new ScreenNow(Of(s.WorkingArea), ScaleOf(s.Bounds)) { Whole = Of(s.Bounds), Id = IdOf(s.DeviceName) })];
    }

    /// The name of the screen, such as DISPLAY2, goes to another monitor when a laptop comes back to its desk. This one stays.
    internal static string IdOf(string screen)
    {
        const uint withPath = 1;
        var monitor = new Monitor { Size = Marshal.SizeOf<Monitor>() };
        return EnumDisplayDevices(screen, 0, ref monitor, withPath) ? monitor.Id ?? "" : "";
    }

    private static ScreenBox Of(System.Drawing.Rectangle r) => new(r.Left, r.Top, r.Width, r.Height);

    private static double ScaleOf(System.Drawing.Rectangle screen)
    {
        const uint nearest = 2;
        return GetDpiForMonitor(MonitorFromPoint(new(screen.Left + screen.Width / 2, screen.Top + screen.Height / 2), nearest), 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Monitor
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text;
        public int State;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }
    [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevices(string screen, uint which, ref Monitor monitor, uint flags);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(System.Drawing.Point point, uint otherwise);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int kind, out uint x, out uint y);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int what, uint dpi);
}

/// <summary>Shows and hides the main window, on a screen that is there, and never without a way back.</summary>
internal sealed partial class WindowKeeper
{
    private readonly MainWindow window;
    private readonly MainModel model;
    private readonly WindowSpot spot;
    private bool wasShown, wasMissing;
    /// The screens it was on when it went away.
    private string on = "";
    /// The X was pressed while an update was being prepared.
    private bool endsAfterUpdate;

    public WindowKeeper(MainWindow window, MainModel model)
    {
        (this.window, this.model) = (window, model);
        spot = new(window, () => MainWindow.Least, () => Screens());
        window.StateChanged += (_, _) => { if (window.WindowState == WindowState.Minimized) on = Place()?.On ?? on; };
        window.StateChanged += (_, _) =>
        {
            if (window.WindowState != WindowState.Minimized) { ShowFamily(); return; }
            // Without a button there it would leave the end of a title bar on the desktop, and without the icon there has to be one.
            StandInTaskbar();
            if (!window.ShowInTaskbar) window.Hide();
        };
        model.PropertyChanged += (_, e) => { if (e.PropertyName is "" && wasShown) StandInTaskbar(); };
        // Hidden, nobody would see why there is no new version.
        model.UpdateAnswered += () => { if (endsAfterUpdate && model.UpdateFailed) Show(); };
        model.UpdateStopped += () => { if (endsAfterUpdate) Show(); };
    }

    /// Whether the icon by the clock is there to click.
    public Func<bool> HasIcon { get; init; } = () => true;
    /// The window that has the keyboard, whosever it is.
    public Func<nint> InFront { get; init; } = WindowFamily.InFront;
    private nint Handle => WindowFamily.Handle(window);
    public Func<IReadOnlyList<ScreenNow>> Screens { get; init; } = () => MainModel.Screens();

    /// Windows starts it with an option that says so. Somebody who starts it by hand wants to see it.
    public static bool ShowsAtStart(bool byWindows, Settings settings, bool noWindow = false) => !noWindow && (!byWindows || settings.ShowAtSignIn);

    public void Show()
    {
        EndComing();
        var (first, wasAway) = (!wasShown, !window.IsVisible || window.WindowState == WindowState.Minimized);
        if (first) PlaceAsBefore();
        // Closed or hidden, it opens anew. Minimized it only comes back, also when it is left out of the taskbar and hidden for that.
        var chosen = !first && !window.IsVisible && window.WindowState != WindowState.Minimized && Place() is { } there ? WindowScreens.Move(Screens(), model.Settings.OpenOn, there) : null;
        // So that it isn't seen where it was.
        if (chosen is { IsMaximized: false }) spot.Put(chosen);
        (wasShown, endsAfterUpdate) = (true, false);
        StandInTaskbar();
        window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = spot.Before;
        TakeKeyboard();
        if (chosen is not null) { MoveTo(chosen); return; }
        if (window.WindowState != WindowState.Normal || !wasAway) return;
        // Windows can change its size as it comes on a screen with another scale. Later on, its screen can be gone.
        if (first && placed is { } saved) spot.Put(saved);
        else if (!first && Place() is { } now && now with { On = on } is var left && !WindowSpot.CanStay(left, Screens())) spot.Put(left);
    }

    /// For the shortcut key: shows it, or hides it when it is in front. It never ends OmniGraft.
    public void Toggle()
    {
        if (!window.IsVisible || !WindowFamily.Has(Handle, InFront())) { Show(); return; }
        Remember();
        on = Place()?.On ?? "";
        PutAway();
    }

    /// Those that went away with the window, and that Windows wouldn't bring back by itself.
    private readonly List<nint> gone = [];

    /// To the clock, or without the icon there to the taskbar. Nothing that was opened from it stays behind alone.
    private void PutAway()
    {
        var (others, waits) = (WindowFamily.Others(Handle), !WindowFamily.CanBeUsed(Handle));
        if (others.Count > 0 || waits || !HasIcon()) window.WindowState = WindowState.Minimized;
        // Windows does it with a dialog, but not with a question that was asked from the dialog.
        foreach (var other in WindowFamily.Others(Handle)) { WindowFamily.Hide(other); gone.Add(other); }
        // While a question waits, the taskbar still shows that there is something.
        if (HasIcon() && !waits) window.Hide();
    }

    private void ShowFamily()
    {
        foreach (var other in gone) WindowFamily.ShowAgain(other);
        gone.Clear();
        // Opened from the taskbar, Windows gives the keyboard to the window itself.
        if (!WindowFamily.CanBeUsed(Handle)) window.Dispatcher.BeginInvoke(TakeKeyboard);
    }

    /// While a question is open, only that can be answered. The window would take the keyboard from it, and do nothing with it.
    private void TakeKeyboard() => WindowFamily.BringForward(window);

    /// Without the icon by the clock, only the taskbar leads back to the window, so it is there then whatever was chosen.
    private void StandInTaskbar()
    {
        var wanted = !model.OutOfTaskbar || !HasIcon();
        if (window.ShowInTaskbar == wanted) return;
        if (!wanted && window.WindowState == WindowState.Minimized) window.Hide();
        // Windows takes notice only while the window is hidden.
        var (handle, wasActive) = (new WindowInteropHelper(window).Handle, window.IsActive);
        const int hide = 0, show = 5, showWithoutFocus = 8;
        if (window.IsVisible) ShowWindow(handle, hide);
        window.ShowInTaskbar = wanted;
        if (window.IsVisible) ShowWindow(handle, wasActive ? show : showWithoutFocus);
    }

    /// The X was pressed. False when that is to end OmniGraft.
    public bool Close()
    {
        Remember();
        on = Place()?.On ?? "";
        // An update that is being prepared ends OmniGraft itself. Ending it now would lose the update.
        endsAfterUpdate = model.Settings.QuitOnClose && model.IsUpdating;
        if (model.Settings.QuitOnClose && !endsAfterUpdate) return false;
        // Without its icon nobody could get it back, so it stays in the taskbar.
        PutAway();
        return true;
    }

    /// Called every minute. Explorer takes the icon away while it starts anew, so once isn't enough.
    public void LookForIcon()
    {
        if (window.IsVisible) StandInTaskbar();
        var isLost = !window.IsVisible && !HasIcon();
        (var show, wasMissing) = (isLost && wasMissing, isLost && !wasMissing);
        if (show) StandBy();
    }

    /// Not on screen, but with a button in the taskbar that leads to it.
    /// <param name="asItWas">After an update, it was minimized there and nobody opened it anew.</param>
    public void StandBy(bool asItWas = false)
    {
        if (!wasShown) PlaceAsBefore(asItWas);
        wasShown = true;
        StandInTaskbar();
        window.WindowState = WindowState.Minimized;
        var activates = window.ShowActivated;
        window.ShowActivated = false;
        window.Show();
        window.ShowActivated = activates;
        // Windows never saw it fill the screen, and would open it from the taskbar at its normal size.
        if (spot.Before != WindowState.Maximized) return;
        const int minimizedWithoutFocus = 7, toMaximized = 2;
        var (handle, placement) = (new WindowInteropHelper(window).Handle, new Placement { Length = Marshal.SizeOf<Placement>() });
        if (!GetWindowPlacement(handle, ref placement)) return;
        (placement.Flags, placement.Show) = (placement.Flags | toMaximized, minimizedWithoutFocus);
        SetWindowPlacement(handle, ref placement);
    }

    /// Saves its place and page. Before it was shown for the first time, it has none.
    public void Remember()
    {
        if (!wasShown) return;
        var (place, others) = (Place(), window.RememberOuts());
        if (!others && place == model.Settings.WindowPlace && window.PageNow == model.Settings.LastPage) return;
        (model.Settings.WindowPlace, model.Settings.LastPage) = (place, window.PageNow);
        model.SaveSettings();
    }

    private WindowPlace? Place() => spot.Now(model.Settings.WindowPlace);

    /// One that fills its screen has to leave it first, or Windows would keep it there.
    private void MoveTo(WindowPlace place)
    {
        window.WindowState = WindowState.Normal;
        spot.Put(place);
        // Windows can change its size as it comes on a screen with another scale.
        spot.Put(place);
        if (place.IsMaximized) window.WindowState = WindowState.Maximized;
    }

    /// Where it was put when it opened first: where it was the last time, or on the chosen screen.
    private WindowPlace? placed;

    private void PlaceAsBefore(bool asItWas = false)
    {
        var last = model.Settings.WindowPlace;
        placed = (asItWas && last is not null ? null : WindowScreens.Move(Screens(), model.Settings.OpenOn, last ?? new(0, 0, window.Width, window.Height))) ?? last;
        if (placed is not { } saved) return;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        spot.Put(saved);
        if (saved.IsMaximized) window.WindowState = spot.Before = WindowState.Maximized;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Placement { public int Length, Flags, Show, MinLeft, MinTop, MaxLeft, MaxTop; public Rect Normal; }
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(nint window, ref Placement placement);
    [DllImport("user32.dll")] private static extern bool SetWindowPlacement(nint window, ref Placement placement);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int how);
}
