using System.Windows;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// In the same class as the other windows, as they all set the text size.
public sealed partial class TokensWindowTests
{
    [Fact]
    public void Speed_and_savings_shows_what_is_chosen_on_the_page_and_opens_settings_for_the_right_account() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        // A dear model in one account, with its helpers and tools, and one whose records say nothing.
        backend.Tokens["work"] = [.. Enumerable.Range(0, 30).Select(i => new TokenUse(AppTests.Now.AddMinutes(-i), "claude-opus-5-6", @"C:\work\shop", "a", 10, 0, 0, 0, 10_000)
            { Details = new(i < 10 ? "Explore" : "", "main", i % 2 == 0 ? "Bash\nRead" : "", 50_000), Pull = "shop#7" })];
        backend.Tokens["default"] = [new(AppTests.Now.AddMinutes(-5), "claude-haiku-5-5", @"C:\work\shop", "b", 10, 0, 0, 0, 100)];
        var model = (await ModelOf(backend)).Tokens();
        await model.CountAsync();
        Account? opened = null;
        var dialog = Off(new SavingsDialog(null, model, (_, its) => opened = its));
        await Soon(dialog, () => dialog.ModelList.Items.Count == 2);
        Assert.Equal(Visibility.Visible, dialog.Found.Visibility);
        var first = (PartLine)dialog.ModelList.Items[0];
        Assert.Equal(100, first.Share);
        Assert.Contains("30 replies", first.Detail);
        Assert.Contains("50 seconds a reply, 200 tokens a second", first.Detail);
        Assert.Contains("speed not recorded", ((PartLine)dialog.ModelList.Items[1]).Detail);
        IReadOnlyList<string> Names(int index) { dialog.PartChoice.SelectedIndex = index; return [.. dialog.PartList.Items.Cast<PartLine>().Select(l => l.Name)]; }
        Assert.Equal(["The conversation itself", "Explore", "Not recorded"], Names(0));
        Assert.Equal(["main in shop", "Not recorded"], Names(1));
        Assert.Equal(["shop#7", "No pull request"], Names(2));
        Assert.Contains("Answers without a tool", Names(3));
        Assert.NotEqual("", dialog.PartNote.Text);
        var tip = dialog.TipList.Items.Cast<TipLine>().First(t => t.Title == "The model for simple work");
        Assert.Equal("work", tip.Most.Name);
        Assert.Null(opened);
        dialog.Close();
    });

    [Fact]
    public void Own_figures_ask_before_a_command_runs_and_say_what_they_are() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        backend.Tokens["work"] = [new(AppTests.Now.AddHours(-1), "claude-opus-5-6", "", "a", 0, 0, 0, 0, 250_000)];
        var model = await ModelOf(backend);
        var row = model.AllRows.First(r => r.Name == "work");
        // As with an app that tells none.
        row.Limits = [];
        var dialog = Off(new OwnFiguresDialog(null, model, row));
        await Soon(dialog, () => dialog.SaveButton.IsEnabled);
        var asked = new List<string>();
        dialog.Confirm = text => { asked.Add(text); return false; };
        dialog.CommandBox.Text = "credits.exe --short";
        await dialog.SaveAsync();
        Assert.Contains("credits.exe --short", Assert.Single(asked));
        Assert.Empty(backend.OwnList);
        Assert.Empty(backend.OwnRuns);

        dialog.TokensBox.Text = "many";
        await dialog.SaveAsync();
        Assert.Contains("isn’t a number of tokens", dialog.ProblemText.Text);
        Assert.Empty(backend.OwnList);

        dialog.Confirm = _ => true;
        dialog.TokensBox.Text = "1000000";
        await dialog.SaveAsync();
        Assert.Equal(["credits.exe --short"], backend.OwnRuns);
        Assert.Equal(1_000_000, Assert.Single(backend.OwnList).Guess!.Tokens);
        Assert.StartsWith("Guess: about 75% left of 1 M tokens in 7 days.", row.OwnFigures);
        Assert.Contains("Credits: 42 %, from your own command", row.OwnFigures);
        // No other place shows it as if the app had said it.
        Assert.False(row.HasLimits);

        // One that came from elsewhere waits.
        backend.Allows = false;
        await model.ReadOwnFiguresAsync();
        Assert.Single(backend.OwnRuns);
        Assert.Contains("until you allow it", row.OwnFigures);
        (dialog.TokensBox.Text, dialog.CommandBox.Text) = ("", "");
        await dialog.SaveAsync();
        Assert.Empty(backend.OwnList);
        Assert.Equal("", row.OwnFigures);
        dialog.Close();
    });

    [Fact]
    public void The_folder_for_monitoring_systems_is_saved_and_what_is_wrong_is_said() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var model = await ModelOf(backend);
        var dialog = Off(new MetricsDialog(null, model));
        await Soon(dialog, () => dialog.SaveButton.IsEnabled);
        Assert.Equal("No file is written.", dialog.StateText.Text);
        dialog.FolderBox.Text = "\"C:\\Metrics\"";
        await dialog.SaveAsync();
        Assert.Equal((@"C:\Metrics", "Saved. The file is written."), (backend.MetricsFolder, dialog.StateText.Text));
        backend.MetricsProblem = new GraftException("Not there.");
        await dialog.SaveAsync();
        Assert.Equal("Not there.", dialog.ProblemText.Text);
        await model.ShareUsageAsync();
        Assert.Equal(1, backend.MetricsWritten);
        dialog.Close();
    });
}
