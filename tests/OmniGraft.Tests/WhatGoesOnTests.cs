using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// The rule for "nothing goes on until the person writes". Each case that waits has a neighbour that differs in one thing and doesn't, which shows that the file is read.
public sealed class WhatGoesOnTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-goes-on-" + Guid.NewGuid().ToString("N")), home, shop, record;
    private readonly DateTimeOffset now = DateTimeOffset.UtcNow;
    private readonly Dictionary<string, string> variables = [];
    private readonly List<string> options = [];
    private const string Own = "00000000-0000-4000-8000-000000000001", Other = "00000000-0000-4000-8000-000000000002";

    public WhatGoesOnTests()
    {
        (home, shop) = (Directory.CreateDirectory(Path.Combine(root, "home")).FullName, Directory.CreateDirectory(Path.Combine(root, "shop")).FullName);
        File.WriteAllText(record = Path.Combine(home, "record.jsonl"), "");
    }
    public void Dispose() => Directory.Delete(root, true);

    private WhatGoesOn Ask(Provider app, bool isDefault = false)
    {
        var account = new Account { Provider = app, Name = "work", DataDir = isDefault ? null : Path.Combine(root, "data"), HomeDir = home };
        return new GoesOnRule(n => variables.GetValueOrDefault(n), _ => options, () => now).Of(new(account, Own, record, "Fix it", shop, now), new(record), shop);
    }

    private void Write(params object[] lines) => File.WriteAllText(record, string.Concat(lines.Select(l => JsonSerializer.Serialize(l) + "\n")));
    private void Save(string path, object value) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, JsonSerializer.Serialize(value)); }
    private static void Database(string file, params string[] sql)
    {
        Assert.Equal(0, sqlite3_open_v2(Encoding.UTF8.GetBytes(file + '\0'), out var connection, 6, 0));
        foreach (var one in sql) Assert.Equal(0, sqlite3_exec(connection, Encoding.UTF8.GetBytes(one + '\0'), 0, 0, 0));
        Assert.Equal(0, sqlite3_close_v2(connection));
    }
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_open_v2(byte[] file, out nint connection, int flags, nint system);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_exec(nint connection, byte[] sql, nint use, nint data, nint error);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_close_v2(nint connection);

    // Claude Code
    private object Command(string name, string words) => new { type = "user", timestamp = now, message = new { role = "user", content = $"<command-name>{name}</command-name>\n<command-message>{name[1..]}</command-message>\n<command-args>{words}</command-args>" } };
    private object Tool(string id, string name, object input, int daysAgo = 0) => new { type = "assistant", timestamp = now.AddDays(-daysAgo), message = new { role = "assistant", content = new[] { new { type = "tool_use", id, name, input } } } };
    private object Answer(string id, string content, bool failed = false) => new { type = "user", timestamp = now, message = new { role = "user", content = new[] { new { type = "tool_result", tool_use_id = id, content, is_error = failed } } } };
    private object Task(string id, bool recurring = true, int daysAgo = 0) => Tool(id, "CronCreate", new { cron = "*/10 * * * *", prompt = "Look at the build", recurring }, daysAgo);
    // Codex, as in state/goals_migrations, state/queue_migrations and app-server-transport/src/transport of its public source
    private void Goal(string id, string status, bool deferred = false) => Database(Path.Combine(home, "goals_1.sqlite"), "CREATE TABLE thread_goals (thread_id TEXT, goal_id TEXT, objective TEXT, status TEXT)",
        "CREATE TABLE thread_goal_continuation_deferrals (thread_id TEXT)", $"INSERT INTO thread_goals VALUES ('{id}', 'g', 'Fix all', '{status}')", deferred ? $"INSERT INTO thread_goal_continuation_deferrals VALUES ('{id}')" : "SELECT 1");
    private void Queue(string id) => Database(Path.Combine(home, "queue_1.sqlite"), "CREATE TABLE queued_items (id TEXT, thread_id TEXT, payload_json TEXT, queue_order INTEGER)", $"INSERT INTO queued_items VALUES ('q', '{id}', '', 0)");
    private void Loaded(params object[] entries) => Save(Path.Combine(home, "app-server-daemon", "loaded-threads.json"), entries);
    private static string Cut(string id) => "codex-interrupted-v1:" + JsonSerializer.Serialize(new { interrupted = new Dictionary<string, object> { [id] = new { } } });
    // Grok, as resume_status.rs reads it
    private void Tasks(params object[] tasks) => Save(Path.Combine(home, "resources_state.json"), new { state = new Dictionary<string, object> { ["grok_build.Scheduler"] = new { tasks } } });

    private void Prepare(string what)
    {
        switch (what)
        {
            case "claude, nothing": Write(Command("/usage", "")); break;
            case "claude, set in Windows": case "claude, set in Windows for another account": variables[GoesOnRule.OfClaude] = "1"; break;
            case "claude, switched off in Windows": variables[GoesOnRule.OfClaude] = "0"; break;
            case "claude, set in its settings": Save(Path.Combine(home, "settings.json"), new { env = new Dictionary<string, string> { [GoesOnRule.OfClaude] = "1" } }); break;
            case "claude, settings that can't be read": File.WriteAllText(Path.Combine(home, "settings.json"), "{"); break;
            case "claude, settings of the project that can't be read": Save(Path.Combine(shop, ".claude", "settings.local.json"), "no"); break;
            case "claude, settings that say nothing of it": Save(Path.Combine(home, "settings.json"), new { model = "opus" }); break;
            case "claude, tasks of the project that can't be read": Directory.CreateDirectory(Path.Combine(shop, ".claude", "scheduled_tasks.json")); break;
            case "claude, a goal": Write(Command("/goal", "all tests pass")); break;
            case "claude, a goal asked about": Write(Command("/goal", "all tests pass"), Command("/goal", "")); break;
            case "claude, a goal taken away": Write(Command("/goal", "all tests pass"), Command("/goal", "clear")); break;
            case "claude, a task": Write(Task("a"), Answer("a", "Scheduled job 1a2b3c4d")); break;
            case "claude, a task far from the end": Write([Task("a"), Answer("a", "Scheduled job 1a2b3c4d"), .. Enumerable.Repeat((object)new { type = "progress", text = new string('x', 9000) }, 600)]); break;
            case "claude, a task taken away": Write(Task("a"), Answer("a", "Scheduled job 1a2b3c4d"), Tool("b", "CronDelete", new { id = "1a2b3c4d" }), Answer("b", "Cancelled")); break;
            case "claude, a task whose end was cut off": Write(Task("a"), Answer("a", "Scheduled job 1a2b3c4d"), Tool("b", "CronDelete", new { id = "1a2b3c4d" })); break;
            case "claude, a task that couldn't be taken away": Write(Task("a"), Answer("a", "Scheduled job 1a2b3c4d"), Tool("b", "CronDelete", new { id = "1a2b3c4d" }), Answer("b", "No", failed: true)); break;
            case "claude, another task taken away": Write(Task("a"), Answer("a", "Scheduled job 1a2b3c4d"), Tool("b", "CronDelete", new { id = "99999999" }), Answer("b", "Cancelled")); break;
            case "claude, a task that failed": Write(Task("a"), Answer("a", "No", failed: true)); break;
            case "claude, a task that expired": Write(Task("a", daysAgo: 31), Answer("a", "Scheduled job 1a2b3c4d")); break;
            case "claude, a task of the project": Save(Path.Combine(shop, ".claude", "scheduled_tasks.json"), new { tasks = new[] { new { id = "a" } } }); break;
            case "claude, no task of the project": Save(Path.Combine(shop, ".claude", "scheduled_tasks.json"), new { tasks = Array.Empty<object>() }); break;
            case "claude, no record": File.Delete(record); break;
            case "codex, nothing": break;
            case "codex, a goal": Goal(Own, "active"); break;
            case "codex, a goal that is paused": Goal(Own, "paused"); break;
            case "codex, a goal that is put off": Goal(Own, "active", deferred: true); break;
            case "codex, a goal of another": Goal(Other, "active"); break;
            case "codex, goals that can't be read": File.WriteAllText(Path.Combine(home, "goals_1.sqlite"), "not a list"); break;
            case "codex, goals of a newer version": File.WriteAllText(Path.Combine(home, "goals_2.sqlite"), ""); break;
            case "codex, a queue of a newer version": File.WriteAllText(Path.Combine(home, "queue_12.sqlite"), ""); break;
            case "codex, another list of a newer version": File.WriteAllText(Path.Combine(home, "state_6.sqlite"), ""); break;
            case "codex, on another PC": options.AddRange(["--remote", "ws://127.0.0.1:1"]); break;
            case "codex, in the cloud": options.Add("--cloud"); break;
            case "codex, a list of its server with something else in it": Loaded(Own, 5); break;
            case "codex, a message": Queue(Own); break;
            case "codex, a message of another": Queue(Other); break;
            case "codex, its server had it": Loaded(Own, Cut(Own)); break;
            case "codex, its server had another at work": Loaded(Own, Other, Cut(Other)); break;
            case "codex, its server had another open": Loaded(Own, Other); break;
            case "codex, its server had another with a goal": Loaded(Own, Other); Goal(Other, "active"); break;
            case "codex, a list of its server that can't be read": Save(Path.Combine(home, "app-server-daemon", "loaded-threads.json"), "no"); break;
            case "codex, its lists are elsewhere": File.WriteAllText(Path.Combine(home, "config.toml"), "sqlite_home = 'D:\\lists'\n"); break;
            case "codex, its lists are where they were": File.WriteAllText(Path.Combine(home, "config.toml"), "model = 'x'\n"); break;
            case "kimi, a goal": Write(new { type = "goal.update", status = "active" }); break;
            case "kimi, a task": Write(new { type = "cron.add", task = new { id = "t", cron = "* * * * *", prompt = "Look" } }); break;
            case "kimi, a task without an ID": Write(new { type = "cron.add", task = new { cron = "* * * * *" } }); break;
            case "kimi, a task that can't be read": File.WriteAllText(record, "{\"type\":\"cron.add\",\n"); break;
            case "kimi, a task taken away": Write(new { type = "cron.add", task = new { id = "t" } }, new { type = "cron.delete", ids = new[] { "t" } }); break;
            case "kimi, a task of what it was copied from": Write(new { type = "cron.add", task = new { id = "t" } }, new { type = "forked", agentId = "main" }); break;
            case "kimi, no record": File.Delete(record); break;
            case "grok, nothing": Tasks(); break;
            case "grok, a task": Tasks(new { id = "t", intervalSecs = 600, prompt = "Look", recurring = true, expiresAt = now.AddDays(1), lastFiredAt = now }); break;
            case "grok, a task whose time has passed": Tasks(new { id = "t", intervalSecs = 600, recurring = true, lastFiredAt = now.AddMinutes(-11) }); break;
            case "grok, a task that is due in a moment": Tasks(new { id = "t", intervalSecs = 600, recurring = true, lastFiredAt = now.AddMinutes(-9) }); break;
            case "grok, a task that never ran": Tasks(new { id = "t", intervalSecs = 600, recurring = true }); break;
            case "grok, a task without its interval": Tasks(new { id = "t", recurring = true, lastFiredAt = now }); break;
            case "grok, one task of two that is due": Tasks(new { id = "t", intervalSecs = 600, lastFiredAt = now }, new { id = "u", intervalSecs = 600, lastFiredAt = now.AddDays(-1) }); break;
            case "grok, tasks in another form": Save(Path.Combine(home, "resources_state.json"), new { state = new Dictionary<string, object> { ["grok_build.Scheduler"] = new { tasks = new { t = 1 } } } }); break;
            case "grok, a state in another form": Save(Path.Combine(home, "resources_state.json"), new { version = 2 }); break;
            case "grok, a state without tasks": Save(Path.Combine(home, "resources_state.json"), new { state = new { } }); break;
            case "grok, a task that expired": Tasks(new { id = "t", recurring = true, expiresAt = now.AddDays(-1) }); break;
            case "grok, a task that ran once": Tasks(new { id = "t", recurring = false, lastFiredAt = now }); break;
            case "grok, a task that runs once": Tasks(new { id = "t", recurring = false }); break;
            case "grok, a state that can't be read": File.WriteAllText(Path.Combine(home, "resources_state.json"), "{"); break;
            case "antigravity": break;
            default: Assert.Fail(what); break;
        }
    }

    [Theory]
    [InlineData("1", "0", "1", null), InlineData("1", null, null, "1"), InlineData("true", "false", "", "true"), InlineData("0", "0", null, null), InlineData("0", null, "0", ""), InlineData(null, null, null, null)]
    public void One_place_where_it_is_on_is_enough(string? expected, params string?[] places) => Assert.Equal(expected, GoesOnRule.AnyOf(places));

    [Theory]
    [InlineData("claude, nothing", Unasked.Waits), InlineData("claude, set in Windows", Unasked.GoesOn), InlineData("claude, set in Windows for another account", Unasked.Waits)]
    [InlineData("claude, switched off in Windows", Unasked.Waits), InlineData("claude, set in its settings", Unasked.GoesOn)]
    [InlineData("claude, a goal", Unasked.Unknown), InlineData("claude, a goal asked about", Unasked.Unknown), InlineData("claude, a goal taken away", Unasked.Waits)]
    [InlineData("claude, a task", Unasked.Later), InlineData("claude, a task far from the end", Unasked.Later), InlineData("claude, a task taken away", Unasked.Waits), InlineData("claude, another task taken away", Unasked.Later)]
    [InlineData("claude, a task whose end was cut off", Unasked.Later), InlineData("claude, a task that couldn't be taken away", Unasked.Later)]
    [InlineData("claude, a task that failed", Unasked.Waits), InlineData("claude, a task that expired", Unasked.Waits)]
    [InlineData("claude, a task of the project", Unasked.Unknown), InlineData("claude, no task of the project", Unasked.Waits), InlineData("claude, no record", Unasked.Unknown)]
    [InlineData("claude, settings that can't be read", Unasked.Unknown), InlineData("claude, settings of the project that can't be read", Unasked.Unknown), InlineData("claude, settings that say nothing of it", Unasked.Waits)]
    [InlineData("claude, tasks of the project that can't be read", Unasked.Unknown)]
    [InlineData("codex, goals of a newer version", Unasked.Unknown), InlineData("codex, a queue of a newer version", Unasked.Unknown), InlineData("codex, another list of a newer version", Unasked.Waits)]
    [InlineData("codex, on another PC", Unasked.Unknown), InlineData("codex, in the cloud", Unasked.Unknown), InlineData("codex, a list of its server with something else in it", Unasked.Unknown)]
    [InlineData("kimi, a task without an ID", Unasked.Unknown), InlineData("kimi, a task that can't be read", Unasked.Unknown)]
    [InlineData("grok, a task whose time has passed", Unasked.Unknown), InlineData("grok, a task that is due in a moment", Unasked.Unknown), InlineData("grok, a task that never ran", Unasked.Unknown)]
    [InlineData("grok, a task without its interval", Unasked.Unknown), InlineData("grok, one task of two that is due", Unasked.Unknown), InlineData("grok, tasks in another form", Unasked.Unknown)]
    [InlineData("grok, a state in another form", Unasked.Unknown), InlineData("grok, a state without tasks", Unasked.Waits)]
    [InlineData("codex, nothing", Unasked.Waits), InlineData("codex, a goal", Unasked.GoesOn), InlineData("codex, a goal that is paused", Unasked.Waits), InlineData("codex, a goal that is put off", Unasked.Waits)]
    [InlineData("codex, a goal of another", Unasked.Waits), InlineData("codex, goals that can't be read", Unasked.Unknown), InlineData("codex, a message", Unasked.GoesOn), InlineData("codex, a message of another", Unasked.Waits)]
    [InlineData("codex, its server had it", Unasked.GoesOn), InlineData("codex, its server had another at work", Unasked.GoesOn), InlineData("codex, its server had another open", Unasked.Waits)]
    [InlineData("codex, its server had another with a goal", Unasked.GoesOn), InlineData("codex, a list of its server that can't be read", Unasked.Unknown)]
    [InlineData("codex, its lists are elsewhere", Unasked.Unknown), InlineData("codex, its lists are where they were", Unasked.Waits)]
    [InlineData("kimi, a goal", Unasked.Waits), InlineData("kimi, a task", Unasked.Unknown), InlineData("kimi, a task taken away", Unasked.Waits), InlineData("kimi, a task of what it was copied from", Unasked.Waits), InlineData("kimi, no record", Unasked.Unknown)]
    [InlineData("grok, nothing", Unasked.Waits), InlineData("grok, a task", Unasked.Later), InlineData("grok, a task that expired", Unasked.Waits), InlineData("grok, a task that ran once", Unasked.Waits)]
    [InlineData("grok, a task that runs once", Unasked.Unknown), InlineData("grok, a state that can't be read", Unasked.Unknown)]
    [InlineData("antigravity", Unasked.Unknown)]
    public void Each_app_waits_goes_on_or_cannot_be_told(string what, Unasked kind)
    {
        Prepare(what);
        var app = what.Split(',')[0] switch { "claude" => Provider.Claude, "codex" => Provider.ChatGpt, "kimi" => Provider.Kimi, "grok" => Provider.Grok, _ => Provider.Antigravity };
        var its = Ask(app, isDefault: what.EndsWith("in Windows", StringComparison.Ordinal));
        Assert.Equal(kind, its.Kind);
        Assert.Equal(kind == Unasked.Waits, its.Text.Length == 0);
        Assert.Equal(kind is Unasked.Waits or Unasked.Later, its.IsOnlyOpened);
    }

    [Theory]
    [InlineData(Provider.Grok, "--model opus", true), InlineData(Provider.Grok, "--model opus fix", false), InlineData(Provider.Grok, "--always-approve fix", false), InlineData(Provider.Grok, "--model=opus fix", false)]
    [InlineData(Provider.Grok, "--single fix", false), InlineData(Provider.Grok, "--prompt-file=a.txt", false), InlineData(Provider.Grok, "-p fix", false), InlineData(Provider.Grok, "--worktree a", true), InlineData(Provider.Grok, "--worktree a b", false)]
    [InlineData(Provider.ChatGpt, "--add-dir a", true), InlineData(Provider.ChatGpt, "--add-dir a b", false), InlineData(Provider.ChatGpt, "--no-alt-screen", true), InlineData(Provider.ChatGpt, "--no-alt-screen fix", false)]
    [InlineData(Provider.ChatGpt, "--image a b", true), InlineData(Provider.ChatGpt, "-p work -m gpt", true), InlineData(Provider.ChatGpt, "-mgpt", true), InlineData(Provider.ChatGpt, "-mgpt fix", false)]
    [InlineData(Provider.Claude, "--add-dir a b", true), InlineData(Provider.Claude, "--strict-mcp-config", true), InlineData(Provider.Claude, "--strict-mcp-config fix", false), InlineData(Provider.Claude, "--debug fix", false)]
    [InlineData(Provider.Claude, "--not-known-yet fix", false), InlineData(Provider.Claude, "--not-known-yet=fix", false), InlineData(Provider.Claude, "--name --model fix", false), InlineData(Provider.Claude, "--print", false), InlineData(Provider.Claude, "-n a", true)]
    [InlineData(Provider.Kimi, "--model k3 --yolo", true), InlineData(Provider.Kimi, "--yolo fix", false), InlineData(Provider.Kimi, "--prompt fix", false), InlineData(Provider.Kimi, "--prompt=fix", false)]
    public void Options_that_may_hold_a_message_are_not_opened(Provider app, string words, bool waits)
    {
        options.AddRange(words.Split(' '));
        Assert.Equal(waits ? Unasked.Waits : Unasked.Unknown, Ask(app).Kind);
    }

    [Fact]
    public void Settings_that_another_program_holds_are_not_taken_for_none()
    {
        var file = Path.Combine(home, "settings.json");
        Save(file, new { model = "opus" });
        Assert.Equal(Unasked.Waits, Ask(Provider.Claude).Kind);
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.Equal(Unasked.Unknown, Ask(Provider.Claude).Kind);
        options.AddRange(["--settings", "{"]);
        Assert.Equal(Unasked.Unknown, Ask(Provider.Claude).Kind);
    }

    [Fact]
    public void The_reason_names_what_goes_on()
    {
        Goal(Own, "active");
        Assert.Contains("a goal that is still active", Ask(Provider.ChatGpt).Text);
        Loaded(Other, Cut(Other));
        File.Delete(Path.Combine(home, "goals_1.sqlite"));
        Assert.Contains("goes on by itself with another conversation of this account", Ask(Provider.ChatGpt).Text);
        Write(Task("a"), Task("b"));
        Assert.StartsWith("2 tasks were scheduled in it. Claude Code starts them by itself", Ask(Provider.Claude).Text);
    }
}
