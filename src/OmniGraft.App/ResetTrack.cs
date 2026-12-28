using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The sign of a reset: a circle, a diamond or a square, so that nobody needs the colour to tell them apart. Empty inside when it comes from an older reading.</summary>
internal sealed class ResetSign : FrameworkElement
{
    public const double Side = 16;
    public static readonly DependencyProperty KindProperty = Part(nameof(Kind), ResetKind.Short);
    public static readonly DependencyProperty IsOldProperty = Part(nameof(IsOld), false);
    public static readonly DependencyProperty FillProperty = Part<Brush?>(nameof(Fill), null);

    private static DependencyProperty Part<T>(string name, T usual) =>
        DependencyProperty.Register(name, typeof(T), typeof(ResetSign), new FrameworkPropertyMetadata(usual, FrameworkPropertyMetadataOptions.AffectsRender));

    public ResetSign() => (Width, Height) = (Side, Side);

    public ResetKind Kind { get => (ResetKind)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public bool IsOld { get => (bool)GetValue(IsOldProperty); set => SetValue(IsOldProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    protected override void OnRender(DrawingContext drawing)
    {
        // The whole square answers the mouse.
        drawing.DrawRectangle(Brushes.Transparent, null, new(0, 0, Side, Side));
        // Either a line or a filling, as a colour that lets something through would show where they meet.
        var (inside, line, middle) = (IsOld ? null : Fill, IsOld ? new Pen(Fill, 2) : null, new Point(Side / 2, Side / 2));
        var more = IsOld ? 0 : 1;
        switch (Kind)
        {
            case ResetKind.Short: drawing.DrawEllipse(inside, line, middle, 4.5 + more, 4.5 + more); break;
            case ResetKind.Long:
                drawing.PushTransform(new RotateTransform(45, middle.X, middle.Y));
                drawing.DrawRectangle(inside, line, new(4 - more, 4 - more, 8 + 2 * more, 8 + 2 * more));
                drawing.Pop();
                break;
            default: drawing.DrawRoundedRectangle(inside, line, new(3.5 - more, 3.5 - more, 9 + 2 * more, 9 + 2 * more), 1, 1); break;
        }
    }
}

/// <summary>One account's part of the time line, or with IsAxis the times above all of them. A sign stands where its time is, and those that would cover each other stand below each other.</summary>
internal sealed class ResetTrack : Panel
{
    /// Half a sign, so that one at either end isn't cut off.
    private const double Edge = ResetSign.Side / 2, Above = 4;
    public static readonly DependencyProperty RowProperty = DependencyProperty.Register(nameof(Row), typeof(ResetRow), typeof(ResetTrack),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, (track, _) => ((ResetTrack)track).Fill()));
    /// Apart from the row, as it goes on every minute.
    public static readonly DependencyProperty SpanProperty = DependencyProperty.Register(nameof(Span), typeof(ResetSpan), typeof(ResetTrack),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty IsAxisProperty = DependencyProperty.Register(nameof(IsAxis), typeof(bool), typeof(ResetTrack), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty LineProperty = DependencyProperty.Register(nameof(Line), typeof(Brush), typeof(ResetTrack), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty InkProperty = DependencyProperty.Register(nameof(Ink), typeof(Brush), typeof(ResetTrack), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public ResetTrack()
    {
        // Time goes from left to right in every language.
        FlowDirection = FlowDirection.LeftToRight;
        SetResourceReference(LineProperty, "ControlStrokeColorDefaultBrush");
        SetResourceReference(InkProperty, "TextFillColorSecondaryBrush");
    }

    public ResetRow? Row { get => (ResetRow?)GetValue(RowProperty); set => SetValue(RowProperty, value); }
    public ResetSpan? Span { get => (ResetSpan?)GetValue(SpanProperty); set => SetValue(SpanProperty, value); }
    public bool IsAxis { get => (bool)GetValue(IsAxisProperty); set => SetValue(IsAxisProperty, value); }
    public Brush? Line { get => (Brush?)GetValue(LineProperty); set => SetValue(LineProperty, value); }
    public Brush? Ink { get => (Brush?)GetValue(InkProperty); set => SetValue(InkProperty, value); }

    private void Fill()
    {
        InternalChildren.Clear();
        if (IsAxis || Row is not { } row) return;
        foreach (var mark in row.Marks)
        {
            var sign = new ResetSign { Kind = mark.What.Kind, IsOld = mark.IsOld, ToolTip = mark.Words };
            sign.SetResourceReference(ResetSign.FillProperty, row.App is { } app ? AppColours.KeyOf(app) : "TextFillColorSecondaryBrush");
            ToolTipService.SetInitialShowDelay(sign, 100);
            InternalChildren.Add(sign);
        }
    }

    internal static double At(DateTimeOffset at, DateTimeOffset from, DateTimeOffset to, double width) =>
        Edge + Math.Clamp((at - from) / (to - from), 0, 1) * Math.Max(0, width - 2 * Edge);

    /// Where each sign is. The first free line that has room for it, so that its place along the line stays exact.
    internal static IReadOnlyList<(double X, int Line)> Places(IReadOnlyList<DateTimeOffset> times, DateTimeOffset from, DateTimeOffset to, double width)
    {
        var ends = new List<double>();
        return [.. times.Select(t =>
        {
            var x = At(t, from, to, width);
            var line = ends.FindIndex(e => e <= x - Edge);
            if (line < 0) { line = ends.Count; ends.Add(0); }
            ends[line] = x + Edge;
            return (x, line);
        })];
    }

    private IReadOnlyList<(double X, int Line)> PlacesIn(double width) => Row is { } row && Span is { } span && !IsAxis ? Places([.. row.Marks.Select(m => m.Moment)], span.From, span.To, width) : [];

    protected override Size MeasureOverride(Size room)
    {
        var width = double.IsInfinity(room.Width) ? 200 : room.Width;
        foreach (UIElement child in InternalChildren) child.Measure(new(ResetSign.Side, ResetSign.Side));
        return new(width, IsAxis ? Text("0").Height + Above : PlacesIn(width).Select(p => p.Line + 1).Append(1).Max() * ResetSign.Side + 2 * Above);
    }

    protected override Size ArrangeOverride(Size size)
    {
        var places = PlacesIn(size.Width);
        var lines = places.Select(p => p.Line + 1).Append(1).Max();
        var top = (size.Height - lines * ResetSign.Side) / 2;
        for (var i = 0; i < places.Count && i < InternalChildren.Count; i++)
            InternalChildren[i].Arrange(new(places[i].X - Edge, top + places[i].Line * ResetSign.Side, ResetSign.Side, ResetSign.Side));
        return size;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (Span is not { } span) return;
        var (height, end) = (ActualHeight, 0.0);
        var ticks = ResetCalendar.Ticks(span.From, span.To).Prepend((At: span.From, Name: Phrase.Of("Now", "on a line of time")));
        foreach (var (at, name) in ticks)
        {
            var x = Math.Round(At(at, span.From, span.To, ActualWidth)) + 0.5;
            if (!IsAxis) { drawing.DrawLine(new(at == span.From ? Ink : Line, 1), new(x, 0), new(x, height)); continue; }
            var text = Text(name);
            // Left of its line stands the time before it.
            if (x < end || x + text.Width > ActualWidth) continue;
            drawing.DrawText(text, new(x, 0));
            end = x + text.Width + 8;
        }
    }

    private FormattedText Text(string text) => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, AppFont.Drawn(this), 12, Ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
}
