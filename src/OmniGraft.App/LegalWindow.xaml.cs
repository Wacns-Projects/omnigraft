using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>The licence of OmniGraft, or the work of others that it uses, with their licences.</summary>
internal partial class LegalWindow : Window
{
    public LegalWindow(string title, IReadOnlyList<(LegalPart Part, string Text)> parts)
    {
        InitializeComponent();
        Title = title;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(560 * TextSize.Scale, SystemParameters.WorkArea.Width);
        Height = Math.Min(560 * TextSize.Scale, SystemParameters.WorkArea.Height);
        (MinWidth, MinHeight) = (Math.Min(320 * TextSize.Scale, Width), Math.Min(240 * TextSize.Scale, Height));
        foreach (var (part, text) in parts) Add(part, text);
        // So that the arrow keys scroll at once.
        Loaded += (_, _) => Scroller.Focus();
    }

    public static LegalWindow Licence() => new("Licence of OmniGraft", LegalText.Licence());
    public static LegalWindow Credits() => new("Credits and licences", LegalText.Credits());

    private void Add(LegalPart part, string text)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new(0, 4, 0, 4) };
        if (part == LegalPart.Heading)
        {
            (block.FontSize, block.FontWeight, block.Margin) = (16, FontWeights.SemiBold, new(0, Parts.Children.Count == 0 ? 0 : 24, 0, 4));
            AutomationProperties.SetHeadingLevel(block, AutomationHeadingLevel.Level1);
        }
        if (part == LegalPart.Terms)
        {
            block.FontSize = 12;
            block.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        }
        Parts.Children.Add(block);
    }
}
