using System.Text.Json;
using System.Windows;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using Forms = System.Windows.Forms;

namespace OmniGraft.AppTests;

/// How the main window comes and goes.
public sealed partial class TokensWindowTests
{
    private static MainWindow Unshown(MainModel model) { var window = new MainWindow(model) { ShowInTaskbar = false }; return window; }
    private static ScreenBox Area => Forms.Screen.PrimaryScreen!.WorkingArea is var a ? new(a.Left, a.Top, a.Width, a.Height) : default;
    private static ScreenNow As(ScreenBox area) => new(area, ScreenNow.All()[0].Scale);
    private static ScreenBox BoxOf(Window window) { var r = At(window); return new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top); }
    private static void IsOn(ScreenBox area, Window window)
    {
        var r = At(window);
        // The part of the frame that can't be seen is 7 wide, before the scale of the screen counts.
        var unseen = (int)Math.Ceiling(7 * VisualDpi(window)) + 1;
        Assert.True(r.Left >= area.Left - unseen && r.Top >= area.Top && r.Right <= area.Right + unseen && r.Bottom <= area.Bottom + unseen, $"{r} in {area}");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2.25)]
    public void The_window_reopens_where_it_was_with_the_same_page(double scale) => OnWindowThread(() => WithText(scale, async () =>
    {
        var model = await Demo();
        var window = Unshown(model);
        var keeper = new WindowKeeper(window, model);
        // Never shown, so there is nothing to remember.
        keeper.Remember();
        Assert.Null(model.Settings.WindowPlace);
        keeper.Show();
        await Settle(window);
        window.Go(Place.Subscriptions);
        MoveWindow(new System.Windows.Interop.WindowInteropHelper(window).Handle, Area.Left + 30, Area.Top + 20, Area.Width - 60, Area.Height - 50, true);
        await Settle(window);
        var was = At(window);
        Assert.True(keeper.Close());
        Assert.False(window.IsVisible);
        Assert.Equal("Subscriptions", model.Settings.LastPage);
        // Shown again by the icon, it is still there.
        keeper.Show();
        Assert.Equal(was, At(window));
        window.Close();

        window = Unshown(model);
        window.ComeBackTo(model.Settings.LastPage);
        Assert.IsType<AccountsPage>(window.Page);
        new WindowKeeper(window, model).Show();
        await Settle(window);
        Assert.Equal(was, At(window));
        Assert.IsType<SubscriptionsPage>(window.Page);
        window.Close();
    }));

    [Theory]
    [InlineData(1)]
    [InlineData(2.25)]
    public void A_place_that_is_gone_or_too_big_ends_on_a_screen_that_is_there(double scale) => OnWindowThread(() => WithText(scale, async () =>
    {
        var model = await Demo();
        foreach (var place in new WindowPlace[] { new(Area.Right + 20_000, Area.Top - 9_000, 5_000, 5_000), new(Area.Right - 40, Area.Bottom - 40, 600, 500), new(-30_000, 100, 900, 600, IsMaximized: true) })
        {
            model.Settings.WindowPlace = place;
            var window = Unshown(model);
            new WindowKeeper(window, model).Show();
            await Settle(window);
            if (place.IsMaximized)
            {
                Assert.Equal(WindowState.Maximized, window.WindowState);
                window.WindowState = WindowState.Normal;
                await Settle(window);
            }
            IsOn(Area, window);
            window.Close();
        }
        // A screen smaller than the least size, with a taskbar at its left.
        var small = new ScreenBox(Area.Left + 70, Area.Top, 380, 330);
        model.Settings.WindowPlace = new(0, 0, 1180, 780);
        var tight = Unshown(model);
        new WindowKeeper(tight, model) { Screens = () => [As(small)] }.Show();
        await Settle(tight);
        IsOn(small, tight);
        tight.Close();
    }));

    [Fact]
    public void A_window_whose_screen_went_away_while_it_was_hidden_comes_back_on_another() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var window = Unshown(model);
        IReadOnlyList<ScreenNow> screens = [As(Area)];
        var keeper = new WindowKeeper(window, model) { Screens = () => screens };
        keeper.Show();
        await Settle(window);
        keeper.Close();
        var half = new ScreenBox(Area.Left, Area.Top, Area.Width / 2, Area.Height);
        MoveWindow(new System.Windows.Interop.WindowInteropHelper(window).Handle, Area.Left + Area.Width / 2, Area.Top, At(window).Right - At(window).Left, At(window).Bottom - At(window).Top, true);
        screens = [As(half)];
        keeper.Show();
        await Settle(window);
        IsOn(half, window);
        window.Close();
    });

    [Fact]
    public void A_window_in_the_taskbar_or_as_big_as_the_screen_keeps_the_place_it_goes_back_to() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var window = Unshown(model);
        var keeper = new WindowKeeper(window, model);
        keeper.Show();
        await Settle(window);
        keeper.Remember();
        var normal = model.Settings.WindowPlace!;
        window.WindowState = WindowState.Minimized;
        await Settle(window);
        keeper.Remember();
        Assert.Equal(normal, model.Settings.WindowPlace);
        keeper.Show();
        window.WindowState = WindowState.Maximized;
        await Settle(window);
        keeper.Remember();
        Assert.Equal(normal with { IsMaximized = true }, model.Settings.WindowPlace);
        window.WindowState = WindowState.Minimized;
        await Settle(window);
        keeper.Show();
        // As it was before it went to the taskbar.
        Assert.Equal(WindowState.Maximized, window.WindowState);
        window.Close();
    });

    [Fact]
    public void The_X_hides_ends_or_without_an_icon_only_goes_to_the_taskbar() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var window = Unshown(model);
        var hasIcon = true;
        var keeper = new WindowKeeper(window, model) { HasIcon = () => hasIcon };
        keeper.Show();
        Assert.Equal((true, false), (keeper.Close(), window.IsVisible));
        keeper.Show();
        hasIcon = false;
        Assert.Equal((true, true, WindowState.Minimized), (keeper.Close(), window.IsVisible, window.WindowState));
        hasIcon = true;
        keeper.Show();
        Assert.Equal(WindowState.Normal, window.WindowState);
        model.QuitOnClose = true;
        Assert.False(keeper.Close());
        // What was open is known at the next start.
        Assert.NotNull(model.Settings.WindowPlace);
        window.Close();
    });

    [Fact]
    public void A_hidden_window_whose_icon_is_gone_for_two_minutes_shows_in_the_taskbar() => OnWindowThread(async () =>
    {
        var model = await Demo();
        model.Settings.WindowPlace = new(Area.Left, Area.Top, 700, 500, IsMaximized: true);
        var window = Unshown(model);
        var hasIcon = false;
        var keeper = new WindowKeeper(window, model) { HasIcon = () => hasIcon };
        keeper.LookForIcon();
        hasIcon = true;
        keeper.LookForIcon();
        hasIcon = false;
        keeper.LookForIcon();
        Assert.False(window.IsVisible);
        keeper.LookForIcon();
        Assert.Equal((true, WindowState.Minimized), (window.IsVisible, window.WindowState));
        // From there it opens as it was the last time, also with a click on its button, which only Windows sees.
        SendMessage(new System.Windows.Interop.WindowInteropHelper(window).Handle, 0x0112, 0xF120, 0); // SC_RESTORE
        await Settle(window);
        Assert.Equal(WindowState.Maximized, window.WindowState);
        keeper.Remember();
        Assert.True(model.Settings.WindowPlace!.IsMaximized);
        window.WindowState = WindowState.Minimized;
        keeper.Show();
        Assert.Equal(WindowState.Maximized, window.WindowState);
        window.Close();
    });

    /// The main one at twice the size, and a smaller one left of it, or the other way round.
    private static readonly ScreenNow Large = new(new(0, 0, 3840, 2100), 2) { Whole = new(0, 0, 3840, 2160) }, AtLeft = new(new(-1920, 0, 1920, 1040), 1) { Whole = new(-1920, 0, 1920, 1080) };

    private static async Task<(ScreenBox Place, WindowKeeper Keeper, MainWindow Window)> Reopen(WindowPlace place, Func<IReadOnlyList<ScreenNow>> screens)
    {
        var model = await Demo();
        model.Settings.WindowPlace = place;
        var window = Unshown(model);
        LetGrow(window);
        var keeper = new WindowKeeper(window, model) { Screens = screens };
        keeper.Show();
        await Settle(window);
        return (BoxOf(window), keeper, window);
    }

    [Theory]
    // Wholly on the left one, over both, and beyond an edge.
    [InlineData(-1400, 100, 1180, 780, 1)]
    [InlineData(-700, 60, 1500, 800, 1)]
    [InlineData(3000, 1700, 700, 500, 2)]
    [InlineData(-2300, 500, 900, 700, 1)]
    public void A_window_whose_screens_are_as_they_were_stays_exactly_where_it_was(int left, int top, double width, double height, double scale) => OnWindowThread(async () =>
    {
        IReadOnlyList<ScreenNow> screens = [Large, AtLeft];
        var place = new WindowPlace(left, top, width, height) { Scale = scale };
        place = place with { On = string.Join(';', screens.Where(s => s.Whole.And(place.Box) is { Width: > 0, Height: > 0 }).Select(s => s.Name)) };
        var (box, keeper, window) = await Reopen(place, () => screens);
        Assert.Equal(place.Box, box);
        // Another one that it isn't on makes no difference.
        screens = [.. screens, new(new(9000, 0, 1920, 1080), 1)];
        foreach (var away in new Action[] { () => keeper.Close(), () => window.WindowState = WindowState.Minimized })
        {
            away();
            keeper.Show();
            await Settle(window);
            Assert.Equal(place.Box, BoxOf(window));
        }
        window.Close();
    });

    [Fact]
    public void A_window_whose_screen_changed_goes_wholly_on_the_one_that_has_most_of_its_real_pixels() => OnWindowThread(async () =>
    {
        // Saved at twice the size, most of it was on the right one. Counted without the scale, it would be the left one.
        ScreenNow big = new(new(-3840, 0, 3840, 2100), 2), main = new(new(0, 0, 1920, 1040), 1);
        var (box, _, window) = await Reopen(new(-600, 100, 900, 700) { Scale = 2, On = "gone" }, () => [main, big]);
        IsWithin(main, box);
        Assert.Equal((900, 700), (box.Width, box.Height));
        window.Close();
        // The same screens, but the left one is drawn larger now.
        var larger = AtLeft with { Scale = 1.25 };
        (box, _, window) = await Reopen(new(-1400, 100, 1180, 780) { On = AtLeft.Name }, () => [Large, larger]);
        IsWithin(larger, box);
        Assert.Equal((1475, 975), (box.Width, box.Height));
        window.Close();
        // Its title bar is under the taskbar at the top, which came there meanwhile.
        var covered = AtLeft with { Area = new(-1920, 300, 1920, 780) };
        (box, _, window) = await Reopen(new(-1400, 0, 800, 600) { On = AtLeft.Name }, () => [Large, covered]);
        Assert.Equal(new(-1400, 300, 800, 600), box);
        window.Close();

        static void IsWithin(ScreenNow screen, ScreenBox box) =>
            Assert.True(box.Left >= screen.Area.Left - 16 && box.Top >= screen.Area.Top && box.Right <= screen.Area.Right + 16 && box.Bottom <= screen.Area.Bottom + 16, $"{box} on {screen}");
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_X_does_not_end_an_update_that_is_being_prepared(bool fails) => OnWindowThread(async () =>
    {
        using var goOn = new ManualResetEventSlim();
        var backend = new FakeBackend { NewVersion = "9.0.0", Preparing = () => goOn.Wait(TimeSpan.FromSeconds(20)), InstallProblem = fails ? new GraftException("Finish there.") : null };
        var model = new MainModel(backend) { QuitOnClose = true };
        var ready = 0;
        model.ReadyToUpdate += () => ready++;
        await model.LoadAsync();
        await model.CheckForUpdateAsync();
        var window = Unshown(model);
        var keeper = new WindowKeeper(window, model);
        keeper.Show();
        var update = model.UpdateAsync();
        Assert.Equal((true, false), (keeper.Close(), window.IsVisible));
        goOn.Set();
        await update;
        Assert.Equal((fails, fails ? 0 : 1), (window.IsVisible, ready));
        if (fails) Assert.Equal("Finish there.", model.UpdateStatus);
        // Without an update it ends as before.
        Assert.False(keeper.Close());
        window.Close();
    });

    [Theory]
    [InlineData(null)]
    [InlineData("9.1.0")]
    public void The_window_comes_back_when_the_update_it_was_closed_for_is_not_installed(string? now) => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { NewVersion = "9.0.0" };
        var model = new MainModel(backend) { QuitOnClose = true };
        await model.LoadAsync();
        await model.CheckForUpdateAsync();
        var window = Unshown(model);
        var keeper = new WindowKeeper(window, model);
        keeper.Show();
        backend.CheckAnswer = new();
        var update = model.UpdateAsync();
        Assert.Equal((true, false), (keeper.Close(), window.IsVisible));
        backend.CheckAnswer.SetResult(now);
        await update.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal((true, false), (window.IsVisible, backend.Installing));
        window.Close();
    });

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void Only_a_start_by_Windows_can_be_hidden(bool byWindows, bool chosen, bool shows) => Assert.Equal(shows, WindowKeeper.ShowsAtStart(byWindows, new() { ShowAtSignIn = chosen }));

    [Fact]
    public void A_click_on_the_icon_opens_the_panel_or_the_window() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var shows = 0;
        var panel = new TrayPanel(model, () => { });
        using (var tray = new Tray(model, () => shows++, panel, () => { }))
        {
            Assert.False(panel.IsVisible);
            tray.Press();
            tray.Click();
            Assert.Equal((true, 0), (panel.IsVisible, shows));
            tray.Press();
            tray.Click();
            Assert.False(panel.IsVisible);
            model.ClickOpensWindow = true;
            tray.Press();
            tray.Click();
            Assert.Equal((false, 1), (panel.IsVisible, shows));
        }
        panel.Close();
    });

    [Fact]
    public void The_page_of_the_last_time_gives_way_to_where_the_person_goes() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        var window = Unshown(model);
        window.ComeBackTo("Usage");
        window.Show();
        Assert.Equal(("Usage", true), (window.PageNow, window.Page is AccountsPage));
        window.Go(Place.Settings);
        await model.LoadAsync();
        await Settle(window);
        Assert.IsType<SettingsPage>(window.Page);
        window.ComeBackTo("A page of a newer version");
        Assert.IsType<SettingsPage>(window.Page);
        window.Close();
    });

    [Fact]
    public void The_choices_about_the_window_stand_in_Settings_and_change_nothing_by_themselves() => OnWindowThread(async () =>
    {
        var (window, page, model) = await Settings(make: m => { var p = new SettingsPage(m); p.Choose(p.WindowsAndUpdates); return p; });
        Assert.Equal(("Keep running by the clock", "The panel with your limits", "Only the icon by the clock"), (page.CloseChoice.Text, page.ClickChoice.Text, page.StartChoice.Text));
        Assert.Equal((false, false, false), (model.QuitOnClose, model.ClickOpensWindow, model.ShowAtSignIn));
        Assert.Equal(model.StartsWithWindows, page.StartChoice.IsEnabled);
        (page.CloseChoice.SelectedIndex, page.ClickChoice.SelectedIndex, page.StartChoice.SelectedIndex) = (1, 1, 1);
        Assert.Equal((true, true, true), (model.Settings.QuitOnClose, model.Settings.ClickOpensWindow, model.Settings.ShowAtSignIn));
        window.Close();
    });
}

public sealed class ListedAgainTests
{
    private static async Task<MainModel> Load(FakeBackend backend)
    {
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        return model;
    }

    private static async Task InFolder(Func<string, Task> work)
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try { await work(folder); } finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public Task The_list_starts_with_the_same_filter_and_without_the_search() => InFolder(async folder =>
    {
        var backend = new FakeBackend { SettingsIn = folder };
        var first = await Load(backend);
        Assert.Equal("All", first.Shown);
        first.Search = "work";
        first.Filter = Filter.Open;
        var again = await Load(backend);
        Assert.Equal(("Open", ""), (again.Shown, again.Search));
        // The person's own choice is kept, also after the list is read again.
        again.ShowAll();
        await again.LoadAsync();
        Assert.Equal(("All", "All"), (again.Shown, (await Load(backend)).Shown));
        // No account has it any more.
        var gone = Settings.Load(folder);
        gone.Listed = "#gone";
        gone.Save(folder);
        Assert.Equal("All", (await Load(backend)).Shown);
    });

    [Fact]
    public async Task A_tag_comes_back_as_well()
    {
        var saved = new MainModel(new DemoBackend());
        await saved.LoadAsync();
        var tag = saved.Rows.SelectMany(r => r.Tags).First();
        var model = new MainModel(new DemoBackend());
        model.Settings.Listed = "#" + tag;
        await model.LoadAsync();
        Assert.Equal(tag, model.Tag);
    }

    private sealed class TaggedBackend(string folder) : DemoBackend, IBackend
    {
        Settings IBackend.LoadSettings() => Settings.Load(folder);
        void IBackend.SaveSettings(Settings changed) => changed.Save(folder);
        public bool IsBroken { get; set; }
        IReadOnlyList<string> IBackend.TagsOf(Account account) => IsBroken ? throw new GraftException("The tags can’t be read.") : TagsOf(account);
        public void Tag(string tag) { var one = Accounts().First(a => a.Name == "research"); Describe(one, tag, "", false, null, []); }
    }

    [Fact]
    public Task A_tag_that_nobody_has_any_more_is_forgotten_in_the_file_as_well() => InFolder(async folder =>
    {
        var backend = new TaggedBackend(folder);
        backend.Tag("Harbour");
        var model = new MainModel(backend);
        await model.LoadAsync();
        model.Shown = "#Harbour";
        Assert.Equal("#Harbour", Settings.Load(folder).Listed);
        // When the tags can't be read, the accounts come without them.
        backend.Tag("");
        backend.IsBroken = true;
        await model.LoadAsync();
        Assert.Equal(("All", "#Harbour"), (model.Shown, Settings.Load(folder).Listed));
        backend.IsBroken = false;
        backend.Tag("Harbour");
        model = new(backend);
        await model.LoadAsync();
        Assert.Equal("#Harbour", model.Shown);
        backend.Tag("");
        await model.LoadAsync();
        Assert.Equal(("All", "All"), (model.Shown, Settings.Load(folder).Listed));
        backend.Tag("Harbour");
        var again = new MainModel(backend);
        await again.LoadAsync();
        Assert.Equal("All", again.Shown);
    });

    /// As 0.7.1 wrote it.
    private const string Older = """{ "AlertBelow": 20, "ToldAboutTray": true, "Theme": "Dark", "Layout": "Lines", "TrayShows": "", "UsageKey": "Ctrl+Alt+U", "ShowMini": false, "MiniPlace": { "Left": 10, "Top": 20, "Width": 300, "Height": 0 } }""";

    [Fact]
    public Task Settings_of_0_7_1_load_and_it_can_read_what_is_saved_now() => InFolder(folder =>
    {
        var file = Path.Combine(folder, "settings.json");
        File.WriteAllText(file, Older);
        var settings = Settings.Load(folder);
        Assert.Equal((false, false, false, null, "", "All"), (settings.QuitOnClose, settings.ClickOpensWindow, settings.ShowAtSignIn, settings.WindowPlace, settings.LastPage, settings.Listed));
        (settings.QuitOnClose, settings.ClickOpensWindow, settings.ShowAtSignIn, settings.WindowPlace, settings.LastPage, settings.Listed) = (true, true, true, new(-5, 6, 900, 700, true), "Usage", "#Berlin");
        settings.Save(folder);
        using var was = JsonDocument.Parse(Older);
        using var now = JsonDocument.Parse(File.ReadAllText(file));
        foreach (var old in was.RootElement.EnumerateObject()) Assert.True(JsonElement.DeepEquals(old.Value, now.RootElement.GetProperty(old.Name)), old.Name);
        var read = Settings.Load(folder);
        Assert.Equal((true, true, true, new WindowPlace(-5, 6, 900, 700, true), "Usage", "#Berlin"), (read.QuitOnClose, read.ClickOpensWindow, read.ShowAtSignIn, read.WindowPlace, read.LastPage, read.Listed));
        // Something else than a place or a filter costs only itself.
        File.WriteAllText(file, """{ "WindowPlace": { "Left": 0, "Top": 0, "Width": -4, "Height": 1e9 }, "Listed": "7", "LastPage": null, "QuitOnClose": true }""");
        read = Settings.Load(folder);
        Assert.Equal((null, "All", "", true), (read.WindowPlace, read.Listed, read.LastPage, read.QuitOnClose));
        return Task.CompletedTask;
    });
}
