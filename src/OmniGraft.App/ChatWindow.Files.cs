using System.Windows;
using System.Windows.Controls;

namespace OmniGraft.App;

/// The files that the conversation made, in a window of their own.
internal partial class ChatWindow
{
    private MadeFilesWindow? files;

    private void ShowFiles(object sender, RoutedEventArgs e)
    {
        // The conversation can have been read again.
        files?.Close();
        files = new(model.ListFiles()) { Owner = this };
        files.Closed += (sender, _) => { if (files == sender) files = null; };
        files.Show();
    }

    /// Beside the name of the conversation, or under it where that would leave too little room for the name.
    private void PlaceButtons()
    {
        var isWide = Root.ActualWidth >= (model.FilesText.Length > 0 && model.HelpersText.Length > 0 ? 680 : 480);
        DockPanel.SetDock(AboutButtons, isWide ? Dock.Right : Dock.Bottom);
        AboutButtons.Margin = isWide ? new(16, 0, 0, 0) : new(0, 0, 0, model.FilesText.Length + model.HelpersText.Length > 0 ? 6 : 0);
    }
}
