using System.Diagnostics;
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
    public void TheCachedTextIsToldOnlyWhileASessionOfClaudeWaits()
    {
        var (claude, codex) = (Of(Provider.Claude), Of(Provider.ChatGpt, "codex"));
        object Answer() => new { type = "assistant", uuid = Guid.NewGuid().ToString(), timestamp = now, cwd = @"C:\work\shop", isSidechain = false,
            message = new { role = "assistant", content = "Done", usage = new { cache_read_input_tokens = 900, cache_creation_input_tokens = 100, cache_creation = new { ephemeral_1h_input_tokens = 100, ephemeral_5m_input_tokens = 0 } } } };
        foreach (var (id, status) in new[] { (1, "idle"), (2, "busy"), (3, "waiting") }) { Session(claude, id, status); Chat(claude, id, Said("user", "Fix it"), Answer()); }
        this.codex.Add(now.AddMinutes(-10));
        Codex(codex, 4, Turn("task_started"), Codexed("Done"), Turn("task_complete"));
        var agents = watch.Look([claude, codex], default).ToDictionary(a => a.Id);
        Assert.Equal([now.AddHours(1), null, now.AddHours(1), null], new[] { 1, 2, 3, 4 }.Select(i => agents[Id(i)].Cache?.Until));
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

    /// Program 70 is the server of Codex. It has all sessions open, and no title.
    private AgentWatch Served(Dictionary<int, string?> titles, Func<CodexUsers?>? users = null, Func<string, int?>? holder = null) =>
        new(id => running.TryGetValue(id, out var start) ? start : null, () => codex, () => now, holder ?? (_ => 70), titles.GetValueOrDefault, _ => users is null ? new([70, .. titles.Keys], [70]) : users(), _ => [69, 70]);
    private static void Named(Account account, params (int Id, string Name)[] names) => Save(Path.Combine(account.HomeDir!, "session_index.jsonl"), string.Concat(names.Select(n => Json(new { id = Id(n.Id), thread_name = n.Name }))));

    private void InFolder(Account account, int id, string folder, params (string, object)[] lines)
    {
        var file = Codex(account, id, lines);
        File.WriteAllText(file, File.ReadAllText(file).Replace(@"C:\\work\\shop", folder.Replace(@"\", @"\\")));
    }

    [Fact]
    public void InAServerTheOnlyTerminalTellsWhetherCodexWaits()
    {
        var account = Of(Provider.ChatGpt);
        var file = Codex(account, 1, Turn("task_started"));
        Codex(account, 2, Turn("task_complete"));
        codex.Add(now.AddHours(-1));
        foreach (var id in new[] { 70, 80 }) running[id] = now.AddHours(-1);
        // The server's own programs have no title.
        var titles = new Dictionary<int, string?> { [70] = null, [79] = null, [80] = Needed };
        var watch = Served(titles);
        var agents = watch.Look([account], default);
        Assert.Equal([(Id(1), AgentState.Waiting, true), (Id(2), AgentState.Idle, false)], agents.Select(a => (a.Id, a.State, a.IsOnScreen)));
        Assert.All(agents, a => Assert.Equal((70, 80), (a.Server, a.Terminal)));
        Assert.Equal((AgentState?)AgentState.Working, agents[0].Otherwise);
        // It can't be read for a moment, and is read again.
        titles[80] = null;
        Assert.Equal(AgentState.Waiting, watch.Look([account], default)[0].State);
        titles[80] = "⠋ shop";
        Assert.Equal((AgentState.Working, true), watch.Look([account], default)[0] is var one ? (one.State, one.IsOnScreen) : default);
        // The terminal is closed, and the server goes on.
        titles.Remove(80);
        codex.Add(now);
        Assert.Equal((AgentState.Working, false, 70, 0), watch.Look([account], default)[0] is var gone ? (gone.State, gone.IsOnScreen, gone.Server, gone.Terminal) : default);
    }

    [Fact]
    public void InAServerTheProjectTellsWhichTerminalShowsWhat()
    {
        var account = Of(Provider.ChatGpt);
        Save(Path.Combine(root, "till", ".git", "HEAD"), "ref: refs/heads/main");
        // Codex passes over an empty one.
        Directory.CreateDirectory(Path.Combine(root, "till", "sub", ".git"));
        Codex(account, 1, Turn("task_started"));
        InFolder(account, 2, Path.Combine(root, "till", "src"), Turn("task_started"));
        InFolder(account, 3, @"C:\work\others", Turn("task_started"));
        codex.Add(now.AddHours(-1));
        var agents = Served(new() { [80] = "⠋ shop", [81] = "[ . ] Action Required | till", [82] = "something of my own" }).Look([account], default).ToDictionary(a => a.Id);
        Assert.Equal((AgentState.Working, 80, true), Said(1));
        Assert.Equal((AgentState.Waiting, 81, true), Said(2));
        Assert.Equal((AgentState.Working, 0, false), Said(3));

        (AgentState, int, bool) Said(int id) => (agents[Id(id)].State, agents[Id(id)].Terminal, agents[Id(id)].IsOnScreen);
    }

    [Theory]
    [InlineData("shop", "shop", false)]
    // All that work there ask.
    [InlineData(Needed, "[ . ] Action Required | shop", true)]
    [InlineData("[ ! ] Action Required | mine", "[ . ] Action Required | mine", true)]
    public void InAServerTwoTerminalsOfOneProjectAreNotMixedUp(string first, string second, bool asks)
    {
        var account = Of(Provider.ChatGpt);
        for (var i = 1; i < 3; i++) Codex(account, i, Turn("task_started"));
        codex.Add(now.AddHours(-1));
        var agents = Served(new() { [80] = first, [81] = second }).Look([account], default);
        Assert.Equal(asks ? 2 : 0, agents.Count(a => a.State == AgentState.Waiting));
        Assert.All(agents.Where(a => a.State == AgentState.Waiting), a => Assert.Equal("a permission or an answer", a.WaitingFor));
        Assert.All(agents, a => Assert.Equal((false, 0), (a.IsOnScreen, a.Terminal)));
    }

    [Fact]
    public void InAServerOneOfSeveralThatMayWaitIsNotHidden()
    {
        var account = Of(Provider.ChatGpt);
        for (var i = 1; i < 3; i++) Codex(account, i, Turn("task_started"));
        codex.Add(now.AddHours(-1));
        var agents = Served(new() { [80] = Needed, [81] = "⠋ shop" }).Look([account], default);
        Assert.All(agents, a => Assert.Equal((AgentState.Waiting, "a permission or an answer, here or in another session"), (a.State, a.WaitingFor)));
    }

    [Theory]
    // Nothing works in a new terminal, so what works belongs to one that was closed.
    [InlineData("shop", 1, false)]
    [InlineData("⠋ shop", 1, true)]
    [InlineData("⠋ shop", 2, false)]
    // It was opened during the turn, and works on something of its own.
    [InlineData("⠋ shop", 1, false, null, 1)]
    [InlineData("⠋ Fix the login | shop", 1, true, "Fix the login")]
    [InlineData("⠋ Fix the login | shop", 1, true, "Fix the login", 1)]
    [InlineData("⠋ Fix the login | shop", 2, false, "Fix the login")]
    // An old one with the same name, in which nothing works.
    [InlineData("Fix the login | shop", 1, false, "Fix the login")]
    // A helper can ask after the turn.
    [InlineData("Fix the login | shop", 1, true, "Fix the login", -60, "task_complete")]
    [InlineData("shop", 1, false, null, -60, "task_complete")]
    public void InAServerTheLikeliestSessionIsNotAlwaysTheOneOnScreen(string title, int sessions, bool isSure, string? name = null, int openedAt = -60, string last = "task_started")
    {
        var account = Of(Provider.ChatGpt);
        for (var i = 1; i <= sessions; i++) Codex(account, i, Turn(last));
        running[80] = now.AddMinutes(openedAt);
        codex.Add(now.AddHours(-1));
        if (name is not null) Named(account, Enumerable.Range(1, sessions).Select(i => (i, name)).ToArray());
        var one = Assert.Single(Served(new() { [80] = title }).Look([account], default), a => a.IsOnScreen);
        Assert.Equal(isSure, one.IsSure);
    }

    [Fact]
    public void InAServerNothingIsSureWhileARecordWasNotLookedInto()
    {
        var account = Of(Provider.ChatGpt);
        Codex(account, 1, Turn("task_started"));
        codex.Add(now.AddHours(-1));
        running[80] = now.AddHours(-1);
        var watch = Served(new() { [80] = "⠋ shop" });
        bool IsSure() => Assert.Single(watch.Look([account], default), a => a.IsOnScreen).IsSure;
        Assert.True(IsSure());
        // It can be the one that the terminal shows now.
        var file = Codex(account, 2, Turn("task_started"));
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"vscode\"", "{\"subagent\":\"other\"}"));
        Assert.False(IsSure());
        // It is only a helper.
        now = now.AddMinutes(1);
        Assert.True(IsSure());
    }

    [Fact]
    public void InAServerTheNameOfAConversationTellsItApart()
    {
        var account = Of(Provider.ChatGpt);
        for (var i = 1; i < 4; i++) Codex(account, i, Turn(i == 3 ? "task_complete" : "task_started"));
        codex.Add(now.AddHours(-1));
        var titles = new Dictionary<int, string?> { [80] = "[ ! ] Action Required | Fix the login | shop", [81] = "⠋ A much longer name of ... | shop" };
        var watch = Served(titles);
        Assert.Equal(2, watch.Look([account], default).Count(a => a.WaitingFor.EndsWith("another session")));
        // They got their names a moment ago, which is noticed.
        Named(account, (1, "Fix the login"), (2, "A much longer name of a conversation"));
        watch = Served(titles);
        var agents = watch.Look([account], default).ToDictionary(a => a.Id);
        Assert.Equal((AgentState.Waiting, 80, true, "a permission or an answer"), (agents[Id(1)].State, agents[Id(1)].Terminal, agents[Id(1)].IsOnScreen, agents[Id(1)].WaitingFor));
        Assert.Equal((AgentState.Working, 81, true), (agents[Id(2)].State, agents[Id(2)].Terminal, agents[Id(2)].IsOnScreen));
        Assert.Equal((0, false), (agents[Id(3)].Terminal, agents[Id(3)].IsOnScreen));
        Named(account, (1, "Fix the login"), (2, "A much longer name of a conversation"), (3, "Something new"));
        titles[80] = "Something new | shop";
        watch.Look([account], default);
        Assert.Equal([Id(2), Id(3)], watch.Look([account], default).Where(a => a.IsOnScreen).Select(a => a.Id).Order());
    }

    [Fact]
    public void InAServerATerminalDoesNotShowASessionOfAnotherProject()
    {
        var account = Of(Provider.ChatGpt);
        Codex(account, 1, Turn("task_complete"));
        // Its terminal was closed, and it works on.
        InFolder(account, 2, @"C:\work\till", Turn("task_started"));
        codex.Add(now.AddHours(-1));
        var agents = Served(new() { [80] = Needed }).Look([account], default).ToDictionary(a => a.Id);
        Assert.Equal((AgentState.Waiting, 80, true), (agents[Id(1)].State, agents[Id(1)].Terminal, agents[Id(1)].IsOnScreen));
        Assert.Equal((AgentState.Working, 0, false), (agents[Id(2)].State, agents[Id(2)].Terminal, agents[Id(2)].IsOnScreen));
    }

    [Fact]
    public void InAServerALongProjectIsRecognized()
    {
        var account = Of(Provider.ChatGpt);
        InFolder(account, 1, @"C:\work\a-project-with-a-long-name", Turn("task_started"));
        InFolder(account, 2, @"C:\work\till", Turn("task_started"));
        codex.Add(now.AddHours(-1));
        Assert.Equal([Id(1)], Served(new() { [80] = "[ ! ] Action Required | a-project-with-a-long..." }).Look([account], default).Where(a => a is { State: AgentState.Waiting, IsOnScreen: true }).Select(a => a.Id));
    }

    [Fact]
    public void AnotherProgramWithoutATitleIsNotTheServer()
    {
        var account = Of(Provider.ChatGpt);
        // Such as in the ChatGPT app.
        Codex(account, 1, Turn("task_started"));
        codex.Add(now.AddHours(-1));
        var one = Assert.Single(Served(new() { [80] = Needed }, holder: _ => 60).Look([account], default));
        Assert.Equal((AgentState.Working, false, 0, 60), (one.State, one.IsOnScreen, one.Server, one.Terminal));
    }

    [Fact]
    public void InAServerANameThatIsNotListedShowsNone()
    {
        var account = Of(Provider.ChatGpt);
        // Left from a closed terminal, while the open one shows an old conversation that has done nothing yet.
        Codex(account, 1, Turn("task_started"));
        codex.Add(now.AddHours(-1));
        Named(account, (1, "Tidy up"));
        var titles = new Dictionary<int, string?> { [80] = "Fix the login | shop" };
        var watch = Served(titles);
        Assert.Equal((AgentState.Working, false), Assert.Single(watch.Look([account], default)) is var one ? (one.State, one.IsOnScreen) : default);
        titles[80] = "[ ! ] Action Required | Fix the login | shop";
        one = Assert.Single(watch.Look([account], default));
        Assert.Equal((AgentState.Waiting, false, "a permission or an answer, here or in another session"), (one.State, one.IsOnScreen, one.WaitingFor));
        // It got that name just now, which is read a minute after the last time.
        Named(account, (1, "Fix the login"));
        watch.Look([account], default);
        now = now.AddMinutes(1);
        watch.Look([account], default);
        one = Assert.Single(watch.Look([account], default));
        Assert.Equal((true, "a permission or an answer"), (one.IsOnScreen, one.WaitingFor));
    }

    [Fact]
    public void InAServerOnlySessionsWithTheNameInTheTitleAreMeant()
    {
        var account = Of(Provider.ChatGpt);
        Codex(account, 1, Turn("task_complete"));
        Codex(account, 2, Turn("task_complete"));
        Codex(account, 3, Turn("task_started"));
        codex.Add(now.AddHours(-1));
        Named(account, (1, "Fix the login"), (2, "Fix the login"), (3, "Tidy up"));
        var agents = Served(new() { [80] = "[ ! ] Action Required | Fix the login | shop" }).Look([account], default);
        Assert.Equal(AgentState.Working, agents.Single(a => a.Id == Id(3)).State);
        Assert.False(agents.Single(a => a.Id == Id(3)).IsOnScreen);
        Assert.EndsWith("or in another session", Assert.Single(agents, a => a.State == AgentState.Waiting).WaitingFor);
    }

    [Fact]
    public void InAServerATerminalWithATitleOfItsOwnShowsNone()
    {
        var account = Of(Provider.ChatGpt);
        Codex(account, 1, Turn("task_started"));
        codex.Add(now.AddHours(-1));
        Assert.Equal((AgentState.Waiting, false), Assert.Single(Served(new() { [80] = "[ ! ] Action Required | gpt" }).Look([account], default)) is var one ? (one.State, one.IsOnScreen) : default);
    }

    [Fact]
    public void InAServerAHelperThatAsksIsNotTakenForTheOneAtWork()
    {
        var account = Of(Provider.ChatGpt);
        Codex(account, 1, Turn("task_started"));
        Codex(account, 2, Turn("task_complete"));
        codex.Add(now.AddHours(-1));
        Assert.EndsWith("or in another session", Served(new() { [80] = Needed, [81] = "shop" }).Look([account], default).Single(a => a.State == AgentState.Waiting).WaitingFor);
    }

    [Theory]
    [InlineData(2, "a permission or an answer")]
    [InlineData(3, "a permission or an answer, here or in another session")]
    public void InAServerAsManyWaitAsTerminalsAsk(int sessions, string what)
    {
        var account = Of(Provider.ChatGpt);
        for (var i = 1; i <= sessions; i++) Codex(account, i, Turn("task_complete"));
        codex.Add(now.AddHours(-1));
        Assert.Equal([what, what], Served(new() { [80] = Needed, [81] = Needed }).Look([account], default).Where(a => a.State == AgentState.Waiting).Select(a => a.WaitingFor));
    }

    [Fact]
    public void ASessionThatLeftTheServerIsNoticed()
    {
        var account = Of(Provider.ChatGpt);
        Codex(account, 1, Turn("task_complete"));
        codex.Add(now.AddHours(-1));
        running[70] = running[80] = running[90] = now.AddHours(-1);
        var (holder, users) = (70, new CodexUsers([70, 80], [70]));
        var watch = Served(new() { [80] = "shop", [90] = "shop" }, () => users, _ => holder);
        Assert.Equal(80, Assert.Single(watch.Look([account], default)).Terminal);
        // It goes on with "--no-daemon".
        (holder, users) = (90, new([70, 80, 90], [70, 90]));
        codex.Add(now);
        watch.Look([account], default);
        // Its own terminal is surely the one that shows it.
        Assert.Equal((90, 0, true, true), Assert.Single(watch.Look([account], default)) is var one ? (one.Terminal, one.Server, one.IsOnScreen, one.IsSure) : default);
    }

    [Theory]
    [InlineData("shop", "", "shop")]
    [InlineData("⠋ shop", "", "shop")]
    [InlineData("⠋ ⠙ | shop", "", "shop")]
    [InlineData("⠋ Login | part 2 | shop", "Login | part 2", "shop")]
    [InlineData("[ ! ] Action Required | Fix it | shop", "Fix it", "shop")]
    public void ATitleHasANameAndAProject(string title, string name, string project) => Assert.Equal((name, project), AgentWatch.PartsOf(title));

    [Fact]
    public void TheTerminalsOfAServerAreAskedForAgainWhenACodexBeganOrAfterSomeSeconds()
    {
        var account = Of(Provider.ChatGpt);
        Codex(account, 1, Turn("task_started"));
        codex.Add(now.AddHours(-1));
        running[80] = now.AddHours(-1);
        var (asked, found) = (0, (CodexUsers?)new([70, 80], [70]));
        var watch = Served(new() { [80] = Needed }, () => { asked++; return found; });
        Look(1); Look(1);
        codex.Add(now);
        Look(2);
        now += TimeSpan.FromSeconds(11);
        // When it can't be told, it stays as it was.
        found = null;
        Look(3); Look(4);

        void Look(int times) { Assert.Equal(AgentState.Waiting, Assert.Single(watch.Look([account], default)).State); Assert.Equal(times, asked); }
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
    public async Task LooksAtTheSameTimeDontSeeEachOther()
    {
        var file = Save(Path.Combine(root, "b.lock"), "");
        // It has the file open until it is told something.
        using var its = Process.Start(new ProcessStartInfo("cmd", $"/d /c \"set /p x= > \"{file}\"\"") { RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true })!;
        try
        {
            while (FileHolder.Of(file) != its.Id) { Assert.False(its.HasExited); await Task.Delay(20); }
            for (var round = 0; round < 3; round++)
                Assert.All(await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => FileHolder.Of(file)))), holder => Assert.Equal(its.Id, holder));
        }
        finally
        {
            its.StandardInput.Close();
            await its.WaitForExitAsync();
        }
    }

    [Fact]
    public void TheHelperForConsolesRestsWhenToldTo()
    {
        using var helper = new ConsoleHelper(Path.Combine(AppContext.BaseDirectory, "omnigraft.exe"));
        helper.Ask(Environment.ProcessId);
        Assert.True(helper.IsRunning);
        using (helper.Rest())
        {
            using (helper.Rest()) Assert.False(helper.IsRunning);
            Assert.Null(helper.Ask(Environment.ProcessId));
            Assert.False(helper.IsRunning);
        }
        helper.Ask(Environment.ProcessId);
        Assert.True(helper.IsRunning);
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
