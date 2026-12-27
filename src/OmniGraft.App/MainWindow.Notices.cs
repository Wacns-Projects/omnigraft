using System.Windows;
using System.Windows.Controls;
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
        awaited = null;
        go(this);
    }

    // Messages of the app. They stand in this window, and also in that of a page when the person is there.

    /// The window of a page to which the last way led, or null for this one.
    private OutWindow? led;
    internal void LeadHere() => led = null;
    internal Func<nint> InFront { get; init; } = WindowFamily.InFront;

    internal TextBlock MessageText => Strip.MessageText;
    internal ScrollViewer MessageScroller => Strip.MessageScroller;

    private static bool IsSeen(Window window) => window.IsVisible && window.WindowState != WindowState.Minimized;
    /// Otherwise a message has to be a notification.
    internal bool ShowsMessages => IsSeen(this) || outs.Values.Any(IsSeen);

    /// Whether the window in front is one of the app's: this one, that of a page, or a dialog of either. The only place that knows which those are.
    internal bool IsInUse(nint front) => WindowFamily.Has(WindowFamily.Handle(this), front) || UsedOut(front) is not null;
    private OutWindow? UsedOut(nint front) => outs.Values.FirstOrDefault(o => WindowFamily.Has(WindowFamily.Handle(o), front));

    private void SayMessage()
    {
        var front = InFront();
        // In use, or the only one that can be seen.
        var page = UsedOut(front) ?? (IsSeen(this) ? null : outs.Values.FirstOrDefault(IsSeen));
        ShowMessageIn(page);
        // One that was never seen has no parts yet, and what can't be seen isn't read out.
        page?.UpdateLayout();
        Announce((page?.Strip ?? Strip).MessageText);
    }

    internal void ShowMessageIn(OutWindow? page) { foreach (var window in outs.Values) window.Strip.Visibility = window == page ? Visibility.Visible : Visibility.Collapsed; }

    /// What a notification left out is shown where the click has led.
    private void SayWithheld(string there, bool inStrip)
    {
        var page = led is not null && outs.ContainsValue(led) ? led : null;
        // It stands in a place of its own, which only this window has.
        if (there.Length > 0 && page is not null) { page = null; ComeForward(); }
        if (inStrip) ShowMessageIn(page);
        // Only once the keyboard is there too, or a screen reader would talk over it.
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            var strip = page?.Strip ?? Strip;
            strip.MessageScroller.ScrollToTop();
            if (there.Length > 0) Tell(this, there);
            if (inStrip) Announce(strip.MessageText);
        });
    }

    /// The list of accounts with the details of one. A search or filter that leaves it out ends.
    internal void ShowAccount(AccountRow row)
    {
        GoTo(Place.Accounts);
        if (model.LeavesOut && !row.IsMatch) model.ShowAll();
        Accounts.Choose(row);
        UpdateLayout();
    }
}
