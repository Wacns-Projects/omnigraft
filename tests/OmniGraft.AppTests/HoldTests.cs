using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class HoldTests
{
    private static readonly Account Work = new() { Provider = Provider.Claude, Name = "work", DataDir = @"X:\work\app", HomeDir = @"X:\work\home" };
    private DateTimeOffset now = AppTests.Now;
    private string? low = "Weekly: 8% left.";
    private readonly List<Account> accounts = [Work];

    private Asks Made()
    {
        SynchronizationContext.SetSynchronizationContext(null);
        return new(new FakeBackend(), () => accounts, () => true, () => now, default) { LowOf = _ => low };
    }
    private Asked Helper(string session = "s-1", bool isOfApp = false, Account? account = null) =>
        new(AskModelTests.Request("Agent", new { description = "Find it", prompt = new string('x', 500), subagent_type = "Explore" }, session: session, home: HookFile.IdOf(account ?? Work)!) with { Holds = true }, 7, isOfApp) { Until = now.AddSeconds(30) };

    [Fact]
    public async Task One_answer_counts_for_all_helpers_of_a_session_for_a_while()
    {
        using var asks = Made();
        var (first, second, other) = (asks.AskAsync(Helper(), default), asks.AskAsync(Helper(), default), asks.AskAsync(Helper("s-2"), default));
        Assert.Equal(2, asks.All.Count());
        var model = asks.Current!;
        Assert.Equal(("Claude wants to start a helper agent", "Weekly: 8% left.", false, AskKind.Hold), (model.Title, model.LowLine, model.HasBack, model.Kind));
        Assert.Equal(["Task", "Kind of helper"], model.Fields.Select(f => f.Name));
        Assert.EndsWith("…", model.Fields[0].Text);
        Assert.Contains("starts by itself in 30 seconds", model.Footer);
        Assert.False(model.CanDeny);
        model.Unlock();
        model.Deny();
        Assert.Equal((HookDecision.Deny, HookDecision.Deny), ((await first).Do, (await second).Do));
        Assert.Contains("held this helper agent back", (await first).Say);
        Assert.False(other.IsCompleted);
        asks.Current!.HandBack();
        Assert.Equal(HookDecision.None, (await other).Do);
        Assert.Null(asks.Current);

        now = now.AddMinutes(9);
        Assert.Equal(HookDecision.Deny, (await asks.AskAsync(Helper(), default)).Do);
        now = now.AddMinutes(2);
        var again = asks.AskAsync(Helper(), default);
        Assert.NotNull(asks.Current);
        asks.Current!.HandBack();
        Assert.Equal(HookDecision.None, (await again).Do);
        // No answer decides nothing about the next one.
        var next = asks.AskAsync(Helper(), default);
        Assert.NotNull(asks.Current);
        asks.Current!.Unlock();
        asks.Current!.Deny();
        Assert.Equal(HookDecision.Deny, (await next).Do);
    }

    [Fact]
    public async Task Behind_another_question_a_helper_does_not_wait_unseen()
    {
        using var asks = Made();
        var other = asks.AskAsync(new(AskModelTests.Request("Bash", new { command = "ls" }, session: "s-9", home: HookFile.IdOf(Work)!), 7, false), default);
        Assert.NotNull(asks.Current);
        Assert.Equal(HookDecision.None, (await asks.AskAsync(Helper(), default).WaitAsync(TimeSpan.FromSeconds(5))).Do);
        Assert.Equal(AskKind.Permission, Assert.Single(asks.All).Kind);
        asks.Current!.HandBack();
        await other;
        var asked = asks.AskAsync(Helper(), default);
        Assert.Equal(AskKind.Hold, asks.Current!.Kind);
        asks.Current!.HandBack();
        await asked;
    }

    [Fact]
    public async Task Nothing_is_asked_with_enough_left_or_when_the_account_is_not_sure()
    {
        using var asks = Made();
        low = null;
        Assert.Equal(HookAnswer.None, await asks.AskAsync(Helper(), default));
        low = "Weekly: 8% left.";
        // The Claude app keeps the sessions of all its accounts in the usual folder.
        var usual = Account.Default(Provider.Claude);
        accounts.Add(usual);
        Assert.Equal(HookAnswer.None, await asks.AskAsync(Helper(isOfApp: true, account: usual), default));
        Assert.Null(asks.Current);
        Assert.Null(asks.LastOf(Work));
    }

    [Fact]
    public async Task A_helper_starts_when_the_command_gives_up()
    {
        using var asks = Made();
        using var gone = new CancellationTokenSource();
        var asked = asks.AskAsync(Helper(), gone.Token);
        Assert.NotNull(asks.Current);
        gone.Cancel();
        Assert.Equal(HookDecision.None, (await asked).Do);
        Assert.Null(asks.Current);
    }

    [Fact]
    public async Task Only_known_figures_below_the_level_count()
    {
        SynchronizationContext.SetSynchronizationContext(new OneThread());
        var model = new MainModel(new FakeBackend(), () => now);
        await model.LoadAsync();
        var row = model.AllRows.First(r => r.Account.Provider == Provider.Claude);
        (row.RawLimits, row.LastSuccess, row.Stopped) = ([new("Weekly", 8, now.AddDays(2), TimeSpan.FromDays(7)), new("5-hour", 70, now.AddHours(2), TimeSpan.FromHours(5))], now, null);
        Assert.Null(model.LowOf(row.Account));
        model.HoldAgentsBelow = 10;
        Assert.StartsWith("Weekly: 8% left. Read ", model.LowOf(row.Account));
        row.RawLimits = [new("Weekly", 10, now.AddDays(2), TimeSpan.FromDays(7))];
        Assert.Null(model.LowOf(row.Account));
        row.RawLimits = [new("Weekly", 8, now.AddDays(2), TimeSpan.FromDays(7))];
        row.LastSuccess = now.AddHours(-7);
        Assert.Null(model.LowOf(row.Account));
        row.LastSuccess = null;
        Assert.Null(model.LowOf(row.Account));
    }
}
