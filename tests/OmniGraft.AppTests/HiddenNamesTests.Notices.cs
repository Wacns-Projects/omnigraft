using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

/// Past notifications, what a click on one shows, and the question that deletes them.
public sealed partial class HiddenNamesTests
{
    private static PastNotice Told(Account? about, int hoursAgo, string kind = NoticeKind.Limit) =>
        new(Guid.NewGuid(), AppTests.Now.AddHours(-hoursAgo), kind, "ChatGPT usage is low", "5-hour limit, 6% left.") { App = "chatgpt", Account = about is null ? null : PastNotices.MarkOf(about) };

    /// The list with one of the account, one of an account that is gone, and more than fit.
    private static async Task<(MainModel Model, FakeBackend Backend, MainWindow Window, PastNoticesDialog Dialog)> Past(int more = 0)
    {
        var backend = Planted();
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        var its = model.Rows.Single(r => r.RealName == Name);
        // What the start told by itself. It is saved in turn, so after this it is there.
        await model.LoadNoticesAsync();
        backend.Notices.Clear();
        // The oldest first, as in the file.
        for (var i = more; i > 0; i--) backend.Notices.Add(Told(its.Account, 3 + i));
        backend.Notices.Add(Told(Made(Provider.ChatGpt, "driftwood"), 2));
        backend.Notices.Add(Told(its.Account, 1));
        var dialog = Placed(new PastNoticesDialog(model) { Owner = window });
        await dialog.Ready;
        await Settle(dialog);
        return (model, backend, window, dialog);
    }

    private static List<PastNoticeRow> RowsOf(PastNoticesDialog dialog) => [.. dialog.List.Items.Cast<PastNoticeRow>()];

    [Fact]
    public void The_list_of_past_notifications_stays_open_and_writes_the_names_anew() => OnWindowThread(async () =>
    {
        var (model, _, window, dialog) = await Past();
        Assert.Equal([$"{Name}: 5-hour limit, 6% left.", $"{PastNoticesModel.Removed}: 5-hour limit, 6% left."], RowsOf(dialog).Select(r => r.Text));
        Assert.NotEmpty(Leaks(Words(dialog)));
        // The answer beside one, and which is chosen, stay.
        await dialog.LeadAsync(RowsOf(dialog)[1]);
        dialog.List.SelectedIndex = 1;
        model.HideNames = true;
        await Settle(dialog);
        Assert.True(dialog.IsVisible);
        Assert.False(Covered.Is(dialog));
        AssertHidden(dialog, "the past notifications");
        var rows = RowsOf(dialog);
        Assert.Equal([("ChatGPT 1: 5-hour limit, 6% left.", "1"), ($"{PastNoticesModel.Removed}: 5-hour limit, 6% left.", "C")], rows.Select(r => (r.Text, r.Letter)));
        Assert.Contains("ChatGPT 1: 5-hour limit", rows[0].Spoken);
        Assert.Equal((1, "This account isn’t in the list of accounts any more."), (dialog.List.SelectedIndex, rows[1].Answer));
        model.HideNames = false;
        await Settle(dialog);
        Assert.Equal(($"{Name}: 5-hour limit, 6% left.", "Z"), (RowsOf(dialog)[0].Text, RowsOf(dialog)[0].Letter));
        dialog.Close();
        // Opened with the names out of sight.
        model.HideNames = true;
        var next = Placed(new PastNoticesDialog(model) { Owner = window });
        await next.Ready;
        AssertHidden(next, "the past notifications");
        Assert.StartsWith("ChatGPT 1: ", RowsOf(next)[0].Text);
        next.Close();
        window.Close();
    });

    [Fact]
    public void What_is_being_read_there_stays_where_it_is() => OnWindowThread(async () =>
    {
        var (model, _, window, dialog) = await Past(60);
        var scroller = Inside<ScrollViewer>(dialog.List).First();
        scroller.ScrollToVerticalOffset(scroller.ScrollableHeight / 2);
        await Settle(dialog);
        Assert.True(scroller.VerticalOffset > 100);
        // The first row in sight. The offset itself can change, as heights of rows out of sight are guessed.
        double? Top(Guid id) => dialog.List.ItemContainerGenerator.ContainerFromItem(RowsOf(dialog).Single(r => r.Notice.Id == id)) is ListBoxItem item ? item.TranslatePoint(new(), dialog.List).Y : null;
        var first = RowsOf(dialog).Select(r => r.Notice.Id).First(id => Top(id) >= 0);
        var was = Top(first)!.Value;
        model.HideNames = true;
        await Settle(dialog);
        Assert.InRange(Top(first) ?? -1000, was - 2, was + 2);
        dialog.Close();
        window.Close();
    });

    [Fact]
    public void Two_accounts_of_one_name_are_told_apart_in_the_list()
    {
        var (acme, work) = Swapped();
        var model = Hiding(acme, work);
        Assert.NotEqual(PastNotices.MarkOf(acme), PastNotices.MarkOf(work));
        PastNoticeRow Row(Account account) => new(Told(account, 1), new AccountRow(account, true), HiddenNames.Name(account), AppTests.Now, "", true);
        Assert.Equal(("1", "2"), (Row(acme).Letter, Row(work).Letter));
        Assert.Equal("teal", Row(acme with { Colour = "teal" }).Colour);
        Assert.True(model.HideNames);
    }

    [Fact]
    public void Hiding_the_names_answers_the_question_about_the_list_with_no() => OnWindowThread(async () =>
    {
        var (model, backend, window, dialog) = await Past();
        var asked = new List<string>();
        QuestionBox.Show = (_, text, title, _, _) => { asked.Add($"{title}: {text}"); model.HideNames = true; return MessageBoxResult.OK; };
        dialog.ClearButton.RaiseEvent(new(ButtonBase.ClickEvent));
        await Settle(dialog);
        Assert.Equal((2, 2, true), (backend.Notices.Count, dialog.List.Items.Count, dialog.IsVisible));
        Assert.Empty(Leaks(asked));
        QuestionBox.Show = (_, text, title, _, _) => { asked.Add($"{title}: {text}"); return MessageBoxResult.OK; };
        dialog.ClearButton.RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(dialog, () => backend.Notices.Count == 0 && dialog.List.Items.Count == 0);
        Assert.Equal(2, asked.Count);
        Assert.StartsWith("Past notifications: Delete all 2 notifications", asked[1]);
        Assert.Empty(Leaks(asked));
        dialog.Close();
        window.Close();
    });

    [Fact]
    public void A_problem_of_the_list_is_told_without_the_name() => OnWindowThread(async () =>
    {
        var (model, backend, window, dialog) = await Past();
        backend.NoticesProblem = new GraftException($"The zebras are in {Name} notices");
        dialog.Confirm = _ => true;
        dialog.ClearButton.RaiseEvent(new(ButtonBase.ClickEvent));
        var trouble = (TextBlock)dialog.FindName("Trouble");
        await Until(dialog, () => trouble.Text.Contains(Name));
        model.HideNames = true;
        await Settle(dialog);
        Assert.Equal("The list couldn’t be cleared.", trouble.Text);
        dialog.Close();
        // The list itself can't be read.
        model.HideNames = false;
        dialog = Placed(new PastNoticesDialog(model) { Owner = window });
        await dialog.Ready;
        Assert.NotEmpty(Leaks(Words(dialog)));
        model.HideNames = true;
        await Settle(dialog);
        AssertHidden(dialog, "the past notifications");
        Assert.Contains(Words(dialog), w => w.Contains("The list couldn’t be read."));
        dialog.Close();
        window.Close();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_saved_list_has_no_name_whether_they_are_hidden_or_not(bool hidden)
    {
        var (acme, work) = Swapped();
        var backend = new FakeBackend { Limits = { ["work"] = [new("5-hour", 50, AppTests.Now.AddHours(3), TimeSpan.FromHours(5))] } };
        var now = AppTests.Now;
        var model = new MainModel(backend, () => now);
        HiddenNames.Follow(model);
        HiddenNames.Learn(model, [acme]);
        await model.LoadAsync();
        model.HideNames = hidden;
        var row = model.Rows.Single(r => r.RealName == "work");
        await model.RefreshOneAsync(row);
        now += TimeSpan.FromMinutes(2);
        backend.Limits["work"] = [new("5-hour", 0, AppTests.Now.AddHours(3), TimeSpan.FromHours(5))];
        await model.RefreshOneAsync(row);
        await model.LoadNoticesAsync();
        var saved = Assert.Single(backend.Notices);
        Assert.Equal("5-hour limit.", saved.Text);
        Assert.Equal(PastNotices.MarkOf(row.Account), saved.Account);
        Assert.DoesNotMatch("work|Claude [23]|hidden name", JsonSerializer.Serialize(saved));
    }

    /// What a click on a notification without details shows.
    [Fact]
    public async Task What_was_left_out_is_written_with_the_names_of_the_moment()
    {
        var model = new MainModel(Planted(), () => AppTests.Now);
        HiddenNames.Follow(model);
        await model.LoadAsync();
        var row = model.Rows.Single(r => r.RealName == Name);
        // Told while names were in sight, and read when they aren't.
        model.Withhold("ChatGPT usage is low", $"{Name}: 6% left.", () => $"{row.Name}: 6% left.");
        model.Withhold("OmniGraft", $"“{Name}” is open.");
        model.Withhold("OmniGraft", "All zebra things are gone.");
        model.HideNames = true;
        model.SayWithheld();
        Assert.Empty(Leaks([model.Message]));
        Assert.Contains("ChatGPT usage is low. ChatGPT 1: 6% left.", model.Message);
        Assert.Contains("“ChatGPT 1” is open.", model.Message);
        Assert.Contains("This names an account, and names are hidden now.", model.Message);
        // And the strip that is still there follows, each line at its place.
        model.HideNames = false;
        Assert.Contains($"ChatGPT usage is low. {Name}: 6% left.", model.Message);
        Assert.Contains("All zebra things are gone.", model.Message);
        Assert.Equal(3, model.Message.Split('\n').Length);
        model.HideNames = true;
        Assert.Empty(Leaks([model.Message]));
        Assert.Equal(3, model.Message.Split('\n').Length);
    }

    [Fact]
    public async Task A_problem_above_what_was_left_out_follows_too_and_stays_once()
    {
        var model = new MainModel(Planted(), () => AppTests.Now);
        HiddenNames.Follow(model);
        await model.LoadAsync();
        var row = model.Rows.Single(r => r.RealName == Name);
        model.Say(() => $"“{row.Name}” couldn’t be opened.", true);
        model.Withhold("ChatGPT usage is low", $"{Name}: 6% left.", () => $"{row.Name}: 6% left.");
        model.SayWithheld();
        Assert.StartsWith($"“{Name}” couldn’t be opened.\n", model.Message);
        model.HideNames = true;
        Assert.StartsWith("“ChatGPT 1” couldn’t be opened.\n", model.Message);
        Assert.Empty(Leaks([model.Message]));
        // The next click takes the news of before away, and not the problem.
        model.Withhold("Claude was updated", "It is open again.");
        model.SayWithheld();
        Assert.Equal((2, true), (model.Message.Split('\n').Length, model.MessageIsError));
        Assert.DoesNotContain("6% left", model.Message);
        model.HideNames = false;
        Assert.StartsWith($"“{Name}” couldn’t be opened.\n", model.Message);
    }

    [Fact]
    public void The_program_hands_on_how_each_text_is_written() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        var row = model.Rows.Single(r => r.RealName == Name);
        List<string> popped = [];
        using (var tray = new Tray(model, () => { }, new TrayPanel(model, () => { }), () => { }) { Pop = (_, text, _) => popped.Add(text) })
        {
            model.HideDetails = true;
            // Told of the strip while the window is out of sight: the words have to be there when it is told.
            model.MessageShown += () => tray.Tell("OmniGraft", model.Message, words: model.MessageWords);
            model.Say(() => $"The plan of {row.Name} is over.");
            model.HideNames = true;
            tray.Follow();
            Assert.EndsWith("The plan of ChatGPT 1 is over.", model.Message);
            Assert.Empty(Leaks([.. popped, model.Message]));
        }
        window.Close();
    });

    [Fact]
    public void Held_notifications_are_written_again_after_they_were_handed_over()
    {
        var (acme, work) = Swapped();
        var model = Hiding(acme, work);
        model.HideNames = false;
        var now = AppTests.Now;
        var settings = new Settings { QuietAtNight = true, QuietFrom = 0, QuietTo = 1439 };
        var quiet = new QuietHours(settings, () => now);
        Assert.True(quiet.Hold("Claude limit used up", "work: Weekly limit.", true, app: Provider.Claude, name: "work", key: MainModel.Key(work)));
        Assert.True(quiet.Hold("Claude limit used up", "acme: Weekly limit.", true, app: Provider.Claude, name: "acme", key: MainModel.Key(acme)));
        settings.QuietAtNight = false;
        Assert.Contains("work: Weekly limit.", quiet.Next()!.Value.Text);
        var words = quiet.NextWords;
        model.HideNames = true;
        Assert.Matches("Claude 2: Weekly limit.(.|\n)*Claude 1: Weekly limit.", words());
        Assert.DoesNotMatch("work|acme", words());
    }

    [Fact]
    public void One_of_an_agent_loses_the_name_in_its_conversation()
    {
        var model = Hiding(Made(Provider.Claude, "zebra"));
        model.HideNames = false;
        var settings = new Settings { QuietAtNight = true, QuietFrom = 0, QuietTo = 1439 };
        var quiet = new QuietHours(settings, () => AppTests.Now);
        Assert.True(quiet.Hold("Claude waits for you", "Plan for zebra: zebra_plan", false, app: Provider.Claude));
        settings.QuietAtNight = false;
        Assert.Contains("Plan for zebra", quiet.Next()!.Value.Text);
        model.HideNames = true;
        Assert.EndsWith("Plan for Claude 1: Claude 1_plan", quiet.NextWords());
    }

    [Fact]
    public async Task Why_the_last_one_was_not_saved_is_told_without_the_name()
    {
        var backend = Planted();
        var model = new MainModel(backend, () => AppTests.Now);
        HiddenNames.Follow(model);
        await model.LoadAsync();
        backend.NoticesProblem = new GraftException($"The zebras are in {Name} notices");
        model.MayTell("Claude has finished", "x", [backend.Sessions([])[1]]);
        for (var i = 0; i < 200 && model.NoticesProblem.Length == 0; i++) await Task.Delay(25);
        Assert.Contains(Name, model.NoticesProblem);
        model.HideNames = true;
        Assert.Equal("The last notification couldn’t be added to the list.", model.NoticesProblem);
    }

    [Fact]
    public async Task What_told_of_limits_agents_and_updates_can_write_it_again()
    {
        var now = AppTests.Now;
        var backend = new FakeBackend { Limits = { ["work"] = [new("5-hour", 50, now.AddHours(3), TimeSpan.FromHours(5))] } };
        var model = new MainModel(backend, () => now);
        HiddenNames.Follow(model);
        await model.LoadAsync();
        var row = model.Rows.Single(r => r.RealName == "work");
        var neutral = row.Account.Provider == Provider.Claude ? "Claude" : "ChatGPT";
        List<string> told = [];
        Func<string>? alert = null, update = null;
        model.Alert += (_, text) => { told.Add(text); alert = model.AlertWords; };
        model.UpdateAnswered += () => update = model.UpdateWords;
        await model.RefreshOneAsync(row);
        now += TimeSpan.FromMinutes(2);
        backend.Limits["work"] = [new("5-hour", 0, now.AddHours(3), TimeSpan.FromHours(5))];
        await model.RefreshOneAsync(row);
        Assert.StartsWith("work: ", Assert.Single(told));
        model.ClaudeUpdates.Show(new(1, 2, 3), [], [row.Account], null);
        var claude = model.ClaudeUpdates.Words;
        Assert.Contains("work", claude());
        model.SayUpdate("work runs", true, () => $"{row.Name} runs");
        var agents = new AgentAlerts(backend, () => [row.Account], () => new(true, true, true, true), default);
        backend.Sessions = _ => [new(row.Account, "s", AgentState.Working, now) { Chat = new(row.Account, "s", "x", "Plan for work", @"C:\a", now) }];
        await agents.LookAsync();
        backend.Sessions = _ => [new(row.Account, "s", AgentState.Waiting, now) { Chat = new(row.Account, "s", "x", "Plan for work", @"C:\a", now) }];
        await agents.LookAsync();
        Assert.StartsWith("Plan for work", agents.Words!());
        model.HideNames = true;
        foreach (var words in new[] { alert!, claude, update!, agents.Words! })
        {
            Assert.DoesNotContain("work", words());
            Assert.Contains($"{neutral} ", words());
        }
    }

    [Fact]
    public async Task An_answer_with_a_message_from_elsewhere_loses_the_name_too()
    {
        var backend = Planted();
        var model = new MainModel(backend, () => AppTests.Now);
        HiddenNames.Follow(model);
        await model.LoadAsync();
        var agent = backend.Sessions([])[1];
        Assert.True(model.MayTell("Claude has finished", "x", [agent]));
        var past = new PastNoticesModel(model);
        await past.LoadAsync();
        var row = past.Rows.Single(r => r.Notice.Kind == NoticeKind.Agent);
        backend.Sessions = _ => throw new GraftException($"The zebras are in {Name}");
        row.Answer = (await past.LeadAsync(row.Notice)).Answer;
        Assert.Contains(Name, row.Answer);
        model.HideNames = true;
        past.NamesChanged();
        Assert.Equal("The open sessions couldn’t be read.", past.Rows.Single(r => r.Notice.Id == row.Notice.Id).Answer);
    }

    [Fact]
    public void Muted_apps_and_the_palette_name_no_account() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        model.TellsOfChatGpt = false;
        model.HideNames = true;
        await Settle(window);
        Assert.Empty(Leaks([model.MutedNote, model.MutingNote]));
        Assert.Contains("ChatGPT is muted", model.MutedNote);
        var lines = new PaletteLines(window, model).For("past notifications");
        Assert.Contains(lines.Lines, l => l.Name == "Past notifications");
        Assert.Empty(Leaks(lines.Lines.SelectMany(l => new[] { l.Name, l.Place, l.Why })));
        window.Close();
    });
}
