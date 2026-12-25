using System.Diagnostics;
using System.Management;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public class RunningTests
{
    private const string Store = @"C:\Program Files\WindowsApps\";
    private const string ClaudeExe = Store + @"Claude_2.0.0.0_x64__pzs8sxrjxfjjc\app\claude.exe";
    private static readonly Apps.Desktop ClaudeApp = new(ClaudeExe, "Claude_pzs8sxrjxfjjc!Claude");
    private static readonly Apps.Desktop Squirrel = new(@"C:\Users\you\AppData\Local\AnthropicClaude\claude.exe", null);
    private const string Data = @"C:\Users\you\my 100% é\claude\work\data";
    private static readonly Account Work = new() { Provider = Provider.Claude, Name = "work", DataDir = Data, HomeDir = @"C:\h" };
    private static readonly Account Default = Account.Default(Provider.Claude);

    private static int? Find(Account account, string exe, string arguments, Apps.Desktop? app = null) =>
        Running.Find(account, [new(7, exe, $"\"{exe}\" {arguments}")], app ?? ClaudeApp);

    [Theory]
    [InlineData($"--user-data-dir=\"{Data}\"")]
    [InlineData($"\"--user-data-dir={Data}\"")]
    [InlineData($"--user-data-dir \"{Data}\"")]
    [InlineData($"--flag \"--user-data-dir={Data}\\\\\" --other")]
    [InlineData(@"--user-data-dir=""c:\users\YOU\my 100% é\claude\work\data""")]
    public void AnExtraAccountIsFoundByItsFolder(string arguments)
    {
        Assert.Equal(7, Find(Work, ClaudeExe, arguments));
        Assert.Null(Find(Default, ClaudeExe, arguments));
    }

    [Theory]
    [InlineData(@"--user-data-dir=C:\Users\you\plain")]
    [InlineData(@"--user-data-dir C:\Users\you\plain")]
    public void AnUnquotedFolderIsRead(string arguments) =>
        Assert.Equal(7, Find(Work with { DataDir = @"C:\Users\you\plain" }, ClaudeExe, arguments));

    [Theory]
    [InlineData("")]
    [InlineData("--flag claude://link")]
    public void TheDefaultAccountHasNoFolder(string arguments)
    {
        Assert.Equal(7, Find(Default, ClaudeExe, arguments));
        Assert.Null(Find(Work, ClaudeExe, arguments));
    }

    [Theory]
    [InlineData($"\"--user-data-dir={Data}-2\"")]
    [InlineData(@"--user-data-dir=C:\Users\you")]
    [InlineData("--user-data-dir=")]
    [InlineData("--user-data-dir=data")]
    public void AnotherFolderIsNeitherAccount(string arguments)
    {
        Assert.Null(Find(Work, ClaudeExe, arguments));
        Assert.Null(Find(Default, ClaudeExe, arguments));
    }

    [Theory]
    [InlineData(@"C:\proj\build.js")]
    [InlineData(@"--no-warnings ""C:\my proj\server.MJS"" --port 80")]
    [InlineData("-e \"console.log(1)\"")]
    [InlineData("--eval=1")]
    public void AScriptRunWithTheAppsProgramIsNotTheApp(string arguments)
    {
        Assert.Null(Find(Default, ClaudeExe, arguments));
        Running.Entry[] both = [new(1, ClaudeExe, $"\"{ClaudeExe}\" {arguments}"), new(2, ClaudeExe, $"\"{ClaudeExe}\"")];
        Assert.Equal(2, Running.Find(Default, both, ClaudeApp));
    }

    [Theory]
    [InlineData(@"C:\proj")]
    [InlineData(@"""C:\my files\tool.mcpb""")]
    [InlineData("-Embedding")]
    public void AnAppStartedWithSomethingToOpenStillCounts(string arguments) => Assert.Equal(7, Find(Default, ClaudeExe, arguments));

    [Fact]
    public void ARelativeFolderIsNotReadAgainstOurOwn() =>
        Assert.Null(Find(Work with { DataDir = Path.GetFullPath("data") }, ClaudeExe, "--user-data-dir=data"));

    [Fact]
    public void HelpersAreIgnored()
    {
        Assert.Null(Find(Work, ClaudeExe, $"--type=renderer \"--user-data-dir={Data}\""));
        Assert.Null(Find(Default, ClaudeExe, "--type=crashpad-handler"));
        Running.Entry[] both =
        [
            new(1, ClaudeExe, $"\"{ClaudeExe}\" --type=gpu-process \"--user-data-dir={Data}\""),
            new(2, ClaudeExe, $"\"{ClaudeExe}\" \"--user-data-dir={Data}\""),
        ];
        Assert.Equal(2, Running.Find(Work, both, ClaudeApp));
    }

    [Theory]
    [InlineData(@"C:\Users\you\.local\bin\claude.exe")]
    [InlineData(Data + @"\claude-code\2.1.0\claude.exe")]
    [InlineData(@"C:\Users\you\AppData\Local\AnthropicClaude\app-2.0.0\resources\claude.exe")]
    [InlineData(Store + @"Claude_2.0.0.0_x64__pzs8sxrjxfjjc\app\resources\claude.exe")]
    [InlineData(Store + @"Claude.Other_2.0.0.0_x64__pzs8sxrjxfjjc\app\claude.exe")]
    [InlineData(Store + @"Claude_2.0.0.0_x64__someoneelse\app\claude.exe")]
    public void OtherProgramsCalledClaudeAreNeverMatched(string exe)
    {
        foreach (var app in new[] { ClaudeApp, Squirrel })
        {
            Assert.Null(Find(Default, exe, "", app));
            Assert.Null(Find(Work, exe, $"\"--user-data-dir={Data}\"", app));
        }
    }

    [Fact]
    public void ACopyFromBeforeAnUpdateStillCounts()
    {
        Assert.Equal(7, Find(Default, Store + @"Claude_1.9.0.0_x64__pzs8sxrjxfjjc\app\Claude.exe", ""));
        Assert.Equal(7, Find(Work, Store + @"Claude_1.9.0.0_x64__pzs8sxrjxfjjc\app\claude.exe", $"\"--user-data-dir={Data}\""));
        Assert.Equal(7, Find(Default, @"C:\Users\you\AppData\Local\AnthropicClaude\app-1.9.0\claude.exe", "", Squirrel));
        Assert.Null(Find(Default, @"C:\Users\you\AppData\Local\AnthropicClaude\app-1.9.0\squirrel.exe", "", Squirrel));
    }

    [Fact]
    public void APackageMayKeepItsProgramInAnyFolder()
    {
        var app = new Apps.Desktop(Store + @"OpenAI.Codex_2.0.0.0_x64__2p2nqsd0c76g0\ChatGPT.exe", "OpenAI.Codex_2p2nqsd0c76g0!App");
        var account = Account.Default(Provider.ChatGpt);
        Assert.Equal(7, Find(account, Store + @"OpenAI.Codex_1.0.0.0_x64__2p2nqsd0c76g0\ChatGPT.exe", "", app));
        Assert.Null(Find(account, Store + @"OpenAI.Codex_1.0.0.0_x64__2p2nqsd0c76g0\app\ChatGPT.exe", "", app));
    }

    [Fact]
    public void NothingIsOpenWhenTheAppIsNotInstalled() =>
        Assert.Null(Running.Find(Default, [new(7, ClaudeExe, ClaudeExe)], null));

    [Fact]
    public void CommandLinesAreReadTheWayWindowsDoes()
    {
        Assert.Empty(CommandLine.Parse(" "));
        Assert.Equal(["a.exe", "b c", "d\"e", ""], CommandLine.Parse("a.exe \"b c\" d\\\"e \"\""));
        Assert.Null(CommandLine.Option(["--x=1"], "--x")); // The program itself is not an option.
        Assert.Null(CommandLine.Option(["a.exe", "--x"], "--x"));
        Assert.Equal("", CommandLine.Option(["a.exe", "--x="], "--x"));
        // Chromium uses the last one.
        Assert.Equal("2", CommandLine.Option(["a.exe", "--x=1", "--x=2"], "--x"));
    }

    [Fact]
    public void AFailedLookupIsNeverReadAsNothingOpen()
    {
        Assert.Throws<GraftException>(() => Running.Snapshot(() => throw new ManagementException("no"), () => true));
        Assert.Throws<GraftException>(() => Running.Snapshot(() => throw new System.Runtime.InteropServices.COMException("no"), () => true));
        Assert.Throws<GraftException>(() => Running.Snapshot(() => throw new UnauthorizedAccessException("no"), () => true));
        Assert.Empty(Running.Snapshot(() => throw new ManagementException("no"), () => false));
        Assert.Single(Running.Snapshot(() => [new(7, ClaudeExe, "")], () => throw new InvalidOperationException()));
    }

    [Fact]
    public void ClosingAProgramWithoutAWindowSaysSoAtOnceAndLeavesItRunning()
    {
        using var process = Process.Start(new ProcessStartInfo("ping", "-n 60 127.0.0.1")
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        try
        {
            var watch = Stopwatch.StartNew();
            Assert.Equal(CloseResult.Hidden, Running.Close(process, TimeSpan.FromSeconds(20)));
            Assert.True(Running.IsHidden(process.Id));
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10));
            Assert.False(process.HasExited);
        }
        finally { process.Kill(); process.WaitForExit(); }
        Assert.Equal(CloseResult.Closed, Running.Close(process, TimeSpan.Zero));
    }

    [Fact]
    public void QuittingEndsWhatTheAgentRunsButNotAnEditorOpenedFromTheApp()
    {
        var start = new DateTime(2026, 1, 1);
        Running.Node Made(int id, int parent, string name, int minutes) => new(id, parent, name, start.AddMinutes(minutes));
        List<Running.Node> all = [Made(10, 1, "ChatGPT.exe", 5), Made(11, 10, "codex.exe", 6), Made(12, 11, "git.exe", 7), Made(13, 12, "ssh.exe", 8),
            Made(14, 10, "Code.exe", 7), Made(15, 11, "older.exe", 2), Made(16, 10, "ChatGPT.exe", 6), Made(17, 16, "codex.exe", 7), Made(18, 17, "bash.exe", 8),
            Made(20, 1, "ChatGPT.exe", 5), Made(21, 20, "codex.exe", 6)];
        Assert.Equal([11, 12, 13, 17, 18], Running.AgentWork(all, 10).Order());
        Assert.Empty(Running.AgentWork(all, 99));
    }

    /// Only the start of PowerShell, which can take over half a minute on a busy build machine.
    private static void WaitForWindow(Process process)
    {
        for (var waited = Stopwatch.StartNew(); Running.IsHidden(process.Id); Thread.Sleep(50))
        {
            Assert.False(process.HasExited, "PowerShell ended before it showed a window.");
            Assert.True(waited.Elapsed < TimeSpan.FromMinutes(2), "PowerShell showed no window within two minutes.");
        }
    }

    [Fact]
    public void QuittingStopsAnAppThatOnlyHides()
    {
        var script = "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object Windows.Forms.Form; "
            + "$f.Add_FormClosing({ $_.Cancel = $true; $f.Hide() }); $f.Show(); [Windows.Forms.Application]::Run()";
        var start = new ProcessStartInfo("powershell.exe") { CreateNoWindow = true, UseShellExecute = false };
        foreach (var argument in new[] { "-NoProfile", "-STA", "-Command", script }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        try
        {
            WaitForWindow(process);
            Running.Quit(process, TimeSpan.FromSeconds(1));
            Assert.True(process.HasExited);
        }
        finally { if (!process.HasExited) process.Kill(); process.WaitForExit(); }
    }

    [Theory]
    [InlineData("$f.Add_FormClosing({ $_.Cancel = $true; $f.Hide() })", CloseResult.Hidden)]
    [InlineData("$f.Add_FormClosing({ $_.Cancel = $true })", CloseResult.StillOpen)]
    [InlineData("$f.Add_FormClosing({ $f.Hide(); Start-Sleep 2 })", CloseResult.Closed)]
    public void ClosingTellsHidingFromQuitting(string closing, CloseResult expected)
    {
        var script = "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object Windows.Forms.Form; "
            + "$f.WindowState = 'Minimized'; " + closing
            + "; $f.Add_FormClosed({ [Windows.Forms.Application]::Exit() }); $f.Show(); [Windows.Forms.Application]::Run()";
        var start = new ProcessStartInfo("powershell.exe") { CreateNoWindow = true, UseShellExecute = false };
        foreach (var argument in new[] { "-NoProfile", "-STA", "-Command", script }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        try
        {
            WaitForWindow(process);
            Thread.Sleep(500);
            // PowerShell itself can take longer to end than an app may, on a busy build machine.
            Assert.Equal(expected, expected == CloseResult.Closed ? Running.Close(process, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1)) : Running.Close(process, TimeSpan.FromSeconds(8)));
        }
        finally { if (!process.HasExited) process.Kill(); process.WaitForExit(); }
    }

    private static Process Window(string closing)
    {
        var script = "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object Windows.Forms.Form; " + closing
            + "; $f.Add_FormClosed({ [Windows.Forms.Application]::Exit() }); $f.Show(); [Windows.Forms.Application]::Run()";
        var start = new ProcessStartInfo("powershell.exe") { CreateNoWindow = true, UseShellExecute = false };
        foreach (var argument in new[] { "-NoProfile", "-STA", "-Command", script }) start.ArgumentList.Add(argument);
        return Process.Start(start)!;
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("$f.Add_FormClosing({ $_.Cancel = $true })", false)]
    public void AskingToEndNeverStopsAProgram(string closing, bool ends)
    {
        using var process = Window(closing);
        try
        {
            WaitForWindow(process);
            Thread.Sleep(500);
            // Another program that got its number.
            Assert.True(Running.AskToEnd(process.Id, Running.StartOf(process).AddSeconds(-1), TimeSpan.FromSeconds(1)));
            Assert.False(process.WaitForExit(1000));
            Assert.Equal(ends, Running.AskToEnd(process.Id, Running.StartOf(process), TimeSpan.FromSeconds(ends ? 20 : 3)));
            Assert.Equal(ends, process.HasExited);
        }
        finally { if (!process.HasExited) process.Kill(); process.WaitForExit(); }
        Assert.True(Running.AskToEnd(process.Id, DateTimeOffset.Now, TimeSpan.Zero));
    }

    [Fact]
    public async Task TheEndOfAProgramIsToldWithItsTime()
    {
        using var process = Process.Start(new ProcessStartInfo("ping", "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        var (id, started) = (process.Id, Running.StartOf(process));
        try
        {
            using var enough = new CancellationTokenSource();
            var given = Running.EndOf(id, started, enough.Token);
            enough.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => given);
            Assert.NotNull(await Running.EndOf(id, started.AddSeconds(-1), default));
            var end = Running.EndOf(id, started, default);
            await Task.Delay(300);
            Assert.False(end.IsCompleted);
            process.Kill();
            process.WaitForExit();
            Assert.Equal(new DateTimeOffset(process.ExitTime), await end.WaitAsync(TimeSpan.FromSeconds(30)));
        }
        finally { if (!process.HasExited) process.Kill(); }
    }
}
