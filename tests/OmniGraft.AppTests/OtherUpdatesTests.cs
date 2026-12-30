using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>Accounts of ChatGPT and Antigravity that an update closed, and the warning before one does.</summary>
public sealed class OtherUpdatesTests
{
    private static readonly Version Old = new(2, 42, 0), New = new(2, 43, 1);

    private readonly FakeBackend backend = new() { Antigravity = true, HasChatGpt = true, OtherInstalled = Old };
    private readonly Clock clock = new();
    private readonly MainModel model;
    private readonly Dictionary<AppMain, TaskCompletionSource<DateTimeOffset?>> ends = [];
    private readonly List<(double After, Action What)> plan = [];
    private readonly List<(string Name, double After)> launched = [];
    private readonly List<string> told = [];
    private int numbers = 100;
    private DateTimeOffset begun;

    public OtherUpdatesTests()
    {
        SynchronizationContext.SetSynchronizationContext(new OneThread());
        model = new(backend, () => clock.Now);
        foreach (var its in model.Followers)
        {
            its.Told += () => told.Add(its.Text);
            its.Wait = Pass;
        }
        backend.Processes = () => backend.Mains.Values.Select(m => m.Id).Order().ToList();
        backend.Ending = (main, cancel) =>
        {
            var end = new TaskCompletionSource<DateTimeOffset?>();
            cancel.Register(() => end.TrySetCanceled());
            return (ends[main] = end).Task;
        };
        backend.Launching = account => { launched.Add((account.Name, (clock.Now - begun).TotalSeconds)); Start(account.Name, New); };
    }

    private async Task Pass(TimeSpan time, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        clock.Now += time;
        foreach (var due in plan.Where(p => p.After <= (clock.Now - begun).TotalSeconds).ToList()) { plan.Remove(due); due.What(); }
        await Task.Yield();
    }

    private void Start(string name, Version version) { backend.Mains[name] = new(++numbers, clock.Now, version); backend.Open.Add(name); }
    private void End(string name) { backend.Open.Remove(name); if (backend.Mains.Remove(name, out var main)) ends[main].SetResult(clock.Now); }

    private async Task Opened(params string[] names)
    {
        await model.LoadAsync();
        foreach (var name in names) Start(name, Old);
        await model.PollAsync();
        clock.Now += TimeSpan.FromHours(1);
        begun = clock.Now;
    }

    private async Task Settle(Provider app)
    {
        await Task.Delay(50);
        await model.FollowerOf(app)!.Settled.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task AnAccountOfAntigravityOpensAgainOnceTheUsualOneIsBack()
    {
        // The usual accounts share a name here, so the extra one is alone and the usual one comes as a stray.
        await Opened("agy");
        plan.Add((15, () => backend.OtherInstalled = New));
        plan.Add((17, () => Start("default", New)));
        End("agy");
        await Settle(Provider.Antigravity);
        Assert.Equal("agy", Assert.Single(launched).Name);
        Assert.InRange(launched[0].After, 17, 35);
        Assert.Equal(["Antigravity was updated to 2.43.1. “agy” is open again. Your main Antigravity opened too."], told);
    }

    [Fact]
    public async Task WithoutTheUsualOneItIsOnlyOffered()
    {
        await Opened("agy");
        plan.Add((15, () => backend.OtherInstalled = New));
        End("agy");
        await Settle(Provider.Antigravity);
        Assert.Empty(launched);
        Assert.Equal(["Antigravity was updated, which closed “agy”."], told);
        Assert.True(model.FollowerOf(Provider.Antigravity)!.CanOpenAgain);
    }

    [Fact]
    public async Task AUsualOneThatThePersonOpensSaysNothingAboutTheUpdate()
    {
        await Opened("agy");
        plan.Add((15, () => backend.OtherInstalled = New));
        plan.Add((30, () => { model.FollowerOf(Provider.Antigravity)!.OpensByHand(Account.Default(Provider.Antigravity)); Start("default", New); }));
        End("agy");
        await Settle(Provider.Antigravity);
        Assert.Empty(launched);
        Assert.True(model.FollowerOf(Provider.Antigravity)!.CanOpenAgain);
    }

    [Fact]
    public async Task ANoteThatIsThereMovesOverTheListWhenItsAppIsHidden()
    {
        await model.LoadAsync();
        var its = model.FollowerOf(Provider.Antigravity)!;
        its.Show(New, [], [model.Rows.Single(r => r.Name == "agy").Account], null);
        Assert.False(its.IsOnTop || model.ShowsUpdateOnTop);
        model.Show(Provider.Antigravity, false);
        Assert.True(its.IsOnTop && model.ShowsUpdateOnTop);
        Assert.False(model.ClaudeUpdates.IsOnTop);
    }

    [Fact]
    public async Task AccountsAreNoticedForTheWarningThoughNothingIsOpenedAgain()
    {
        await model.LoadAsync();
        model.ReopenAfterUpdate = false;
        await model.NoticeOpenAsync();
        foreach (var name in new[] { "default", "agy" }) Start(name, Old);
        backend.WaitingVersions[Provider.Antigravity] = New;
        backend.AtWork.Add("agy");
        await model.NoticeOpenAsync();
        await model.LookForWaitingAsync();
        Assert.NotEqual("", Group.Caution);
    }

    [Fact]
    public async Task AnOrdinaryEndOfAntigravityOpensNothing()
    {
        await Opened("agy");
        End("agy");
        await Settle(Provider.Antigravity);
        Assert.Empty(launched);
        Assert.Empty(told);
    }

    [Fact]
    public async Task AnAccountOfChatGptOpensAgainAfterItsUpdate()
    {
        backend.ChatGpts["studio"] = null!;
        await Opened("studio");
        backend.InstallTimes = () => [begun];
        plan.Add((5, () => backend.OtherInstalled = New));
        End("studio");
        await Settle(Provider.ChatGpt);
        Assert.Equal("studio", Assert.Single(launched).Name);
        Assert.InRange(launched[0].After, 30, 45);
        Assert.Equal(["ChatGPT was updated to 2.43.1. “studio” is open again."], told);
    }

    private AppGroup Group => model.Groups.Single(g => g.Provider == Provider.Antigravity);

    [Fact]
    public async Task AWaitingUpdateWarnsOnceWhileAnotherAccountIsAtWork()
    {
        await model.LoadAsync();
        var cautions = new List<string>();
        model.Cautioned += group => cautions.Add(group.Caution);
        backend.Open.UnionWith(["default", "agy"]);
        backend.AtWork.Add("agy");
        await model.PollAsync();
        await model.LookForWaitingAsync();
        Assert.Equal("", Group.Caution);
        backend.WaitingVersions[Provider.Antigravity] = New;
        await model.LookForWaitingAsync();
        await model.LookForWaitingAsync();
        const string caution = "An update of Antigravity is waiting. Don’t install it yet: it closes every open account, and “agy” is still at work.";
        Assert.Equal(caution, Group.Caution);
        Assert.Equal([caution], cautions);
        backend.AtWork.Clear();
        await model.LookForWaitingAsync();
        Assert.Equal("", Group.Caution);
        // Alone, only the account itself is closed, and whoever clicks there sees that it works.
        backend.AtWork.Add("agy");
        backend.Open.Remove("default");
        await model.PollAsync();
        await model.LookForWaitingAsync();
        Assert.Equal("", Group.Caution);
    }
}
