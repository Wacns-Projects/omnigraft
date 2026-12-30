using System.IO;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class PastNoticesModelTests
{
    public PastNoticesModelTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static readonly DateTimeOffset Now = AppTests.Now; // 10:00
    private readonly FakeBackend backend = new();
    private readonly Clock clock = new();
    private readonly List<string> told = [];

    private async Task<MainModel> Loaded(Action<Settings>? change = null)
    {
        change?.Invoke(backend.LoadSettings());
        var model = new MainModel(backend, () => clock.Now);
        model.Alert += (title, text) => told.Add($"{title}: {text}");
        await model.LoadAsync();
        return model;
    }

    private async Task Read(MainModel model, params Limit[] limits)
    {
        backend.Limits["work"] = [.. limits];
        clock.Now += TimeSpan.FromMinutes(2);
        await model.RefreshOneAsync(model.Rows.Single(r => r.Name == "work"));
        await model.Saved;
    }

    private static Limit Five(double left) => new("5-hour", left, Now.AddHours(3), TimeSpan.FromHours(5));
    private static Limit Week(double left) => new("Weekly", left, Now.AddDays(6.9), TimeSpan.FromDays(7));
    private static Agent Session(MainModel model, Provider app = Provider.Claude) =>
        new(app == Provider.Claude ? model.Rows.Single(r => r.Name == "work").Account : Account.Default(app), "session-id", AgentState.Waiting, null) { Folder = @"C:\work\secret-folder", WaitingFor = "secret question" };

    private static async Task Until(Func<bool> done) { for (var i = 0; !done(); i++) { Assert.True(i < 2000); await Task.Delay(5); } }
    private static async Task<PastNoticesModel> List(MainModel model) { var past = new PastNoticesModel(model); await past.LoadAsync(); return past; }
    private static async Task<bool> MayTell(MainModel model, string title, string text, Agent agent)
    {
        var may = model.MayTell(title, text, [agent]);
        await model.Saved;
        return may;
    }

    [Fact]
    public async Task A_notification_about_a_limit_is_listed_as_it_was_told()
    {
        var model = await Loaded();
        await Read(model, Five(4));
        Assert.Single(told);
        var notice = Assert.Single(backend.Notices);
        Assert.Equal((NoticeKind.Limit, null, "claude", PastNotices.MarkOf(model.Rows.Single(r => r.Name == "work").Account), "5-hour"), (notice.Kind, notice.Held, notice.App, notice.Account, notice.Limit));
        var row = Assert.Single((await List(model)).Rows);
        Assert.Equal(told[0], $"{row.Title}: {row.Text}");
        Assert.Equal(("Today", ""), (row.Heading, row.Reason));
    }

    [Fact]
    public async Task One_that_the_quiet_hours_hold_is_listed_once_with_the_reason_also_after_it_came()
    {
        var model = await Loaded(s => (s.QuietAtNight, s.QuietFrom, s.QuietTo) = (true, 9 * 60, 11 * 60));
        await Read(model, Five(4), Week(3));
        Assert.Empty(told);
        clock.Now = Now.AddHours(1);
        model.TellHeld();
        Assert.Single(told);
        Assert.Equal([HeldBy.QuietHours, HeldBy.QuietHours], backend.Notices.Select(n => n.Held));
        Assert.All((await List(model)).Rows, r => Assert.Equal("Held back in your quiet hours", r.Reason));
    }

    [Theory]
    [InlineData(Provider.Claude, "ChatGPT waits for you")]
    [InlineData(Provider.ChatGpt, "Claude waits for you")]
    public async Task What_agents_of_two_apps_did_at_once_in_quiet_hours_is_held_apart(Provider muted, string left)
    {
        var model = await Loaded(s => (s.QuietAtNight, s.QuietFrom, s.QuietTo) = (true, 9 * 60, 11 * 60));
        model.AlertWhenAgentWaits = true;
        model.AgentAlerts.Told += (title, text, agents) => { if (model.MayTell(title, text, agents)) told.Add($"{title}: {text}"); };
        foreach (var state in new[] { AgentState.Working, AgentState.Waiting })
        {
            backend.Sessions = _ => [Session(model) with { State = state }, Session(model, Provider.ChatGpt) with { State = state }];
            await model.AgentAlerts.LookAsync();
        }
        Assert.Empty(told);
        model.Settings.MutedApps.Add(muted);
        clock.Now = Now.AddHours(1);
        model.TellHeld();
        Assert.StartsWith(left + ": ", Assert.Single(told));
        await model.Saved;
        Assert.Equal(["chatgpt", "claude"], backend.Notices.Select(n => n.App!).Order());
    }

    [Fact]
    public async Task What_was_held_of_an_app_that_is_muted_then_isnt_told_and_stays_in_the_list()
    {
        var model = await Loaded(s => (s.QuietAtNight, s.QuietFrom, s.QuietTo) = (true, 9 * 60, 11 * 60));
        await Read(model, Five(4));
        Assert.False(await MayTell(model, "Claude waits for you", "x", Session(model)));
        Assert.Equal(Provider.Claude, Assert.Single(model.Settings.Held).App);
        model.TellsOfClaude = false;
        Assert.DoesNotContain("held back", model.QuietState);
        clock.Now = Now.AddHours(1);
        var saves = backend.SettingsSaves;
        model.TellHeld();
        Assert.Empty(told);
        Assert.Empty(model.Settings.Held);
        await model.Saved;
        Assert.True(backend.SettingsSaves > saves);
        Assert.All((await List(model)).Rows, r => Assert.Equal("Held back in your quiet hours", r.Reason));
        Assert.Equal(2, backend.Notices.Count);
    }

    [Fact]
    public async Task What_several_notifications_left_out_is_shown_together_the_newest_first()
    {
        var model = await Loaded();
        List<(string, bool)> shown = [];
        model.WithheldShown += (there, inStrip) => shown.Add((there, inStrip));
        model.SayWithheld();
        Assert.Empty(shown);
        clock.Now = Now;
        model.Withhold("Claude usage is low", "work: 4% left.");
        clock.Now = Now.AddMinutes(5);
        model.Withhold("In your quiet hours", "9:00: a\n9:10: b");
        clock.Now = Now.AddMinutes(9);
        model.Withhold(Undetailed.Title, "Something else");
        model.SayWithheld();
        string At(int minutes) => Wording.Capital(Wording.At(Now.AddMinutes(minutes), clock.Now));
        Assert.Equal($"{At(9)}: Something else\n{At(5)}: In your quiet hours\n9:00: a\n9:10: b\n{At(0)}: Claude usage is low. work: 4% left.", model.Message);
        Assert.Equal([("", true)], shown);
        // Followed ones don't come again, and a problem that was there stays.
        model.Say("The disk is full.", true);
        model.Withhold("a", "b");
        model.SayWithheld();
        Assert.Equal(($"The disk is full.\n{At(9)}: a. b", true), (model.Message, model.MessageIsError));
        // Nor does the news of the click before become a part of that problem.
        model.Withhold("c", "d");
        model.SayWithheld();
        Assert.Equal(($"The disk is full.\n{At(9)}: c. d", true), (model.Message, model.MessageIsError));
        model.Say("");
        for (var i = 1; i <= 23; i++) model.Withhold("n", $"{i}.");
        model.SayWithheld();
        var lines = model.Message.Split('\n');
        Assert.Equal((21, true, true, "3 more came before these.", false), (lines.Length, lines[0].EndsWith("n. 23."), lines[19].EndsWith("n. 4."), lines[20], model.MessageIsError));
        model.Withhold("n", "24.");
        model.SayWithheld();
        Assert.DoesNotContain("more came", model.Message);
        // What stands in the strip already isn't written twice, but is still read out.
        model.Say("Added “work”.");
        model.Withhold(Undetailed.Title, "Added “work”.");
        shown.Clear();
        model.SayWithheld();
        Assert.Equal("Added “work”.", model.Message);
        Assert.Equal([("", true)], shown);
    }

    [Fact]
    public async Task While_the_accounts_arent_known_none_is_said_to_be_gone()
    {
        var model = new MainModel(backend, () => clock.Now);
        var past = await List(model);
        var notice = new PastNotice(Guid.NewGuid(), Now, NoticeKind.Limit, "t", "") { Account = "0123456789ABCDEF" };
        Assert.Contains("still being read", (await past.LeadAsync(notice)).Answer);
        backend.ListProblem = new IOException("damaged");
        await model.LoadAsync();
        Assert.Equal((null, "The list of accounts can’t be read now."), await past.LeadAsync(notice));
        backend.ListProblem = null;
        await model.LoadAsync();
        Assert.Contains("any more", (await past.LeadAsync(notice)).Answer);
    }

    [Theory]
    [InlineData(2, 0, "Delete all 2 notifications from this list?")]
    [InlineData(1, 1, "Delete the notification from this list? 1 more, which is left out because of its date, goes too.")]
    [InlineData(0, 2, "Delete the 2 notifications that are left out because of their date?")]
    [InlineData(0, 0, "Delete the list? It is damaged and can’t be read.")]
    public async Task The_list_can_be_cleared_while_anything_is_in_the_file(int listed, int leftOut, string question)
    {
        var past = new PastNoticesModel(await Loaded());
        past.Show(([], true, [], ""));
        Assert.False(past.CanClear);
        past.Show(([.. Enumerable.Range(0, listed).Select(i => new PastNotice(Guid.NewGuid(), Now, NoticeKind.Budget, "t", ""))], listed + leftOut > 0, [.. Enumerable.Range(0, leftOut).Select(_ => Guid.NewGuid())], ""));
        Assert.Equal((true, question), (past.CanClear, past.ClearQuestion));
        Assert.Equal(listed == 0 && leftOut > 0, past.Note.Contains("Clear list…"));
    }

    [Fact]
    public async Task One_that_waited_while_OmniGraft_was_in_front_says_so()
    {
        var model = await Loaded(s => s.QuietInFront = true);
        model.IsInFront = () => true;
        await Read(model, Five(4));
        Assert.Equal("Held back while you used OmniGraft", Assert.Single((await List(model)).Rows).Reason);
    }

    [Fact]
    public async Task A_muted_app_shows_nothing_now_or_later_whatever_the_levels_are_and_the_own_program_still_runs()
    {
        var model = await Loaded(s => (s.RunsCommand, s.CommandProgram, s.QuietAtNight, s.QuietFrom, s.QuietTo) = (true, @"C:\Tools\notify.exe", true, 9 * 60, 11 * 60));
        model.TellsOfClaude = false;
        await Read(model, Five(4));
        // Not held back either, or it would come after the quiet hours.
        Assert.Equal((0, ""), (model.Settings.Held.Count, (await List(model)).Rows.Single().Heading == "Today" ? "" : "no heading"));
        clock.Now = Now.AddHours(1);
        model.TellHeld();
        Assert.Empty(told);
        Assert.Equal("Not shown, because Claude was muted", (await List(model)).Rows.Single().Reason);
        for (var i = 0; backend.LimitEvents.Count < 1; i++) { Assert.True(i < 2000); await Task.Delay(5); }
        // Another app is told as before, and a new thing of this one when it is on again.
        Assert.False(model.Mutes(Provider.ChatGpt));
        model.TellsOfClaude = true;
        await Read(model, Five(0));
        Assert.Contains("used up", Assert.Single(told));
    }

    [Fact]
    public async Task Of_agents_only_a_neutral_sentence_is_saved()
    {
        var model = await Loaded();
        Assert.True(await MayTell(model, "Claude waits for you", "secret title: secret question", Session(model)));
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            new PastNotices(folder).Add(backend.Notices, clock.Now);
            var file = File.ReadAllText(Path.Combine(folder, "notices.jsonl"));
            Assert.Contains("Claude waits for you", file);
            Assert.DoesNotContain("secret", file);
            Assert.DoesNotContain("session-id", file);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Agents_of_a_muted_app_arent_told_and_are_listed_as_muted()
    {
        var model = await Loaded();
        model.TellsOfChatGpt = false;
        Assert.False(await MayTell(model, "ChatGPT has finished", "x", Session(model, Provider.ChatGpt)));
        Assert.True(await MayTell(model, "Claude has finished", "x", Session(model)));
        Assert.Equal([HeldBy.Muted, null], backend.Notices.Select(n => n.Held));
    }

    [Fact]
    public async Task An_update_that_closed_Claude_isnt_told_while_it_is_muted_and_no_name_is_saved()
    {
        var model = await Loaded();
        Assert.True(model.MayTellOfUpdate(Provider.Claude));
        model.TellsOfClaude = false;
        Assert.False(model.MayTellOfUpdate(Provider.Claude));
        await model.Saved;
        Assert.Equal([null, HeldBy.Muted], backend.Notices.Select(n => n.Held));
        Assert.All(backend.Notices, n => Assert.Equal((null, "It was closed for the update."), (n.Account, n.Text)));
    }

    [Fact]
    public async Task Nothing_is_kept_while_the_list_is_off_and_what_was_there_stays()
    {
        var model = await Loaded();
        await Read(model, Five(4));
        model.KeepNotices = false;
        await Read(model, Five(0));
        Assert.True(await MayTell(model, "Claude waits for you", "x", Session(model)));
        Assert.Equal((2, 1), (told.Count, backend.Notices.Count));
        Assert.Contains("turned off", (await List(model)).Note);
    }

    [Fact]
    public async Task A_notification_comes_even_when_it_cant_be_added_and_Settings_say_so()
    {
        var model = await Loaded();
        backend.NoticesProblem = new IOException("The disk is full.");
        await Read(model, Five(4));
        Assert.Single(told);
        await Until(() => model.NoticesProblem.Length > 0);
        backend.NoticesProblem = null;
        await Read(model, Five(0));
        await Until(() => model.NoticesProblem.Length == 0);
    }

    [Fact]
    public async Task A_list_that_fails_to_load_again_keeps_nothing_from_being_told_saved_or_deleted()
    {
        var model = await Loaded();
        model.NoticesChanged += () => throw new InvalidOperationException();
        await Read(model, Five(4));
        Assert.Single(told);
        Assert.Equal("", model.NoticesProblem);
        await model.RemoveNoticesAsync(new HashSet<Guid> { Assert.Single(backend.Notices).Id });
        Assert.Empty(backend.Notices);
    }

    [Fact]
    public async Task A_notification_comes_while_the_list_is_still_being_saved_and_that_is_finished_on_quitting()
    {
        var model = await Loaded();
        using ManualResetEventSlim free = new(), saving = new();
        backend.SavingNotices = () => { saving.Set(); free.Wait(TimeSpan.FromSeconds(30)); };
        backend.Limits["work"] = [Five(4)];
        clock.Now += TimeSpan.FromMinutes(2);
        await model.RefreshOneAsync(model.Rows.Single(r => r.Name == "work"));
        Assert.Single(told);
        Assert.Empty(backend.Notices);
        // What is read or deleted now comes after it.
        var list = model.LoadNoticesAsync();
        Assert.False(list.IsCompleted);
        Assert.True(saving.Wait(TimeSpan.FromSeconds(30)));
        // A thread of its own, because quitting doesn't wait long, and the shared ones can all be busy.
        new Thread(() => { Thread.Sleep(100); free.Set(); }) { IsBackground = true }.Start();
        model.Quit();
        Assert.Single(backend.Notices);
        Assert.Single((await list).Notices);
    }

    [Fact]
    public async Task Quitting_doesnt_wait_for_a_file_that_stays_held()
    {
        var model = await Loaded();
        using var free = new ManualResetEventSlim();
        backend.SavingNotices = () => free.Wait(TimeSpan.FromSeconds(60));
        model.MayTell("Claude waits for you", "x", [Session(model)]);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        model.Quit();
        Assert.InRange(watch.Elapsed, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(20));
        free.Set();
        await model.Saved;
    }

    [Fact]
    public async Task One_that_is_deleted_while_it_is_being_saved_doesnt_come_back()
    {
        var model = await Loaded();
        await Read(model, Five(4));
        var first = backend.Notices[0].Id;
        model.MayTellOfUpdate(Provider.Claude);
        await model.RemoveNoticesAsync(new HashSet<Guid> { first });
        Assert.Equal(NoticeKind.ClaudeUpdate, Assert.Single(backend.Notices).Kind);
    }

    [Fact]
    public async Task The_file_has_neither_the_name_nor_the_folder_of_an_account_and_the_list_has_the_name_of_now()
    {
        var model = await Loaded();
        await Read(model, Five(4));
        await MayTell(model, "Claude waits for you", "x", Session(model));
        var row = model.Rows.Single(r => r.Name == "work");
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            new PastNotices(folder).Add(backend.Notices, clock.Now);
            var file = File.ReadAllText(Path.Combine(folder, "notices.jsonl"));
            Assert.Contains("5-hour limit", file);
            Assert.DoesNotContain("work", file);
            Assert.DoesNotContain("DataDir", file);
            Assert.DoesNotContain(System.Text.Json.JsonSerializer.Serialize(row.Account.DataDir ?? "no folder").Trim('"'), file);
        }
        finally { Directory.Delete(folder, true); }
        Assert.All((await List(model)).Rows, r => Assert.StartsWith("work", r.Text));
        // Of one that isn't there any more, no old name is shown.
        backend.Notices[0] = backend.Notices[0] with { Account = "0123456789ABCDEF" };
        Assert.StartsWith("An account that was removed: 5-hour limit", (await List(model)).Rows[^1].Text);
    }

    [Fact]
    public async Task The_list_leads_to_the_account_also_without_a_figure_and_says_when_the_account_is_gone()
    {
        var model = await Loaded();
        await Read(model, Five(4));
        var past = await List(model);
        var notice = past.Rows[0].Notice;
        Assert.NotNull((await past.LeadAsync(notice)).Go);
        Assert.NotNull((await past.LeadAsync(notice with { Limit = "Monthly" })).Go);
        Assert.Equal((null, "This account isn’t in the list of accounts any more."), await past.LeadAsync(notice with { Account = "gone" }));
        Assert.Contains("newer version", (await past.LeadAsync(notice with { Kind = "weather" })).Answer);
        Assert.Contains("No update", (await past.LeadAsync(notice with { Kind = NoticeKind.Update })).Answer);
        model.Show(Provider.Claude, false);
        Assert.Contains("hidden under Settings", (await past.LeadAsync(notice)).Answer);
    }

    [Fact]
    public async Task One_about_an_update_of_Claude_leads_to_what_came_of_it_also_while_Claude_is_hidden()
    {
        var model = await Loaded();
        var past = await List(model);
        var notice = new PastNotice(Guid.NewGuid(), Now, NoticeKind.ClaudeUpdate, "t", "");
        Assert.Contains("nothing more", (await past.LeadAsync(notice)).Answer);
        List<string?> changed = [];
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        model.Show(Provider.Claude, false);
        changed.Clear();
        model.ClaudeUpdates.Show(new(2, 0), [], [model.AllRows.Single(r => r.Name == "work").Account], null);
        Assert.Contains(nameof(MainModel.ShowsUpdateOnTop), changed);
        Assert.True(model.ShowsUpdateOnTop);
        Assert.NotNull((await past.LeadAsync(notice)).Go);
        model.Show(Provider.Claude, true);
        Assert.False(model.ShowsUpdateOnTop);
        Assert.NotNull((await past.LeadAsync(notice)).Go);
    }

    [Fact]
    public async Task One_about_an_agent_leads_to_the_session_as_it_is_now_and_never_to_another_window()
    {
        var model = await Loaded(s => s.ShowConversations = true);
        var was = Session(model) with { Process = 7, Started = Now, Terminal = 1 };
        await MayTell(model, "Claude waits for you", "x", was);
        var past = await List(model);
        var notice = past.Rows[0].Notice;
        List<Agent> shown = [];
        backend.ShowingSession = a => { shown.Add(a); return true; };
        // Its window was opened again elsewhere since then.
        backend.Sessions = _ => [was with { Id = "other" }, was with { Terminal = 2 }];
        Assert.NotNull((await past.LeadAsync(notice)).Go);
        Assert.Equal((2, false), (Assert.Single(shown).Terminal, backend.Guessed));
        shown.Clear();
        foreach (var other in new[] { was with { Id = "other" }, was with { Started = Now.AddHours(1) }, was with { Process = 8 } })
        {
            backend.Sessions = _ => [other];
            Assert.Equal((null, "This session isn’t open any more, or has finished long ago."), await past.LeadAsync(notice));
        }
        backend.Sessions = _ => throw new IOException();
        Assert.NotEqual("", (await past.LeadAsync(notice)).Answer);
        Assert.Empty(shown);
        (backend.Sessions, backend.ShowingSession) = (_ => [was], _ => false);
        Assert.Contains("wasn’t found", (await past.LeadAsync(notice)).Answer);
        // After a restart nobody knows which session it was, so it leads to the list of them.
        Assert.NotNull((await past.LeadAsync(notice with { Id = Guid.NewGuid() })).Go);
    }

    [Fact]
    public async Task A_question_of_a_muted_app_makes_no_sound()
    {
        var model = await Loaded(s => s.AgentSound = @"C:\Sounds\bell.wav");
        List<string> played = [];
        model.Sound.Play = played.Add;
        using var input = System.Text.Json.JsonDocument.Parse("""{"command":"dir"}""");
        AskModel Ask(Provider app) => AskModel.Of(new("", "", "Bash", input.RootElement.Clone(), "", "", "default", "", "") { App = app }, () => "work")!;
        model.TellsOfClaude = false;
        model.PlayForQuestion(Ask(Provider.Claude));
        Assert.Empty(played);
        model.PlayForQuestion(Ask(Provider.ChatGpt));
        Assert.Equal([@"C:\Sounds\bell.wav"], played);
    }

    [Fact]
    public async Task What_muting_costs_depends_on_the_list()
    {
        var model = await Loaded();
        Assert.Contains("is in the past notifications", model.MutingNote);
        model.KeepNotices = false;
        Assert.DoesNotContain("is in the past notifications", model.MutingNote);
        Assert.Contains("lost", model.MutingNote);
    }

    [Fact]
    public async Task Days_have_a_heading_each_and_times_read_as_of_now()
    {
        var model = await Loaded();
        PastNotice Of(double hours) => new(Guid.NewGuid(), Now.AddHours(-hours), NoticeKind.Limit, "t", "left.") { App = "claude", Account = "gone", Times = [new("Resets", Now.AddHours(1 - hours)), new("Unheard", Now)] };
        backend.Notices.AddRange([Of(30), Of(20), Of(1), Of(0)]);
        clock.Now = Now;
        var rows = (await List(model)).Rows;
        Assert.Equal(["Today", "", "Yesterday", ""], rows.Select(r => r.Heading));
        Assert.Equal([false, true, false, true], rows.Select(r => r.IsLast));
        Assert.StartsWith("An account that was removed: left. Resets", rows[0].Text);
        // Who only hears a row hears its day too, and why it led nowhere.
        Assert.NotEqual(rows[3].Spoken.Replace(rows[3].Time, ""), rows[3].Spoken);
        Assert.Contains(Wording.At(rows[3].Notice.At, clock.Now), rows[3].Spoken);
        rows[3].Answer = "It is gone.";
        Assert.EndsWith("It is gone.", rows[3].Spoken);
        Assert.Equal("An account that was removed: left. It has reset since.", rows[3].Text);
    }

    [Fact]
    public async Task While_details_are_hidden_a_notification_names_nothing()
    {
        var model = await Loaded();
        await Read(model, Five(4));
        Assert.Equal(("a", "b"), Tray.Shown(model, "a", "b", model.AlertUndetailed));
        model.HideDetails = true;
        Assert.Equal(("OmniGraft", "There is news about an account. Click to see it."), Tray.Shown(model, "Claude usage is low", "work: 4% left", model.AlertUndetailed));
    }

    [Fact]
    public void The_choices_are_saved_and_an_unknown_app_is_left_out()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            Assert.True(new Settings().KeepNotices);
            new Settings { MutedApps = [Provider.ChatGpt, Provider.ChatGpt, (Provider)9], HideDetails = true, KeepNotices = false }.Save(folder);
            var settings = Settings.Load(folder);
            Assert.Equal([Provider.ChatGpt], settings.MutedApps);
            Assert.Equal((true, false), (settings.HideDetails, settings.KeepNotices));
        }
        finally { Directory.Delete(folder, true); }
    }
}
