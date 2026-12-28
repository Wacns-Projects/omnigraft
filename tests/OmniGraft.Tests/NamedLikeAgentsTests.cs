using System.Diagnostics;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// Kimi and Grok run under several names, and others have programs of the same ones. Each program here is a copy of Windows' own shell in a made-up folder.
public sealed class NamedLikeAgentsTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly List<Process> started = [];

    public void Dispose()
    {
        foreach (var process in started) using (process) { process.Kill(); process.WaitForExit(); }
        // Windows can hold on to the file of a program for a moment after its end.
        for (var i = 0; ; i++)
            try { temp.Dispose(); return; }
            catch (Exception e) when (i < 50 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
    }

    private Process Copy(string name, params string[] folder)
    {
        var file = temp.At([.. folder, name + ".exe"]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), file, true);
        var process = Process.Start(new ProcessStartInfo(file) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, WorkingDirectory = temp.Root })!;
        started.Add(process);
        return process;
    }

    /// Where the makers, WinGet and an account put them, and where others do.
    private Process Start(string name, string place)
    {
        if (place == "account") foreach (var beside in new[] { "grok", "agent" }) temp.File("", "work", "home", "bin", beside + ".exe");
        if (place == "Kimi app") temp.File("", "Programs", "Kimi", "resources.pak");
        return place switch
        {
            "account" => Copy(name, "work", "home", "bin"),
            "WinGet of Grok" => Copy(name, "Packages", "xAI.GrokBuild_Microsoft.Winget.Source_8wekyb3d8bbwe"),
            "WinGet of Kimi" => Copy(name, "Packages", "MoonshotAI.KimiCodeCLI_Microsoft.Winget.Source_8wekyb3d8bbwe"),
            "older Kimi" => Copy(name, "Packages", "MoonshotAI.KimiCLI_Microsoft.Winget.Source_8wekyb3d8bbwe"),
            "Kimi app" => Copy(name, "Programs", "Kimi"),
            _ => Copy(name, "elsewhere"),
        };
    }

    [Theory]
    [InlineData("agent", "account", Provider.Grok)]
    [InlineData("gork", "account", Provider.Grok)]
    [InlineData("grok", "account", Provider.Grok)]
    [InlineData("grok-1.0.116-windows-x86_64", "WinGet of Grok", Provider.Grok)]
    [InlineData("kimi-code-2.11.1-windows-x64", "WinGet of Kimi", Provider.Kimi)]
    [InlineData("kimi", "older Kimi", null)]
    [InlineData("Kimi", "Kimi app", null)]
    [InlineData("Kimi", "elsewhere", null)]
    [InlineData("grok", "elsewhere", null)]
    [InlineData("agent", "elsewhere", null)]
    public void Everyone_who_asks_goes_by_the_file_and_not_by_the_name(string name, string place, Provider? app)
    {
        var process = Start(name, place);
        var (table, id) = (new ProgramTable(), new ProgramId(process.Id, new(process.StartTime)));
        var its = table.All().Single(p => p.Id == id);
        // Whose programs are noted, who works in a folder, who may have a stopped session open, and as whom a command runs.
        Assert.Equal((app, app), (table.AgentOf(its), table.CommandOf(its)?.App));
        foreach (var asked in new[] { Provider.Kimi, Provider.Grok }) Assert.Equal(asked == app, StoppedWatch.RunsOf(asked).Any(r => r.Id == process.Id));
        // Another test can have a program of the same name open.
        Assert.Equal(app is not null, RunningCommands.IsOne(process));
        if (app is not null) Assert.Contains(RunningCommands.Now(), e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (app is not null) Assert.Equal(temp.Root, table.CommandOf(its)!.Folder, ignoreCase: true);
    }
}
