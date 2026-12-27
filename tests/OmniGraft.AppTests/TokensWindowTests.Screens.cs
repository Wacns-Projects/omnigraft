using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// The screen on which the window opens. GitHub's PC has one, so these are made up, or two halves of that one.
public sealed partial class TokensWindowTests
{
    [Fact]
    public void Screens_to_open_on_have_names_and_a_chosen_one_that_is_gone_stays_in_the_list()
    {
        var (main, right, left) = (Made(0, 0, 1920, 1080) with { Id = "a" }, Made(1920, 0, 2560, 1440) with { Id = "b" }, Made(-1280, 0, 1280, 1024) with { Id = "c" });
        string[] Names(IReadOnlyList<ScreenNow> screens, ScreenSpot? chosen) => [.. WindowScreens.Choices(screens, chosen).Select(c => c.Value)];
        Assert.Equal(["Where it was last", "The main screen", "Screen 2, left, 1280 × 1024", "Screen 3, right, 2560 × 1440"], Names([main, right, left], null));
        Assert.Equal("Other screen, above, 1920 × 1080", Names([main, Made(0, -1080, 1920, 1080)], null)[2]);
        Assert.Equal("Other screen, below, 1920 × 1080", Names([main, Made(0, 1080, 1920, 1080)], null)[2]);

        var spot = EdgePlace.SpotOf(right);
        Assert.Equal("Screen 3, right, 2560 × 1440", WindowScreens.Chosen([main, right, left], spot).Value);
        // Unplugged. It isn't taken for the one that is there.
        Assert.Null(WindowScreens.For([main], spot));
        Assert.Equal(["Where it was last", "The main screen", "Chosen screen, not there now"], Names([main], spot));
        Assert.Equal(spot, WindowScreens.Chosen([main], spot).Key);
        // Back at the other side, and as the main one.
        var moved = right with { Whole = new(-2560, 0, 2560, 1440) };
        Assert.Equal(moved, WindowScreens.For([main, moved], spot));
        Assert.Equal("Chosen screen, now main", WindowScreens.Chosen([right, main], spot).Value);
        // The main screen is whichever it is then.
        Assert.Equal(right, WindowScreens.For([right, main], WindowScreens.Main));
        // Where Windows doesn't name the monitor, its place counts.
        var unnamed = Made(1920, 0, 1920, 1080);
        Assert.Equal(unnamed, WindowScreens.For([main, unnamed], EdgePlace.SpotOf(unnamed)));
        Assert.Null(WindowScreens.For([main], EdgePlace.SpotOf(unnamed)));
        Assert.Null(WindowScreens.For([main, right], null));
    }

    [Theory]
    [InlineData("""{"Left":0,"Top":0,"Id":"main"}""", true)]
    [InlineData("""{"Left":3200,"Top":720,"Id":"b"}""", true)]
    [InlineData("""{"Left":2000000000,"Top":0}""", false)]
    public void The_chosen_screen_is_read_again_and_a_wrong_one_is_left_out(string saved, bool counts)
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "settings.json"), $$"""{"OpenOn":{{saved}}}""");
            var spot = OmniGraft.App.Settings.Load(folder).OpenOn;
            Assert.Equal(counts, spot is not null);
            // Also the main screen is known again.
            Assert.Equal(saved.Contains("main"), spot == WindowScreens.Main);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void A_chosen_screen_changes_only_a_window_that_is_elsewhere()
    {
        var (main, right) = (Made(0, 0, 1920, 1080) with { Id = "a" }, Made(1920, 0, 2560, 1440, 1.5) with { Id = "b" });
        ScreenNow[] both = [main, right];
        WindowPlace Last(int x) => new(x, 100, 1000, 700) { On = (x < 1920 ? main : right).Name };
        Assert.Null(WindowScreens.Move(both, null, Last(50)));
        Assert.Null(WindowScreens.Move(both, WindowScreens.Main, Last(50)));
        Assert.Null(WindowScreens.Move([main], EdgePlace.SpotOf(right), Last(50)));
        var place = WindowScreens.Move(both, EdgePlace.SpotOf(right), Last(50) with { IsMaximized = true })!;
        // As large as it was, on a screen where Windows draws larger.
        Assert.Equal((1000d, 700d, 1.5, true, right.Name), (place.Width, place.Height, place.Scale, place.IsMaximized, place.On));
        Assert.Equal(new(1920 + (2560 - 1500) / 2, (1392 - 1050) / 2, 1500, 1050), place.Box);
        // Never larger than the screen.
        Assert.Equal(main.Area, WindowScreens.Middle(main, 5000, 5000).Box);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_window_that_was_minimized_comes_back_after_an_update_where_it_was(bool isMaximized) => OnWindowThread(() => WithText(1, async () =>
    {
        var middle = Area.Left + Area.Width / 2;
        var one = As(new(Area.Left, Area.Top, Area.Width / 2, Area.Height)) with { Id = "a" };
        var two = As(new(middle, Area.Top, Area.Width / 2, Area.Height)) with { Id = "b" };
        var model = await Demo();
        model.Settings.OpenOn = EdgePlace.SpotOf(two);
        model.Settings.WindowPlace = WindowScreens.Middle(one, MainWindow.Least.Width, MainWindow.Least.Height) with { IsMaximized = isMaximized };
        var window = Unshown(model);
        // The icon by the clock is there, too.
        var keeper = new WindowKeeper(window, model) { Screens = () => [one, two] };
        keeper.StandBy(asItWas: true);
        await Settle(window);
        Assert.Equal((WindowState.Minimized, true, true), (window.WindowState, window.IsVisible, window.ShowInTaskbar));
        keeper.Show();
        await Settle(window);
        Assert.Equal(isMaximized ? WindowState.Maximized : WindowState.Normal, window.WindowState);
        Assert.InRange(window.RestoreBounds.Left * one.Scale, one.Area.Left - 12, two.Area.Left - 1);
        window.Close();
    }));

    [Fact]
    public void The_window_opens_on_the_chosen_screen_each_time_and_elsewhere_while_that_is_gone() => OnWindowThread(() => WithText(1, async () =>
    {
        var middle = Area.Left + Area.Width / 2;
        var one = As(new(Area.Left, Area.Top, Area.Width / 2, Area.Height)) with { Id = "a" };
        var two = As(new(middle, Area.Top, Area.Width / 2, Area.Height)) with { Id = "b" };
        ScreenNow[] screens = [one, two];
        var model = await Demo();
        var window = Unshown(model);
        var keeper = new WindowKeeper(window, model) { Screens = () => screens };
        model.Settings.OpenOn = EdgePlace.SpotOf(two);
        // Also the first time of all.
        keeper.Show();
        await Settle(window);
        IsOn(two.Area, window);
        // It was moved away. From the taskbar it only comes back, and it isn't pulled away while it is in sight.
        void Away() => MoveWindow(new WindowInteropHelper(window).Handle, one.Area.Left, one.Area.Top, one.Area.Width, one.Area.Height, true);
        Away();
        keeper.Show();
        IsOn(one.Area, window);
        window.WindowState = WindowState.Minimized;
        keeper.Show();
        await Settle(window);
        IsOn(one.Area, window);
        // Closed, it opens anew.
        keeper.Close();
        keeper.Show();
        await Settle(window);
        IsOn(two.Area, window);
        // Also one that fills its screen.
        Away();
        window.WindowState = WindowState.Maximized;
        await Settle(window);
        keeper.Close();
        keeper.Show();
        await Settle(window);
        Assert.Equal(WindowState.Maximized, window.WindowState);
        Assert.InRange(window.RestoreBounds.Left * one.Scale, two.Area.Left - 12, two.Area.Right);
        window.WindowState = WindowState.Normal;
        // Left out of the taskbar, minimizing hides it. It still only comes back.
        Away();
        model.OutOfTaskbar = true;
        window.WindowState = WindowState.Minimized;
        await Settle(window);
        Assert.False(window.IsVisible);
        keeper.Show();
        await Settle(window);
        IsOn(one.Area, window);
        model.OutOfTaskbar = false;
        // Without that screen it stays on one that is there, and the choice stays too.
        Away();
        keeper.Close();
        screens = [one];
        keeper.Show();
        await Settle(window);
        IsOn(one.Area, window);
        Assert.Equal(EdgePlace.SpotOf(two), model.Settings.OpenOn);
        keeper.Close();
        screens = [one, two];
        // One that fills its screen fills the chosen one.
        window.Close();
        model.Settings.WindowPlace = model.Settings.WindowPlace! with { IsMaximized = true };
        window = Unshown(model);
        new WindowKeeper(window, model) { Screens = () => screens }.Show();
        await Settle(window);
        Assert.Equal(WindowState.Maximized, window.WindowState);
        Assert.InRange(window.RestoreBounds.Left * one.Scale, two.Area.Left - 12, two.Area.Right);
        window.Close();
    }));

    [Fact]
    public void Settings_offer_the_screens_and_keep_one_that_is_gone() => OnWindowThread(async () =>
    {
        var usual = MainModel.Screens;
        try
        {
            var (main, other) = (Made(0, 0, 1920, 1080) with { Id = "a" }, Made(1920, 0, 1920, 1080) with { Id = "b" });
            MainModel.Screens = () => [main];
            var model = await Demo();
            var window = new PageWindow(new SettingsPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
            window.Show();
            var page = (SettingsPage)window.Page;
            page.Choose(page.WindowsAndUpdates);
            await Settle(window);
            var box = page.OpenOnChoice;
            Assert.False(box.IsVisible);
            MainModel.Screens = () => [main, other];
            model.LookAtScreens();
            await Settle(window);
            Assert.Equal((true, 3, 0), (box.IsVisible, box.Items.Count, box.SelectedIndex));
            box.SelectedIndex = 2;
            Assert.Equal(EdgePlace.SpotOf(other), model.Settings.OpenOn);
            MainModel.Screens = () => [main];
            model.LookAtScreens();
            await Settle(window);
            Assert.Equal((true, 3, 2, EdgePlace.SpotOf(other)), (box.IsVisible, box.Items.Count, box.SelectedIndex, model.Settings.OpenOn));
            box.SelectedIndex = 1;
            Assert.Equal(WindowScreens.Main, model.Settings.OpenOn);
            box.SelectedIndex = 0;
            await Settle(window);
            // Not taken away from under the keyboard. It is gone the next time.
            Assert.Equal((null, true), (model.Settings.OpenOn, box.IsVisible));
            Assert.Contains(page.Find("monitor"), f => f.Setting.Name == "Screen the window opens on");
            window.Hide();
            window.Show();
            await Settle(window);
            Assert.False(box.IsVisible);
            Assert.DoesNotContain(page.Find("monitor"), f => f.Setting.Name == "Screen the window opens on");
            // Whichever is chosen can be read whole.
            MainModel.Screens = () => [main, Made(1920, 0, 3840, 2160) with { Id = "b" }, Made(0, -2160, 3840, 2160) with { Id = "c" }];
            model.LookAtScreens();
            await Settle(window);
            Assert.All([.. WindowScreens.Choices([main], EdgePlace.SpotOf(other)).Select(c => c.Value), .. WindowScreens.Choices([main], EdgePlace.SpotOf(main)).Select(c => c.Value), .. WindowScreens.Choices(MainModel.Screens(), null).Select(c => c.Value), .. EdgePlace.Choices([main, Made(1920, 0, 3840, 2160)]).Select(c => c.Value)], text =>
            {
                var its = new TextBlock { Text = text, FontFamily = box.FontFamily, FontSize = box.FontSize };
                its.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
                Assert.True(its.DesiredSize.Width <= box.ActualWidth - box.Padding.Left - 36, $"{text} needs {its.DesiredSize.Width} of {box.ActualWidth}, padding {box.Padding}");
            });
            window.Close();
        }
        finally { MainModel.Screens = usual; }
    });
}
