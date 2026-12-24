using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class AgentsTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-agents-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<int, DateTimeOffset> running = [];
    private readonly List<DateTimeOffset> codex = [];
    private readonly AgentWatch watch;
    private DateTimeOffset now = DateTimeOffset.UtcNow;

    public AgentsTests() => watch = new(id => running.TryGetValue(id, out var start) ? start : null, () => codex, () => now);
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }

    private Account Of(Provider provider, string name = "work") => new() { Provider = provider, Name = name, DataDir = Path.Combine(root, name, "data"), HomeDir = Path.Combine(root, name, "home") };
    private static string Id(int number) => $"00000000-0000-4000-8000-{number:000000000000}";
    private static string Json(object value) => JsonSerializer.Serialize(value) + "\n";
    private static string Save(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private string Session(Account account, int id, string? status, string? waitingFor = null, int minutesAgo = 5, bool runs = true)
    {
        var at = now.AddMinutes(-minutesAgo).ToUnixTimeMilliseconds();
        if (runs) running[id] = now.AddMinutes(-minutesAgo - 10);
        return Save(Path.Combine(account.HomeDir!, "sessions", id + ".json"),
            Json(new { pid = id, sessionId = Id(id), cwd = @"C:\work\shop", startedAt = at - 600_000, updatedAt = at, statusUpdatedAt = at, promptedAt = at - 60_000, status, waitingFor }));
    }

    private void Chat(Account account, int id, params object[] lines) => Save(Path.Combine(account.HomeDir!, "projects", "C--work-shop", Id(id) + ".jsonl"), string.Concat(lines.Select(Json)));
    private object Said(string type, object content) => new { type, uuid = Guid.NewGuid().ToString(), timestamp = now, cwd = @"C:\work\shop", isSidechain = false, message = new { role = type, content } };

    private string Codex(Account account, int id, params (string Type, object Payload)[] lines) => Save(Path.Combine(account.HomeDir!, "sessions", "2030", "05", "14", $"rollout-2030-05-14T12-00-00-{Id(id)}.jsonl"),
        string.Concat(lines.Prepend(("session_meta", new { id = Id(id), timestamp = now, cwd = @"C:\work\shop", source = "vscode" })).Select(l => Line(l.Item1, l.Item2))));
    private string Line(string type, object payload) => Json(new { timestamp = now, type, payload });
    private static (string, object) Turn(string type) => ("event_msg", new { type });
    private static (string, object) Codexed(string text) => ("event_msg", new { type = "item_completed", item = new { type = "AgentMessage", id = "1", content = new[] { new { type = "Text", text } }, phase = "final_answer" } });

    [Fact]
    public void AConversationOfAnotherAccountIsFoundThere()
    {
        var (holder, signer) = (Of(Provider.Claude, "holder"), Of(Provider.Claude, "signer"));
        Chat(holder, 1, Said("user", "Fix the checkout"));
        Session(signer, 1, "busy");
        var agent = Assert.Single(watch.Look([signer, holder], default));
        Assert.Equal(("signer", "holder", "Fix the checkout"), (agent.Home.Name, agent.Chat?.Home.Name, agent.Chat?.Title));
        Assert.Null(Assert.Single(watch.Look([signer], default)).Chat);
    }

    [Fact]
    public void ClaudeSaysWhetherASessionWorksOrWaits()
    {
        var account = Of(Provider.Claude);
        Session(account, 1, "idle");
        Session(account, 2, "busy", minutesAgo: 3);
        Session(account, 3, "waiting", "permission\nto run");
        Session(account, 4, "something new");
        Session(account, 5, null);
        Chat(account, 2, Said("user", "Fix it"), Said("assistant", new[] { new { type = "tool_use", id = "a", name = "Bash", input = new { command = "npm test" } } }), Said("user", new[] { new { type = "tool_result", tool_use_id = "a", content = "secret result" } }));

        var agents = watch.Look([account], default);

        Assert.Equal([(3, AgentState.Waiting), (2, AgentState.Working), (1, AgentState.Idle)], agents.Take(3).Select(a => (a.Process, a.State)));
        Assert.All(agents.Skip(3), a => Assert.Equal(AgentState.Unknown, a.State));
        Assert.Equal("permission to run", agents[0].WaitingFor);
        Assert.Null(agents[0].Chat);
        Assert.Equal((Id(2), "Bash: npm test", @"C:\work\shop"), (agents[1].Chat?.Id, agents[1].Steps[^1], agents[1].Folder));
        // While it works, since it was last asked something.
        Assert.Equal(now.AddMinutes(-4).ToUnixTimeMilliseconds(), agents[1].Since?.ToUnixTimeMilliseconds());
        Assert.Equal(now.AddMinutes(-5).ToUnixTimeMilliseconds(), agents[2].Since?.ToUnixTimeMilliseconds());
    }

    [Fact]
    public void AFileThatOutlivedItsSessionIsLeftOut()
    {
        var account = Of(Provider.Claude);
        Session(account, 1, "busy", runs: false);
        // Its number belongs to a program that began later.
        Session(account, 2, "busy");
        running[2] = now.AddMinutes(-1);
        Save(Path.Combine(account.HomeDir!, "sessions", "3.json"), "{\"pid\":3,\"sess");
        Save(Path.Combine(account.HomeDir!, "sessions", "4.json"), "[1]");
        Assert.Empty(watch.Look([account], default));
    }

    [Fact]
    public void AProgramIsOnlyKnownByTheStartItsFileNames()
    {
        var account = Of(Provider.Claude);
        void Name(int id, string more)
        {
            var file = Session(account, id, "busy");
            File.WriteAllText(file, File.ReadAllText(file).TrimEnd().TrimEnd('}') + more + "}");
        }
        Name(1, "");
        Name(2, ",\"procStart\":\"" + running.GetValueOrDefault(2, now.AddMinutes(-15)).ToFileTime() + "\",\"pidDomain\":\"win32:pc\"");
        // Another program has the number now, and Linux has numbers of its own.
        Name(3, ",\"procStart\":\"123\"");
        Name(4, ",\"pidDomain\":\"linux:pc\"");
        Assert.Equal([(1, false), (2, true)], watch.Look([account], default).OrderBy(a => a.Process).Select(a => (a.Process, a.Started is not null)));
    }

    [Fact]
    public void ACopyInAnotherAccountIsASessionOfItsOwn()
    {
        var (one, other) = (Of(Provider.Claude), Of(Provider.Claude, "other"));
        Session(one, 1, "idle");
        Session(other, 1, "busy");
        Assert.Equal([("other", AgentState.Working), ("work", AgentState.Idle)], watch.Look([one, other], default).Select(a => (a.Home.Name, a.State)));
    }

    [Fact]
    public void TwoEntriesOfOneFolderAreLookedAtOnce()
    {
        var account = Of(Provider.Claude);
        Session(account, 1, "busy");
        Assert.Single(watch.Look([account, account with { Name = "again" }, Of(Provider.Claude, "empty"), Of(Provider.Antigravity)], default));
    }

    [Fact]
    public void CodexWorksFromTheBeginningOfATurnToItsEnd()
    {
        var account = Of(Provider.ChatGpt);
        var file = Codex(account, 1, Turn("task_started"), Codexed("Looking at it"));
        // Nothing runs, so this turn was cut off.
        Assert.Empty(watch.Look([account], default));

        codex.Add(now.AddHours(-1));
        var agent = Assert.Single(watch.Look([account], default));
        Assert.Equal((AgentState.Working, "Looking at it", Id(1)), (agent.State, agent.Steps[^1], agent.Id));

        File.AppendAllText(file, Line("event_msg", new { type = "task_complete" }));
        Assert.Equal(AgentState.Idle, Assert.Single(watch.Look([account], default)).State);
        // Nothing tells when it is closed.
        now += AgentWatch.Finished + TimeSpan.FromMinutes(1);
        Assert.Empty(watch.Look([account], default));
    }

    private const string Needed = "[ ! ] Action Required | shop";

    [Theory]
    [InlineData(Needed, true)]
    [InlineData("[ . ] Action Required | shop", true)]
    [InlineData("[ ! ] Action Required", false)] // The name of the folder, while nothing is asked.
    [InlineData("[ ! ] Action Required | ", false)]
    [InlineData("shop | Action Required | x", false)]
    [InlineData("⠋ shop", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TheTitleOfCodexSaysWhetherItNeedsThePerson(string? title, bool asks) => Assert.Equal(asks, AgentWatch.Asks(title));

    [Fact]
    public void CodexWaitsForAsLongAsItsTitleSaysSo()
    {
        var account = Of(Provider.ChatGpt);
        var file = Codex(account, 1, Turn("task_started"), Codexed("Looking at it"));
        codex.Add(now.AddHours(-1));
        running[70] = now.AddHours(-1);
        var (title, asked) = ("⠋ shop", new List<string>());
        var titled = Titled(path => { asked.Add(Path.GetFileName(path)); return 70; }, _ => title);
        Assert.Equal((AgentState.Working, 70, 0), (One().State, One().Terminal, One().Process));
        title = Needed;
        var began = now;
        Assert.Equal((AgentState.Waiting, began, (AgentState?)AgentState.Working, "a permission or an answer"), (One().State, One().Since, One().Otherwise, One().WaitingFor));
        now += TimeSpan.FromSeconds(30);
        Assert.Equal(began, One().Since);
        title = "⠋ shop";
        Assert.Equal((AgentState.Working, (AgentState?)null), (One().State, One().Otherwise));
        // A helper can ask after the turn has ended.
        File.AppendAllText(file, Line("event_msg", new { type = "task_complete" }));
        Assert.Equal(AgentState.Idle, One().State);
        title = Needed;
        Assert.Equal((AgentState.Waiting, now, (AgentState?)AgentState.Idle), (One().State, One().Since, One().Otherwise));
        Assert.Equal([$"{Id(1)}.lock"], asked);

        Agent One() => Assert.Single(titled.Look([account], default));
    }

    [Fact]
    public void ATitleBelongsToOneSessionOfItsTerminal()
    {
        var account = Of(Provider.ChatGpt);
        Codex(account, 1, Turn("task_started"));
        Codex(account, 2, Turn("task_complete"));
        Codex(account, 3, Turn("task_started"));
        codex.Add(now.AddHours(-1));
        running[70] = running[71] = now.AddHours(-1);
        // The first two are in one terminal, as after /new.
        var found = Titled(path => path.Contains(Id(3)) ? 71 : 70, process => process == 70 ? Needed : "shop").Look([account], default);
        Assert.Equal([AgentState.Waiting, AgentState.Idle, AgentState.Working], new[] { 1, 2, 3 }.Select(i => found.Single(a => a.Id == Id(i)).State));
    }

    [Fact]
    public void WhoHasASessionOpenIsAskedAgainOnlyWhenItMayHaveChanged()
    {
        var account = Of(Provider.ChatGpt);
        var file = Codex(account, 1, Turn("task_started"));
        codex.Add(now.AddHours(-1));
        running[70] = running[71] = now.AddHours(-1);
        var (holder, asked, seconds) = ((int?)0, 0, 0);
        var titled = Titled(_ => { asked++; return holder; }, _ => Needed);
        Look(AgentState.Working, 1);
        Look(AgentState.Working, 1);
        holder = 70;
        Written();
        Look(AgentState.Waiting, 2);
        Written();
        Look(AgentState.Waiting, 2);
        // It was closed. Another program goes on with it, which can't be told at first.
        running.Remove(70);
        holder = null;
        Look(AgentState.Waiting, 3);
        holder = 71;
        Look(AgentState.Waiting, 4);
        // The same, but the first one still runs.
        File.AppendAllText(file, Line("event_msg", new { type = "task_complete" }));
        Look(AgentState.Waiting, 4);
        File.AppendAllText(file, Line("event_msg", new { type = "task_started" }));
        Look(AgentState.Waiting, 5);

        void Written() => File.SetLastWriteTimeUtc(file, now.UtcDateTime.AddSeconds(++seconds));
        void Look(AgentState state, int times) { Assert.Equal(state, Assert.Single(titled.Look([account], default)).State); Assert.Equal(times, asked); }
    }

    [Fact]
    public void ASessionIsOnScreenOnlyWhenItsTitleSaysSo()
    {
        var account = Of(Provider.ChatGpt);
        var file = Codex(account, 1, Turn("task_complete"));
        Codex(account, 2, Turn("task_started"));
        codex.Add(now.AddHours(-1));
        running[70] = now.AddHours(-1);
        string? title = null;
        var titled = Titled(_ => 70, _ => title);
        Assert.All(titled.Look([account], default), a => Assert.False(a.IsOnScreen));
        title = "shop";
        Assert.Equal([Id(2)], titled.Look([account], default).Where(a => a.IsOnScreen).Select(a => a.Id));
        // A plan counts only when it was the last thing.
        File.AppendAllText(file, Line("event_msg", new { type = "task_started" }) + Line("event_msg", new { type = "item_completed", item = new { type = "Plan", text = "1. Look" } }));
        Assert.False(First().HasPlan);
        File.AppendAllText(file, Line("event_msg", new { type = "task_complete" }));
        Assert.True(First().HasPlan);
        File.AppendAllText(file, Line("event_msg", new { type = "token_count" }));
        Assert.True(First().HasPlan);
        File.AppendAllText(file, Line("event_msg", new { type = "task_started" }) + Line("event_msg", new { type = "task_complete" }));
        Assert.False(First().HasPlan);

        Agent First() => titled.Look([account], default).Single(a => a.Id == Id(1));
    }

    [Fact]
    public void ANewTurnBetweenTwoLooksCanBeOfAnotherProgram()
    {
        var account = Of(Provider.ChatGpt);
        var file = Codex(account, 1, Turn("task_started"));
        codex.Add(now.AddHours(-1));
        running[70] = running[71] = now.AddHours(-1);
        var holder = 70;
        var titled = Titled(_ => holder, _ => "shop");
        Assert.Equal(70, Assert.Single(titled.Look([account], default)).Terminal);
        // It was at work both times, and the first program still runs.
        holder = 71;
        now += TimeSpan.FromSeconds(2);
        File.AppendAllText(file, Line("event_msg", new { type = "task_complete" }) + Line("event_msg", new { type = "task_started" }));
        Assert.Equal((AgentState.Working, 71), Assert.Single(titled.Look([account], default)) is var one ? (one.State, one.Terminal) : default);
    }

    [Fact]
    public void OneThatAsksLongAfterItsTurnIsFoundAtTheFirstLook()
    {
        var account = Of(Provider.ChatGpt);
        Codex(account, 1, Turn("task_complete"));
        Codex(account, 2, Turn("task_complete"));
        codex.Add(now.AddHours(-1));
        running[70] = now.AddHours(-1);
        now += AgentWatch.Finished + TimeSpan.FromMinutes(1);
        var asked = 0;
        var titled = Titled(path => { asked++; return path.Contains(Id(1)) ? 70 : 0; }, _ => Needed);
        for (var i = 0; i < 3; i++) Assert.Equal((Id(1), AgentState.Waiting), Assert.Single(titled.Look([account], default)) is var one ? (one.Id, one.State) : default);
        Assert.Equal(2, asked);
    }

    [Fact]
    public void ATitleThatCantBeReadChangesNothing()
    {
        var account = Of(Provider.ChatGpt);
        Codex(account, 1, Turn("task_started"));
        codex.Add(now.AddHours(-1));
        running[70] = now.AddHours(-1);
        string? title = null;
        var titled = Titled(_ => 70, _ => title);
        Assert.Equal(AgentState.Working, Look().State);
        title = Needed;
        var began = Look().Since;
        (title, now) = (null, now.AddSeconds(4));
        Assert.Equal((AgentState.Waiting, began), (Look().State, Look().Since));
        title = "shop";
        Assert.Equal(AgentState.Working, Look().State);
        // Codex ended while it asked, and asks again later.
        title = Needed;
        Look();
        var start = codex[0];
        codex.Clear();
        Assert.Empty(titled.Look([account], default));
        codex.Add(start);
        now = now.AddSeconds(4);
        Assert.Equal(now, Look().Since);

        Agent Look() => Assert.Single(titled.Look([account], default));
    }

    [Fact]
    public void OneThatAsksStaysInTheListAlsoLongAfterItsTurn()
    {
        var account = Of(Provider.ChatGpt);
        Codex(account, 1, Turn("task_complete"));
        codex.Add(now.AddHours(-1));
        running[70] = now.AddHours(-1);
        var title = "shop";
        var titled = Titled(_ => 70, _ => title);
        Assert.Single(titled.Look([account], default));
        now += AgentWatch.Finished + TimeSpan.FromMinutes(1);
        Assert.Empty(titled.Look([account], default));
        title = Needed;
        Assert.Equal(AgentState.Waiting, Assert.Single(titled.Look([account], default)).State);
        title = "shop";
        Assert.Empty(titled.Look([account], default));
    }

    private AgentWatch Titled(Func<string, int?> holder, Func<int, string?> title) =>
        new(id => running.TryGetValue(id, out var at) ? at : null, () => codex, () => now, holder, title);

    [Fact]
    public void WindowsTellsWhoHasAFileOpen()
    {
        var file = Save(Path.Combine(root, "a.lock"), "");
        Assert.Equal(0, FileHolder.Of(file));
        using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal(Environment.ProcessId, FileHolder.Of(file));
        Assert.Equal(0, FileHolder.Of(Path.Combine(root, "none.lock")));
    }

    [Fact]
    public void AnswersAboutAConsoleAreReadCarefully()
    {
        Assert.Equal(((nint)12, "a\tb"), ConsoleHelper.Read("12\ta\tb"));
        Assert.Equal(((nint)0, ""), ConsoleHelper.Read("0\t"));
        Assert.Null(ConsoleHelper.Read("-"));
        Assert.Null(ConsoleHelper.Read("x\ta"));
        Assert.Null(new ConsoleHelper(Path.Combine(root, "omnigraft.exe")).Ask(1));
    }

    [Fact]
    public void AnUnfinishedTurnFromBeforeCodexBeganIsNotAtWork()
    {
        var account = Of(Provider.ChatGpt);
        Codex(account, 1, Turn("task_started"));
        codex.Add(now.AddHours(1));
        Assert.Empty(watch.Look([account], default));
    }

    [Theory]
    [InlineData(300_000)]
    [InlineData(5_000_000)]
    public void ALongTurnIsStillAtWork(int size)
    {
        var account = Of(Provider.ChatGpt);
        codex.Add(now.AddHours(-1));
        var filler = Enumerable.Repeat(("response_item", (object)new { type = "other", text = new string('x', 10_000) }), size / 10_000).ToArray();
        var file = Codex(account, 1, [Turn("task_started"), .. filler]);
        Assert.Equal(AgentState.Working, Assert.Single(watch.Look([account], default)).State);
        // What is added says nothing about the turn, which still goes on.
        File.AppendAllText(file, string.Concat(filler.Take(3).Select(f => Line(f.Item1, f.Item2))));
        Assert.Equal(AgentState.Working, Assert.Single(watch.Look([account], default)).State);
    }

    [Fact]
    public void TheNearestProgramWithAWindowIsTaken()
    {
        DateTime At(int minute) => new(2030, 5, 14, 12, minute, 0);
        var all = new Dictionary<int, (int, string, DateTime)>
        {
            [1] = (0, "explorer.exe", At(0)), [2] = (1, "WindowsTerminal.exe", At(1)), [3] = (2, "pwsh.exe", At(2)), [4] = (3, "claude.exe", At(3)),
            [5] = (1, "claude.exe", At(3)),
            // The parent ended, and another program has its number now.
            [6] = (2, "claude.exe", At(0)), [7] = (99, "claude.exe", At(0)),
        };
        int? Above(int id) => SessionWindow.Above(id, all, p => p is 1 or 2);
        Assert.Equal((2, 2, null, null, null, null), (Above(4), Above(2), Above(5), Above(6), Above(7), Above(50)));
    }

    [Fact]
    public void ACommandInTheBackgroundIsWorkAndASpareSessionIsNone()
    {
        var account = Of(Provider.Claude);
        Session(account, 1, "shell");
        foreach (var (id, more) in new[] { (2, "\"spare\":true"), (3, "\"parkedJobId\":\"x\""), (4, "\"kind\":\"daemon\"") })
        {
            var file = Session(account, id, "idle");
            File.WriteAllText(file, "{" + more + "," + File.ReadAllText(file)[1..]);
        }
        var agent = Assert.Single(watch.Look([account], default));
        Assert.Equal((AgentState.Working, true), (agent.State, agent.IsBackground));
    }

    [Fact]
    public void AFileThatIsHalfWrittenCountsAsBefore()
    {
        var account = Of(Provider.Claude);
        var file = Session(account, 1, "busy");
        Assert.Single(watch.Look([account], default));
        File.WriteAllText(file, "{\"pid\":1,");
        Assert.Equal(AgentState.Working, Assert.Single(watch.Look([account], default)).State);
        File.Delete(file);
        Assert.Empty(watch.Look([account], default));
    }

    /// Windows names the old time in the list of a folder until the file is closed.
    [Fact]
    public void AnOldConversationThatCodexWritesToIsFound()
    {
        var account = Of(Provider.ChatGpt);
        var file = Codex(account, 1, Turn("task_started"));
        File.SetLastWriteTimeUtc(file, now.UtcDateTime.AddDays(-3));
        codex.Add(now.AddHours(-1));
        Assert.Empty(watch.Look([account], default));
        using var held = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        held.Write(System.Text.Encoding.UTF8.GetBytes(Line("event_msg", new { type = "task_started" })));
        held.Flush();
        Assert.Equal(AgentState.Working, Assert.Single(watch.Look([account], default)).State);
    }

    [Fact]
    public void ATurnThatHasLongBeenSilentIsInDoubt()
    {
        var account = Of(Provider.ChatGpt);
        var file = Codex(account, 1, Turn("task_started"));
        codex.Add(now.AddHours(-9));
        File.SetLastWriteTimeUtc(file, now.UtcDateTime - AgentWatch.Doubtful - TimeSpan.FromMinutes(1));
        Assert.Equal(AgentState.Unknown, Assert.Single(watch.Look([account], default)).State);
    }

    [Fact]
    public void ACodexRecordThatWasOnlyBegunIsFoundSoon()
    {
        var account = Of(Provider.ChatGpt);
        codex.Add(now.AddHours(-1));
        var file = Codex(account, 1, Turn("task_started"));
        var whole = File.ReadAllText(file);
        File.WriteAllText(file, whole[..20]);
        File.SetLastWriteTimeUtc(file, now.UtcDateTime);
        Assert.Empty(watch.Look([account], default));
        File.WriteAllText(file, whole);
        File.SetLastWriteTimeUtc(file, now.UtcDateTime);
        now += TimeSpan.FromSeconds(6);
        Assert.Single(watch.Look([account], default));
    }

    [Fact]
    public void ANewConversationIsFoundSoonAndOneThatIsNotThereIsNotLookedForAgain()
    {
        var account = Of(Provider.Claude);
        Session(account, 1, "idle");
        Assert.Null(Assert.Single(watch.Look([account], default)).Chat);
        Chat(account, 1, Said("user", "Fix it"));
        now += TimeSpan.FromSeconds(6);
        Assert.Null(Assert.Single(watch.Look([account], default)).Chat);
        // It was asked something.
        Session(account, 1, "busy", minutesAgo: 1);
        Assert.NotNull(Assert.Single(watch.Look([account], default)).Chat);
    }

    [Fact]
    public void HelpersAtWorkCountAsWritten()
    {
        var account = Of(Provider.Claude);
        Session(account, 1, "busy", minutesAgo: 200);
        Chat(account, 1, Said("user", "Fix it"));
        var main = Path.Combine(account.HomeDir!, "projects", "C--work-shop", Id(1) + ".jsonl");
        File.SetLastWriteTimeUtc(main, now.UtcDateTime.AddMinutes(-200));
        Assert.True(now - Assert.Single(watch.Look([account], default)).Written > TimeSpan.FromHours(3));
        Save(Path.Combine(Path.ChangeExtension(main, null), "subagents", "workflows", "w", "agent-1.jsonl"), "{}\n");
        Assert.True(now - Assert.Single(watch.Look([account], default)).Written < TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void OnlyTheVeryProgramOfASessionIsStopped()
    {
        using var program = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ping", "-n 60 127.0.0.1") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        try
        {
            var agent = new Agent(Of(Provider.Claude), "a", AgentState.Working, null) { Process = program.Id };
            Assert.Equal(StopResult.Failed, AgentWatch.Stop(agent));
            // Its number belonged to an earlier one.
            Assert.Equal(StopResult.Gone, AgentWatch.Stop(agent with { Started = program.StartTime.AddMinutes(-1) }));
            Assert.False(program.HasExited);
            Assert.Equal(StopResult.Stopped, AgentWatch.Stop(agent with { Started = program.StartTime }));
            Assert.True(program.WaitForExit(20_000));
            Assert.Equal(StopResult.Gone, AgentWatch.Stop(agent with { Started = program.StartTime }));
        }
        finally { if (!program.HasExited) program.Kill(); }
    }

    [Fact]
    public void ARecordInUseIsRead()
    {
        var account = Of(Provider.Claude);
        var file = Session(account, 1, "busy");
        using var held = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        Assert.Single(watch.Look([account], default));
    }
}
