using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// The open sessions of Antigravity's command, from made-up records and logs that are written as its version 1.5.20 does.
public sealed class AgentsAntigravityTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("og-agents-agy").FullName;
    private readonly Account account;
    private readonly string place;
    private readonly Dictionary<string, FileStream> open = [];
    private readonly Dictionary<int, DateTimeOffset> running = [];
    private readonly Dictionary<string, int> holders = new(StringComparer.OrdinalIgnoreCase);
    private readonly AgentWatch watch;
    // Whole seconds, as in the name of the log.
    private DateTimeOffset now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()).ToLocalTime();

    public AgentsAntigravityTests()
    {
        account = new() { Provider = Provider.Antigravity, Name = "work", DataDir = Path.Combine(root, "data"), HomeDir = Path.Combine(root, "home") };
        place = Path.Combine(account.HomeDir!, ".gemini", "antigravity-cli");
        watch = new(id => running.TryGetValue(id, out var start) ? start : null, () => [], () => now, file => holders.GetValueOrDefault(file));
    }
    public void Dispose()
    {
        foreach (var file in open.Values) file.Dispose();
        Directory.Delete(root, true);
    }

    private static string Id(int number) => $"00000000-0000-4000-8000-{number:000000000000}";
    private IReadOnlyList<Agent> Look() => watch.Look([account], default);
    private Agent Only() => Assert.Single(Look());

    private void Open(int id, int process = 21, double minutesAgo = 50)
    {
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(place, "presence")).FullName, Id(id) + ".lock");
        open[Id(id)] = new(file, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        open[Id(id)].Lock(0, 1);
        holders[file] = process;
        running.TryAdd(process, now.AddMinutes(-minutesAgo));
    }
    private void Close(int id) { open[Id(id)].Dispose(); open.Remove(Id(id)); }

    private void Record(int id, int step, string type, double minutesAgo, string status = "DONE", bool hasTool = false)
    {
        var file = Path.Combine(place, "brain", Id(id), ".system_generated", "logs", "transcript.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var line = new Dictionary<string, object> { ["step_index"] = step, ["source"] = "MODEL", ["type"] = type, ["status"] = status, ["created_at"] = now.AddMinutes(-minutesAgo).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ"), ["content"] = "Fix it" };
        if (hasTool) line["tool_calls"] = new[] { new { name = "run_command", args = new { CommandLine = "\"git status\"" } } };
        File.AppendAllText(file, JsonSerializer.Serialize(line) + "\n");
        File.SetLastWriteTimeUtc(file, now.AddMinutes(-minutesAgo).UtcDateTime);
    }
    private void Log(int process, double minutesAgo, string text)
    {
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(place, "log")).FullName, $"cli-{running[process].LocalDateTime:yyyyMMdd_HHmmss}.log");
        File.AppendAllText(file, $"I{now.AddMinutes(-minutesAgo).LocalDateTime:MMdd HH:mm:ss.ffffff}     867 {text}\n");
    }
    private void Begins(int process, double minutesAgo = 50) => Log(process, minutesAgo, $"server.go:4855] Starting language server process with pid {process}");
    private void Asks(int process, int step, double minutesAgo) => Log(process, minutesAgo, $"tool_confirmation_manager.go:300] Surfacing tool confirmation: \"Bash\" at step {step}");

    [Fact]
    public void A_session_shows_while_its_file_is_locked_and_works_until_an_answer_without_a_tool()
    {
        Record(1, 0, "USER_INPUT", 12);
        Assert.Empty(Look());
        Open(1);
        var agent = Only();
        Assert.Equal((AgentState.Working, Id(1), 21, now.AddMinutes(-12)), (agent.State, agent.Id, agent.Terminal, agent.Since));
        Assert.Contains("Fix it", agent.Steps);
        // One program can be the only one of a terminal with several tabs, so nothing here ends it.
        Assert.Equal(0, agent.Process);
        Record(1, 1, "PLANNER_RESPONSE", 11, hasTool: true);
        Assert.Equal(AgentState.Working, Only().State);
        Record(1, 2, "GENERIC", 10);
        Assert.Equal(AgentState.Working, Only().State);
        Record(1, 3, "PLANNER_RESPONSE", 9);
        Assert.Equal((AgentState.Idle, now.AddMinutes(-9)), (Only().State, Only().Since));
        Close(1);
        Assert.Empty(Look());
    }

    [Fact]
    public void It_waits_from_the_question_until_the_answer()
    {
        Open(1);
        Begins(21);
        Record(1, 0, "USER_INPUT", 12);
        Record(1, 1, "PLANNER_RESPONSE", 11, hasTool: true);
        Assert.Equal(AgentState.Working, Only().State);
        Asks(21, 2, 10);
        Assert.Equal((AgentState.Waiting, now.AddMinutes(-10)), (Only().State, Only().Since));
        Log(21, 5, $"input_loop.go:1584] Responding to tool confirmation: convID={Id(1)}, stepIdx=2, approved=true, sandboxOverride=false");
        Assert.Equal(AgentState.Working, Only().State);
        // Also over once the step has a result, whatever the log says.
        Asks(21, 3, 4);
        Assert.Equal(AgentState.Waiting, Only().State);
        Record(1, 3, "GENERIC", 3);
        Assert.Equal(AgentState.Working, Only().State);
    }

    [Fact]
    public void A_stopped_or_refused_step_ends_the_turn()
    {
        Open(1);
        Record(1, 0, "USER_INPUT", 12);
        Record(1, 1, "PLANNER_RESPONSE", 11, hasTool: true);
        Record(1, 2, "GENERIC", 10, status: "CANCELED");
        Assert.Equal(AgentState.Idle, Only().State);
    }

    [Fact]
    public void One_stopped_before_it_answered_has_finished_until_it_is_asked_again()
    {
        Open(1);
        Begins(21);
        Record(1, 0, "USER_INPUT", 12);
        Log(21, 11, $"cascade_manager.go:3911] Cancel requested for cascade {Id(1)} (kill_background_tasks=false)");
        Assert.Equal(AgentState.Idle, Only().State);
        Record(1, 1, "USER_INPUT", 10);
        Assert.Equal(AgentState.Working, Only().State);
    }

    [Fact]
    public void One_that_runs_past_New_Year_is_understood()
    {
        now = new DateTimeOffset(new DateTime(2027, 1, 1, 0, 10, 0, DateTimeKind.Local));
        Open(1, minutesAgo: 20);
        Begins(21, 20);
        Record(1, 0, "USER_INPUT", 8);
        Log(21, 5, $"cascade_manager.go:3911] Cancel requested for cascade {Id(1)} (kill_background_tasks=false)");
        Assert.Equal(AgentState.Idle, Only().State);
    }

    [Fact]
    public void What_an_earlier_program_was_at_does_not_go_on()
    {
        Record(1, 0, "USER_INPUT", 60);
        Open(1, minutesAgo: 5);
        Assert.Equal(AgentState.Idle, Only().State);
    }

    [Fact]
    public void Nobody_is_said_to_wait_when_the_question_can_be_of_another_one()
    {
        // Two that began in the same second write into one log.
        Open(1);
        Open(2, process: 22);
        Begins(21);
        Begins(22);
        foreach (var id in new[] { 1, 2 }) { Record(id, 0, "USER_INPUT", 12); Record(id, 1, "PLANNER_RESPONSE", 11, hasTool: true); }
        Asks(21, 2, 10);
        Assert.Equal([AgentState.Working, AgentState.Working], Look().Select(a => a.State));
    }
}
