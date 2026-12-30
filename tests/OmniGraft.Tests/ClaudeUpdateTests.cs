using System.Diagnostics;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public class ClaudeUpdateTests
{
    private static readonly Account Main = Account.Default(Provider.Claude), Work = Extra("work"), Home = Extra("home");
    private static readonly Version Old = new(19, 39161, 7, 0), New = new(19, 56994, 1, 0);

    private static Account Extra(string name) => new() { Provider = Provider.Claude, Name = name, DataDir = @"X:\" + name, HomeDir = @"X:\h" + name };
    private static DateTimeOffset At(string time) => DateTimeOffset.Parse($"2026-12-20T{time}+03:00");
    private static AppExit Ended(Account account, string at, Version? version = null) => new(account, version ?? Old, At(at));
    private static AppRun Runs(Account account, string since) => new(account, new(1, At(since), New));
    private static string Names(IEnumerable<Account> accounts) => string.Join(",", accounts.Select(a => a.Name));

    private static UpdateStep Next(string now, AppExit[] exits, string[]? installs, string? newSince = null, AppRun[]? open = null, Account[]? tried = null, AppRun[]? seen = null) =>
        AppUpdate.Next(new(exits, installs?.Select(At).ToList(), newSince is null ? Old : New, At(newSince ?? now), open ?? [], tried ?? [], At(now)) { Seen = seen ?? [] });

    [Theory]
    [InlineData(AgentState.Working, 0, true)]
    [InlineData(AgentState.Waiting, 60, true)]
    [InlineData(AgentState.Working, 70, false)]
    [InlineData(AgentState.Idle, 60, false)]
    public void WorkInChatGptIsToldFromWorkInATerminal(AgentState state, int holder, bool counts) =>
        Assert.Equal(counts, OpenApp.HasWork([new Agent(Account.Default(Provider.ChatGpt), "1", state, null) { Terminal = holder }], process => process == 60));

    /// The updates that were looked at, by when Windows began to install, which accounts it closed, and when the main one was there again.
    public static TheoryData<string, bool, string, string, string?> Updates => new()
    {
        { "03:43:10", true, "03:43:50", "03:43:52", null }, // Came back without a window.
        { "01:46:05", false, "01:46:12", "01:46:14", "main" },
        { "15:00:20", true, "15:00:50", "15:00:52", null },
        { "02:51:03.6", true, "02:51:45.4", "02:51:50", null },
        { "11:30:18.6", false, "11:30:23.4", "11:30:25", "main" },
        { "02:41:22.4", true, "02:42:18.7", "02:42:20", null }, // Without a window, too.
    };

    [Theory]
    [MemberData(nameof(Updates))]
    public void AfterEachUpdateSeenTheExtraAccountOpensAndNeverTheMainOne(string install, bool mainWasOpen, string isNew, string mainThere, string? stray)
    {
        string Later(string time, double seconds) => At(time).AddSeconds(seconds).ToString("HH:mm:ss.fff");
        var ended = Later(install, 0.4);
        AppExit[] exits = mainWasOpen ? [Ended(Main, ended), Ended(Work, ended)] : [Ended(Work, ended)];
        Assert.Equal(UpdateMove.Wait, Next(ended, exits, []).Move);
        Assert.Equal(UpdateMove.Wait, Next(Later(ended, 1), exits, [install]).Move);
        AppRun[] open = [Runs(Main, mainThere)];
        var soon = Next(Later(isNew, 9), exits, [install], isNew, open);
        Assert.Equal((UpdateMove.Wait, false), (soon.Move, soon.IsSettled));
        var step = Next(Later(isNew, 10), exits, [install], isNew, open);
        Assert.Equal((UpdateMove.Open, "work", "work"), (step.Move, Names(step.Open), Names(step.Closed)));
        Assert.Equal(stray is not null, step.Stray is not null);
        var after = Next(Later(isNew, 16), exits, [install], isNew, [.. open, Runs(Work, Later(isNew, 12))], [Work]);
        Assert.Equal((UpdateMove.Done, 0, true), (after.Move, after.Open.Count, after.IsSettled));
    }

    [Fact]
    public void WithoutAnEntryInTheLogThePersonClosedIt()
    {
        // As at a shutdown of Windows too.
        AppExit[] exits = [Ended(Main, "12:00:00"), Ended(Work, "12:00:00")];
        Assert.Equal(UpdateMove.Wait, Next("12:00:15", exits, []).Move);
        Assert.Equal(UpdateMove.Nothing, Next("12:00:16", exits, []).Move);
        // Even when a newer version is there.
        Assert.Equal(UpdateMove.Nothing, Next("12:00:16", exits, [], "12:00:10").Move);
        Assert.Equal(UpdateMove.Nothing, Next("12:00:01", exits, null, "12:00:00").Move);
        Assert.Equal(UpdateMove.Nothing, Next("12:00:01", [], ["12:00:00"], "12:00:00").Move);
    }

    [Theory]
    [InlineData("11:57:59.9", false)]
    [InlineData("11:58:00", true)]
    [InlineData("12:00:02", true)]
    [InlineData("12:00:02.1", false)]
    public void TheEntryHasToBeCloseToTheEnding(string install, bool counts) =>
        Assert.Equal(counts ? UpdateMove.Open : UpdateMove.Nothing, Next("12:00:40", [Ended(Work, "12:00:00")], [install], "12:00:20").Move);

    [Fact]
    public void WhatOmniGraftWasToldToCloseStaysClosed()
    {
        var asked = Ended(Work, "12:00:00") with { Asked = true };
        Assert.Equal(UpdateMove.Nothing, Next("12:00:40", [asked], ["12:00:00"], "12:00:10").Move);
        // The other one was closed by the update.
        Assert.Equal("home", Names(Next("12:00:40", [asked, Ended(Home, "12:00:01")], ["12:00:00"], "12:00:10").Open));
    }

    [Fact]
    public void WhatWasClosedJustBeforeTheUpdateStaysClosed()
    {
        // The person closes one, and then has the main one install the update.
        AppExit[] exits = [Ended(Work, "11:59:54"), Ended(Main, "12:00:01"), Ended(Home, "12:00:01")];
        var step = Next("12:00:30", exits, ["12:00:00"], "12:00:10", [Runs(Main, "12:00:12")]);
        Assert.Equal((UpdateMove.Open, "home", "home"), (step.Move, Names(step.Open), Names(step.Closed)));
    }

    [Theory]
    [InlineData("seen")]
    [InlineData("ended")]
    [InlineData("asked")]
    public void OneThatCameBackAndWasClosedAgainIsLeftAlone(string how)
    {
        AppExit[] exits = [Ended(Work, "12:00:00"), Ended(Home, "12:00:00")];
        // One that OmniGraft was told to close can still be of the old version.
        if (how != "seen") exits = [.. exits, how == "asked" ? Ended(Work, "12:00:50") with { Asked = true } : Ended(Work, "12:00:50", New)];
        AppRun[] seen = how == "seen" ? [Runs(Work, "12:00:08")] : [];
        var step = Next("12:01:40", exits, ["12:00:00"], "12:00:10", seen: seen);
        Assert.Equal((UpdateMove.Open, "home", "home"), (step.Move, Names(step.Open), Names(step.Closed)));
        step = Next("12:01:40", exits, ["12:00:00"], "12:00:10", [Runs(Home, "12:01:00")], seen: seen);
        Assert.Equal((UpdateMove.Done, "", "home", true), (step.Move, Names(step.Open), Names(step.Closed), step.IsSettled));
        // Alone, there is nothing to say of it.
        step = Next("12:01:40", exits.Where(e => e.Account == Work).ToArray(), ["12:00:00"], "12:00:10", seen: seen);
        Assert.Equal((UpdateMove.Done, "", ""), (step.Move, Names(step.Open), Names(step.Closed)));
    }

    [Fact]
    public void WhatWasBeforeTheUpdateDoesNotCountAsBack()
    {
        // Closed and opened again by the person, seconds before the update closes it.
        AppExit[] exits = [Ended(Work, "11:59:50"), Ended(Work, "12:00:00.4")];
        Assert.Equal("work", Names(Next("12:00:20", exits, ["12:00:00"], "12:00:10", seen: [Runs(Work, "11:59:55")]).Open));
    }

    [Fact]
    public void AnUpdateThatFailsOpensNothing()
    {
        AppExit[] exits = [Ended(Work, "12:00:00")];
        Assert.Equal(UpdateMove.Wait, Next("12:05:00", exits, ["12:00:00"]).Move);
        Assert.Equal(UpdateMove.Nothing, Next("12:05:01", exits, ["12:00:00"]).Move);
        // One that had the new version already was closed for another reason.
        Assert.Equal(UpdateMove.Nothing, Next("12:05:01", [Ended(Work, "12:00:00", New)], ["12:00:00"], "12:00:00").Move);
        // The .exe version has no package.
        Assert.Equal(UpdateMove.Nothing, Next("12:00:40", [new(Work, null, At("12:00:00"))], ["12:00:00"], "12:00:10").Move);
    }

    [Fact]
    public void VersionsAreComparedAsNumbers()
    {
        UpdateMove From(Version old, Version installed) =>
            AppUpdate.Next(new([Ended(Work, "12:00:00", old)], [At("12:00:00")], installed, At("12:00:05"), [], [], At("12:00:30"))).Move;
        Assert.Equal(UpdateMove.Open, From(new(19, 9, 0, 0), new(19, 10, 0, 0)));
        Assert.Equal(UpdateMove.Wait, From(new(19, 10, 0, 0), new(19, 9, 0, 0)));
    }

    [Fact]
    public void AMainClaudeThatWasOpenGetsTimeToComeBackFirst()
    {
        AppExit[] exits = [Ended(Main, "12:00:00"), Ended(Work, "12:00:00")];
        Assert.Equal(UpdateMove.Wait, Next("12:01:39", exits, ["12:00:00"], "12:00:10").Move);
        Assert.Equal(UpdateMove.Open, Next("12:01:40", exits, ["12:00:00"], "12:00:10").Move);
        Assert.Equal(UpdateMove.Open, Next("12:01:10", exits, ["12:00:00"], "12:00:10", [Runs(Main, "12:01:05")]).Move);
    }

    [Fact]
    public void AnImportedAccountIsLeftToItsOwnToolFirst()
    {
        var imported = Work with { Imported = true };
        AppExit[] exits = [Ended(imported, "12:00:00"), Ended(Home, "12:00:00")];
        Assert.Equal("home", Names(Next("12:00:20", exits, ["12:00:00"], "12:00:10").Open));
        Assert.Equal(UpdateMove.Wait, Next("12:01:39", exits, ["12:00:00"], "12:00:10", tried: [Home]).Move);
        Assert.Equal("work", Names(Next("12:01:40", exits, ["12:00:00"], "12:00:10", tried: [Home]).Open));
        Assert.Empty(Next("12:01:40", exits, ["12:00:00"], "12:00:10", [Runs(imported, "12:00:48")], [Home]).Open);
    }

    [Fact]
    public void TwoAccountsOpenButNotOneThatIsThereAlready()
    {
        AppExit[] exits = [Ended(Work, "12:00:00"), Ended(Home, "12:00:03")];
        Assert.Equal("work,home", Names(Next("12:00:20", exits, ["11:59:58"], "12:00:10").Open));
        var step = Next("12:00:20", exits, ["11:59:58"], "12:00:10", [Runs(Work, "12:00:12")]);
        Assert.Equal(("home", "work,home"), (Names(step.Open), Names(step.Closed)));
        // Renamed meanwhile, it is the same account.
        Assert.Equal("home", Names(Next("12:00:20", exits, ["11:59:58"], "12:00:10", [Runs(Work with { Name = "office" }, "12:00:12")]).Open));
    }

    [Fact]
    public void NoAccountIsTriedTwice()
    {
        var step = Next("12:01:40", [Ended(Work, "12:00:00")], ["12:00:00"], "12:00:10", tried: [Work]);
        Assert.Equal((UpdateMove.Done, 0, true), (step.Move, step.Open.Count, step.IsSettled));
    }

    [Fact]
    public void OnlyAMainClaudeThatWasClosedBeforeIsAStrayOne()
    {
        AppExit[] exits = [Ended(Work, "12:00:00")];
        // It can still come.
        Assert.Equal((UpdateMove.Wait, true), (Next("12:01:39", exits, ["12:00:00"], "12:00:10", tried: [Work]) is var wait ? wait.Move : default, wait.IsSettled));
        Assert.NotNull(Next("12:01:39", exits, ["12:00:00"], "12:00:10", [Runs(Main, "12:01:20")], [Work]).Stray);
        // This one was open all the time.
        Assert.Null(Next("12:01:39", exits, ["12:00:00"], "12:00:10", [Runs(Main, "11:00:00")], [Work]).Stray);
        // Nothing of OmniGraft's was closed.
        Assert.Equal(UpdateMove.Nothing, Next("12:00:40", [Ended(Main, "12:00:00")], ["12:00:00"], "12:00:10", [Runs(Main, "12:00:12")]).Move);
    }

    private static string Entry(string operation = "20", string family = "Claude_pzs8sxrjxfjjc", string flags = "1", string id = "603", string time = "2026-12-20T09:00:00.1234567Z") => $"""
        <Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='Example'/><EventID>{id}</EventID><TimeCreated SystemTime='{time}'/><Computer>PC</Computer></System>
        <EventData><Data Name='DeploymentOperation'>{operation}</Data><Data Name='Path'>{family}</Data><Data Name='Flags'>{flags}</Data><Data Name='FlagsHigh'>0</Data><Data Name='CallingProcess'>claude.exe</Data></EventData></Event>
        """;

    [Theory]
    [InlineData("11:59:55", false, true)]
    [InlineData("12:00:01", true, true)]
    [InlineData("12:00:01", false, false)]
    public void AMainClaudeThatThePersonClosedJustBeforeIsAStrayOneToo(string mainEnded, bool asked, bool isStray)
    {
        AppExit[] exits = [Ended(Main, mainEnded) with { Asked = asked }, Ended(Work, "12:00:01")];
        var step = Next("12:00:20", exits, ["12:00:00"], "12:00:10", [Runs(Main, "12:00:12")]);
        Assert.Equal((UpdateMove.Open, "work", isStray), (step.Move, Names(step.Open), step.Stray is not null));
    }

    [Fact]
    public void TheLogTellsWhenClaudeIsInstalledAndClosedForIt()
    {
        var at = new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero).AddTicks(1234567);
        Assert.Equal(at, AppUpdate.InstallAt(Entry()));
        Assert.Equal(at, AppUpdate.InstallAt(Entry(flags: "33")));
        // ChatGPT closes only itself. While it is open, Windows also tries without closing it.
        const string chatGpt = "OpenAI.Codex_2p2nqsd0c76g0";
        Assert.Equal(at, AppUpdate.InstallAt(Entry(family: chatGpt, flags: "18496"), Provider.ChatGpt));
        Assert.Null(AppUpdate.InstallAt(Entry(family: chatGpt, flags: "67127296"), Provider.ChatGpt));
        Assert.Null(AppUpdate.InstallAt(Entry(), Provider.ChatGpt));
        Assert.All(new[]
        {
            Entry(operation: "1"), Entry(flags: "33554432"), Entry(flags: "0"), Entry(family: "OpenAI.Codex_2p2nqsd0c76g0"), Entry(id: "400"),
            // In another form.
            Entry(operation: "Register"), Entry(flags: "0x1"), Entry(flags: ""), Entry(time: "today"), Entry().Replace("Flags", "Options"), Entry().Replace("Data Name='Path'", "Data"), "<Event", "", "<Event/>",
        }, xml => Assert.Null(AppUpdate.InstallAt(xml)));
    }

    [Fact]
    public void TheLogIsAskedOnlyForWhatIsNew() =>
        Assert.Equal("*[System[EventID=603 and TimeCreated[@SystemTime>='2026-12-20T09:00:00.500Z']]]", AppUpdate.Query(At("12:00:00.500")));

    [Fact]
    public void AClaudeIsKnownByItsPackageAndTheTimeItStarted()
    {
        using var self = Process.GetCurrentProcess();
        var main = ClaudeApp.MainOf(new(self.Id, @"C:\Program Files\WindowsApps\Claude_19.9_x64__pzs8sxrjxfjjc\app\claude.exe", ""));
        Assert.Equal(new(self.Id, new(self.StartTime), new(19, 9, 0, 0)), main);
        Assert.Equal((null, new Version(1, 2, 3, 0)), (ClaudeApp.MainOf(new(self.Id, @"X:\AnthropicClaude\app-1.2.3\claude.exe", ""))!.Version, ClaudeApp.MainOf(new(self.Id, @"X:\AnthropicClaude\app-1.2.3\claude.exe", ""))!.SetUp));
        // It has ended meanwhile.
        Assert.Null(ClaudeApp.MainOf(new(int.MaxValue, @"X:\claude.exe", "")));
    }
}
