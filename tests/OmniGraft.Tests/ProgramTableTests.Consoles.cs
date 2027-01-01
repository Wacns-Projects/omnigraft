using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// Who is connected, which agents run and what is shown, with real programs that these tests start themselves.
public sealed partial class ProgramTableTests
{
    [Theory, InlineData("127.0.0.1"), InlineData("::1")]
    public void Both_ends_of_a_connection_are_told(string address)
    {
        using var server = new TcpListener(IPAddress.Parse(address), 0);
        server.Start();
        var port = ((IPEndPoint)server.LocalEndpoint).Port;
        Assert.DoesNotContain(table.Net()!.Links, l => l.Port == port || l.OtherPort == port);
        using var client = new TcpClient(IPAddress.Parse(address).AddressFamily);
        client.Connect(IPAddress.Parse(address), port);
        using var accepted = server.AcceptTcpClient();
        var from = ((IPEndPoint)client.Client.LocalEndPoint!).Port;
        var net = table.Net()!;
        Assert.Contains(port, net.Ports[Environment.ProcessId]);
        var here = IPAddress.Parse(address);
        Assert.Equal(new(Environment.ProcessId, here, port, here, from), Assert.Single(net.Links, l => l.Port == port));
        Assert.Equal(new(Environment.ProcessId, here, from, here, port), Assert.Single(net.Links, l => l.OtherPort == port));
        // The client is gone, and the server hasn't closed its end yet.
        client.Close();
        Assert.True(SpinWait.SpinUntil(() => table.Net()!.Links.Where(l => l.Port == port).All(l => !l.IsOpen), 5000));
    }

    [Fact]
    public void A_command_of_an_agent_tells_its_home_and_folder_and_ours_is_none()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-agent").FullName;
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "MoonshotAI.KimiCodeCLI_made.up")).FullName, "kimi.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), file);
        try
        {
            AgentCommand? Of(string words, params (string Name, string? Value)[] variables)
            {
                var start = new ProcessStartInfo(file, words) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, WorkingDirectory = folder };
                foreach (var (name, value) in variables) start.Environment[name] = value;
                using var its = Process.Start(start)!;
                try
                {
                    its.StandardOutput.Read();
                    return table.CommandOf(table.All().Single(p => p.Id == IdOf(its)));
                }
                finally { its.Kill(); its.WaitForExit(); }
            }
            Assert.Equal(new(Provider.Kimi, @"C:\made\up", folder), Of("", ("KIMI_CODE_HOME", @"C:\made\up")));
            // What stands behind it could lead it to another folder.
            Assert.Equal(new(Provider.Kimi, @"C:\made\up", ""), Of("/d /k", ("KIMI_CODE_HOME", @"C:\made\up")));
            Assert.Equal(new(Provider.Kimi, @"C:\person\.kimi-code", folder), Of("", ("KIMI_CODE_HOME", null), ("USERPROFILE", @"C:\person")));
            Assert.Null(Of("", (RunningCommands.Mark, "1")));
            Assert.Null(table.CommandOf(table.All().Single(p => p.Id.Number == Environment.ProcessId)));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData(Provider.Claude, "CLAUDE_CONFIG_DIR=C:\\x|USERPROFILE=C:\\p", @"C:\x")]
    [InlineData(Provider.ChatGpt, "userprofile=C:\\p", @"C:\p\.codex")]
    [InlineData(Provider.Antigravity, "HOME=C:\\y|USERPROFILE=C:\\p", @"C:\p\.gemini")]
    [InlineData(Provider.Grok, "PATH=C:\\y", "")]
    [InlineData(Provider.Claude, "CLAUDE_CONFIG_DIR=x|USERPROFILE=C:\\p", "")]
    public void The_home_of_a_command_is_what_its_variables_say(Provider app, string variables, string home) => Assert.Equal(home, ProgramTable.HomeOf(app, variables.Split('|')));

    [Theory]
    [InlineData(@"node C:\n\node_modules\@anthropic-ai\claude-code\cli.js", Provider.Claude), InlineData(@"node C:/n/node_modules/@openai/codex/bin/codex.js", Provider.ChatGpt)]
    [InlineData(@"bun --smol C:\n\@moonshot-ai\kimi-code\dist\main.mjs", Provider.Kimi), InlineData(@"node C:\shop\server.js", null)]
    public void An_agent_in_Node_is_known_by_its_package(string line, Provider? app) => Assert.Equal(app, ProgramTable.InNode(CommandLine.Parse(line)));

    [Fact]
    public void Only_a_program_that_no_window_and_no_tab_shows_is_unseen()
    {
        using var consoles = new ConsoleHelper(Path.Combine(AppContext.BaseDirectory, "omnigraft.exe")) { Patience = TimeSpan.FromSeconds(20) };
        var its = new ProgramTable(consoles);
        const string line = "ping -n 60 127.0.0.1";
        using var hidden = Start("ping", "-n", "60", "127.0.0.1");
        // It has a window that isn't shown now, but could be.
        using var window = Process.Start(new ProcessStartInfo("ping", "-n 60 127.0.0.1") { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden })!;
        using var detached = Native.Start(line, 0x8, 0); // DETACHED_PROCESS
        using var tab = new Tab(line);
        try
        {
            Thread.Sleep(500);
            Assert.All(new[] { hidden, window, detached, tab.Program }, p => Assert.False(p.HasExited));
            Assert.Equal((true, false, true, false), (its.IsUnseen(IdOf(hidden)), its.IsUnseen(IdOf(window)), its.IsUnseen(IdOf(detached)), its.IsUnseen(IdOf(tab.Program))));
            Assert.Equal((ConsoleState.WithoutWindow, ConsoleState.None), (consoles.StateOf(hidden.Id), consoles.StateOf(detached.Id)));
            // Nobody can be asked, which is no proof.
            Assert.Null(new ProgramTable(new ConsoleHelper(Path.Combine(AppContext.BaseDirectory, "none.exe"))).IsUnseen(IdOf(hidden)));
            using (consoles.Rest()) Assert.Null(its.IsUnseen(IdOf(detached)));
        }
        finally { foreach (var program in new[] { hidden, window, detached, tab.Program }) program.Kill(); }
    }

    /// Runs a program as the tab of a terminal does.
    private sealed class Tab : IDisposable
    {
        private readonly nint console;
        public Process Program { get; }
        public Tab(string line)
        {
            Assert.True(Native.CreatePipe(out var input, out _, 0, 0));
            Assert.True(Native.CreatePipe(out _, out var output, 0, 0));
            Assert.Equal(0, Native.CreatePseudoConsole(80 | 25 << 16, input, output, 0, out console));
            Program = Native.Start(line, 0, console);
        }
        public void Dispose() { Program.Dispose(); Native.ClosePseudoConsole(console); }
    }

    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct StartInfo { public int Size; public nint A, Desktop, Title; public int X, Y, Width, Height, XCount, YCount, Fill, Flags; public short Show, B; public nint C, Input, Output, Error, Attributes; }
        private struct Started { public nint Process, Thread; public int Id, ThreadId; }

        /// <param name="console">That of a tab, or 0.</param>
        public static Process Start(string line, uint flags, nint console)
        {
            // With these flags and no handles, nothing of the test's own is handed on.
            var info = new StartInfo { Size = Marshal.SizeOf<StartInfo>(), Flags = 0x100 };
            nint room = 0;
            InitializeProcThreadAttributeList(0, 1, 0, ref room);
            var list = Marshal.AllocHGlobal(room);
            try
            {
                Assert.True(InitializeProcThreadAttributeList(list, console == 0 ? 0 : 1, 0, ref room));
                if (console != 0) Assert.True(UpdateProcThreadAttribute(list, 0, 0x20016, console, nint.Size, 0, 0)); // PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE
                info.Attributes = list;
                Assert.True(CreateProcess(null, new StringBuilder(line), 0, 0, false, flags | 0x80000, 0, null, ref info, out var its)); // EXTENDED_STARTUPINFO_PRESENT
                var found = Process.GetProcessById(its.Id);
                _ = found.SafeHandle;
                CloseHandle(its.Process);
                CloseHandle(its.Thread);
                return found;
            }
            finally { Marshal.FreeHGlobal(list); }
        }

        [DllImport("kernel32.dll")] public static extern bool CreatePipe(out nint read, out nint write, nint attributes, int size);
        [DllImport("kernel32.dll")] public static extern int CreatePseudoConsole(int size, nint input, nint output, uint flags, out nint console);
        [DllImport("kernel32.dll")] public static extern void ClosePseudoConsole(nint console);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
        [DllImport("kernel32.dll")] private static extern bool InitializeProcThreadAttributeList(nint list, int count, int flags, ref nint size);
        [DllImport("kernel32.dll")] private static extern bool UpdateProcThreadAttribute(nint list, uint flags, nint attribute, nint value, nint size, nint before, nint returned);
        [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode)] private static extern bool CreateProcess(string? program, StringBuilder line, nint a, nint b, bool inherit, uint flags, nint variables, string? folder, ref StartInfo info, out Started started);
    }
}
