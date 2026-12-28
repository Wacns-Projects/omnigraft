using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>A circle that is filled as far as Value says, from 0 to 100, starting at the top.</summary>
internal sealed class Ring : FrameworkElement
{
    /// It fills as a clock goes round in every language.
    public Ring() => FlowDirection = FlowDirection.LeftToRight;

    public static readonly DependencyProperty ValueProperty = Part<double>(nameof(Value));
    public static readonly DependencyProperty FillProperty = Part<Brush?>(nameof(Fill));
    public static readonly DependencyProperty TrackProperty = Part<Brush?>(nameof(Track));
    public static readonly DependencyProperty ThicknessProperty = Part(nameof(Thickness), 6.0);
    public static readonly DependencyProperty ArcThicknessProperty = Part(nameof(ArcThickness), double.NaN);
    public static readonly DependencyProperty IsDashedProperty = Part(nameof(IsDashed), false);

    private static DependencyProperty Part<T>(string name, T? usual = default) => DependencyProperty.Register(name, typeof(T), typeof(Ring),
        new FrameworkPropertyMetadata(usual, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? Track { get => (Brush?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }
    /// Thinner than the room it has, without moving the circle.
    public double ArcThickness { get => (double)GetValue(ArcThicknessProperty); set => SetValue(ArcThicknessProperty, value); }
    /// The circle for the whole is only hinted at, when nothing is known.
    public bool IsDashed { get => (bool)GetValue(IsDashedProperty); set => SetValue(IsDashedProperty, value); }

    /// Without one, a screen reader would pass it by.
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    protected override void OnRender(DrawingContext drawing)
    {
        var radius = (Math.Min(ActualWidth, ActualHeight) - Thickness) / 2;
        if (radius <= 0) return;
        var middle = new Point(ActualWidth / 2, ActualHeight / 2);
        drawing.DrawEllipse(null, new Pen(Track, 1) { DashStyle = IsDashed ? new([4, 4], 0) : DashStyles.Solid }, middle, radius, radius);
        var part = Math.Clamp(Value, 0, 100) / 100;
        var pen = new Pen(Fill, double.IsNaN(ArcThickness) ? Thickness : ArcThickness);
        if (part >= 0.9999) { drawing.DrawEllipse(null, pen, middle, radius, radius); return; }
        if (part <= 0) return;
        var angle = part * 2 * Math.PI;
        var shape = new StreamGeometry();
        using (var draw = shape.Open())
        {
            draw.BeginFigure(new(middle.X, middle.Y - radius), false, false);
            draw.ArcTo(new(middle.X + radius * Math.Sin(angle), middle.Y - radius * Math.Cos(angle)), new(radius, radius), 0, part > 0.5, SweepDirection.Clockwise, true, false);
        }
        drawing.DrawGeometry(null, pen, shape);
    }
}
