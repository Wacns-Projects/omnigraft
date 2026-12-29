using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A widget on the desktop, behind all other windows. It only shows what was read anyway, takes neither the keyboard nor a place in the taskbar or Alt+Tab, and goes where it is dragged.</summary>
internal partial class WidgetWindow : Window
{
    private const double Usual = 280;
    private const int Gap = 24;

    private readonly MainModel model;
    private readonly Action<AccountRow?>? show;
    private readonly Action? choose;
    /// Of a change of the screens Windows tells several times, and moves windows by itself first.
    private readonly DispatcherTimer settled = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Func<string, IReadOnlyList<ScreenBox>> others;
    private AccountRow? row;
    private bool isOpen, placing, closed;
    private (Point Mouse, ScreenBox Box)? held;
    private bool moves;
    /// The readings that the chart shows, of which account and up to when.
    private (string Account, DateTimeOffset? Read, IReadOnlyList<LimitReading> All)? past;
    private int lookups;

    public WidgetWindow(MainModel model, DeskWidget widget, Action<AccountRow?>? show = null, Action? choose = null, Func<string, IReadOnlyList<ScreenBox>>? others = null)
    {
        (this.model, Widget, this.show, this.choose, this.others) = (model, widget, show, choose, others ?? (_ => []));
        InitializeComponent();
        Languages.Dress(this);
        DemoPart.Show(model);
        TextSize.Follow(this, Root, _ => { Width = Usual * TextSize.Scale; Later(Place); });
        Fill();
        model.UsageShown += Fill;
        settled.Tick += (_, _) => { settled.Stop(); Place(); };
        SizeChanged += (_, _) => Later(Place);
        MouseLeftButtonDown += (_, e) => { if (CaptureMouse()) (held, moves, e.Handled) = ((Mouse, Box), false, true); };
        MouseMove += (_, _) => { if (held is { } its) Drag(Mouse - its.Mouse); };
        MouseLeftButtonUp += (_, _) =>
        {
            var clicked = held is not null && !moves;
            ReleaseMouseCapture();
            if (clicked) this.show?.Invoke(row);
        };
        // Also when something else takes the mouse away.
        LostMouseCapture += (_, _) => LetDown();
        Closed += (_, _) => { closed = true; model.UsageShown -= Fill; settled.Stop(); };
    }

    /// On the screen, as the window moves under it.
    private static Point Mouse => System.Windows.Forms.Cursor.Position is var at ? new(at.X, at.Y) : default;
    public DeskWidget Widget { get; private set; }
    public bool ShowsResets => Widget.Kind == WidgetKind.Limits;
    /// Otherwise the heading has the name.
    public bool NamesEach => Widget.Kind == WidgetKind.Accounts;
    private void Later(Action action) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (!closed) action(); });

    /// Keeps those on the desktop that the person wants there.
    public static void Follow(MainModel model, Func<bool> quitting, Action<AccountRow?>? show = null, Action? choose = null)
    {
        var all = new Dictionary<string, WidgetWindow>();
        IReadOnlyList<ScreenBox> Others(string id) => [.. all.Where(w => w.Key != id && w.Value.IsVisible).Select(w => w.Value.Box)];
        void Look()
        {
            if (quitting()) return;
            foreach (var gone in all.Keys.Except(model.DeskWidgets.Select(w => w.Id)).ToList()) { all.Remove(gone, out var window); window!.Close(); }
            foreach (var widget in model.DeskWidgets.ToList())
            {
                // Opening one saves where it stands, which leads here again and opens the rest.
                if (all.ContainsKey(widget.Id)) continue;
                var window = all[widget.Id] = new(model, widget, show, choose, Others);
                // By whatever way that isn't the person's own. It comes back with the next start.
                window.Closed += (_, _) => { if (all.GetValueOrDefault(widget.Id) == window) all.Remove(widget.Id); };
                window.Open();
            }
        }
        model.PropertyChanged += (_, _) => Look();
        model.ScreensChanged += () => { foreach (var window in all.Values.ToList()) window.Place(); };
        model.PutWidget = (id, screen, corner) => all.TryGetValue(id, out var window) && window.PutAt(screen, corner);
        Look();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var window = new WindowInteropHelper(this).Handle;
        const int extended = -20, neverActive = 0x08000000, tool = 0x80;
        SetWindowLongPtr(window, extended, GetWindowLongPtr(window, extended) | neverActive | tool);
        HwndSource.FromHwnd(window)!.AddHook(Heard);
    }

    private nint Heard(nint _, int message, nint what, nint more, ref bool handled)
    {
        const int positionChanging = 0x46, mouseActivate = 0x21, displayChange = 0x7E, settingChange = 0x1A, setWorkArea = 0x2F;
        const uint keepOrder = 0x4;
        if (message == positionChanging)
        {
            // Under all others, whatever wants to lift it. The desktop itself is always below that.
            var position = Marshal.PtrToStructure<Position>(more);
            (position.After, position.Flags) = (1 /* HWND_BOTTOM */, position.Flags & ~keepOrder);
            Marshal.StructureToPtr(position, more, false);
        }
        else if (message == mouseActivate) { handled = true; return 3; /* MA_NOACTIVATE */ }
        else if (message == displayChange || message == settingChange && what == setWorkArea) { settled.Stop(); settled.Start(); }
        return 0;
    }

    public void Open()
    {
        new WindowInteropHelper(this).EnsureHandle();
        isOpen = true;
        Place();
        Show();
        Place();
        // A new one keeps the room that it found, whatever is added or removed later.
        if (Widget.Spots.Count == 0) Keep();
    }

    internal ScreenBox Box => GetWindowRect(new WindowInteropHelper(this).Handle, out var r) ? new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) : default;

    /// Where it was put, on a screen that is there. While its own is away it stands in another place, which isn't remembered.
    internal void Place()
    {
        if (placing || held is not null || !isOpen || closed) return;
        placing = true;
        try
        {
            var screens = MainModel.Screens();
            if (DeskWidgets.Place(Widget, screens) is { } its) { Fit(its.Screen); Move(Box with { Left = its.Screen.Whole.Left + its.Spot.Left, Top = its.Screen.Whole.Top + its.Spot.Top }, its.Screen); }
            else { Fit(screens[0]); Move(DeskWidgets.Free(screens[0].Area, Box.Width, Box.Height, GapOn(screens[0]), ScreenCorner.TopRight, others(Widget.Id)), screens[0]); }
        }
        finally { placing = false; }
    }

    private static int GapOn(ScreenNow screen) => (int)(Gap * screen.Scale);

    /// Its scale is that of the screen it is on, so it goes there before it is measured.
    private void Fit(ScreenNow screen)
    {
        var box = Box;
        if (box.Left < screen.Whole.Left || box.Left >= screen.Whole.Right || box.Top < screen.Whole.Top || box.Top >= screen.Whole.Bottom) Move(box with { Left = screen.Area.Left, Top = screen.Area.Top }, screen);
        (MaxWidth, MaxHeight) = (Math.Max(100, screen.Area.Width / screen.Scale), Math.Max(100, screen.Area.Height / screen.Scale));
        UpdateLayout();
    }

    private void Move(ScreenBox to, ScreenNow screen) => Move(to.Inside(screen.Area));
    private void Move(ScreenBox to)
    {
        const uint keepSizeAndFocus = 0x1 | 0x10;
        if (Box is var now && (now.Left, now.Top) != (to.Left, to.Top)) SetWindowPos(new WindowInteropHelper(this).Handle, 1, to.Left, to.Top, 0, 0, keepSizeAndFocus);
    }

    /// Beside a corner, where no other widget is.
    internal bool PutAt(ScreenNow screen, ScreenCorner corner)
    {
        if (!isOpen || held is not null) return false;
        placing = true;
        try { Fit(screen); Move(DeskWidgets.Free(screen.Area, Box.Width, Box.Height, GapOn(screen), corner, others(Widget.Id)), screen); }
        finally { placing = false; }
        Keep();
        return true;
    }

    internal void Drag(Vector by)
    {
        // A hand is never quite still.
        const double least = 5;
        held ??= (default, Box);
        if (!moves && by.Length < least * TextSize.Scale) return;
        moves = true;
        Move(held.Value.Box with { Left = held.Value.Box.Left + (int)by.X, Top = held.Value.Box.Top + (int)by.Y });
    }

    internal void LetDown()
    {
        if (held is null) return;
        held = null;
        if (!moves) return;
        moves = false;
        // None of it stays beyond the edge.
        var screen = ScreenNow.Of(Box, MainModel.Screens());
        Move(Box, screen);
        Keep();
    }

    private void Keep()
    {
        var (box, screen) = (Box, ScreenNow.Of(Box, MainModel.Screens()));
        var spot = new WidgetSpot(DeskWidgets.KeyOf(screen), box.Left - screen.Whole.Left, box.Top - screen.Whole.Top);
        Widget = Widget.At(spot);
        model.KeepWidget(Widget.Id, spot);
        // The scale can be another one here.
        Later(Place);
    }

    private void Choose(object sender, RoutedEventArgs e) => choose?.Invoke();

    private void Fill()
    {
        var its = DeskWidgets.Of(Widget, model);
        row = its.Row;
        static void See(UIElement part, bool on) => part.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        Heading.Text = its.Title;
        Heading.ToolTip = its.Title;
        Mark.DataContext = its.Row;
        See(Mark, its.Row is not null);
        // The same list again would take away a hint that is being read.
        if (List.ItemsSource is not IReadOnlyList<MiniAccount> old || !old.SequenceEqual(its.Accounts)) List.ItemsSource = its.Accounts;
        (Note.Text, var limit) = (its.Note, its.Limit);
        See(Note, its.Note.Length > 0);
        See(FigurePart, Widget.Kind == WidgetKind.Figure && limit is not null);
        See(PastPart, Widget.Kind == WidgetKind.Past && its.Row is not null);
        if (limit is not null)
        {
            // Never by a colour alone.
            FigureText.Text = limit.Remaining <= 0 ? Phrase.Of("Used up") : limit.Short;
            FigureCaption.Text = limit.IsLow && limit.Remaining > 0 ? $"{limit.Caption}{Phrase.Comma}{Phrase.Of("low", "a limit")}" : limit.Caption;
            FigureResets.Text = limit.Resets;
            See(FigureResets, limit.Resets.Length > 0);
        }
        AutomationProperties.SetName(this, Phrase.Of($"OmniGraft widget: {DeskWidgets.NameOf(Widget, model)}"));
        if (Widget.Kind == WidgetKind.Past && its.Row is { } whose) ShowPast(whose, its.LimitName);
    }

    private async void ShowPast(AccountRow whose, string name)
    {
        var turn = ++lookups;
        var key = MainModel.Key(whose.Account);
        if (past is not { } known || known.Account != key || known.Read != whose.ReadAt)
        {
            var read = whose.ReadAt;
            IReadOnlyList<LimitReading> found = [];
            // The window of the limit says why it can't be read.
            try { found = await model.HistoryAsync(whose); } catch (Exception) when (!closed) { }
            if (closed || turn != lookups) return;
            past = (key, read, found);
        }
        var days = whose.Chosen.FirstOrDefault(l => l.Limit.Name == Widget.Limit).Limit is { } limit ? LimitPast.UsualDays(limit) : 30;
        var its = LimitPast.Of(past.Value.All, Widget.Limit, days, model.Settings, model.Now);
        PastCaption.Text = string.Join(Phrase.Comma, name, model.Settings.ShowUsed ? Phrase.Of("used", "a limit") : Phrase.Of("left", "a limit"));
        Chart.Show(its.Readings, its.Resets, its.From, model.Now, model.Settings.ShowUsed);
        AutomationProperties.SetName(Chart, $"{Phrase.Of("Chart of past limits.")} {its.Summary}");
        Chart.ToolTip = its.Summary;
        PastStart.Text = Wording.Capital(Wording.At(its.From, model.Now));
        Chart.Visibility = PastTimes.Visibility = its.Readings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (its.Readings.Count == 0) (Note.Text, Note.Visibility) = (its.Summary, Visibility.Visible);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Position { public nint Window, After; public int X, Y, Width, Height; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int which);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int which, nint value);
}
