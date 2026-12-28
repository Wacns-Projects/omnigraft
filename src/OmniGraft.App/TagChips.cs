using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A tag of another account, on a button that adds it.</summary>
internal sealed record KnownTag(string Tag)
{
    public string Spoken => Phrase.Of($"Add the tag {Tag}");
    public override string ToString() => Tag;
}

/// <summary>Tags on one line: as many as there is room for, and how many more there are.</summary>
internal sealed class TagChips : Panel
{
    public static readonly DependencyProperty TagsProperty = DependencyProperty.Register(nameof(Tags), typeof(IReadOnlyList<string>), typeof(TagChips),
        new FrameworkPropertyMetadata(Array.Empty<string>(), FrameworkPropertyMetadataOptions.AffectsMeasure, (on, e) => ((TagChips)on).Make((IReadOnlyList<string>?)e.OldValue ?? [])));

    private const double Gap = 4;
    private int shown;

    public IReadOnlyList<string> Tags { get => (IReadOnlyList<string>)GetValue(TagsProperty); set => SetValue(TagsProperty, value); }
    /// How many of them are to be seen.
    internal int Fit => shown;

    public TagChips() => Visibility = Visibility.Collapsed;

    private void Make(IReadOnlyList<string> before)
    {
        if (Tags.SequenceEqual(before)) return;
        // An empty line would leave its margin.
        Visibility = Tags.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        InternalChildren.Clear();
        foreach (var tag in Tags) InternalChildren.Add(Chip(tag));
        if (Tags.Count > 1) InternalChildren.Add(Chip(""));
        ToolTip = Tags.Count == 0 ? null : string.Join(Phrase.Comma, Tags);
        AutomationProperties.SetName(this, AccountRow.TextOf(Tags));
    }

    /// One text for a screen reader, with those there is no room for, and not a text for each.
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(TagChips owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
        protected override List<AutomationPeer>? GetChildrenCore() => null;
    }

    private static Border Chip(string text)
    {
        var chip = new Border { CornerRadius = new(4), Padding = new(6, 2, 6, 2), Child = new TextBlock { Text = text, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis } };
        chip.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
        return chip;
    }

    protected override Size MeasureOverride(Size room)
    {
        if (Tags.Count == 0) { shown = 0; return default; }
        foreach (UIElement chip in InternalChildren) chip.Measure(new(double.PositiveInfinity, room.Height));
        double Wide(int count) => InternalChildren.Cast<UIElement>().Take(count).Sum(c => c.DesiredSize.Width + Gap) - Gap;
        shown = Tags.Count;
        var width = Wide(shown);
        if (width > room.Width && Tags.Count > 1)
        {
            var more = (Border)InternalChildren[^1];
            for (shown--; ; shown--)
            {
                ((TextBlock)more.Child).Text = $"+{Tags.Count - shown}";
                // The text alone tells its border only after this pass.
                more.InvalidateMeasure();
                more.Measure(new(double.PositiveInfinity, room.Height));
                width = Wide(shown) + Gap + more.DesiredSize.Width;
                if (width <= room.Width || shown == 1) break;
            }
            // The first one is always there, cut short if need be.
            if (width > room.Width) InternalChildren[0].Measure(new(Math.Max(0, room.Width - Gap - more.DesiredSize.Width), room.Height));
        }
        else if (width > room.Width) InternalChildren[0].Measure(room);
        return new(Math.Min(width, room.Width), InternalChildren.Cast<UIElement>().Max(c => c.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        var x = 0.0;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var chip = InternalChildren[i];
            var isThere = i < shown || i == Tags.Count && shown < Tags.Count;
            // Not taken away, as that would begin the measuring anew.
            chip.Opacity = isThere ? 1 : 0;
            chip.Arrange(isThere ? new(x, 0, chip.DesiredSize.Width, size.Height) : default);
            if (isThere) x += chip.DesiredSize.Width + Gap;
        }
        return size;
    }
}
