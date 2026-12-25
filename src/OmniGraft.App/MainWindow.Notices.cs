using System.Windows.Threading;

namespace OmniGraft.App;

internal partial class MainWindow
{
    /// Past notifications. What one leads to is shown when the list is closed, as this window can't be used before.
    internal void ShowNotices()
    {
        var dialog = new PastNoticesDialog(model) { Owner = this };
        dialog.ShowDialog();
        if (dialog.Chosen is not { } go) return;
        agentsWait = false;
        go(this);
    }

    /// Only once the keyboard is where the click has led, or a screen reader would talk over it.
    private void SayWithheld(string there, bool inStrip) => Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
    {
        MessageScroller.ScrollToTop();
        if (there.Length > 0) Tell(this, there);
        if (inStrip) Announce(MessageText);
    });

    /// The list of accounts with the details of one. A search or filter that leaves it out ends.
    internal void ShowAccount(AccountRow row)
    {
        GoTo(Place.Accounts);
        if (model.LeavesOut && !row.IsMatch) model.ShowAll();
        Accounts.Choose(row);
        UpdateLayout();
    }
}
