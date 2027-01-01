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
        var many = new[] { model.ClaimsText, model.FilesText, model.HelpersText }.Count(t => t.Length > 0);
        var isWide = Root.ActualWidth >= (many switch { 3 => 900, 2 => 680, _ => 480 });
        DockPanel.SetDock(AboutButtons, isWide ? Dock.Right : Dock.Bottom);
        AboutButtons.Margin = isWide ? new(16, 0, 0, 0) : new(0, 0, 0, many > 0 ? 6 : 0);
    }
}
