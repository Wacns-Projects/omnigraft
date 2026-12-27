using System.Windows.Threading;

namespace OmniGraft.App;

/// What other windows and the palette lead to.
internal partial class MainWindow
{
    /// Where the rings at the edge are chosen, moved and turned off.
    internal void ShowMiniSettings()
    {
        var page = (SettingsPage)Go(Place.Settings);
        page.Choose(page.Look);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { page.MiniCard.BringIntoView(); page.MiniChoice.Focus(); });
    }

    /// After the start that a restore, a reset or erasing needs: where the person was, at the result.
    internal void ShowBackup(StartResult result)
    {
        // Or it would go on to the last page a moment later.
        wished = null;
        var page = (SettingsPage)Go(Place.Settings);
        page.Choose(page.BackupAndReset);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => page.BackupPart.ShowResult(result.Kind));
    }
}
