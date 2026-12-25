using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

/// Copying a message while names are hidden, which one is the newest after a switch, and what stays open.
public sealed partial class HiddenNamesTests
{
    [Theory]
    // Ours, with the other name in it already.
    [InlineData("“Claude 1” is still open.", "“Claude 1” is still open.")]
    [InlineData("Couldn’t save “zebra”.", "Couldn’t save “Claude 1”.")]
    // On screen another sentence would stand there. Here no name is left, and the rest stays.
    [InlineData("The zebra is not there", "The Claude 1 is not there")]
    [InlineData(@"C:\zebras\x can't be read.", @"C:\hidden name\x can't be read.")]
    [InlineData("Mail to zoe.b@mail.example.com", "Mail to hidden email")]
    public void What_is_copied_has_no_name_whatever_the_message_is(string text, string wanted)
    {
        HideSeven();
        Assert.Equal(wanted, HiddenNames.Copied(text));
    }

    [Fact]
    public void A_message_that_was_there_before_is_copied_without_the_name() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        // Nothing writes this one anew, as in a window that was opened with its real names.
        var other = Placed(new Window { Width = 400, Height = 200, Content = new TextBlock { Text = $"The folder “{Name}” is in use by {Name}." } });
        AutomationProperties.SetLiveSetting((TextBlock)other.Content, AutomationLiveSetting.Polite);
        await Settle(other);
        Assert.Contains(Name, await Newest(other));
        var told = new List<string>();
        void Hear(string text) => told.Add(text);
        MainWindow.Told += Hear;
        try
        {
            model.HideNames = true;
            await Settle(other);
            Assert.Contains(Name, ((TextBlock)other.Content).Text);
            var copied = await Newest(other);
            Assert.StartsWith("The folder “", copied);
            Assert.Empty(Leaks([copied, .. told]));
        }
        finally { MainWindow.Told -= Hear; }
        model.HideNames = false;
        Assert.Contains(Name, await Newest(other));
        other.Close();
        window.Close();
    });

    [Fact]
    public void The_newest_message_stays_the_newest_with_other_names_and_is_not_read_out_again() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        var row = model.AllRows.First(r => r.RealName == Name);
        // In a row, which is only shown and not read out, and then in the bar.
        (row.UsageFailed, row.UsageNote) = (true, $"The folder of “{Name}” is gone.");
        await Settle(window);
        model.Say(() => $"“{row.Name}” is still open.", true);
        await Settle(window);
        Assert.Equal($"“{Name}” is still open.", await Newest(window));
        foreach (var hides in new[] { true, false, true })
        {
            var told = await Heard(async () => { model.HideNames = hides; await Settle(window); });
            var name = HiddenNames.Name(row.Account);
            Assert.Empty(told.OfType<TextBlock>().Select(t => t.Text));
            Assert.Equal(hides, name != Name);
            Assert.Equal($"“{name}” is still open.", await Newest(window));
            // The key goes on to the one before it.
            await PressCopy(window);
            Assert.Equal($"The folder of “{name}” is gone.", messagesCopied![^1]);
        }
        // Said once more, it is an answer again.
        Assert.Contains(window.MessageText, await Heard(async () => { model.Say(() => $"“{row.Name}” is still open.", true); await Settle(window); }));
        // A new one in the row, after the switch, is newer.
        row.UsageNote = "The sign-in has run out.";
        await Settle(window);
        Assert.Equal("The sign-in has run out.", await Newest(window));
        window.Close();
    });

    [Fact]
    public void The_key_goes_on_through_the_messages_after_a_switch() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        var row = model.AllRows.First(r => r.RealName == Name);
        (row.UsageFailed, row.UsageNote) = (true, $"The folder of “{Name}” is gone.");
        await Settle(window);
        model.Say(() => $"“{row.Name}” is still open.", true);
        await Settle(window);
        await Newest(window);
        model.HideNames = true;
        await Settle(window);
        await PressCopy(window);
        Assert.Equal($"The folder of “{row.Name}” is gone.", messagesCopied![^1]);
        window.Close();
    });

    [Fact]
    public void An_answer_that_comes_with_the_switch_is_read_out() => OnWindowThread(async () =>
    {
        var backend = Planted();
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        model.Say(() => "An older one.");
        await Settle(window);
        backend.SettingsProblem = new GraftException("The disk is full.");
        Assert.Contains(window.MessageText, await Heard(async () => { model.HideNames = true; await Settle(window); }));
        Assert.Equal("The disk is full.", await Newest(window));
        window.Close();
    });

    [Fact]
    public void Answers_that_a_page_reads_out_itself_are_not_repeated_by_a_switch() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        var whose = Made(Provider.Claude, Name);
        var first = await Heard(async () => { model.ClaudeUpdates.Show(new Version(1, 2, 3), [whose], [], null); await Settle(window); });
        var text = Assert.Single(first.OfType<TextBlock>(), t => t.Text.Contains(Name));
        var again = await Heard(async () => { model.HideNames = true; await Settle(window); model.HideNames = false; await Settle(window); });
        Assert.Contains(Name, text.Text);
        Assert.Empty(again.OfType<TextBlock>().Select(t => t.Text));
        Assert.Equal(text.Text, await Newest(window));
        window.Close();
    });

    [Fact]
    public void The_report_and_the_own_files_stay_open_and_the_question_about_accounts_goes() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        var file = Path.Combine(Directory.CreateTempSubdirectory("omnigraft-test-").FullName, Name + ".txt");
        var report = Placed(new ReportDialog(model) { Owner = window, Copy = _ => { }, AskForFile = () => file });
        await report.Looked;
        report.SaveButton.RaiseEvent(new(ButtonBase.ClickEvent));
        await Settle(report);
        Assert.Equal($"Saved as “{Name}.txt”.", report.Status.Text);
        var own = Placed(new CachesDialog(CachesDialog.Own, [new OwnLine(OwnKind.Logs, 1 << 20, "Logs.")]) { Owner = window });
        var caches = Placed(new CachesDialog(CachesDialog.Caches, [new CacheLine(new(model.AllRows.First(r => r.RealName == Name).Account, Takes(7), []), false)]) { Owner = window });
        var told = await Heard(async () => { model.HideNames = true; await Settle(window); });
        Assert.Equal((true, true, false), (report.IsVisible, own.IsVisible, caches.IsVisible));
        Assert.False(Covered.Is(report) || Covered.Is(own));
        AssertHidden(report, "The report");
        AssertHidden(own, "The own files");
        Assert.DoesNotContain(report.Status, told);
        Assert.StartsWith("Saved as “", report.Status.Text);
        Assert.Empty(Leaks([await Newest(report)]));
        model.HideNames = false;
        await Settle(report);
        Assert.Equal($"Saved as “{Name}.txt”.", report.Status.Text);
        own.Close();
        report.Close();
        window.Close();
        Directory.Delete(Path.GetDirectoryName(file)!, true);
    });

    [Fact]
    public void What_the_settings_answered_is_written_anew() => OnWindowThread(async () =>
    {
        var backend = Planted();
        backend.ShowProblem = new GraftException($"The folder “{Name}” is locked.");
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        var settings = (SettingsPage)window.Go(Place.Settings);
        settings.Choose(settings.Help);
        await Settle(window);
        await model.ShowStartupAppsAsync();
        Assert.Contains(Name, model.StartAnswer);
        settings.HelpPart.ProjectText.Text = $"The folder “{Name}” is locked.";
        settings.HelpPart.LogProblem.Text = $"The {Name} is locked.";
        await model.ChooseSoundFileAsync($@"X:\made up\{Name}.xyz");
        Assert.Contains(Name, model.LimitSoundState);
        model.HideNames = true;
        await Settle(window);
        Assert.Empty(Leaks([model.StartAnswer, settings.HelpPart.ProjectText.Text, settings.HelpPart.LogProblem.Text, model.LimitSoundState]));
        Assert.Equal("The log couldn’t be shown.", settings.HelpPart.LogProblem.Text);
        Assert.StartsWith("The folder “", model.StartAnswer);
        model.HideNames = false;
        Assert.Contains(Name, model.StartAnswer);
        Assert.Contains(Name, model.LimitSoundState);
        window.Close();
    });

    [Fact]
    public async Task What_came_of_deleting_own_files_names_nobody()
    {
        var (main, backend) = await Storage(b => b.Measuring = (all, _, _) => Measured(all) with
        {
            Own = new(new Dictionary<SpaceKind, long> { [SpaceKind.Copies] = 9 }, new Dictionary<CacheKind, long>(), 1, 0, null), OwnKinds = new Dictionary<OwnKind, long> { [OwnKind.Logs] = 9 },
        });
        backend.OwnCleaning = () => new(0, 1, []) { Problem = $"The file of “{Name}” is locked." };
        await main.Storage.CleanOwnAsync(lines => { foreach (var line in lines) line.Chosen = true; return true; });
        Assert.Contains(Name, main.Storage.OwnState);
        main.HideNames = true;
        Assert.Contains("is locked.", main.Storage.OwnState);
        Assert.Empty(Leaks([main.Storage.OwnState]));
        main.HideNames = false;
        Assert.Contains(Name, main.Storage.OwnState);
    }

    private static async Task<string> CopiedFrom(Window window, TextBlock text)
    {
        messagesCopied = [];
        Assert.True(RightClick(text));
        ((MenuItem)Messages.MenuFor(text).Items[0]).RaiseEvent(new(MenuItem.ClickEvent));
        await Settle(window);
        return Assert.Single(messagesCopied);
    }

    [Fact]
    public void Why_a_terminal_did_not_open_is_copied_as_it_is_shown() => OnWindowThread(async () =>
    {
        var backend = Planted();
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        var row = model.Rows.First(r => r.RealName == Name);
        window.Accounts.Choose(row);
        List<TextBlock> Shown() => [.. Inside<TextBlock>(window).Where(t => t.IsVisible && t.Text.Length > 0 && t.Text == row.Opened)];
        foreach (var folder in new[] { $@"C:\Projects\{Name}", $@"C:\Projects\my{Name}site" })
        {
            backend.TerminalProblem = new GraftException($"{folder} is missing.");
            await model.OpenTerminalAsync(row);
            await Settle(window);
            Assert.NotEmpty(Shown());
            Assert.Equal($"{folder} is missing.", await Newest(window));
            // The words on screen from before, and those that stand there after the switch.
            var before = Shown();
            model.HideNames = true;
            await Settle(window);
            Assert.NotEmpty(Shown());
            foreach (var text in Shown()) Assert.Equal(row.Opened, await CopiedFrom(window, text));
            Assert.Empty(Leaks([await Newest(window), .. before.Select(t => HiddenNames.Copied(t.Text))]));
            model.HideNames = false;
            await Settle(window);
            foreach (var text in Shown()) Assert.Equal($"{folder} is missing.", await CopiedFrom(window, text));
        }
        window.Close();
    });

    [Fact]
    public void A_past_notification_is_copied_as_a_whole_with_the_names_of_the_moment() => OnWindowThread(async () =>
    {
        var (model, _, window, dialog) = await Past();
        foreach (var hides in new[] { false, true })
        {
            model.HideNames = hides;
            await Settle(dialog);
            var wanted = $"ChatGPT usage is low\n{(hides ? "ChatGPT 1" : Name)}: 5-hour limit, 6% left.";
            var texts = Inside<TextBlock>((ListBoxItem)dialog.List.ItemContainerGenerator.ContainerFromIndex(0)).Where(t => t.IsVisible).ToList();
            Assert.Equal(wanted, await CopiedFrom(dialog, texts.Single(t => t.Text == "ChatGPT usage is low")));
            Assert.Equal(wanted, await CopiedFrom(dialog, texts.Single(t => t.Text.EndsWith("6% left."))));
            // The key takes each once, from the top.
            Assert.Equal(wanted, await Newest(dialog));
            await PressCopy(dialog);
            Assert.Equal($"ChatGPT usage is low\n{PastNoticesModel.Removed}: 5-hour limit, 6% left.", messagesCopied![^1]);
        }
        dialog.Close();
        window.Close();
    });

    [Fact]
    public void The_newest_answer_in_the_list_stays_the_newest_when_its_rows_are_written_anew() => OnWindowThread(async () =>
    {
        var (model, backend, window, dialog) = await Past();
        const string gone = "This account isn’t in the list of accounts any more.";
        await dialog.LeadAsync(RowsOf(dialog)[1]);
        await Settle(dialog);
        Assert.Equal(gone, await Newest(dialog));
        var told = new List<string>();
        void Hear(string text) => told.Add(text);
        MainWindow.Told += Hear;
        try { model.HideNames = true; await Settle(dialog); }
        finally { MainWindow.Told -= Hear; }
        Assert.Empty(told);
        Assert.Equal(gone, await Newest(dialog));
        // Another one comes, so the rows move.
        backend.Notices.Add(Told(model.AllRows.First(r => r.RealName == Name).Account, 0));
        await model.RemoveNoticesAsync(new HashSet<Guid>());
        await Until(dialog, () => RowsOf(dialog).Count == 3);
        await Settle(dialog);
        Assert.Equal((3, gone), (RowsOf(dialog).Count, await Newest(dialog)));
        // Clearing fails, which is newer, and stays so.
        dialog.Confirm = _ => true;
        backend.NoticesProblem = new GraftException("The file is in use.");
        dialog.ClearButton.RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(dialog, () => dialog.Trouble.Text.Length > 0);
        await Settle(dialog);
        Assert.Equal("The file is in use.", await Newest(dialog));
        backend.NoticesProblem = null;
        Assert.Empty(await Heard(async () => { model.HideNames = false; await Settle(dialog); }));
        Assert.Equal("The file is in use.", await Newest(dialog));
        await PressCopy(dialog);
        Assert.Equal(gone, messagesCopied![^1]);
        dialog.Close();
        window.Close();
    });

    [Fact]
    public void An_empty_list_and_one_that_cant_be_read_are_copied_with_the_reason() => OnWindowThread(async () =>
    {
        var (model, backend, window, dialog) = await Past();
        dialog.Confirm = _ => true;
        dialog.ClearButton.RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(dialog, () => dialog.EmptyTitle.IsVisible);
        await Settle(dialog);
        Assert.StartsWith("No notifications yet\nWhat OmniGraft tells you", await Newest(dialog));
        dialog.Close();
        backend.NoticesProblem = new GraftException($"The folder of “{Name}” is locked.");
        var next = Placed(new PastNoticesDialog(model) { Owner = window });
        await next.Ready;
        await Settle(next);
        Assert.Equal($"The list can’t be shown\nThe folder of “{Name}” is locked.", await Newest(next));
        Assert.Equal(await Newest(next), await CopiedFrom(next, next.EmptyHint));
        next.Close();
        window.Close();
    });

    [Fact]
    public void What_notifications_left_out_is_copied_from_the_strip_with_all_its_lines() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        var row = model.AllRows.First(r => r.RealName == Name);
        model.Withhold("Claude usage is low", $"{Name}: 4% left.", () => $"{row.Name}: 4% left.");
        model.Withhold("An agent waits", "It has a question.");
        Assert.Contains(window.MessageText, await Heard(async () => { model.SayWithheld(); await Settle(window); }));
        var lines = (await Newest(window)).Split('\n');
        Assert.Equal((2, true, true), (lines.Length, lines[0].EndsWith("An agent waits. It has a question."), lines[1].EndsWith($"Claude usage is low. {Name}: 4% left.")));
        Assert.Empty(await Heard(async () => { model.HideNames = true; await Settle(window); }));
        lines = (await Newest(window)).Split('\n');
        Assert.Equal((2, true), (lines.Length, lines[1].EndsWith($"Claude usage is low. {row.Name}: 4% left.")));
        Assert.Empty(Leaks(lines));
        Assert.Equal(string.Join('\n', lines), await CopiedFrom(window, window.MessageText));
        window.Close();
    });
}
