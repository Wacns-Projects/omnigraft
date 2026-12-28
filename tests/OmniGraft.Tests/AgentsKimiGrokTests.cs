using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// The open sessions of Kimi and Grok, from made-up records that are written as their public sources of 2.11.1 and 1.0.45 do.
public sealed class AgentsKimiGrokTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-agents-newer-" + Guid.NewGuid().ToString("N"));
    private readonly string shop;
    private readonly Account kimi, grok;
    private readonly Dictionary<int, DateTimeOffset> running = [];
    private readonly AgentWatch watch;
    private readonly StoppedWatch stopped;
    private DateTimeOffset now = DateTimeOffset.UtcNow;

    public AgentsKimiGrokTests()
    {
        shop = Directory.CreateDirectory(Path.Combine(root, "shop")).FullName;
        Account Of(Provider app) => new() { Provider = app, Name = "work", DataDir = Path.Combine(root, $"{app}", "data"), HomeDir = Path.Combine(root, $"{app}", "home") };
        (kimi, grok) = (Of(Provider.Kimi), Of(Provider.Grok));
        DateTimeOffset? StartOf(int id) => running.TryGetValue(id, out var start) ? start : null;
        watch = new(StartOf, () => [], () => now);
        stopped = new(Path.Combine(root, "own"), StartOf, _ => [], _ => [], _ => null, () => now);
    }
    public void Dispose() => Directory.Delete(root, true);

    private static string Id(int number) => $"00000000-0000-4000-8000-{number:000000000000}";
    private static string Json(object value) => JsonSerializer.Serialize(value) + "\n";
    private static void Save(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
    private static void Add(string path, string text) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.AppendAllText(path, text); }
    private IReadOnlyList<Agent> Look() => watch.Look([kimi, grok], default);
    private Agent Only() => Assert.Single(Look());

    // Kimi
    private string KimiFolder(int id) => Path.Combine(kimi.HomeDir!, "sessions", "wd_shop_1", $"session_{Id(id)}");
    private string Wire(int id, string agent = "main") => Path.Combine(KimiFolder(id), "agents", agent, "wire.jsonl");
    private void Kimi(int id, int process = 21, string client = "kimi_code_cli", string? name = "Kimi Code CLI", object? pc = null, int openedMinutesAgo = 50)
    {
        Save(Path.Combine(KimiFolder(id), "state.json"), Json(new { title = $"Fix {id}", workDir = shop.Replace('\\', '/'), createdAt = now.AddMinutes(-60), updatedAt = now.AddMinutes(-30) }));
        Add(Wire(id), Json(new { type = "metadata", protocol_version = "1.4" }));
        Save(Path.Combine(kimi.HomeDir!, "locks", "sessions", $"session_{Id(id)}.lock"),
            Json(new { version = 1, token = "t", pid = process, hostname = pc ?? Environment.MachineName, startedAt = now.AddMinutes(-openedMinutesAgo).ToUnixTimeMilliseconds(), clientIdentity = client, clientDisplayName = name }));
        running.TryAdd(process, now.AddMinutes(-openedMinutesAgo - 1));
    }
    private void Says(int id, string type, double minutesAgo, object? more = null, string agent = "main")
    {
        var line = new Dictionary<string, object?> { ["type"] = type, ["time"] = now.AddMinutes(-minutesAgo).ToUnixTimeMilliseconds() };
        foreach (var field in JsonSerializer.SerializeToElement(more ?? new { }).EnumerateObject()) line[field.Name] = field.Value;
        Add(Wire(id, agent), Json(line));
    }
    private void Prompt(int id, double minutesAgo) => Says(id, "turn.prompt", minutesAgo, new { input = new[] { new { type = "text", text = "Fix it" } }, origin = new { kind = "user" } });
    private void Asks(int id, string request, string kind, double minutesAgo, string agent = "main") => Says(id, "interaction.request", minutesAgo, new { agentId = agent, id = request, kind, request = new { } }, agent);

    // Grok
    private readonly List<object> open = [];
    private string GrokFolder(int id) => Path.Combine(grok.HomeDir!, "sessions", Uri.EscapeDataString(shop), Id(id));
    private void Grok(int id, int process = 31, int openedMinutesAgo = 50)
    {
        Save(Path.Combine(GrokFolder(id), "summary.json"), Json(new { info = new { id = Id(id), cwd = shop }, session_summary = $"Look {id}", created_at = now.AddMinutes(-60), updated_at = now.AddMinutes(-30), num_messages = 2 }));
        Save(Path.Combine(GrokFolder(id), "updates.jsonl"), "");
        open.Add(new { session_id = Id(id), pid = process, cwd = shop, opened_at = now.AddMinutes(-openedMinutesAgo) });
        Save(Path.Combine(grok.HomeDir!, "active_sessions.json"), Json(open));
        running.TryAdd(process, now.AddMinutes(-openedMinutesAgo - 1));
    }
    private void Event(int id, string type, double minutesAgo, object? more = null)
    {
        var line = new Dictionary<string, object?> { ["ts"] = now.AddMinutes(-minutesAgo), ["type"] = type };
        foreach (var field in JsonSerializer.SerializeToElement(more ?? new { }).EnumerateObject()) line[field.Name] = field.Value;
        Add(Path.Combine(GrokFolder(id), "events.jsonl"), Json(line));
    }

    private void Same(DateTimeOffset expected, DateTimeOffset? was) => Assert.InRange(was!.Value, expected.AddMilliseconds(-2), expected.AddMilliseconds(2));

    [Fact]
    public void A_turn_of_Kimi_begins_and_ends_and_the_session_stays_while_it_is_open()
    {
        Kimi(1);
        Assert.Equal((AgentState.Idle, $"session_{Id(1)}", shop), (Only().State, Only().Id, Only().Folder));
        Prompt(1, 12);
        var agent = Only();
        Assert.Equal((AgentState.Working, "Fix 1", 21, running[21]), (agent.State, agent.Chat?.Title, agent.Process, agent.Started));
        Same(now.AddMinutes(-12), agent.Since);
        // What waits behind the turn is only taken out of the line.
        Says(1, "turn.cancel", 11, new { target = "queued" });
        Assert.Equal(AgentState.Working, Only().State);
        Says(1, "turn.ended", 3, new { reason = "completed", continuation = "none" });
        Assert.Equal(AgentState.Idle, Only().State);
        Same(now.AddMinutes(-3), Only().Since);
        // The next one was given up.
        Prompt(1, 2);
        Assert.Equal(AgentState.Working, Only().State);
        Says(1, "turn.cancel", 1);
        Assert.Equal(AgentState.Idle, Only().State);
        running.Remove(21);
        Assert.Empty(Look());
    }

    [Fact]
    public void A_turn_of_Kimi_that_another_one_follows_has_not_finished()
    {
        Kimi(1);
        Prompt(1, 12);
        Says(1, "turn.ended", 0.1, new { reason = "completed", continuation = "turn" });
        Assert.Equal(AgentState.Working, Only().State);
        // None came.
        now += TimeSpan.FromMinutes(1);
        Assert.Equal(AgentState.Idle, Only().State);
    }

    [Theory]
    [InlineData("approval", "a permission"), InlineData("question", "an answer"), InlineData("user_tool", "")]
    public void Kimi_waits_until_what_it_asked_is_answered(string kind, string waitsFor)
    {
        Kimi(1);
        Prompt(1, 12);
        Asks(1, "q1", kind, 4);
        var agent = Only();
        Assert.Equal((waitsFor.Length > 0 ? AgentState.Waiting : AgentState.Working, waitsFor), (agent.State, agent.WaitingFor));
        if (waitsFor.Length == 0) return;
        Same(now.AddMinutes(-4), agent.Since);
        Asks(1, "q2", kind, 3);
        Says(1, "interaction.resolved", 2, new { agentId = "main", id = "q1", response = new { } });
        Same(now.AddMinutes(-3), Only().Since);
        Says(1, "interaction.resolved", 1, new { agentId = "main", id = "q2", response = new { } });
        Assert.Equal((AgentState.Working, ""), (Only().State, Only().WaitingFor));
    }

    [Fact]
    public void What_a_helper_of_Kimi_asks_makes_the_session_wait()
    {
        Kimi(1);
        Prompt(1, 12);
        Asks(1, "q1", "approval", 4, "agent-0");
        Assert.Equal((AgentState.Waiting, "a permission", AgentState.Working), (Only().State, Only().WaitingFor, Only().Otherwise));
        Says(1, "turn.ended", 3, new { reason = "completed", continuation = "none" });
        Assert.Equal((AgentState.Waiting, AgentState.Idle), (Only().State, Only().Otherwise));
        Says(1, "interaction.resolved", 2, new { agentId = "agent-0", id = "q1" }, "agent-0");
        Assert.Equal(AgentState.Idle, Only().State);
    }

    private void Task(int id, string task, string type, double minutesAgo) => Says(id, type, minutesAgo, new { info = new { taskId = task } });

    [Fact]
    public void Kimi_has_not_finished_while_a_helper_works_on_in_the_background()
    {
        Kimi(1);
        Prompt(1, 12);
        Task(1, "t1", "task.started", 11);
        Says(1, "turn.prompt", 11, agent: "agent-0");
        Says(1, "turn.ended", 10, new { reason = "completed", continuation = "background" });
        Assert.Equal((AgentState.Working, false), (Only().State, Only().IsBackground));
        // It asks: that comes first, and nobody is told that the session has finished.
        Asks(1, "q1", "approval", 9, "agent-0");
        Assert.Equal((AgentState.Waiting, false, AgentState.Working), (Only().State, Only().IsBackground, Only().Otherwise));
        Says(1, "interaction.resolved", 8, new { agentId = "agent-0", id = "q1" }, "agent-0");
        // Between its end and the turn that Kimi begins for it.
        Says(1, "turn.ended", 0.2, new { reason = "completed", continuation = "none" }, "agent-0");
        Assert.Equal((AgentState.Working, false), (Only().State, Only().IsBackground));
        Task(1, "t1", "task.terminated", 0.1);
        Assert.Equal((AgentState.Working, false), (Only().State, Only().IsBackground));
        Prompt(1, 0.05);
        Assert.Equal(AgentState.Working, Only().State);
        Says(1, "turn.ended", 0, new { reason = "completed", continuation = "none" });
        Assert.Equal(AgentState.Idle, Only().State);
    }

    [Fact]
    public void A_command_that_Kimi_left_in_the_background_shows_as_one_until_it_ends()
    {
        // What an earlier program left behind has no end, and isn't there any more.
        Kimi(1);
        Task(1, "old", "task.started", 55);
        Prompt(1, 12);
        Task(1, "t1", "task.started", 11);
        Task(1, "t2", "task.started", 11);
        Says(1, "turn.ended", 10, new { reason = "completed", continuation = "background" });
        Assert.Equal((AgentState.Working, true), (Only().State, Only().IsBackground));
        Task(1, "t1", "task.terminated", 5);
        Assert.True(Only().IsBackground);
        Task(1, "t2", "task.terminated", 4);
        Assert.Equal((AgentState.Idle, false), (Only().State, Only().IsBackground));
    }

    [Fact]
    public void What_an_earlier_Kimi_left_in_the_background_is_not_at_work()
    {
        Kimi(1, openedMinutesAgo: 5);
        Prompt(1, 12);
        Task(1, "t1", "task.started", 11);
        Says(1, "turn.prompt", 11, agent: "agent-0");
        Says(1, "turn.ended", 10, new { reason = "completed", continuation = "background" });
        Assert.Equal((AgentState.Idle, false), (Only().State, Only().IsBackground));
    }

    /// Its turn mostly stands still for the helper, so it can't count as work for ever.
    [Fact]
    public void Behind_a_helper_that_asks_a_turn_counts_as_work_for_an_hour_at_most()
    {
        Kimi(1, openedMinutesAgo: 200);
        Prompt(1, 80);
        Asks(1, "q1", "approval", 79, "agent-0");
        foreach (var file in new[] { Wire(1), Wire(1, "agent-0") }) File.SetLastWriteTimeUtc(file, now.UtcDateTime.AddMinutes(-59));
        Assert.Equal((AgentState.Waiting, AgentState.Working), (Only().State, Only().Otherwise));
        now += TimeSpan.FromMinutes(2);
        Assert.Equal((AgentState.Waiting, AgentState.Unknown), (Only().State, Only().Otherwise));
    }

    [Fact]
    public void A_question_far_back_in_a_long_record_is_still_known()
    {
        Kimi(1);
        Prompt(1, 12);
        Asks(1, "q1", "question", 4);
        Assert.Equal(AgentState.Waiting, Only().State);
        for (var i = 0; i < 20; i++) Says(1, "context.append_loop_event", 3, new { @event = new { text = new string('x', 40_000) } });
        Assert.Equal(AgentState.Waiting, Only().State);
        // The same for a first look. The turn began before the part that is read first.
        Assert.Equal(AgentState.Waiting, Assert.Single(new AgentWatch(id => running.TryGetValue(id, out var start) ? start : null, () => [], () => now).Look([kimi], default)).State);
    }

    [Fact]
    public void What_an_earlier_program_began_is_not_at_work_and_waits_for_nothing()
    {
        Kimi(1, openedMinutesAgo: 5);
        Prompt(1, 12);
        Asks(1, "q1", "approval", 11);
        Assert.Equal((AgentState.Unknown, ""), (Only().State, Only().WaitingFor));
        Grok(2, openedMinutesAgo: 5);
        Event(2, "turn_started", 12, new { yolo_mode = false });
        Event(2, "permission_requested", 11, new { tool_name = "run_terminal_command" });
        Assert.All(Look(), a => Assert.Equal((AgentState.Unknown, ""), (a.State, a.WaitingFor)));
    }

    [Fact]
    public void A_session_whose_program_cannot_be_told_is_not_listed()
    {
        Kimi(1, pc: "another-pc");
        Prompt(1, 2);
        Assert.Empty(Look());
        // The number belongs to another program by now.
        Kimi(2, process: 22);
        running[22] = now.AddMinutes(-2);
        Assert.Empty(Look());
        // A mark of no session, and one that says nothing.
        Save(Path.Combine(kimi.HomeDir!, "locks", "sessions", "session_index.lock"), Json(new { version = 1, pid = 21, startedAt = now.ToUnixTimeMilliseconds() }));
        Save(Path.Combine(kimi.HomeDir!, "locks", "sessions", $"session_{Id(3)}.lock"), "{");
        Assert.Empty(Look());
        Save(Path.Combine(grok.HomeDir!, "active_sessions.json"), Json(new[] { new { session_id = Id(9), pid = 21, cwd = shop, opened_at = now } }));
        Assert.Empty(Look());
    }

    [Theory]
    [InlineData("kimi_code_cli", "Kimi Code CLI", 21, 21), InlineData("kimi_code_vscode", "Kimi Code", 0, 21), InlineData("kimi_code_cli", "Kimi Code Web", 0, 0)]
    public void Only_a_Kimi_in_a_terminal_with_one_session_can_be_ended(string client, string name, int process, int terminal)
    {
        Kimi(1, client: client, name: name);
        var agent = Only();
        Assert.Equal((process, terminal, process > 0), (agent.Process, agent.Terminal, agent.Started is not null));
        Kimi(2, client: client, name: name);
        Assert.All(Look(), a => Assert.Equal((0, (DateTimeOffset?)null), (a.Process, a.Started)));
        Assert.Equal(StopResult.Failed, AgentWatch.Stop(Look()[0]));
    }

    [Fact]
    public void A_turn_of_Grok_begins_and_ends_and_its_program_is_never_ended()
    {
        Grok(1);
        Assert.Equal(AgentState.Idle, Only().State);
        Event(1, "turn_started", 12, new { yolo_mode = false });
        Event(1, "phase_changed", 11, new { phase = "streaming" });
        var agent = Only();
        Assert.Equal((AgentState.Working, "Look 1", 0, 31, null), (agent.State, agent.Chat?.Title, agent.Process, agent.Terminal, agent.Started));
        Same(now.AddMinutes(-12), agent.Since);
        Event(1, "turn_ended", 1, new { outcome = "completed" });
        Assert.Equal(AgentState.Idle, Only().State);
        running.Remove(31);
        Assert.Empty(Look());
    }

    [Fact]
    public void Grok_waits_for_a_permission_only_when_it_no_longer_decides_by_itself()
    {
        Grok(1);
        Event(1, "turn_started", 12, new { yolo_mode = false });
        Event(1, "permission_requested", 0.1, new { tool_name = "run_terminal_command" });
        Assert.Equal(AgentState.Working, Only().State);
        var asked = now.AddMinutes(-0.1);
        now += TimeSpan.FromSeconds(40);
        Assert.Equal((AgentState.Waiting, "a permission"), (Only().State, Only().WaitingFor));
        Same(asked, Only().Since);
        Event(1, "permission_resolved", 0, new { tool_name = "run_terminal_command", decision = "allow", wait_ms = 1 });
        Assert.Equal(AgentState.Working, Only().State);
    }

    [Fact]
    public void Where_Grok_allows_all_by_itself_a_hook_can_still_make_it_ask()
    {
        Grok(1);
        Event(1, "turn_started", 12, new { yolo_mode = true });
        Event(1, "permission_requested", 5, new { tool_name = "run_terminal_command" });
        Event(1, "permission_resolved", 5, new { tool_name = "run_terminal_command", decision = "allow", wait_ms = 0 });
        Assert.Equal(AgentState.Working, Only().State);
        Event(1, "permission_requested", 0.1, new { tool_name = "run_terminal_command" });
        Assert.Equal(AgentState.Working, Only().State);
        now += TimeSpan.FromSeconds(40);
        Assert.Equal((AgentState.Waiting, "a permission"), (Only().State, Only().WaitingFor));
    }

    /// Grok can run its turns in a program behind the terminals, and a new terminal then shows one that goes on.
    [Theory]
    [InlineData("loop_started"), InlineData("phase_changed"), InlineData("tool_started"), InlineData("tool_completed"), InlineData("permission_resolved")]
    public void A_turn_of_Grok_that_goes_on_in_a_new_terminal_is_at_work(string line)
    {
        Grok(1, openedMinutesAgo: 5);
        Event(1, "turn_started", 12, new { yolo_mode = false });
        Event(1, "tool_started", 11, new { tool_name = "ask_user_question" });
        // Written whenever a session is opened, also one whose turn was lost.
        Event(1, "mcp_server_connected", 4);
        Assert.Equal((AgentState.Unknown, ""), (Only().State, Only().WaitingFor));
        Event(1, line, 3, new { tool_name = "read_file" });
        // Only this one says that all answers are there.
        Assert.Equal(line == "loop_started" ? AgentState.Working : AgentState.Waiting, Only().State);
        Event(1, "tool_completed", 2, new { tool_name = "ask_user_question" });
        Assert.Equal((AgentState.Working, (AgentState?)null), (Only().State, Only().Otherwise));
        Same(now.AddMinutes(-12), Only().Since);
        Event(1, "turn_ended", 1, new { outcome = "completed" });
        Assert.Equal(AgentState.Idle, Only().State);
        // The next one was begun and lost by yet another program.
        Event(1, "turn_started", 0.5);
        Assert.Equal(AgentState.Working, Only().State);
    }

    [Fact]
    public void A_turn_of_Grok_that_failed_is_known_until_the_next_one()
    {
        Grok(1);
        Event(1, "turn_started", 12);
        Event(1, "turn_ended", 11, new { outcome = "completed" });
        Assert.Null(Only().Failed);
        Event(1, "turn_started", 10);
        Event(1, "turn_ended", 9, new { outcome = "error" });
        Assert.Equal(AgentState.Idle, Only().State);
        Same(now.AddMinutes(-9), Only().Failed);
        Event(1, "turn_started", 8);
        Assert.Null(Only().Failed);
    }

    [Fact]
    public void A_session_of_Grok_gets_its_title_soon_after_the_first_prompt()
    {
        Grok(1);
        var summary = Path.Combine(GrokFolder(1), "summary.json");
        Save(summary, Json(new { info = new { id = Id(1), cwd = shop }, session_summary = "", created_at = now.AddMinutes(-1), updated_at = now.AddMinutes(-1), num_messages = 0 }));
        File.SetLastWriteTimeUtc(summary, now.UtcDateTime.AddMinutes(-1));
        Event(1, "mcp_server_connected", 1, new { tools = new string('x', 10_000) });
        Assert.Null(Only().Chat);
        Save(summary, Json(new { info = new { id = Id(1), cwd = shop }, session_summary = "Look 1", created_at = now.AddMinutes(-1), updated_at = now, num_messages = 1 }));
        Event(1, "turn_started", 0);
        now += TimeSpan.FromSeconds(6);
        Assert.Equal("Look 1", Only().Chat?.Title);
    }

    [Theory]
    [InlineData("ask_user_question"), InlineData("exit_plan_mode")]
    public void Grok_waits_for_an_answer_while_the_tool_that_asks_runs(string tool)
    {
        Grok(1);
        Event(1, "turn_started", 12, new { yolo_mode = false });
        Event(1, "tool_started", 5, new { tool_name = "read_file" });
        Event(1, "tool_started", 4, new { tool_name = tool });
        Assert.Equal((AgentState.Waiting, "an answer"), (Only().State, Only().WaitingFor));
        Event(1, "tool_completed", 3, new { tool_name = "read_file", duration_ms = 1, outcome = "success" });
        Assert.Equal(AgentState.Waiting, Only().State);
        Event(1, "tool_completed", 2, new { tool_name = tool, duration_ms = 1, outcome = "success" });
        Assert.Equal(AgentState.Working, Only().State);
    }

    [Fact]
    public void The_list_and_the_stopped_sessions_never_name_the_same_one()
    {
        Kimi(1);
        Prompt(1, 12);
        Grok(2);
        Event(2, "turn_started", 12);
        void Old() { foreach (var file in new[] { Wire(1), Path.Combine(GrokFolder(2), "events.jsonl") }) File.SetLastWriteTimeUtc(file, now.UtcDateTime.AddMinutes(-12)); }
        Old();
        Assert.Equal(2, Look().Count(a => a.State == AgentState.Working));
        Assert.Empty(stopped.Look([kimi, grok], default));
        running.Clear();
        Assert.Empty(Look());
        Assert.Equal(2, stopped.Look([kimi, grok], default).Count);
        // Nothing here says whether that program still runs.
        Kimi(1, pc: "another-pc");
        Old();
        Assert.Empty(Look());
        Assert.Equal(Id(2), Assert.Single(stopped.Look([kimi, grok], default)).Chat.Id);
    }
}
