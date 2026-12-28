using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;
using Forms = System.Windows.Forms;

namespace OmniGraft.App;

/// <summary>A small window that stays on screen with a few limits. It only shows what was read anyway, and never takes the keyboard by itself.</summary>
internal partial class MiniWindow : Window
{
    public static readonly DependencyProperty IsWideProperty = DependencyProperty.Register(nameof(IsWide), typeof(bool), typeof(MiniWindow));
    public static readonly DependencyProperty NameWidthProperty = DependencyProperty.Register(nameof(NameWidth), typeof(double), typeof(MiniWindow), new(LongestName));
    private const int StartWidth = 300, Gap = 24;
    private const double LongestName = 110;

    private readonly MainModel model;
    /// The lines on screen, one for each limit.
    private readonly HashSet<Grid> shown = [];
    private readonly DispatcherTimer settled = new() { Interval = TimeSpan.FromSeconds(1) };
    /// Runs after a move that wasn't a drag. When Windows did it because a screen is gone, it tells so within this time.
    private readonly DispatcherTimer moved = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool placing;
    private ScreenBox placeBefore;
    /// The person is moving or sizing it, from this height on. Not in pixels, as those change with the screen.
    private double? heightBefore;
    /// It was sized, not only moved. What it shows can change its height meanwhile too.
    private bool pulled;
    private bool fitted;

    public MiniWindow(MainModel model)
    {
        this.model = model;
        DataContext = model;
        InitializeComponent();
        Languages.Dress(this);
        DemoPart.Show(model);
        if (model.Scene is not null) Title = $"{Title} - {DemoMark.Title}";
        WindowFamily.KeepOnTop(this, OnTop.Limits);
        Width = StartWidth * TextSize.Scale;
        TextSize.Follow(this, Root, times =>
        {
            (MinWidth, MinHeight, Width) = (LeastWidth(SystemParameters.WorkArea.Width), 90, Math.Min(Width * times, SystemParameters.WorkArea.Width));
            if (SizeToContent == SizeToContent.Manual) Height *= times;
            if (fitted && !moved.IsEnabled) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Place);
        });
        Fill();
        model.UsageShown += Fill;
        model.PropertyChanged += Changed;
        settled.Tick += (_, _) => { settled.Stop(); Place(); };
        Closed += (_, _) => { model.UsageShown -= Fill; model.PropertyChanged -= Changed; settled.Stop(); moved.Stop(); };
        moved.Tick += (_, _) => { moved.Stop(); if (IsVisible && WindowState == WindowState.Normal) Remember(false); };
        LocationChanged += (_, _) =>
        {
            if (placing || !fitted || heightBefore is not null || settled.IsEnabled) return;
            moved.Stop();
            moved.Start();
        };
        SizeChanged += (_, _) =>
        {
            IsWide = ActualWidth / TextSize.Scale >= 400;
            // It grows downwards when there is more to show.
            if (heightBefore is null && fitted && !moved.IsEnabled && SizeToContent == SizeToContent.Height) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Place);
        };
        LayoutUpdated += (_, _) => FitNames();
        SourceInitialized += (_, _) =>
        {
            var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!;
            // Only Close is of use on a window that has no taskbar button.
            const int style = -16, minimizeAndMaximize = 0x20000 | 0x10000;
            SetWindowLong(source.Handle, style, GetWindowLong(source.Handle, style) & ~minimizeAndMaximize);
            source.AddHook(Heard);
        };
    }

    private static double LeastWidth(double room) => Math.Min(230 * TextSize.Scale, room);

    public bool IsWide { get => (bool)GetValue(IsWideProperty); set => SetValue(IsWideProperty, value); }
    /// How long the name of a limit can be. What is left of the limit is what matters, so a long name is cut first.
    public double NameWidth { get => (double)GetValue(NameWidthProperty); set => SetValue(NameWidthProperty, value); }

    private void LineCame(object sender, RoutedEventArgs e)
    {
        shown.Add((Grid)sender);
        // That can be after the last layout.
        FitNames();
    }

    private void LineWent(object sender, RoutedEventArgs e) => shown.Remove((Grid)sender);

    private void FitNames()
    {
        // All lines have the same columns. The figures don't depend on the names, so this settles at once.
        if (shown.FirstOrDefault(l => l.IsVisible && l.ActualWidth > 0) is not { } line) return;
        var columns = line.ColumnDefinitions;
        // Not the width of the line itself, which grows with what is in it.
        var margin = ((FrameworkElement)Scroller.Content).Margin;
        var space = Scroller.ViewportWidth - margin.Left - margin.Right - columns[2].ActualWidth - columns[3].ActualWidth - columns[1].MinWidth - ((FrameworkElement)line.Children[0]).Margin.Right;
        var width = Math.Clamp(space, 20, LongestName);
        if (Math.Abs(width - NameWidth) > 0.1) NameWidth = width;
    }

    /// Keeps it on screen for as long as the person wants it there. OmniGraft's own end closes it without a word about that.
    public static void Follow(MainModel model, Func<bool> quitting, Action<AccountRow?>? show = null, Action? choose = null)
    {
        Window? mini = null;
        void Look()
        {
            if (quitting()) return;
            // In one form at a time.
            if (mini is { } old && (!model.ShowMini || model.MiniIsAtEdge != old is EdgeWindow))
            {
                mini = null;
                old.Close();
            }
            if (!model.ShowMini || mini is not null) return;
            mini = model.MiniIsAtEdge ? new EdgeWindow(model, show, choose) : new MiniWindow(model);
            mini.Closing += (_, _) =>
            {
                if (quitting() || mini is null) return;
                mini = null;
                model.ShowMini = false;
            };
            if (mini is EdgeWindow edge) edge.Open(); else ((MiniWindow)mini).Open();
        }
        model.PropertyChanged += (_, _) => Look();
        Look();
    }

    /// Where it was the last time.
    public void Open()
    {
        new WindowInteropHelper(this).EnsureHandle();
        Place();
        Show();
        fitted = true;
        Place();
    }

    private void Fill()
    {
        var all = MiniLimits.Of(model);
        // The same list again would take away a hint that is being read.
        if (List.ItemsSource is not IReadOnlyList<MiniAccount> old || !old.SequenceEqual(all)) List.ItemsSource = all;
        Explain();
    }

    /// The list of accounts can fail to load without any new figures.
    private void Changed(object? sender, PropertyChangedEventArgs e) => Explain();

    private void Explain()
    {
        var empty = List.Items.Count == 0;
        Nothing.Text = empty ? MiniLimits.WhyNone(model) : "";
        Nothing.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
    }

    private nint Heard(nint window, int message, nint what, nint _, ref bool handled)
    {
        const int settingChange = 0x1A, displayChange = 0x7E, enterSizeMove = 0x231, exitSizeMove = 0x232, sizing = 0x214, setWorkArea = 0x2F;
        if (message == enterSizeMove) (heightBefore, pulled, placeBefore) = (ActualHeight, false, Now());
        else if (message == sizing) pulled = true;
        else if (message == exitSizeMove && heightBefore is { } before)
        {
            heightBefore = null;
            // A click on the title bar comes here too. It must not take the place of a screen that is away for now.
            if (!pulled && Now() is var now && (now.Left, now.Top) == (placeBefore.Left, placeBefore.Top)) Place();
            else Remember(pulled && Math.Abs(ActualHeight - before) > 2);
        }
        // Windows moves windows by itself first, and .NET has to notice the new screens.
        else if (message == displayChange || message == settingChange && what == setWorkArea) { moved.Stop(); settled.Stop(); settled.Start(); }
        return 0;
    }

    /// Only what the person did counts. Where it went because a screen is gone is not worth remembering.
    private void Remember(bool newHeight)
    {
        var fits = !newHeight && model.MiniPlace is null or { Height: 0 };
        var now = Now();
        model.MiniPlace = MiniPlace.Of(now.Left, now.Top, ActualWidth, fits ? 0 : ActualHeight);
        Place();
    }

    private ScreenBox Now() => GetWindowRect(new WindowInteropHelper(this).Handle, out var r) ? new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) : default;

    /// Puts it where it belongs, on a screen that exists. In real pixels, because the screens may be scaled differently.
    internal void Place()
    {
        if (placing || heightBefore is not null || new WindowInteropHelper(this).Handle is not (not 0 and var window)) return;
        placing = true;
        try { PlaceAt(window); }
        finally { placing = false; }
    }

    private void PlaceAt(nint window)
    {
        static ScreenBox Box(System.Drawing.Rectangle r) => new(r.Left, r.Top, r.Width, r.Height);
        var screens = Forms.Screen.AllScreens.OrderByDescending(s => s.Primary).Select(s => Box(s.WorkingArea)).ToList();
        var saved = model.MiniPlace;
        var now = Now();
        var screen = saved is null ? screens[0] : new ScreenBox(saved.Left, saved.Top, now.Width, now.Height).On(screens);
        const uint keepSize = 0x1, keepOrderAndFocus = 0x4 | 0x10;
        // Its scale is that of the screen it is on, so it goes there first.
        SetWindowPos(window, 0, Math.Clamp(saved?.Left ?? screen.Right - now.Width, screen.Left, screen.Right - 1), Math.Clamp(saved?.Top ?? screen.Top, screen.Top, screen.Bottom - 1), 0, 0, keepSize | keepOrderAndFocus);
        var scale = GetDpiForWindow(window) / 96.0;
        MaxHeight = Math.Max(MinHeight, screen.Height / scale);
        MinWidth = LeastWidth(screen.Width / scale);
        var (width, height) = saved?.Now() ?? (StartWidth * TextSize.Scale, 0);
        Width = Math.Min(width, screen.Width / scale);
        if (height > 0)
        {
            SizeToContent = SizeToContent.Manual;
            Height = Math.Min(height, screen.Height / scale);
        }
        else SizeToContent = SizeToContent.Height;
        UpdateLayout();
        now = Now();
        var gap = (int)(Gap * scale);
        var at = (saved is null ? now with { Left = screen.Right - now.Width - gap, Top = screen.Top + gap } : now with { Left = saved.Left, Top = saved.Top }).Inside(screen);
        if (at != now) SetWindowPos(window, 0, at.Left, at.Top, 0, 0, keepSize | keepOrderAndFocus);
    }

    private void ChooseLimits(object sender, RoutedEventArgs e) => new MiniLimitsDialog(model) { Owner = this }.ShowDialog();

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(nint window, int index, int value);
}
