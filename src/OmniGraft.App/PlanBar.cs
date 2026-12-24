using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>What an account used beside the price of its plan, on the scale all accounts share. A line marks the plan price. A bar that doesn't fit the scale ends in an arrow.</summary>
internal sealed class PlanBar : FrameworkElement
{
    private const double High = 8, Tall = 16, Mark = 2, Gap = 2, Arrow = 8, Round = 3;

    public static readonly DependencyProperty LineProperty = DependencyProperty.Register(nameof(Line), typeof(PlanLine), typeof(PlanBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (bar, e) => { if (e.NewValue is PlanLine line) ((PlanBar)bar).SetResourceReference(FillProperty, AppColours.KeyOf(line.Provider)); }));
    private static readonly DependencyProperty FillProperty = DependencyProperty.Register("Fill", typeof(Brush), typeof(PlanBar), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty InkProperty = DependencyProperty.Register("Ink", typeof(Brush), typeof(PlanBar), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public PlanBar() => SetResourceReference(InkProperty, "TextFillColorPrimaryBrush");

    public PlanLine? Line { get => (PlanLine?)GetValue(LineProperty); set => SetValue(LineProperty, value); }

    /// Where the bar ends, where the plan price is, and whether an arrow follows the bar.
    internal static (double End, double Price, bool GoesOn) Places(double width, PlanLine line)
    {
        var goesOn = line.Times > line.Scale;
        // Little is not nothing.
        var end = goesOn ? width - Arrow - Gap : line.Times is > 0 and var times ? Math.Max(2, times / line.Scale * width) : 0;
        return (Math.Max(0, end), width / line.Scale, goesOn);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// Without one, a screen reader would pass it by.
    private sealed class Peer(PlanBar bar) : FrameworkElementAutomationPeer(bar)
    {
        protected override string GetNameCore() => bar.Line?.Spoken ?? "";
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;
    }

    protected override Size MeasureOverride(Size room) => new(0, Tall);

    protected override void OnRender(DrawingContext drawing)
    {
        // All of it answers the mouse.
        drawing.DrawRectangle(Brushes.Transparent, null, new(RenderSize));
        if (Line is not { Times: not null } line || ActualWidth <= Arrow + Gap) return;
        var (fill, ink, top) = ((Brush?)GetValue(FillProperty), (Brush?)GetValue(InkProperty), (Tall - High) / 2);
        var (end, price, goesOn) = Places(ActualWidth, line);
        if (end > 0)
        {
            // Nothing touches the mark, so that it is seen on any colour.
            var around = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new(0, 0, end, Tall)), new RectangleGeometry(new(price - Mark / 2 - Gap, 0, Mark + 2 * Gap, Tall)));
            drawing.PushClip(around);
            var round = goesOn || end <= Round ? 0 : Round;
            // Only the end that tells the value is round.
            drawing.DrawRoundedRectangle(fill, null, new(-round, top, end + round, High), round, round);
            drawing.Pop();
        }
        if (goesOn)
        {
            var arrow = new StreamGeometry();
            using (var draw = arrow.Open())
            {
                draw.BeginFigure(new(end + Gap, top - 2), true, true);
                draw.PolyLineTo([new(ActualWidth, Tall / 2), new(end + Gap, top + High + 2)], false, false);
            }
            drawing.DrawGeometry(fill, null, arrow);
        }
        drawing.DrawRectangle(ink, null, new(price - Mark / 2, 0, Mark, Tall));
    }
}
