using System.Windows;
using System.Windows.Controls;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    [Fact]
    public void Updates_of_Claude_are_stopped_only_after_a_question_that_warns() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Claude = new(new(19, 1, 2, 0)) };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var page = new SettingsPage(model);
        var (button, text) = ((Button)page.FindName("ClaudeStopButton"), (TextBlock)page.FindName("ClaudeStopText"));
        var (asked, agrees) = (new List<string>(), false);
        page.ConfirmClaudeStop = q => { asked.Add(q); return agrees; };
        await page.LookAtClaudeStopAsync();
        Assert.Equal(("Stop its updates…", true, Visibility.Collapsed), (button.Content, button.IsEnabled, text.Visibility));
        await page.ChangeClaudeStopAsync();
        Assert.Contains("Security fixes", Assert.Single(asked));
        Assert.Contains("disableAutoUpdates = 1", asked[0]);
        Assert.Contains("administrator", asked[0]);
        Assert.Equal(ClaudeStopState.Updates, backend.Stops);

        (agrees, backend.Administrator) = (true, () => false);
        await page.ChangeClaudeStopAsync();
        Assert.Equal(("Nothing was changed, as Windows didn’t get its yes.", true), (text.Text, button.IsEnabled));
        backend.Administrator = () => true;
        await page.ChangeClaudeStopAsync();
        Assert.StartsWith("Done. A Claude that is open now follows it once you have closed and opened it again. Claude is told not to update by itself.", text.Text);
        Assert.Equal("Let it update again…", button.Content);
        var claude = model.Groups.Single(g => g.Provider == Provider.Claude);
        Assert.EndsWith("Its own updates are turned off here.", claude.Version);
        Assert.StartsWith("Security fixes wait too.", claude.VersionTip);
        await page.ChangeClaudeStopAsync();
        Assert.Equal(("Done. Claude may update itself again.", ClaudeStopState.Updates), (text.Text, backend.Stops));
        Assert.StartsWith("Claude looks for new versions by itself", claude.VersionTip);

        // With its own updates on, Claude waits for nobody, so the switch asks for the stop first.
        var (quiet, says) = ((CheckBox)page.FindName("ClaudeQuietSwitch"), (TextBlock)page.FindName("ClaudeQuietText"));
        Assert.Equal((true, (bool?)false), (quiet.IsEnabled, quiet.IsChecked));
        backend.Administrator = () => false;
        await page.ChangeClaudeQuietAsync(true);
        Assert.Contains("OmniGraft updates it instead", asked[^1]);
        Assert.Equal((false, "Nothing was changed, as Windows didn’t get its yes."), (model.UpdateClaudeQuietly, says.Text));
        backend.Administrator = () => true;
        await page.ChangeClaudeQuietAsync(true);
        Assert.Equal((true, (bool?)true, ClaudeStopState.Stopped), (model.UpdateClaudeQuietly, quiet.IsChecked, backend.Stops));
        Assert.Contains("closed and opened it again", says.Text);
        Assert.EndsWith("OmniGraft does it instead.", text.Text);
        await page.ChangeClaudeStopAsync();
        Assert.Equal((false, (bool?)false, ClaudeStopState.Updates), (model.UpdateClaudeQuietly, quiet.IsChecked, backend.Stops));
        backend.CanUpdateClaudeQuietly = false;
        await page.LookAtClaudeStopAsync();
        Assert.Equal((false, true), (quiet.IsEnabled, says.Text.Length > 0));

        backend.Administrator = () => throw new GraftException("Windows didn’t take it.");
        await page.ChangeClaudeStopAsync();
        Assert.Equal("Windows didn’t take it.", text.Text);
        foreach (var state in new ClaudeStopState?[] { ClaudeStopState.Managed, null })
        {
            backend.Stops = state;
            await page.LookAtClaudeStopAsync();
            Assert.Equal((false, true), (button.IsEnabled, text.Text.Length > 0));
        }
    });
}
