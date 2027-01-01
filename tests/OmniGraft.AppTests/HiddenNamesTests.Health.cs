using System.Windows.Automation;
using System.Windows.Controls;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

/// The findings of the health check while names are hidden.
public sealed partial class HiddenNamesTests
{
    [Fact]
    public void A_step_that_fails_says_beside_it_what_to_do_instead_and_hides_names() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var account = backend.Accounts().First(a => a.Name == "work");
        backend.CheckingHealth = (_, _) => Task.FromResult(new HealthResult([SavedKey with { Accounts = [account], File = @"C:\made up\settings.json" }], 8, 8));
        var (window, page, model) = await SettingsOf(backend, p => p.Help);
        HiddenNames.Follow(model);
        var health = page.HelpPart.HealthPart;
        await model.Health.CheckOrStopAsync();
        await Settle(window);
        Assert.Contains(Inside<TextBlock>(health.WorthCard), t => t.Text.Contains("work"));
        // The same finding of another account has the same button.
        Assert.Contains("work", AutomationProperties.GetName(Inside<Button>(health.WorthCard).Single(b => b.IsVisible && !TokensWindowTests.IsAsk(b))));
        backend.ShowProblem = new GraftException("The folder work is locked.");
        Press(Inside<Button>(health.WorthCard).Single(b => b.IsVisible && !TokensWindowTests.IsAsk(b)));
        await Wait(() => model.Health.WorthKnowing[0].Answer.Length > 0);
        Assert.EndsWith("Search.", model.Health.WorthKnowing[0].Answer);
        model.HideNames = true;
        await Settle(window);
        Assert.DoesNotContain(Inside<TextBlock>(health), t => t.IsVisible && t.Text.Contains("work"));
        Assert.DoesNotContain("work", AutomationProperties.GetName(Inside<Button>(health.WorthCard).Single(b => b.IsVisible && !TokensWindowTests.IsAsk(b))));
        model.HideNames = false;
        HiddenNames.Follow(null);
        window.Close();
    });
}
