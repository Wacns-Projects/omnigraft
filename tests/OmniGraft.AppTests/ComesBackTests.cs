using System.Diagnostics;
using System.IO;
using OmniGraft.App;
using OmniGraft.Core;
using Velopack.Locators;
using Xunit;

namespace OmniGraft.AppTests;

/// What happens around the moment in which an update is installed.
public sealed class ComesBackTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("omnigraft comes back ");
    private string Note => Path.Combine(folder.FullName, "note");
    private ComesBack Its => new(Note);
    public void Dispose() => folder.Delete(recursive: true);

    [Theory]
    [InlineData("OmniGraft", 2, true)]
    [InlineData("OmniGraft", 3, false)]
    [InlineData("omnigraft", 2, false)]
    public void AnOmniGraftOfSomebodyElseSignedInIsNotInTheWay(string name, int session, bool counts) => Assert.Equal(counts, Updates.CountsByName(name, session, own: 2));

    [Fact]
    public void Who_opens_OmniGraft_while_it_is_updated_gets_the_window_afterwards()
    {
        Its.Expect();
        Assert.True(Its.Ask(() => true));
        Assert.True(Its.Ask(() => true));
        Assert.True(Its.Take());
        // Once.
        Assert.False(Its.Take());
        Its.Expect();
        Assert.False(Its.Take());
        Assert.False(File.Exists(Note));
        // From the taskbar, before OmniGraft ended for it.
        Its.Expect();
        Its.Want();
        Assert.True(Its.Take());
        // Without an update there is nothing to say.
        Its.Want();
        Assert.False(File.Exists(Note));
    }

    [Fact]
    public void Nobody_is_ever_sent_away_without_an_update_that_brings_it_back()
    {
        // By hand, with a window: that one comes back with it anyway.
        Assert.False(Its.Ask(() => true));
        // The updater ended without starting anything.
        Its.Expect();
        Assert.False(Its.Ask(() => false));
        Assert.False(Its.Take());
        // A folder in its place, or one that is gone, stops nothing.
        Directory.CreateDirectory(Note);
        Its.Expect();
        Assert.False(Its.Ask(() => true) || Its.Take());
        var gone = new ComesBack(Path.Combine(folder.FullName, "gone", "note"));
        gone.Expect();
        Assert.False(gone.Ask(() => true) || gone.Take());
    }

    /// Such as omnigraft mcp, which its session doesn't start again. It can have begun since the first look.
    [Fact]
    public void AnUpdateByItselfAsksNothingToEnd()
    {
        var cli = Directory.CreateDirectory(Path.Combine(folder.FullName, "current", "cli")).FullName;
        var file = Path.Combine(cli, "omnigraft.exe");
        var updates = new Updates(new TestVelopackLocator("OmniGraft", "0.1.0", folder.FullName, folder.FullName, folder.FullName, Path.Combine(folder.FullName, "Update.exe"))) { Folder = Path.GetDirectoryName(cli)! };
        // It only has to stay open.
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), file);
        using var end = HookListen.EndOf(file);
        using var wasAsked = new ManualResetEvent(false);
        var waits = ThreadPool.RegisterWaitForSingleObject(end, (_, _) => wasAsked.Set(), null, Timeout.Infinite, executeOnlyOnce: true);
        using var process = Process.Start(new ProcessStartInfo(file, "mcp") { CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true })!;
        try
        {
            Assert.True(CommandLine.EndsWhenAsked(process.Id));
            Assert.Throws<StillRunsException>(() => updates.InstallAfterExit(false, byItself: true));
            Assert.False(wasAsked.WaitOne(500));
            // Whoever presses the button wants it installed.
            Assert.ThrowsAny<Exception>(() => updates.InstallAfterExit(true));
            Assert.True(wasAsked.WaitOne(5000));
        }
        finally { waits.Unregister(null); process.Kill(); process.WaitForExit(); }
    }

    [Fact]
    public void An_update_by_itself_waits_for_every_program_from_its_folder()
    {
        var its = Directory.CreateDirectory(Path.Combine(folder.FullName, "current")).FullName;
        Directory.CreateDirectory(Path.Combine(its, "cli"));
        var updates = new Updates(new TestVelopackLocator("OmniGraft", "0.1.0", folder.FullName, folder.FullName, folder.FullName, Path.Combine(folder.FullName, "Update.exe"))) { Folder = its };
        void Runs(string file, bool counts)
        {
            // It only has to stay open.
            File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), file, true);
            using var process = Process.Start(new ProcessStartInfo(file, "/d /q") { CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true })!;
            try
            {
                Assert.Equal(counts, Updates.OthersRun(its));
                // Asked again at the last moment. Somebody who presses the button means it.
                if (counts) Assert.Throws<StillRunsException>(() => updates.InstallAfterExit(false, byItself: true));
                Assert.Contains("Check for updates first", Assert.ThrowsAny<Exception>(() => updates.InstallAfterExit(true)).Message);
            }
            finally { process.Kill(); process.WaitForExit(); }
        }
        Assert.False(Updates.OthersRun(its));
        // Such as the demo, or one with a folder of accounts of its own.
        Runs(Path.Combine(its, "another one.exe"), true);
        Runs(Path.Combine(folder.FullName, "elsewhere.exe"), false);
        Assert.False(Updates.OthersRun(its));
    }
}
