using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace OmniGraft.App;

/// <summary>The card under the list of limits that looks closer at one of them. Its DataContext is the TokensModel.</summary>
internal partial class LimitLookBox : UserControl
{
    public LimitLookBox()
    {
        InitializeComponent();
        Languages.Dress(this);
    }

    /// The keyboard belongs on one of its parts, where the arrow keys choose.
    private void GoToPart(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus == ByChoice) (ByChoice.ItemContainerGenerator.ContainerFromItem(ByChoice.SelectedItem) as UIElement)?.Focus();
    }

    /// A click with Ctrl takes the choice away, but the list is still split that way.
    private void PartChosen(object sender, SelectionChangedEventArgs e)
    {
        if (ByChoice.SelectedItem is null && DataContext is TokensModel model) ByChoice.SelectedIndex = model.LookByChat ? 1 : 0;
    }
}
