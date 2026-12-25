using System.ComponentModel;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class DoctorTests
{
    private static readonly IReadOnlyList<AppCheck> Apps = [new(Provider.Claude, @"C:\apps\claude.exe", "1.2.3", new(1, 3, 0), null, null)];

    [Fact]
    public void The_apps_are_written_before_a_folder_that_cannot_be_used_stops_it()
    {
        var text = new StringWriter();
        Assert.Throws<GraftException>(() => DoctorView.Write(text, () => Apps, () => throw new GraftException("OMNIGRAFT_HOME is no full path."), () => null));
        Assert.Contains("found, 1.2.3 (1.3.0 downloaded)", text.ToString());
        Assert.Contains("claude: not found", text.ToString());
    }

    [Fact]
    public void What_is_wrong_with_the_accounts_is_said_after_them()
    {
        using var temp = new ScratchFolder();
        var text = new StringWriter();
        Assert.True(DoctorView.Write(text, () => Apps, () => new(temp.At("own")), () => null, () => null));
        Assert.Contains("fine, 0 added", text.ToString());
        temp.File("{ broken", "own", "accounts.json");
        Assert.False(DoctorView.Write(text = new(), () => Apps, () => new(temp.At("own")), () => null, () => null));
        Assert.Contains("Accounts file:     problem.", text.ToString());
    }

    [Fact]
    public void A_program_that_did_not_start_is_named_without_its_folder_or_that_of_the_person()
    {
        using var temp = new ScratchFolder();
        var (file, folder) = (temp.At("jane.doe", "tool.exe"), temp.At("jane.doe-work"));
        var start = new System.Diagnostics.ProcessStartInfo(file) { WorkingDirectory = folder };
        // Windows' own message has both.
        Assert.Contains("jane.doe", Assert.Throws<Win32Exception>(() => System.Diagnostics.Process.Start(start)).Message);
        var said = Assert.Throws<GraftException>(() => Launcher.Start(start)).Message;
        Assert.StartsWith("tool.exe didn't start: ", said);
        Assert.DoesNotContain("jane", said);
        Assert.DoesNotContain("\\", said);
    }
}
