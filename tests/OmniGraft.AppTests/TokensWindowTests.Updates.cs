using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

/// What stands below the menu about an update, and its choices in Settings.
public sealed partial class TokensWindowTests
{
    private static Hyperlink LinkIn(TextBlock part) => part.Inlines.OfType<Hyperlink>().Single();

    /// Beside the buttons it would be a tall column that takes the page away.
    [Theory]
    [InlineData(400, 1, true)]
    [InlineData(850, 2.25, true)]
    [InlineData(700, 1, false)]
    public void Why_an_update_waits_has_the_whole_width_of_a_narrow_window(double width, double scale, bool isBelow) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var backend = new FakeBackend { NewVersion = "9.0.0" };
            backend.LoadSettings().InstallUpdates = true;
            var model = new MainModel(backend, () => AppTests.Now);
            await model.LoadAsync();
            var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false, Width = width };
            window.Show();
            await model.CheckForUpdateAsync();
            await Settle(window);
            double Top(FrameworkElement e) => e.TransformToAncestor(window.Updates).Transform(new()).Y;
            Assert.True(Top(window.UpdateButtons) < Top(window.UpdateText) + window.UpdateText.ActualHeight);
            model.ShowsWindow = () => true;
            model.LookWhyItWaits();
            await Settle(window);
            Assert.Contains("waits while its window is open", window.UpdateText.Text);
            Assert.Equal(isBelow, Top(window.UpdateButtons) >= Top(window.UpdateText) + window.UpdateText.ActualHeight);
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Theory]
    [InlineData(1180, 1)]
    [InlineData(700, 1)]
    [InlineData(450, 1)]
    [InlineData(1012, 2.25)]
    [InlineData(1180, 2.25)]
    [InlineData(1800, 2.25)]
    public void An_update_can_be_cancelled_skipped_and_offered_again_beside_its_button(double width, double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var backend = new FakeBackend { NewVersion = "9.0.0", DownloadEnds = new() };
            var model = new MainModel(backend, () => AppTests.Now) { DownloadsUpdates = false };
            await model.LoadAsync();
            var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, Width = width };
            window.Show();
            window.Activate();
            async Task Until(Func<bool> done) { for (var i = 0; !done(); i++) { Assert.True(i < 500); await Task.Delay(10); } await Idle(window); await Idle(window); }
            // Everything is inside the window and nothing covers something else.
            void Fits(params UIElement[] wanted)
            {
                window.UpdateLayout();
                var shown = window.UpdateButtons.Children.OfType<FrameworkElement>().Append(window.UpdateText).Where(e => e.IsVisible).ToList();
                foreach (var one in wanted) Assert.True(one.IsVisible);
                Assert.Equal(1, new UIElement[] { window.CheckButton, window.UpdateButton, window.CancelButton }.Count(b => b.IsVisible));
                Rect Box(FrameworkElement e) => e.TransformToAncestor(window.Updates).TransformBounds(new(e.RenderSize));
                foreach (var one in shown)
                {
                    Assert.InRange(Box(one).Right, 1, window.Updates.ActualWidth + 0.5);
                    Assert.InRange(Box(one).Bottom, 1, window.Updates.ActualHeight + 0.5);
                    Assert.DoesNotContain(shown, other => other != one && Rect.Intersect(Box(one), Box(other)) is { IsEmpty: false, Width: > 1, Height: > 1 });
                }
                Assert.InRange(window.UpdateText.ActualWidth, 60, 2000);
            }
            var clock = TimeSpan.Zero;
            window.Clock = () => clock;
            void Click(Button button) { clock += MainWindow.Settles; button.Focus(); button.RaiseEvent(new(ButtonBase.ClickEvent)); }
            void Follow(TextBlock part) { clock += MainWindow.Settles; var link = LinkIn(part); Assert.True(link.IsEnabled); link.Focus(); link.RaiseEvent(new(Hyperlink.ClickEvent)); }

            Click(window.CheckButton);
            await Until(() => model.OffersInstall && model.CanUpdate);
            Fits(window.UpdateButton, window.SkipPart);
            // Never moved to the button that installs and restarts, but to what is said. The next Tab goes there.
            Assert.Same(window.UpdateText, FocusManager.GetFocusedElement(window));
            Assert.True(window.UpdateText.MoveFocus(new(FocusNavigationDirection.Next)));
            Assert.Same(window.UpdateButton, FocusManager.GetFocusedElement(window));
            Assert.Equal("Skip OmniGraft 9.0.0", AutomationProperties.GetName(LinkIn(window.SkipPart)));

            Click(window.UpdateButton);
            await Until(() => model.CanCancelDownload && model.UpdateOffer.EndsWith("40%"));
            Fits(window.CancelButton);
            Assert.False(window.SkipPart.IsVisible);
            Assert.Same(window.CancelButton, FocusManager.GetFocusedElement(window));

            Click(window.CancelButton);
            await Until(() => model.CanUpdate);
            Fits(window.UpdateButton, window.SkipPart);
            Assert.Equal("Download cancelled. OmniGraft 9.0.0 is still available.", window.UpdateText.Text);
            Assert.Same(window.UpdateText, FocusManager.GetFocusedElement(window));

            Follow(window.SkipPart);
            await Until(() => model.HasSkipped);
            Fits(window.CheckButton, window.OfferAgainPart);
            Assert.False(window.SkipPart.IsVisible);
            Assert.Equal("Offer OmniGraft 9.0.0 again", AutomationProperties.GetName(LinkIn(window.OfferAgainPart)));
            Assert.Same(window.CheckButton, FocusManager.GetFocusedElement(window));

            Follow(window.OfferAgainPart);
            await Until(() => model.OffersInstall && model.CanUpdate);
            Assert.False(window.OfferAgainPart.IsVisible);
            Assert.Same(window.UpdateText, FocusManager.GetFocusedElement(window));

            // Whoever went on to something else keeps the keyboard there.
            Click(window.UpdateButton);
            window.Menu.Focus();
            var held = FocusManager.GetFocusedElement(window);
            Assert.NotSame(window.UpdateButton, held);
            await Until(() => model.CanCancelDownload);
            Assert.Same(held, FocusManager.GetFocusedElement(window));
            model.CancelDownload();
            await Until(() => model.CanUpdate);
            Assert.Same(held, FocusManager.GetFocusedElement(window));
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    /// Presses it as a mouse, a key or a screen reader does.
    private static async Task Press(DependencyObject it, string how)
    {
        if (it is TextBlock part) it = LinkIn(part);
        Assert.True(it is ContentElement { IsEnabled: true } or UIElement { IsEnabled: true, IsVisible: true });
        if (how == "reader")
        {
            System.Windows.Automation.Peers.AutomationPeer peer = it is Hyperlink link ? new System.Windows.Automation.Peers.HyperlinkAutomationPeer(link) : new System.Windows.Automation.Peers.ButtonAutomationPeer((Button)it);
            ((System.Windows.Automation.Provider.IInvokeProvider)peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)).Invoke();
        }
        else if (how == "key")
        {
            ((IInputElement)it).Focus();
            var source = PresentationSource.FromVisual(it as Visual ?? (Visual)((Hyperlink)it).Parent)!;
            ((IInputElement)it).RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
        }
        else
        {
            // A mouse gives it the keyboard before it clicks.
            ((IInputElement)it).Focus();
            ((IInputElement)it).RaiseEvent(new RoutedEventArgs(it is Hyperlink ? Hyperlink.ClickEvent : ButtonBase.ClickEvent, it));
        }
        await Dispatcher.Yield(DispatcherPriority.Background);
    }

    [Theory]
    [InlineData("mouse")]
    [InlineData("key")]
    [InlineData("reader")]
    public void A_second_press_never_lands_on_the_button_that_took_the_place(string how) => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { NewVersion = "9.0.0", DownloadEnds = new() };
        var model = new MainModel(backend, () => AppTests.Now) { DownloadsUpdates = false };
        await model.LoadAsync();
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        var clock = TimeSpan.FromDays(1);
        window.Clock = () => clock;
        window.Show();
        window.Activate();
        async Task Until(Func<bool> done) { for (var i = 0; !done(); i++) { Assert.True(i < 500); await Task.Delay(10); } await Idle(window); }
        // The first press works, the second right after it doesn't, and a later one does what stands there by then.
        async Task Twice(DependencyObject first, Func<bool> changed, DependencyObject second)
        {
            clock += MainWindow.Settles;
            await Press(first, how);
            await Until(changed);
            clock += MainWindow.Settles - TimeSpan.FromMilliseconds(1);
            var (checks, downloads) = (backend.UpdateChecks, backend.Downloads);
            await Press(second, how);
            await Idle(window);
            Assert.True(changed());
            Assert.Equal((checks, downloads, false), (backend.UpdateChecks, backend.Downloads, backend.Installing));
            // Nor does the keyboard stay on what was pressed by mistake, where the next Enter would do it.
            if (how != "reader") Assert.Same(window.UpdateText, FocusManager.GetFocusedElement(window));
        }
        bool Offered() => model is { OffersInstall: true, CanUpdate: true };
        bool Loading() => model.CanCancelDownload && model.UpdateOffer.EndsWith("40%");
        bool Skipped() => model is { HasSkipped: true, CanUpdate: true };

        await Twice(window.CheckButton, Offered, window.UpdateButton);
        await Twice(window.UpdateButton, Loading, window.CancelButton);
        await Twice(window.CancelButton, Offered, window.UpdateButton);
        await Twice(window.SkipPart, Skipped, window.OfferAgainPart);
        await Twice(window.OfferAgainPart, Offered, window.SkipPart);
        // The button for the check has the place of the one that installs, too.
        await Twice(window.SkipPart, Skipped, window.CheckButton);
        await Twice(window.OfferAgainPart, Offered, window.UpdateButton);

        // It came to its end just before "Cancel download" was pressed.
        model.DownloadsUpdates = true;
        clock += MainWindow.Settles;
        var check = model.CheckForUpdateAsync(asked: true);
        await Until(() => model.CanCancelDownload);
        backend.DownloadEnds.SetResult();
        await check;
        await Until(() => model is { UpdateIsReady: true, CanUpdate: true });
        await Press(window.UpdateButton, how);
        await Idle(window);
        Assert.False(backend.Installing);
        // A check by itself that changes nothing doesn't get in the way of a press.
        clock += MainWindow.Settles;
        await model.CheckForUpdateAsync(asked: true);
        await Press(window.UpdateButton, how);
        await Until(() => backend.Installing);
        window.Close();
    });

    [Fact]
    public void The_keyboard_stays_when_a_download_begins_and_ends_by_itself() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { NewVersion = "9.0.0", DownloadEnds = new() };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        window.Show();
        window.Activate();
        async Task Until(Func<bool> done) { for (var i = 0; !done(); i++) { Assert.True(i < 500); await Task.Delay(10); } await Idle(window); await Idle(window); }
        window.CheckButton.Focus();
        var check = model.CheckForUpdateAsync();
        await Until(() => model.CanCancelDownload);
        Assert.Same(window.CancelButton, FocusManager.GetFocusedElement(window));
        backend.DownloadEnds.SetResult();
        await check;
        await Until(() => model.CanUpdate);
        Assert.Same(window.UpdateText, FocusManager.GetFocusedElement(window));
        // Whoever stands on a button that is only off for a moment keeps it.
        window.UpdateButton.Focus();
        await model.CheckForUpdateAsync(asked: true);
        await Until(() => model.CanUpdate);
        Assert.Same(window.UpdateButton, FocusManager.GetFocusedElement(window));
        window.Close();
    });

    [Fact]
    public void A_held_key_presses_only_one_of_the_buttons_for_updates() => OnWindowThread(async () =>
    {
        var model = new MainModel(new FakeBackend(), () => AppTests.Now);
        await model.LoadAsync();
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        window.Show();
        bool Handled(bool repeats)
        {
            var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            if (repeats) typeof(KeyEventArgs).GetMethod("SetRepeat", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(e, [true]);
            window.CheckButton.RaiseEvent(e);
            return e.Handled;
        }
        Assert.Equal((false, true), (Handled(false), Handled(true)));
        window.Close();
    });

    [Fact]
    public void How_often_to_look_for_updates_is_chosen_in_Settings() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        backend.LoadSettings().CheckForUpdates = false;
        var (window, page, model) = await SettingsOf(backend, p => p.WindowsAndUpdates);
        Assert.Equal("Only when I ask", ((ComboBoxItem)page.UpdateChoice.SelectedItem).Content);
        Assert.Equal([.. OmniGraft.App.Settings.UpdateChoices, OmniGraft.App.Settings.OnlyWhenAsked], page.UpdateChoice.Items.Cast<ComboBoxItem>().Select(i => (int)i.Tag));
        foreach (var choice in page.UpdateChoice.Items.Cast<ComboBoxItem>())
        {
            page.UpdateChoice.SelectedItem = choice;
            await Idle(window);
            // The box cuts its text without a sign of it, so the whole text is measured; the arrow takes the last 38.
            var shown = Inside<TextBlock>(page.UpdateChoice).Single(t => t.Text == (string)choice.Content);
            var whole = new TextBlock { Text = shown.Text, FontFamily = shown.FontFamily, FontSize = shown.FontSize, FontWeight = shown.FontWeight };
            whole.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            Assert.InRange(shown.TranslatePoint(new(whole.DesiredSize.Width, 0), page.UpdateChoice).X, 1, page.UpdateChoice.ActualWidth - 38);
        }
        page.UpdateChoice.SelectedIndex = 2;
        Assert.Equal((true, 7), (backend.LoadSettings().CheckForUpdates, backend.LoadSettings().UpdatesEvery));
        model.ChecksForUpdates = false;
        await Idle(window);
        Assert.Equal(3, page.UpdateChoice.SelectedIndex);
        foreach (var typed in new[] { "automatic updates", "weekly" }) Assert.Contains("Check for updates", page.Find(typed).Select(f => f.Setting.Name));
        window.Close();
    });
}
