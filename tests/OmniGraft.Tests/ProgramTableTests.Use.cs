using System.Diagnostics;
using System.IO.Pipes;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// What real starters do to those they started, and who uses a program without a port of its own. Only programs that these tests start are ended.
public sealed partial class ProgramTableTests
{
    private static ConsoleHelper Helper() => new(Path.Combine(AppContext.BaseDirectory, "omnigraft.exe"));
    private const uint NoWindow = 0x08000000; // CREATE_NO_WINDOW

    private static string? OnPath(string file) => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Where(f => f.Length > 0).Select(f => Path.Combine(f, file)).FirstOrDefault(File.Exists);

    private static async Task<T> Until<T>(Func<T?> what) where T : class
    {
        for (var i = 0; i < 200; i++) { if (what() is { } found) return found; await Task.Delay(100); }
        throw new TimeoutException("It never came.");
    }

    private sealed class WithNodeAttribute : FactAttribute
    {
        public WithNodeAttribute() { if (OnPath("node.exe") is null) Skip = "Needs Node, which GitHub's PCs have."; }
    }

    [WithNode]
    public async Task What_a_starter_in_Node_started_ends_with_it_so_it_cannot_be_stopped()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-job").FullName;
        File.WriteAllText(Path.Combine(folder, "wait.vbs"), "WScript.Sleep 120000");
        // As the command of Electron starts its app: a program made for windows, whose starter waits.
        File.WriteAllText(Path.Combine(folder, "start.js"), "require('child_process').spawn('wscript', ['//B', __dirname + '\\\\wait.vbs'], { stdio: 'ignore' }); setInterval(() => {}, 1000)");
        using var consoles = Helper();
        var its = new ProgramTable(consoles);
        using var session = Native.Start($"cmd /d /c \"\"{OnPath("node.exe")}\" \"{Path.Combine(folder, "start.js")}\"\"", NoWindow, 0);
        ProgramNow? node = null, app = null;
        try
        {
            node = await Until(() => its.All().FirstOrDefault(p => p.Parent == session.Id && p.Name == "node"));
            app = await Until(() => its.All().FirstOrDefault(p => p.Parent == node.Id.Number && p.Name.Equals("wscript", StringComparison.OrdinalIgnoreCase)));
            Assert.Equal((true, false), (its.About(node.Id)!.IsConsole, its.About(app.Id)!.IsConsole));
            var watch = new LeftWatch(its, () => DateTimeOffset.UtcNow);
            watch.Note([new(Account.Default(Provider.Claude), "one", AgentState.Working, null) { Process = session.Id, Started = session.StartTime, Folder = folder }]);
            session.Kill();
            session.WaitForExit();
            watch.Note([]);
            var left = Assert.Single(watch.Look([]));
            Assert.Contains("made to have windows", left.WhyNot);
            Assert.Equal(LeftEnd.Refused, watch.Stop(left with { WhyNot = "" }, []).End);
            Assert.Contains(its.All(), p => p.Id == app.Id);
            // This is why: only the starter is ended here, and Windows ends the other one with it.
            using (var held = its.Hold(node.Id)) held!.End();
            Assert.True(SpinWait.SpinUntil(() => its.All().All(p => p.Id != app.Id), 5000));
        }
        finally
        {
            if (!session.HasExited) session.Kill();
            foreach (var one in new[] { node, app }) if (one is not null) using (var held = its.Hold(one.Id)) { held?.End(); held?.HasEnded(TimeSpan.FromSeconds(5)); }
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task A_client_at_a_pipe_and_a_port_of_Windows_are_seen()
    {
        using var consoles = Helper();
        var its = new ProgramTable(consoles);
        var name = $"omnigraft-test-{Guid.NewGuid():N}";
        using var server = Native.Start($"powershell -NoProfile -Command \"$p = New-Object IO.Pipes.NamedPipeServerStream('{name}'); $p.WaitForConnection(); Start-Sleep 120\"", NoWindow, 0);
        using var web = Native.Start("powershell -NoProfile -Command \"$l = New-Object Net.HttpListener; $l.Prefixes.Add('http://localhost:58317/'); $l.Start(); Start-Sleep 120\"", NoWindow, 0);
        using var idle = Native.Start("ping -n 120 127.0.0.1", NoWindow, 0);
        try
        {
            // Of a program that is only just starting, Windows may not say it yet.
            Assert.True(SpinWait.SpinUntil(() => its.PipeEnds(IdOf(idle)) is { Count: 0 }, 30_000));
            Assert.True(SpinWait.SpinUntil(() => !its.MayListenThroughWindows(IdOf(idle)), 30_000));
            using (var client = new NamedPipeClientStream(name))
            {
                await client.ConnectAsync(30_000);
                Assert.True(SpinWait.SpinUntil(() => its.PipeEnds(IdOf(server))?.Contains(Environment.ProcessId) == true, 30_000));
            }
            Assert.True(SpinWait.SpinUntil(() => its.PipeEnds(IdOf(server)) is { Count: 0 }, 30_000));
            Assert.True(SpinWait.SpinUntil(() => its.MayListenThroughWindows(IdOf(web)), 30_000));
            // Windows holds it, so the program shows no port of its own.
            Assert.False(its.Net()!.Ports.ContainsKey(web.Id));
            Assert.Null(new ProgramTable(new ConsoleHelper(Path.Combine(AppContext.BaseDirectory, "none.exe"))).PipeEnds(IdOf(idle)));
        }
        finally { foreach (var one in new[] { server, web, idle }) if (!one.HasExited) one.Kill(); }
    }

    [Fact]
    public void An_answer_about_pipes_is_read_carefully()
    {
        Assert.Equal([12, 0], ConsoleHelper.EndsIn("pipes 12 0")!);
        Assert.Equal([], ConsoleHelper.EndsIn("pipes ")!);
        Assert.Null(ConsoleHelper.EndsIn("-"));
        Assert.Null(ConsoleHelper.EndsIn("pipes x"));
    }

    [Fact]
    public void A_file_says_whether_it_is_made_for_a_console()
    {
        string Of(string name) => Path.Combine(Environment.SystemDirectory, name);
        Assert.Equal((true, false, false, false), (ProgramTable.IsForConsole(Of("ping.exe")), ProgramTable.IsForConsole(Of("wscript.exe")), ProgramTable.IsForConsole(Of("drivers\\etc\\hosts")), ProgramTable.IsForConsole(Of("none.exe"))));
    }

    [Theory]
    [InlineData("codex", "codex", true), InlineData("codex", "codex app-server", false), InlineData("codex", @"codex -C D:\other", false), InlineData("kimi", null, false)]
    [InlineData("node", @"node C:\n\main.mjs", true), InlineData("node", @"node C:\n\main.mjs --cwd x", false), InlineData("language_server_windows_x64", "language_server_windows_x64", false)]
    public void Only_a_command_alone_works_where_it_runs(string name, string? line, bool does) => Assert.Equal(does, ProgramTable.WorksWhereItRuns(name, line is null ? null : CommandLine.Parse(line)));

    [Theory]
    [InlineData("ChatGPT", null, true, "ChatGPT"), InlineData("Antigravity", "Antigravity", true, "Antigravity"), InlineData("claude", "claude", true, "Claude"), InlineData("language_server_windows_x64", null, false, "Antigravity")]
    [InlineData("codex", "codex app-server", false, "Codex"), InlineData("codex", "codex -c a=b app-server --listen x", false, "Codex"), InlineData("node", @"node C:\n\@openai\codex\bin\codex.js app-server", false, "Codex")]
    // Somebody works with these, or it can't be told.
    [InlineData("claude", "claude --resume x", false, ""), InlineData("codex", "codex resume x", false, ""), InlineData("codex", "codex exec app-server", false, ""), InlineData("codex", null, false, ""), InlineData("node", @"node C:\shop\app.js app-server", false, "")]
    [InlineData("kimi", "kimi", false, ""), InlineData("agent-host", "agent-host", false, ""), InlineData("antigravity", "antigravity", false, "")]
    public void An_open_app_is_told_from_a_command_somebody_works_with(string name, string? line, bool isForWindows, string app) => Assert.Equal(app, ProgramTable.OpenApp(name, line is null ? null : CommandLine.Parse(line), isForWindows));

    [Fact]
    public void A_file_says_whether_it_is_made_for_windows()
    {
        var (console, windows) = (Path.Combine(Environment.SystemDirectory, "cmd.exe"), Path.Combine(Environment.SystemDirectory, "notepad.exe"));
        Assert.Equal((true, false, false, true), (ProgramTable.IsForConsole(console), ProgramTable.IsForWindows(console), ProgramTable.IsForConsole(windows), ProgramTable.IsForWindows(windows)));
        Assert.False(ProgramTable.IsForWindows(Path.Combine(Path.GetTempPath(), "not there.exe")));
    }
}
