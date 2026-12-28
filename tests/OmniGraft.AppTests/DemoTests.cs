using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

/// What a demo is beside the real OmniGraft: marked wherever it shows limits, and quick to end.
public sealed partial class TokensWindowTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DemoScene_is_marked_in_the_panel_the_mini_window_and_the_rings(bool isDemo) => OnWindowThread(async () =>
    {
        var model = await GuideOf(isDemo ? DemoScenes.Backend(DemoScenes.Of("used-up")!) : new DemoBackend());
        bool Says(DependencyObject part) => Inside<TextBlock>(part).Any(t => t.IsVisible && t.Text.StartsWith("Demo"));
        foreach (var window in new Window[] { new TrayPanel(model, () => { }), new MiniWindow(model) })
        {
            (window.Left, window.Top, window.WindowStartupLocation, window.ShowActivated) = (-20_000, 0, WindowStartupLocation.Manual, false);
            window.Show();
            await Settle(window);
            Assert.Equal((window.GetType(), isDemo), (window.GetType(), Says(window)));
            // The first thing a screen reader reads.
            Assert.Equal((window.GetType(), isDemo), (window.GetType(), window.Title.Contains("demo")));
            window.Close();
        }
        await WithEdge(await AtEdge(model), async window =>
        {
            window.ShowDetails(window.CellAt(0)!);
            await Settle(window);
            Assert.Equal(isDemo, Inside<TextBlock>(Part<Border>(window, "Card")).Any(t => t.IsVisible && t.Text.StartsWith("Demo")));
            Assert.All(window.Lines, l => Assert.Equal(isDemo, l.Ring.Spoken.StartsWith("Demo. ")));
            Assert.Equal(isDemo, AutomationProperties.GetName(window.CellAt(0)!).StartsWith("Demo. "));
        });
    });

    private static async Task<DemoProcess> StartDemo(string root)
    {
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "OmniGraft.exe")) { UseShellExecute = false };
        start.Environment["OMNIGRAFT_HOME"] = root;
        foreach (var option in DemoScenes.Options(DemoScenes.Of("first")!, Theme.Light, 1)) start.ArgumentList.Add(option);
        var demo = DemoProcess.Start(start)!;
        for (var i = 0; demo.Process.MainWindowHandle == 0; i++) { Assert.False(demo.Process.HasExited || i > 300, "No window came."); await Task.Delay(100); demo.Process.Refresh(); }
        return demo;
    }

    /// The real program, so only on a PC of GitHub. A demo that is killed leaves its icon by the clock.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DemoScene_ends_by_itself_when_asked_also_with_a_dialog_open(bool hasDialog)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") is null) return;
        var root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        using var demo = await StartDemo(root);
        try
        {
            if (hasDialog)
            {
                AutomationElement? add = null;
                for (var i = 0; add is null; i++)
                {
                    Assert.True(i < 100, "No button came.");
                    await Task.Delay(200);
                    add = AutomationElement.FromHandle(demo.Process.MainWindowHandle).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "Add account…"));
                }
                ((InvokePattern)add.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                for (var i = 0; IsWindowEnabled(demo.Process.MainWindowHandle); i++) { Assert.True(i < 100, "No dialog came."); await Task.Delay(100); }
            }
            var waited = Stopwatch.StartNew();
            var byItself = demo.End(TimeSpan.FromSeconds(20));
            Assert.True(byItself, "It was killed.");
            Assert.True(demo.Process.HasExited);
            Assert.Equal(0, demo.Process.ExitCode);
            Assert.InRange(waited.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(10));
            Assert.Empty(Directory.EnumerateFileSystemEntries(root));
        }
        finally { if (!demo.Process.HasExited) demo.Process.Kill(); Directory.Delete(root, true); }
    }

    /// One that can't answer any more must not hold up the real one.
    [Fact]
    public void DemoScene_that_does_not_answer_is_ended_after_a_wait()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") is null) return;
        using var other = DemoProcess.Start(new("ping", "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;
        Assert.False(other.End(TimeSpan.FromSeconds(1)));
        Assert.True(other.Process.HasExited);
    }
}
