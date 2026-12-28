using System.Windows.Threading;
using OmniGraft.Core;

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

    /// The help, with the page about this opened in it.
    internal void ShowHelp(HowTo? its)
    {
        if (!IsOut(Place.Settings)) ComeForward();
        ((SettingsPage)Go(Place.Settings)).ShowHowTo(its);
    }

    internal void ShowGuide()
    {
        model.SwitchGuide(true);
        ComeForward();
        ((AccountsPage)GoTo(Place.Accounts)).ShowGuide();
    }

    private void FollowGuide()
    {
        model.GoToPage = place => { if (!IsOut(place)) ComeForward(); GoTo(place); };
        model.GoToGuide = ShowGuide;
        model.GoToHelp = () => ShowHelp(null);
        if (model.Scene is not { } scene) return;
        Title = Phrase.Of("OmniGraft demo");
        DemoPart.Show(scene, () => Quit?.Invoke());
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
