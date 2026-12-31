using System.Windows;
using System.Windows.Controls;

namespace OmniGraft.App;

/// <summary>What stands below a switch for the links of an app: how far it is, which step is left, and the buttons for it. Its DataContext is the model of these links.</summary>
internal partial class LinkStepsBox : UserControl
{
    public LinkStepsBox()
    {
        InitializeComponent();
        Languages.Dress(this);
    }

    private LinksModel Model => (LinksModel)DataContext;

    private async void Ask(object sender, RoutedEventArgs e) { await Model.AskAsync(); Say(); }
    private async void ShowApps(object sender, RoutedEventArgs e) { await Model.ShowDefaultAppsAsync(); Say(); }
    private void Say() { if (Model.Answer.Length > 0) MainWindow.Announce(LinkAnswer); }
}
