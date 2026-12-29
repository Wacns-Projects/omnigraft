using System.Windows;
using System.Windows.Controls;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// Kimi's own web page, from the menu and the details of an account.
public sealed partial class TokensWindowTests
{
    [Fact]
    public void A_web_page_of_Kimi_is_offered_only_for_an_account_that_was_added() => OnWindowThread(async () =>
    {
        var (_, model) = await KimiAndGrok();
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        string[] Of(AccountRow row) => [.. window.Accounts.Actions.Where(a => a.Fits(row)).Select(a => a.Label(row).Replace("_", ""))];
        var row = RowOf(model, Provider.Kimi, "moon");
        Assert.Contains("Open web page of Kimi Code", Of(row));
        Assert.Contains("Open terminal in another folder…", Of(row));
        Assert.DoesNotContain("Stop web page…", Of(row));
        foreach (var other in model.AllRows.Where(r => r != row)) Assert.DoesNotContain(Of(other), a => a.Contains("web page of Kimi"));
        await model.OpenPageAsync(row);
        Assert.Contains("Open web page again", Of(row));
        Assert.Contains("Stop web page…", Of(row));
        // It would only be refused.
        Assert.DoesNotContain("Open terminal in another folder…", Of(row));
        // Each has a key of its own in the menu.
        var keys = window.Accounts.Actions.Where(a => a.Fits(row)).Select(a => a.Label(row)).Where(l => l.Contains('_')).Select(l => char.ToLowerInvariant(l[l.IndexOf('_') + 1])).ToList();
        Assert.Equal(keys.Distinct(), keys);
        window.Close();
    });

    [Fact]
    public async Task While_a_web_page_is_on_its_account_says_so_and_OmniGraft_does_not_restart_by_itself()
    {
        var (backend, model) = await KimiAndGrok();
        var row = RowOf(model, Provider.Kimi, "moon");
        await Comes(() => !model.IsAtWork);
        Assert.Equal(("", ""), (row.State, row.PageNote));
        bool wasAtWork = false;
        backend.AtKimiPage = () => wasAtWork = model.IsAtWork;
        await model.OpenPageAsync(row);
        backend.AtKimiPage = null;
        Assert.True(wasAtWork);
        Assert.True(model.IsAtWork);
        Assert.Equal("Web page on", row.State);
        Assert.Contains("Web page on", row.Spoken);
        Assert.Contains("OmniGraft ends", row.PageNote);
        Assert.Contains("signed out", row.PageNote);
        await model.StopPageAsync(row);
        Assert.False(model.IsAtWork);
        Assert.Equal("", row.PageNote);
    }

    [Fact]
    public async Task What_keeps_a_web_page_from_starting_stands_beside_the_account()
    {
        var (backend, model) = await KimiAndGrok();
        var row = RowOf(model, Provider.Kimi, "moon");
        backend.KimiPageProblem = new GraftException("Kimi Code runs as this account.");
        await model.OpenPageAsync(row);
        Assert.Equal("Kimi Code runs as this account.", row.Opened);
        Assert.False(row.PageIsOn);
        // The first reading of the limits may still run.
        await Comes(() => !model.IsAtWork);
    }

    [Fact]
    public async Task A_web_page_that_ends_by_itself_is_told_beside_the_account()
    {
        var (backend, model) = await KimiAndGrok();
        var row = RowOf(model, Provider.Kimi, "moon");
        await model.OpenPageAsync(row);
        backend.KimiEnds("moon");
        await Comes(() => !row.PageIsOn);
        Assert.Equal("Kimi ended its web page by itself.", row.Opened);
        Assert.False(model.IsAtWork);
    }

    [Fact]
    public async Task Quitting_with_a_web_page_on_asks_and_then_stops_it()
    {
        var (backend, model) = await KimiAndGrok();
        var (asked, agrees) = (new List<string>(), false);
        model.AgreesTo = text => { asked.Add(text); return agrees; };
        Assert.True(model.MayEndPages("Quit OmniGraft?"));
        await model.QuitWhenDoneAsync();
        // Also without one that is seen here, as one can just have been started.
        Assert.Equal((0, 1), (asked.Count, backend.AllPagesStopped));
        await model.OpenPageAsync(RowOf(model, Provider.Kimi, "moon"));
        Assert.False(model.MayEndPages("Quit OmniGraft?"));
        Assert.StartsWith("Quit OmniGraft?\n\nKimi’s web page of “moon” is on and ends with OmniGraft.", Assert.Single(asked));
        agrees = true;
        Assert.True(model.MayEndPages("Quit OmniGraft?"));
        await model.QuitWhenDoneAsync();
        Assert.Equal(2, backend.AllPagesStopped);
        // It didn't end by itself.
        backend.KimiEnds("moon");
        await Task.Delay(50);
        Assert.DoesNotContain("by itself", RowOf(model, Provider.Kimi, "moon").Opened);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_web_page_of_an_account_that_left_the_list_is_stopped(bool whileItStarts)
    {
        var (backend, model) = await KimiAndGrok();
        var row = RowOf(model, Provider.Kimi, "moon");
        if (whileItStarts)
        {
            using var goesOn = new ManualResetEventSlim();
            backend.AtKimiPage = () => goesOn.Wait(10_000);
            var opens = model.OpenPageAsync(row);
            backend.NewerOnes.Remove((Provider.Kimi, "moon"));
            await model.LoadAsync();
            Assert.DoesNotContain(row, model.AllRows);
            backend.AtKimiPage = null;
            goesOn.Set();
            await opens;
        }
        else
        {
            await model.OpenPageAsync(row);
            backend.NewerOnes.Remove((Provider.Kimi, "moon"));
            await model.LoadAsync();
        }
        await Comes(() => backend.KimiPages.Count == 0);
        Assert.False(model.IsAtWork);
    }

    [Fact]
    public async Task The_question_before_an_update_comes_when_it_would_restart_and_not_before()
    {
        var backend = new FakeBackend { KimiGrok = true, NewerOnes = { (Provider.Kimi, "moon") }, NewVersion = "9.0.0", DownloadEnds = new() };
        backend.LoadSettings().DownloadUpdates = false;
        var model = await GuideOf(backend);
        var (asked, agrees, ends, stopped) = (0, false, 0, 0);
        model.AgreesTo = text => { asked++; Assert.StartsWith("Restart OmniGraft for the update?", text); return agrees; };
        model.ReadyToUpdate += () => ends++;
        model.UpdateStopped += () => stopped++;
        await model.CheckForUpdateAsync();
        // The page is opened while the download still goes on.
        var installs = model.UpdateAsync();
        await Comes(() => backend.Downloads == 1);
        await model.OpenPageAsync(RowOf(model, Provider.Kimi, "moon"));
        Assert.Equal(0, asked);
        backend.DownloadEnds.SetResult();
        await installs;
        Assert.Equal((1, 0, 1, false), (asked, ends, stopped, backend.Installing));
        // It is here and stays on offer.
        Assert.True(model.UpdateIsReady && model.CanUpdate && model.OffersInstall);
        Assert.Equal("OmniGraft 9.0.0 is ready. Restart to install it.", model.UpdateOffer);
        agrees = true;
        await model.UpdateAsync();
        Assert.Equal((2, 1), (asked, ends));
    }

    [Fact]
    public void Quitting_from_the_window_asks_only_once() => OnWindowThread(async () =>
    {
        var (_, model) = await KimiAndGrok();
        var (quits, asked) = (0, 0);
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, Quit = () => quits++, Confirm = _ => { asked++; return false; } };
        window.Show();
        Fits(window, model, "quit omnigraft")[0].Go();
        Assert.Equal((0, 1), (quits, asked));
        // What quits has a question of its own then.
        await model.OpenPageAsync(RowOf(model, Provider.Kimi, "moon"));
        Fits(window, model, "quit omnigraft")[0].Go();
        Assert.Equal((1, 1), (quits, asked));
        window.Close();
    });

    [Fact]
    public async Task A_reset_that_restarts_OmniGraft_waits_for_the_web_page()
    {
        var (_, model) = await KimiAndGrok();
        var restarts = 0;
        model.Backup.Restart += () => restarts++;
        await model.OpenPageAsync(RowOf(model, Provider.Kimi, "moon"));
        await model.Backup.ResetAsync();
        Assert.Contains("Stop that page first", model.Backup.ResetState);
        Assert.Equal(0, restarts);
    }

    [Fact]
    public void The_details_of_an_account_have_the_note_of_its_web_page() => OnWindowThread(async () =>
    {
        var (_, model) = await KimiAndGrok();
        var window = new MainWindow(model) { Left = -20_000, Top = 0, Width = 1200, Height = 900, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        window.Show();
        var row = RowOf(model, Provider.Kimi, "moon");
        window.Accounts.Choose(row);
        window.UpdateLayout();
        bool Shows(string text) => AccountsPage.Parts(window.Accounts.Pane).OfType<TextBlock>().Any(t => t.IsVisible && t.Text == text);
        Assert.DoesNotContain(AccountsPage.Parts(window.Accounts.Pane).OfType<TextBlock>(), t => t.IsVisible && t.Text.StartsWith("Kimi’s web page is on"));
        await model.OpenPageAsync(row);
        window.UpdateLayout();
        Assert.True(Shows(row.PageNote));
        Assert.True(Shows("Kimi’s web page opens in your browser."));
        window.Close();
    });
}
