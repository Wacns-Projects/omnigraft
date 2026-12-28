using System.Windows;
using System.Windows.Controls;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One line that says that the limits below it are those of the demo, in the windows without its strip. In the real OmniGraft, it takes no room.</summary>
internal sealed class DemoMark : Border
{
    public static string Words => Phrase.Of("Demo: made-up accounts");
    public static string Title => Phrase.Of("OmniGraft demo");
    public static string Spoken => Phrase.Of("Demo");

    public DemoMark()
    {
        (Padding, CornerRadius, BorderThickness) = (new(8, 4, 8, 4), new(4), new(1));
        SetResourceReference(BackgroundProperty, "SystemFillColorAttentionBackgroundBrush");
        SetResourceReference(BorderBrushProperty, "CardStrokeColorDefaultBrush");
        Child = new TextBlock { Text = Words, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        Visibility = Visibility.Collapsed;
    }

    public void Show(MainModel model) => Visibility = model.Scene is null ? Visibility.Collapsed : Visibility.Visible;
}
