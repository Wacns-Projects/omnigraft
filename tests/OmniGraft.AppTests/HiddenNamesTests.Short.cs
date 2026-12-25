using System.Windows;
using System.Windows.Controls;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

/// Short commands and project folders. The word can have the name in it, or say it in another way.
public sealed partial class HiddenNamesTests
{
    private const string Word = "claude-stripes";

    private static async Task<ShortDialog> ShortOf(Window owner, MainModel model, AccountRow row)
    {
        var dialog = Placed(new ShortDialog(owner, model, row));
        await Until(dialog, () => dialog.Parts.IsEnabled);
        return dialog;
    }

    [Fact]
    public void A_short_command_is_covered_only_with_something_to_lose() => OnWindowThread(async () =>
    {
        var backend = Planted();
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        var row = model.Rows.First(r => r.RealName == Name);
        void Hide() => window.Dispatcher.Invoke(() => model.HideNames = true);

        // The word that is offered was typed by nobody, and one that is saved isn't lost.
        foreach (var word in new[] { "", Word })
        {
            if (word.Length > 0) backend.Shorts[Name] = word;
            var untouched = await ShortOf(window, model, row);
            Assert.NotEmpty(untouched.WordBox.Text);
            Hide();
            Assert.False(untouched.IsVisible);
            model.HideNames = false;
        }

        var dialog = await ShortOf(window, model, row);
        var title = dialog.Title;
        dialog.WordBox.Text = "claude-old-client";
        Hide();
        await Settle(dialog);
        Assert.True(Covered.Is(dialog));
        AssertHidden(dialog, "covered");
        model.HideNames = false;
        Assert.Equal((false, title, "claude-old-client"), (Covered.Is(dialog), dialog.Title, dialog.WordBox.Text));

        // The names are hidden while it is saved. Why it wasn't is there with them, and so is what was typed.
        (backend.Shortening, backend.ShortProblem) = (Hide, new GraftException($"There is a command called {Word} already."));
        await dialog.SaveAsync();
        await Settle(dialog);
        Assert.True(Covered.Is(dialog));
        AssertHidden(dialog, "at work");
        model.HideNames = false;
        Assert.Equal((true, $"There is a command called {Word} already.", "claude-old-client"), (dialog.WordText.IsVisible, dialog.WordText.Text, dialog.WordBox.Text));
        backend.ShortProblem = null;
        await dialog.SaveAsync();
        model.HideNames = false;
        Assert.Equal("claude-old-client", backend.Shorts[Name]);
        Assert.StartsWith("claude-old-client is saved", dialog.WordText.Text);
        // It is saved, so there is nothing to lose any more.
        Hide();
        Assert.False(dialog.IsVisible);
        window.Close();
    });

    /// These folders are tied to another account of the same app.
    private static async Task<(FakeBackend Backend, MainModel Model, MainWindow Window, AccountRow Row)> WithTied(params string[] folders)
    {
        var backend = Planted();
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        var row = model.Rows.First(r => r.RealName == "work");
        var other = Made(row.Provider, Name, day: 9);
        HiddenNames.Learn(model, [other]);
        foreach (var folder in folders) backend.Tied.Add(new(row.Provider, folder, other, Name));
        return (backend, model, window, row);
    }

    [Fact]
    public void A_folder_tied_while_names_are_hidden_says_whose_it_was_when_they_are_shown() => OnWindowThread(async () =>
    {
        var (backend, model, window, row) = await WithTied(@"C:\taken");
        var dialog = await ShortOf(window, model, row);
        backend.Shortening = () => window.Dispatcher.Invoke(() => model.HideNames = true);
        await dialog.TieAsync(@"C:\taken");
        Assert.True(Covered.Is(dialog));
        AssertHidden(dialog, "covered");
        model.HideNames = false;
        Assert.Equal($@"Tied C:\taken. It was tied to “{Name}” until now.", dialog.FolderNews.Text);
        model.HideNames = true;
        Assert.False(dialog.IsVisible);
        window.Close();
    });

    /// It shows the folders and the word of this account, and doesn't say who the other one is.
    [Fact]
    public void A_project_folder_that_is_tied_with_names_hidden_names_no_other_account() => OnWindowThread(async () =>
    {
        var (_, model, window, row) = await WithTied(@"C:\second");
        model.HideNames = true;
        var dialog = await ShortOf(window, model, row);
        await dialog.TieAsync(@"C:\second");
        Assert.Matches(@"^Tied C:\\second\. It was tied to “Claude \d” until now\.$", dialog.FolderNews.Text);
        Assert.Equal(HiddenNames.FullName(row.Account), dialog.Title.Split(" of ")[1]);
        AssertHidden(dialog, "opened anyway");
        dialog.Close();
        window.Close();
    });

    [Fact]
    public void A_project_folder_that_is_not_untied_with_names_hidden_names_no_other_account() => OnWindowThread(async () =>
    {
        var (backend, model, window, row) = await WithTied(@"C:\third");
        model.HideNames = true;
        var dialog = await ShortOf(window, model, row);
        await dialog.UntieAsync(@"C:\third");
        // An account of another app has the name too, and this message doesn't say which one is meant.
        Assert.Equal("It is tied to “hidden name” by now.", dialog.FolderNews.Text);
        AssertHidden(dialog, "opened anyway");
        // The reason stays, as the window is about this word.
        backend.ShortProblem = new GraftException("There is a command called claude-work already.");
        dialog.WordBox.Text = "claude-work";
        await dialog.SaveAsync();
        Assert.Equal("There is a command called claude-work already.", dialog.WordText.Text);
        dialog.Close();
        window.Close();
    });

    [Fact]
    public void A_terminal_folder_names_the_other_account_only_with_names_shown() => OnWindowThread(async () =>
    {
        var (backend, model, window, row) = await WithTied(@"C:\third");
        backend.LastFolders.Add(@"C:\third");
        model.HideNames = true;
        var folder = Placed(new TerminalFolderDialog(window, model, row));
        await Until(folder, () => folder.List.HasItems);
        Assert.Matches(@"^C:\\third, tied to “Claude \d”$", ((FolderLine)folder.List.Items[0]!).Under);
        AssertHidden(folder, "terminal");
        folder.Close();
        model.HideNames = false;
        folder = Placed(new TerminalFolderDialog(window, model, row));
        await Until(folder, () => folder.List.HasItems);
        Assert.Equal($@"C:\third, tied to “{Name}”", ((FolderLine)folder.List.Items[0]!).Under);
        folder.Close();
        window.Close();
    });

    [Fact]
    public void The_palette_offers_short_commands_without_a_name_and_asks_before_it_shows_them() => OnWindowThread(async () =>
    {
        var backend = Planted();
        backend.Shorts[Name] = Word;
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        model.HideNames = true;
        await Settle(window);
        var lines = new PaletteLines(window, model).For("short command").Lines.Where(l => l.Name.StartsWith("Short command")).ToList();
        Assert.Equal(model.Rows.Count(r => r.OpensApart), lines.Count);
        Assert.NotEmpty(lines);
        Assert.Empty(Written(lines));
        Assert.Equal(0, new PaletteLines(window, model).For(Word).Count);
        var asked = 0;
        HiddenNames.Confirm = (_, _) => { asked++; return false; };
        lines[0].Go();
        Assert.Equal(1, asked);
        Assert.Empty(window.OwnedWindows);
        window.Close();
    });

    [Theory]
    [InlineData("claude-zebra", true)]
    // The name can be in it in another way, or not at all.
    [InlineData("claude-zbr", true)] [InlineData("omnigraft", false)]
    public async Task An_update_that_waits_for_a_short_command_says_which_only_with_names_shown(string word, bool isHidden)
    {
        var backend = new FakeBackend { NewVersion = "9.0.0", InstallProblem = new StillRunsException(word) };
        var model = new MainModel(backend, () => AppTests.Now);
        HiddenNames.Follow(model);
        HiddenNames.Learn(model, [Made(Provider.Claude, Name)]);
        await model.CheckForUpdateAsync();
        var real = $"The {word} command is still running in a terminal. Finish there and close it, then install the update.";
        var hidden = isHidden ? "A short command is still running in a terminal. Finish there and close it, then install the update." : real;
        // Told with names shown, and hidden after that.
        await model.UpdateAsync();
        Assert.Equal((real, true), (model.UpdateStatus, model.UpdateFailed));
        var seen = new List<string>();
        model.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(model.UpdateStatus)) seen.Add(model.UpdateStatus); };
        model.HideNames = true;
        Assert.Equal(hidden, model.UpdateStatus);
        Assert.Contains(hidden, seen);
        // Told while they are hidden, also by the icon by the clock.
        var told = new List<string>();
        model.UpdateAnswered += () => told.Add(model.UpdateStatus);
        await model.UpdateAsync();
        Assert.Equal([hidden], told);
        model.HideNames = false;
        Assert.Equal(real, model.UpdateStatus);
        // Another answer isn't taken for it.
        model.SayUpdate("Something else.");
        model.HideNames = true;
        Assert.Equal("Something else.", model.UpdateStatus);
    }
}
