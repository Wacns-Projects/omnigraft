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
    public void The_health_check_stands_below_with_its_next_steps_and_decides_the_end()
    {
        using var temp = new ScratchFolder();
        var account = new Account { Provider = Provider.Claude, Name = "work", DataDir = "" };
        HealthFinding needs = new(HealthLevel.NeedsYou, "The clock is wrong", "Sign-ins can fail.", new(HealthPlace.Clock, "Open", "Open the settings.")), worth = new(HealthLevel.WorthKnowing, "A key") { Accounts = [account], File = @"C:\a\work-1\settings.json" }, fine = new(HealthLevel.Fine, "All good", "Not needed here");
        var text = new StringWriter();
        Assert.False(DoctorView.Write(text, () => Apps, () => new(temp.At("own")), () => null, () => null, apps => { Assert.Same(Apps, apps); return new([needs, worth, fine], 8, 8); }));
        Assert.EndsWith("""
            Checking for problems...
            To test the internet it asks status.claude.com, status.openai.com and github.com, which OmniGraft also uses for faults and updates. Your sign-ins aren't used.

            Needs you
              The clock is wrong
                Sign-ins can fail.
                Next: Open the settings.

            Worth knowing
              A key
                Account: Claude account CODE
                File: settings.json

            Fine
              All good

            'omnigraft doctor --names' shows the names of the accounts and where the files are.

            """.Replace("CODE", PastNotices.MarkOf(account)[..6].ToLowerInvariant()).ReplaceLineEndings("\n"), text.ToString().ReplaceLineEndings("\n"));
        // People paste this into a public report.
        Assert.DoesNotContain("work", text.ToString());
        Assert.DoesNotContain(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), text.ToString(), StringComparison.OrdinalIgnoreCase);
        DoctorView.Write(text = new(), () => Apps, () => new(temp.At("own")), () => null, () => null, _ => new([worth], 8, 8), names: true);
        Assert.Contains("Account: Claude, work", text.ToString());
        Assert.Contains(@"File: C:\a\work-1\settings.json", text.ToString());
        Assert.Contains(temp.At("own"), text.ToString());
        Assert.DoesNotContain("--names", text.ToString());
        // Offline it asks none of them, so it doesn't say so either.
        DoctorView.Write(text = new(), () => Apps, () => new(temp.At("own")), () => null, () => null, _ => new([fine], 8, 8), choice: new() { Offline = true });
        Assert.DoesNotContain("it asks", text.ToString());
        Assert.Contains("The internet isn't tested. OmniGraft is set to stay offline.", text.ToString());
        Assert.True(DoctorView.Write(new StringWriter(), () => Apps, () => new(temp.At("own")), () => null, () => null, _ => new([worth, fine], 8, 8)));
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
