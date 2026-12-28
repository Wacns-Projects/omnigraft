using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// With this test's own program, and harmless ones that it starts itself.
public sealed partial class ProgramTableTests
{
    private readonly ProgramTable table = new();

    private static Process Start(string program, params string[] words)
    {
        var start = new ProcessStartInfo(program) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardInput = true };
        foreach (var word in words) start.ArgumentList.Add(word);
        return Process.Start(start)!;
    }
    private static ProgramId IdOf(Process process) => new(process.Id, new(process.StartTime));

    [Fact]
    public void Windows_says_who_started_a_program_and_when()
    {
        using var ping = Start("ping", "-n", "60", "127.0.0.1");
        try
        {
            var its = table.All().Single(p => p.Id.Number == ping.Id);
            // To the last digit, as it is compared with what a session's file says.
            Assert.Equal((IdOf(ping), Environment.ProcessId, "ping"), (its.Id, its.Parent, its.Name.ToLowerInvariant()));
            Assert.InRange(its.Memory, 1, 1 << 30);
            var about = table.About(its.Id)!;
            Assert.Equal(("ping.exe", "", ""), (Path.GetFileName(about.File).ToLowerInvariant(), about.Script, about.WhyNot));
            Assert.Equal(Path.TrimEndingDirectorySeparator(Environment.CurrentDirectory), about.Folder, ignoreCase: true);
            Assert.Null(table.About(its.Id with { Started = its.Id.Started.AddTicks(1) }));
            Assert.Null(table.Hold(its.Id with { Started = its.Id.Started.AddTicks(1) }));
            Assert.DoesNotContain(ping.Id, table.WithWindow());
        }
        finally { ping.Kill(); }
    }

    [Fact]
    public void The_file_of_a_program_is_told_but_not_of_one_that_OmniGraft_reads_with()
    {
        var start = new ProcessStartInfo("ping") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, ArgumentList = { "-n", "60", "127.0.0.1" } };
        start.Environment[RunningCommands.Mark] = "1";
        using Process ping = Start("ping", "-n", "60", "127.0.0.1"), reader = Process.Start(start)!;
        try
        {
            Assert.EndsWith(@"\ping.exe", table.FileOf(IdOf(ping)), StringComparison.OrdinalIgnoreCase);
            Assert.Null(table.FileOf(IdOf(reader)));
        }
        finally { ping.Kill(); reader.Kill(); }
        ping.WaitForExit();
        Assert.Null(new ProgramTable().FileOf(IdOf(ping)));
    }

    [Fact]
    public void The_folder_is_the_one_a_program_works_in_now()
    {
        using var shell = Start("cmd", "/d", "/q");
        try
        {
            Assert.Equal(Path.TrimEndingDirectorySeparator(Environment.CurrentDirectory), table.About(IdOf(shell))!.Folder, ignoreCase: true);
            shell.StandardInput.WriteLine($"cd /d \"{Environment.SystemDirectory}\"");
            Assert.True(SpinWait.SpinUntil(() => table.About(IdOf(shell))!.Folder.Equals(Environment.SystemDirectory, StringComparison.OrdinalIgnoreCase), 10_000));
        }
        finally { shell.Kill(); }
    }

    [Fact]
    public void A_port_is_told_for_old_and_new_addresses()
    {
        using TcpListener old = new(IPAddress.Loopback, 0), newer = new(IPAddress.IPv6Loopback, 0);
        old.Start();
        newer.Start();
        var ports = table.Net()!.Ports[Environment.ProcessId];
        Assert.Contains(((IPEndPoint)old.LocalEndpoint).Port, ports);
        Assert.Contains(((IPEndPoint)newer.LocalEndpoint).Port, ports);
    }

    [Fact]
    public void A_program_of_Windows_itself_may_not_be_ended()
    {
        var lsass = table.All().First(p => p.Name.Equals("lsass", StringComparison.OrdinalIgnoreCase));
        Assert.NotEqual("", table.About(lsass.Id)?.WhyNot ?? "ended");
    }

    [Fact]
    public async Task A_real_one_is_found_and_ended_with_what_it_started()
    {
        // The first shell stands for the session, which ends and leaves the second with its ping.
        using var session = Native.Start("cmd /d /c \"cmd /d /c ping -n 120 127.0.0.1 & rem token-abc\"", NoWindow, 0);
        using var other = Start("ping", "-n", "120", "127.0.0.1");
        ProgramNow? Below(ProgramNow? parent, string name) => parent is null ? null : table.All().FirstOrDefault(p => p.Parent == parent.Id.Number && p.Id.Started >= parent.Id.Started && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        ProgramNow? shell = null, ping = null;
        try
        {
            for (var i = 0; i < 100 && ping is null; i++)
            {
                await Task.Delay(100);
                shell = Below(table.All().FirstOrDefault(p => p.Id == IdOf(session)), "cmd");
                ping = Below(shell, "ping");
            }
            Assert.NotNull(ping);
            var agent = new Agent(Account.Default(Provider.Claude), "one", AgentState.Working, null) { Process = session.Id, Started = session.StartTime, Folder = @"C:\work" };
            using var consoles = new ConsoleHelper(Path.Combine(AppContext.BaseDirectory, "omnigraft.exe"));
            var watch = new LeftWatch(new ProgramTable(consoles), () => DateTimeOffset.UtcNow);
            watch.Note([agent]);
            Assert.Empty(watch.Look([]));
            session.Kill();
            session.WaitForExit();
            watch.Note([]);
            // It is refused while any other program on the PC has no starter, as one of another test can for a moment. So only the look that found none counts.
            IReadOnlyList<LeftProgram> looked = [];
            SpinWait.SpinUntil(() => (looked = watch.Look([])) is [{ WhyNot: "" }], 10_000);
            var left = Assert.Single(looked);
            Assert.Equal((shell!.Id, "", 2), (left.Id, left.WhyNot, left.Parts.Count));
            Assert.DoesNotContain("token", left.ToString() + left.Called);
            // It looks again itself.
            LeftResult? result = null;
            SpinWait.SpinUntil(() => (result = watch.Stop(left, [])).End != LeftEnd.Refused, 10_000);
            Assert.Equal(new LeftResult(LeftEnd.Stopped), result);
            Assert.DoesNotContain(table.All(), p => p.Id == shell.Id || p.Id == ping!.Id);
            Assert.False(other.HasExited);
        }
        finally
        {
            if (!session.HasExited) session.Kill(entireProcessTree: true);
            other.Kill();
            foreach (var its in new[] { shell, ping }) if (its is not null) using (var held = table.Hold(its.Id)) held?.End();
        }
    }

    [Theory]
    [InlineData("node", @"node C:\app\node_modules\vite\bin\vite.js --token geheim", "vite.js")]
    [InlineData("node", "node -r dotenv/config server.js geheim.js", "server.js")]
    [InlineData("node", "node -e geheim.js", "")]
    [InlineData("node", "node --key=geheim.js", "")]
    [InlineData("node", "node https://user:geheim@example.com/a.js", "")]
    [InlineData("node", "node KEY=geheim.js", "")]
    [InlineData("python", "python -m http.server 8000", "")]
    [InlineData("python", "python geheim run.py", "")]
    [InlineData("java", "java -jar app.jar", "app.jar")]
    [InlineData("cmd", "cmd /d /s /c \"geheim.cmd --password geheim\"", "")]
    [InlineData("powershell", "powershell -NoProfile -File C:\\x\\watch.ps1 -Key geheim", "watch.ps1")]
    [InlineData("powershell", "powershell -Command geheim.ps1", "")]
    [InlineData("bash", "bash -lc geheim.sh", "")]
    [InlineData("tool", "tool geheim.js", "")]
    public void Of_what_a_program_was_started_with_only_the_script_is_named(string name, string line, string script) =>
        Assert.Equal(script, ProgramTable.ScriptOf(name, CommandLine.Parse(line)));

    [Theory]
    [InlineData("cmd", "cmd", true), InlineData("cmd", "cmd /k npm run dev", true), InlineData("cmd", "cmd /d /s /c \"npm run dev\"", false), InlineData("cmd", "cmd /c x /k", false)]
    [InlineData("pwsh", "pwsh -NoLogo", true), InlineData("pwsh", "pwsh -NoExit -Command x", true), InlineData("pwsh", "pwsh -NoProfile -Command x", false), InlineData("powershell", "powershell -File a.ps1", false)]
    [InlineData("bash", "bash --login -i", true), InlineData("bash", "bash -lc x", false), InlineData("bash", "bash run.sh", false)]
    [InlineData("node", "node", true), InlineData("node", "node server.js", false), InlineData("python", "python -i", true), InlineData("tool", "tool", false)]
    public void A_shell_that_waits_for_words_is_known(string name, string line, bool isTyped) => Assert.Equal(isTyped, ProgramTable.IsTyped(name, CommandLine.Parse(line)));

    [Fact]
    public void One_whose_words_cannot_be_read_counts_as_a_shell_in_use() => Assert.True(ProgramTable.IsTyped("cmd", null));
}
