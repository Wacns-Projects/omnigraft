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

    private AskPipe Pipe(Func<Asked, CancellationToken, Task<HookAnswer>> ask, string? helper = null) => new(HookCall.PipeName(instance), helper ?? Me, r => Task.FromResult(r.Home == HomeId ? home : null), ask);
    private AskPipe Pipe(HookAnswer answer) => Pipe((_, _) => Task.FromResult(answer));

    private async Task<string> Call(string asked, string? app = null, string? homeId = null, TimeSpan? patience = null)
    {
        using var output = new MemoryStream();
        await HookCall.RunAsync(["claude", instance, homeId ?? HomeId], new MemoryStream(Encoding.UTF8.GetBytes(asked)), output, app ?? Me, patience ?? Wait).WaitAsync(Wait * 2);
        return Encoding.UTF8.GetString(output.ToArray());
    }

    /// The pipe needs a moment until it is there, and the command doesn't wait for it. File.Exists would take its place for a moment.
    private async Task Ready()
    {
        for (var until = DateTime.UtcNow + Wait; !Directory.EnumerateFiles(@"\\.\pipe\").Any(p => p.EndsWith(HookCall.PipeName(instance), StringComparison.OrdinalIgnoreCase)) && DateTime.UtcNow < until;) await Task.Delay(10);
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

    [Theory]
    [InlineData("claude", "Agent")]
    [InlineData("codex", "spawn_agent")]
    public async Task A_helper_agent_is_held_back_while_its_session_works(string app, string tool)
    {
        Session("busy");
        Asked? got = null;
        using var pipe = Pipe((r, _) => { got = r; return Task.FromResult(new HookAnswer(HookDecision.Deny, "Later")); });
        await Ready();
        using var output = new MemoryStream();
        var asked = Asked(tool, "{\"prompt\":\"Look\"}").Replace("PermissionRequest", "PreToolUse");
        await HookCall.RunAsync(["hold", app, instance, HomeId], new MemoryStream(Encoding.UTF8.GetBytes(asked)), output, Me, Wait).WaitAsync(Wait * 2);
        Assert.Equal("""{"hookSpecificOutput":{"hookEventName":"PreToolUse","permissionDecision":"deny","permissionDecisionReason":"Later"}}""", Encoding.UTF8.GetString(output.ToArray()));
        Assert.Equal((true, false, tool), (got!.Request.Holds, got.IsOfApp, got.Request.Tool));
        Assert.NotNull(got.Until);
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
        using var pipe = new AskPipe(HookCall.PipeName(instance), Me, _ => Task.FromResult<string?>(home), (_, _) => Task.FromResult(new HookAnswer(HookDecision.Allow))) { ToWait = Wait };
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
        var (arrived, gone) = (new TaskCompletionSource(), new TaskCompletionSource());
        using var pipe = Pipe(async (_, stop) => { arrived.TrySetResult(); try { await Task.Delay(Timeout.Infinite, stop); } finally { gone.TrySetResult(); } return HookAnswer.None; });
        await Ready();
        // On a slow PC the command can end before its question is there. Then it waits longer the next time.
        for (var seconds = 1; !arrived.Task.IsCompleted; seconds *= 2)
        {
            Assert.True(seconds < 30, "The question never arrived.");
            Assert.Equal("", await Call(Asked(), patience: TimeSpan.FromSeconds(seconds)));
        }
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
            var taken = await WhenFree();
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

        // The app of the try before can still be closing its places.
        async Task<NamedPipeServerStream> WhenFree()
        {
            for (var waited = System.Diagnostics.Stopwatch.StartNew(); ; await Task.Delay(20))
                try { return new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly); }
                catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && waited.Elapsed < Wait) { }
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
    public async Task The_name_is_free_once_it_is_closed()
    {
        for (var i = 0; i < 50; i++)
        {
            using (Pipe(HookAnswer.None)) await Ready();
            // Throws while another one has it.
            using var next = new NamedPipeServerStream(HookCall.PipeName(instance), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
        }
    }

    [Fact]
    public async Task A_name_that_is_taken_is_known()
    {
        using var other = new NamedPipeServerStream(HookCall.PipeName(instance), PipeDirection.InOut, 5);
        using var pipe = Pipe(HookAnswer.None);
        for (var until = DateTime.UtcNow + Wait; !pipe.IsTaken && DateTime.UtcNow < until;) await Task.Delay(20);
        Assert.True(pipe.IsTaken);
    }

    private const string Session1 = "01a00000-0000-7000-8000-000000000001", Helper = "01a00000-0000-7000-8000-000000000002";
    private const string Allowed = """{"hookSpecificOutput":{"hookEventName":"PermissionRequest","decision":{"behavior":"allow"}}}""";

    /// As Codex writes it, with one call for each command that is at work.
    private void Record(string reviewer = "user", string id = Session1, params string[] commands)
    {
        var lines = commands.Select((c, i) => (object)new { type = "response_item", payload = new { type = "function_call", call_id = $"c{i}", name = "exec_command", arguments = JsonSerializer.Serialize(new { cmd = c }) } })
            .Prepend(new { type = "turn_context", payload = new { turn_id = "t1", approvals_reviewer = "user" } });
        if (reviewer != "user") lines = lines.Append(new { type = "event_msg", payload = new { type = "thread_settings_applied", thread_settings = new { approvals_reviewer = reviewer } } });
        File.WriteAllLines(RecordOf(id), lines.Select(l => JsonSerializer.Serialize(l)));
    }
    private string RecordOf(string id) => Path.Combine(home, "sessions", $"rollout-{id}.jsonl");

    private async Task<string> CallOfCodex(string command, string reason = "", string session = Session1, string? helperId = null, TimeSpan? patience = null)
    {
        var all = new Dictionary<string, object> { ["session_id"] = session, ["turn_id"] = "t1", ["transcript_path"] = RecordOf(helperId ?? Session1), ["cwd"] = @"C:\work", ["hook_event_name"] = "PermissionRequest",
            ["model"] = "m", ["permission_mode"] = "default", ["tool_name"] = "Bash", ["tool_input"] = new { command, description = reason } };
        if (helperId is not null) (all["agent_id"], all["agent_type"]) = (helperId, "worker");
        using var output = new MemoryStream();
        await HookCall.RunAsync(["codex", instance, HomeId], new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(all)), output, Me, patience ?? Wait).WaitAsync(Wait * 2);
        return Encoding.UTF8.GetString(output.ToArray());
    }

    /// No program of Codex is above this test.
    private AskPipe PipeOfCodex(Func<Asked, CancellationToken, Task<HookAnswer>> ask, bool isCodex = true, bool isOn = true) =>
        new(HookCall.PipeName(instance), Me, r => Task.FromResult(isOn && r is { App: Provider.ChatGpt, Home: HomeId } ? home : null), ask, (_, at, session) => isCodex && at == home && session == Session1);

    [Fact]
    public async Task A_yes_and_a_no_reach_Codex()
    {
        Record(commands: ["one", "two"]);
        Record(id: Helper, commands: ["three"]);
        var (asked, answer) = (new List<Asked>(), new HookAnswer(HookDecision.Allow));
        using var pipe = PipeOfCodex((a, _) => { asked.Add(a); return Task.FromResult(answer); });
        await Ready();
        var before = DateTimeOffset.UtcNow;
        Assert.Equal(Allowed, await CallOfCodex("one"));
        Assert.Equal(0, asked[0].Process);
        Assert.InRange(asked[0].Until!.Value, before.AddSeconds(HookCall.CodexSeconds), DateTimeOffset.UtcNow.AddSeconds(HookCall.CodexSeconds));
        Assert.Equal("", await asked[0].Outcome.WaitAsync(Wait));
        answer = new(HookDecision.Deny);
        Assert.Contains("deny", await CallOfCodex("two"));
        Assert.Contains("deny", await CallOfCodex("three", helperId: Helper));
        Assert.Equal(Helper, asked[2].Request.HelperId);
    }

    [Fact]
    public async Task What_is_not_sure_is_handed_back_to_Codex()
    {
        Record(commands: ["one", "two"]);
        var (count, said) = (0, new List<string>());
        AskPipe Its(bool isCodex = true, bool isOn = true)
        {
            var pipe = PipeOfCodex((_, _) => { count++; return Task.FromResult(new HookAnswer(HookDecision.Allow)); }, isCodex, isOn);
            pipe.Arrived += (r, why) => { Assert.Equal(Provider.ChatGpt, r.App); lock (said) said.Add(why); };
            return pipe;
        }
        // It was turned off, and the session goes on calling. Nobody needs to know.
        using (Its(isOn: false)) { await Ready(); Assert.Equal("", await CallOfCodex("one")); }
        Assert.Empty(said);
        using (Its(isCodex: false)) { await Ready(); Assert.Equal("", await CallOfCodex("one")); }
        Assert.Contains("didn’t come from", Assert.Single(said));
        using (Its())
        {
            await Ready();
            Assert.Equal("", await CallOfCodex("made up"));
            Assert.Equal(0, count);
            Assert.Equal(Allowed, await CallOfCodex("one"));
            // Another reason, other letters in the id, or a helper that is the session itself make no other request of it.
            foreach (var again in new[] { CallOfCodex("one", "Please"), CallOfCodex("one", helperId: Session1), CallOfCodex("one", helperId: Session1.ToUpperInvariant()) }) Assert.Equal("", await again);
            Assert.Equal((1, 5), (count, said.Count));
            Assert.All(said.Skip(2), why => Assert.Contains("same again", why));
            Record("auto_review", commands: ["one", "two"]);
            Assert.Equal("", await CallOfCodex("two"));
            Assert.Contains("reviewer", said[^1]);
            Assert.Equal(1, count);
        }
    }

    [Fact]
    public async Task A_reviewer_that_is_turned_on_meanwhile_is_not_skipped()
    {
        Record(commands: ["one"]);
        Asked? asked = null;
        using var pipe = PipeOfCodex((a, _) => { asked = a; Record("auto_review", commands: ["one"]); return Task.FromResult(new HookAnswer(HookDecision.Allow)); });
        var said = new List<string>();
        pipe.Arrived += (_, why) => said.Add(why);
        await Ready();
        Assert.Equal("", await CallOfCodex("one"));
        // The settings would say that it wasn't shown.
        Assert.Empty(said);
        Assert.Contains("reviewer", await asked!.Outcome.WaitAsync(Wait));
    }

    [Fact]
    public async Task An_answer_that_Codex_no_longer_waits_for_is_told_as_unused()
    {
        Record(commands: ["one"]);
        var arrived = new TaskCompletionSource<Asked>();
        using var pipe = PipeOfCodex(async (a, stop) =>
        {
            arrived.SetResult(a);
            try { await Task.Delay(Timeout.Infinite, stop); } catch (OperationCanceledException) { }
            return new(HookDecision.Allow);
        });
        await Ready();
        // Long enough for the question to arrive on a slow PC.
        Assert.Equal("", await CallOfCodex("one", patience: TimeSpan.FromSeconds(5)));
        Assert.Contains("already gone on", await (await arrived.Task.WaitAsync(Wait)).Outcome.WaitAsync(Wait));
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
        Assert.Contains("allow", await Long('x', HookCall.Longest / 2));
        // These take three and six times as much between the two.
        Assert.Contains("allow", await Long('é', HookCall.Longest / 2 - 1000));
        Assert.Contains("allow", await Long('\'', HookCall.Longest - 1000));

        // The app gives each only 2 seconds to arrive, which a slow PC can miss.
        async Task<string> Long(char of, int count)
        {
            var said = "";
            for (var tries = 0; said.Length == 0 && tries < 5; tries++) said = await Call(Asked(input: $"{{\"command\":\"{new string(of, count)}\"}}"));
            return said;
        }
    }
}
