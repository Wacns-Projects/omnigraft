using System.Windows.Controls;

namespace OmniGraft.App;

/// <summary>How the panel by the clock is grouped, and how large it is.</summary>
internal partial class PanelBox : UserControl
{
    public PanelBox() => InitializeComponent();

    /// What the choice leads to stands in the note, which a screen reader would only read at the next visit.
    private void GroupingChosen(object sender, SelectionChangedEventArgs e)
    {
        if (e.RemovedItems.Count > 0 && IsVisible && DataContext is MainModel { PanelNote.Length: > 0 } model) MainWindow.Tell(GroupingChoice, model.PanelNote);
    }
}
