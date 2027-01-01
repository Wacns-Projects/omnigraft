using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class HookCallTests
{
    [Fact]
    public async Task The_command_ends_well_whatever_it_is_given()
    {
        var command = Path.Combine(AppContext.BaseDirectory, "omnigraft.dll");
        foreach (var arguments in new[] { "hook", "hook claude", "hook claude x y", "hook claude 0123456789abcdef 0123456789ABCDEF", "hook codex", "hook codex 0123456789abcdef 0123456789ABCDEF", "hook hold", "hook hold claude 0123456789abcdef 0123456789ABCDEF" })
        {
            using var its = Process.Start(new ProcessStartInfo("dotnet", $"\"{command}\" {arguments}") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true })!;
            try { its.StandardInput.Write("{\"hook_event_name\":\"PermissionRequest\",\"session_id\":\"s\",\"tool_name\":\"Bash\",\"tool_input\":{}}"); its.StandardInput.Close(); } catch (IOException) { }
            var said = await its.StandardOutput.ReadToEndAsync() + await its.StandardError.ReadToEndAsync();
            await its.WaitForExitAsync();
            Assert.Equal((0, ""), (its.ExitCode, said));
        }
    }

    private const string Session = "01a00000-0000-7000-8000-000000000001", Helper = "01a00000-0000-7000-8000-000000000002", HomeId = "0123456789abcdef";

    private static string Asked(string tool = "Bash", string input = """{"command":"echo h\u00e9","description":"May I?"}""", string more = "", string mode = "default") => $$"""
        {"session_id":"{{Session}}","turn_id":"t1","transcript_path":"C:\\x\\r.jsonl","cwd":"C:\\work","hook_event_name":"PermissionRequest","model":"m","permission_mode":"{{mode}}","tool_name":"{{tool}}","tool_input":{{input}}{{more}}}
        """;

    private static HookRequest? Request(string asked)
    {
        using var read = JsonDocument.Parse(asked);
        return HookCall.RequestOfCodex(read.RootElement, HomeId) is { } request ? HookCall.ReadRequest(HookCall.Write(request)) : null;
    }

    [Fact]
    public void What_Codex_asks_reaches_the_app()
    {
        var request = Request(Asked(more: $",\"agent_id\":\"{Helper}\",\"agent_type\":\"default\""))!;
        Assert.Equal((Provider.ChatGpt, HomeId, Session, "t1", Helper, "default", @"C:\x\r.jsonl", @"C:\work"), (request.App, request.Home, request.Session, request.Turn, request.HelperId, request.Helper, request.Record, request.Folder));
        Assert.Equal(("Bash", "echo hé"), (request.Tool, request.Input.GetProperty("command").GetString()));
        Assert.Equal("", Request(Asked("apply_patch", """{"command":"*** Begin Patch"}"""))!.HelperId);
        Assert.NotNull(Request(Asked(input: """{"command":"x","description":null}""")));
        Assert.NotNull(Request(Asked(input: """{"command":"x"}""")));
    }

    [Theory]
    [InlineData("Agent", false, true)]
    [InlineData("Task", false, true)]
    [InlineData("Bash", false, false)]
    [InlineData("spawn_agent", true, true)]
    [InlineData("Agent", true, false)]
    public void A_helper_agent_is_held_back_only_by_a_no(string tool, bool isCodex, bool isOne)
    {
        using var asked = System.Text.Json.JsonDocument.Parse($$"""{"hook_event_name":"PreToolUse","session_id":"s-1","cwd":"C:\\x","permission_mode":"bypassPermissions","tool_name":"{{tool}}","tool_input":{"prompt":"Look"},"more":1}""");
        var request = HookCall.RequestToStart(asked.RootElement, "0123456789abcdef", isCodex);
        Assert.Equal(isOne, request is not null);
        if (request is null) return;
        var sent = HookCall.Write(request);
        var got = HookCall.ReadRequest(sent)!;
        Assert.Equal((true, isCodex ? Provider.ChatGpt : Provider.Claude, tool, "s-1", "Look"), (got.Holds, got.App, got.Tool, got.Session, got.Input.GetProperty("prompt").GetString()));
        Assert.Null(HookCall.ReadRequest(System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(sent).Replace(tool, "Bash"))));
        // A yes would skip what they ask by themselves.
        Assert.Null(HookCall.Decision(request, new(HookDecision.Allow)));
        Assert.Null(HookCall.Decision(request, HookAnswer.None));
        Assert.Equal("""{"hookSpecificOutput":{"hookEventName":"PreToolUse","permissionDecision":"deny","permissionDecisionReason":"Later"}}""", System.Text.Encoding.UTF8.GetString(HookCall.Decision(request, new(HookDecision.Deny, "Later"))!));
    }

    [Fact]
    public void What_is_not_known_is_left_to_Codex()
    {
        foreach (var asked in new[]
        {
            Asked("write_stdin"), Asked("request_permissions"), Asked("mcp__files__read"), Asked(more: ",\"network\":true"), Asked(mode: "bypassPermissions"), Asked(mode: "plan"), Asked().Replace("\"permission_mode\":\"default\",", ""), Asked(more: ",\"agent_id\":5"),
            Asked(input: """{"command":"x","sandbox":"none"}"""), Asked(input: """{"command":["x"]}"""), Asked(input: """{"command":""}"""), Asked(input: "\"x\""), Asked(input: """{"command":"x","description":5}"""),
            Asked(input: """{"command":"x","description":"network-access example.com"}"""), Asked("apply_patch", """{"command":"x","description":"y"}"""),
            Asked().Replace("turn_id", "turn"), Asked().Replace("\"t1\"", "null"), Asked().Replace(Session, "../x"), Asked().Replace("PermissionRequest", "PreToolUse"), "[]",
        })
            Assert.True(Request(asked) is null, asked);
    }

    [Fact]
    public void Another_version_hands_back()
    {
        using var claude = JsonDocument.Parse("""{"hook_event_name":"PermissionRequest","session_id":"s","tool_name":"Bash","tool_input":{}}""");
        var (ofClaude, ofCodex) = (HookCall.Write(HookCall.Request(claude.RootElement, HomeId)!), HookCall.Write(HookCall.RequestOfCodex(JsonDocument.Parse(Asked()).RootElement, HomeId)!));
        // An app from before knows only the first, and those of Claude Code are as they were.
        Assert.StartsWith("{\"v\":1,", Encoding.UTF8.GetString(ofClaude));
        Assert.DoesNotContain("record", Encoding.UTF8.GetString(ofClaude));
        Assert.StartsWith("{\"v\":2,", Encoding.UTF8.GetString(ofCodex));
        Assert.Equal(Provider.Claude, HookCall.ReadRequest(ofClaude)!.App);
        Assert.Null(HookCall.ReadRequest(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(ofCodex).Replace("\"v\":2", "\"v\":3"))));
        Assert.Null(HookCall.ReadRequest(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(ofCodex).Replace("\"turn\":\"t1\"", "\"turn\":\"\""))));
    }

    [Theory]
    [InlineData(HookDecision.Allow, """{"hookSpecificOutput":{"hookEventName":"PermissionRequest","decision":{"behavior":"allow"}}}""")]
    [InlineData(HookDecision.Deny, """{"hookSpecificOutput":{"hookEventName":"PermissionRequest","decision":{"behavior":"deny","message":"The user denied this in OmniGraft."}}}""")]
    [InlineData(HookDecision.None, "")]
    public async Task Codex_gets_the_answer_of_the_app(HookDecision decision, string said)
    {
        var instance = Guid.NewGuid().ToString("N")[..16];
        using var pipe = new NamedPipeServerStream(HookCall.PipeName(instance), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var output = new MemoryStream();
        var call = HookCall.RunAsync(["codex", instance, HomeId], new MemoryStream(Encoding.UTF8.GetBytes(Asked())), output, Environment.ProcessPath!, TimeSpan.FromMinutes(1));
        await pipe.WaitForConnectionAsync();
        Assert.Equal(Session, HookCall.ReadRequest((await HookCall.ReceiveAsync(pipe, default))!)!.Session);
        // It comes from this program, which no Codex started.
        Assert.Null(HookCall.CodexOf(pipe, Environment.ProcessPath!, Path.GetTempPath(), Session));
        await HookCall.SendAsync(pipe, HookCall.Write(new HookAnswer(decision)), default);
        await call.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.Equal(said, Encoding.UTF8.GetString(output.ToArray()));
    }

    [Fact]
    public async Task Codex_is_found_through_the_shell()
    {
        var folder = Directory.CreateTempSubdirectory("og-above-").FullName;
        var codex = Path.Combine(folder, "codex.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), codex);
        using var its = Process.Start(new ProcessStartInfo(codex, "/d /c cmd /d /c cmd /d /c cmd /d /c cmd /d /k") { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        try
        {
            // The last of them says something when all have begun.
            await its.StandardInput.WriteLineAsync("echo ready");
            while (await its.StandardOutput.ReadLineAsync() is { } line && !line.StartsWith("ready")) { }
            var chain = new List<int> { its.Id };
            foreach (var _ in Enumerable.Range(0, 4))
                chain.Add(Process.GetProcessesByName("cmd").Select(p => p.Id).Single(p => HookCall.ParentOf(p)?.Process == chain[^1]));
            Assert.Equal(its.Id, HookCall.Above(chain[1], "codex")?.Process);
            Assert.Equal((its.Id, its.StartTime), HookCall.Above(chain[3], "codex") is var (process, started) ? (process, started.LocalDateTime) : default);
            // The nearest one counts, and none further up than three.
            Assert.Equal(chain[2], HookCall.Above(chain[3], "cmd")?.Process);
            Assert.Null(HookCall.Above(chain[4], "codex"));

            // It must be the one that runs the session, which nobody does, and then this program.
            var held = AgentWatch.LockOf(folder, Session);
            Directory.CreateDirectory(Path.GetDirectoryName(held)!);
            Assert.Null(HookCall.CodexOf(chain[3], folder, Session));
            using (File.Create(held))
            {
                Assert.Equal(Environment.ProcessId, FileHolder.Of(held));
                Assert.Null(HookCall.CodexOf(chain[3], folder, Session));
            }
        }
        finally
        {
            its.Kill(entireProcessTree: true);
            await its.WaitForExitAsync();
            // Windows can hold a program for a moment after it has ended.
            for (var waited = Stopwatch.StartNew(); ; await Task.Delay(100))
                try { Files.DeleteTree(folder); break; }
                catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && waited.Elapsed < TimeSpan.FromSeconds(30)) { }
        }
    }
}
