using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>A square for each day, with a column for each week. Where a year doesn't fit the width, it goes on below.
/// Chosen is the day under the mouse or the keyboard.</summary>
internal sealed class ActivityGrid : FrameworkElement
{
    private const double Smallest = 9, Largest = 14, Gap = 2, Names = 18, Between = 6;
    private static readonly double[] Strengths = [0, 0.4, 0.6, 0.8, 1];

    /// <summary>Where the squares go in a given width.</summary>
    internal readonly record struct Places(int Weeks, int Columns, double Side)
    {
        private const int Rows = 7;

        public static Places In(double width, int days)
        {
            var weeks = Math.Max(1, (days + Rows - 1) / Rows);
            if (double.IsInfinity(width)) return new(weeks, weeks, Smallest);
            var most = Math.Clamp((int)((width + Gap) / (Smallest + Gap)), 1, weeks);
            // As many weeks in each part, or the last could hold a single one.
            var parts = (weeks + most - 1) / most;
            var columns = (weeks + parts - 1) / parts;
            return new(weeks, columns, Math.Clamp(Math.Floor((width + Gap) / columns - Gap), Smallest, Largest));
        }

        public double Step => Side + Gap;
        private double Part => Names + Rows * Step - Gap + Between;
        public Size Size => new(Columns * Step - Gap, (Weeks + Columns - 1) / Columns * Part - Between);
        public Point Top(int week) => new(week % Columns * Step, week / Columns * Part);
        public Rect Of(int day)
        {
            var top = Top(day / Rows);
            return new(top.X, top.Y + Names + day % Rows * Step, Side, Side);
        }
    }

    public static readonly DependencyProperty DaysProperty = DependencyProperty.Register(nameof(Days), typeof(IReadOnlyList<ActivityDay>), typeof(ActivityGrid),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, (grid, e) => ((ActivityGrid)grid).KeepChosen((IReadOnlyList<ActivityDay>?)e.OldValue)));
    public static readonly DependencyProperty ChosenProperty = Part<ActivityDay?>(nameof(Chosen));
    public static readonly DependencyProperty FillProperty = Part<Brush?>(nameof(Fill));
    public static readonly DependencyProperty TrackProperty = Part<Brush?>(nameof(Track));
    public static readonly DependencyProperty MarkProperty = Part<Brush?>(nameof(Mark));
    public static readonly DependencyProperty MonthsProperty = Part<Brush?>(nameof(Months));

    private static DependencyProperty Part<T>(string name) => DependencyProperty.Register(name, typeof(T), typeof(ActivityGrid),
        new FrameworkPropertyMetadata(default(T), FrameworkPropertyMetadataOptions.AffectsRender));

    /// Time goes from left to right in every language.
    public ActivityGrid() => (Focusable, FlowDirection) = (true, FlowDirection.LeftToRight);

    public IReadOnlyList<ActivityDay>? Days { get => (IReadOnlyList<ActivityDay>?)GetValue(DaysProperty); set => SetValue(DaysProperty, value); }
    public ActivityDay? Chosen { get => (ActivityDay?)GetValue(ChosenProperty); private set => SetValue(ChosenProperty, value); }
    /// The squares of days with use.
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    /// The outline of days without.
    public Brush? Track { get => (Brush?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    /// The outline of today and of the chosen day.
    public Brush? Mark { get => (Brush?)GetValue(MarkProperty); set => SetValue(MarkProperty, value); }
    public Brush? Months { get => (Brush?)GetValue(MonthsProperty); set => SetValue(MonthsProperty, value); }

    /// A key was used to go to a day, or to come here.
    public event Action? Moved;

    /// Without one, a screen reader would pass it by.
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    private Places Now => Places.In(ActualWidth, Days?.Count ?? 0);
    private int At => Chosen is { } day && Days is [var first, ..] ? day.Date.DayNumber - first.Date.DayNumber : -1;

    /// A new count leaves the same day chosen, and at midnight today moves on.
    private void KeepChosen(IReadOnlyList<ActivityDay>? old) => Chosen = Days is not { Count: > 0 } days ? null
        : Chosen is { } day && day.Date != old?[^1].Date ? days[Math.Clamp(At, 0, days.Count - 1)] : days[^1];

    public void ShowChosen()
    {
        if (At >= 0) BringIntoView(Now.Of(At));
    }

    protected override Size MeasureOverride(Size room)
    {
        if (Days is not { Count: > 0 } days) return default;
        var size = Places.In(room.Width, days.Count).Size;
        return new(Math.Min(size.Width, room.Width), size.Height);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Days is not { Count: > 0 } days || e.KeyboardDevice.Modifiers != ModifierKeys.None) return;
        var (at, last) = (At, days.Count - 1);
        int? to = e.Key switch
        {
            Key.Up => at - 1,
            Key.Down => at + 1,
            Key.Left => at - 7,
            Key.Right => at + 7,
            Key.Home => 0,
            Key.End => last,
            _ => null,
        };
        if (to is not { } day) return;
        // Also at the edge, or the window would scroll instead.
        e.Handled = true;
        if (day >= 0 && day <= last) Chosen = days[day];
        Moved?.Invoke();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point(e.GetPosition(this));
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Point(e.GetPosition(this));
        Focus();
    }

    internal void Point(Point at)
    {
        if (Days is not { } days) return;
        var places = Now;
        for (var i = 0; i < days.Count; i++)
            if (Rect.Inflate(places.Of(i), Gap / 2, Gap / 2).Contains(at)) { Chosen = days[i]; return; }
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        InvalidateVisual();
        // Not after a click, which would move the page under the mouse.
        if (InputManager.Current.MostRecentInputDevice is KeyboardDevice) Moved?.Invoke();
    }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnLostKeyboardFocus(e); InvalidateVisual(); }
    protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); InvalidateVisual(); }

    protected override void OnRender(DrawingContext drawing)
    {
        if (Days is not { Count: > 0 } days) return;
        var places = Now;
        // The gaps answer the mouse too.
        drawing.DrawRectangle(Brushes.Transparent, null, new(RenderSize));
        var (empty, today, chosen) = (new Pen(Track, 1), new Pen(Mark, 1), new Pen(Mark, 2));
        // In full strength also around a day with little use, which stands out from days without that way.
        var used = new Pen(Fill, 1);
        for (var i = 0; i < days.Count; i++)
        {
            if (days[i].Level < 0) continue;
            var place = places.Of(i);
            var inner = Rect.Inflate(place, -0.5, -0.5);
            if (days[i].Level == 0) drawing.DrawRoundedRectangle(null, empty, inner, 1.5, 1.5);
            else
            {
                drawing.PushOpacity(Strengths[days[i].Level]);
                drawing.DrawRoundedRectangle(Fill, null, place, 2, 2);
                drawing.Pop();
                drawing.DrawRoundedRectangle(null, used, inner, 1.5, 1.5);
            }
            if (i == days.Count - 1) drawing.DrawRoundedRectangle(null, today, inner, 1.5, 1.5);
        }
        if (At is >= 0 and var at && (IsKeyboardFocused || IsMouseOver)) drawing.DrawRoundedRectangle(null, chosen, places.Of(at), 2, 2);
        DrawMonths(drawing, days, places);
    }

    private void DrawMonths(DrawingContext drawing, IReadOnlyList<ActivityDay> days, Places places)
    {
        var face = AppFont.Drawn(this);
        var sharpness = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        int Month(int week) => days[week * 7].Date.Month;
        for (var week = 0; week < places.Weeks; week++)
        {
            var begins = week % places.Columns == 0;
            if (!begins && Month(week) == Month(week - 1)) continue;
            var name = new FormattedText(days[week * 7].Date.ToDateTime(default).ToString("MMM", Wording.Dates), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, 12, Months, sharpness);
            var room = Math.Min(places.Weeks, (week / places.Columns + 1) * places.Columns);
            // Up to the next name, or to the edge.
            var next = Enumerable.Range(week + 1, room - week - 1).FirstOrDefault(w => Month(w) != Month(week), room);
            if (name.Width + 4 <= (next - week) * places.Step) drawing.DrawText(name, places.Top(week));
        }
    }
}
