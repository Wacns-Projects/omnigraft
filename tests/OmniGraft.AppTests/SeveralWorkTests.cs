using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// What is done with several accounts, without a window.
public sealed class SeveralWorkTests
{
    public SeveralWorkTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    internal static async Task<(FakeBackend Backend, MainModel Model, Func<string[], AccountRow[]> Rows)> Make(params string[] open)
    {
        var backend = new FakeBackend { HasChatGpt = true, ChatGpts = { ["second"] = null } };
        backend.Open.UnionWith(open);
        backend.Launching = a => { backend.Open.Add(a.Name); backend.Windowless.Remove(a.Name); };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        await model.PollAsync();
        model.Several.Wait = () => Task.CompletedTask;
        return (backend, model, names => [.. names.Select(n => model.Rows.Single(r => r.Name == n))]);
    }

    [Fact]
    public async Task Closing_asks_once_about_all_and_says_which_one_stays_open()
    {
        var (backend, model, rows) = await Make("work", "new", "second");
        backend.StaysOpen.Add("work");
        var asked = new List<string>();
        await model.Several.EndAsync(rows(["work", "new", "second"]), restarts: false, q => { asked.Add(q); return true; });
        var question = Assert.Single(asked);
        Assert.StartsWith("Close 3 accounts?\n\nClaude: work, new\nChatGPT: second\n\n", question);
        Assert.Contains("haven’t sent", question);
        Assert.Equal(["work"], backend.Open);
        var answer = model.Several.AnswerIn(SeveralWork.Open);
        Assert.StartsWith("Closed 2 of 3 accounts.\nClaude account work: it is still open.", answer);
        Assert.True(model.Several is { IsIdle: true, HasFailed: true });
        // It stands there and not on top as well.
        Assert.Equal("", model.Message);
    }

    [Fact]
    public async Task Without_a_yes_nothing_is_closed()
    {
        var (backend, model, rows) = await Make("work", "new");
        await model.Several.EndAsync(rows(["work", "new"]), restarts: true, _ => false);
        Assert.Empty(backend.Closing);
        Assert.Equal((true, ""), (model.Several.IsIdle, model.Several.Newest));
    }

    [Fact]
    public async Task Only_an_account_that_has_ended_is_started_again()
    {
        var (backend, model, rows) = await Make("work", "new", "second");
        backend.StaysOpen.Add("work");
        backend.Lingers.Add("new");
        var started = new List<string>();
        var usual = backend.Launching!;
        backend.Launching = a => { started.Add(a.Name); usual(a); };
        await model.Several.EndAsync(rows(["work", "new", "second"]), restarts: true, _ => true);
        Assert.Equal(["second"], started);
        var lines = model.Several.Newest.Split('\n');
        Assert.Equal(3, lines.Length);
        Assert.Equal("Restarted 1 of 3 accounts.", lines[0]);
        Assert.EndsWith("It wasn’t started again.", lines[1]);
        Assert.Equal("Claude account new: it is still open, so it wasn’t started again.", lines[2]);
    }

    [Fact]
    public async Task When_Windows_does_not_say_what_is_open_nothing_is_started()
    {
        var (backend, model, rows) = await Make("work");
        backend.Launching = _ => throw new InvalidOperationException("It was started.");
        await model.Several.EndAsync(rows(["work"]), restarts: true, _ => { backend.OpenProblem = new GraftException("no answer"); return true; });
        Assert.Contains("doesn’t say whether it has closed", model.Several.Newest);
        // One account says it in the list too.
        Assert.Contains("doesn’t say whether it has closed", rows(["work"])[0].Opened);
    }

    [Fact]
    public async Task The_question_tells_of_agents_and_of_accounts_that_stay()
    {
        var (backend, model, rows) = await Make("work", "Default");
        var work = rows(["work"])[0];
        Agent One(Account of, string id, AgentState state) => new(of, id, state, null);
        backend.Sessions = _ => [One(work.Account, "a", AgentState.Working), One(work.Account, "b", AgentState.Waiting), One(work.Account, "c", AgentState.Idle), One(Account.Default(Provider.Claude), "d", AgentState.Working)];
        Assert.Equal(2, await model.SessionsAsync([work]));
        backend.Sessions = _ => throw new IOException("in use");
        Assert.Equal(0, await model.SessionsAsync([work]));
        var question = SeveralWork.Question([work], false, 2, [model.Rows.First()]);
        Assert.StartsWith("Close Claude account work?", question);
        Assert.Contains("2 agents are at work or wait", question);
        Assert.Contains("The Claude default account stays open. Close an app’s own account in its own window.", question);
    }

    [Fact]
    public async Task A_second_thing_waits_for_nobody_and_does_nothing()
    {
        var (backend, model, rows) = await Make("work", "new");
        var goes = new TaskCompletionSource<bool>();
        backend.Sessions = _ => { goes.Task.Wait(); return []; };
        var asked = 0;
        var first = model.Several.EndAsync(rows(["work"]), false, _ => { asked++; return true; });
        await model.Several.EndAsync(rows(["work", "new"]), false, _ => { asked++; return true; });
        await model.Several.RemoveAsync(rows(["new"]));
        goes.SetResult(true);
        await first;
        Assert.Equal(1, asked);
        Assert.Equal(["work"], backend.Closing);
    }

    [Fact]
    public async Task Usage_is_read_one_after_another_and_not_twice_in_a_minute()
    {
        var (backend, model, rows) = await Make();
        backend.Reads.Clear();
        backend.Slow = new();
        var reading = model.Several.RefreshAsync(rows(["work", "second"]));
        for (var i = 0; backend.Reads.Count == 0; i++) { Assert.True(i < 1500, "The first one was never read."); await Task.Delay(20); }
        // Time enough to read the second one too early.
        await Task.Delay(100);
        Assert.Equal(["work"], backend.Reads);
        backend.Slow.SetResult();
        await reading;
        Assert.Equal(["work", "second"], backend.Reads);
        await model.Several.RefreshAsync(rows(["work", "second"]));
        Assert.Equal(["work", "second"], backend.Reads);
        Assert.StartsWith("Refreshed 0 of 2 accounts.\nClaude account work, ChatGPT account second: Checked less than a minute ago.", model.Several.Newest);
    }

    [Fact]
    public async Task Tags_are_added_to_those_an_account_has_and_a_colour_leaves_them()
    {
        var (backend, model, rows) = await Make();
        backend.Tags["work"] = ("Client", "Berlin");
        await model.Several.LabelAsync(rows(["work", "new"]), ["Urgent", "client"], ["BERLIN"], "Teal");
        Assert.Equal(["Client", "Urgent"], rows(["work"])[0].Account.Tags);
        Assert.Equal(["Urgent", "client"], rows(["new"])[0].Account.Tags);
        Assert.All(rows(["work", "new"]), r => Assert.Equal("Teal", r.Account.Colour));
        await model.Several.LabelAsync(rows(["work"]), [], [], "");
        Assert.Null(rows(["work"])[0].Account.Colour);
        backend.TagsProblem = new GraftException("tags.json can’t be read.");
        await model.Several.LabelAsync(rows(["work"]), ["x"], [], "Blue");
        // Nothing of it, or nobody would know which half was saved.
        Assert.Null(rows(["work"])[0].Account.Colour);
        Assert.Contains("tags.json", model.Several.Newest);
    }

    [Fact]
    public async Task Checks_change_only_the_checks()
    {
        var (_, model, rows) = await Make();
        await model.DescribeAsync(rows(["work"])[0], "Client", "mine", false, null, ["Berlin"]);
        await model.MarkAsync(rows(["work"])[0], "AB", "Teal");
        await model.Several.CheckAsync(rows(["work", "second"]), checks: false);
        Assert.All(rows(["work", "second"]), r => Assert.False(r.ChecksUsage));
        Assert.Equal(("mine", "Client,Berlin", "AB", "Teal"), (rows(["work"])[0].Account.Note, string.Join(",", rows(["work"])[0].Account.Tags), rows(["work"])[0].Account.Initials, rows(["work"])[0].Account.Colour));
        // As it is what the store goes by, no tags means that they stay.
        Assert.Equal((null, null), (model.Rows.Single(r => r.Name == "second").Account.Group, model.Rows.Single(r => r.Name == "second").Account.MoreTags));
        Assert.Equal("Usage checks are off for 2 accounts.", model.Several.AnswerIn(SeveralWork.Limits));
    }

    [Fact]
    public async Task Removing_goes_on_after_one_that_fails()
    {
        var (backend, model, rows) = await Make();
        var gone = new List<string>();
        backend.Removing = a => { if (a.Name == "work") throw new GraftException("It is in use."); gone.Add(a.Name); };
        await model.Several.RemoveAsync(rows(["work", "new"]));
        Assert.Equal(["new"], gone);
        Assert.Equal("Removed 1 of 2 accounts. Their files are where they were.\nClaude account work: It is in use.", model.Several.Newest);
        Assert.Equal("", model.Message);
    }

    [Fact]
    public async Task Two_that_are_removed_are_both_gone_though_the_list_is_read_anew_between_them()
    {
        var (backend, model, rows) = await Make();
        backend.ChatGpts["third"] = null;
        await model.LoadAsync();
        backend.Removing = a => backend.ChatGpts.Remove(a.Name);
        await model.Several.RemoveAsync(rows(["second", "third"]));
        Assert.Equal("Removed 2 accounts. Their files are where they were.", model.Several.Newest);
        Assert.DoesNotContain(model.Rows, r => r.Name is "second" or "third");
    }

    [Fact]
    public async Task One_that_left_the_list_meanwhile_is_left_alone()
    {
        var (backend, model, rows) = await Make("work", "second");
        var its = rows(["work", "second"]);
        await model.Several.EndAsync(its, restarts: false, _ => { backend.ChatGpts.Remove("second"); Task.Run(model.LoadAsync).Wait(5000); return true; });
        Assert.Equal(["work"], backend.Closing);
        Assert.EndsWith("ChatGPT account second: it isn’t in the list any more.", model.Several.Newest);
    }

    [Fact]
    public async Task What_the_dialog_leaves_as_it_is_stays_and_the_same_name_in_two_apps_is_two_accounts()
    {
        var backend = new FakeBackend { HasChatGpt = true, ChatGpts = { ["work"] = null } };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var (claude, chatGpt) = (model.Rows.Single(r => r.FullName == "Claude account work"), model.Rows.Single(r => r.FullName == "ChatGPT account work"));
        foreach (var row in new[] { claude, chatGpt }) await model.MarkAsync(row, "AB", "Teal");
        await model.Several.LabelAsync([chatGpt], ["Berlin"], [], null);
        Assert.Equal(("AB", "Teal", "Berlin"), (chatGpt.Account.Initials, chatGpt.Account.Colour, string.Join(",", chatGpt.Account.Tags)));
        await model.Several.LabelAsync([chatGpt], [], [], "");
        Assert.Equal(("AB", null, "Berlin"), (chatGpt.Account.Initials, chatGpt.Account.Colour, string.Join(",", chatGpt.Account.Tags)));
        Assert.Equal(("AB", "Teal", 0), (claude.Account.Initials, claude.Account.Colour, claude.Account.Tags.Count));
    }

    [Fact]
    public async Task The_question_says_that_a_ChatGPT_is_stopped_by_force_only_when_there_is_one()
    {
        var (_, model, rows) = await Make("work", "new", "second");
        string Asks(bool restarts, params string[] names) => SeveralWork.Question(rows(names), restarts, 0, []);
        Assert.EndsWith("You stay signed in.\n\nIf it doesn’t answer within 10 seconds, it is stopped by force.", Asks(false, "second"));
        // It is stopped, so it is started again.
        Assert.EndsWith("You stay signed in.\n\nIf it doesn’t answer within 10 seconds, it is stopped by force.", Asks(true, "second"));
        Assert.EndsWith("\n\nA ChatGPT that doesn’t answer within 10 seconds is stopped by force. A Claude that doesn’t close isn’t started again.", Asks(true, "work", "second"));
        Assert.EndsWith("\n\nA ChatGPT that doesn’t answer within 10 seconds is stopped by force.", Asks(false, "work", "second"));
        Assert.EndsWith("You stay signed in.\n\nOne that doesn’t close isn’t started again.", Asks(true, "work", "new"));
        Assert.EndsWith("You stay signed in.\n\nIf it doesn’t close, it isn’t started again.", Asks(true, "work"));
        Assert.EndsWith("You stay signed in.", Asks(false, "work", "new"));
    }

    /// Reads several at once, which the model expects on one thread, as in the app.
    private static async Task<(FakeBackend Backend, MainModel Model, AccountRow[] Rows)> Shared()
    {
        var backend = new FakeBackend { HasChatGpt = true, ChatGpts = { ["one"] = "team", ["two"] = "team", ["apart"] = "other" } };
        var clock = new Clock();
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        clock.Now = clock.Now.AddMinutes(5);
        backend.Reads.Clear();
        return (backend, model, [.. new[] { "one", "two", "apart" }.Select(n => model.Rows.Single(r => r.Name == n))]);
    }

    [Fact]
    public void Entries_of_one_account_are_read_once_and_all_count() => TokensWindowTests.OnWindowThread(async () =>
    {
        var (backend, model, rows) = await Shared();
        await model.Several.RefreshAsync(rows);
        Assert.Equal(["one", "apart"], backend.Reads);
        Assert.Equal(("Refreshed 3 accounts.", false), (model.Several.Newest, model.Several.HasFailed));
        // Now it is too early for all of them.
        await model.Several.RefreshAsync(rows);
        Assert.Equal(2, backend.Reads.Count);
        Assert.StartsWith("Refreshed 0 of 3 accounts.", model.Several.Newest);
    });

    [Fact]
    public void When_the_reading_for_them_fails_all_entries_of_the_account_say_why() => TokensWindowTests.OnWindowThread(async () =>
    {
        var (backend, model, rows) = await Shared();
        backend.UsageProblems["one"] = new GraftException("The service is away.");
        await model.Several.RefreshAsync(rows);
        Assert.Equal(["one", "apart"], backend.Reads);
        var lines = model.Several.Newest.Split('\n');
        Assert.Equal((2, "Refreshed 1 of 3 accounts."), (lines.Length, lines[0]));
        Assert.StartsWith("ChatGPT account one, ChatGPT account two: ", lines[1]);
        Assert.Contains("The service is away.", lines[1]);
    });

    [Fact]
    public async Task One_that_was_closed_meanwhile_stays_closed()
    {
        var (backend, model, rows) = await Make("work", "second");
        var started = new List<string>();
        var usual = backend.Launching!;
        backend.Launching = a => { started.Add(a.Name); usual(a); };
        await model.Several.EndAsync(rows(["work", "second"]), restarts: true, _ => { backend.Open.Remove("work"); return true; });
        Assert.Equal(["second"], started);
        Assert.Equal(["second"], backend.Closing);
        Assert.Equal("Restarted 1 of 2 accounts.\nClaude account work: it was closed already, so it wasn’t started.", model.Several.Newest);
    }

    [Fact]
    public async Task One_that_leaves_the_list_while_it_closes_is_not_opened_again()
    {
        var (backend, model, rows) = await Make("second");
        var started = new List<string>();
        backend.Launching = a => started.Add(a.Name);
        backend.Lingers.Add("second");
        var row = rows(["second"])[0];
        Func<string>? refused = null;
        model.Several.Wait = async () =>
        {
            // Nobody else may touch it between closing and opening. A command can still take it from the list.
            Assert.True(row.Busy);
            refused = await model.ForgetOneAsync(row);
            backend.Lingers.Clear();
            backend.Open.Remove("second");
            backend.ChatGpts.Remove("second");
        };
        await model.Several.EndAsync([row], restarts: true, _ => true);
        Assert.Contains("being opened or closed", refused?.Invoke());
        Assert.Empty(started);
        Assert.EndsWith("it was closed. It isn’t in the list any more, so it wasn’t started again.", model.Several.Newest);
        Assert.False(row.Busy);
    }

    [Fact]
    public async Task Quitting_finishes_the_account_in_hand_and_leaves_the_others()
    {
        var (backend, model, rows) = await Make("work", "new", "second");
        var (starts, goes) = (new TaskCompletionSource(), new TaskCompletionSource());
        var usual = backend.Launching!;
        backend.Launching = a => { starts.SetResult(); goes.Task.Wait(); usual(a); };
        var work = model.Several.EndAsync(rows(["work", "new", "second"]), restarts: true, _ => true);
        await starts.Task;
        Assert.True(model.Several.HoldsQuit);
        var quit = model.Several.QuitAsync();
        Assert.False(quit.IsCompleted);
        goes.SetResult();
        await quit;
        await work;
        Assert.Equal(["work"], backend.Closing);
        Assert.Equal(["new", "second", "work"], backend.Open.Order());
        Assert.Equal("Restarted 1 of 3 accounts.\nClaude account new, ChatGPT account second: left as it is, because OmniGraft quits.", model.Several.Newest);
        // Nothing begins any more.
        await model.Several.EndAsync(rows(["new"]), restarts: true, _ => true);
        Assert.Equal(["work"], backend.Closing);
    }

    [Fact]
    public async Task Quitting_does_not_wait_for_an_answer_or_for_usage()
    {
        var (backend, model, rows) = await Make("work");
        var quit = Task.CompletedTask;
        // A yes afterwards comes too late.
        await model.Several.EndAsync(rows(["work"]), restarts: true, _ => { quit = model.Several.QuitAsync(); Assert.True(quit.IsCompleted); return true; });
        Assert.Empty(backend.Closing);
        (backend, model, rows) = await Make();
        backend.Slow = new();
        var reading = model.Several.RefreshAsync(rows(["work"]));
        Assert.True(model.Several.QuitAsync().IsCompleted);
        backend.Slow.SetResult();
        await reading;
    }

    [Fact]
    public async Task An_update_waits_until_accounts_are_restarted_and_says_so()
    {
        var (backend, model, rows) = await Make("work");
        backend.NewVersion = "9.0.0";
        await model.CheckForUpdateAsync(asked: true);
        var (starts, goes) = (new TaskCompletionSource(), new TaskCompletionSource());
        var usual = backend.Launching!;
        backend.Launching = a => { starts.SetResult(); goes.Task.Wait(); usual(a); };
        var openAtTheEnd = false;
        model.ReadyToUpdate += () => openAtTheEnd = backend.Open.Contains("work");
        var work = model.Several.EndAsync(rows(["work"]), restarts: true, _ => true);
        await starts.Task;
        var update = model.UpdateAsync();
        await Task.Delay(100);
        Assert.Equal(("OmniGraft is still at work on your accounts, and restarts when that is done.", false, false), (model.UpdateStatus, model.UpdateFailed, backend.Installing));
        goes.SetResult();
        await update;
        await work;
        Assert.Equal((true, true), (backend.Installing, openAtTheEnd));
    }

    [Fact]
    public async Task One_account_says_at_once_that_it_is_being_looked_at()
    {
        var (backend, model, rows) = await Make("work");
        var goes = new TaskCompletionSource();
        backend.Sessions = _ => { goes.Task.Wait(); return []; };
        var row = rows(["work"])[0];
        var asking = model.Several.EndAsync([row], restarts: true, _ => false);
        Assert.Equal("Looking for agents at work…", row.Opened);
        goes.SetResult();
        await asking;
        Assert.Equal(("", null), (row.Opened, model.Several.One));
    }

    [Fact]
    public async Task Quitting_while_an_update_waits_installs_nothing()
    {
        var (backend, model, rows) = await Make("work", "new");
        backend.NewVersion = "9.0.0";
        await model.CheckForUpdateAsync(asked: true);
        var (starts, goes) = (new TaskCompletionSource(), new TaskCompletionSource());
        var usual = backend.Launching!;
        backend.Launching = a => { starts.TrySetResult(); goes.Task.Wait(); usual(a); };
        var (restarts, prepared) = (false, false);
        model.ReadyToUpdate += () => restarts = true;
        backend.Preparing = () => prepared = true;
        var work = model.Several.EndAsync(rows(["work", "new"]), restarts: true, _ => true);
        await starts.Task;
        var update = model.UpdateAsync();
        await Task.Delay(100);
        Assert.StartsWith("OmniGraft is still at work", model.UpdateStatus);
        var quits = model.QuitWhenDoneAsync();
        goes.SetResult();
        await Task.WhenAll(work, update, quits);
        Assert.Equal((false, false, false, ""), (restarts, prepared, backend.Installing, model.Settings.Installing));
        // The one in hand is open again, and the other was left as it was.
        Assert.Equal(["work"], backend.Closing);
        Assert.Contains("work", backend.Open);
    }

    [Theory]
    // While the question is open, and while they wait for their turn.
    [InlineData(false)]
    [InlineData(true)]
    public async Task One_that_was_made_anew_in_the_same_folder_is_another_account(bool waits)
    {
        var (backend, model, rows) = await Make();
        var its = rows(["work", "new"]);
        var gone = new List<string>();
        backend.Removing = a => { gone.Add(a.Name); if (waits) backend.MadeAt["new"] = AppTests.Now; };
        if (!waits)
        {
            backend.MadeAt["work"] = backend.MadeAt["new"] = AppTests.Now;
            await model.LoadAsync();
        }
        await model.Several.RemoveAsync(its);
        Assert.Equal(waits ? ["work"] : [], gone);
        Assert.EndsWith("new: it isn’t in the list any more.", model.Several.Newest);
        // The new one has a row of its own, without anything of the one before.
        Assert.NotSame(its[1], rows(["new"])[0]);
        await model.Several.LabelAsync([its[1]], [], [], "Teal");
        Assert.Null(rows(["new"])[0].Account.Colour);
    }

    [Fact]
    public async Task What_is_done_with_one_account_goes_by_the_one_that_was_shown_too()
    {
        var (backend, model, rows) = await Make("work");
        var shown = rows(["work"])[0];
        var asked = new List<DateTimeOffset>();
        backend.Removing = a => asked.Add(a.Created);
        backend.MadeAt["work"] = AppTests.Now;
        await model.LoadAsync();
        // The store refuses it by this time, as the account there has another.
        await model.RemoveAsync(shown, deleteFiles: false);
        Assert.Equal([default], asked);
        Assert.Equal(default, shown.Account.Created);
        await model.QuitAsync(shown);
        Assert.Contains("work", backend.Open);
        Assert.Equal(("Claude account work isn’t in the list any more, so nothing was done.", true), (model.Message, model.MessageIsError));
    }
}
