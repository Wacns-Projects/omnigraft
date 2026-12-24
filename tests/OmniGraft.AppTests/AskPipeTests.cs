using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// The command and the app are both this test's process here, and the session is the program that started it.
public sealed class AskPipeTests : IDisposable
{
    private const string HomeId = "0123456789ABCDEF";
    private static readonly string Me = Environment.ProcessPath!;
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);
    private readonly string home = Directory.CreateTempSubdirectory("omnigraft-test-").FullName, instance = Guid.NewGuid().ToString("N")[..16];
    private readonly (int Process, DateTimeOffset Started) session;

    public AskPipeTests()
    {
        Directory.CreateDirectory(Path.Combine(home, "sessions"));
        using var server = new NamedPipeServerStream("OmniGraft.Test." + instance, PipeDirection.InOut);
        using var client = new NamedPipeClientStream("OmniGraft.Test." + instance);
        client.Connect(Wait);
        server.WaitForConnection();
        session = HookCall.CallerOf(server, Me)!.Value;
    }

    public void Dispose() => Directory.Delete(home, true);

    private void Session(string status, int stamp = 1, string id = "s-1") => Files.WriteAtomic(Path.Combine(home, "sessions", $"{session.Process}.json"),
        JsonSerializer.Serialize(new { pid = session.Process, procStart = $"{session.Started.ToFileTime()}", sessionId = id, status, statusUpdatedAt = stamp }));

    private static string Asked(string tool = "Bash", string input = "{\"command\":\"echo h\u00e9llo\"}", string mode = "default", string more = "") =>
        $"{{\"hook_event_name\":\"PermissionRequest\",\"session_id\":\"s-1\",\"transcript_path\":\"C:\\\\secret.jsonl\",\"cwd\":\"C:\\\\work\",\"permission_mode\":\"{mode}\",\"tool_name\":\"{tool}\",\"tool_input\":{input}{more}}}";

    private AskPipe Pipe(Func<Asked, CancellationToken, Task<HookAnswer>> ask, string? helper = null) => new(HookCall.PipeName(instance), helper ?? Me, id => Task.FromResult(id == HomeId ? home : null), ask);
    private AskPipe Pipe(HookAnswer answer) => Pipe((_, _) => Task.FromResult(answer));

    private async Task<string> Call(string asked, string? app = null, string? homeId = null, TimeSpan? patience = null)
    {
        using var output = new MemoryStream();
        await HookCall.RunAsync(["claude", instance, homeId ?? HomeId], new MemoryStream(Encoding.UTF8.GetBytes(asked)), output, app ?? Me, patience ?? Wait).WaitAsync(Wait * 2);
        return Encoding.UTF8.GetString(output.ToArray());
    }

    /// The pipe needs a moment until it is there, and the command doesn't wait for it.
    private async Task Ready()
    {
        for (var until = DateTime.UtcNow + Wait; !File.Exists(@"\\.\pipe\" + HookCall.PipeName(instance)) && DateTime.UtcNow < until;) await Task.Delay(10);
    }

    [Fact]
    public async Task A_yes_and_a_no_reach_Claude_Code_in_its_own_words()
    {
        Session("waiting");
        HookRequest? got = null;
        var answer = new HookAnswer(HookDecision.Allow);
        using var pipe = Pipe((r, _) => { got = r.Request; return Task.FromResult(answer); });
        await Ready();
        Assert.Equal("""{"hookSpecificOutput":{"hookEventName":"PermissionRequest","decision":{"behavior":"allow"}}}""", await Call(Asked(more: ",\"agent_type\":\"Explore\",\"mcp_server\":{\"name\":\"files\",\"source\":\"project\"}")));
        Assert.Equal(("s-1", "Bash", @"C:\work", "Explore", "files", "project"), (got!.Session, got.Tool, got.Folder, got.Helper, got.Server, got.Source));
        Assert.Equal("echo h\u00e9llo", got.Input.GetProperty("command").GetString());
        answer = new(HookDecision.Deny, "Not n\u00f6w");
        using var said = JsonDocument.Parse(await Call(Asked()));
        var decision = said.RootElement.GetProperty("hookSpecificOutput").GetProperty("decision");
        Assert.Equal(("deny", "Not n\u00f6w"), (decision.GetProperty("behavior").GetString(), decision.GetProperty("message").GetString()));
    }

    [Fact]
    public void Where_the_conversation_is_kept_stays_with_the_command()
    {
        Session("waiting");
        using var asked = JsonDocument.Parse(Asked());
        var sent = Encoding.UTF8.GetString(HookCall.Write(HookCall.Request(asked.RootElement, HomeId)!));
        Assert.DoesNotContain("secret", sent);
    }

    [Theory]
    [InlineData("busy", "s-1")]
    [InlineData("idle", "s-1")]
    [InlineData("waiting", "another")]
    public async Task A_session_that_does_not_wait_is_handed_back(string status, string id)
    {
        Session(status, id: id);
        var (asked, why) = (false, "");
        using var pipe = Pipe((_, _) => { asked = true; return Task.FromResult(new HookAnswer(HookDecision.Allow)); });
        pipe.Arrived += (_, w) => why = w;
        await Ready();
        Assert.Equal("", await Call(Asked()));
        Assert.False(asked);
        Assert.NotEqual("", why);
    }

    [Fact]
    public async Task A_session_that_begins_to_wait_a_moment_later_is_asked_about()
    {
        Session("busy");
        using var pipe = Pipe(new HookAnswer(HookDecision.Allow));
        await Ready();
        var call = Call(Asked());
        await Task.Delay(500);
        Session("waiting");
        Assert.Contains("allow", await call);
    }

    [Theory]
    [InlineData("busy", 2)]
    [InlineData("waiting", 2)]
    public async Task What_was_answered_there_is_gone_here_and_the_command_ends(string status, int stamp)
    {
        Session("waiting");
        var gone = new TaskCompletionSource();
        using var pipe = Pipe(async (_, stop) =>
        {
            Session(status, stamp);
            try { await Task.Delay(Timeout.Infinite, stop); } finally { gone.TrySetResult(); }
            return new(HookDecision.Allow);
        });
        await Ready();
        Assert.Equal("", await Call(Asked()));
        await gone.Task.WaitAsync(Wait);
    }

    [Fact]
    public async Task A_late_yes_is_not_given_to_the_next_question()
    {
        Session("waiting");
        using var pipe = Pipe((_, _) => { Session("waiting", 2); return Task.FromResult(new HookAnswer(HookDecision.Allow)); });
        await Ready();
        Assert.Equal("", await Call(Asked()));
    }

    [Fact]
    public async Task A_command_that_is_ended_takes_its_question_away()
    {
        Session("waiting");
        var gone = new TaskCompletionSource();
        using var pipe = Pipe(async (_, stop) => { try { await Task.Delay(Timeout.Infinite, stop); } finally { gone.TrySetResult(); } return HookAnswer.None; });
        await Ready();
        Assert.Equal("", await Call(Asked(), patience: TimeSpan.FromSeconds(1)));
        await gone.Task.WaitAsync(Wait);
    }

    [Fact]
    public async Task A_busy_app_is_waited_for_and_one_that_does_not_run_is_not()
    {
        Session("waiting");
        var name = HookCall.PipeName(instance);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal("", await Call(Asked()));
        Assert.InRange(watch.Elapsed, TimeSpan.Zero, HookCall.WhileBusy);
        var said = "";
        // Between the two apps the place is empty for a moment. On a slow PC the command can look just then, and rightly finds nobody.
        for (var tries = 0; said.Length == 0 && tries < 5; tries++) said = await WhileTaken();
        Assert.Contains("allow", said);

        async Task<string> WhileTaken()
        {
            // Its only place is taken for longer than the command waits for an app that may not be there.
            var taken = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            var other = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await other.ConnectAsync(Wait, default);
            var call = Call(Asked());
            await Task.Delay(HookCall.ToConnect * 3);
            Assert.False(call.IsCompleted);
            other.Dispose();
            taken.Dispose();
            using var pipe = Pipe(new HookAnswer(HookDecision.Allow));
            return await call;
        }
    }

    [Fact]
    public async Task All_open_questions_are_handed_back_at_once_and_new_ones_still_come()
    {
        Session("waiting");
        var (count, answers) = (0, false);
        using var pipe = Pipe(async (_, stop) => { Interlocked.Increment(ref count); if (!answers) await Task.Delay(Timeout.Infinite, stop); return new(HookDecision.Allow); });
        await Ready();
        var calls = Enumerable.Range(0, 4).Select(_ => Call(Asked())).ToList();
        for (var until = DateTime.UtcNow + Wait; Volatile.Read(ref count) < 4 && DateTime.UtcNow < until;) await Task.Delay(20);
        Assert.Equal(4, count);
        pipe.HandBack();
        Assert.All(await Task.WhenAll(calls), said => Assert.Equal("", said));
        answers = true;
        await Ready();
        Assert.Contains("allow", await Call(Asked()));
    }

    [Fact]
    public async Task Another_program_can_neither_answer_nor_ask()
    {
        Session("waiting");
        var asked = false;
        using (var pipe = Pipe((_, _) => { asked = true; return Task.FromResult(new HookAnswer(HookDecision.Allow)); }))
        {
            await Ready();
            Assert.Equal("", await Call(Asked(), app: @"C:\Program Files\OmniGraft\OmniGraft.exe"));
            Assert.Equal("", await Call(Asked(), homeId: "FEDCBA9876543210"));
        }
        using (var pipe = Pipe((_, _) => { asked = true; return Task.FromResult(new HookAnswer(HookDecision.Allow)); }, @"C:\cli\omnigraft.exe"))
        {
            await Ready();
            Assert.Equal("", await Call(Asked()));
        }
        Assert.False(asked);
    }

    [Fact]
    public async Task A_name_that_is_taken_is_known()
    {
        using var other = new NamedPipeServerStream(HookCall.PipeName(instance), PipeDirection.InOut, 5);
        using var pipe = Pipe(HookAnswer.None);
        for (var until = DateTime.UtcNow + Wait; !pipe.IsTaken && DateTime.UtcNow < until;) await Task.Delay(20);
        Assert.True(pipe.IsTaken);
    }

    [Theory]
    [InlineData("AskUserQuestion", """{"questions":[{"question":"Which?"}],"answers":{"Which?":"made up"},"more":1.50}""", """{"questions":[{"question":"Which?"}],"more":1.50,"answers":{"Which?":"A, B"}}""")]
    [InlineData("ExitPlanMode", """{"plan":"# Do it","planFilePath":"p.md"}""", """{"plan":"# Do it","planFilePath":"p.md"}""")]
    public void Questions_and_plans_go_back_as_they_came_with_the_answers(string tool, string input, string back)
    {
        using var asked = JsonDocument.Parse(Asked(tool, input));
        var said = HookCall.Decision(HookCall.Request(asked.RootElement, HomeId)!, new(HookDecision.Allow, Answers: new Dictionary<string, string> { ["Which?"] = "A, B" }))!;
        Assert.Contains($"\"updatedInput\":{back}", Encoding.UTF8.GetString(said));
    }

    [Theory]
    [InlineData("")]
    [InlineData("nonsense")]
    [InlineData("[]")]
    [InlineData("{\"hook_event_name\":\"PreToolUse\"}")]
    public async Task Nothing_is_said_about_what_is_not_a_question(string asked)
    {
        using var pipe = Pipe(new HookAnswer(HookDecision.Allow));
        await Ready();
        Assert.Equal("", await Call(asked));
    }

    [Fact]
    public async Task Nothing_is_said_in_modes_that_never_ask_for_too_much_or_without_the_app()
    {
        Session("waiting");
        Assert.Equal("", await Call(Asked()));
        using var pipe = Pipe(new HookAnswer(HookDecision.Allow));
        await Ready();
        Assert.Equal("", await Call(Asked(mode: "bypassPermissions")));
        Assert.Equal("", await Call(Asked(mode: "dontAsk")));
        Assert.Equal("", await Call(Asked(input: $"{{\"command\":\"{new string('x', HookCall.Longest)}\"}}")));
        Assert.Contains("allow", await Call(Asked(input: $"{{\"command\":\"{new string('x', HookCall.Longest / 2)}\"}}")));
        // These take three and six times as much between the two.
        Assert.Contains("allow", await Call(Asked(input: $"{{\"command\":\"{new string('é', HookCall.Longest / 2 - 1000)}\"}}")));
        Assert.Contains("allow", await Call(Asked(input: $"{{\"command\":\"{new string('\'', HookCall.Longest - 1000)}\"}}")));
    }
}
