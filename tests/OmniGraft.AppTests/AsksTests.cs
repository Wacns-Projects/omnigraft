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

    // Without a UI thread, everything is done at once.
    private Asks Made()
    {
        SynchronizationContext.SetSynchronizationContext(null);
        return new(backend, () => accounts, () => true, () => AppTests.Now, default);
    }

    private static Asked Asked(Account account, string session = "s-1", bool isOfApp = false, string tool = "Bash", object? input = null) =>
        new(AskModelTests.Request(tool, input ?? new { command = "dir" }, session: session, home: HookFile.IdOf(account)!.ToLowerInvariant()), 7, isOfApp);

    [Fact]
    public void The_notices_know_what_is_asked_here_and_what_may_still_come()
    {
        var model = new MainModel(new FakeBackend());
        Assert.Equal((model.Asks.IsAsking, model.Asks.MayAsk), (model.AgentAlerts.IsAsking, model.AgentAlerts.MayAsk));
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
