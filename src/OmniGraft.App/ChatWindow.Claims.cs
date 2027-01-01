using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace OmniGraft.App;

/// What the last reply says was done, each line leading to its step.
internal partial class ChatWindow
{
    private void ShowClaims(object sender, RoutedEventArgs e) => MenuOfClaims((Button)sender).IsOpen = true;

    internal ContextMenu MenuOfClaims(Button button)
    {
        var menu = new ContextMenu { LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale), PlacementTarget = button, Placement = PlacementMode.Bottom };
        foreach (var claim in model.Claims)
        {
            var item = new MenuItem { Header = claim.Line };
            item.Click += async (_, _) => await model.GoAsync(claim.Place);
            menu.Items.Add(item);
        }
        return menu;
    }
}
