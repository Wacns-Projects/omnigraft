using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class CodexMessageTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-message-" + Guid.NewGuid().ToString("N"));
    private readonly Agent agent;
    private readonly string file;

    public CodexMessageTests()
    {
        var home = new Account { Provider = Provider.ChatGpt, Name = "work", DataDir = Path.Combine(root, "data"), HomeDir = Path.Combine(root, "home") };
        file = Path.Combine(home.HomeDir, "a.jsonl");
        Directory.CreateDirectory(home.HomeDir);
        File.WriteAllText(file, "");
        agent = new(home, "one", AgentState.Idle, null) { IsOnScreen = true, Chat = new(home, "one", file, "A", @"C:\work\shop", DateTimeOffset.UnixEpoch) };
    }
    public void Dispose() => Directory.Delete(root, true);

    private void Write(params object[] payloads) => File.AppendAllText(file, string.Concat(payloads.Select(p => JsonSerializer.Serialize(new { type = "event_msg", payload = p }) + "\n")));
    private static object Began(string turn, string by = "queue") => new { type = "task_started", turn_id = turn, turn_attribution = new { turn_trigger = by } };
    private static object Asked(string turn, string text) => new { type = "item_completed", turn_id = turn, item = new { type = "UserMessage", content = new[] { new { type = "text", text } } } };
    private static object Ended(string turn, string? error = null) => error is null ? new { type = "task_complete", turn_id = turn } : new { type = "task_complete", turn_id = turn, error = new { message = error } };
    private CodexMessage Sent(string text = "Go on") => new(agent, text, "m1") { State = MessageState.Waiting };

    [Fact]
    public void AMessageIsFollowedInTheRecord()
    {
        // A list that isn't there or can't be read says nothing.
        Assert.Equal(MessageState.Waiting, Sent().Look().State);
        var list = Path.Combine(root, "home", "queue_1.sqlite");
        File.WriteAllText(list, "no list");
        Assert.Equal(MessageState.Waiting, Sent().Look().State);
        File.Delete(list);
        List("m1");
        Assert.Equal(MessageState.Waiting, Sent().Look().State);
        List();
        var message = Sent("Go on\nplease").Look();
        Assert.Equal(MessageState.Unknown, message.State);
        // Nor does a record that can't be read, or that is shorter than it was.
        using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Assert.Equal(MessageState.Waiting, Sent().Look().State);
        Assert.Equal(MessageState.Waiting, (Sent() with { Read = 1000 }).Look().State);
        Write(Began("1"), Asked("1", "Another one"), Ended("1"), Began("2", "user"), Asked("2", "Go on\nplease"), Ended("2"));
        Assert.Equal(MessageState.Unknown, (message = message.Look()).State);
        Write(Began("3"), Asked("3", "Go on\r\nplease"));
        Assert.Equal(MessageState.Started, (message = message.Look()).State);
        Assert.Equal(MessageState.Started, message.Look().State);
        // Half a line is left for the next look.
        File.AppendAllText(file, "{\"type\":\"event_msg\",");
        Assert.Equal(MessageState.Started, (message = message.Look()).State);
        File.AppendAllText(file, "\"payload\":{\"type\":\"task_complete\",\"turn_id\":\"3\"}}\n");
        Assert.Equal((MessageState.Answered, true), (message.Look().State, message.Look().IsOver));
    }

    [Fact]
    public void ItIsNotMissingWhileCodexPreparesATurnFromItsList()
    {
        List();
        Write(Began("1"));
        var message = Sent().Look();
        Assert.Equal(MessageState.Waiting, message.State);
        // It was for another one.
        Write(Asked("1", "Another one"));
        Assert.Equal(MessageState.Waiting, (message = message.Look()).State);
        Write(Ended("1"));
        Assert.Equal(MessageState.Unknown, message.Look().State);
        Write(Began("2"), Asked("2", "Go on"));
        Assert.Equal(MessageState.Started, message.Look().State);
    }

    /// Codex's list of the messages that wait.
    private void List(params string[] ids)
    {
        var list = Path.Combine(root, "home", "queue_1.sqlite");
        File.Delete(list);
        Assert.Equal(0, sqlite3_open_v2(Encoding.UTF8.GetBytes(list + '\0'), out var connection, 6, 0));
        foreach (var one in ids.Select(i => $"INSERT INTO queued_items VALUES ('{i}')").Prepend("CREATE TABLE queued_items (id TEXT)")) Assert.Equal(0, sqlite3_exec(connection, Encoding.UTF8.GetBytes(one + '\0'), 0, 0, 0));
        Assert.Equal(0, sqlite3_close_v2(connection));
    }

    [DllImport("winsqlite3")] private static extern int sqlite3_open_v2(byte[] file, out nint connection, int flags, nint vfs);
    [DllImport("winsqlite3")] private static extern int sqlite3_exec(nint connection, byte[] sql, nint callback, nint argument, nint error);
    [DllImport("winsqlite3")] private static extern int sqlite3_close_v2(nint connection);

    [Fact]
    public void AnAnswerThatFailedIsNoAnswer()
    {
        Write(Began("1"), Asked("1", "Go on"), Ended("1", "You’ve hit\nyour usage limit."));
        var message = Sent().Look();
        Assert.Equal((MessageState.Failed, "You’ve hit your usage limit."), (message.State, message.Problem));
        // Nothing that comes later changes it.
        Write(Began("2"), Asked("2", "Go on"), Ended("2"));
        Assert.Equal(MessageState.Failed, message.Look().State);
    }

    [Fact]
    public void AStoppedTurnIsTold()
    {
        Write(Began("1"), Asked("1", "Go on"), new { type = "turn_aborted", turn_id = "1" });
        Assert.Equal(MessageState.Stopped, Sent().Look().State);
    }

    [Fact]
    public async Task OnlyASessionOnScreenTakesOne()
    {
        Assert.Null(CodexMessage.WhyNot(agent));
        Assert.NotNull(CodexMessage.WhyNot(agent with { IsOnScreen = false }));
        Assert.NotNull(CodexMessage.WhyNot(agent with { Home = agent.Home with { Provider = Provider.Claude } }));
        Assert.Contains("plan", CodexMessage.WhyNot(agent with { HasPlan = true }));
        await Assert.ThrowsAsync<GraftException>(() => CodexMessage.SendAsync(agent, "  \n "));
        await Assert.ThrowsAsync<GraftException>(() => CodexMessage.SendAsync(agent, new('x', CodexMessage.Longest + 1)));
        // This program isn't Codex, whatever its number says.
        await Assert.ThrowsAsync<GraftException>(() => CodexMessage.SendAsync(agent with { Terminal = Environment.ProcessId }, "Go on"));
    }

    [Fact]
    public async Task ACommandThatIsLateHasEndedBeforeThatIsTold()
    {
        string In(string name) => Path.Combine(root, name);
        var (began, go, done, file, patience) = (In("began.txt"), In("go.txt"), In("done.txt"), In("late.cmd"), TimeSpan.FromMilliseconds(500));
        // It ends only when it is told to, so it is late on any PC. Looks once in a second, and not for ever.
        File.WriteAllText(file, $"@echo x>\"{began}\"\r\n@for /L %%i in (1,1,30) do @if not exist \"{go}\" ping -n 2 127.0.0.1 >nul\r\n@echo x>\"{done}\"\r\n");
        var late = Usage.RunCodexAsync(agent.Home, Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/c", file], patience, "Late.");
        for (var i = 0; !File.Exists(began); i++) { Assert.True(i < 1000, "It never began."); await Task.Delay(20); }
        // Its limit began before this, and is over first.
        await Task.Delay(patience * 3);
        File.WriteAllText(go, "");
        var problem = await Assert.ThrowsAsync<GraftException>(() => late);
        Assert.Equal(("Late.", true), (problem.Message, File.Exists(done)));
    }

    [Fact]
    public void OtherConversationsOfTheTerminalAreFound()
    {
        var its = agent with { Terminal = Environment.ProcessId };
        // It can't be told without the folder.
        Assert.True(CodexMessage.MayBeUnseen(its));
        var locks = Directory.CreateDirectory(Path.Combine(root, "home", "thread-writer-locks")).FullName;
        using var mine = File.Create(Path.Combine(locks, "one.lock"));
        File.WriteAllText(Path.Combine(locks, "old.lock"), "");
        Assert.False(CodexMessage.MayBeUnseen(its));
        using var other = File.Create(Path.Combine(locks, "two.lock"));
        Assert.True(CodexMessage.MayBeUnseen(its));
        Assert.False(CodexMessage.MayBeUnseen(its with { Terminal = 4 }));
        // In a server, that one has them open.
        Assert.True(CodexMessage.MayBeUnseen(its with { Terminal = 4, Server = Environment.ProcessId }));
    }
}
