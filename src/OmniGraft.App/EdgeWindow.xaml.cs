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

    private MiniForm Edge => model.MiniForm;
    /// At the top and the bottom, the rings stand side by side.
    private bool IsFlat => Edge is MiniForm.TopEdge or MiniForm.BottomEdge;
    /// Out of the screen: to the right and down, or to the left and up.
    private bool GoesOn => Edge is MiniForm.RightEdge or MiniForm.BottomEdge;
    private MiniForm? dressed;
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
            var (most, wide) = (EdgePlace.MostHeight(screen), EdgePlace.MostWidth(screen));
            (MaxHeight, MaxWidth) = IsFlat ? (double.PositiveInfinity, wide) : (most, double.PositiveInfinity);
            UpdateLayout();
            // Over or under the panel, there is less room for them than beside it.
            Card.MaxHeight = Math.Max(100, IsFlat ? most - ActualHeight : most) / TextSize.Scale;
            GetWindowRect(window, out now);
            var (left, top) = EdgePlace.At(screen, Edge, now.Right - now.Left, now.Bottom - now.Top);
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
        var (all, look) = (EdgeRings.Of(model), EdgeLook.Of(model));
        foreach (var line in lines) line.Look = look;
        if (all.Select(r => r.Key).SequenceEqual(lines.Select(l => l.Ring.Key)))
        {
            for (var i = 0; i < all.Count; i++) lines[i].Ring = all[i];
            return;
        }
        var held = (Keyboard.FocusedElement as Button)?.DataContext as EdgeLine;
        HideDetails();
        lines.Clear();
        foreach (var ring in all) lines.Add(new(ring, look));
        if (held is not null && IsActive) Later(() => (CellAt(Math.Max(0, lines.ToList().FindIndex(l => l.Ring.Key == held.Ring.Key))))?.Focus());
    }

    /// Round only where it isn't at the edge.
    private void Dress()
    {
        if (dressed != Edge) Lay();
        SlideSign.Text = model.MiniSlides ? "\uE718" : Edge switch { MiniForm.RightEdge => "\uE76C", MiniForm.TopEdge => "\uE70E", MiniForm.BottomEdge => "\uE70D", _ => "\uE76B" };
        SlideButton.ToolTip = model.MiniSlides ? Phrase.Of("Keep on screen") : Phrase.Of("Slide away. Rest the mouse on the handle to bring it back");
        AutomationProperties.SetName(SlideButton, (string)SlideButton.ToolTip);
    }

    /// What depends on the edge alone: which corners are round, and that all goes across at the top and the bottom.
    private void Lay()
    {
        HideDetails();
        dressed = Edge;
        (Panel.CornerRadius, Panel.BorderThickness) = Edge switch
        {
            MiniForm.RightEdge => (new CornerRadius(Round, 0, 0, Round), new Thickness(1, 1, 0, 1)),
            MiniForm.TopEdge => (new CornerRadius(0, 0, Round, Round), new Thickness(1, 0, 1, 1)),
            MiniForm.BottomEdge => (new CornerRadius(Round, Round, 0, 0), new Thickness(1, 1, 1, 0)),
            _ => (new CornerRadius(0, Round, Round, 0), new Thickness(0, 1, 1, 1)),
        };
        List.ItemsPanel = (ItemsPanelTemplate)Resources[IsFlat ? "Flat" : "Tall"];
        (Scroller.HorizontalScrollBarVisibility, Scroller.VerticalScrollBarVisibility) = IsFlat ? (ScrollBarVisibility.Hidden, ScrollBarVisibility.Disabled) : (ScrollBarVisibility.Disabled, ScrollBarVisibility.Hidden);
        Scroller.ScrollToHome();
        DockPanel.SetDock(Buttons, IsFlat ? Dock.Right : Dock.Bottom);
        Buttons.Margin = IsFlat ? new(4, 0, 0, 0) : new(0, 4, 0, 0);
        DockPanel.SetDock(Above, IsFlat ? Dock.Left : Dock.Top);
        DockPanel.SetDock(Below, IsFlat ? Dock.Right : Dock.Bottom);
        // Wide enough for any number in them, or the rings would jump.
        Above.MinWidth = Below.MinWidth = IsFlat ? 56 : 0;
        (Handle.Width, Handle.Height) = IsFlat ? (72, 12) : (12, 72);
        Handle.HorizontalAlignment = IsFlat ? HorizontalAlignment.Center : GoesOn ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        Handle.VerticalAlignment = !IsFlat ? VerticalAlignment.Center : GoesOn ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        Handle.ApplyTemplate();
        if (Handle.Template.FindName("Grip", Handle) is FrameworkElement grip) (grip.Width, grip.Height) = IsFlat ? (32, 3) : (3, 32);
        // It was away along another line, or was on its way.
        foreach (var line in new[] { TranslateTransform.XProperty, TranslateTransform.YProperty }) Shift.BeginAnimation(line, null);
        (Shift.X, Shift.Y) = (0, 0);
        if (isAway) Panel.Visibility = Visibility.Hidden;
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
        var far = (GoesOn ? 1 : -1) * (IsFlat ? Panel.ActualHeight : Panel.ActualWidth) is var its && its != 0 ? its : GoesOn ? 80 : -80;
        var line = IsFlat ? TranslateTransform.YProperty : TranslateTransform.XProperty;
        Handle.Visibility = away ? Visibility.Visible : Visibility.Collapsed;
        Panel.Visibility = Visibility.Visible;
        void End() { if (isAway) Panel.Visibility = Visibility.Hidden; }
        if (!IsVisible || !Moves())
        {
            Shift.BeginAnimation(line, null);
            Shift.SetValue(line, away ? far : 0);
            End();
            return;
        }
        var moves = new DoubleAnimation(away ? 0 : far, away ? far : 0, Slides) { EasingFunction = new CubicEase { EasingMode = away ? EasingMode.EaseIn : EasingMode.EaseOut } };
        moves.Completed += (_, _) => End();
        Shift.BeginAnimation(line, moves);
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
        Details.Placement = Edge switch { MiniForm.RightEdge => PlacementMode.Left, MiniForm.TopEdge => PlacementMode.Bottom, MiniForm.BottomEdge => PlacementMode.Top, _ => PlacementMode.Right };
        var gap = (GoesOn ? -12 : 12) * TextSize.Scale;
        // With the ring over or under its middle.
        (Details.HorizontalOffset, Details.VerticalOffset) = IsFlat ? ((cell.ActualWidth - Card.Width) / 2 * TextSize.Scale, gap) : (gap, 0);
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
        if (e.VerticalChange != 0 || e.HorizontalChange != 0) { if (IsActive) Later(() => MoveDetails()); else HideDetails(); }
        Count();
    }

    /// Along the way they stand: where the ring begins, how long it is, and how much of all can be seen.
    private double StartOf(Button cell)
    {
        var at = cell.TransformToAncestor(Scroller).Transform(new(0, 0));
        return IsFlat ? at.X : at.Y;
    }
    private double Length(FrameworkElement part) => IsFlat ? part.ActualWidth : part.ActualHeight;
    private double Seen => IsFlat ? Scroller.ViewportWidth : Scroller.ViewportHeight;
    private bool IsPartlyInSight(Button cell) => cell.IsDescendantOf(Scroller) && StartOf(cell) is var start && start + Length(cell) > 0 && start < Seen;
    private bool IsInSight(Button cell) => cell.IsDescendantOf(Scroller) && StartOf(cell) is var start && start >= -1 && start + Length(cell) <= Seen + 1;

    /// A wheel only goes up and down.
    private void Wheel(object sender, MouseWheelEventArgs e)
    {
        if (!IsFlat) return;
        e.Handled = true;
        Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset - e.Delta / 2.0);
    }

    private void Count()
    {
        var room = Seen + (Above.Visibility == Visibility.Collapsed ? 0 : Length(Above) + Length(Below));
        var fits = (IsFlat ? Scroller.ExtentWidth : Scroller.ExtentHeight) <= room + 0.5;
        var (above, below) = (new List<EdgeRing>(), new List<EdgeRing>());
        for (var i = 0; !fits && i < lines.Count; i++)
        {
            if (CellAt(i) is not { ActualHeight: > 0 } cell) continue;
            var top = StartOf(cell);
            // One that is cut in half can't be read.
            if (top < -1) above.Add(lines[i].Ring);
            else if (top + Length(cell) > Seen + 1) below.Add(lines[i].Ring);
        }
        More(Above, fits, above, IsFlat ? "\uE76B" : "\uE70E", n => IsFlat ? Phrase.Count(n, $"1 more account on the left", $"{Wording.Plain(n):count} more accounts on the left") : Phrase.Count(n, $"1 more account above", $"{Wording.Plain(n):count} more accounts above"));
        More(Below, fits, below, IsFlat ? "\uE76C" : "\uE70D", n => IsFlat ? Phrase.Count(n, $"1 more account on the right", $"{Wording.Plain(n):count} more accounts on the right") : Phrase.Count(n, $"1 more account below", $"{Wording.Plain(n):count} more accounts below"));
        // What goes on is cut off softly.
        const double soft = 14;
        var share = Math.Min(0.5, soft / Math.Max(1, Seen));
        Scroller.OpacityMask = above.Count + below.Count == 0 ? null : new LinearGradientBrush([new(above.Count > 0 ? Colors.Transparent : Colors.Black, 0), new(Colors.Black, share), new(Colors.Black, 1 - share), new(below.Count > 0 ? Colors.Transparent : Colors.Black, 1)], IsFlat ? 0 : 90);
    }

    /// Both keep their room while there is anything to scroll, or the list would jump.
    private static void More(Button button, bool fits, List<EdgeRing> rings, string arrow, Func<int, string> say)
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
        AutomationProperties.SetName(button, say(count)
            + (low > 0 ? Phrase.Comma + Phrase.Count(low, $"1 low or used up", $"{Wording.Plain(low):count} low or used up", "accounts") : ""));
    }

    private void PageUp(object sender, RoutedEventArgs e) => Turn(-1);
    private void PageDown(object sender, RoutedEventArgs e) => Turn(1);
    /// The last ring that was cut comes first.
    private void Turn(int way)
    {
        var by = way * Math.Max(40, Seen - (CellAt(0) is { } cell ? Length(cell) : 0));
        if (IsFlat) Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset + by); else Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + by);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int which);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int which, nint value);
}
