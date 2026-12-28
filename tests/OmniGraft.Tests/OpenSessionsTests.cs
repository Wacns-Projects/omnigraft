using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// The list of agents, what they left running and the stopped sessions say the same about whether a session of Codex is open.
public sealed class OpenSessionsTests : IDisposable
{
    private const string Id = "00000000-0000-4000-8000-000000000001";
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-open").FullName;
    private readonly Account home;
    private readonly AgentWatch agents;
    private readonly StoppedWatch stopped;
    private readonly LeftWatch left;
    private readonly MadeUpPrograms table = new();
    private DateTimeOffset now = DateTimeOffset.UtcNow;
    private IReadOnlyList<int>? holder = [];
    private int asked, minutesAgo = 10;
    private DateTimeOffset began;

    public OpenSessionsTests()
    {
        home = new() { Provider = Provider.ChatGpt, Name = "work", DataDir = Path.Combine(root, "data"), HomeDir = Path.Combine(root, "home") };
        Directory.CreateDirectory(Path.Combine(root, "shop"));
        IReadOnlyList<int>? HoldersOf(string file) { asked++; return holder; }
        table.HoldersOfFile = HoldersOf;
        // Another Codex has run since before the last line, and runs on.
        began = now.AddHours(-2);
        agents = new(_ => began, () => [began], () => now, holdersOf: HoldersOf);
        stopped = new(Path.Combine(root, "own"), _ => began, HoldersOf, _ => [(20, began)], _ => null, () => now);
        left = new(table, () => now);
    }
    public void Dispose() => Directory.Delete(root, true);

    private string Save(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, now.UtcDateTime.AddMinutes(-minutesAgo));
        return path;
    }
    private void Record(params object[] events) => Save(Path.Combine(home.HomeDir!, "sessions", "2030", "05", "14", $"rollout-2030-05-14T12-00-00-{Id}.jsonl"),
        string.Concat(events.Prepend(new { type = "task_started" }).Select(e => (Type: "event_msg", Payload: e)).Prepend(("session_meta", new { id = Id, timestamp = now.AddMinutes(-11), cwd = Path.Combine(root, "shop"), source = "cli" }))
            .Select(l => JsonSerializer.Serialize(new { timestamp = now.AddMinutes(-10), type = l.Item1, payload = l.Item2 }) + "\n")));
    private void Lock() => Save(CodexLock.Of(home.HomeDir!, Id), "");

    /// Its Codex (10) started a server (12) and has ended. Then the sessions are looked at.
    private string WhyItStays()
    {
        table.Start(20, 1, "codex");
        table.Start(10, 1, "codex", 1);
        table.Start(12, 10, "node", 2);
        left.Note([new(home, Id, AgentState.Working, null) { Terminal = 10, Folder = Path.Combine(root, "shop") }]);
        table.End(10);
        left.Note(agents.Look([home], default));
        return Assert.Single(left.Look([home])).WhyNot;
    }

    [Fact]
    public void One_that_was_cut_off_is_open_nowhere_although_another_Codex_runs()
    {
        Record();
        Lock();
        Assert.Empty(agents.Look([home], default));
        Assert.Equal(StopKind.CutOff, Assert.Single(stopped.Look([home], default)).Kind);
        Assert.StartsWith("Codex still runs", WhyItStays());
    }

    [Theory]
    [InlineData(true), InlineData(false)]
    public void One_that_is_open_or_may_be_is_so_for_all_three(bool isKnown)
    {
        Record();
        Lock();
        holder = isKnown ? [20] : null;
        Assert.Equal(AgentState.Working, Assert.Single(agents.Look([home], default)).State);
        Assert.Empty(stopped.Look([home], default));
        Assert.Contains("open again", WhyItStays());
    }

    [Fact]
    public void Without_the_file_that_says_it_the_session_counts_as_open()
    {
        Record();
        Assert.Single(agents.Look([home], default));
        Assert.Empty(stopped.Look([home], default));
        Assert.Contains("open again", WhyItStays());
        Assert.Equal(0, asked);
    }

    [Fact]
    public void One_that_wrote_a_moment_ago_may_be_open_in_a_Codex_that_makes_no_such_file()
    {
        minutesAgo = 4;
        Record();
        Lock();
        Assert.Equal(AgentState.Working, Assert.Single(agents.Look([home], default)).State);
        Assert.Empty(stopped.Look([home], default));
        Assert.Contains("open again", WhyItStays());
        now += TimeSpan.FromMinutes(2);
        Assert.Empty(agents.Look([home], default));
        Assert.Single(stopped.Look([home], default));
    }

    [Fact]
    public void A_Codex_that_began_after_the_last_line_did_not_write_it()
    {
        minutesAgo = 4;
        began = now.AddMinutes(-1);
        Record();
        Lock();
        Assert.Empty(agents.Look([home], default));
        Assert.Single(stopped.Look([home], default));
    }

    [Fact]
    public void One_that_stopped_at_a_limit_is_listed_as_finished_and_is_not_open_again()
    {
        Record(new { type = "task_complete", error = new { message = "No", codex_error_info = "usage_limit_exceeded" } });
        Lock();
        Assert.Equal(AgentState.Idle, Assert.Single(agents.Look([home], default)).State);
        Assert.Equal(StopKind.AtLimit, Assert.Single(stopped.Look([home], default)).Kind);
        Assert.StartsWith("Codex still runs", WhyItStays());
    }

    [Fact]
    public void Windows_is_asked_again_after_a_minute()
    {
        Record();
        Lock();
        holder = [20];
        for (var i = 0; i < 3; i++) Assert.Single(agents.Look([home], default));
        Assert.Equal(1, asked);
        // It was closed there, and its Codex runs on.
        holder = [];
        now += TimeSpan.FromMinutes(1);
        for (var i = 0; i < 3; i++) Assert.Empty(agents.Look([home], default));
        Assert.Equal(2, asked);
        // Opened again there.
        holder = [20];
        now += TimeSpan.FromMinutes(1);
        Assert.Single(agents.Look([home], default));
    }
}
