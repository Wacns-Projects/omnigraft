using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>A circle that is filled as far as Value says, from 0 to 100, starting at the top.</summary>
internal sealed class Ring : FrameworkElement
{
    private const double Thickness = 6;

    public static readonly DependencyProperty ValueProperty = Part<double>(nameof(Value));
    public static readonly DependencyProperty FillProperty = Part<Brush?>(nameof(Fill));
    public static readonly DependencyProperty TrackProperty = Part<Brush?>(nameof(Track));

    private static DependencyProperty Part<T>(string name) => DependencyProperty.Register(name, typeof(T), typeof(Ring),
        new FrameworkPropertyMetadata(default(T), FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? Track { get => (Brush?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }

    /// Without one, a screen reader would pass it by.
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    protected override void OnRender(DrawingContext drawing)
    {
        var radius = (Math.Min(ActualWidth, ActualHeight) - Thickness) / 2;
        if (radius <= 0) return;
        var middle = new Point(ActualWidth / 2, ActualHeight / 2);
        drawing.DrawEllipse(null, new Pen(Track, 1), middle, radius, radius);
        var part = Math.Clamp(Value, 0, 100) / 100;
        var pen = new Pen(Fill, Thickness);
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
