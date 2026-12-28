using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Xunit;

namespace OmniGraft.AppTests;

/// The demo as somebody starts it, without a picture. Only there does the whole running app come together.
[Collection("The real screen")]
public sealed class DemoStartTests
{
    /// Shows a window, so only where nobody looks.
    private sealed class OnGitHubAttribute : FactAttribute
    {
        public OnGitHubAttribute() { if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") Skip = "Shows a window, so it runs only on GitHub's PCs."; }
    }

    private delegate bool Look(nint window, nint more);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Look look, nint more);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder text, int most);

    private static List<string> Titles(int process)
    {
        List<string> found = [];
        EnumWindows((window, _) =>
        {
            var text = new StringBuilder(300);
            if (GetWindowThreadProcessId(window, out var its) != 0 && its == process && IsWindowVisible(window) && GetWindowText(window, text, 300) > 0) found.Add(text.ToString());
            return true;
        }, 0);
        return found;
    }

    [OnGitHub]
    public async Task The_demo_opens_its_window_and_stays()
    {
        var home = Directory.CreateTempSubdirectory("omnigraft demo ");
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "OmniGraft.exe"), "--demo") { UseShellExecute = false, RedirectStandardError = true };
        start.Environment["OMNIGRAFT_HOME"] = home.FullName;
        using var demo = Process.Start(start)!;
        var problem = demo.StandardError.ReadToEndAsync();
        try
        {
            List<string> titles = [];
            for (var i = 0; i < 120 && !demo.HasExited && titles.Count == 0; i++) { await Task.Delay(500); titles = Titles(demo.Id); }
            Assert.True(!demo.HasExited, demo.HasExited ? $"It ended with {demo.ExitCode}. {(await problem).ReplaceLineEndings(" ")}" : "");
            Assert.Contains("OmniGraft demo", titles);
            await Task.Delay(3000);
            Assert.False(demo.HasExited);
        }
        finally
        {
            if (!demo.HasExited) demo.Kill(entireProcessTree: true);
            await demo.WaitForExitAsync();
            home.Delete(recursive: true);
        }
    }
}
