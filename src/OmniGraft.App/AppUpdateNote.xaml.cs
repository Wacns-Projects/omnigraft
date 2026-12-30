using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;

namespace OmniGraft.App;

/// <summary>What came of an update of an app, with what can be done about it. It stands in the group of the app, and over the list while that is hidden.</summary>
internal partial class AppUpdateNote : UserControl
{
    public AppUpdateNote()
    {
        InitializeComponent();
        Languages.Dress(this);
    }

    private AppUpdates Updates => (AppUpdates)DataContext;

    private void TextChanged(object? sender, DataTransferEventArgs e)
    {
        // The other changes of the group come here as well, every minute at least.
        if (Equals(Said.Tag, Said.Text)) return;
        Said.Tag = Said.Text;
        // Only one of the two places is on screen.
        if (Said.Text.Length > 0) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (IsVisible) MainWindow.Announce(Said); });
    }

    private async void OpenAgain(object sender, RoutedEventArgs e) => await Updates.OpenAgainAsync();
    private async void CloseStray(object sender, RoutedEventArgs e) => await Updates.CloseStrayAsync();
    private void KeepStray(object sender, RoutedEventArgs e) => Updates.KeepStray();
}
