using System.Windows;
using System.Windows.Controls;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

public sealed class StoppedPageTests
{
    [Theory]
    [InlineData(1100, 640, true, true), InlineData(480, 640, true, false), InlineData(480, 900, true, true), InlineData(480, 380, false, false)]
    public void With_little_room_the_lines_go_below_the_chosen_session(int width, int height, bool stoppedAbove, bool leftAbove) => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var home = backend.Accounts().First(a => a.Name == "work");
        backend.Sessions = _ => [new(home, "a", AgentState.Idle, null) { Folder = @"C:\work\shop", Cache = new(AppTests.Now, TimeSpan.FromHours(1)) }];
        backend.CutOff.Add(StoppedModelTests.One(1) with { At = AppTests.Now.AddMinutes(-1) });
        backend.StillRunning.Add(LeftModelTests.One(1));
        var model = new AgentsModel(backend, backend.Accounts, () => AppTests.Now, default);
        var opened = new List<StoppedModel>();
        var page = new AgentsPage(model) { OpenStopped = opened.Add };
        var window = new PageWindow(page) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, Width = width, Height = height };
        // A window is never larger than the screen of the PC, but what is in it can be.
        (page.Width, page.Height) = (width, height);
        window.Show();
        await Until(window, () => page.StoppedPart.IsVisible && page.LeftPart.IsVisible && page.CacheText.Text.Length > 0);
        // On a slow PC the window can still be on its way to this size, and a narrower page has other places for the lines.
        await Until(window, () => page.IsBeside == width >= 760 && Math.Abs(page.ActualHeight - height) < 1);
        Assert.Equal((stoppedAbove, leftAbove), (page.StoppedPart.Parent == page.LeftHere, page.LeftPart.Parent == page.LeftHere));
        // Work that waits comes first wherever both are.
        if (stoppedAbove == leftAbove) Assert.Same(page.StoppedPart, ((Panel)page.StoppedPart.Parent).Children[0]);
        Assert.Equal("Its cached text runs out in 1 h 0 min, if you write nothing.", page.CacheText.Text);
        page.StoppedButton.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Same(model.Stopped, Assert.Single(opened));
        // The list can be reached while anything is in it, also when all were opened.
        model.Stopped.ChooseAll();
        await model.Stopped.ContinueAsync();
        await Until(window, () => page.StoppedText.Text.Contains("opened already"));
        Assert.True(page.StoppedButton.IsVisible);
        window.Close();
    });
}
