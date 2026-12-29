using System.Diagnostics;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>Accounts that an update of Claude closed. "default" is the main one, "work" and "new" are extra ones.</summary>
public sealed partial class ClaudeUpdatesTests
{
    private static readonly Version Old = new(19, 39161, 7, 0), New = new(19, 56994, 1, 0);

    private readonly FakeBackend backend = new() { Claude = new(Old) };
    private readonly Clock clock = new();
    private readonly MainModel model;
    private readonly Dictionary<ClaudeMain, TaskCompletionSource<DateTimeOffset?>> ends = [];
    /// What happens while time passes, by seconds after the update began.
    private readonly List<(double After, Action What)> plan = [];
    private readonly List<(string Name, double After)> launched = [];
    private readonly List<string> told = [];
    private int numbers = 100;
    private Task? byHand;
    private DateTimeOffset begun;

    public ClaudeUpdatesTests()
    {
        SynchronizationContext.SetSynchronizationContext(new OneThread());
        model = new(backend, () => clock.Now);
        model.ClaudeUpdates.Told += () => told.Add(model.ClaudeUpdates.Text);
        model.ClaudeUpdates.Wait = Pass;
        backend.Processes = () => backend.Mains.Values.Select(m => m.Id).Order().ToList();
        backend.Ending = (main, cancel) =>
        {
            var end = new TaskCompletionSource<DateTimeOffset?>();
            cancel.Register(() => end.TrySetCanceled());
            return (ends[main] = end).Task;
        };
        backend.Launching = account => { launched.Add((account.Name, (clock.Now - begun).TotalSeconds)); Start(account.Name, New); };
        // Nobody is asked about accounts that were open together before.
        backend.AsksFirst = "Both have the same person.";
        model.ConfirmOpen = _ => throw new InvalidOperationException("It asked.");
    }

    private ClaudeUpdates Updates => model.ClaudeUpdates;

    private async Task Pass(TimeSpan time, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        clock.Now += time;
        foreach (var due in plan.Where(p => p.After <= (clock.Now - begun).TotalSeconds).ToList()) { plan.Remove(due); due.What(); }
        // What the person does takes real time, and the clock here would be hours ahead of it on a busy PC.
        if (byHand is { } its) { byHand = null; await its; }
        await Task.Yield();
    }

    private void Start(string name, Version? version)
    {
        backend.Mains[name] = new(++numbers, clock.Now, version);
        backend.Open.Add(name);
    }

    private void End(string name)
    {
        backend.Open.Remove(name);
        if (backend.Mains.Remove(name, out var main)) ends[main].SetResult(clock.Now);
    }

    private async Task Opened(params string[] names)
    {
        await model.LoadAsync();
        foreach (var name in names) Start(name, Old);
        await model.PollAsync();
        clock.Now += TimeSpan.FromHours(1);
        begun = clock.Now;
    }

    /// The new version is there some seconds after everything was closed.
    private async Task Update(double installed = 5, bool inLog = true)
    {
        if (inLog) backend.Installs = () => [begun];
        plan.Add((installed, () => backend.Claude = new(New)));
        foreach (var name in backend.Mains.Keys.ToList()) End(name);
        await Settle();
    }

    private async Task Settle()
    {
        await Task.Delay(50);
        await Updates.Settled.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(OneThread.IsHere);
    }

    [Fact]
    public async Task AnAccountThatAnUpdateClosedOpensAgainAndThatIsToldForFiveMinutes()
    {
        await Opened("work");
        await Update();
        var (name, after) = Assert.Single(launched);
        Assert.Equal("work", name);
        Assert.InRange(after, 15, 21);
        Assert.Equal("Claude updated itself to 19.56994.1. “work” is open again.", Updates.Text);
        Assert.Equal([Updates.Text], told);
        Assert.False(Updates.CanOpenAgain || Updates.HasStray);
        Assert.Same(Updates, model.Groups[0].Updates);
        Assert.Null(model.Groups[1].Updates);
        await model.PollAsync();
        Assert.True(model.Rows.Single(r => r.Name == "work").IsOpen);
        clock.Now += TimeSpan.FromMinutes(5);
        model.ShowUsage();
        Assert.Equal("", Updates.Text);
        // The one that opened is watched too, but its version is the new one already.
        begun = clock.Now;
        End("work");
        await Settle();
        Assert.Single(launched);
    }

    [Fact]
    public async Task TwoAccountsWaitForTheMainOneWhichIsLeftToClaude()
    {
        await Opened("default", "work", "new");
        plan.Add((40, () => Start("default", New)));
        await Update();
        Assert.Equal(["work", "new"], launched.Select(l => l.Name));
        Assert.All(launched, l => Assert.InRange(l.After, 40, 50));
        Assert.Equal(["Claude updated itself to 19.56994.1. “work” and “new” are open again."], told);
    }

    [Fact]
    public async Task OneThatSomebodyElseOpenedIsNotOpenedOnceMore()
    {
        await Opened("work", "new");
        plan.Add((9, () => Start("work", New)));
        await Update();
        Assert.Equal(["new"], launched.Select(l => l.Name));
        Assert.Equal("Claude updated itself to 19.56994.1. “work” and “new” are open again.", Updates.Text);
    }

    private void Close(string name, bool here)
    {
        if (here) _ = model.CloseAsync(model.Rows.Single(r => r.Name == name));
        End(name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OneThatCameBackAndIsClosedAgainStaysClosed(bool here)
    {
        await Opened("work");
        plan.Add((8, () => Start("work", New)));
        plan.Add((50, () => Close("work", here)));
        await Update();
        Assert.Empty(launched);
        Assert.Equal(["Claude updated itself to 19.56994.1. “work” is open again."], told);
        Assert.False(Updates.CanOpenAgain);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OneThatIsClosedAgainIsNotOpenedWithTheOthers(bool here)
    {
        await Opened("default", "work", "new");
        plan.Add((20, () => Start("work", New)));
        plan.Add((60, () => Close("work", here)));
        await Update();
        Assert.Equal(["new"], launched.Select(l => l.Name));
        Assert.Equal(["Claude updated itself to 19.56994.1. “new” is open again."], told);
        Assert.False(Updates.CanOpenAgain);
    }

    [Fact]
    public async Task OneThatItOpenedAndThePersonClosedIsNotCalledStillClosed()
    {
        backend.NewIsImported = true;
        await Opened("work", "new");
        plan.Add((50, () => End("work")));
        await Update();
        // The imported one is left to its own tool first.
        Assert.Equal(["work", "new"], launched.Select(l => l.Name));
        Assert.Equal(["Claude updated itself to 19.56994.1. “new” is open again."], told);
        Assert.False(Updates.CanOpenAgain);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatCameOfItIsShownThoughNoAccountOfClaudeFitsTheChoice(bool search)
    {
        await Opened("work");
        if (search) model.Search = "nobody"; else model.Filter = Filter.Open;
        backend.Launching = _ => throw new GraftException("The app is gone.");
        List<bool> shown = [];
        Updates.Told += () => shown.Add(model.ShowsClaudeUpdate);
        await Update();
        await model.PollAsync();
        Assert.Equal(["Claude updated itself and closed “work”."], told);
        var group = model.Groups[0];
        Assert.Equal((true, false), (group.ShowsGroup, group.HasMatch));
        Assert.Equal([true], shown);
        // Then it stands over the list.
        model.Show(Provider.Claude, false);
        Assert.Equal((false, false, true), (group.ShowsGroup, model.ShowsClaudeUpdate, model.ShowsUpdateOnTop));
        model.Show(Provider.Claude, true);
        Assert.True(group.ShowsGroup && model.ShowsClaudeUpdate);
        model.Search = "nobody";
        Updates.Show(New, [], [], null);
        Assert.False(group.ShowsGroup);
    }

    [Theory]
    [InlineData("claude-update")]
    [InlineData("claude-closed")]
    public async Task ThePicturesOfAnUpdateNameOneVersion(string view)
    {
        var demo = new MainModel(Screenshot.Backend(view));
        await demo.LoadAsync();
        await demo.PollAsync();
        Screenshot.ShowUpdate(demo, view);
        Assert.Equal("Version 19.56994.1", demo.Groups[0].Version);
        if (view == "claude-update") Assert.StartsWith("Claude updated itself to 19.56994.1. “work” is open again.", demo.ClaudeUpdates.Text);
        else Assert.DoesNotContain(demo.Rows, r => r.Account.Provider == Provider.Claude && r.IsExtra && r.IsOpen == true);
    }

    [Fact]
    public async Task NothingOpensAfterAnyOtherEnding()
    {
        // The person closed it, or Windows was shut down.
        await Opened("work");
        await Update(inLog: false);
        // The log can't be read.
        Start("work", Old);
        await model.PollAsync();
        backend.Installs = () => null;
        End("work");
        await Settle();
        Assert.Empty(launched);
        Assert.Empty(told);
        Assert.Equal("", Updates.Text);
    }

    [Fact]
    public async Task AFailedUpdateOpensNothing()
    {
        await Opened("work");
        await Update(installed: 100_000);
        Assert.InRange((clock.Now - begun).TotalMinutes, 5, 6);
        Assert.Empty(launched);
        Assert.Empty(told);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatThePersonClosesHereStaysClosed(bool quit)
    {
        await Opened("work");
        backend.Installs = () => [begun];
        backend.Claude = new(New);
        var row = model.Rows.Single(r => r.Name == "work");
        await (quit ? model.QuitAsync(row) : model.CloseAsync(row));
        End("work");
        await Settle();
        Assert.Empty(launched);
    }

    [Fact]
    public async Task OneThatDidNotCloseWhenAskedCountsAgain()
    {
        await Opened("work");
        backend.Stubborn = true;
        await model.CloseAsync(model.Rows.Single(r => r.Name == "work"));
        await Update();
        Assert.Single(launched);
    }

    [Fact]
    public async Task WithTheSettingOffNothingHappens()
    {
        await Opened("work");
        Assert.True(model.ReopenAfterUpdate);
        model.ReopenAfterUpdate = false;
        await Update();
        Assert.Empty(launched);
        Assert.Empty(told);
    }

    [Fact]
    public async Task TheSettingCanBeTurnedOffWhileItWaits()
    {
        await Opened("work");
        plan.Add((8, () => model.ReopenAfterUpdate = false));
        await Update();
        Assert.Empty(launched);
        Assert.Empty(told);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NothingOpensOnceOmniGraftOrWindowsIsEnding(bool windows)
    {
        await Opened("work");
        plan.Add((8, windows ? Updates.Stop : model.Quit));
        await Update();
        Assert.Empty(launched);
        Assert.Empty(told);
    }

    [Fact]
    public async Task WhatAnUpdateClosedWhileThePcWasLockedOpensOnceItIsUnlocked()
    {
        // As on a PC that was locked at five: at nine the extra account updated Claude by itself, and only the main one, closed before, came back.
        backend.NewIsImported = true;
        backend.AsksFirst = null;
        await Opened("new");
        backend.IsLocked = true;
        plan.Add((4, () => Start("default", New)));
        await Update(installed: 3);
        await Updates.OpenWaitingAsync();
        Assert.Empty(launched);
        // Nobody is there to read it.
        Assert.Empty(told);
        clock.Now += TimeSpan.FromHours(12);
        backend.IsLocked = false;
        await Updates.OpenWaitingAsync();
        Assert.Equal("new", Assert.Single(launched).Name);
        Assert.Equal(["Claude updated itself to 19.56994.1. “new” is open again. Your main Claude opened too."], told);
        Assert.Equal((false, true, true), (Updates.CanOpenAgain, Updates.HasStray, Updates.IsIdle));
        // Once.
        End("new");
        await Settle();
        await model.PollAsync();
        await Updates.OpenWaitingAsync();
        Assert.Single(launched);
    }

    [Fact]
    public async Task AnUnlockedPcOpensNothingThatIsOpenRemovedOrNotWantedAnyMore()
    {
        await Opened("work", "new");
        backend.IsLocked = true;
        await Update();
        model.ReopenAfterUpdate = false;
        backend.IsLocked = false;
        await Updates.OpenWaitingAsync();
        Assert.Empty(launched);
        Assert.Equal(["Claude updated itself and closed “work” and “new”."], told);
        Assert.True(Updates.CanOpenAgain);
        await Updates.OpenWaitingAsync();
        Assert.Single(told);
    }

    [Fact]
    public async Task APersonWhoIsQuickerThanTheUnlockingKeepsWhatTheyDid()
    {
        await Opened("work", "new");
        backend.IsLocked = true;
        await Update();
        backend.IsLocked = false;
        Start("work", New);
        backend.Hidden = "new";
        await model.LoadAsync();
        await model.PollAsync();
        await Updates.OpenWaitingAsync();
        Assert.Empty(launched);
        Assert.False(Updates.CanOpenAgain);
    }

    [Fact]
    public async Task AfterUnlockingNothingOpensUnaskedBesideAnAccountWithTheSameConversations()
    {
        await Opened("work");
        backend.IsLocked = true;
        await Update();
        backend.IsLocked = false;
        Start("new", New);
        await model.PollAsync();
        // The test fails if it asks.
        await Updates.OpenWaitingAsync();
        Assert.Empty(launched);
        Assert.Equal(["Claude updated itself and closed “work”. “work” wasn’t opened, because another Claude with some of the same conversations was open."], told);
        Assert.True(Updates.CanOpenAgain);
    }

    /// Its folder would go into the Recycle Bin while it runs.
    [Theory]
    [InlineData(true), InlineData(false)]
    public async Task NothingOpensByItselfWhileErasingIsAskedOrDone(bool afterUnlocking)
    {
        await Opened("work");
        backend.IsLocked = afterUnlocking;
        if (afterUnlocking) await Update();
        backend.IsLocked = false;
        Assert.NotNull(await model.Backup.LookAtEraseAsync());
        Assert.True(model.Backup.HoldsChecks);
        if (afterUnlocking) await Updates.OpenWaitingAsync();
        else
        {
            // The person answers with no after a while, and nothing was opened until then.
            plan.Add((25, () => { Assert.Empty(launched); model.Backup.LetChecks(); }));
            await Update();
            Assert.True(Assert.Single(launched).After >= 25);
            return;
        }
        Assert.Empty(launched);
        model.Backup.LetChecks();
        await Updates.OpenWaitingAsync();
        Assert.Equal("work", Assert.Single(launched).Name);
    }

    [Fact]
    public async Task APcThatIsLockedAgainMeanwhileKeepsTheRestWaiting()
    {
        await Opened("work", "new");
        backend.IsLocked = true;
        await Update();
        backend.IsLocked = false;
        var launch = backend.Launching!;
        backend.Launching = account => { launch(account); backend.IsLocked = true; };
        await Updates.OpenWaitingAsync();
        Assert.Equal(["work"], launched.Select(l => l.Name));
        Assert.Empty(told);
        backend.IsLocked = false;
        await Updates.OpenWaitingAsync();
        Assert.Equal(["work", "new"], launched.Select(l => l.Name));
        Assert.Equal(["Claude updated itself to 19.56994.1. “work” and “new” are open again."], told);
    }

    [Fact]
    public async Task ASecondUpdateBeforeTheUnlockingForgetsNoneOfTheFirst()
    {
        await Opened("work", "new");
        backend.IsLocked = true;
        await Update();
        // Another tool opens one of them, and Claude updates itself again.
        Start("work", New);
        await model.PollAsync();
        clock.Now += TimeSpan.FromHours(20);
        begun = clock.Now;
        backend.Installs = () => [begun];
        Version third = new(20, 3155, 1, 0);
        backend.Claude = new(third);
        backend.Launching = account => { launched.Add((account.Name, 0)); Start(account.Name, third); };
        End("work");
        await Settle();
        Assert.Empty(launched);
        backend.IsLocked = false;
        await Updates.OpenWaitingAsync();
        Assert.Equal(["new", "work"], launched.Select(l => l.Name).Order());
        Assert.False(Updates.CanOpenAgain);
        Assert.Contains("are open again", Assert.Single(told));
    }

    [Fact]
    public async Task WhileThePcIsLockedItCanStillBeOpenedByHand()
    {
        await Opened("work");
        backend.IsLocked = true;
        await Update();
        Assert.Empty(launched);
        Assert.Equal("Claude updated itself and closed “work”.", Updates.Text);
        Assert.True(Updates.CanOpenAgain);
        // It has a button, so it stays.
        clock.Now += TimeSpan.FromHours(1);
        model.ShowUsage();
        Assert.Equal("Claude updated itself and closed “work”.", Updates.Text);
        backend.IsLocked = false;
        await Updates.OpenAgainAsync();
        Assert.Single(launched);
        Assert.Equal("Claude updated itself to 19.56994.1. “work” is open again.", Updates.Text);
        Assert.False(Updates.CanOpenAgain);
    }

    [Fact]
    public async Task OpenAgainAsksBesideAnAccountThatWasNotOpenBefore()
    {
        await Opened("work");
        backend.IsLocked = true;
        await Update();
        backend.IsLocked = false;
        // Days later, the person has another one open.
        Start("new", New);
        await model.PollAsync();
        var (asked, answer) = (0, false);
        model.ConfirmOpen = question => { Assert.Equal(backend.AsksFirst, question); asked++; return answer; };
        var before = clock.Now;
        await Updates.OpenAgainAsync();
        Assert.Equal((1, 0), (asked, launched.Count));
        Assert.Equal(before, clock.Now);
        Assert.Equal("Claude updated itself and closed “work”. “work” wasn’t opened, because another Claude with some of the same conversations was open.", Updates.Text);
        Assert.True(Updates.CanOpenAgain && Updates.IsIdle);
        answer = true;
        await Updates.OpenAgainAsync();
        Assert.Equal((2, 1), (asked, launched.Count));
        Assert.Equal("Claude updated itself to 19.56994.1. “work” is open again.", Updates.Text);
        Assert.False(Updates.CanOpenAgain);
    }

    [Fact]
    public async Task NothingOpensByItselfBesideAnAccountThatWasNotOpenBeforeWhenThereIsAQuestion()
    {
        await Opened("work", "new");
        plan.Add((7, () => Start("default", New)));
        await Update();
        Assert.Empty(launched);
        const string why = " “work” and “new” weren’t opened, because another Claude with some of the same conversations was open.";
        Assert.Equal(["Claude updated itself and closed “work” and “new”. Your main Claude opened too." + why], told);
        Assert.True(Updates.CanOpenAgain && Updates.HasStray);
        Updates.KeepStray();
        Assert.Equal("Claude updated itself and closed “work” and “new”." + why, Updates.Text);
        // Each is asked about, and one can be left closed.
        var asked = 0;
        model.ConfirmOpen = _ => ++asked == 1;
        await Updates.OpenAgainAsync();
        Assert.Equal(["work"], launched.Select(l => l.Name));
        Assert.Equal(2, asked);
        Assert.Equal("Claude updated itself to 19.56994.1. “work” is open again. “new” is still closed. “new” wasn’t opened, because another Claude with some of the same conversations was open.", Updates.Text);
        // The person opens it another way.
        Start("new", New);
        await model.PollAsync();
        Assert.Equal("Claude updated itself to 19.56994.1. “work” and “new” are open again.", Updates.Text);
    }

    [Fact]
    public async Task AnAccountThatIsBeingRemovedIsNotOpened()
    {
        await Opened("work");
        using var deleted = new ManualResetEventSlim();
        backend.Removing = account => { deleted.Wait(TimeSpan.FromSeconds(60)); backend.Hidden = account.Name; };
        Task<string?>? removal = null;
        plan.Add((8, () => removal = model.RemoveAsync(model.Rows.Single(r => r.Name == "work"), deleteFiles: true)));
        await Update();
        Assert.False(removal!.IsCompleted);
        Assert.Empty(launched);
        deleted.Set();
        Assert.Null(await removal);
        await model.PollAsync();
        Assert.DoesNotContain(model.Rows, r => r.Name == "work");
        Assert.Equal(("", false), (Updates.Text, Updates.CanOpenAgain));
    }

    [Fact]
    public async Task AnAccountThatCouldNotBeRemovedCanBeOpenedAndOneThatOpensIsNotRemoved()
    {
        await Opened();
        var row = model.Rows.Single(r => r.Name == "work");
        backend.Removing = _ => throw new GraftException("A file is in use.");
        Assert.Contains("in use", await model.RemoveAsync(row, deleteFiles: true));
        Assert.False(row.Busy);
        row.Busy = true;
        backend.Removing = _ => throw new InvalidOperationException("It was removed.");
        Assert.Equal("“work” is being opened or closed. Try again in a moment.", await model.RemoveAsync(row, deleteFiles: true));
        Assert.True(row.Busy);
    }

    [Fact]
    public async Task AnOpeningThatDidNothingIsNotCalledOpen()
    {
        await Opened("work", "new");
        backend.Launching = account => { launched.Add((account.Name, 0)); if (account.Name == "new") Start("new", New); };
        await Update();
        Assert.Equal(["work", "new"], launched.Select(l => l.Name));
        Assert.Equal(["Claude updated itself to 19.56994.1. “new” is open again. “work” is still closed."], told);
        Assert.True(Updates.CanOpenAgain);
        var before = clock.Now;
        await Updates.OpenAgainAsync();
        Assert.InRange((clock.Now - before).TotalSeconds, 30, 32);
        Assert.Equal("Claude updated itself to 19.56994.1. “new” is open again. “work” is still closed. It didn’t open. Try again, or open Claude yourself.", Updates.Text);
        backend.Launching = _ => throw new GraftException("The app is gone.");
        await Updates.OpenAgainAsync();
        Assert.EndsWith("“work” is still closed. The app is gone.", Updates.Text);
        // The person opens it another way.
        Start("work", New);
        await model.PollAsync();
        Assert.Equal("Claude updated itself to 19.56994.1. “new” and “work” are open again.", Updates.Text);
        Assert.False(Updates.CanOpenAgain);
    }

    [Fact]
    public async Task OneThatFailsAloneIsToldInOneSentence()
    {
        await Opened("work");
        backend.Launching = _ => throw new GraftException("The app is gone.");
        await Update();
        Assert.Equal(["Claude updated itself and closed “work”."], told);
        Assert.True(Updates.CanOpenAgain && Updates.IsIdle);
    }

    [Fact]
    public async Task WhatIsOpenHasToBeKnownBeforeAnythingOpens()
    {
        await Opened("work");
        var (asked, all) = (0, backend.Processes);
        backend.Processes = () => asked++ < 4 ? throw new GraftException("Windows couldn't say.") : all();
        await Update();
        Assert.Single(launched);
        backend.Processes = () => throw new GraftException("Windows couldn't say.");
        // For good. It gives up.
        backend.Claude = new(new(20, 0, 0, 0));
        begun = clock.Now;
        End("work");
        await Settle();
        Assert.Single(launched);
    }

    [Fact]
    public async Task AnOldLookThatComesLateChangesNothing()
    {
        await Opened("work");
        // The list looked before the update, and Windows took its time to answer.
        var look = Updates.BeginLook();
        List<OpenAccount> old = [new(model.Rows.Single(r => r.Name == "work").Account, false) { Main = backend.Mains["work"] }];
        plan.Add((8, () => Updates.See(old, look)));
        await Update();
        Assert.Equal(["work"], launched.Select(l => l.Name));
        Assert.Equal(["Claude updated itself to 19.56994.1. “work” is open again."], told);
    }

    [Fact]
    public async Task AnAccountThatIsRemovedIsNotOfferedAnyMore()
    {
        await Opened("work");
        backend.IsLocked = true;
        await Update();
        Assert.True(Updates.CanOpenAgain);
        backend.Hidden = "work";
        await model.LoadAsync();
        await model.PollAsync();
        Assert.Equal(("", false), (Updates.Text, Updates.CanOpenAgain));
    }

    [Theory]
    [InlineData(7)] // Before the account is open again.
    [InlineData(80)] // By the task of Claude.
    public async Task AMainClaudeThatOpensTooCanBeClosedOrKept(double after)
    {
        backend.AsksFirst = null;
        await Opened("work");
        plan.Add((after, () => Start("default", New)));
        await Update();
        const string both = "Claude updated itself to 19.56994.1. “work” is open again. Your main Claude opened too.";
        Assert.Equal(["work"], launched.Select(l => l.Name));
        Assert.Equal(both, told[^1]);
        Assert.Equal(after < 10 ? 1 : 2, told.Count);
        Assert.True(Updates.HasStray);
        // It stays open, for a question of its own as an example.
        List<ClaudeMain> asked = [];
        backend.AskingToEnd = main => { asked.Add(main); return false; };
        await Updates.CloseStrayAsync();
        Assert.Equal(both + " It is still open. Check its window.", Updates.Text);
        Assert.Equal([backend.Mains["default"]], asked);
        Assert.True(Updates.HasStray);
        backend.AskingToEnd = _ => true;
        await Updates.CloseStrayAsync();
        Assert.Equal(("Claude updated itself to 19.56994.1. “work” is open again.", false), (Updates.Text, Updates.HasStray));
    }

    [Fact]
    public async Task AMainClaudeThatIsKeptOrGoneIsNotAskedAboutAgain()
    {
        backend.AsksFirst = null;
        await Opened("work");
        plan.Add((7, () => Start("default", New)));
        await Update();
        Updates.KeepStray();
        Assert.Equal(("Claude updated itself to 19.56994.1. “work” is open again.", false), (Updates.Text, Updates.HasStray));
        await model.PollAsync();
        Assert.False(Updates.HasStray);
        Updates.Show(New, [], [], new(model.Rows.First().Account, backend.Mains["default"]));
        Assert.Equal("Claude updated itself to 19.56994.1. Your main Claude opened too.", Updates.Text);
        End("default");
        await model.PollAsync();
        Assert.Equal(("", false), (Updates.Text, Updates.HasStray));
    }

    [Fact]
    public async Task AMainClaudeThatThePersonOpensHereIsNoStrayOne()
    {
        await Opened("work");
        backend.AsksFirst = null;
        plan.Add((7, () => byHand = model.OpenAsync(model.Rows.First())));
        await Update();
        Assert.Contains("default", launched.Select(l => l.Name));
        Assert.Equal(["Claude updated itself to 19.56994.1. “work” is open again."], told);
    }

    [Fact]
    public async Task ItNoticesAClaudeWithoutAWindowWhileNobodyLooks()
    {
        await Opened();
        await model.NoticeClaudeAsync();
        // Without a window, nothing else tells that it opened.
        Start("work", Old);
        await model.NoticeClaudeAsync();
        Assert.True(model.Rows.Single(r => r.Name == "work").IsOpen);
        backend.Open.Remove("work");
        await model.NoticeClaudeAsync();
        // No Claude began or ended, so it didn't ask.
        Assert.True(model.Rows.Single(r => r.Name == "work").IsOpen);
        backend.Open.Add("work");
        begun = clock.Now;
        await Update();
        Assert.Single(launched);
    }

    [Fact]
    public async Task ALookThatFailedIsRepeatedWhileNobodyLooks()
    {
        await Opened();
        await model.NoticeClaudeAsync();
        Start("work", Old);
        backend.OpenProblem = new GraftException("Windows couldn't say.");
        await model.NoticeClaudeAsync();
        Assert.False(model.Rows.Single(r => r.Name == "work").IsOpen);
        backend.OpenProblem = null;
        await model.NoticeClaudeAsync();
        Assert.True(model.Rows.Single(r => r.Name == "work").IsOpen);
    }

    [Fact]
    public async Task AMainClaudeWithoutAWindowIsKnownBeforeTheUpdate()
    {
        await Opened("work");
        Start("default", Old);
        backend.Windowless.Add("default");
        await model.NoticeClaudeAsync();
        begun = clock.Now;
        plan.Add((40, () => Start("default", New)));
        await Update();
        // It was open before, so it is waited for, and is no stray one.
        Assert.InRange(Assert.Single(launched).After, 40, 50);
        Assert.Equal(["Claude updated itself to 19.56994.1. “work” is open again."], told);
        Assert.False(Updates.HasStray);
    }

    [Fact]
    public async Task TheExeVersionIsNotWatched()
    {
        await model.LoadAsync();
        Start("work", null);
        await model.PollAsync();
        Assert.Empty(ends);
    }

    [Fact]
    public void WindowsOwnLogCanBeAsked()
    {
        // A PC without it, or without the right to read it, gives null.
        if (InstallLog.Claude(DateTimeOffset.Now.AddMinutes(-1)) is { } found) Assert.All(found, at => Assert.InRange(at, DateTimeOffset.Now.AddMinutes(-2), DateTimeOffset.Now));
        _ = LockScreen.IsUp();
    }

    /// With processes, their ends and the time as they are. Only the log and what opens are made up.
    [Fact]
    public async Task RealProcessesThatEndAreNoticedAndOpenedAgain()
    {
        static Process Ping() => Process.Start(new ProcessStartInfo("ping", "-n 120 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        static ClaudeMain Of(Process process, Version version) => new(process.Id, new(process.StartTime), version);
        var backend = new FakeBackend { Claude = new(Old) };
        var model = new MainModel(backend);
        var all = new List<Process> { Ping(), Ping() };
        try
        {
            await model.LoadAsync();
            backend.Ending = (main, cancel) => Running.EndOf(main.Id, main.Started, cancel);
            backend.Processes = () => backend.Mains.Values.Select(m => m.Id).Order().ToList();
            foreach (var (name, process) in new[] { "work", "new" }.Zip(all)) { backend.Mains[name] = Of(process, Old); backend.Open.Add(name); }
            await model.PollAsync();
            var opened = new List<(string Name, DateTimeOffset At)>();
            backend.Launching = account =>
            {
                opened.Add((account.Name, DateTimeOffset.Now));
                all.Add(Ping());
                backend.Mains[account.Name] = Of(all[^1], New);
                backend.Open.Add(account.Name);
            };
            // The person closes one, which has no entry in the log.
            void Kill(string name, Process process) { backend.Open.Remove(name); backend.Mains.Remove(name); process.Kill(); }
            Kill("new", all[1]);
            for (var waited = Stopwatch.StartNew(); model.ClaudeUpdates.Settled.IsCompleted; await Task.Delay(50)) Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30), "The end wasn’t noticed.");
            await model.ClaudeUpdates.Settled.WaitAsync(TimeSpan.FromMinutes(1));
            Assert.Empty(opened);

            var install = DateTimeOffset.Now;
            backend.Installs = () => [install];
            var told = new TaskCompletionSource();
            model.ClaudeUpdates.Told += () => told.TrySetResult();
            // Its ending is seen without another look at what is open.
            Kill("work", all[0]);
            await Task.Delay(1000);
            backend.Claude = new(New);
            await told.Task.WaitAsync(TimeSpan.FromMinutes(2));
            var (name2, at) = Assert.Single(opened);
            Assert.Equal("work", name2);
            Assert.InRange((at - install).TotalSeconds, 10, 60);
            Assert.Equal("Claude updated itself to 19.56994.1. “work” is open again.", model.ClaudeUpdates.Text);
        }
        finally
        {
            model.Quit();
            foreach (var process in all) { if (!process.HasExited) process.Kill(); process.Dispose(); }
        }
    }
}
