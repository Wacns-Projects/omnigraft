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
}
