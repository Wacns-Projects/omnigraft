using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;

namespace OmniGraft.App;

/// What stands below the menu about updates of OmniGraft.
internal partial class MainWindow
{
    /// The buttons take each other's place, so a second press that was meant for the one before must not reach the next.
    internal static readonly TimeSpan Settles = TimeSpan.FromSeconds(1);
    /// Not the time of day, which can be set.
    internal Func<TimeSpan> Clock { get; set; } = () => TimeSpan.FromMilliseconds(Environment.TickCount64);
    /// What could be pressed last, and since when.
    private (bool Cancel, bool Install, bool Ready, bool Again, string Version) there;
    private TimeSpan? since;
    /// Where the keyboard was when its button went or was turned off for a while.
    private IInputElement? stood;

    private void FollowUpdates()
    {
        there = Pressable;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainModel.UpdateHint)) Fit();
            if (e.PropertyName is not (nameof(MainModel.CanUpdate) or nameof(MainModel.CanCancelDownload) or nameof(MainModel.OffersInstall) or nameof(MainModel.UpdateIsReady) or nameof(MainModel.HasSkipped))) return;
            // While all of them are off, nothing can be pressed. One that comes back as it was is no change.
            if ((model.CanUpdate || model.CanCancelDownload) && there != Pressable) (there, since) = (Pressable, Clock());
            KeepKeyboard();
        };
        // A held Enter would press the next one as well, however long it takes.
        Updates.PreviewKeyDown += (_, e) => { if (e.IsRepeat && e.Key is Key.Enter or Key.Space) e.Handled = true; };
    }

    /// Whether somebody who uses this window has the update before their eyes.
    internal bool ShowsUpdate(nint front) => WindowFamily.Has(WindowFamily.Handle(this), front) && Updates.IsVisible && WindowState != WindowState.Minimized && model.UpdateWaits;

    private (bool, bool, bool, bool, string) Pressable => (model.CanCancelDownload, model.OffersInstall, model.UpdateIsReady, model.HasSkipped, model.SkipName);

    /// Every press goes through here, by mouse, by key or by a screen reader.
    private void Press(Action action)
    {
        if (since is not { } at || Clock() - at >= Settles) action();
        // A click gave it the keyboard, and the next Enter would do what wasn't meant.
        else if (IsHere(FocusManager.GetFocusedElement(this))) AppPage.GiveKeyboard(UpdateText);
    }

    private void CheckForUpdate(object sender, RoutedEventArgs e) => Press(async () => await model.CheckForUpdateAsync(asked: true));
    private void Update(object sender, RoutedEventArgs e) => Press(async () => await model.UpdateAsync());
    private void CancelDownload(object sender, RoutedEventArgs e) => Press(model.CancelDownload);
    private void SkipUpdate(object sender, RoutedEventArgs e) => Press(model.SkipUpdate);
    private void OfferAgain(object sender, RoutedEventArgs e) => Press(async () => await model.OfferAgainAsync());
    private void NewsOfUpdate(object sender, RoutedEventArgs e) => Press(() => ShowNews(sender, e));

    private bool IsHere(IInputElement? element) => element is DependencyObject it && (it as FrameworkContentElement)?.Parent is var parent && Updates.IsAncestorOf(parent ?? it);
    private static bool CanStand(IInputElement? element) => element is Hyperlink { IsEnabled: true, Parent: UIElement { IsVisible: true } } or UIElement { IsEnabled: true, IsVisible: true };

    /// This comes before WPF takes the keyboard away from a button that goes.
    private void KeepKeyboard()
    {
        if (stood is null && FocusManager.GetFocusedElement(this) is var now && IsHere(now)) stood = now;
        if (stood is not null) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, GiveKeyboardBack);
    }

    private void GiveKeyboardBack()
    {
        if (stood is null) return;
        var held = FocusManager.GetFocusedElement(this);
        // The person went on to something else meanwhile, or it stands well.
        if (held is not (null or Window) && !IsHere(held) || IsHere(held) && CanStand(held)) { stood = null; return; }
        var next = CanStand(stood) ? stood : new IInputElement[] { CancelButton, CheckButton }.FirstOrDefault(CanStand)
            // Never moved to the button that installs and restarts, where the next Enter would do that. It is one Tab away.
            ?? (CanStand(UpdateButton) ? UpdateText : null);
        // All are off, and one more change comes.
        if (next is null) return;
        stood = null;
        if (next is UIElement one) AppPage.GiveKeyboard(one); else next.Focus();
    }
}
