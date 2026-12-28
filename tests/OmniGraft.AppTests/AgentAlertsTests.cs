using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class AgentAlertsTests
{
    private static readonly Account Home = new() { Provider = Provider.Claude, Name = "work", DataDir = @"C:\a", HomeDir = @"C:\b" };
    private readonly FakeBackend backend = new();
    private readonly List<(string Title, string Text, int Count)> told = [];
    private readonly AgentAlerts alerts;
    private AgentWishes wanted = new(true, true, true, true);

    public AgentAlertsTests()
    {
        alerts = new(backend, () => [Home], () => wanted, default);
        alerts.Told += (title, text, agents) => told.Add((title, text, agents.Count));
    }

    private static Agent One(string id, AgentState state, string waitingFor = "") => new(Home, id, state, null) { Folder = @"C:\work\shop", WaitingFor = waitingFor };

    private async Task Look(params Agent[] agents)
    {
        backend.Sessions = _ => agents;
        await alerts.LookAsync();
    }

    [Fact]
    public async Task ChangesAreToldOnce()
    {
        // How things are at the start isn't news.
        await Look(One("a", AgentState.Waiting), One("b", AgentState.Idle), One("c", AgentState.Working));
        Assert.Empty(told);
        await Look(One("a", AgentState.Working), One("b", AgentState.Idle), One("c", AgentState.Waiting, "permission"));
        Assert.Equal([("Claude waits for you", "shop: permission", 1)], told);
        await Look(One("a", AgentState.Idle), One("b", AgentState.Idle), One("c", AgentState.Waiting, "permission"));
        Assert.Equal(("Claude has finished", "shop", 1), told[^1]);
        Assert.Equal(2, told.Count);
    }

    [Fact]
    public async Task Kimi_and_Grok_are_told_of_like_the_others_but_not_that_an_old_turn_was_cut_off()
    {
        Agent Of(Provider app, AgentState state, string waitsFor = "") => new(new Account { Provider = app, Name = "work", DataDir = @"C:\a", HomeDir = @"C:\b" }, "x", state, null) { Folder = @"C:\work\shop", WaitingFor = waitsFor };
        await Look(Of(Provider.Kimi, AgentState.Working), Of(Provider.Grok, AgentState.Unknown) with { Otherwise = AgentState.Idle });
        await Look(Of(Provider.Kimi, AgentState.Waiting, "a permission"), Of(Provider.Grok, AgentState.Idle));
        Assert.Equal([("Kimi waits for you", "shop: a permission", 1)], told);
        await Look(Of(Provider.Kimi, AgentState.Idle), Of(Provider.Grok, AgentState.Working));
        await Look(Of(Provider.Kimi, AgentState.Idle), Of(Provider.Grok, AgentState.Idle));
        Assert.Equal(["Kimi waits for you", "Kimi has finished", "Grok has finished"], told.Select(t => t.Title));
    }

    [Fact]
    public async Task AnEndIsNotToldAgainAfterAHelperAsked()
    {
        await Look(One("a", AgentState.Working), One("b", AgentState.Working));
        await Look(One("a", AgentState.Idle), One("b", AgentState.Waiting) with { Otherwise = AgentState.Working });
        await Look(One("a", AgentState.Waiting) with { Otherwise = AgentState.Idle }, One("b", AgentState.Waiting) with { Otherwise = AgentState.Working });
        Assert.Equal(2, told.Count);
        await Look(One("a", AgentState.Idle), One("b", AgentState.Idle));
        Assert.Equal(("Claude has finished", 1), (told[^1].Title, told[^1].Count));
        Assert.Equal(3, told.Count);
    }

    [Fact]
    public async Task SeveralAreToldTogether()
    {
        await Look(One("a", AgentState.Working), One("b", AgentState.Working));
        await Look(One("a", AgentState.Idle), One("b", AgentState.Waiting));
        Assert.Equal([("2 agents wait for you or have finished", "shop\nshop", 2)], told);
    }

    [Fact]
    public async Task Those_of_a_muted_app_are_told_apart_from_the_others()
    {
        var codex = new Account { Provider = Provider.ChatGpt, Name = "other", DataDir = @"C:\c", HomeDir = @"C:\d" };
        var its = new AgentAlerts(backend, () => [Home, codex], () => wanted, default) { IsMuted = a => a.Home.Provider == Provider.ChatGpt };
        List<string> titles = [];
        its.Told += (title, _, _) => titles.Add(title);
        foreach (var state in new[] { AgentState.Working, AgentState.Waiting })
        {
            backend.Sessions = _ => [One("a", state), new(codex, "b", state, null)];
            await its.LookAsync();
        }
        Assert.Equal(["ChatGPT waits for you", "Claude waits for you"], titles);
    }

    [Fact]
    public async Task OneThatIsLookedAtIsNotTold()
    {
        (backend.Windows["a"], backend.Windows["b"], backend.InFront) = (7, 8, (7, true));
        await Look(One("a", AgentState.Working), One("b", AgentState.Working));
        await Look(One("a", AgentState.Idle), One("b", AgentState.Idle));
        Assert.Equal(1, Assert.Single(told).Count);
        // In front, but nobody is at the PC.
        backend.InFront = (7, false);
        await Look(One("a", AgentState.Working));
        await Look(One("a", AgentState.Idle));
        Assert.Equal(2, told.Count);
    }

    [Fact]
    public async Task ItsButtonIsMarkedUntilItIsLookedAt()
    {
        (backend.Windows["a"], backend.Windows["b"], backend.Windows["c"]) = (7, 7, 8);
        await Look(One("a", AgentState.Working), One("b", AgentState.Waiting), One("c", AgentState.Working), One("d", AgentState.Waiting));
        // One waits already. The window of d isn't known.
        Assert.Equal([(7, AgentState.Waiting)], backend.Marks.Select(m => ((int)m.Key, m.Value)));
        // Waiting matters more than having finished.
        await Look(One("b", AgentState.Waiting), One("a", AgentState.Idle), One("c", AgentState.Idle));
        Assert.Equal((AgentState.Waiting, AgentState.Idle), (backend.Marks[7], backend.Marks[8]));
        await Look(One("b", AgentState.Working), One("a", AgentState.Idle), One("c", AgentState.Idle));
        Assert.Equal((AgentState.Idle, AgentState.Idle), (backend.Marks[7], backend.Marks[8]));
        backend.InFront = (8, true);
        await alerts.LookAsync();
        backend.InFront = (0, true);
        await alerts.LookAsync();
        Assert.Equal(7, Assert.Single(backend.Marks).Key);
        wanted = wanted with { Badges = false };
        await alerts.LookAsync();
        Assert.Empty(backend.Marks);
    }

    [Fact]
    public async Task WarningsAreToldAndStayUntilTheSessionEnds()
    {
        var asked = 0;
        backend.Warnings = (agents, rules) => { if (rules is not null) asked++; return rules is null ? [] : agents.Take(1).SelectMany(a => new[] { new AgentWarning(a, "one"), new AgentWarning(a, "two") }).ToList(); };
        await Look(One("a", AgentState.Working));
        Assert.Empty(told);
        wanted = new(false, false, false, false, new(true, [], false, 0));
        await alerts.LookAsync();
        Assert.Equal([("Have a look at Claude", "shop: one; two", 1)], told);
        backend.Warnings = (_, _) => [];
        await alerts.LookAsync();
        Assert.Equal("one; two", alerts.WarningOf(One("a", AgentState.Working).Key));
        await Look();
        Assert.Equal(("", 1), (alerts.WarningOf(One("a", AgentState.Working).Key), asked));
    }

    [Fact]
    public async Task AGuardThatFailsKeepsNoAlertBack()
    {
        backend.Windows["a"] = 7;
        await Look(One("a", AgentState.Working));
        backend.Warnings = (_, _) => throw new GraftException("tokens.json can't be read");
        await Look(One("a", AgentState.Waiting));
        Assert.Single(told);
        Assert.Single(backend.Marks);
    }

    [Fact]
    public async Task OfSeveralInTheWindowInUseEachIsTold()
    {
        (backend.Windows["a"], backend.Windows["b"], backend.InFront) = (7, 7, (7, true));
        await Look(One("a", AgentState.Working), One("b", AgentState.Working));
        await Look(One("a", AgentState.Idle), One("b", AgentState.Working));
        Assert.Single(told);
        Assert.Empty(backend.Marks);
    }

    [Fact]
    public async Task TheNextQuestionIsToldAndSoIsTheEndOfASilentTurn()
    {
        var at = DateTimeOffset.UnixEpoch;
        await Look(One("a", AgentState.Waiting, "permission") with { Since = at }, One("b", AgentState.Unknown));
        await Look(One("a", AgentState.Waiting, "permission") with { Since = at }, One("b", AgentState.Unknown));
        Assert.Empty(told);
        await Look(One("a", AgentState.Waiting, "permission") with { Since = at.AddSeconds(9) }, One("b", AgentState.Idle));
        Assert.Equal(2, Assert.Single(told).Count);
    }

    [Fact]
    public async Task AWarningAndTheEndOfAnotherAreOneNotification()
    {
        await Look(One("a", AgentState.Working), One("b", AgentState.Working));
        backend.Warnings = (agents, _) => [new(agents[0], "one")];
        await Look(One("a", AgentState.Idle), One("b", AgentState.Idle));
        Assert.Equal([("Have a look at 2 agents", "shop: one\nshop: has finished", 2)], told);
    }

    [Fact]
    public async Task AMarkWindowsDidNotTakeIsTriedAgain()
    {
        backend.Windows["a"] = 7;
        backend.TakesMarks = false;
        await Look(One("a", AgentState.Waiting));
        backend.TakesMarks = true;
        await alerts.LookAsync();
        Assert.Single(backend.Marks);
        // Explorer began again.
        backend.Marks.Clear();
        alerts.MarkAgain();
        await alerts.LookAsync();
        Assert.Single(backend.Marks);
    }

    [Fact]
    public async Task AWindowOfCodexIsFoundAgainWhenItsProcessesChange()
    {
        // Two are open, so nothing tells in which one it is.
        backend.Codex.AddRange([1, 2]);
        await Look(One("a", AgentState.Waiting) with { Home = Home with { Provider = Provider.ChatGpt } });
        Assert.Empty(backend.Marks);
        backend.Windows["a"] = 7;
        await alerts.LookAsync();
        Assert.Empty(backend.Marks);
        backend.Codex.Remove(2);
        await alerts.LookAsync();
        Assert.Equal(7, Assert.Single(backend.Marks).Key);
        // Another one is opened, and it is unclear once more.
        backend.Codex.Add(3);
        backend.Windows.Remove("a");
        await alerts.LookAsync();
        Assert.Empty(backend.Marks);
    }

    [Fact]
    public async Task NoMarkIsLeftBehind()
    {
        backend.Windows["a"] = 7;
        await Look(One("a", AgentState.Waiting));
        Assert.Single(backend.Marks);
        alerts.Close();
        Assert.Empty(backend.Marks);
    }

    [Fact]
    public async Task TheConversationUsedLastInTheWindowInFrontIsNamed()
    {
        var at = DateTimeOffset.UnixEpoch;
        Agent Named(string id, int minutes) => One(id, AgentState.Idle) with { Folder = @"C:\work\" + id, Written = at.AddMinutes(minutes) };
        (backend.Windows["a"], backend.Windows["b"], backend.Windows["c"], backend.InFront) = (7, 7, 8, (7, false));
        await Look(Named("a", 1), Named("b", 2), Named("c", 3));
        Assert.Equal("b", alerts.OnScreen);
        // OmniGraft's own window, such as the panel that shows it.
        backend.InFront = (0, true);
        await alerts.LookAsync();
        Assert.Equal("b", alerts.OnScreen);
        backend.InFront = (9, true);
        await alerts.LookAsync();
        Assert.Equal("", alerts.OnScreen);
    }

    [Fact]
    public async Task ATurnIsOverWhenOnlyACommandInTheBackgroundRuns()
    {
        await Look(One("a", AgentState.Working));
        await Look(One("a", AgentState.Working) with { IsBackground = true });
        Assert.Equal("Claude has finished", Assert.Single(told).Title);
    }

    [Fact]
    public async Task OnlyWhatIsWantedIsToldAndNothingIsReadWithoutIt()
    {
        wanted = new(true, false, false, false);
        await Look(One("a", AgentState.Working));
        await Look(One("a", AgentState.Idle));
        Assert.Empty(told);
        wanted = default;
        backend.Sessions = _ => throw new InvalidOperationException("read");
        await alerts.LookAsync();
        // Turned on again, the first look only says how things are.
        wanted = new(true, true, true, true);
        await Look(One("a", AgentState.Waiting));
        Assert.Empty(told);
    }

    [Fact]
    public async Task ALookThatFailsLosesNothing()
    {
        await Look(One("a", AgentState.Working));
        backend.Sessions = _ => throw new System.IO.IOException();
        await alerts.LookAsync();
        await Look(One("a", AgentState.Idle));
        Assert.Single(told);
    }

    /// Windows Forms keeps these for itself, and another version could name them otherwise.
    [Fact]
    public void TheIconIsKnownToWindows()
    {
        // Windows only knows one that is shown.
        using var icon = new System.Windows.Forms.NotifyIcon { Icon = System.Drawing.SystemIcons.Application, Visible = true };
        Assert.NotNull(Tray.Own(icon));
    }

    [Fact]
    public async Task AChangeDuringALookIsSeenRightAfterIt()
    {
        await Look(One("a", AgentState.Working));
        using var begun = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        var count = 0;
        backend.Sessions = _ =>
        {
            if (Interlocked.Increment(ref count) > 1) return [One("a", AgentState.Waiting)];
            begun.Set();
            Assert.True(go.Wait(TimeSpan.FromSeconds(20)));
            return [One("a", AgentState.Working)];
        };
        var look = alerts.LookAsync();
        Assert.True(begun.Wait(TimeSpan.FromSeconds(20)));
        await alerts.LookAsync();
        await alerts.LookAsync();
        go.Set();
        await look;
        Assert.Equal(2, count);
        Assert.Single(told);
    }

    [Theory]
    [InlineData(true, false, 0)] // Shown in a window of ours.
    [InlineData(false, true, 0)] // Answered meanwhile.
    [InlineData(false, false, 1)]
    public async Task OneThatMayAskHereIsToldOnlyWhenItDoesNot(bool asks, bool answered, int count)
    {
        // It has to be shown or answered before the moment is over. When this PC was slower, that says nothing, and it is done again with a longer one.
        var moment = TimeSpan.FromMilliseconds(300);
        while (!await InTime()) Assert.True((moment *= 3) < TimeSpan.FromSeconds(30), "This PC was never in time.");

        async Task<bool> InTime()
        {
            var (isAsking, news) = (false, 0);
            var later = new AgentAlerts(backend, () => [Home], () => wanted, default) { MayAsk = _ => true, IsAsking = _ => isAsking, Moment = moment };
            later.Told += (_, _, _) => Interlocked.Increment(ref news);
            backend.Sessions = _ => [One("a", AgentState.Working)];
            await later.LookAsync();
            backend.Sessions = _ => [One("a", AgentState.Waiting)];
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await later.LookAsync();
            var early = news;
            isAsking = asks;
            if (answered) { backend.Sessions = _ => [One("a", AgentState.Working)]; await later.LookAsync(); }
            if (watch.Elapsed >= moment) return false;
            Assert.Equal(0, early);
            // A busy PC can take much longer.
            for (var i = 0; i < 200 && news < count; i++) await Task.Delay(100);
            if (count == 0) await Task.Delay(moment + TimeSpan.FromMilliseconds(700));
            Assert.Equal(count, news);
            return true;
        }
    }

    [Fact]
    public async Task WhatIsAskedInAWindowOfOursCountsAsWaiting()
    {
        backend.Sessions = _ => [One("a", AgentState.Working)];
        backend.Windows["a"] = 7;
        wanted = wanted with { Waits = true, Badges = true };
        var isAsking = false;
        var its = new AgentAlerts(backend, () => [Home], () => wanted, default) { IsAsking = _ => isAsking, WithAsked = all => isAsking ? all.Select(a => a with { State = AgentState.Waiting }).ToList() : all };
        its.Told += (title, text, agents) => told.Add((title, text, agents.Count));
        await its.LookAsync();
        isAsking = true;
        await its.LookAsync();
        Assert.Equal(AgentState.Waiting, backend.Marks[7]);
        Assert.Empty(told);
        isAsking = false;
        await its.LookAsync();
        Assert.Empty(backend.Marks);
    }

    [Fact]
    public async Task OneWhoseWindowClosedByItselfIsToldAfterAll()
    {
        var isAsking = true;
        var later = new AgentAlerts(backend, () => [Home], () => wanted, default) { MayAsk = _ => true, IsAsking = _ => isAsking, Moment = TimeSpan.FromMilliseconds(100) };
        later.Told += (title, text, agents) => told.Add((title, text, agents.Count));
        backend.Sessions = _ => [One("a", AgentState.Working)];
        await later.LookAsync();
        backend.Sessions = _ => [One("a", AgentState.Waiting)];
        await later.LookAsync();
        await Task.Delay(500);
        await later.LookAsync();
        Assert.Empty(told);
        isAsking = false;
        await later.LookAsync();
        await later.LookAsync();
        Assert.Single(told);
    }

    [Fact]
    public async Task One_that_finished_before_a_restart_is_marked_again_until_it_is_looked_at()
    {
        (backend.Windows["a"], backend.Windows["b"]) = (7, 8);
        await Look(One("a", AgentState.Working), One("b", AgentState.Working));
        await Look(One("a", AgentState.Idle), One("b", AgentState.Idle));
        Assert.Equal(2, alerts.Unseen.Count);
        backend.Marks.Clear();
        List<Account> all = [];
        var next = new AgentAlerts(backend, () => all, () => wanted, default) { UnseenBefore = alerts.Unseen };
        // The list of accounts takes a moment.
        backend.Sessions = _ => all.Count == 0 ? [] : [One("a", AgentState.Idle), One("b", AgentState.Working)];
        await next.LookAsync();
        all.Add(Home);
        await next.LookAsync();
        Assert.Equal(7, Assert.Single(backend.Marks).Key);
        backend.InFront = (7, true);
        await next.LookAsync();
        backend.InFront = (0, true);
        await next.LookAsync();
        Assert.Empty(backend.Marks);
    }
}
