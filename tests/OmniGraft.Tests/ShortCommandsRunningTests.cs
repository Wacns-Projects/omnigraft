using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Text.Json.Nodes;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// Short commands whose program really runs. Windows deletes any name of it but the last one, and writes over none that it was started by.
public sealed class ShortCommandsRunningTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly MadeUpPath path = new() { Value = (@"C:\a", true) };
    private readonly AccountStore store;
    private readonly ShortCommands shorts;
    private readonly Account work, home;
    private readonly string program;
    private readonly List<Process> started = [];

    public ShortCommandsRunningTests()
    {
        store = new(temp.At("store")) { UserPath = path };
        shorts = new(store);
        (work, home) = (store.Add(Provider.Claude, "work"), store.Add(Provider.Claude, "home"));
        program = Compile("app", "1");
        shorts.Set(work, "claude-work", program);
        shorts.Set(home, "claude-home", program);
        shorts.AddToPath();
    }

    public void Dispose()
    {
        foreach (var process in started) using (process) if (!process.HasExited) { process.Kill(); process.WaitForExit(); }
        temp.Dispose();
    }

    /// Runs until it gets a line. The end of its input could stay away, as other tests start programs at the same time, which can hold it open. Each version is another file with another content.
    private string Compile(string folder, string version)
    {
        var source = temp.File($$"""static class Wait { static int Main() { System.Console.WriteLine("up"); System.Console.ReadLine(); return {{version}}; } }""", folder + ".cs");
        var made = Path.Combine(temp.Folder(folder), "omnigraft.exe");
        var compiler = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Microsoft.NET", "Framework64", "v4.0.30319", "csc.exe");
        using var process = Process.Start(new ProcessStartInfo(compiler, ["/nologo", "/out:" + made, source]) { CreateNoWindow = true, RedirectStandardOutput = true })!;
        var said = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, said);
        return made;
    }

    private Process Start(string word)
    {
        // Its file may be moved once it was loaded.
        return Begin(FileOf(word));
    }

    private static void End(Process process) { process.StandardInput.WriteLine(); process.StandardInput.Close(); process.WaitForExit(); }
    private string FileOf(string word) => Path.Combine(shorts.Folder, word + ".exe");
    private string[] Files() => [.. Directory.GetFiles(shorts.Folder).Select(f => Path.GetFileNameWithoutExtension(f)!).Order(StringComparer.Ordinal)];
    private string[] Words() => [.. shorts.All().Select(c => c.Word).Order(StringComparer.Ordinal)];
    private int Aside() => Directory.Exists(shorts.AsideFolder) ? Directory.GetFiles(shorts.AsideFolder).Length : 0;

    [Fact]
    public void ACommandThatRunsCanBeRemovedAlsoWhenItIsTheLastNameOfItsFile()
    {
        var running = Start("claude-work");
        shorts.Remove(home);
        Assert.Equal(0, Aside());
        // As after an update.
        File.Delete(program);
        Assert.Throws<UnauthorizedAccessException>(() => File.Delete(FileOf("claude-work")));
        Assert.Equal("claude-work", shorts.Remove(work));
        Assert.Empty(Files());
        Assert.Empty(Words());
        Assert.Equal((@"C:\a", true), path.Value);
        shorts.Refresh(program);
        Assert.Equal((1, false), (Aside(), running.HasExited));
        End(running);
        shorts.Refresh(program);
        Assert.False(Directory.Exists(shorts.AsideFolder));
    }

    [Fact]
    public void OmnigraftItselfIsNeverLeftAsTheLastNameOfAFileThatRuns()
    {
        var running = Start("claude-work");
        shorts.Remove(work);
        shorts.Remove(home);
        // An update and uninstalling have to be able to do this.
        File.Delete(program);
        Assert.False(running.HasExited);
    }

    [Fact]
    public void RenamingACommandThatRunsLeavesTheListAndTheFilesInAgreement()
    {
        var running = Start("claude-work");
        File.Delete(program);
        shorts.Set(work, "claude-job", Compile("app2", "2"));
        Assert.Equal(["claude-home", "claude-job"], Files());
        Assert.Equal(Files(), Words());
        End(running);
        // The word is free again, and not taken for a stranger's.
        shorts.Set(work, "claude-work", temp.At("app2", "omnigraft.exe"));
        Assert.Equal(["claude-home", "claude-work"], Files());
        Assert.Equal((0, "claude-work"), (Aside(), shorts.Look(work).Word));
    }

    [Fact]
    public void ARenamingThatFailsKeepsTheOldWord()
    {
        using (new FileStream(FileOf("claude-work"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Contains("nothing was changed", Assert.Throws<GraftException>(() => shorts.Set(work, "claude-job", program)).Message);
        Assert.Equal(["claude-home", "claude-work"], Files());
        Assert.Equal(Files(), Words());
        Assert.Equal(0, Aside());
        Assert.Null(shorts.Look(work).Problem);
    }

    [Fact]
    public void AnUpdateReachesEveryCommandAlsoWhileOneRuns()
    {
        var running = Start("claude-work");
        var newer = Compile("app2", "2");
        File.Delete(program);
        shorts.Refresh(newer);
        Assert.Equal(["claude-home", "claude-work"], Files());
        foreach (var word in Files()) Assert.Equal(File.ReadAllBytes(newer), File.ReadAllBytes(FileOf(word)));
        // The other one didn't run, so nothing of it is left.
        Assert.Equal((1, false), (Aside(), running.HasExited));
        var again = Start("claude-work");
        End(again);
        Assert.Equal(2, again.ExitCode);
        End(running);
        shorts.Refresh(newer);
        Assert.Equal((0, 1), (Aside(), running.ExitCode));
    }

    private Process Begin(string file)
    {
        var process = Process.Start(new ProcessStartInfo(file) { CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true })!;
        started.Add(process);
        Assert.Equal("up", process.StandardOutput.ReadLine());
        return process;
    }

    [Fact]
    public void ASessionKeepsItsFileThroughUpdatesUntilItEnds()
    {
        var first = SessionProgram.For(store.Root, program);
        Assert.Equal((first, "omnigraft.exe"), (SessionProgram.For(store.Root, program), Path.GetFileName(first)));
        Assert.StartsWith(Path.Combine(store.Root, "session-programs"), first);
        var running = Begin(first);
        File.Delete(program);
        var newer = Compile("app2", "2");
        var second = SessionProgram.For(store.Root, newer);
        Assert.NotEqual(first, second);
        SessionProgram.Sweep(store.Root, newer);
        // Where it was, as it goes on reading from there.
        Assert.Equal((true, true, false), (File.Exists(first), File.Exists(second), running.HasExited));
        End(running);
        Assert.Equal(1, running.ExitCode);
        Assert.True(SpinWait.SpinUntil(() => { SessionProgram.Sweep(store.Root, newer); return !File.Exists(first); }, 10000));
        Assert.True(File.Exists(second));
        // When it is uninstalled.
        SessionProgram.Sweep(store.Root, null);
        Assert.False(Directory.Exists(Path.Combine(store.Root, "session-programs")));
        Assert.True(File.Exists(newer));
    }

    [Fact]
    public void WithoutASecondNameTheProgramItselfIsUsed()
    {
        // Built and not published, it needs the files beside it.
        temp.File("part", "app", "omnigraft.dll");
        Assert.Equal(program, SessionProgram.For(store.Root, program));
        Assert.Equal(temp.At("gone.exe"), SessionProgram.For(store.Root, temp.At("gone.exe")));
        Assert.False(Directory.Exists(Path.Combine(store.Root, "session-programs")));
        // Somebody else's file in its place is never started.
        File.Delete(temp.At("app", "omnigraft.dll"));
        var its = SessionProgram.For(store.Root, program);
        File.Delete(its);
        File.WriteAllText(its, "another");
        Assert.Equal(program, SessionProgram.For(store.Root, program));
    }

    [Theory]
    [InlineData("run", true)] [InlineData("Resume", true)] [InlineData("login", true)] [InlineData("linux", true)] [InlineData("ask", true)] [InlineData("temp", true)] [InlineData("repair-tool", true)] [InlineData("mcp", false)] [InlineData("screen", false)] [InlineData("", false)]
    public void OnlySessionsRunFromTheirOwnFolder(string word, bool starts) => Assert.Equal(starts, SessionProgram.Starts(word.Length == 0 ? [] : [word, "claude"]));

    [Fact]
    public async Task WhatStillRanIsDeletedLaterWithoutAStartOfTheWindow()
    {
        var running = Start("claude-work");
        using var stop = new CancellationTokenSource();
        var keeps = shorts.KeepFreshAsync(program, TimeSpan.FromMilliseconds(50), stop.Token);
        shorts.Remove(work);
        await Task.Delay(300);
        Assert.Equal(1, Aside());
        End(running);
        Assert.True(SpinWait.SpinUntil(() => Aside() == 0, 10000));
        stop.Cancel();
        await keeps;
    }

    [Fact]
    public void UninstallingLeavesOnlyWhatRunsAndTheNextInstallationKnowsIt()
    {
        var running = Start("claude-work");
        shorts.RemoveAll(program);
        Assert.Empty(Files());
        Assert.Equal((1, (@"C:\a", true)), (Aside(), path.Value!.Value));
        Directory.Delete(temp.At("app"), recursive: true);
        var next = new ShortCommands(store);
        var newer = Compile("app2", "2");
        next.Set(work, "claude-work", newer);
        Assert.Null(next.Look(work).Problem);
        End(running);
        next.Refresh(newer);
        Assert.Equal((0, "claude-work"), (Aside(), Assert.Single(Files())));
    }

    [Fact]
    public void UninstallingKeepsTheEntryOfAFileThatCouldNotBeTaken()
    {
        using (new FileStream(FileOf("claude-work"), FileMode.Open, FileAccess.Read, FileShare.Read)) shorts.RemoveAll(program);
        Assert.Equal(["claude-work"], Files());
        Assert.Equal(["claude-work"], Words());
        Assert.Equal((@"C:\a", true), path.Value);
        shorts.Set(work, "claude-work", program);
        Assert.Null(shorts.Look(work).Problem);
    }

    [Fact]
    public void AfterABackupWasRestoredOurOwnFilesAreStillOurs()
    {
        // The same content in new files.
        foreach (var word in Files())
        {
            File.Copy(FileOf(word), temp.At("copy.exe"), overwrite: true);
            File.Delete(FileOf(word));
            File.Move(temp.At("copy.exe"), FileOf(word));
        }
        Assert.Null(shorts.Look(work).Problem);
        shorts.Set(work, "claude-work", program);
        shorts.Remove(work);
        Assert.Equal(["claude-home"], Files());
        var newer = Compile("app2", "2");
        shorts.Refresh(newer);
        Assert.Equal(File.ReadAllBytes(newer), File.ReadAllBytes(FileOf("claude-home")));
    }

    [Fact]
    public void AnUpdateThatWasCutOffIsFinishedTheNextTime()
    {
        var newer = Compile("app2", "2");
        shorts.Refresh(newer);
        // As if it ended after the new file was there, and before the list said so. Nothing else tells whose file it is.
        var place = temp.At("store", "short-commands.json");
        var list = JsonNode.Parse(File.ReadAllText(place))!;
        foreach (var entry in list["Commands"]!.AsArray()) (entry!["Next"], entry["File"]) = (entry["File"]!.GetValue<string>(), "1-1");
        list["Programs"] = new JsonArray();
        File.WriteAllText(place, list.ToJsonString());
        Assert.Null(shorts.Look(work).Problem);
        shorts.Remove(work);
        Assert.Equal(["claude-home"], Files());
        var third = Compile("app3", "3");
        shorts.Refresh(third);
        Assert.Equal(File.ReadAllBytes(third), File.ReadAllBytes(FileOf("claude-home")));
    }

    /// As one that runs as administrator is closed to a program that doesn't. The test itself still holds it from starting it.
    private static void Close(Process process, string rights)
    {
        var its = new RawSecurityDescriptor("D:" + rights);
        var bytes = new byte[its.BinaryLength];
        its.GetBinaryForm(bytes, 0);
        const int whoMay = 4;
        Assert.True(SetKernelObjectSecurity(process.SafeHandle, whoMay, bytes));
    }

    [DllImport("advapi32.dll")] private static extern bool SetKernelObjectSecurity(SafeHandle handle, int what, byte[] its);

    /// A program can be closed to these tests.
    private sealed class ClosedAttribute : TheoryAttribute
    {
        public ClosedAttribute() { if (Environment.IsPrivilegedProcess) Skip = "Nothing is closed to an administrator with every right, as GitHub's PC runs tests."; }
    }

    [Closed]
    [InlineData("(A;;0x1000;;;WD)", true)]
    [InlineData("", false)]
    public void ACommandThatWindowsSaysLittleOrNothingAboutCountsAsRunning(string rights, bool isPathTold)
    {
        // A word of its own: it would count as running in the other tests of these at the same time.
        shorts.Set(work, "claude-closed", program);
        var running = Start("claude-closed");
        Close(running, rights);
        using (var its = Process.GetProcessById(running.Id)) Assert.Equal(isPathTold ? FileOf("claude-closed") : "", ProcessFile.Of(its));
        Assert.Equal(("claude-closed", running.Id), Assert.Single(shorts.Running()));
        shorts.Remove(work);
        shorts.Remove(home);
        Assert.Equal(("claude-closed", running.Id), Assert.Single(shorts.Running()));
        // Its file is kept, or the installed program would be its last name now and couldn't be deleted.
        Assert.Equal(1, Aside());
        File.Delete(program);
        End(running);
        shorts.Refresh(program);
        Assert.Equal(0, Aside());
        if (isPathTold) Assert.Null(ProcessFile.Of(running));
    }

    [Fact]
    public void WithAListThatCannotBeReadWhatRunsKeepsItsPlace()
    {
        var running = Start("claude-work");
        File.WriteAllText(temp.At("store", "short-commands.json"), "[{");
        shorts.RemoveAll(program);
        Assert.Equal("claude-work", Assert.Single(Files()));
        Assert.Equal((0, false), (Aside(), running.HasExited));
        File.Delete(program);
    }

    [Fact]
    public void WhatRunsIsToldByItsWord()
    {
        Assert.Empty(shorts.Running());
        var running = Start("claude-work");
        Assert.Equal(("claude-work", running.Id), Assert.Single(shorts.Running()));
        // Windows calls it something else then.
        shorts.Remove(work);
        Assert.Equal(("claude-work", running.Id), Assert.Single(shorts.Running()));
    }
}
