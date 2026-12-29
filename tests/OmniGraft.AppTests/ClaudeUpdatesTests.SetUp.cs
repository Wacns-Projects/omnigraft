using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// The .exe version of Claude, where an update ends one account and opens the main one instead.
public sealed partial class ClaudeUpdatesTests
{
    private static readonly Version OldSetUp = new(1, 2, 9, 0), NewSetUp = new(1, 2, 10, 0);

    private void StartSetUp(string name, Version version)
    {
        backend.Mains[name] = new(++numbers, clock.Now, null) { SetUp = version };
        backend.Open.Add(name);
    }

    private async Task OpenedSetUps(params string[] names)
    {
        backend.Launching = account => { launched.Add((account.Name, (clock.Now - begun).TotalSeconds)); StartSetUp(account.Name, NewSetUp); };
        await model.LoadAsync();
        foreach (var name in names) StartSetUp(name, OldSetUp);
        await model.PollAsync();
        clock.Now += TimeSpan.FromHours(1);
        begun = clock.Now;
    }

    [Fact]
    public async Task AnExeUpdateOpensTheAccountAgainThatItEndedAndLeavesTheOthers()
    {
        // The main Claude that comes has other conversations.
        backend.AsksFirst = null;
        await OpenedSetUps("work", "new");
        var its = backend.Mains["work"];
        // The updater writes it down a moment later.
        backend.UpdatedTo = main => main == its && clock.Now >= begun.AddSeconds(5) ? NewSetUp : null;
        plan.Add((2, () => StartSetUp("default", NewSetUp)));
        End("work");
        await Settle();
        var (name, after) = Assert.Single(launched);
        Assert.Equal("work", name);
        Assert.InRange(after, 10, 20);
        Assert.Equal(["Claude updated itself to 1.2.10. “work” is open again. Your main Claude opened too."], told);
        Assert.Equal((false, true), (Updates.CanOpenAgain, Updates.HasStray));
        // The version it runs now is the new one, so an ordinary end opens nothing.
        End("work");
        await Settle();
        Assert.Single(launched);
    }

    [Fact]
    public async Task AMainClaudeThatWasOpenBeforeIsNoStrayOne()
    {
        await OpenedSetUps("default", "work");
        backend.UpdatedTo = _ => NewSetUp;
        End("work");
        await Settle();
        Assert.Equal(["Claude updated itself to 1.2.10. “work” is open again."], told);
    }

    [Fact]
    public async Task WithoutASignOfAnUpdateNothingOpens()
    {
        await OpenedSetUps("work");
        End("work");
        await Settle();
        Assert.Empty(launched);
        Assert.Empty(told);
    }

    [Theory]
    [InlineData("asked")]
    [InlineData("off")]
    [InlineData("main")]
    [InlineData("person")]
    public async Task NothingIsDoneThatThePersonDidOrDoesNotWant(string why)
    {
        await OpenedSetUps("default", "work");
        backend.UpdatedTo = _ => NewSetUp;
        if (why == "asked") { await model.CloseAsync(model.Rows.Single(r => r.Name == "work")); End("work"); }
        else if (why == "main") End("default");
        else
        {
            if (why == "off") model.ReopenAfterUpdate = false;
            else plan.Add((3, () => StartSetUp("work", NewSetUp)));
            End("work");
        }
        await Settle();
        Assert.Empty(launched);
        Assert.Empty(told);
    }

    [Fact]
    public async Task OneWithTheConversationsOfTheMainClaudeThatCameStaysClosedUntilThePersonAgrees()
    {
        await OpenedSetUps("work");
        backend.UpdatedTo = _ => NewSetUp;
        plan.Add((2, () => StartSetUp("default", NewSetUp)));
        End("work");
        await Settle();
        Assert.Empty(launched);
        Assert.StartsWith("Claude updated itself and closed “work”. Your main Claude opened too. “work” wasn’t opened, because another Claude", Assert.Single(told));
        Assert.True(Updates.CanOpenAgain);
    }

    [Fact]
    public async Task OnALockedPcItWaitsUntilItIsUnlocked()
    {
        await OpenedSetUps("work");
        backend.UpdatedTo = _ => NewSetUp;
        backend.IsLocked = true;
        End("work");
        await Settle();
        Assert.Equal((0, 0, true), (launched.Count, told.Count, Updates.HasWaiting));
        backend.IsLocked = false;
        await Updates.OpenWaitingAsync();
        Assert.Single(launched);
        Assert.Equal(["Claude updated itself to 1.2.10. “work” is open again."], told);
    }
}
