using System.IO;
using Velopack.Windows;
using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class ToastTests
{
    /// Shows something, so only where nobody looks.
    private sealed class OnGitHubAttribute : FactAttribute
    {
        public OnGitHubAttribute() { if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") Skip = "Shows a notification, so it runs only on GitHub's PCs."; }
    }

    private const string Known = "OmniGraft.Tests";

    [OnGitHub]
    public void A_program_that_Windows_does_not_know_gets_none() => Assert.Null(Toast.Show("OmniGraft.Nobody.Knows." + Guid.NewGuid(), "<toast><visual><binding template=\"ToastGeneric\"><text>x</text></binding></visual></toast>", _ => { }));

    [OnGitHub]
    public void Windows_takes_it_and_its_progress_moves()
    {
        // As the installer makes one for OmniGraft.
        using (var link = new ShellLink { Target = Environment.ProcessPath! })
        {
            link.SetAppUserModelId(Known);
            link.Save(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "OmniGraft tests.lnk"));
        }
        Toast? toast = null;
        for (var i = 0; i < 60 && toast is null; i++, Thread.Sleep(500)) toast = Toast.Show(Known, """
            <toast duration="long"><visual><binding template="ToastGeneric"><text>OmniGraft 9.9.9 is ready</text><progress value="{value}" status="{status}"/></binding></visual>
            <actions><action content="Install trial" arguments="install"/><action content="Later trial" arguments="later"/></actions></toast>
            """, _ => { }, new Dictionary<string, string> { ["value"] = "0.1", ["status"] = "Downloading" });
        using var its = toast;
        Assert.True(toast is not null, "Exception: " + Toast.Problem.ReplaceLineEndings(" "));
        Assert.True(toast.Update(new Dictionary<string, string> { ["value"] = "0.6", ["status"] = "Still downloading" }));
        // What an earlier start left.
        Assert.True(Toast.Clear(Known));
        Assert.False(toast.Update(new Dictionary<string, string> { ["value"] = "0.7", ["status"] = "Gone" }));
    }

    /// As Windows calls it: by the number of the interface and the place of its one function. Whatever goes wrong in the answer must not get to Windows.
    [Fact]
    public void An_answer_arrives_and_an_error_in_it_stays_here()
    {
        List<string> pressed = [];
        Assert.Equal(0, Toast.Answer(pressed.Add, "install"));
        Assert.Equal(0, Toast.Answer(pressed.Add, ""));
        Assert.Equal(0, Toast.Answer(_ => throw new InvalidOperationException(), "later"));
        Assert.Equal(["install", ""], pressed);
    }
}
