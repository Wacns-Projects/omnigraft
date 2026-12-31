using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    [Fact]
    public void A_browser_of_its_own_is_explained_first_and_a_problem_is_said_beside_the_button() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { NoBrowser = "Neither was found." };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var row = model.Rows.First(r => r.Name == "work");
        Assert.True(row.OpensApart);
        var site = OwnBrowser.Site(row.Account.Provider).Name;
        Assert.Equal($"O_pen {site} as this account", row.BrowserAction);
        var dialog = new BrowserDialog(null, model, row) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        dialog.Show();
        Assert.Contains("live web sign-in", ((TextBlock)dialog.FindName("Caution")).Text);
        var (accept, problem) = ((Button)dialog.FindName("Accept"), (TextBlock)dialog.FindName("Problem"));
        // The focus starts on the button, so a screen reader says it there.
        Assert.Contains("live web sign-in", AutomationProperties.GetHelpText(accept));
        accept.RaiseEvent(new(ButtonBase.ClickEvent));
        for (var i = 0; !problem.IsVisible; i++) { Assert.True(i < 1000); await Task.Delay(5); }
        Assert.Equal(("Neither was found.", true, ""), (problem.Text, accept.IsEnabled, row.Asked));
        backend.NoBrowser = null;
        accept.RaiseEvent(new(ButtonBase.ClickEvent));
        for (var i = 0; dialog.IsVisible; i++) { Assert.True(i < 1000); await Task.Delay(5); }
        Assert.Equal($"Opened {site} in Microsoft Edge.", row.ReadNote);
        Assert.True(model.HasBrowser(row));
    });

    [Fact]
    public void What_an_account_has_online_is_in_a_window_of_its_own() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var row = model.Rows.First(r => r.Name == "work");
        List<string?> outside = [];
        var window = new OnlineWindow(model, row, outside.Add) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        window.Show();
        var buttons = ((Panel)window.FindName("Pages")).Children.OfType<ToggleButton>().ToList();
        Assert.Equal(["Chats", "Projects", "Artifacts", "Usage and limits"], buttons.Select(b => (string)b.Content));
        var problem = (TextBlock)window.FindName("Problem");
        for (var i = 0; !problem.IsVisible; i++) { Assert.True(i < 1000); await Task.Delay(5); }
        Assert.Equal(("No page in a test.", "work"), (problem.Text, Assert.Single(backend.OnlineFolders)));
        buttons[1].RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.Equal([false, true, false, false], buttons.Select(b => b.IsChecked));
        ((Button)window.FindName("OutButton")).RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.Equal(["projects"], outside);
        // Its folder can't go while the page uses it.
        OnlineWindow.CloseOf(row.Account);
        Assert.False(window.IsVisible);
        model.Settings.Offline = true;
        window = new OnlineWindow(model, row, outside.Add) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        window.Show();
        await window.Started;
        Assert.Contains("stay offline", ((TextBlock)window.FindName("Problem")).Text);
        Assert.Single(backend.OnlineFolders);
        window.Close();
    });

    /// On a PC of GitHub only: the real site in the real window, signed in as nobody.
    [Fact]
    public void The_real_site_comes_up() => OnWindowThread(async () =>
    {
        if (Environment.GetEnvironmentVariable("OMNIGRAFT_TRIAL") != "online") return;
        var store = new AccountStore(Environment.GetEnvironmentVariable("OMNIGRAFT_HOME")!);
        var model = new MainModel(new LiveBackend());
        await model.LoadAsync();
        foreach (var account in new[] { store.Add(Provider.Claude, "trial"), Account.Default(Provider.Claude) })
        {
            var folder = OnlinePages.FolderOf(store, account);
            var window = new OnlineWindow(model, new AccountRow(account, true), _ => { });
            List<string> came = [];
            window.Came += (at, isFine) => came.Add($"{at.Host}{at.AbsolutePath} {isFine}");
            window.Show();
            await window.Started;
            for (var i = 0; came.Count == 0 && i < 200; i++) await Task.Delay(100);
            await Task.Delay(8000);
            Console.WriteLine($"TRIAL online {account.IsDefault}: {string.Join(", ", came)}; at {((TextBlock)window.FindName("Place")).Text}; problem '{((TextBlock)window.FindName("Problem")).Text}'; hint '{((TextBlock)window.FindName("Hint")).Text}'");
            window.Close();
            var tries = 0;
            for (; Directory.Exists(folder) && tries < 100; tries++) { try { Directory.Delete(folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(100); } }
            Console.WriteLine($"TRIAL folder gone {!Directory.Exists(folder)} after {tries} tries");
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Removing_names_the_web_sign_in_and_offers_to_delete_it(bool imported) => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var row = model.Rows.First(r => r.Name == "work");
        row.Account = row.Account with { Imported = imported };
        (Visibility Choices, string Delete) Shown()
        {
            var dialog = new RemoveDialog(null, model, row);
            var shown = (((FrameworkElement)dialog.FindName("Choices")).Visibility, ((TextBlock)dialog.FindName("DeleteText")).Text);
            dialog.Close();
            return shown;
        }
        Assert.Equal(imported ? Visibility.Collapsed : Visibility.Visible, Shown().Choices);
        Assert.DoesNotContain("web sign-in", Shown().Delete);
        // Left by a removal that was interrupted.
        backend.LeftBrowsers.Add("work");
        Assert.False(model.HasBrowser(row));
        Assert.Equal(Visibility.Visible, Shown().Choices);
        Assert.StartsWith(imported ? "Put what OmniGraft made for it into the Recycle Bin" : "Put its files into the Recycle Bin", Shown().Delete);
        Assert.Contains("the web sign-in in its own browser", Shown().Delete);
    });

    [Fact]
    public void Removing_keeps_its_buttons_in_reach_with_large_text() => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = 2.25;
        try
        {
            var backend = new FakeBackend { Browsers = { "work" } };
            var model = new MainModel(backend, () => AppTests.Now);
            await model.LoadAsync();
            var row = model.Rows.First(r => r.Name == "work");
            row.Account = row.Account with { Imported = true };
            var dialog = new RemoveDialog(null, model, row) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
            Assert.True(dialog.MaxHeight <= SystemParameters.WorkArea.Height);
            // As small as a screen of 1366 by 768 with a taskbar.
            dialog.MaxHeight = Math.Min(dialog.MaxHeight, 720);
            dialog.Show();
            var problem = (TextBlock)dialog.FindName("Problem");
            (problem.Text, problem.Visibility) = ("Some files of 'work' are in use, so nothing was deleted. Close Claude, its own browser and any command using this account, then try again.", Visibility.Visible);
            await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var accept = (Button)dialog.FindName("Accept");
            var end = accept.TransformToAncestor(dialog).Transform(new Point(0, accept.ActualHeight)).Y;
            Assert.InRange(end, 1, dialog.ActualHeight);
            dialog.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_dialog_that_grows_with_a_problem_stays_on_the_screen(bool removes) => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { NoBrowser = string.Concat(Enumerable.Repeat("Neither was found. ", 20)) };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var row = model.Rows.First(r => r.Name == "work");
        Window dialog = removes ? new RemoveDialog(null, model, row) : new BrowserDialog(null, model, row);
        (dialog.Left, dialog.Top, dialog.WindowStartupLocation, dialog.ShowActivated) = (-20_000, 0, WindowStartupLocation.Manual, false);
        dialog.Show();
        var source = (System.Windows.Interop.HwndSource)PresentationSource.FromVisual(dialog);
        var bottom = source.CompositionTarget.TransformFromDevice.Transform(new Point(0, System.Windows.Forms.Screen.FromHandle(source.Handle).WorkingArea.Bottom)).Y;
        dialog.Top = bottom - dialog.ActualHeight;
        var height = dialog.ActualHeight;
        var problem = (TextBlock)dialog.FindName("Problem");
        (problem.Text, problem.Visibility) = (backend.NoBrowser, Visibility.Visible);
        await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.True(dialog.ActualHeight > height);
        Assert.InRange(dialog.Top + dialog.ActualHeight, 1, bottom + 1);
        dialog.Close();
    });

    [Fact]
    public void Opening_the_browser_does_not_hide_why_there_are_no_limits() => OnWindowThread(async () =>
    {
        var clock = new Clock();
        var model = new MainModel(new FakeBackend(), () => clock.Now);
        await model.LoadAsync();
        var row = model.Rows.First(r => r.Name == "work");
        row.UsageNote = "The limits couldn’t be read.";
        Assert.Null(await model.OpenBrowserAsync(row));
        Assert.StartsWith("Opened claude.ai", row.ReadNote);
        var window = new LimitWindow(null, model, row) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        window.Show();
        Assert.Equal("The limits couldn’t be read.", ((TextBlock)window.FindName("Status")).Text);
        window.Close();
        // It goes away by itself, and at once when the limits are read again.
        clock.Now = clock.Now.AddMinutes(2);
        model.ShowUsage();
        Assert.DoesNotContain("Opened", row.ReadNote);
        await model.RefreshOneAsync(row);
        Assert.Null(await model.OpenBrowserAsync(row));
        Assert.StartsWith("Opened", row.ReadNote);
        clock.Now = clock.Now.AddMinutes(2);
        await model.RefreshOneAsync(row);
        Assert.StartsWith("Updated", row.ReadNote);
    });
}
