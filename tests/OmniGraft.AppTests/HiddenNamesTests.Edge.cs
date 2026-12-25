using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OmniGraft.App;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

/// The rings at the edge of the screen, and that hidden names stay within these tests.
public sealed partial class HiddenNamesTests
{
    [Fact]
    public void Edge_panel_follows_the_rules_for_hidden_names() => OnWindowThread(async () =>
    {
        var model = await AtEdge();
        HiddenNames.Follow(model);
        await WithEdge(model, async window =>
        {
            window.ShowDetails(window.CellAt(1)!);
            await Settle(window);
            string Words() => string.Join('|', Inside<TextBlock>(Part<Border>(window, "Card")).Select(t => t.Text).Concat(Inside<Button>(window).Select(AutomationProperties.GetName)).Concat(Inside<AccountMark>(window).Select(m => m.Sign)));
            Assert.Contains("work", Words());
            model.HideNames = true;
            await Settle(window);
            Assert.DoesNotContain("work", Words());
            Assert.DoesNotContain("studio", Words());
            Assert.Contains("Claude 1", Words());
            Assert.True(DetailsOf(window).IsOpen);
        });
    });

    [Fact]
    public void Edge_panel_keeps_names_out_of_errors_and_shared_accounts_also_while_its_details_are_open() => OnWindowThread(async () =>
    {
        var model = await AtEdge();
        HiddenNames.Follow(model);
        var failed = RowOf(model, "ChatGPT work");
        failed.Problem = failed.UsageNote = @"C:\x\profiles\codex\work\auth.json can’t be read.";
        failed.UsageFailed = true;
        model.ShowUsage();
        await WithEdge(model, async window =>
        {
            string Words() => string.Join('|', Inside<TextBlock>(Part<Border>(window, "Card")).Select(t => t.Text));
            var its = window.Lines.Single(l => l.Ring.Name == "ChatGPT work");
            window.ShowDetails(window.CellAt(window.Lines.ToList().IndexOf(its))!);
            await Settle(window);
            Assert.Contains(@"\work\", Words());
            Assert.Contains(@"\work\", its.ToString());
            model.HideNames = true;
            await Settle(window);
            Assert.True(DetailsOf(window).IsOpen);
            Assert.DoesNotContain("work", Words());
            Assert.DoesNotContain("work", its.ToString());
            model.HideNames = false;
            await Settle(window);
            Assert.Contains(@"\work\", Words());

            // “Also used by” names the other entry.
            var shared = window.Lines.Single(l => l.Ring.Shared.Contains("laptop"));
            window.ShowDetails(window.CellAt(window.Lines.ToList().IndexOf(shared))!);
            await Settle(window);
            Assert.Contains("laptop", Words());
            model.HideNames = true;
            await Settle(window);
            Assert.True(DetailsOf(window).IsOpen);
            Assert.DoesNotContain("laptop", Words());
            Assert.DoesNotContain("laptop", shared.ToString());
            Assert.Contains("Also used by “ChatGPT ", Words());
        });
    });

    /// Beside other tests, those would suddenly see “Claude 2” instead of a name, or an answer that isn't theirs.
    [Fact]
    public void Only_tests_that_run_alone_change_whose_names_are_hidden()
    {
        var folder = Path.Combine(AppTests.AppSource(), "..", "..", "tests", "OmniGraft.AppTests");
        var alone = new[] { nameof(HiddenNamesTests), nameof(KeysTests) };
        var found = Directory.GetFiles(folder, "*.cs").Where(f => ChangesNames().IsMatch(File.ReadAllText(f))).Select(f => Path.GetFileName(f)).ToList();
        Assert.Contains("HiddenNamesTests.cs", found);
        Assert.DoesNotContain(found, f => !alone.Contains(f.Split('.')[0]));
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\bHiddenNames\.Follow\b|\b(HiddenNames\.Confirm|QuestionBox\.Show|KeyTip\.Everywhere)\s*=[^=>]")]
    private static partial System.Text.RegularExpressions.Regex ChangesNames();
}
