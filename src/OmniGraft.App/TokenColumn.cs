using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One column of the chart: in one colour, or split by app from the bottom up. The whole height answers the mouse, so a low column can be read too.</summary>
internal sealed class TokenColumn : FrameworkElement
{
    private const double Widest = 28, Gap = 2, Round = 3;

    public static readonly DependencyProperty BarProperty = Part<TokenBar?>(nameof(Bar));
    public static readonly DependencyProperty IsPlainProperty = Part<bool>(nameof(IsPlain));
    private static readonly DependencyProperty PlainProperty = Part<Brush?>("Plain");
    private static readonly Dictionary<Provider, DependencyProperty> Colours = Enum.GetValues<Provider>().ToDictionary(app => app, app => Part<Brush?>($"{app}Colour"));

    private static DependencyProperty Part<T>(string name) => DependencyProperty.Register(name, typeof(T), typeof(TokenColumn),
        new FrameworkPropertyMetadata(default(T), FrameworkPropertyMetadataOptions.AffectsRender));

    public TokenColumn()
    {
        SetResourceReference(PlainProperty, "AccentFillColorDefaultBrush");
        foreach (var (app, colour) in Colours) SetResourceReference(colour, AppColours.KeyOf(app));
    }

    public TokenBar? Bar { get => (TokenBar?)GetValue(BarProperty); set => SetValue(BarProperty, value); }

    /// In one colour, also when it is made up of several apps.
    public bool IsPlain { get => (bool)GetValue(IsPlainProperty); set => SetValue(IsPlainProperty, value); }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// Without one, a screen reader would pass it by.
    private sealed class Peer(TokenColumn column) : FrameworkElementAutomationPeer(column)
    {
        protected override string GetNameCore() => column.Bar?.Spoken ?? "";
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;
    }

    /// Where the parts go in a given room, from the bottom up.
    internal static IReadOnlyList<Rect> Places(Size room, double height, IReadOnlyList<double> shares)
    {
        if (height <= 0) return [];
        var wide = Math.Min(Widest, Math.Max(1, room.Width - Gap));
        // Little is not nothing.
        var (left, whole, bottom) = ((room.Width - wide) / 2, Math.Max(2, height * room.Height), room.Height);
        var places = new List<Rect>();
        foreach (var share in shares)
        {
            var high = share * whole;
            // The gap comes off the upper part, and a thin part stays in sight.
            var shown = places.Count == 0 ? high : Math.Max(1, high - Gap);
            places.Add(new(left, bottom - high, wide, shown));
            bottom -= high;
        }
        return places;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        drawing.DrawRectangle(Brushes.Transparent, null, new(RenderSize));
        if (Bar is not { } bar) return;
        var parts = IsPlain ? [] : bar.Parts;
        var places = Places(RenderSize, bar.Height, parts.Count > 0 ? parts.Select(p => p.Share).ToList() : [1]);
        for (var i = 0; i < places.Count; i++)
        {
            var brush = (Brush?)GetValue(parts.Count > 0 ? Colours[parts[i].App] : PlainProperty);
            var place = places[i];
            // Only the end that tells the value is round.
            if (i < places.Count - 1 || place.Height <= Round || place.Width <= 2 * Round) { drawing.DrawRectangle(brush, null, place); continue; }
            drawing.PushClip(new RectangleGeometry(place));
            drawing.DrawRoundedRectangle(brush, null, new(place.X, place.Y, place.Width, place.Height + Round), Round, Round);
            drawing.Pop();
        }
    }
}
