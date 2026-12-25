using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class AsksTests
{
    private static readonly Account Usual = Account.Default(Provider.Claude);
    private static readonly Account Work = new() { Provider = Provider.Claude, Name = "work", DataDir = @"X:\work\app", HomeDir = @"X:\work\home" };
    private readonly FakeBackend backend = new();
    private readonly List<Account> accounts = [Usual, Work];

    private DateTimeOffset now = AppTests.Now;
    private bool shows = true;

    // Without a UI thread, everything is done at once.
    private Asks Made()
    {
        SynchronizationContext.SetSynchronizationContext(null);
        return new(backend, () => accounts, () => shows, () => now, default);
    }

    private static readonly Account OfChatGpt = new() { Provider = Provider.ChatGpt, Name = "work", DataDir = @"X:\gpt\app", HomeDir = @"X:\work\home" };
    private static Agent InTerminal(string id = "s-1") => new(OfChatGpt, id, AgentState.Working, AppTests.Now.AddMinutes(-1)) { Terminal = 5, IsOnScreen = true, IsSure = true };
    private Asked OfCodex(string session = "s-1", int seconds = 30, Task<string>? outcome = null) =>
        new(AskModelTests.OfCodex("dir", session: session, home: HookFile.IdOf(OfChatGpt)!), 0, false) { Until = now.AddSeconds(seconds), Outcome = outcome ?? Task.FromResult("") };

    private Asks MadeForCodex(params Agent[] agents)
    {
        accounts.Add(OfChatGpt);
        backend.Codex.Add(5);
        backend.Sessions = _ => agents;
        return Made();
    }

    [Fact]
    public async Task Codex_is_answered_here_and_shown_as_waiting_meanwhile()
    {
        var chat = new Chat(OfChatGpt, "s-1", @"X:\1", "The report", @"X:\shop", AppTests.Now);
        var other = new Agent(Work, "s-9", AgentState.Working, AppTests.Now);
        using var asks = MadeForCodex(InTerminal() with { Chat = chat });
        var outcome = new TaskCompletionSource<string>();
        var asked = asks.AskAsync(OfCodex(outcome: outcome.Task), default);
        var model = asks.Current!;
        Assert.Equal(("Account: work", "Conversation: The report"), (model.AccountLine, model.ChatLine));
        var seen = asks.WithAsked([other, InTerminal()]);
        // Those that wait come first.
        Assert.Equal(["s-1", "s-9"], seen.Select(a => a.Id));
        Assert.Equal((AgentState.Waiting, AgentState.Working, AppTests.Now), (seen[0].State, seen[0].Otherwise, seen[0].Since));
        Assert.Contains("OmniGraft’s window", seen[0].WaitingFor);
        Assert.True(asks.IsAsking(seen[0]));
        // The account of Claude with the same folder has nothing to do with it.
        Assert.Null(asks.LastOf(Work));
        Assert.Equal("", asks.LastOf(OfChatGpt)!.Value.Problem);
        model.Unlock();
        model.SeenAll();
        model.Allow();
        Assert.Equal(HookDecision.Allow, (await asked).Do);
        Assert.Null(asks.Current);
        Assert.False(model.IsTold);
        outcome.SetResult("");
        for (var i = 0; i < 1000 && !model.IsTold; i++) await Task.Delay(10);
        Assert.StartsWith("Sent.", model.Hint);
        Agent[] after = [other, InTerminal()];
        Assert.Same(after, asks.WithAsked(after));
    }

    [Fact]
    public async Task Codex_is_told_of_only_when_nobody_saw_to_it()
    {
        Agent Waits(int second) => InTerminal() with { State = AgentState.Waiting, Since = AppTests.Now.AddSeconds(second) };
        using var asks = MadeForCodex(InTerminal());
        var asked = asks.AskAsync(OfCodex(), default);
        asks.Current!.HandBack();
        await asked;
        // Codex's own question comes a moment after the window went, and the person is on the way there. A later one is another.
        Assert.True(asks.IsAsking(Waits(3)));
        Assert.False(asks.IsAsking(Waits(60)));
        // Nobody answered in time.
        using var gone = new CancellationTokenSource();
        asked = asks.AskAsync(OfCodex(), gone.Token);
        gone.Cancel();
        await asked;
        Assert.False(asks.IsAsking(Waits(3)));
        // What comes after a yes is something else.
        asked = asks.AskAsync(OfCodex(), default);
        asks.Current!.Unlock();
        asks.Current.Deny();
        await asked;
        Assert.False(asks.IsAsking(Waits(3)));
    }

    [Fact]
    public async Task A_question_goes_when_the_terminal_of_its_session_does()
    {
        // The server of Codex goes on and still waits.
        using var asks = MadeForCodex(InTerminal());
        var asked = asks.AskAsync(OfCodex(), default);
        Assert.NotNull(asks.Current);
        backend.Codex.Clear();
        Assert.Equal(HookAnswer.None, await asked.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Null(asks.Current);
    }

    [Fact]
    public async Task A_terminal_that_closed_before_the_question_came_leaves_none()
    {
        using var asks = MadeForCodex(InTerminal());
        backend.Codex.Clear();
        Assert.Equal(HookAnswer.None, await asks.AskAsync(OfCodex(), default).WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Null(asks.Current);
    }

    [Fact]
    public async Task A_name_that_is_new_in_the_title_is_known_at_the_second_look()
    {
        var looks = 0;
        using var asks = MadeForCodex();
        backend.Sessions = _ => [InTerminal() with { IsOnScreen = ++looks > 1, IsSure = looks > 1 }];
        var asked = asks.AskAsync(OfCodex(), default);
        for (var i = 0; i < 1000 && asks.Current is null; i++) await Task.Delay(10);
        asks.Current!.HandBack();
        await asked;
    }

    [Fact]
    public async Task One_of_Codex_behind_another_question_is_let_go_in_time()
    {
        using var asks = MadeForCodex(InTerminal());
        var first = asks.AskAsync(Asked(Work), default);
        var model = asks.Current!;
        var second = asks.AskAsync(OfCodex(seconds: 11), default);
        Assert.Equal(1, asks.Others);
        now = now.AddSeconds(2);
        Assert.Equal(HookAnswer.None, await second.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Contains("too little time", asks.LastOf(OfChatGpt)!.Value.Problem);
        Assert.Same(model, asks.Current);
        model.HandBack();
        await first;
    }

    [Fact]
    public async Task A_helper_that_asks_after_the_turn_does_not_make_its_session_finish_twice()
    {
        var idle = InTerminal() with { State = AgentState.Idle };
        using var asks = MadeForCodex(idle);
        var asked = asks.AskAsync(OfCodex(), default);
        Assert.Equal((AgentState.Waiting, AgentState.Idle), asks.WithAsked([idle])[0] is var one ? (one.State, one.Otherwise) : default);
        asks.Current!.HandBack();
        await asked;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_answer_right_after_the_terminal_closed_is_not_used(bool isOpen)
    {
        using var asks = MadeForCodex(InTerminal());
        var asked = asks.AskAsync(OfCodex(), default);
        var model = asks.Current!;
        model.Unlock();
        model.SeenAll();
        if (!isOpen) backend.Codex.Clear();
        model.Allow();
        Assert.Equal(isOpen ? HookDecision.Allow : HookDecision.None, (await asked.WaitAsync(TimeSpan.FromSeconds(30))).Do);
        // The window can have gone already, a moment before the answer.
        if (!isOpen && !model.IsAnswered) return;
        for (var i = 0; i < 1000 && !model.IsTold; i++) await Task.Delay(10);
        Assert.StartsWith(isOpen ? "Sent." : "The terminal of this session was closed", model.Hint);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public async Task No_notice_comes_about_what_was_answered_before_the_next_look(bool isAnswered, int count)
    {
        MadeForCodex(InTerminal()).Dispose();
        // It has to end before the moment is over. When this PC was slower, that says nothing, and it is done again with a longer one.
        var moment = TimeSpan.FromSeconds(1);
        while (!await InTime()) Assert.True((moment *= 3) < TimeSpan.FromSeconds(30), "This PC was never in time.");

        async Task<bool> InTime()
        {
            using var asks = Made();
            var told = 0;
            var alerts = new AgentAlerts(backend, () => accounts, () => new(true, false, false, false), default) { IsAsking = asks.IsAsking, MayAsk = asks.MayAsk, WithAsked = asks.WithAsked, Now = () => now, Moment = moment };
            alerts.Told += (_, _, _) => Interlocked.Increment(ref told);
            await alerts.LookAsync();
            using var gone = new CancellationTokenSource();
            var asked = asks.AskAsync(OfCodex(), gone.Token);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await alerts.LookAsync();
            now = now.AddSeconds(1);
            asks.Current!.Unlock();
            if (isAnswered) asks.Current.Deny(); else gone.Cancel();
            await asked;
            if (watch.Elapsed >= moment) return false;
            for (var i = 0; i < 300 && told < count; i++) await Task.Delay(100);
            if (count == 0) await Task.Delay(moment + TimeSpan.FromSeconds(1));
            Assert.Equal(count, told);
            return true;
        }
    }

    [Theory]
    [InlineData(true, false, "terminal")]
    [InlineData(false, true, "Show conversations")]
    // Only the likeliest one: its own terminal may be closed, and another one open.
    [InlineData(true, true, "terminal", false)]
    public async Task Codex_asks_by_itself_when_no_terminal_is_known(bool isShown, bool isOnScreen, string why, bool isSure = true)
    {
        shows = isShown;
        using var asks = MadeForCodex(InTerminal() with { IsOnScreen = isOnScreen, IsSure = isSure });
        Assert.Equal(HookAnswer.None, await asks.AskAsync(OfCodex(), default));
        Assert.Null(asks.Current);
        Assert.Contains(why, asks.LastOf(OfChatGpt)!.Value.Problem);
    }

    [Fact]
    public async Task A_new_session_of_Codex_is_found_a_moment_later_and_not_asked_about_in_its_own_window()
    {
        var looks = 0;
        using var asks = MadeForCodex();
        backend.Sessions = _ => ++looks < 3 ? [] : [InTerminal()];
        var asked = asks.AskAsync(OfCodex(), default);
        for (var i = 0; i < 1000 && asks.Current is null; i++) await Task.Delay(10);
        asks.Current!.HandBack();
        await asked;
        backend.Windows["s-1"] = 5;
        backend.InFront = (5, true);
        Assert.Equal(HookAnswer.None, await asks.AskAsync(OfCodex(), default));
        Assert.Contains("using its window", asks.LastOf(OfChatGpt)!.Value.Problem);
    }

    [Fact]
    public async Task One_of_Codex_whose_turn_comes_too_late_is_not_shown()
    {
        using var asks = MadeForCodex(InTerminal(), InTerminal("s-2"), InTerminal("s-3"));
        var (first, second, third) = (asks.AskAsync(OfCodex(), default), asks.AskAsync(OfCodex("s-2"), default), asks.AskAsync(OfCodex("s-3", 60), default));
        var model = asks.Current!;
        Assert.Equal(2, asks.Others);
        now = now.AddSeconds(21);
        // The one on screen stays, however little time is left.
        var fourth = asks.AskAsync(OfCodex(), default);
        Assert.Same(model, asks.Current);
        model.HandBack();
        await first;
        Assert.Equal(HookAnswer.None, await second);
        Assert.Contains("too little time", asks.LastOf(OfChatGpt)!.Value.Problem);
        Assert.Equal(1, asks.Others);
        Assert.NotNull(asks.Current);
        Assert.Equal("", asks.Current!.SeveralLine);
        asks.Current.HandBack();
        await third;
        asks.Current!.HandBack();
        await fourth;
        Assert.Equal(HookAnswer.None, await asks.AskAsync(OfCodex(seconds: 5), default));
        Assert.Null(asks.Current);
    }

    private static Asked Asked(Account account, string session = "s-1", bool isOfApp = false, string tool = "Bash", object? input = null) =>
        new(AskModelTests.Request(tool, input ?? new { command = "dir" }, session: session, home: HookFile.IdOf(account)!.ToLowerInvariant()), 7, isOfApp);

    [Fact]
    public void The_notices_know_what_is_asked_here_and_what_may_still_come()
    {
        var model = new MainModel(new FakeBackend());
        Assert.Equal((model.Asks.IsAsking, model.Asks.MayAsk, model.Asks.WithAsked), (model.AgentAlerts.IsAsking, model.AgentAlerts.MayAsk, model.AgentAlerts.WithAsked));
        Assert.Equal(model.Asks.WithAsked, model.Agents().WithAsked);
    }

    [Fact]
    public async Task Questions_come_one_after_the_other()
    {
        using var asks = Made();
        var changes = 0;
        asks.Changed += () => changes++;
        var (first, second) = (asks.AskAsync(Asked(Work), default), asks.AskAsync(Asked(Work, "s-2"), default));
        Assert.Equal(1, asks.Others);
        var current = asks.Current!;
        Assert.Equal("Account: work", current.AccountLine);
        Assert.True(asks.IsAsking(new(Work, "s-1", AgentState.Waiting, AppTests.Now)));
        Assert.False(asks.IsAsking(new(Usual, "s-1", AgentState.Waiting, AppTests.Now)));
        current.Unlock();
        current.Deny();
        Assert.Equal(HookDecision.Deny, (await first).Do);
        Assert.NotSame(current, asks.Current);
        asks.Current!.HandBack();
        Assert.Equal(HookAnswer.None, await second);
        Assert.Null(asks.Current);
        Assert.Equal(4, changes);
        Assert.Equal((AppTests.Now, ""), asks.LastOf(Work));
        Assert.Null(asks.LastOf(Usual));
    }

    [Fact]
    public async Task A_question_that_ended_elsewhere_leaves()
    {
        using var asks = Made();
        using var gone = new CancellationTokenSource();
        var asked = asks.AskAsync(Asked(Work), gone.Token);
        Assert.NotNull(asks.Current);
        gone.Cancel();
        Assert.Equal(HookAnswer.None, await asked);
        Assert.Null(asks.Current);
    }

    [Fact]
    public async Task Whoever_looks_at_the_session_is_not_asked_twice()
    {
        backend.Windows["s-1"] = 5;
        backend.Windows["s-2"] = 5;
        backend.InFront = (5, true);
        using var asks = Made();
        Assert.Equal(HookAnswer.None, await asks.AskAsync(Asked(Work), default));
        Assert.Contains("window", asks.LastOf(Work)!.Value.Problem);
        // Nobody is at the PC.
        backend.InFront = (5, false);
        var asked = asks.AskAsync(Asked(Work), default);
        asks.Current!.HandBack();
        await asked;
        // Another session is in the same window, and may be the one on screen.
        backend.InFront = (5, true);
        backend.Sessions = _ => [new(Work, "s-2", AgentState.Working, AppTests.Now)];
        asked = asks.AskAsync(Asked(Work), default);
        asks.Current!.HandBack();
        await asked;
    }

    [Fact]
    public async Task What_cannot_be_shown_is_handed_back()
    {
        using var asks = Made();
        Assert.Equal(HookAnswer.None, await asks.AskAsync(Asked(Work, tool: "ExitPlanMode", input: new { }), default));
        Assert.Contains("in full", asks.LastOf(Work)!.Value.Problem);
        accounts.Remove(Work);
        Assert.Equal(HookAnswer.None, await asks.AskAsync(Asked(Work), default));
        Assert.Null(asks.Current);
    }

    [Fact]
    public async Task The_Claude_app_does_not_say_which_account_asks()
    {
        using var asks = Made();
        async Task<string> Line(Account account, bool isOfApp)
        {
            var asked = asks.AskAsync(Asked(account, isOfApp: isOfApp), default);
            var line = asks.Current!.AccountLine;
            asks.Current.HandBack();
            await asked;
            return line;
        }
        Assert.Contains("doesn’t say which", await Line(Usual, true));
        Assert.Equal("Account: Default", await Line(Usual, false));
        Assert.Equal("Account: work", await Line(Work, true));
        accounts.Remove(Work);
        Assert.Equal("Account: Default", await Line(Usual, true));
    }

    [Fact]
    public async Task Only_the_wait_that_was_dealt_with_counts_as_seen_to()
    {
        using var asks = Made();
        Agent Waits(int second) => new(Work, "s-1", AgentState.Waiting, AppTests.Now.AddSeconds(second));
        var asked = asks.AskAsync(Asked(Work), default);
        asks.Current!.HandBack();
        await asked;
        Assert.True(asks.IsAsking(Waits(-10)));
        Assert.False(asks.IsAsking(Waits(1)));
        // Its time ran out, and nobody saw to it.
        using var other = Made();
        using var gone = new CancellationTokenSource();
        asked = other.AskAsync(Asked(Work), gone.Token);
        gone.Cancel();
        await asked;
        Assert.False(other.IsAsking(Waits(-10)));
    }

    [Fact]
    public async Task Listening_begins_once_the_settings_can_be_read_and_not_during_an_update()
    {
        backend.Hooks["work"] = new(HookState.Unreadable, "Broken");
        using var asks = Made();
        await asks.StartAsync("OmniGraft.Test." + Guid.NewGuid().ToString("N"));
        var agent = new Agent(Work, "s-1", AgentState.Waiting, AppTests.Now);
        Assert.False(asks.MayAsk(agent));
        backend.Hooks["work"] = new(HookState.On);
        await asks.StartAsync();
        Assert.True(asks.MayAsk(agent));
        asks.Stop();
        await asks.StartAsync();
        Assert.False(asks.MayAsk(agent));
        await asks.StartAgainAsync();
        Assert.True(asks.MayAsk(agent));
    }

    [Fact]
    public async Task Each_session_is_remembered_and_several_questions_of_one_are_said()
    {
        using var asks = Made();
        Agent Waits(string session) => new(Work, session, AgentState.Waiting, AppTests.Now.AddSeconds(-10));
        var (first, second) = (asks.AskAsync(Asked(Work), default), asks.AskAsync(Asked(Work, "s-2"), default));
        Assert.Equal("", asks.Current!.SeveralLine);
        asks.Current.HandBack();
        await first;
        asks.Current!.HandBack();
        await second;
        Assert.True(asks.IsAsking(Waits("s-1")) && asks.IsAsking(Waits("s-2")));
        (first, second) = (asks.AskAsync(Asked(Work), default), asks.AskAsync(Asked(Work), default));
        foreach (var asked in new[] { first, second }) { Assert.Contains("several", asks.Current!.SeveralLine); asks.Current.HandBack(); await asked; }
    }

    [Fact]
    public async Task A_plan_that_could_not_be_approved_still_waits()
    {
        using var asks = Made();
        var asked = asks.AskAsync(Asked(Work, tool: "ExitPlanMode", input: new { plan = "x", planFilePath = @"X:\gone.md" }), default);
        var model = asks.Current!;
        model.Unlock();
        model.SeenAll();
        model.Allow();
        Assert.Equal(HookAnswer.None, await asked);
        Assert.False(asks.IsAsking(new(Work, "s-1", AgentState.Waiting, AppTests.Now.AddSeconds(-10))));
    }
}
