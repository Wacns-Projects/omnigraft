using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// The program that stays with a session and the app are both this test's process here, and the session is the program that started it.
public sealed class SayPipeTests : IDisposable
{
    private static readonly string Me = Environment.ProcessPath!;
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);
    private readonly string home = Directory.CreateTempSubdirectory("omnigraft-test-").FullName, instance = Guid.NewGuid().ToString("N")[..16], program;
    private readonly (int Process, DateTimeOffset Started) session;
    private readonly List<Task> helpers = [];
    private readonly Agent agent;
    private string? allowed;
    private bool isUnclear;

    public SayPipeTests()
    {
        program = Path.Combine(home, "omnigraft.exe");
        HookListen.ToRefuse = TimeSpan.FromSeconds(2);
        session = HookCall.ParentOf(Environment.ProcessId)!.Value;
        agent = new(new() { Provider = Provider.Claude, Name = "work", DataDir = home, HomeDir = home }, "s-1", AgentState.Idle, null) { Process = session.Process, Started = session.Started };
        Directory.CreateDirectory(Path.Combine(home, "sessions"));
        Session("s-1");
        allowed = HookFile.HomeId(home);
    }

    public void Dispose()
    {
        using (HookListen.EndAll(program)) Task.WaitAll([.. helpers], Wait);
        Directory.Delete(home, true);
    }

    private void Session(string id, string entrypoint = "cli") => Files.WriteAtomic(Path.Combine(home, "sessions", $"{session.Process}.json"),
        JsonSerializer.Serialize(new { pid = session.Process, procStart = $"{session.Started.ToFileTime()}", sessionId = id, status = "idle", statusUpdatedAt = 1, entrypoint }));

    private SayPipe App(string? helper = null) => new(HookListen.PipeName(instance), helper ?? Me, id => Task.FromResult<(string?, bool)>(isUnclear ? (null, false) : id.Equals(allowed, StringComparison.OrdinalIgnoreCase) ? (home, false) : (null, true)));

    private Task Helper(string inbox = "none", string? app = null, string? homeId = null, string source = "startup", DateTimeOffset? now = null)
    {
        var asked = JsonSerializer.Serialize(new { hook_event_name = "SessionStart", source, cwd = home, session_id = "s-1" });
        var variables = new Dictionary<string, string> { ["CLAUDE_CODE_MESSAGING_SOCKET"] = @"\\.\pipe\" + inbox, ["CLAUDE_CODE_MESSAGING_TOKEN"] = "secret", ["CLAUDE_CONFIG_DIR"] = home };
        var its = Task.Run(() => HookListen.RunAsync(["claude", instance, homeId ?? HookFile.HomeId(home)], new MemoryStream(Encoding.UTF8.GetBytes(asked)), app ?? Me, program, session.Process, session.Started, variables.GetValueOrDefault, now ?? session.Started));
        helpers.Add(its);
        return its;
    }

    private static async Task Until(Func<bool> so)
    {
        for (var until = DateTime.UtcNow + Wait; !so(); await Task.Delay(20)) Assert.True(DateTime.UtcNow < until, "It took too long.");
    }

    /// Takes one connection like Claude Code does, and hangs up at once when the key is wrong.
    private static async Task<string[]> Inbox(string name, bool refuses = false)
    {
        using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await pipe.WaitForConnectionAsync().WaitAsync(Wait);
        using var reader = new StreamReader(pipe, leaveOpen: true);
        var auth = await reader.ReadLineAsync().WaitAsync(Wait);
        if (refuses) return [auth!];
        var said = await reader.ReadLineAsync().WaitAsync(Wait);
        Assert.Null(await reader.ReadLineAsync().WaitAsync(Wait));
        return [auth!, said!];
    }

    [Fact]
    public async Task A_message_reaches_the_inbox_of_its_session_with_the_key()
    {
        using var app = App();
        var inbox = "OmniGraft.Test." + instance;
        _ = Helper(inbox);
        await Until(() => app.BypassOf(agent) is not null);
        Assert.Null(app.BypassOf(agent with { Process = 4 }));
        Assert.Null(app.BypassOf(agent with { Started = session.Started.AddSeconds(1) }));
        var got = Inbox(inbox);
        Assert.True(await app.SayAsync(agent, new("1", "s-1", "h\u00e9llo\nthere")));
        var lines = await got;
        using var auth = JsonDocument.Parse(lines[0]);
        using var said = JsonDocument.Parse(lines[1]);
        Assert.Equal(("auth", "secret"), (auth.RootElement.GetProperty("type").GetString(), auth.RootElement.GetProperty("token").GetString()));
        Assert.Equal(("user", "s-1", "h\u00e9llo\nthere"), (said.RootElement.GetProperty("type").GetString(), said.RootElement.GetProperty("session_id").GetString(), said.RootElement.GetProperty("message").GetProperty("content").GetString()));
        // Each comes on its own, and one that isn't taken doesn't end it.
        got = Inbox(inbox, refuses: true);
        // Hanging up is seen at once, so only a slow PC needs this long.
        HookListen.ToRefuse = Wait;
        Assert.False(await app.SayAsync(agent, new("2", "s-1", "again")));
        HookListen.ToRefuse = TimeSpan.FromSeconds(2);
        await got;
        got = Inbox(inbox);
        Assert.True(await app.SayAsync(agent, new("3", "s-1", "third")));
        Assert.Contains("third", (await got)[1]);
        // After /clear the session shows another conversation.
        Session("s-2");
        Assert.False(await app.SayAsync(agent, new("4", "s-1", "too late")));
    }

    [Fact]
    public async Task It_waits_for_an_app_that_starts_later_and_comes_back_to_it()
    {
        _ = Helper();
        await Task.Delay(200);
        using (var first = App()) await Until(() => first.BypassOf(agent) is not null);
        using var second = App();
        await Until(() => second.BypassOf(agent) is not null);
    }

    [Fact]
    public async Task It_ends_when_the_account_is_turned_off_and_when_all_are_told_to()
    {
        using var app = App();
        var its = Helper();
        await Until(() => app.BypassOf(agent) is not null);
        await app.EndAsync(HookFile.HomeId(home));
        await its.WaitAsync(Wait);
        await Until(() => app.BypassOf(agent) is null);
        allowed = null;
        await Helper().WaitAsync(Wait);
        allowed = HookFile.HomeId(home);
        its = Helper();
        await Until(() => app.BypassOf(agent) is not null);
        using (HookListen.EndAll(program))
        {
            await its.WaitAsync(Wait);
            await Helper().WaitAsync(Wait);
        }
        _ = Helper();
        await Until(() => app.BypassOf(agent) is not null);
    }

    [Fact]
    public async Task What_cannot_be_told_just_now_does_not_end_it()
    {
        using var app = App();
        isUnclear = true;
        var its = Helper();
        await Task.Delay(1000);
        Assert.Null(app.BypassOf(agent));
        isUnclear = false;
        await Until(() => app.BypassOf(agent) is not null);
        Assert.False(its.IsCompleted);
        // Claude Code is just writing its small file.
        var file = Path.Combine(home, "sessions", $"{session.Process}.json");
        File.WriteAllText(file, "{");
        var got = app.SayAsync(agent, new("1", "s-1", "hello"));
        await Task.Delay(300);
        Session("s-2");
        Assert.False(await got);
        Assert.NotNull(app.BypassOf(agent));
    }

    [Fact]
    public void Nothing_fails_when_something_else_has_the_name_of_the_end()
    {
        using var other = new Mutex(false, HookListen.EndName(program + "x"));
        using (HookListen.EndAll(program + "x")) { }
        using (HookListen.EndAll(program)) using (HookListen.EndAll(program)) { }
    }

    [Fact]
    public async Task Only_one_stays_with_a_session()
    {
        using var app = App();
        var first = Helper();
        await Until(() => app.BypassOf(agent) is not null);
        await Helper(source: "clear").WaitAsync(Wait);
        Assert.False(first.IsCompleted);
    }

    [Theory]
    [InlineData("sdk-cli")]
    [InlineData("claude-desktop")]
    public async Task It_does_not_stay_with_a_script_or_an_app(string entrypoint)
    {
        Session("s-1", entrypoint);
        await Helper().WaitAsync(Wait);
    }

    [Fact]
    public async Task It_does_not_stay_for_another_folder_and_tells_other_programs_nothing()
    {
        await Helper(homeId: "0123456789ABCDEF").WaitAsync(Wait);
        using var app = App();
        _ = Helper(app: @"C:\elsewhere\OmniGraft.exe");
        await Task.Delay(1000);
        Assert.Null(app.BypassOf(agent));
    }

    [Fact]
    public async Task The_app_listens_only_to_its_own_program()
    {
        using var app = App(@"C:\elsewhere\omnigraft.exe");
        _ = Helper();
        await Task.Delay(1000);
        Assert.Null(app.BypassOf(agent));
    }

    [Theory]
    [InlineData("clear", 0)]
    [InlineData("startup", 60)]
    public async Task What_it_did_not_see_from_the_start_is_not_known(string source, int seconds)
    {
        using var app = App();
        _ = Helper(source: source, now: session.Started.AddSeconds(seconds));
        await Until(() => app.BypassOf(agent) is not null);
        Assert.Equal(ClaudeBypass.Unknown, app.BypassOf(agent));
    }
}
