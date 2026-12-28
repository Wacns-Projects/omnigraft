using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The mini window as a slim panel at the edge of the screen, with a ring for each account. It only shows what was read anyway, and never takes the
/// keyboard by itself, not even when it is clicked.</summary>
internal partial class EdgeWindow : Window
{
    private const double Round = 8;
    /// Windows' own switch for animations. Replaced by tests.
    internal static Func<bool> Moves = () => SystemParameters.ClientAreaAnimation;
    private static readonly TimeSpan Slides = TimeSpan.FromMilliseconds(167);

    private readonly MainModel model;
    private readonly Action<AccountRow?>? show;
    private readonly Action? choose;
    private readonly ObservableCollection<EdgeLine> lines = [];
    /// Screens, the taskbar and programs that fill the screen can change at any time, and Windows doesn't tell of all of it.
    private readonly DispatcherTimer look = new() { Interval = TimeSpan.FromSeconds(1) };
    /// The mouse often only passes by.
    private readonly DispatcherTimer rests = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly DispatcherTimer leaves = new();
    /// On the way from a ring to its details, the mouse is over neither. A finger is never over it, and needs time to choose.
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(400), Long = TimeSpan.FromSeconds(3);
    private Button? under;
    /// Out for now, because the mouse came to the edge.
    private bool peeks;
    private bool isAway, isOpen, placing, closed;

    public EdgeWindow(MainModel model, Action<AccountRow?>? show = null, Action? choose = null)
    {
        (this.model, this.show, this.choose) = (model, show, choose);
        InitializeComponent();
        Languages.Dress(this);
        DemoPart.Show(model);
        if (model.Scene is not null) Title = Phrase.Of("OmniGraft demo usage");
        WindowFamily.KeepOnTop(this, OnTop.Limits);
        TextSize.Follow(this, Root, _ =>
        {
            // In a window of their own. They would open anew beside another place.
            HideDetails();
            Card.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
            Later(Place);
        });
        List.ItemsSource = lines;
        Fill();
        Dress();
        model.UsageShown += Changed;
        model.PropertyChanged += Told;
        look.Tick += (_, _) => Look();
        rests.Tick += (_, _) =>
        {
            rests.Stop();
            if (isAway) { if (Handle.IsMouseOver && Mouse.LeftButton == MouseButtonState.Released) { Peek(true); LeaveAfter(Short); } }
            else if (under is { IsMouseOver: true } cell) ShowDetails(cell);
        };
        leaves.Tick += (_, _) =>
        {
            leaves.Stop();
            // The mouse is over the menu of a message in them.
            if (Messages.MenuIsOpen) { LeaveAfter(Short); return; }
            if (!IsUnderMouse && !IsActive) { HideDetails(); Peek(false); }
        };
        SizeChanged += (_, _) => Later(Place);
        DpiChanged += (_, _) => Later(Place);
        Activated += (_, _) => { SlideNow(); Later(() => { if (IsActive && Keyboard.FocusedElement is not Button) CellAt(0)?.Focus(); }); };
        Deactivated += (_, _) => { HideDetails(); SlideNow(); };
        PreviewKeyDown += (_, e) =>
        {
            // The menu of a message has the keys to itself.
            if (Messages.MenuIsOpen)
            {
                if (e.Key == Key.Escape) Messages.CloseMenu();
                if (e.Key is Key.Escape or Key.PageUp or Key.PageDown) e.Handled = true;
                return;
            }
            if (e.Key == Key.Escape) { e.Handled = true; LetGo(); } else if (e.Key is Key.PageUp or Key.PageDown && ReadOn(e.Key == Key.PageDown)) e.Handled = true;
        };
        Closed += (_, _) =>
        {
            closed = true;
            model.UsageShown -= Changed;
            model.PropertyChanged -= Told;
            if (model.GoToRings == Go) model.GoToRings = null;
            foreach (var timer in new[] { look, rests, leaves }) timer.Stop();
            Details.IsOpen = false;
        };
    }

    private bool IsRight => model.MiniForm == MiniForm.RightEdge;
    private bool IsUnderMouse => Panel.IsMouseOver || Card.IsMouseOver;
    /// The panel has slid away.
    internal bool IsAway => isAway;
    internal IReadOnlyList<EdgeLine> Lines => lines;

    private void Later(Action action) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (!closed) action(); });

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var window = new WindowInteropHelper(this).Handle;
        // Out of Alt+Tab as well.
        const int extended = -20, neverActive = 0x08000000, tool = 0x80;
        SetWindowLongPtr(window, extended, GetWindowLongPtr(window, extended) | neverActive | tool);
        HwndSource.FromHwnd(window)!.AddHook((nint _, int message, nint _, nint _, ref bool handled) =>
        {
            if (message != 0x0021) return 0; // WM_MOUSEACTIVATE
            handled = true;
            return 3; // MA_NOACTIVATE
        });
    }

    public void Open()
    {
        new WindowInteropHelper(this).EnsureHandle();
        isOpen = true;
        model.GoToRings = Go;
        SlideNow();
        Place();
        Look();
        look.Start();
    }

    private void Appear()
    {
        Show();
        // Windows makes no new window as narrow as this, and only lets it become so once it was shown. That can be long after it was opened.
        SizeToContent = SizeToContent.Manual;
        SizeToContent = SizeToContent.WidthAndHeight;
        Place();
    }

    /// Gone while a program fills that screen, unless the person has just asked for it.
    internal void Look()
    {
        if (!isOpen) return;
        var hides = !IsActive && FullScreen.Fills(Screen.Whole);
        if (hides && IsVisible) { HideDetails(); Hide(); }
        else if (!hides && !IsVisible) Appear();
        Place();
    }

    private ScreenNow Screen => EdgePlace.ScreenFor(MainModel.Screens(), model.Settings.MiniScreen);

    /// In real pixels, because the screens may be scaled differently.
    internal void Place()
    {
        if (placing || !isOpen || new WindowInteropHelper(this).Handle is not (not 0 and var window)) return;
        placing = true;
        try
        {
            var screen = Screen;
            const uint keepSizeOrderAndFocus = 0x0001 | 0x0004 | 0x0010;
            void Move(int left, int top) { if (GetWindowRect(window, out var r) && (r.Left, r.Top) != (left, top)) SetWindowPos(window, 0, left, top, 0, 0, keepSizeOrderAndFocus); }
            GetWindowRect(window, out var was);
            var now = was;
            // Its scale is that of the screen it is on, so it goes there first.
            if (now.Left < screen.Whole.Left || now.Left >= screen.Whole.Right || now.Top < screen.Whole.Top || now.Top >= screen.Whole.Bottom) Move(screen.Area.Left, screen.Area.Top);
            MaxHeight = EdgePlace.MostHeight(screen);
            Card.MaxHeight = MaxHeight / TextSize.Scale;
            UpdateLayout();
            GetWindowRect(window, out now);
            var (left, top) = EdgePlace.At(screen, IsRight, now.Right - now.Left, now.Bottom - now.Top);
            var moves = (now.Left, now.Top) != (left, top) || (was.Left, was.Top) != (left, top);
            Move(left, top);
            if (moves) MoveDetails(cut: true);
        }
        finally { placing = false; }
    }

    private void Changed()
    {
        Fill();
        Dress();
        SlideNow();
        Place();
        // A ring that is out of sight changes without anything being scrolled.
        Later(Count);
    }

    /// The list of accounts can be there, or fail to load, without any new figures. Only the ring that says why there is no other waits for that.
    private void Told(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (lines is [{ Ring.Key: "" }]) Changed(); }

    private void Fill()
    {
        var all = EdgeRings.Of(model);
        if (all.Select(r => r.Key).SequenceEqual(lines.Select(l => l.Ring.Key)))
        {
            for (var i = 0; i < all.Count; i++) lines[i].Ring = all[i];
            return;
        }
        var held = (Keyboard.FocusedElement as Button)?.DataContext as EdgeLine;
        HideDetails();
        lines.Clear();
        foreach (var ring in all) lines.Add(new(ring));
        if (held is not null && IsActive) Later(() => (CellAt(Math.Max(0, lines.ToList().FindIndex(l => l.Ring.Key == held.Ring.Key))))?.Focus());
    }

    /// Round only where it isn't at the edge.
    private void Dress()
    {
        (Panel.CornerRadius, Panel.BorderThickness) = IsRight ? (new(Round, 0, 0, Round), new(1, 1, 0, 1)) : (new CornerRadius(0, Round, Round, 0), new Thickness(0, 1, 1, 1));
        Handle.HorizontalAlignment = IsRight ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        SlideSign.Text = model.MiniSlides ? "\uE718" : IsRight ? "\uE76C" : "\uE76B";
        SlideButton.ToolTip = model.MiniSlides ? Phrase.Of("Keep on screen") : Phrase.Of("Slide away. Rest the mouse on the handle to bring it back");
        AutomationProperties.SetName(SlideButton, (string)SlideButton.ToolTip);
    }

    // Sliding away.

    private void Slide(object sender, RoutedEventArgs e)
    {
        peeks = false;
        model.MiniSlides = !model.MiniSlides;
        // Asked for with the keyboard, it is let go, or the panel would have to stay.
        if (model.MiniSlides && IsActive) LetGo();
    }

    internal void Peek(bool on)
    {
        if (peeks == on) return;
        peeks = on;
        SlideNow();
    }

    private void SlideNow()
    {
        var away = model.MiniSlides && !peeks && !IsActive;
        if (away == isAway) return;
        isAway = away;
        rests.Stop();
        if (away) HideDetails();
        var far = (IsRight ? 1 : -1) * (Panel.ActualWidth > 0 ? Panel.ActualWidth : 80);
        Handle.Visibility = away ? Visibility.Visible : Visibility.Collapsed;
        Panel.Visibility = Visibility.Visible;
        void End() { if (isAway) Panel.Visibility = Visibility.Hidden; }
        if (!IsVisible || !Moves())
        {
            Shift.BeginAnimation(TranslateTransform.XProperty, null);
            Shift.X = away ? far : 0;
            End();
            return;
        }
        var moves = new DoubleAnimation(away ? 0 : far, away ? far : 0, Slides) { EasingFunction = new CubicEase { EasingMode = away ? EasingMode.EaseIn : EasingMode.EaseOut } };
        moves.Completed += (_, _) => End();
        Shift.BeginAnimation(TranslateTransform.XProperty, moves);
    }

    private void HandleEntered(object sender, MouseEventArgs e) => Start(rests);
    private void HandleLeft(object sender, MouseEventArgs e) => rests.Stop();
    /// For a finger, and for a mouse that doesn't wait.
    private void HandlePressed(object sender, RoutedEventArgs e) { Peek(true); LeaveAfter(Long); }
    private void MouseWent(object sender, MouseEventArgs e) => LeaveAfter(Short);
    private void LeaveAfter(TimeSpan time) { leaves.Interval = time; Start(leaves); }
    private static void Start(DispatcherTimer timer) { timer.Stop(); timer.Start(); }

    // The details of one account.

    private void CellEntered(object sender, MouseEventArgs e)
    {
        under = (Button)sender;
        // From one ring to the next without waiting again.
        if (Details.IsOpen) ShowDetails(under); else Start(rests);
    }

    private void CellFocused(object sender, KeyboardFocusChangedEventArgs e)
    {
        var cell = (Button)sender;
        // The focus brings it into sight, but not one that had it before the panel was left. Its details open beside the place that it has then.
        cell.BringIntoView();
        UpdateLayout();
        ShowDetails(cell);
    }

    internal void ShowDetails(Button cell)
    {
        if (isAway || Details.IsOpen && Details.PlacementTarget == cell) return;
        // An open one doesn't move to another ring by itself.
        Details.IsOpen = false;
        Card.DataContext = cell.DataContext;
        Details.PlacementTarget = cell;
        Details.Placement = IsRight ? PlacementMode.Left : PlacementMode.Right;
        Details.HorizontalOffset = (IsRight ? -12 : 12) * TextSize.Scale;
        CardScroller.ScrollToTop();
        Details.IsOpen = true;
    }

    /// They don't follow a ring by themselves when it is scrolled, or when the panel moves.
    /// A lower screen can cut off a ring that nobody scrolled, and its details stay while some of it is there.
    private void MoveDetails(bool cut = false)
    {
        if (!Details.IsOpen) return;
        if (Details.PlacementTarget is not Button cell || !(cut ? IsPartlyInSight(cell) : IsInSight(cell))) { HideDetails(); return; }
        var beside = Details.HorizontalOffset;
        Details.HorizontalOffset = beside + 1;
        Details.HorizontalOffset = beside;
    }

    /// Sizes are rounded to pixels, so with larger text what fits can seem to be a little higher than its place.
    private bool HasMoreToRead => CardScroller.ScrollableHeight > 2;
    private void CardScrolled(object sender, ScrollChangedEventArgs e) => CardScroller.VerticalScrollBarVisibility = HasMoreToRead ? ScrollBarVisibility.Visible : ScrollBarVisibility.Hidden;

    /// With large text, an account with many limits can need more than the height of the screen.
    private bool ReadOn(bool down)
    {
        if (!Details.IsOpen || !HasMoreToRead) return false;
        if (down) CardScroller.PageDown(); else CardScroller.PageUp();
        return true;
    }

    internal void HideDetails()
    {
        rests.Stop();
        // Nothing would be under it.
        if (Details.IsOpen) Messages.CloseMenu();
        Details.IsOpen = false;
    }

    private void ShowAccount(object sender, RoutedEventArgs e)
    {
        var key = ((EdgeLine)((FrameworkElement)sender).DataContext).Ring.Key;
        HideDetails();
        // It can have been removed since.
        show?.Invoke(model.Rows.FirstOrDefault(r => MainModel.Key(r.Account) == key));
    }

    private void Choose(object sender, RoutedEventArgs e) => choose?.Invoke();

    // The keyboard.

    internal Button? CellAt(int index) =>
        List.ItemContainerGenerator.ContainerFromIndex(index) is ContentPresenter { ContentTemplate: var _ } line && VisualTreeHelper.GetChildrenCount(line) > 0
            ? ((System.Windows.Controls.Panel)VisualTreeHelper.GetChild(line, 0)).Children.OfType<Button>().First() : null;

    private void Go()
    {
        if (!IsVisible) Appear();
        Activate();
    }

    /// Windows gives the keyboard to the window that had it before when this one goes.
    private void LetGo()
    {
        HideDetails();
        if (!IsActive) return;
        Hide();
        Look();
    }

    // More accounts than fit.

    private void Scrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.VerticalChange != 0) { if (IsActive) Later(() => MoveDetails()); else HideDetails(); }
        Count();
    }

    private bool IsPartlyInSight(Button cell) => cell.IsDescendantOf(Scroller) && cell.TransformToAncestor(Scroller).Transform(new(0, 0)).Y is var top && top + cell.ActualHeight > 0 && top < Scroller.ViewportHeight;
    private bool IsInSight(Button cell) => cell.IsDescendantOf(Scroller) && cell.TransformToAncestor(Scroller).Transform(new(0, 0)).Y is var top && top >= -1 && top + cell.ActualHeight <= Scroller.ViewportHeight + 1;

    private void Count()
    {
        var room = Scroller.ViewportHeight + (Above.Visibility == Visibility.Collapsed ? 0 : Above.ActualHeight + Below.ActualHeight);
        var fits = Scroller.ExtentHeight <= room + 0.5;
        var (above, below) = (new List<EdgeRing>(), new List<EdgeRing>());
        for (var i = 0; !fits && i < lines.Count; i++)
        {
            if (CellAt(i) is not { ActualHeight: > 0 } cell) continue;
            var top = cell.TransformToAncestor(Scroller).Transform(new(0, 0)).Y;
            // One that is cut in half can't be read.
            if (top < -1) above.Add(lines[i].Ring);
            else if (top + cell.ActualHeight > Scroller.ViewportHeight + 1) below.Add(lines[i].Ring);
        }
        More(Above, fits, above, "\uE70E", true);
        More(Below, fits, below, "\uE70D", false);
        // What goes on is cut off softly.
        const double soft = 14;
        var share = Math.Min(0.5, soft / Math.Max(1, Scroller.ViewportHeight));
        Scroller.OpacityMask = above.Count + below.Count == 0 ? null : new LinearGradientBrush([new(above.Count > 0 ? Colors.Transparent : Colors.Black, 0), new(Colors.Black, share), new(Colors.Black, 1 - share), new(below.Count > 0 ? Colors.Transparent : Colors.Black, 1)], 90);
    }

    /// Both keep their room while there is anything to scroll, or the list would jump.
    private static void More(Button button, bool fits, List<EdgeRing> rings, string arrow, bool isAbove)
    {
        var count = rings.Count;
        button.Visibility = fits ? Visibility.Collapsed : count == 0 ? Visibility.Hidden : Visibility.Visible;
        if (count == 0) return;
        var text = new TextBlock { FontSize = 12 };
        System.Windows.Documents.Run Sign(string sign) => new(sign) { FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10 };
        text.Inlines.Add(Sign(arrow));
        text.Inlines.Add($" +{count}");
        // One that runs low isn't left unsaid because it doesn't fit.
        var low = rings.Count(r => r.State is RingState.Low or RingState.UsedUp);
        if (low > 0) { text.Inlines.Add(" "); text.Inlines.Add(Sign("\uE7BA")); }
        button.Content = text;
        AutomationProperties.SetName(button, (isAbove ? Phrase.Count(count, $"1 more account above", $"{Wording.Plain(count):count} more accounts above") : Phrase.Count(count, $"1 more account below", $"{Wording.Plain(count):count} more accounts below"))
            + (low > 0 ? Phrase.Comma + Phrase.Count(low, $"1 low or used up", $"{Wording.Plain(low):count} low or used up", "accounts") : ""));
    }

    private void PageUp(object sender, RoutedEventArgs e) => Turn(-1);
    private void PageDown(object sender, RoutedEventArgs e) => Turn(1);
    /// The last ring that was cut comes first.
    private void Turn(int way) => Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + way * Math.Max(40, Scroller.ViewportHeight - (CellAt(0)?.ActualHeight ?? 0)));

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int which);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int which, nint value);
}
