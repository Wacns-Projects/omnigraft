using System.Windows;
using System.Windows.Controls;

namespace OmniGraft.App;

/// <summary>How the panel by the clock is grouped, how large it is, and what the menu of the icon has.</summary>
internal partial class PanelBox : UserControl
{
    public PanelBox()
    {
        InitializeComponent();
        Languages.Dress(this);
    }

    /// What the choice leads to stands in the note, which a screen reader would only read at the next visit.
    private void GroupingChosen(object sender, SelectionChangedEventArgs e)
    {
        if (e.RemovedItems.Count > 0 && IsVisible && DataContext is MainModel { PanelNote.Length: > 0 } model) MainWindow.Tell(GroupingChoice, model.PanelNote);
    }

    private void ChooseMenu(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainModel model) new TrayMenuDialog(model) { Owner = Window.GetWindow(this) }.ShowDialog();
    }
}
