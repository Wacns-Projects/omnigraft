using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>Every key of OmniGraft, to look up.</summary>
internal partial class KeysDialog : Window
{
    public KeysDialog(MainModel model)
    {
        InitializeComponent();
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(560 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = Math.Min(760 * TextSize.Scale, SystemParameters.WorkArea.Height);
        foreach (var (name, lines) in KeyList.Of(model))
        {
            var card = new SettingCard { Heading = name };
            foreach (var line in lines) card.Items.Add(new SettingLine { Text = line.Does, Content = new TextBlock { Text = line.Keys, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap } });
            Groups.Children.Add(card);
        }
    }
}
