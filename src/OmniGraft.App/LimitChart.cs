using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Documents;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Past readings of one limit as a line in steps, with a dashed line at each reset. Where nothing was read for a
/// while there is a gap. The window says the same in words.</summary>
internal sealed class LimitChart : FrameworkElement
{
    /// Time goes from left to right in every language.
    public LimitChart() => FlowDirection = FlowDirection.LeftToRight;

    /// A limit that doesn't change is saved once an hour, at the next reading after that.
    public static readonly TimeSpan Gap = TimeSpan.FromHours(3);
    /// Resets closer together than this would become a grey area.
    private const double Apart = 5;

    public static readonly DependencyProperty LineProperty = Part(nameof(Line));
    public static readonly DependencyProperty TrackProperty = Part(nameof(Track));
    public static readonly DependencyProperty MarkProperty = Part(nameof(Mark));

    private static DependencyProperty Part(string name) => DependencyProperty.Register(name, typeof(Brush), typeof(LimitChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush? Line { get => (Brush?)GetValue(LineProperty); set => SetValue(LineProperty, value); }
    /// The lines at 0, 50 and 100%.
    public Brush? Track { get => (Brush?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    /// The resets and the percentages.
    public Brush? Mark { get => (Brush?)GetValue(MarkProperty); set => SetValue(MarkProperty, value); }

    private IReadOnlyList<LimitReading> readings = [];
    private IReadOnlyList<DateTimeOffset> resets = [];
    private DateTimeOffset from, to;
    private bool used;

    public void Show(IReadOnlyList<LimitReading> readings, IEnumerable<DateTimeOffset> resets, DateTimeOffset from, DateTimeOffset to, bool used)
    {
        (this.readings, this.resets, this.from, this.to, this.used) = (readings, resets.ToList(), from, to, used);
        InvalidateVisual();
    }

    /// Without one, a screen reader would pass it by.
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    /// The readings that follow each other without a gap.
    internal static IEnumerable<List<LimitReading>> Runs(IReadOnlyList<LimitReading> readings)
    {
        var run = new List<LimitReading>();
        foreach (var reading in readings)
        {
            if (run.Count > 0 && reading.At - run[^1].At > Gap) { yield return run; run = []; }
            run.Add(reading);
        }
        if (run.Count > 0) yield return run;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var face = AppFont.Drawn(this);
        var sharpness = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var names = new[] { 100, 50, 0 }.Select(p => (Percent: p, Text: new FormattedText($"{p}%", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, 12, Mark, sharpness))).ToList();
        var (left, edge) = (names.Max(n => n.Text.Width) + 8, names[0].Text.Height / 2);
        var (width, height) = (ActualWidth - left - 2, ActualHeight - 2 * edge);
        if (width <= 0 || height <= 0 || to <= from) return;
        double X(DateTimeOffset at) => left + Math.Clamp((at - from) / (to - from), 0, 1) * width;
        double Y(double percent) => edge + (100 - percent) / 100 * height;

        foreach (var (percent, text) in names)
        {
            drawing.DrawText(text, new(left - 8 - text.Width, Y(percent) - text.Height / 2));
            drawing.DrawLine(new Pen(Track, 1), new(left, Y(percent)), new(left + width, Y(percent)));
        }
        var (dashed, last) = (new Pen(Mark, 1) { DashStyle = new([3, 3], 0) }, double.NegativeInfinity);
        foreach (var x in resets.Select(X).Where(x => x > left))
        {
            if (x - last < Apart) continue;
            drawing.DrawLine(dashed, new(x, Y(100)), new(x, Y(0)));
            last = x;
        }
        var shape = new StreamGeometry();
        using (var draw = shape.Open())
            foreach (var run in Runs(readings))
            {
                double Value(LimitReading r) => Y(used ? 100 - r.Left : r.Left);
                draw.BeginFigure(new(X(run[0].At), Value(run[0])), false, false);
                for (var i = 1; i < run.Count; i++)
                {
                    draw.LineTo(new(X(run[i].At), Value(run[i - 1])), true, true);
                    draw.LineTo(new(X(run[i].At), Value(run[i])), true, true);
                }
                // The newest one still holds, and one by itself must be seen.
                var end = run[^1] == readings[^1] && to - run[^1].At <= Gap ? X(to) : X(run[^1].At);
                draw.LineTo(new(Math.Max(end, X(run[0].At) + 2), Value(run[^1])), true, true);
            }
        drawing.DrawGeometry(null, new Pen(Line, 2) { LineJoin = PenLineJoin.Round }, shape);
    }
}
