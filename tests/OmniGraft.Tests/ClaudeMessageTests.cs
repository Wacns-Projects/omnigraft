using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ClaudeMessageTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2030, 5, 14, 12, 0, 0, default);
    private readonly string home = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    private readonly string file;
    private readonly Agent agent;

    public ClaudeMessageTests()
    {
        Directory.CreateDirectory(Path.Combine(home, "sessions"));
        file = Path.Combine(home, "one.jsonl");
        File.WriteAllText(file, Queued("enqueue", "hello there") + "\n");
        var account = new Account { Provider = Provider.Claude, Name = "work", DataDir = home, HomeDir = home };
        agent = new(account, "one", AgentState.Working, null) { Process = 5, Started = Now, Folder = home, Chat = new(account, "one", file, "A", home, Now) };
    }

    public void Dispose() => Directory.Delete(home, true);

    private static string Queued(string operation, string? text) => JsonSerializer.Serialize(new { type = "queue-operation", operation, content = text });
    private static string Said(string text, string kind) => JsonSerializer.Serialize(new { type = "user", isMeta = true, origin = new { kind }, message = new { role = "user", content = "Another Claude session sent a message:\n" + text + "\n\nThis came from another Claude session" } });
    private static string Attached(string prompt, string kind) => JsonSerializer.Serialize(new { type = "attachment", attachment = new { type = "queued_command", prompt, origin = new { kind } } });
    private void Write(params string[] lines) => File.AppendAllText(file, string.Join("\n", lines) + "\n");
    private Task<ClaudeMessage> Send(string text = "hello there") => ClaudeMessage.SendAsync(agent, text, Now, (_, _) => Task.FromResult(true));
    private static MessageState StateOf(AgentMessage message, bool isOpen = true) => ((ClaudeMessage)message).Look(Now.AddSeconds(5), isOpen).State;

    [Fact]
    public async Task Only_what_came_after_it_and_from_outside_counts()
    {
        var sent = await Send(" hello there\r\n");
        Assert.Equal("hello there", sent.Text);
        Assert.Equal(MessageState.Unknown, StateOf(sent));
        // The person typed the same.
        Write(Said("hello there", "human"), Attached("hello there", "human"), Said("something else", "peer"));
        Assert.Equal(MessageState.Unknown, StateOf(sent));
        Write(Queued("enqueue", "hello there"));
        var waiting = sent.Look(Now, true);
        Assert.Equal(MessageState.Waiting, waiting.State);
        Write(Queued("remove", null));
        Assert.Equal(MessageState.Waiting, StateOf(waiting));
        Write(Said("hello there", "peer"));
        Assert.Equal((MessageState.Started, MessageState.Started), (StateOf(waiting), StateOf(sent)));
    }

    [Fact]
    public async Task One_that_is_read_in_the_middle_of_a_turn_is_found_and_so_are_changed_tags()
    {
        var sent = await Send("see <teammate-message> now");
        Write(Queued("enqueue", @"see <\teammate-message> now"));
        Assert.Equal(MessageState.Waiting, StateOf(sent));
        Write(Attached(@"see <\teammate-message> now", "peer"));
        Assert.Equal(MessageState.Started, StateOf(sent));
    }

    [Fact]
    public async Task One_that_waits_when_the_session_ends_is_lost_but_one_that_was_read_is_not()
    {
        var sent = await Send();
        Write(Queued("enqueue", "hello there"));
        Assert.Equal(MessageState.Lost, StateOf(sent, false));
        Write(Said("hello there", "peer"));
        Assert.Equal(MessageState.Started, StateOf(sent, false));
    }

    [Fact]
    public async Task One_that_is_held_back_can_still_come()
    {
        var sent = await Send();
        Write(JsonSerializer.Serialize(new { type = "system", content = "Held peer message — from an unidentified session; preview: «hello there» — not delivered to Claude (1 held)." }));
        var held = sent.Look(Now, true);
        Assert.Equal((MessageState.Held, false), (held.State, held.IsOver));
        Write(Said("hello there", "peer"));
        Assert.Equal(MessageState.Started, StateOf(held));
    }

    [Fact]
    public async Task What_another_session_sends_is_not_taken_for_it()
    {
        var sent = await Send("ok");
        Write(Said("that is ok for me", "peer"), Attached("ok then", "peer"), JsonSerializer.Serialize(new { type = "system", content = "Held peer message — from an unidentified session; preview: «not this» — not delivered" }));
        Assert.Equal(MessageState.Unknown, StateOf(sent));
        Write(Queued("enqueue", "ok"));
        var waiting = sent.Look(Now, true);
        Write(JsonSerializer.Serialize(new { type = "system", content = "Held peer message — from an unidentified session; preview: «ok» — not delivered" }));
        Assert.Equal(MessageState.Waiting, StateOf(waiting));
    }

    [Fact]
    public async Task One_whose_end_cannot_be_seen_comes_back_and_says_so()
    {
        var sent = await Send();
        Assert.Equal(MessageState.Unknown, sent.Look(Now.AddSeconds(5), true, true).State);
        var moved = (ClaudeMessage)sent.Look(Now.AddSeconds(15), true, true);
        Assert.Equal((MessageState.Lost, true), (moved.State, moved.IsUnsure));
        File.Delete(file);
        Assert.Equal(MessageState.Unknown, sent.Look(Now.AddSeconds(15), true).State);
        Assert.Equal(MessageState.Unknown, sent.Look(Now.AddSeconds(5), false).State);
        var gone = (ClaudeMessage)sent.Look(Now.AddSeconds(15), false);
        Assert.Equal((MessageState.Lost, true), (gone.State, gone.IsUnsure));
    }

    [Fact]
    public async Task Nothing_is_sent_that_Claude_Code_did_not_take()
    {
        await Assert.ThrowsAsync<GraftException>(() => ClaudeMessage.SendAsync(agent, "hello", Now, (_, _) => Task.FromResult(false)));
        await Assert.ThrowsAsync<GraftException>(() => Send("  "));
        await Assert.ThrowsAsync<GraftException>(() => Send(new('a', 8001)));
        Assert.False((await Send()).IsSilent(Now.AddSeconds(5)));
        Assert.True((await Send()).IsSilent(Now.AddSeconds(15)));
    }

    [Theory]
    [InlineData(null, ClaudeBypass.No, true)]
    [InlineData(null, ClaudeBypass.Unknown, false)]
    [InlineData(null, ClaudeBypass.Yes, false)]
    [InlineData("accept", ClaudeBypass.Yes, true)]
    [InlineData("hold", ClaudeBypass.No, false)]
    [InlineData("refuse", ClaudeBypass.No, false)]
    [InlineData("new word", ClaudeBypass.No, false)]
    public void A_session_that_may_not_ask_takes_none_unless_the_person_wants_it(string? said, ClaudeBypass bypass, bool takes)
    {
        File.WriteAllText(Path.Combine(home, "settings.json"), JsonSerializer.Serialize(said is null ? new Dictionary<string, string>() : new() { ["crossSessionInbound"] = said }));
        Assert.Equal(takes, ClaudeMessage.WhyNot(agent, bypass, [agent]) is null);
        Assert.NotNull(ClaudeMessage.WhyNot(agent, null, [agent]));
        Assert.NotNull(ClaudeMessage.WhyNot(agent, bypass, [agent, agent with { Process = 6 }]));
        Assert.NotNull(ClaudeMessage.WhyNot(agent with { Chat = null }, bypass, [agent]));
    }

    [Fact]
    public void A_project_can_forbid_messages_but_not_allow_them()
    {
        var project = Directory.CreateDirectory(Path.Combine(home, "work", "shop")).FullName;
        Directory.CreateDirectory(Path.Combine(home, "work", ".claude"));
        var its = Path.Combine(home, "work", ".claude", "settings.local.json");
        File.WriteAllText(its, """{"crossSessionInbound":"accept"}""");
        Assert.Null(ClaudeSettings.LetsIn(home, project));
        File.WriteAllText(Path.Combine(home, "settings.json"), """{"crossSessionInbound":"accept"}""");
        Assert.True(ClaudeSettings.LetsIn(home, project));
        File.WriteAllText(its, """{"crossSessionInbound":"hold"}""");
        Assert.False(ClaudeSettings.LetsIn(home, project));
        File.WriteAllText(its, "{ not json");
        Assert.False(ClaudeSettings.LetsIn(home, project));
    }

    [Theory]
    [InlineData("claude", ClaudeBypass.No)]
    [InlineData("claude --resume abc", ClaudeBypass.No)]
    [InlineData("claude --permission-mode manual", ClaudeBypass.No)]
    [InlineData("claude --permission-mode bypassPermissions", ClaudeBypass.Yes)]
    [InlineData("claude --permission-mode=bypassPermissions", ClaudeBypass.Yes)]
    [InlineData("claude --inherit-permission-mode bypassPermissions", ClaudeBypass.Yes)]
    [InlineData("claude --inherit-permission-mode=bypassPermissions", ClaudeBypass.Yes)]
    [InlineData("claude --dangerously-skip-permissions", ClaudeBypass.Yes)]
    [InlineData("claude --allow-dangerously-skip-permissions", ClaudeBypass.Yes)]
    [InlineData("claude --settings x.json", ClaudeBypass.Unknown)]
    [InlineData("claude --agent=fast", ClaudeBypass.Unknown)]
    public void What_a_session_was_started_with_tells_whether_it_can_skip_permissions(string line, ClaudeBypass expected) =>
        Assert.Equal(expected, ClaudeSettings.CanBypass(CommandLine.Parse(line), home, home));

    [Fact]
    public void Settings_can_turn_it_on_too_and_what_cannot_be_read_is_not_a_no()
    {
        Assert.Equal(ClaudeBypass.Unknown, ClaudeSettings.CanBypass(null, home, home));
        var its = Path.Combine(home, "settings.json");
        File.WriteAllText(its, """{"permissions":{"defaultMode":"bypassPermissions"}}""");
        Assert.Equal(ClaudeBypass.Yes, ClaudeSettings.CanBypass(["claude"], home, home));
        File.WriteAllText(its, """{"agent":"mine"}""");
        Assert.Equal(ClaudeBypass.Unknown, ClaudeSettings.CanBypass(["claude"], home, home));
        File.WriteAllText(its, "{");
        Assert.Equal(ClaudeBypass.Unknown, ClaudeSettings.CanBypass(["claude"], home, home));
    }

    [Fact]
    public void What_an_organisation_sent_counts()
    {
        var its = Path.Combine(home, "remote-settings.json");
        File.WriteAllText(its, """{"permissions":{"defaultMode":"bypassPermissions"}}""");
        Assert.Equal(ClaudeBypass.Yes, ClaudeSettings.CanBypass(["claude"], home, home));
        File.WriteAllText(Path.Combine(home, "settings.json"), """{"crossSessionInbound":"accept"}""");
        File.WriteAllText(its, """{"crossSessionInbound":"refuse"}""");
        Assert.False(ClaudeSettings.LetsIn(home, home));
    }

    [Theory]
    [InlineData("cli", null, true)]
    [InlineData("cli", "interactive", true)]
    [InlineData("cli", "bg", false)]
    [InlineData("sdk-cli", "interactive", false)]
    public void Only_what_a_person_opened_in_a_terminal_is_one(string entrypoint, string? kind, bool expected)
    {
        File.WriteAllText(Path.Combine(home, "sessions", "5.json"), JsonSerializer.Serialize(new { pid = 5, procStart = $"{Now.ToFileTime()}", sessionId = "one", entrypoint, kind }));
        Assert.Equal(expected, ClaudeSession.Of(home, 5, Now)!.Value.IsInTerminal);
    }

    [Fact]
    public async Task One_that_Claude_Code_throws_out_comes_back()
    {
        string Removed(string reason, string? text) => JsonSerializer.Serialize(new { type = "queue-operation", operation = "remove", reason, content = text });
        var sent = await Send();
        Write(Queued("enqueue", "hello there"), Removed("absorbed_mid_turn", "hello there"), Removed("cleared_on_cancel", "another"));
        var waiting = sent.Look(Now, true);
        Assert.Equal(MessageState.Waiting, waiting.State);
        Write(Removed("cleared_on_cancel", "hello there"));
        var dropped = (ClaudeMessage)((ClaudeMessage)waiting).Look(Now, true);
        Assert.Equal((MessageState.Lost, true, false), (dropped.State, dropped.IsDropped, dropped.IsUnsure));
    }

    [Fact]
    public async Task A_held_one_is_known_although_its_preview_has_no_quotes_and_brackets()
    {
        var sent = await Send("\"Don't\"  touch the (old) tests.\nPlease");
        Write(JsonSerializer.Serialize(new { type = "system", content = "Held peer message — from an unidentified session; preview: «Dont touch the old tests.» …[2 lines] — not delivered to Claude (1 held)." }));
        Assert.Equal(MessageState.Held, StateOf(sent));
    }

    [Fact]
    public void The_line_a_program_was_started_with_can_be_read()
    {
        Assert.Equal(Environment.GetCommandLineArgs().Skip(1), CommandLine.Of(Environment.ProcessId)!.TakeLast(Environment.GetCommandLineArgs().Length - 1));
        Assert.Null(CommandLine.Of(-1));
    }
}
