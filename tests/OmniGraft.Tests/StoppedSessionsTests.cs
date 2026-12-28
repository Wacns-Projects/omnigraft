using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class StoppedSessionsTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-stopped-" + Guid.NewGuid().ToString("N"));
    private readonly string shop;
    private readonly Dictionary<int, DateTimeOffset> running = [];
    private readonly Dictionary<Provider, List<(int, DateTimeOffset)>> commands = [];
    private readonly Dictionary<string, string> variables = [];
    private IReadOnlyList<int>? holder = [];
    private DateTimeOffset now = DateTimeOffset.UtcNow;
    private readonly StoppedWatch watch;

    public StoppedSessionsTests()
    {
        shop = Directory.CreateDirectory(Path.Combine(root, "shop")).FullName;
        watch = Watch();
    }
    public void Dispose() => Directory.Delete(root, true);

    private StoppedWatch Watch() => new(Path.Combine(root, "own"), id => running.TryGetValue(id, out var start) ? start : null, _ => holder, name => commands.GetValueOrDefault(name) ?? [], name => variables.GetValueOrDefault(name), () => now);
    private Account Of(Provider provider, string name = "work") => new() { Provider = provider, Name = name, DataDir = Path.Combine(root, name, "data"), HomeDir = Path.Combine(root, name, "home") };
    private static string Id(int number) => $"00000000-0000-4000-8000-{number:000000000000}";
    private static string Json(object value) => JsonSerializer.Serialize(value) + "\n";
    private string Save(string path, string text, int minutesAgo = 30)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, now.UtcDateTime.AddMinutes(-minutesAgo));
        return path;
    }
    private IReadOnlyList<StoppedSession> Look(params Account[] accounts) => watch.Look(accounts, default);

    // Claude Code
    private string Chat(Account account, int id, params object[] lines) => ChatAt(account, id, 30, lines);
    private string ChatAt(Account account, int id, int minutesAgo, params object[] lines)
    {
        Directory.CreateDirectory(Path.Combine(account.HomeDir!, "sessions"));
        return Save(Path.Combine(account.HomeDir!, "projects", "C--work-shop", Id(id) + ".jsonl"), string.Concat(lines.Select(Json)), minutesAgo);
    }
    private object User(object content, int minutesAgo = 31) => new { type = "user", uuid = Guid.NewGuid(), timestamp = now.AddMinutes(-minutesAgo), cwd = shop, isSidechain = false, message = new { role = "user", content } };
    private object Reply(string? stop, string text, int minutesAgo = 30, object? usage = null, bool side = false) =>
        new { type = "assistant", uuid = Guid.NewGuid(), timestamp = now.AddMinutes(-minutesAgo), cwd = shop, isSidechain = side, message = new { role = "assistant", model = "claude-x", stop_reason = stop, content = new[] { new { type = "text", text } }, usage } };
    private object Call() => new { type = "assistant", uuid = Guid.NewGuid(), timestamp = now.AddMinutes(-30), cwd = shop, isSidechain = false, message = new { role = "assistant", model = "claude-x", stop_reason = "tool_use", content = new[] { new { type = "tool_use", id = "a", name = "Bash", input = new { command = "npm test" } } } } };
    private static object[] Result(string text = "ok") => [new { type = "tool_result", tool_use_id = "a", content = text }];
    private object Failed(string error) => new { type = "assistant", uuid = Guid.NewGuid(), timestamp = now.AddMinutes(-30), cwd = shop, isSidechain = false, isApiErrorMessage = true, error, message = new { role = "assistant", model = "<synthetic>", stop_reason = "stop_sequence", content = new[] { new { type = "text", text = "No" } } } };
    private void Session(Account account, int process, int chat, string status, bool runs, int statusMinutesAgo = 30)
    {
        // Claude Code is asked for by Windows itself, so the one that runs is this test.
        if (runs) process = Environment.ProcessId;
        var at = now.AddMinutes(-statusMinutesAgo).ToUnixTimeMilliseconds();
        Save(Path.Combine(account.HomeDir!, "sessions", process + ".json"), Json(new { pid = process, sessionId = Id(chat), cwd = shop, startedAt = now.AddMinutes(-80).ToUnixTimeMilliseconds(), updatedAt = at, statusUpdatedAt = at, status }));
    }

    [Fact]
    public void Work_of_Claude_Code_without_an_end_was_cut_off()
    {
        var home = Of(Provider.Claude);
        Chat(home, 1, User("Fix the checkout"), Call());
        Chat(home, 2, User("Fix the stock"), Call(), User(Result()));
        Chat(home, 3, User("Fix the page"));
        Chat(home, 4, User("Fix the list"), Reply("end_turn", "Done"));
        Chat(home, 5, User("Fix the menu"), Call(), User(Result()), User("[Request interrupted by user]"));
        // Without a reason to stop, nobody can say whether more was to come.
        Chat(home, 6, User("Fix the logo"), Reply(null, "I look"));
        Chat(home, 7, User("Fix the text"), Failed("server_error"));
        // What a helper does, and a command of the app, change nothing about the turn.
        Chat(home, 8, User("Fix the date"), Reply("end_turn", "Done"), Reply("tool_use", "Helping", side: true), User("<command-name>/usage</command-name>"));

        var found = Look(home);

        Assert.Equal([Id(1), Id(2), Id(3)], found.Select(s => s.Chat.Id).Order());
        Assert.All(found, s => Assert.Equal((StopKind.CutOff, ""), (s.Kind, s.WhyNot)));
        Assert.Equal("Fix the checkout", found.Single(s => s.Chat.Id == Id(1)).Chat.Title);
    }

    [Fact]
    public void What_the_app_wrote_to_begin_a_turn_counts_as_its_begin()
    {
        var home = Of(Provider.Claude);
        Chat(home, 1, User("Fix the checkout"), Reply("end_turn", "Done"), User("The usage limit that stopped your last turn has reset. Continue."));
        Chat(home, 2, User("<wake reason=\"mention\"><project id=\"p\"><message trigger=\"true\" from=\"human\">Fix the stock</message></project></wake>"));
        Assert.Equal([(Id(1), "Fix the checkout"), (Id(2), "Fix the stock")], Look(home).Select(s => (s.Chat.Id, s.Chat.Title)).Order());
    }

    [Fact]
    public void A_limit_is_told_apart_from_other_errors()
    {
        var home = Of(Provider.Claude);
        Chat(home, 1, User("Fix the checkout"), Failed("rate_limit"));
        Assert.Equal(StopKind.AtLimit, Assert.Single(Look(home)).Kind);
    }

    [Fact]
    public void One_that_is_open_somewhere_or_closed_between_turns_is_not_listed()
    {
        var (home, other) = (Of(Provider.Claude), Of(Provider.Claude, "other"));
        for (var i = 1; i <= 5; i++) Chat(home, i, User("Fix it"), Call());
        Session(home, 999999911, 1, "busy", runs: true);
        Session(home, 999999912, 2, "busy", runs: false);
        // Its file says it had ended its turn, though its record doesn't.
        Session(home, 999999913, 3, "idle", runs: false, statusMinutesAgo: 5);
        // Another account signs in for it.
        Session(other, 999999914, 4, "busy", runs: true);
        Assert.Equal([Id(2), Id(5)], Look(home, other).Select(s => s.Chat.Id).Order());
    }

    [Fact]
    public void One_that_runs_without_saying_what_it_has_open_may_be_at_work_on_it()
    {
        var home = Of(Provider.Claude);
        Chat(home, 1, User("Fix it"), Call());
        commands[Provider.Claude] = [(88, now.AddMinutes(-60))];
        Assert.Empty(Look(home));
        // It began after the last line.
        commands[Provider.Claude] = [(88, now.AddMinutes(-5))];
        Assert.Single(Look(home));
        // It names another session as its own.
        commands[Provider.Claude] = [(Environment.ProcessId, now.AddMinutes(-60))];
        Session(home, 0, 7, "busy", runs: true);
        Assert.Single(Look(home));
    }

    [Fact]
    public void Without_the_folder_that_says_what_is_open_nothing_is_listed()
    {
        var home = Of(Provider.Claude);
        Chat(home, 1, User("Fix it"), Call());
        Directory.Delete(Path.Combine(home.HomeDir!, "sessions"));
        Assert.Empty(Look(home));
    }

    [Fact]
    public void Only_the_last_week_is_looked_at()
    {
        var home = Of(Provider.Claude);
        ChatAt(home, 1, 7 * 1440 + 5, User("Fix it"), Call());
        ChatAt(home, 2, 7 * 1440 - 60, User("Fix it"), Call());
        Assert.Equal(Id(2), Assert.Single(Look(home)).Chat.Id);
    }

    [Theory]
    [InlineData("variable"), InlineData("settings"), InlineData("project"), InlineData("option"), InlineData("file of an option")]
    public void Nothing_is_opened_that_would_go_on_by_itself(string where)
    {
        // The variables of Windows reach only the usual account.
        var home = where == "variable" ? Of(Provider.Claude) with { DataDir = null } : Of(Provider.Claude);
        Chat(home, 1, User("Fix it"), Call());
        var settings = Json(new { env = new Dictionary<string, string> { ["CLAUDE_CODE_RESUME_INTERRUPTED_TURN"] = "1" } }).Trim();
        if (where == "variable") variables["CLAUDE_CODE_RESUME_INTERRUPTED_TURN"] = "1";
        else if (where == "option") new AccountStarts(Path.Combine(root, "own")).Save(home, new() { Options = "--settings \"" + settings.Replace("\"", "\\\"") + "\"" });
        else if (where == "file of an option")
        {
            Save(Path.Combine(shop, "mine.json"), settings);
            new AccountStarts(Path.Combine(root, "own")).Save(home, new() { Options = "--model opus --settings=mine.json" });
        }
        else Save(where == "settings" ? Path.Combine(home.HomeDir!, "settings.json") : Path.Combine(shop, ".claude", "settings.local.json"), settings);
        var its = Assert.Single(Look(home));
        Assert.Contains("go on by itself", its.WhyNot);
        var opened = new List<Chat>();
        Assert.Contains("go on by itself", Assert.Single(watch.Continue([its], [home], opened.Add)));
        Assert.Empty(opened);
    }

    [Fact]
    public void A_folder_that_is_gone_is_the_reason_beside_it()
    {
        var home = Of(Provider.Claude);
        Chat(home, 1, User("Fix it"), Call());
        Directory.Delete(shop);
        Assert.Contains("isn’t there any more", Assert.Single(Look(home)).WhyNot);
    }

    [Fact]
    public void When_only_its_own_copy_is_gone_it_opens_in_the_project_and_says_so()
    {
        var home = Of(Provider.Claude);
        var tree = Path.Combine(shop, ".claude", "worktrees", "x");
        Chat(home, 1, new { type = "user", uuid = Guid.NewGuid(), timestamp = now.AddMinutes(-31), cwd = tree, isSidechain = false, message = new { role = "user", content = "Fix it" } });
        var its = Assert.Single(Look(home));
        Assert.Equal(("", shop, shop), (its.WhyNot, its.Folder, its.MovedTo));
        // It is there again, which isn't what the person agreed to.
        Directory.CreateDirectory(tree);
        Assert.Contains("it would open in", Assert.Single(watch.Continue([its], [home], _ => Assert.Fail("It opened."))));
        Assert.Equal("", Assert.Single(Look(home)).MovedTo);
    }

    [Fact]
    public void What_starts_later_is_said_and_agreed_to()
    {
        var home = Of(Provider.Claude);
        Chat(home, 1, User("Fix it"), Call());
        var its = Assert.Single(Look(home));
        Assert.Equal("", its.Later);
        Chat(home, 1, User("Fix it"), new { type = "assistant", timestamp = now.AddMinutes(-31), message = new { role = "assistant", stop_reason = "tool_use", content = new[] { new { type = "tool_use", id = "c", name = "CronCreate", input = new { cron = "*/10 * * * *" } } } } }, Call());
        Assert.Contains("something changed: A task was scheduled in it", Assert.Single(watch.Continue([its], [home], _ => Assert.Fail("It opened."))));
        its = Assert.Single(Look(home));
        Assert.Contains("A task was scheduled", its.Later);
        Assert.Equal("", Assert.Single(watch.Continue([its], [home], _ => { })));
        // Whether one of the project is due already isn't told.
        Save(Path.Combine(shop, ".claude", "scheduled_tasks.json"), Json(new { tasks = new[] { new { id = "a" } } }));
        Assert.Contains("The project has scheduled tasks", Assert.Single(watch.Continue([its], [home], _ => Assert.Fail("It opened."))));
    }

    [Fact]
    public void A_copy_that_went_on_in_another_account_takes_its_place()
    {
        var (home, other) = (Of(Provider.Claude), Of(Provider.Claude, "other"));
        Chat(home, 1, User("Fix it"), Failed("rate_limit"));
        // Only copied: both stand where they stood.
        Chat(other, 1, User("Fix it"), Failed("rate_limit"));
        var both = Look(home, other);
        Assert.Equal(2, both.Count);
        var opened = new List<Chat>();
        Assert.Equal(["", "It was opened already."], watch.Continue(both, [home, other], opened.Add));
        Assert.Single(opened);
        ChatAt(other, 1, 5, User("Fix it"), Failed("rate_limit"), User("Go on", 10), Reply("end_turn", "Done", 5));
        Assert.Empty(Look(home, other));
    }

    [Fact]
    public void A_copy_that_is_open_in_another_account_counts_as_open()
    {
        var (home, other) = (Of(Provider.Claude), Of(Provider.Claude, "other"));
        Chat(home, 1, User("Fix it"), Failed("rate_limit"));
        Chat(other, 1, User("Fix it"), Failed("rate_limit"));
        Session(other, 0, 1, "idle", runs: true);
        Assert.Empty(Look(home, other));
    }

    [Fact]
    public void One_that_was_archived_is_not_opened_and_leaves_the_list()
    {
        var home = Of(Provider.Kimi);
        Kimi(home, 1);
        var its = Assert.Single(Look(home));
        Save(Path.Combine(KimiFolder(home, 1), "state.json"), Json(new { title = "Fix it", workDir = shop, archived = true, createdAt = now.AddMinutes(-60), updatedAt = now.AddMinutes(-30) }));
        Assert.Contains("archived", Assert.Single(watch.Continue([its], [home], _ => Assert.Fail("It opened."))));
        Assert.Empty(Look(home));
    }

    [Fact]
    public void An_archived_one_leaves_the_list_without_a_new_stop()
    {
        var home = Of(Provider.Kimi);
        Kimi(home, 1);
        Assert.Single(Look(home));
        Save(Path.Combine(KimiFolder(home, 1), "state.json"), Json(new { title = "Fix it", workDir = shop, archived = true, createdAt = now.AddMinutes(-60), updatedAt = now.AddMinutes(-30) }));
        now += TimeSpan.FromMinutes(6);
        Assert.Empty(Look(home));
    }

    [Fact]
    public void An_old_stop_in_a_new_file_is_not_listed_and_can_be_taken_off()
    {
        var home = Of(Provider.Claude);
        // As one that was added from another PC.
        ChatAt(home, 1, 5, User("Fix it", 21 * 1440), Failed("server_error"), User("Go on", 20 * 1440));
        Assert.Empty(Look(home));
        ChatAt(home, 2, 5, User("Fix it", 6 * 1440), User("Go on", 6 * 1440));
        var its = Assert.Single(Look(home));
        now += TimeSpan.FromDays(2);
        // The dialog was open for that long.
        watch.Hide(its);
        now -= TimeSpan.FromDays(2);
        Assert.Empty(Look(home));
    }

    [Fact]
    public void Each_is_looked_at_again_before_it_opens_and_none_opens_twice()
    {
        var home = Of(Provider.Claude);
        for (var i = 1; i <= 3; i++) Chat(home, i, User("Fix it"), Call());
        var found = Look(home).OrderBy(s => s.Chat.Id).ToList();
        // One was opened elsewhere, and one went on, while the list was on screen.
        Session(home, 999999911, 1, "busy", runs: true);
        ChatAt(home, 2, 1, User("Fix it"), Call(), User(Result(), 1), Reply("end_turn", "Done", 1));
        var opened = new List<Chat>();
        var said = watch.Continue([.. found, found[2]], [home], opened.Add);
        Assert.Equal([Id(3)], opened.Select(c => c.Id));
        Assert.Equal([false, false, true, false], said.Select(s => s.Length == 0));
        Assert.Equal("It was opened already.", said[3]);
        // A terminal that doesn't open leaves the others alone.
        said = watch.Continue([found[2]], [home], _ => throw new GraftException("No terminal."));
        Assert.Equal(["No terminal."], said);
    }

    [Fact]
    public void Taken_off_the_list_it_comes_back_only_when_it_stops_again()
    {
        var home = Of(Provider.Claude);
        Chat(home, 1, User("Fix it"), Call());
        watch.Hide(Assert.Single(Look(home)));
        Assert.Empty(Look(home));
        Assert.Empty(Watch().Look([home], default));
        ChatAt(home, 1, 5, User("Fix it"), Call(), User(Result(), 5));
        Assert.Single(Look(home));
    }

    // Codex
    private string Codex(Account account, int id, params object[] events) => CodexAt(account, id, 30, null, events);
    private string CodexAt(Account account, int id, int minutesAgo, string? from, params object[] events) => Save(Path.Combine(account.HomeDir!, "sessions", "2030", "05", "14", $"rollout-2030-05-14T12-00-00-{Id(id)}.jsonl"),
        Json(new { timestamp = now.AddMinutes(-40), type = "session_meta", payload = new { id = Id(id), forked_from_id = from, timestamp = now.AddMinutes(-minutesAgo - 10), cwd = shop, source = "cli" } })
        + string.Concat(events.Prepend(new { type = "user_message", message = "Fix it" }).Prepend(new { type = "task_started" }).Select(e => Json(new { timestamp = now.AddMinutes(-minutesAgo), type = "event_msg", payload = e }))), minutesAgo);

    [Fact]
    public void Codex_writes_the_start_and_the_end_of_a_turn()
    {
        var home = Of(Provider.ChatGpt);
        Codex(home, 1);
        Codex(home, 2, new { type = "task_complete" });
        Codex(home, 3, new { type = "turn_aborted", reason = "interrupted" });
        Codex(home, 4, new { type = "task_complete", error = new { message = "No", codex_error_info = "usage_limit_exceeded" } });
        Codex(home, 5, new { type = "task_complete", error = new { message = "No", codex_error_info = "other" } });
        Assert.Equal([(Id(1), StopKind.CutOff), (Id(4), StopKind.AtLimit)], Look(home).Select(s => (s.Chat.Id, s.Kind)).Order());
    }

    [Fact]
    public void Codex_has_it_closed_only_when_nothing_holds_it_and_none_ran_then()
    {
        var home = Of(Provider.ChatGpt);
        Codex(home, 1);
        var mark = Save(CodexLock.Of(home.HomeDir!, Id(1)), "");
        holder = [77];
        Assert.Empty(Look(home));
        // Another program looks at the file at the same time.
        holder = [77, 78];
        Assert.Empty(Look(home));
        holder = null;
        Assert.Empty(Look(home));
        holder = [];
        File.Delete(mark);
        commands[Provider.ChatGpt] = [(88, now.AddMinutes(-60))];
        Assert.Empty(Look(home));
        // A later one can have opened it.
        commands[Provider.ChatGpt] = [(88, now.AddMinutes(-3))];
        Assert.Empty(Look(home));
        commands.Clear();
        Assert.Single(Look(home));
        // The file it holds is there and held by nobody.
        commands[Provider.ChatGpt] = [(88, now.AddMinutes(-60))];
        Save(mark, "");
        Assert.Single(Look(home));
    }

    [Fact]
    public void One_that_Codex_went_on_with_as_a_copy_is_not_listed()
    {
        var home = Of(Provider.ChatGpt);
        Codex(home, 1);
        // Made before the stop, for something else.
        CodexAt(home, 2, 25, Id(1), new { type = "task_complete" });
        Assert.Equal(Id(1), Assert.Single(Look(home)).Chat.Id);
        CodexAt(home, 3, 5, Id(1), new { type = "task_complete" });
        Assert.Empty(Look(home));
    }

    [Fact]
    public void What_the_server_of_Codex_would_go_on_with_is_the_reason_beside_each()
    {
        var home = Of(Provider.ChatGpt);
        Codex(home, 1);
        Codex(home, 2);
        Save(Path.Combine(home.HomeDir!, "app-server-daemon", "loaded-threads.json"),
            JsonSerializer.Serialize(new[] { Id(1), Id(2), "codex-interrupted-v1:" + JsonSerializer.Serialize(new { interrupted = new Dictionary<string, object> { [Id(1)] = new { } } }) }));
        var found = Look(home).OrderBy(s => s.Chat.Id).ToList();
        Assert.Contains("goes on with it by itself", found[0].WhyNot);
        Assert.Contains("goes on by itself with another conversation", found[1].WhyNot);
        Assert.All(watch.Continue(found, [home], _ => Assert.Fail("It opened.")), said => Assert.Contains("by itself", said));
    }

    // Kimi
    private string KimiFolder(Account account, int id) => Path.Combine(account.HomeDir!, "sessions", "wd_shop_1", $"session_{Id(id)}");
    private void Kimi(Account account, int id, params object[] lines)
    {
        Save(Path.Combine(KimiFolder(account, id), "state.json"), Json(new { title = "Fix it", workDir = shop, createdAt = now.AddMinutes(-60), updatedAt = now.AddMinutes(-30) }));
        Save(Path.Combine(KimiFolder(account, id), "agents", "main", "wire.jsonl"), Json(new { type = "metadata", protocol_version = "1.4" })
            + string.Concat(lines.Prepend(new { type = "turn.prompt", time = now.AddMinutes(-31).ToUnixTimeMilliseconds(), input = new[] { new { type = "text", text = "Fix it" } }, origin = new { kind = "user" } }).Select(Json)));
    }
    private string KimiLock(Account account, int id) => Path.Combine(account.HomeDir!, "locks", "sessions", $"session_{Id(id)}.lock");

    [Fact]
    public void A_copy_of_Kimi_in_another_account_is_the_same_conversation()
    {
        var (home, other) = (Of(Provider.Kimi), Of(Provider.Kimi, "other"));
        Kimi(home, 1);
        var stopped = Assert.Single(Look(home)).At;
        var copy = Path.Combine(other.HomeDir!, "sessions", "wd_shop_1", KimiCopy.IdFor($"session_{Id(1)}"));
        Directory.CreateDirectory(Path.Combine(copy, "agents", "main"));
        foreach (var part in new[] { "state.json", Path.Combine("agents", "main", "wire.jsonl") }) File.Copy(Path.Combine(KimiFolder(home, 1), part), Path.Combine(copy, part));
        var record = Path.Combine(copy, "agents", "main", "wire.jsonl");
        File.AppendAllText(record, Json(new { type = "forked", time = now.AddMinutes(-5).ToUnixTimeMilliseconds() }));
        // Copying isn't work, so both stopped when the first one did, and only one of them opens.
        var both = Look(home, other);
        Assert.Equal([stopped, stopped], both.Select(s => s.At));
        var opened = new List<Chat>();
        Assert.Equal(["", "It was opened already."], watch.Continue(both, [home, other], opened.Add));
        Assert.Single(opened);
        // It went on in the copy.
        File.AppendAllText(record, Json(new { type = "turn.prompt", time = now.AddMinutes(-4).ToUnixTimeMilliseconds() }) + Json(new { type = "turn.ended", time = now.AddMinutes(-3).ToUnixTimeMilliseconds() }));
        Assert.Empty(Look(home, other));
    }

    [Fact]
    public void Kimi_names_the_program_that_has_a_session_open()
    {
        var home = Of(Provider.Kimi);
        for (var i = 1; i <= 3; i++) Kimi(home, i);
        Kimi(home, 4, new { type = "turn.ended", time = now.AddMinutes(-30).ToUnixTimeMilliseconds(), reason = "completed" });
        // Without its marks, only that none runs tells.
        commands[Provider.Kimi] = [(88, now.AddMinutes(-2))];
        Assert.Empty(Look(home));
        commands.Clear();
        Assert.Equal(3, Look(home).Count);
        object Mark(int process) => new { version = 1, pid = process, startedAt = now.AddMinutes(-50).ToUnixTimeMilliseconds() };
        Save(KimiLock(home, 1), Json(Mark(21)));
        Save(KimiLock(home, 2), Json(Mark(22)));
        running[21] = now.AddMinutes(-51);
        // The number belongs to another program by now.
        running[22] = now.AddMinutes(-2);
        Assert.Equal([$"session_{Id(2)}", $"session_{Id(3)}"], Look(home).Select(s => s.Chat.Id).Order());
        // They can be turned off, and then they say nothing.
        commands[Provider.Kimi] = [(88, now.AddMinutes(-51))];
        Assert.Equal($"session_{Id(2)}", Assert.Single(Look(home)).Chat.Id);
        variables["KIMI_CODE_SESSION_LOCK"] = "0";
        Assert.Empty(Look(home));
    }

    [Fact]
    public void A_mark_of_Kimi_that_does_not_tell_enough_lists_nothing()
    {
        var home = Of(Provider.Kimi);
        Kimi(home, 1);
        void Mark(object mark) => Save(KimiLock(home, 1), Json(mark));
        Mark(new { version = 1, pid = 21, hostname = Environment.MachineName.ToLowerInvariant() });
        Assert.Single(Look(home));
        // The number is one of another PC, or there is none.
        Mark(new { version = 1, pid = 21, hostname = "another-pc" });
        Assert.Empty(Look(home));
        Mark(new { version = 2, owner = 21 });
        Assert.Empty(Look(home));
        // One without such marks may have written the last line.
        Mark(new { version = 1, pid = 21 });
        commands[Provider.Kimi] = [(88, now.AddMinutes(-51))];
        Assert.Single(Look(home));
        File.SetLastWriteTimeUtc(Path.Combine(KimiFolder(home, 1), "agents", "main", "wire.jsonl"), now.UtcDateTime.AddMinutes(-4));
        Assert.Empty(Look(home));
        commands[Provider.Kimi] = [(88, now.AddMinutes(-3))];
        Assert.Single(Look(home));
    }

    // Grok
    private void Grok(Account account, int id, params string[] events)
    {
        var folder = Path.Combine(account.HomeDir!, "sessions", Uri.EscapeDataString(shop), Id(id));
        Save(Path.Combine(folder, "summary.json"), Json(new { info = new { id = Id(id), cwd = shop }, session_summary = "Fix it", created_at = now.AddMinutes(-60), updated_at = now.AddMinutes(-30), num_messages = 2 }));
        Save(Path.Combine(folder, "updates.jsonl"), "");
        Save(Path.Combine(folder, "events.jsonl"), string.Concat(events.Select(e => Json(new { ts = now.AddMinutes(-30), type = e }))));
    }

    [Fact]
    public void Grok_lost_a_turn_that_began_and_never_ended()
    {
        var home = Of(Provider.Grok);
        Grok(home, 1, "turn_started");
        Grok(home, 2, "turn_started", "turn_ended");
        Grok(home, 3, "turn_started", "turn_ended", "turn_started");
        Assert.Equal([Id(1), Id(3)], Look(home).Select(s => s.Chat.Id).Order());
        // One that ran at the last line may have any of them open.
        commands[Provider.Grok] = [(88, now.AddMinutes(-60))];
        Assert.Empty(Look(home));
        commands[Provider.Grok] = [(88, now.AddMinutes(-2))];
        Assert.Equal(2, Look(home).Count);
        commands[Provider.Grok] = [(88, now.AddMinutes(-60))];
        // Its list names the program that had it, which has ended.
        Save(Path.Combine(home.HomeDir!, "active_sessions.json"), Json(new[] { new { session_id = Id(1), pid = 31, cwd = shop, opened_at = now.AddMinutes(-50) } }));
        Assert.Equal(Id(1), Assert.Single(Look(home)).Chat.Id);
        running[31] = now.AddMinutes(-51);
        Assert.Empty(Look(home));
        // An entry without a number doesn't say that it has ended.
        Save(Path.Combine(home.HomeDir!, "active_sessions.json"), Json(new[] { new { session_id = Id(1), cwd = shop } }));
        Assert.Empty(Look(home));
    }

    // The cached text
    private static object Usage(int read, int hour, int five) => new { cache_read_input_tokens = read, cache_creation_input_tokens = hour + five, cache_creation = new { ephemeral_1h_input_tokens = hour, ephemeral_5m_input_tokens = five } };

    private PromptCache? CacheOf(params object[] lines)
    {
        var reader = new PromptCacheReader();
        foreach (var line in lines) reader.Add(JsonSerializer.SerializeToElement(line));
        return reader.Result;
    }

    [Fact]
    public void The_record_says_how_long_the_cached_text_is_kept()
    {
        // From the prompt on, as the reply can take minutes.
        Assert.Equal((now.AddMinutes(-23), 60), CacheOf(User("Fix it", 23), Reply("end_turn", "a", 20, Usage(0, 900, 0))) is { } hour ? (hour.At, hour.Lasts.TotalMinutes) : default);
        Assert.Equal(5, CacheOf(User("Fix it", 23), Reply("end_turn", "a", 20, Usage(0, 0, 900)))?.Lasts.TotalMinutes);
        // Only read: the time begins anew and lasts as long as before.
        Assert.Equal((now.AddMinutes(-4), 60), CacheOf(User("Fix it", 23), Reply("end_turn", "a", 20, Usage(0, 900, 0)), User("Go on", 4), Reply("end_turn", "b", 2, Usage(900, 0, 0))) is { } read ? (read.At, read.Lasts.TotalMinutes) : default);
        // A helper has its own.
        Assert.Equal(now.AddMinutes(-23), CacheOf(User("Fix it", 23), Reply("end_turn", "a", 20, Usage(0, 900, 0)), Reply("end_turn", "b", 2, Usage(0, 0, 900), side: true))?.At);
    }

    [Fact]
    public void A_reply_in_several_lines_was_asked_for_once()
    {
        object Part(string id, int minutesAgo) => new { type = "assistant", timestamp = now.AddMinutes(-minutesAgo), message = new { id, role = "assistant", model = "claude-x", usage = Usage(0, 0, 900) } };
        Assert.Equal(now.AddMinutes(-9), CacheOf(User("Fix it", 9), Part("m1", 7), User(Result(), 6), Part("m1", 5))?.At);
        Assert.Equal(now.AddMinutes(-4), CacheOf(User("Fix it", 9), Part("m1", 7), User(Result(), 4), Part("m2", 2))?.At);
    }

    [Fact]
    public void Where_the_record_does_not_say_nothing_is_guessed()
    {
        Assert.Null(CacheOf(User("Fix it")));
        Assert.Null(CacheOf(User("Fix it", 3), Reply("end_turn", "a", 2)));
        // Read alone, or written without its kind.
        Assert.Null(CacheOf(User("Fix it", 3), Reply("end_turn", "a", 2, Usage(900, 0, 0))));
        Assert.Null(CacheOf(User("Fix it", 3), Reply("end_turn", "a", 2, new { cache_creation_input_tokens = 900 })));
        // Nothing says when it was asked for.
        Assert.Null(CacheOf(Reply("end_turn", "a", 2, Usage(0, 900, 0))));
        // Made shorter since.
        Assert.Null(CacheOf(User("Fix it", 3), Reply("end_turn", "a", 2, Usage(0, 900, 0)), new { type = "system", subtype = "compact_boundary" }));
    }

    [Fact]
    public void Another_model_begins_with_nothing()
    {
        object[] first = [User("Fix it", 9), Reply("end_turn", "a", 8, Usage(0, 900, 0))], chosen = [.. first, User("<command-name>/model</command-name>\n<command-args>opus</command-args>", 5)];
        Assert.NotNull(CacheOf([.. first, User("<command-name>/usage</command-name>", 5)]));
        Assert.Null(CacheOf(chosen));
        Assert.Equal(now.AddMinutes(-3), CacheOf([.. chosen, User("Go on", 3), Reply("end_turn", "b", 2, Usage(0, 900, 0))])?.At);
    }

    [Fact]
    public void The_end_comes_near_in_the_last_sixth()
    {
        var its = new PromptCache(now, TimeSpan.FromHours(1));
        Assert.Equal([(true, false), (true, true), (false, false)], new[] { 49, 51, 60 }.Select(m => (its.IsKept(now.AddMinutes(m)), its.EndsSoon(now.AddMinutes(m)))));
    }
}
