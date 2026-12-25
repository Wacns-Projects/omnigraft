using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using Forms = System.Windows.Forms;

namespace OmniGraft.AppTests;

/// The mini window as rings at the edge of the screen.
public sealed partial class TokensWindowTests
{
    private static async Task<MainModel> AtEdge(MainModel? model = null, MiniForm form = MiniForm.RightEdge)
    {
        model ??= await Demo();
        model.MiniForm = form;
        return model;
    }

    /// Without other programs, whatever this PC shows.
    private static async Task WithEdge(MainModel model, Func<EdgeWindow, Task> work, Action<AccountRow?>? show = null, Action? choose = null)
    {
        var (fills, screens) = (FullScreen.Fills, MainModel.Screens);
        FullScreen.Fills = _ => false;
        var window = new EdgeWindow(model, show, choose);
        try
        {
            window.Open();
            await Settle(window);
            await work(window);
        }
        finally { window.Close(); (FullScreen.Fills, MainModel.Screens) = (fills, screens); }
    }

    private static T Part<T>(EdgeWindow window, string name) => (T)window.FindName(name);
    private static Popup DetailsOf(EdgeWindow window) => Part<Popup>(window, "Details");
    private static void Click(ButtonBase button) => button.RaiseEvent(new(ButtonBase.ClickEvent));
    private static AccountRow RowOf(MainModel model, string name) => model.Rows.Single(r => MiniLimits.NameOf(r) == name);
    private static EdgeRing RingOf(MainModel model, string name) => EdgeRings.Of(model).Single(r => r.Name == name);

    [Fact]
    public void Edge_rings_tell_low_used_up_old_and_unknown_figures_apart_without_their_colour() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var low = RingOf(model, "Claude work");
        Assert.Equal((RingState.Low, "6%", "\uE7BA"), (low.State, low.Figure, low.Sign));
        // Its lowest limit is the ring, and the first of the details.
        Assert.Equal(["5-hour", "Weekly"], low.Limits.Select(l => l.Name));
        Assert.Equal(["Weekly", "5-hour", "Fable weekly"], RingOf(model, "Claude default").Limits.Select(l => l.Name));
        Assert.Equal((RingState.Fine, "58%", ""), (RingOf(model, "Claude default").State, RingOf(model, "Claude default").Figure, RingOf(model, "Claude default").Sign));
        var unknown = RingOf(model, "ChatGPT work");
        Assert.Equal((RingState.Unknown, "?", 0, 0), (unknown.State, unknown.Figure, unknown.Arc, unknown.Limits.Count));
        Assert.StartsWith("ChatGPT didn't answer.", unknown.Note);
        // Signed out, and listed at another entry.
        Assert.DoesNotContain(EdgeRings.Of(model), r => r.Name is "ChatGPT research" or "ChatGPT laptop");

        RowOf(model, "Claude work").Restored = true;
        var old = RingOf(model, "Claude work");
        Assert.Equal((RingState.Old, "6%", "\uE823"), (old.State, old.Figure, old.Sign));
        Assert.Contains("As of", old.Note);
        Assert.Contains("As of", old.Spoken);

        // Stopped by the service, with something left of its limits.
        RowOf(model, "Claude default").Stopped = "The service has stopped this account.";
        var stopped = RingOf(model, "Claude default");
        Assert.Equal((RingState.UsedUp, "Used up", 0), (stopped.State, stopped.Figure, stopped.Arc));
        Assert.Contains("Used up", stopped.Spoken);
        model.ShowUsed = true;
        Assert.Equal(("Used up", 100), (RingOf(model, "Claude default").Figure, RingOf(model, "Claude default").Arc));
        Assert.Equal("94%", RingOf(model, "Claude work").Figure);
        // Old figures say nothing about now, not even that nothing is left.
        RowOf(model, "Claude default").Restored = true;
        Assert.Equal(RingState.Old, RingOf(model, "Claude default").State);
    });

    [Fact]
    public void Edge_ring_shows_the_lowest_of_the_limits_that_were_chosen() => OnWindowThread(async () =>
    {
        var model = await Demo();
        model.MiniLimits = MiniLimits.Choices(model).Where(c => c.Account == "Claude work" && c.Name == "Weekly" || c.Account == "Claude studio").Select(c => c.Limit).ToList();
        Assert.Equal([("Claude work", "41%"), ("Claude studio", "83%")], EdgeRings.Of(model).Select(r => (r.Name, r.Figure)));
        Assert.Equal(["Weekly", "5-hour"], RingOf(model, "Claude work").Limits.Select(l => l.Name));
    });

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.3, 4)]
    [InlineData(50, 50)]
    [InlineData(99.6, 96)]
    [InlineData(100, 100)]
    public void Edge_ring_is_only_empty_or_full_when_that_is_so(double bar, double arc) =>
        Assert.Equal(arc, new EdgeRing("", null, "", null, "", RingState.Fine, bar, "", [], "", "", false).Arc);

    private static ScreenNow Made(int left, int top, int width, int height, double scale = 1, int taskbarLeft = 0, int taskbarBottom = 48) =>
        new(new(left + taskbarLeft, top, width - taskbarLeft, height - taskbarBottom), scale) { Whole = new(left, top, width, height) };

    [Fact]
    public void Edge_panel_stands_beside_the_taskbar_and_on_the_nearest_screen_while_its_own_is_gone()
    {
        var (main, other) = (Made(0, 0, 1920, 1080), Made(1920, -200, 2560, 1440, 1.5));
        Assert.Equal((0, 366), EdgePlace.At(main, false, 64, 300));
        Assert.Equal((1856, 366), EdgePlace.At(main, true, 64, 300));
        // A taskbar at that edge.
        Assert.Equal(60, EdgePlace.At(Made(0, 0, 1920, 1080, taskbarLeft: 60, taskbarBottom: 0), false, 64, 300).Left);
        // Higher than the screen, it begins at the top.
        Assert.Equal(0, EdgePlace.At(main, false, 64, 3000).Top);
        Assert.Equal(1392 / 1.5 - 24, EdgePlace.MostHeight(other));

        var spot = EdgePlace.SpotOf(other);
        Assert.Equal(other, EdgePlace.ScreenFor([main, other], spot));
        Assert.Equal(main, EdgePlace.ScreenFor([main, other], null));
        // Unplugged, back, and back with another resolution and scale.
        Assert.Equal(main, EdgePlace.ScreenFor([main], spot));
        var smaller = Made(1920, 0, 1920, 1080, 1.25);
        Assert.Equal(smaller, EdgePlace.ScreenFor([main, smaller], spot));
        Assert.Equal(["The main screen", "The other screen"], EdgePlace.Choices([main, other]).Select(c => c.Value));
        Assert.Equal(["The main screen", "Screen 2, 1280 × 1024", "Screen 3, 2560 × 1440"], EdgePlace.Choices([main, other, Made(-1280, 0, 1280, 1024)]).Select(c => c.Value));
    }

    [Fact]
    public void Edge_choice_of_a_screen_stays_while_that_screen_is_gone() => OnWindowThread(async () =>
    {
        var usual = MainModel.Screens;
        try
        {
            var model = await AtEdge();
            var (main, other) = (Made(0, 0, 1920, 1080), Made(1920, 0, 1920, 1080));
            MainModel.Screens = () => [main];
            Assert.False(model.OffersMiniScreen);
            MainModel.Screens = () => [main, other];
            Assert.True(model.OffersMiniScreen);
            Assert.Equal(model.MiniScreens[0], model.MiniScreen);
            model.MiniScreen = model.MiniScreens[1];
            var spot = model.Settings.MiniScreen;
            Assert.Equal((EdgePlace.SpotOf(other), model.MiniScreens[1]), (spot, model.MiniScreen));
            MainModel.Screens = () => [main];
            Assert.Equal(model.MiniScreens[0], model.MiniScreen);
            // A list that is filled anew.
            model.MiniScreen = null;
            model.MiniScreen = model.MiniScreens[0];
            Assert.Equal(spot, model.Settings.MiniScreen);
            MainModel.Screens = () => [main, other];
            model.MiniScreen = model.MiniScreens[0];
            Assert.Null(model.Settings.MiniScreen);
            model.MiniForm = MiniForm.Window;
            Assert.False(model.OffersMiniScreen);
        }
        finally { MainModel.Screens = usual; }
    });

    [Fact]
    public void Edge_panel_sees_whether_a_program_fills_its_screen()
    {
        ScreenBox screen = new(0, 0, 1920, 1080), beside = new(1920, 0, 1920, 1080);
        OtherWindow film = new(screen, false, false), normal = new(new(200, 200, 900, 700), true, false), maximized = new(new(-8, -8, 1936, 1096), true, true), elsewhere = new(beside, false, false);
        Assert.True(FullScreen.FillsNow([film, normal], screen));
        // Somebody works on the other screen meanwhile.
        Assert.True(FullScreen.FillsNow([new(new(2000, 100, 800, 600), true, false), film], screen));
        Assert.False(FullScreen.FillsNow([normal, film], screen));
        Assert.False(FullScreen.FillsNow([maximized, film], screen));
        Assert.False(FullScreen.FillsNow([elsewhere, normal], screen));
        Assert.False(FullScreen.FillsNow([], screen));
        // A borderless game that is maximized.
        Assert.True(FullScreen.FillsNow([film with { IsMaximized = true }], screen));
        // A small window that stays on top says nothing about what is behind it. An ordinary one is where the person works.
        var corner = new OtherWindow(new(1400, 700, 480, 320), true, false, StaysOnTop: true);
        Assert.True(FullScreen.FillsNow([corner, film], screen));
        Assert.False(FullScreen.FillsNow([corner, normal, film], screen));
        Assert.False(FullScreen.FillsNow([maximized with { StaysOnTop = true }, film], screen));
        // Some programs keep a window that nobody sees.
        Assert.True(FullScreen.FillsNow([new(new(0, 0, 1, 1), false, false), film], screen));
    }

    [Fact]
    public void Edge_panel_counts_our_own_windows_like_those_of_any_program() => OnWindowThread(async () =>
    {
        Window Shown(double left, double width, double height, bool film, bool onTop = false)
        {
            var window = new Window { Left = left, Top = 100, Width = width, Height = height, WindowStyle = film ? WindowStyle.None : WindowStyle.SingleBorderWindow, ResizeMode = ResizeMode.NoResize, Topmost = onTop, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
            window.Show();
            return window;
        }
        // Far from every screen, where nothing else is either.
        List<Window> all = [Shown(-28_000, 800, 600, true)];
        try
        {
            await Settle(all[0]);
            var at = At(all[0]);
            ScreenBox screen = new(at.Left, at.Top, at.Right - at.Left, at.Bottom - at.Top);
            Assert.True(FullScreen.Fills(screen));
            all.Add(Shown(-27_900, 200, 150, false, onTop: true));
            await Settle(all[1]);
            Assert.True(FullScreen.Fills(screen));
            all.Add(Shown(-27_900, 400, 300, false));
            await Settle(all[2]);
            Assert.False(FullScreen.Fills(screen));
        }
        finally { all.ForEach(w => w.Close()); }
    });

    [Fact]
    public void Edge_choice_of_a_screen_follows_the_monitor_and_not_its_place()
    {
        var (main, other) = (Made(0, 0, 1920, 1080) with { Id = "one" }, Made(1920, 0, 1920, 1080) with { Id = "two" });
        var spot = EdgePlace.SpotOf(other);
        var moved = Made(-1920, 0, 1920, 1080) with { Id = "two" };
        Assert.Equal(moved, EdgePlace.ScreenFor([main, moved], spot));
        // Another one came to that place.
        Assert.Equal(moved, EdgePlace.ScreenFor([main, other with { Id = "three" }, moved], spot));
        // Not found, or chosen before that was kept: by its place.
        Assert.Equal(other with { Id = "three" }, EdgePlace.ScreenFor([main, other with { Id = "three" }], spot));
        Assert.Equal(other, EdgePlace.ScreenFor([main, moved with { Id = "" }, other], new(2880, 540)));
        // Windows tells it as the path of the monitor, and nothing while there is none, such as when it is off.
        Assert.Matches(@"^(\\\\\?\\.+)?$", ScreenNow.IdOf(Forms.Screen.PrimaryScreen!.DeviceName));

        var folder = Directory.CreateTempSubdirectory("omnigraft-edge-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "settings.json"), """{"MiniScreen": {"Left": 2880, "Top": 540}}""");
            Assert.Equal(new ScreenSpot(2880, 540), OmniGraft.App.Settings.Load(folder).MiniScreen);
            File.WriteAllText(Path.Combine(folder, "settings.json"), $$"""{"MiniScreen": {{System.Text.Json.JsonSerializer.Serialize(spot)}}}""");
            Assert.Equal(spot, OmniGraft.App.Settings.Load(folder).MiniScreen);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(true, 2.25)]
    public void Edge_panel_stands_at_its_edge_without_taking_the_keyboard(bool right, double scale) => OnWindowThread(() => WithText(scale, async () =>
    {
        var form = right ? MiniForm.RightEdge : MiniForm.LeftEdge;
        var model = await AtEdge(form: form);
        await WithEdge(model, async window =>
        {
            var area = Forms.Screen.PrimaryScreen!.WorkingArea;
            void IsAtEdge()
            {
                var at = At(window);
                Assert.Equal(model.MiniForm == MiniForm.LeftEdge ? area.Left : area.Right, model.MiniForm == MiniForm.LeftEdge ? at.Left : at.Right);
                Assert.True(at.Top >= area.Top && at.Bottom <= area.Bottom, $"{at} in {area}");
            }
            IsAtEdge();
            Assert.Equal((false, false, true, false), (window.ShowActivated, window.IsActive, window.Topmost, window.ShowInTaskbar));
            var handle = new WindowInteropHelper(window).Handle;
            Assert.Equal(0x08000080, GetWindowLong(handle, -20) & 0x08000080);
            // A click on it: MA_NOACTIVATE.
            Assert.Equal(3, SendMessage(handle, 0x21, 0, 0));
            Assert.All(Inside<Button>(window), b => Assert.False(b.Focusable));

            // Moved by Windows, it goes back.
            MoveWindow(handle, area.Left + 300, area.Top, 80, 300, true);
            window.Look();
            await Settle(window);
            IsAtEdge();
            // The other edge.
            model.MiniForm = form == MiniForm.LeftEdge ? MiniForm.RightEdge : MiniForm.LeftEdge;
            await Settle(window);
            IsAtEdge();
        });
    }));

    [Fact]
    public void Edge_panel_goes_while_a_program_fills_the_screen() => OnWindowThread(async () => await WithEdge(await AtEdge(), async window =>
    {
        ScreenBox? asked = null;
        window.ShowDetails(window.CellAt(0)!);
        FullScreen.Fills = screen => { asked = screen; return true; };
        window.Look();
        Assert.Equal((false, false), (window.IsVisible, DetailsOf(window).IsOpen));
        Assert.Equal(MainModel.Screens()[0].Whole, asked);
        FullScreen.Fills = _ => false;
        window.Look();
        await Settle(window);
        Assert.Equal((true, false), (window.IsVisible, window.IsActive));
    }));

    [Fact]
    public void Edge_panel_and_small_window_are_never_there_together() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var fills = FullScreen.Fills;
        FullScreen.Fills = _ => false;
        var quitting = false;
        static List<Window> Open() => HwndSource.CurrentSources.Cast<PresentationSource>().Select(s => s.RootVisual).Where(v => v is MiniWindow or EdgeWindow).Cast<Window>().Where(w => w.IsVisible).ToList();
        try
        {
            MiniWindow.Follow(model, () => quitting);
            model.MiniForm = MiniForm.LeftEdge;
            Assert.Empty(Open());
            model.ShowMini = true;
            var edge = Assert.IsType<EdgeWindow>(Assert.Single(Open()));
            Assert.NotNull(model.GoToRings);
            // The other edge is the same panel.
            model.MiniForm = MiniForm.RightEdge;
            Assert.Same(edge, Assert.Single(Open()));
            model.MiniForm = MiniForm.Window;
            Assert.IsType<MiniWindow>(Assert.Single(Open()));
            Assert.Null(model.GoToRings);
            Assert.True(model.ShowMini);
            model.MiniForm = MiniForm.LeftEdge;
            // Closed on its own, it stays away.
            Assert.IsType<EdgeWindow>(Assert.Single(Open())).Close();
            Assert.False(model.ShowMini);
            Assert.Empty(Open());
        }
        finally { quitting = true; foreach (var window in Open()) window.Close(); FullScreen.Fills = fills; }
    });

    [Fact]
    public void Edge_details_stay_open_while_the_figures_change_and_nothing_is_read_for_them() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        var reads = backend.Reads.Count;
        List<AccountRow?> shown = [];
        await WithEdge(await AtEdge(model), async window =>
        {
            var (cell, line) = (window.CellAt(0)!, window.Lines[0]);
            window.ShowDetails(cell);
            await Settle(window);
            var card = Part<Border>(window, "Card");
            Assert.Equal((true, PlacementMode.Left), (DetailsOf(window).IsOpen, DetailsOf(window).Placement));
            var words = Inside<TextBlock>(card).Select(t => t.Text).ToList();
            Assert.Contains(line.Ring.Name, words);
            foreach (var limit in line.Ring.Limits) Assert.Superset(new HashSet<string> { limit.Name, limit.LeftText, limit.Resets }, words.ToHashSet());

            // The same figures in another way.
            model.ShowUsed = true;
            await Settle(window);
            Assert.True(DetailsOf(window).IsOpen);
            Assert.Same(cell, window.CellAt(0));
            Assert.Contains(Inside<TextBlock>(card), t => t.Text.EndsWith("% used"));

            Click(cell);
            Assert.Equal([line.Ring.Key], shown.Select(r => MainModel.Key(r!.Account)));
            Assert.False(DetailsOf(window).IsOpen);
        }, shown.Add);
        Assert.Equal(reads, backend.Reads.Count);
    });

    [Fact]
    public void Edge_rings_can_be_reached_and_left_with_the_keyboard() => OnWindowThread(async () =>
    {
        var model = await AtEdge();
        model.MiniSlides = true;
        // The person works here.
        var work = new Window { Left = -20_000, Top = 0, Width = 200, Height = 100, ShowActivated = false };
        work.Show();
        SetActiveWindow(new WindowInteropHelper(work).Handle);
        await WithEdge(model, async window =>
        {
            Assert.Equal((true, true), (window.IsAway, work.IsActive));
            using var menu = new Forms.ContextMenuStrip();
            Tray.Fill(menu.Items, model, () => { }, () => { });
            menu.Items.Cast<Forms.ToolStripItem>().Single(i => i.Text == "Go to the rings").PerformClick();
            // Windows gives the keyboard to no window of a desktop that isn't on screen, so this is what Activate comes to.
            SetActiveWindow(new WindowInteropHelper(window).Handle);
            await Settle(window);
            Assert.Equal((true, false), (window.IsActive, window.IsAway));
            Assert.Same(window.CellAt(0), Keyboard.FocusedElement);
            Assert.True(DetailsOf(window).IsOpen);
            window.CellAt(0)!.MoveFocus(new(FocusNavigationDirection.Down));
            Assert.Same(window.CellAt(1), Keyboard.FocusedElement);
            Assert.Same(window.Lines[1], Part<Border>(window, "Card").DataContext);
            Assert.StartsWith("Claude work. 5-hour limit, Low: 6% left", AutomationProperties.GetName(window.CellAt(1)!));

            // Hiding it is what gives the keyboard back: Windows then activates another window, on a desktop that is on screen.
            var gone = 0;
            window.IsVisibleChanged += (_, e) => { if (!(bool)e.NewValue) { gone++; SetActiveWindow(new WindowInteropHelper(work).Handle); } };
            window.RaiseEvent(Pressed(window, Key.Escape, Keyboard.PreviewKeyDownEvent));
            await Settle(window);
            Assert.Equal((true, false, true, false), (window.IsVisible, window.IsActive, window.IsAway, DetailsOf(window).IsOpen));
            Assert.Equal((true, 1), (work.IsActive, gone));
        });
        work.Close();
        Assert.Null(model.GoToRings);
    });

    [Fact]
    public void Edge_panel_slides_away_and_leaves_only_its_handle() => OnWindowThread(async () =>
    {
        var chosen = 0;
        var model = await AtEdge();
        await WithEdge(model, async window =>
        {
            var (panel, handle, slide) = (Part<Border>(window, "Panel"), Part<Button>(window, "Handle"), Part<Button>(window, "SlideButton"));
            async Task Slid() { await Task.Delay(400); await Settle(window); }
            Assert.Equal((Visibility.Visible, Visibility.Collapsed), (panel.Visibility, handle.Visibility));
            Assert.Equal("Slide away. Rest the mouse on the handle to bring it back", AutomationProperties.GetName(slide));
            var width = At(window).Right - At(window).Left;
            Click(slide);
            await Slid();
            Assert.True(model.Settings.MiniSlides);
            Assert.Equal((Visibility.Hidden, Visibility.Visible, true), (panel.Visibility, handle.Visibility, window.IsAway));
            Assert.True(handle.ActualWidth * 4 < width);
            window.ShowDetails(window.CellAt(0)!);
            Assert.False(DetailsOf(window).IsOpen);

            window.Peek(true);
            await Slid();
            Assert.Equal((Visibility.Visible, Visibility.Collapsed, 0.0), (panel.Visibility, handle.Visibility, ((TranslateTransform)panel.RenderTransform).X));
            Assert.Equal("Keep on screen", AutomationProperties.GetName(slide));
            // Without a mouse over it, it goes again.
            Click(handle);
            Assert.False(window.IsAway);
            await Task.Delay(3600);
            await Settle(window);
            Assert.True(window.IsAway);
            window.Peek(true);
            Click(slide);
            await Slid();
            Assert.Equal((false, false), (model.Settings.MiniSlides, window.IsAway));
            Click(Part<Button>(window, "ChooseButton"));
        }, choose: () => chosen++);
        Assert.Equal(1, chosen);
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2.25)]
    public void Edge_panel_says_how_many_accounts_do_not_fit(double scale) => OnWindowThread(() => WithText(scale, async () =>
    {
        var model = await AtEdge();
        // The low one is the second.
        await WithEdge(model, async window =>
        {
            MainModel.Screens = () => [ScreenNow.All()[0] with { Area = new(0, 0, 1000, (int)(330 * scale * ScreenNow.All()[0].Scale)) }];
            window.Place();
            var (above, below, scroller) = (Part<Button>(window, "Above"), Part<Button>(window, "Below"), Part<ScrollViewer>(window, "Scroller"));
            await Settle(window);
            Assert.Equal((Visibility.Hidden, Visibility.Visible), (above.Visibility, below.Visibility));
            int Whole() => Enumerable.Range(0, window.Lines.Count).Count(i => window.CellAt(i)!.TransformToAncestor(scroller).TransformBounds(new(window.CellAt(i)!.RenderSize)) is var r && r.Top >= -1 && r.Bottom <= scroller.ViewportHeight + 1);
            Assert.InRange(Whole(), 1, window.Lines.Count - 1);
            Assert.StartsWith($"{window.Lines.Count - Whole()} more accounts below", AutomationProperties.GetName(below));
            scroller.ScrollToEnd();
            await Settle(window);
            Assert.Equal((Visibility.Visible, Visibility.Hidden), (above.Visibility, below.Visibility));
            Assert.EndsWith("above, 1 low or used up", AutomationProperties.GetName(above));
            // Low is said as soon as it is so, and no longer, without anything being scrolled.
            foreach (var isOld in new[] { true, false })
            {
                RowOf(model, "Claude work").Restored = isOld;
                model.ShowUsage();
                await Settle(window);
                Assert.Equal(!isOld, AutomationProperties.GetName(above).EndsWith(", 1 low or used up"));
            }
            // With room for all, neither is there.
            MainModel.Screens = ScreenNow.All;
            if (scale > 1) return;
            window.Place();
            await Settle(window);
            await Settle(window);
            Assert.Equal((Visibility.Collapsed, Visibility.Collapsed), (above.Visibility, below.Visibility));
        });
    }));

    [Theory]
    [InlineData(1)]
    [InlineData(2.25)]
    public void Edge_figures_fit_beside_their_signs(double scale) => OnWindowThread(() => WithText(scale, async () =>
    {
        var model = await AtEdge();
        RowOf(model, "Claude default").Stopped = "Stopped";
        RowOf(model, "Claude studio").Restored = true;
        await WithEdge(model, async window =>
        {
            // The widest there is.
            window.Lines[1].Ring = window.Lines[1].Ring with { Figure = ">99%" };
            await Settle(window);
            for (var i = 0; i < window.Lines.Count; i++)
            {
                var cell = window.CellAt(i)!;
                foreach (var text in Inside<TextBlock>(cell).Where(t => t.IsVisible))
                {
                    var at = text.TransformToAncestor(cell).TransformBounds(new(text.RenderSize));
                    Assert.True(at.Left >= -0.5 && at.Right <= cell.ActualWidth + 0.5, $"{text.Text}: {at}");
                }
                // The square of its app inside the ring.
                Assert.Equal(window.Lines[i].Ring.Letter, Inside<AccountMark>(cell).Single().Sign);
            }
        });
    }));

    [Fact]
    public void Edge_panel_follows_the_rules_for_hidden_names() => OnWindowThread(async () =>
    {
        var model = await AtEdge();
        HiddenNames.Follow(model);
        try
        {
            await WithEdge(model, async window =>
            {
                window.ShowDetails(window.CellAt(1)!);
                await Settle(window);
                string Words() => string.Join('|', Inside<TextBlock>(Part<Border>(window, "Card")).Select(t => t.Text).Concat(Inside<Button>(window).Select(AutomationProperties.GetName)).Concat(Inside<AccountMark>(window).Select(m => m.Sign)));
                Assert.Contains("work", Words());
                model.HideNames = true;
                await Settle(window);
                Assert.DoesNotContain("work", Words());
                Assert.DoesNotContain("studio", Words());
                Assert.Contains("Claude 1", Words());
                Assert.True(DetailsOf(window).IsOpen);
            });
        }
        finally { HiddenNames.Follow(null); }
    });

    [Fact]
    public void Edge_panel_keeps_names_out_of_errors_and_shared_accounts_also_while_its_details_are_open() => OnWindowThread(async () =>
    {
        var model = await AtEdge();
        HiddenNames.Follow(model);
        try
        {
            var failed = RowOf(model, "ChatGPT work");
            failed.Problem = failed.UsageNote = @"C:\x\profiles\codex\work\auth.json can’t be read.";
            failed.UsageFailed = true;
            model.ShowUsage();
            await WithEdge(model, async window =>
            {
                string Words() => string.Join('|', Inside<TextBlock>(Part<Border>(window, "Card")).Select(t => t.Text));
                var its = window.Lines.Single(l => l.Ring.Name == "ChatGPT work");
                window.ShowDetails(window.CellAt(window.Lines.ToList().IndexOf(its))!);
                await Settle(window);
                Assert.Contains(@"\work\", Words());
                Assert.Contains(@"\work\", its.ToString());
                model.HideNames = true;
                await Settle(window);
                Assert.True(DetailsOf(window).IsOpen);
                Assert.DoesNotContain("work", Words());
                Assert.DoesNotContain("work", its.ToString());
                model.HideNames = false;
                await Settle(window);
                Assert.Contains(@"\work\", Words());

                // “Also used by” names the other entry.
                var shared = window.Lines.Single(l => l.Ring.Shared.Contains("laptop"));
                window.ShowDetails(window.CellAt(window.Lines.ToList().IndexOf(shared))!);
                await Settle(window);
                Assert.Contains("laptop", Words());
                model.HideNames = true;
                await Settle(window);
                Assert.True(DetailsOf(window).IsOpen);
                Assert.DoesNotContain("laptop", Words());
                Assert.DoesNotContain("laptop", shared.ToString());
                Assert.Contains("Also used by “ChatGPT ", Words());
            });
        }
        finally { HiddenNames.Follow(null); }
    });

    [Fact]
    public void Edge_details_say_why_there_are_no_limits_in_a_message_that_can_be_copied() => OnWindowThread(async () =>
    {
        var model = await AtEdge();
        await WithEdge(model, async window =>
        {
            messagesCopied = [];
            var at = window.Lines.ToList().FindIndex(l => l.Ring.State == RingState.Unknown);
            var note = window.Lines[at].Ring.Note;
            // Nothing is open yet, so there is nothing to copy.
            await PressCopy(window);
            Assert.Empty(messagesCopied);
            window.ShowDetails(window.CellAt(at)!);
            await Settle(window);
            await PressCopy(window);
            Assert.Equal([note], messagesCopied);
            Assert.True(RightClick(Inside<TextBlock>(Part<Border>(window, "Card")).Single(t => t.Text == note)));
            window.HideDetails();
            await PressCopy(window);
            Assert.Single(messagesCopied);
        });
    });

    [Fact]
    public void Edge_details_stay_while_the_menu_of_a_message_is_open() => OnWindowThread(async () =>
    {
        var model = await AtEdge();
        await WithEdge(model, async window =>
        {
            var at = window.Lines.ToList().FindIndex(l => l.Ring.State == RingState.Unknown);
            window.ShowDetails(window.CellAt(at)!);
            await Settle(window);
            var card = Part<Border>(window, "Card");
            void Leave() => card.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
            Assert.True(RightClick(Inside<TextBlock>(card).Single(t => t.Text == window.Lines[at].Ring.Note)));
            Assert.True(Messages.MenuIsOpen);
            Leave();
            await Task.Delay(700);
            Assert.True(DetailsOf(window).IsOpen);
            Messages.CloseMenu();
            await Task.Delay(1000);
            Assert.False(DetailsOf(window).IsOpen);
        });
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Edge_menu_of_a_message_closes_when_the_person_goes_on_in_another_program(bool click) => OnWindowThread(async () =>
    {
        var before = Messages.Elsewhere;
        var model = await AtEdge();
        try
        {
            await WithEdge(model, async window =>
            {
                (bool, nint) now = (true, 7);
                Messages.Elsewhere = _ => now;
                var card = Part<Border>(window, "Card");
                var at = window.Lines.ToList().FindIndex(l => l.Ring.State == RingState.Unknown);
                window.ShowDetails(window.CellAt(at)!);
                await Settle(window);
                // The right click itself is no reason.
                Messages.Elsewhere = _ => { var its = now; now = (false, now.Item2); return its; };
                Assert.True(RightClick(Inside<TextBlock>(card).Single(t => t.Text == window.Lines[at].Ring.Note)));
                card.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
                await Task.Delay(600);
                Assert.Equal((true, true), (Messages.MenuIsOpen, DetailsOf(window).IsOpen));
                // One of ours came to the front.
                now = (false, 0);
                await Task.Delay(300);
                Assert.True(Messages.MenuIsOpen);
                now = click ? (true, 7) : (false, 8);
                await Task.Delay(300);
                Assert.False(Messages.MenuIsOpen);
                await Task.Delay(1000);
                Assert.False(DetailsOf(window).IsOpen);
            });
        }
        finally { Messages.Elsewhere = before; }
    });

    [Fact]
    public void Edge_keys_are_for_the_menu_of_a_message_while_it_is_open() => OnWindowThread(() => WithText(2.25, async () =>
    {
        var model = await AtEdge();
        await WithEdge(model, async window =>
        {
            var (card, reads) = (Part<Border>(window, "Card"), Part<ScrollViewer>(window, "CardScroller"));
            SetActiveWindow(new WindowInteropHelper(window).Handle);
            await Settle(window);
            RowOf(model, "Claude work").Stopped = "The service has stopped this account.";
            model.ShowUsage();
            window.ShowDetails(window.CellAt(1)!);
            await Settle(window);
            card.MaxHeight = 90;
            await Settle(window);
            Assert.True(reads.ScrollableHeight > 2);
            Assert.True(RightClick(Inside<TextBlock>(card).Single(t => t.Text == window.Lines[1].Ring.Note)));
            Assert.True(Messages.MenuIsOpen);
            window.RaiseEvent(Pressed(window, Key.PageDown, Keyboard.PreviewKeyDownEvent));
            await Settle(window);
            Assert.Equal((0, true), (reads.VerticalOffset, Messages.MenuIsOpen));
            window.RaiseEvent(Pressed(window, Key.Escape, Keyboard.PreviewKeyDownEvent));
            await Settle(window);
            Assert.Equal((false, true, true), (Messages.MenuIsOpen, DetailsOf(window).IsOpen, window.IsVisible));
            window.RaiseEvent(Pressed(window, Key.PageDown, Keyboard.PreviewKeyDownEvent));
            await Settle(window);
            Assert.True(reads.VerticalOffset > 0);
            // Details that go take the menu with them.
            Assert.True(RightClick(Inside<TextBlock>(card).Single(t => t.Text == window.Lines[1].Ring.Note)));
            window.HideDetails();
            Assert.False(Messages.MenuIsOpen);
        });
    }));

    [Fact]
    public void Edge_ring_that_had_the_keyboard_comes_into_sight_when_it_gets_it_back() => OnWindowThread(async () =>
    {
        var model = await AtEdge();
        var work = new Window { Left = -20_000, Top = 0, Width = 200, Height = 100, ShowActivated = false };
        work.Show();
        await WithEdge(model, async window =>
        {
            MainModel.Screens = () => [ScreenNow.All()[0] with { Area = new(0, 0, 1000, (int)(330 * ScreenNow.All()[0].Scale)) }];
            window.Place();
            await Settle(window);
            var scroller = Part<ScrollViewer>(window, "Scroller");
            SetActiveWindow(new WindowInteropHelper(window).Handle);
            await Settle(window);
            Assert.Same(window.CellAt(0), Keyboard.FocusedElement);
            SetActiveWindow(new WindowInteropHelper(work).Handle);
            await Settle(window);
            scroller.ScrollToEnd();
            await Settle(window);
            Assert.True(scroller.VerticalOffset > 60);
            SetActiveWindow(new WindowInteropHelper(window).Handle);
            await Settle(window);
            Assert.Same(window.CellAt(0), Keyboard.FocusedElement);
            Assert.True(window.CellAt(0)!.TransformToAncestor(scroller).Transform(new(0, 0)).Y >= -1);
            Assert.Equal((true, window.Lines[0]), (DetailsOf(window).IsOpen, Part<Border>(window, "Card").DataContext));
        });
        work.Close();
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Edge_panel_moves_only_when_Windows_has_animations_on(bool on) => OnWindowThread(async () =>
    {
        var moves = EdgeWindow.Moves;
        EdgeWindow.Moves = () => on;
        try
        {
            var model = await AtEdge();
            await WithEdge(model, window =>
            {
                var panel = Part<Border>(window, "Panel");
                model.MiniSlides = true;
                Assert.True(window.IsAway);
                Assert.Equal((on, on ? Visibility.Visible : Visibility.Hidden), (panel.RenderTransform.HasAnimatedProperties, panel.Visibility));
                return Task.CompletedTask;
            });
        }
        finally { EdgeWindow.Moves = moves; }
    });

    [Fact]
    public void Edge_details_have_no_mark_for_even_use() => OnWindowThread(async () =>
    {
        var model = await AtEdge();
        Assert.Contains(model.Rows.SelectMany(r => r.AllLimits), l => l.Pace is not null);
        Assert.All(EdgeRings.Of(model).SelectMany(r => r.Limits), l => Assert.Null(l.Pace));
    });

    [Fact]
    public void Edge_panel_says_why_it_has_no_ring() => OnWindowThread(async () =>
    {
        var model = await AtEdge();
        List<AccountRow?> shown = [];
        await WithEdge(model, async window =>
        {
            foreach (var app in Enum.GetValues<Provider>()) model.Show(app, false);
            await Settle(window);
            var line = Assert.Single(window.Lines);
            Assert.Equal((RingState.Unknown, "Every app is hidden. Choose in Settings which ones to show."), (line.Ring.State, line.Ring.Note));
            Assert.DoesNotContain(Inside<AccountMark>(window), m => m.IsVisible);
            Click(window.CellAt(0)!);
            Assert.Null(Assert.Single(shown));
        }, shown.Add);
    });

    [Fact]
    public void Edge_settings_choose_the_form_and_the_screen() => OnWindowThread(async () =>
    {
        var usual = MainModel.Screens;
        try
        {
            MainModel.Screens = () => [Made(0, 0, 1920, 1080), Made(1920, 0, 1920, 1080)];
            var model = await Demo();
            var window = new PageWindow(new SettingsPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
            window.Show();
            await Settle(window);
            var (form, screen) = ((ComboBox)window.FindName("MiniFormChoice"), (ComboBox)window.FindName("MiniScreenChoice"));
            Assert.Equal((MiniForm.Window, false), (form.SelectedValue, screen.IsVisible));
            form.SelectedValue = MiniForm.LeftEdge;
            await Settle(window);
            Assert.Equal((MiniForm.LeftEdge, true, 0), (model.Settings.MiniForm, screen.IsVisible, screen.SelectedIndex));
            screen.SelectedIndex = 1;
            Assert.Equal(new ScreenSpot(2880, 540), model.Settings.MiniScreen);
            // The page is looked at again.
            window.Hide();
            window.Show();
            await Settle(window);
            Assert.Equal((1, new ScreenSpot(2880, 540)), (screen.SelectedIndex, model.Settings.MiniScreen));
            // One is plugged in to the left while the page is open. The list of before still means the same screen.
            var right = screen.SelectedItem;
            screen.SelectedIndex = 0;
            MainModel.Screens = () => [Made(0, 0, 1920, 1080), Made(1920, 0, 1920, 1080), Made(-1920, 0, 1920, 1080)];
            screen.SelectedItem = right;
            Assert.Equal(new ScreenSpot(2880, 540), model.Settings.MiniScreen);
            model.LookAtScreens();
            await Settle(window);
            Assert.Equal((3, 2, new ScreenSpot(2880, 540)), (screen.Items.Count, screen.SelectedIndex, model.Settings.MiniScreen));
            // With one screen there is nothing to choose, until another one comes.
            MainModel.Screens = () => [Made(0, 0, 1920, 1080)];
            model.LookAtScreens();
            await Settle(window);
            Assert.False(screen.IsVisible);
            MainModel.Screens = () => [Made(0, 0, 1920, 1080), Made(1920, 0, 1920, 1080)];
            model.LookAtScreens();
            await Settle(window);
            Assert.Equal((true, 2, 1), (screen.IsVisible, screen.Items.Count, screen.SelectedIndex));
            Assert.Contains(((SettingsPage)window.Page).Find("edge panel"), f => f.Setting.Name == "Show the mini window as");
            window.Close();
        }
        finally { MainModel.Screens = usual; }
    });

    [Fact]
    public void Edge_settings_that_make_no_sense_are_left_out()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-edge-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "settings.json"), """{"MiniForm": 9, "MiniScreen": {"Left": 5000000, "Top": 0}, "MiniSlides": true}""");
            var settings = OmniGraft.App.Settings.Load(folder);
            Assert.Equal((MiniForm.Window, null, true), (settings.MiniForm, settings.MiniScreen, settings.MiniSlides));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Edge_ring_looks_old_when_the_list_says_as_of() => OnWindowThread(async () =>
    {
        var clock = new Clock();
        var model = new MainModel(new FakeBackend(), () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        // From now on only when the person asks for it.
        model.Settings.RefreshEvery = OmniGraft.App.Settings.OnlyByHand;
        model.ShowUsage();
        EdgeRing Ring() => EdgeRings.Of(model).First(r => r.Limits.Count > 0);
        Assert.NotEqual(RingState.Old, Ring().State);
        clock.Now += TimeSpan.FromMinutes(20);
        model.ShowUsage();
        var row = model.Rows.First(r => MainModel.Key(r.Account) == Ring().Key);
        Assert.StartsWith("As of ", row.Age);
        Assert.Equal((RingState.Old, "\uE823", row.Age), (Ring().State, Ring().Sign, Ring().Note));
        // Also of an account that the service had stopped then.
        row.Stopped = "Stopped";
        Assert.Equal((RingState.Old, "Stopped\n" + row.Age), (Ring().State, Ring().Note));
    });

    [Fact]
    public void Edge_details_go_with_their_ring_when_the_list_scrolls() => OnWindowThread(async () =>
    {
        var model = await AtEdge();
        await WithEdge(model, async window =>
        {
            MainModel.Screens = () => [ScreenNow.All()[0] with { Area = new(0, 0, 1000, (int)(330 * ScreenNow.All()[0].Scale)) }];
            window.Place();
            await Settle(window);
            var (card, scroller) = (Part<Border>(window, "Card"), Part<ScrollViewer>(window, "Scroller"));
            double Beside(int cell) => card.PointToScreen(new(0, 0)).Y - window.CellAt(cell)!.PointToScreen(new(0, 0)).Y;
            SetActiveWindow(new WindowInteropHelper(window).Handle);
            await Settle(window);
            Assert.Equal((true, true), (window.IsActive, DetailsOf(window).IsOpen));
            window.ShowDetails(window.CellAt(1)!);
            await Settle(window);
            var beside = Beside(1);
            scroller.ScrollToVerticalOffset(40);
            await Settle(window);
            Assert.True(DetailsOf(window).IsOpen);
            Assert.Equal(beside, Beside(1), 1.5);
            // Out of sight, there is nothing to stand beside.
            scroller.ScrollToEnd();
            await Settle(window);
            Assert.False(DetailsOf(window).IsOpen);
            // One that was cut off comes into sight first.
            scroller.ScrollToTop();
            await Settle(window);
            var last = window.Lines.Count - 1;
            window.CellAt(last)!.Focus();
            await Settle(window);
            Assert.Same(window.Lines[last], card.DataContext);
            Assert.True(DetailsOf(window).IsOpen);
            Assert.Equal(beside, Beside(last), 1.5);
        });
    });

    [Fact]
    public void Edge_details_go_with_the_panel_when_the_screens_change() => OnWindowThread(async () =>
    {
        var model = await AtEdge();
        await WithEdge(model, async window =>
        {
            var screen = ScreenNow.All()[0];
            MainModel.Screens = () => [screen with { Area = new(0, 0, 1000, (int)(600 * screen.Scale)) }];
            window.Place();
            await Settle(window);
            var card = Part<Border>(window, "Card");
            Point Beside() => (Point)(card.PointToScreen(new(0, 0)) - window.CellAt(0)!.PointToScreen(new(0, 0)));
            window.ShowDetails(window.CellAt(0)!);
            await Settle(window);
            var (beside, before) = (Beside(), window.CellAt(0)!.PointToScreen(new(0, 0)));
            MainModel.Screens = () => [screen with { Area = new(0, (int)(80 * screen.Scale), 900, (int)(680 * screen.Scale)) }];
            window.Look();
            await Settle(window);
            Assert.NotEqual(before, window.CellAt(0)!.PointToScreen(new(0, 0)));
            Assert.True(DetailsOf(window).IsOpen);
            Assert.Equal(beside.X, Beside().X, 1.5);
            Assert.Equal(beside.Y, Beside().Y, 1.5);
        });
    });

    [Fact]
    public void Edge_details_that_are_higher_than_the_screen_can_be_read_to_the_end() => OnWindowThread(() => WithText(2.25, async () =>
    {
        var model = await AtEdge();
        await WithEdge(model, async window =>
        {
            var (card, scroller) = (Part<Border>(window, "Card"), Part<ScrollViewer>(window, "CardScroller"));
            window.ShowDetails(window.CellAt(0)!);
            await Settle(window);
            // On a low screen they can be too high from the start.
            Assert.Equal(scroller.ScrollableHeight > 2 ? Visibility.Visible : Visibility.Collapsed, scroller.ComputedVerticalScrollBarVisibility);
            var now = ScreenNow.All()[0];
            MainModel.Screens = () => [now with { Area = new(0, 0, 1000, (int)(330 * now.Scale)) }];
            window.Place();
            await Settle(window);
            Assert.InRange(card.ActualHeight * 2.25, 200, 330);
            Assert.Equal(Visibility.Visible, scroller.ComputedVerticalScrollBarVisibility);
            Assert.True(scroller.ScrollableHeight > 0);
            // The ring keeps the keyboard.
            for (var i = 0; i < 5; i++) { window.RaiseEvent(Pressed(window, Key.PageDown, Keyboard.PreviewKeyDownEvent)); await Settle(window); }
            Assert.Equal(scroller.ScrollableHeight, scroller.VerticalOffset, 1.0);
            window.RaiseEvent(Pressed(window, Key.PageUp, Keyboard.PreviewKeyDownEvent));
            await Settle(window);
            Assert.True(scroller.VerticalOffset < scroller.ScrollableHeight);
            // Those of the next ring begin at the top.
            scroller.ScrollToEnd();
            await Settle(window);
            window.ShowDetails(window.CellAt(1)!);
            await Settle(window);
            Assert.Equal(0, scroller.VerticalOffset);
        });
    }));

    [Fact]
    public void Edge_panel_says_what_became_of_loading() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { ListProblem = new IOException("Made up") };
        var model = new MainModel(backend, () => AppTests.Now);
        await WithEdge(await AtEdge(model), async window =>
        {
            Assert.Equal("Loading…", window.Lines[0].Ring.Note);
            await model.LoadAsync();
            Assert.NotEqual("", model.LoadError);
            Assert.Equal(model.LoadError, window.Lines[0].Ring.Note);
            backend.ListProblem = null;
            await model.LoadAsync();
            Assert.Equal("", model.LoadError);
            Assert.All(window.Lines, l => Assert.NotEqual("Loading…", l.Ring.Note));
        });
    });

    [Theory]
    [InlineData(0, "0%", "100%")]
    [InlineData(0.4, "<1%", ">99%")]
    [InlineData(1, "1%", "99%")]
    [InlineData(99.6, "99%", "1%")]
    [InlineData(100, "100%", "0%")]
    public void Edge_figures_say_nothing_or_all_only_when_that_is_so(double left, string shown, string used)
    {
        foreach (var isUsed in new[] { false, true })
        {
            var row = LimitRow.From(new("5-hour", left, null), new() { ShowUsed = isUsed }, AppTests.Now);
            Assert.Equal(isUsed ? used : shown, row.Short);
            if (left > 0) Assert.StartsWith(row.Short + " ", row.Left);
        }
    }

    [Fact]
    public void Edge_rings_are_in_the_list_of_keys_while_they_are_there() => OnWindowThread(async () =>
    {
        var model = await AtEdge();
        bool IsListed() => KeyList.Of(model).Any(g => g.Name == "In the rings at the edge" && g.Lines.Any(l => l.Keys == "Escape"));
        Assert.False(IsListed());
        await WithEdge(model, window => { Assert.True(IsListed()); return Task.CompletedTask; });
        Assert.False(IsListed());
    });
}
