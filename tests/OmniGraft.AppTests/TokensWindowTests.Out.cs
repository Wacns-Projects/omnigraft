using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// Pages in windows of their own.
public sealed partial class TokensWindowTests
{
    private static OutPage StandInOf(MainWindow window) => Assert.IsType<OutPage>(window.Page);

    [Theory]
    [InlineData(nameof(Place.Usage))]
    [InlineData(nameof(Place.Conversations))]
    [InlineData(nameof(Place.Agents))]
    [InlineData(nameof(Place.Subscriptions))]
    public void A_page_goes_to_a_window_of_its_own_and_comes_back_as_it_was(string name) => OnWindowThread(async () =>
    {
        var place = Enum.Parse<Place>(name);
        var (model, window) = await OpenFrame();
        var page = window.Go(place);
        await Settle(window);
        var own = window.OpenOut(place)!;
        await Settle(own);
        // The page itself, and nowhere a second one.
        Assert.Same(page, own.Page);
        Assert.Same(own, page.Host);
        Assert.True(page.IsVisible);
        Assert.DoesNotContain(page, window.Pages.Children.Cast<AppPage>());
        Assert.Equal((page.Title + " - OmniGraft", true, true), (own.Title, own.Icon is not null, own.ShowInTaskbar));
        Assert.Null(own.Owner);
        Assert.True(IsIn(page, HeldIn(own)), $"{HeldIn(own)}");

        // The main window says where it is.
        Assert.Contains("is open in its own window", StandInOf(window).Where.Text);
        Assert.Equal(place, ((MenuPlace)window.Menu.SelectedItem).Place);
        Assert.EndsWith(", in its own window", LineOf(window, place).Spoken);
        Assert.Contains("In its own window", LineOf(window, place).Hint);
        // Asking again makes no other one.
        Assert.Same(own, window.OpenOut(place));
        Assert.Same(page, window.GoTo(place));
        Assert.Same(own, Assert.Single(window.Outs));

        own.Close();
        await Settle(window);
        Assert.Same(page, window.Page);
        Assert.True(page.IsVisible);
        Assert.Same(window, page.Host);
        Assert.Empty(window.Outs);
        Assert.False(LineOf(window, place).IsOut);
        window.Close();
    });

    [Fact]
    public void Accounts_and_settings_stay_in_the_main_window() => OnWindowThread(async () =>
    {
        var (_, window) = await OpenFrame();
        foreach (var place in new[] { Place.Accounts, Place.Settings })
        {
            Assert.Null(window.OpenOut(place));
            Assert.DoesNotContain(window.MenuFor(LineOf(window, place)).Items.OfType<MenuItem>(), i => $"{i.Header}".Contains("window"));
        }
        Assert.Empty(window.Outs);
        window.Close();
    });

    [Fact]
    public void The_stand_in_and_the_menu_lead_to_the_window_and_bring_the_page_back() => OnWindowThread(async () =>
    {
        var (_, window) = await OpenFrame();
        string Items(Place page) => string.Join(",", window.MenuFor(LineOf(window, page)).Items.OfType<MenuItem>().Select(i => $"{i.Header}".Replace("_", "")));
        window.Go(Place.Agents);
        await Settle(window);
        window.Menu.UpdateLayout();
        ItemOf(window, Place.Agents)!.Focus();
        await Type(window, Key.Enter, ctrl: true);
        var own = Assert.Single(window.Outs);
        Assert.Equal(Place.Agents, own.Place);
        Assert.StartsWith("Show its window,Bring it back here,", Items(Place.Agents));
        // Two pages that are out have the same stand-in, which says which one it is for.
        window.OpenOut(Place.Usage);
        window.Go(Place.Accounts);
        window.Menu.SelectedItem = LineOf(window, Place.Usage);
        await Settle(window);
        Assert.StartsWith("Usage and cost", StandInOf(window).Where.Text);
        window.Menu.SelectedItem = LineOf(window, Place.Agents);
        await Settle(window);
        Assert.StartsWith("Agents", StandInOf(window).Where.Text);
        Press(StandInOf(window).BackButton);
        await Settle(window);
        Assert.IsType<AgentsPage>(window.Page);
        Assert.Equal(Place.Usage, Assert.Single(window.Outs).Place);
        // The page that is open stays when another one comes back.
        window.Outs.Single().Close();
        await Settle(window);
        Assert.IsType<AgentsPage>(window.Page);
        Assert.IsType<TokensPage>(window.Go(Place.Usage));
        window.Close();
    });

    /// A page that is loaded again in another window must not read everything again.
    [Fact]
    public void Moving_a_page_counts_and_lists_nothing_twice() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var (_, window) = await OpenFrame(backend);
        window.Go(Place.Usage);
        await Until(window, () => backend.Counts.Count > 0);
        for (var i = 0; i < 10; i++) { await Task.Delay(20); await Settle(window); }
        var listed = 0;
        backend.LoadingChats = _ => Interlocked.Increment(ref listed);
        window.Go(Place.Conversations);
        await Until(window, () => listed > 0);
        for (var i = 0; i < 10; i++) { await Task.Delay(20); await Settle(window); }
        var before = (backend.Counts.Count, listed);
        foreach (var place in new[] { Place.Usage, Place.Conversations })
        {
            var own = window.OpenOut(place)!;
            for (var i = 0; i < 10; i++) { await Task.Delay(20); await Settle(own); }
            own.Close();
            for (var i = 0; i < 10; i++) { await Task.Delay(20); await Settle(window); }
        }
        Assert.Equal(before, (backend.Counts.Count, listed));
        window.Close();
    });

    [Fact]
    public void The_keys_of_a_page_work_in_its_window_and_the_others_lead_to_the_main_one() => OnWindowThread(async () =>
    {
        var came = 0;
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ComeForward = () => came++ };
        window.Show();
        var own = window.OpenOut(Place.Conversations)!;
        var page = (ChatsPage)own.Page;
        await Until(own, () => ((ChatsModel)page.DataContext).Rows.Count > 0);
        own.Focus();
        await Type(own, Key.F, ctrl: true);
        Assert.Same(page.SearchBox, HeldIn(own));
        page.SearchBox.Text = "discount";
        // Escape clears the search, and is no way to lose the window.
        await Type(own, Key.Escape);
        await Type(own, Key.Escape);
        Assert.Equal(("", true), (page.SearchBox.Text, own.IsVisible));
        Assert.Equal(0, came);
        await Type(own, Key.D1, ctrl: true);
        Assert.Equal(1, came);
        Assert.IsType<AccountsPage>(window.Page);
        // Its own number stays here.
        await Type(own, Key.D3, ctrl: true);
        Assert.Equal((1, true), (came, window.Page is AccountsPage));
        window.Close();
    });

    [Fact]
    public void The_palette_opens_a_page_in_its_own_window_and_brings_it_back() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        FoundLine Line(string typed) => new PaletteLines(window, model).For(typed).Lines[0];
        var line = Line("agents own window");
        Assert.Equal(("Open Agents in its own window", true), (line.Name, line.IsAnywhere));
        line.Go();
        Assert.True(window.IsOut(Place.Agents));
        Assert.True(new PaletteLines(window, model).For("").Lines.Single(l => l is { Name: "Agents", Place: "Page" }).IsAnywhere);
        line = Line("bring agents back");
        Assert.Equal(("Bring Agents back", false), (line.Name, line.IsAnywhere));
        line.Go();
        Assert.Empty(window.Outs);
        Assert.IsType<AgentsPage>(window.Page);
        Assert.DoesNotContain(new PaletteLines(window, model).For("").Lines, l => l.Name.Contains("own window"));
        window.Close();
    });

    [Fact]
    public void Turning_conversations_off_ends_their_windows() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        window.Go(Place.Agents);
        var (agents, chats, usage) = (window.OpenOut(Place.Agents)!, window.OpenOut(Place.Conversations)!, window.OpenOut(Place.Usage)!);
        model.ShowConversations = false;
        await Settle(window);
        Assert.Equal((false, false, true), (agents.IsVisible, chats.IsVisible, usage.IsVisible));
        Assert.IsType<AccountsPage>(window.Page);
        Assert.Equal(["Usage"], model.Settings.OutPages);
        model.ShowConversations = true;
        Assert.NotSame(agents.Page, window.Go(Place.Agents));
        window.Close();
        Assert.False(usage.IsVisible);
    });

    [Fact]
    public void The_number_in_the_menu_stays_true_while_the_agents_have_their_own_window() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        await Until(window, () => LineOf(window, Place.Agents).Count == "1");
        var own = window.OpenOut(Place.Agents)!;
        await Until(own, () => LineOf(window, Place.Agents).Count == "1");
        own.WindowState = WindowState.Minimized;
        await Until(window, () => LineOf(window, Place.Agents).Count == "1");
        // The page no longer says it, so the menu looks for itself.
        model.AgentAlerts.SeenOnPage(3);
        own.WindowState = WindowState.Normal;
        own.WindowState = WindowState.Minimized;
        await Until(window, () => LineOf(window, Place.Agents).Count == "1");
        window.Close();
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2.25)]
    public void Windows_of_pages_reopen_where_they_were_once_the_main_one_is_there(double scale) => OnWindowThread(() => WithText(scale, async () =>
    {
        var model = await Demo();
        var window = Unshown(model);
        var keeper = new WindowKeeper(window, model);
        keeper.Show();
        await Settle(window);
        var own = window.OpenOut(Place.Subscriptions)!;
        await Settle(own);
        IsOn(Area, own);
        MoveWindow(new WindowInteropHelper(own).Handle, Area.Left + 25, Area.Top + 15, Area.Width - 70, Area.Height - 60, true);
        await Settle(own);
        var was = At(own);
        window.Go(Place.Usage);
        // The clock hides only the main window.
        Assert.True(keeper.Close());
        Assert.Equal((false, true), (window.IsVisible, own.IsVisible));
        Assert.Equal(["Subscriptions"], model.Settings.OutPages);
        keeper.Show();
        // Ending closes them, and that isn't the person's wish.
        window.Close();
        Assert.False(own.IsVisible);
        Assert.Equal(["Subscriptions"], model.Settings.OutPages);

        window = Unshown(model);
        keeper = new(window, model);
        window.ComeBackTo(model.Settings.LastPage);
        // Started by Windows, nothing appears. And nothing is forgotten by quitting then.
        keeper.Remember();
        Assert.Empty(window.Outs);
        Assert.Equal(["Subscriptions"], model.Settings.OutPages);
        keeper.Show();
        await Settle(window);
        own = Assert.Single(window.Outs);
        Assert.Equal(was, At(own));
        Assert.IsType<TokensPage>(window.Page);
        // Closed by the person, it stays closed, and still knows its place.
        own.Close();
        Assert.Empty(model.Settings.OutPages);
        Assert.Equal(was, At(window.OpenOut(Place.Subscriptions)!));
        window.Close();
    }));

    [Fact]
    public void A_window_of_a_page_whose_screen_is_gone_opens_on_one_that_is_there() => OnWindowThread(async () =>
    {
        var model = await Demo();
        model.Settings.PagePlaces["Usage"] = new(-9000, 300, 700, 500) { On = "-9600 0 1920 1080 1" };
        var window = Unshown(model);
        window.Show();
        var own = window.OpenOut(Place.Usage)!;
        await Settle(own);
        IsOn(Area, own);
        window.Close();
    });

    [Fact]
    public void A_new_window_stands_beside_the_main_one_where_there_is_room()
    {
        var (room, own) = (new ScreenBox(0, 0, 2560, 1400), new ScreenBox(0, 0, 620, 640));
        Assert.Equal(new(1300, 100, 620, 640), OutWindow.Beside(new(120, 100, 1180, 780), own, room, []));
        Assert.Equal(new(680, 100, 620, 640), OutWindow.Beside(new(1300, 100, 1180, 780), own, room, []));
        // No room on either side: over it, with its corner in sight.
        Assert.Equal(new(340, 140, 620, 640), OutWindow.Beside(new(300, 100, 1960, 1200), own, room, []));
        // The second one isn't exactly over the first.
        Assert.Equal(new(1340, 140, 620, 640), OutWindow.Beside(new(120, 100, 1180, 780), own, room, [new(1300, 100, 620, 640)]));
        // On a small screen it is whole, and never larger than that.
        Assert.Equal(new(0, 0, 1024, 728), OutWindow.Beside(new(10, 10, 900, 700), new(0, 0, 1400, 900), new(0, 0, 1024, 728), []));
        var full = OutWindow.Beside(new(0, 0, 1024, 728), own, new(0, 0, 1024, 728), [new(40, 40, 620, 640)]);
        Assert.NotEqual((40, 40), (full.Left, full.Top));
        Assert.Equal(full, full.Inside(new(0, 0, 1024, 728)));
    }

    [Fact]
    public void Windows_of_pages_follow_the_zoom_and_come_back_at_the_size_of_the_main_window() => OnWindowThread(() => WithText(1, async () =>
    {
        var (_, window) = await OpenFrame();
        var own = window.OpenOut(Place.Agents)!;
        await Settle(own);
        double ScaleOf(UIElement part, Window of) => part.TransformToAncestor(of).TransformBounds(new(0, 0, 100, 100)).Width / 100;
        TextSize.Zoom = 1.5;
        await Settle(own);
        Assert.Equal(1.5, ScaleOf(own.Page, own), 0.01);
        var page = own.Page;
        own.Close();
        window.Go(Place.Agents);
        await Settle(window);
        // Not twice.
        Assert.Equal(1.5, ScaleOf(page, window), 0.01);
        window.Close();
    }));

    [Fact]
    public void What_was_open_beside_the_main_window_is_read_with_care()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        var file = Path.Combine(folder, "settings.json");
        File.WriteAllText(file, "{}");
        var settings = OmniGraft.App.Settings.Load(folder);
        Assert.Equal((0, 0), (settings.OutPages.Count, settings.PagePlaces.Count));
        (settings.OutPages, settings.PagePlaces["Agents"]) = (["Agents"], new(-5, 6, 900, 700, true));
        settings.Save(folder);
        var read = OmniGraft.App.Settings.Load(folder);
        Assert.Equal(("Agents", new WindowPlace(-5, 6, 900, 700, true)), (read.OutPages.Single(), read.PagePlaces["Agents"]));
        File.WriteAllText(file, """{ "OutPages": [null, "", "Usage", "Usage"], "PagePlaces": { "Usage": { "Left": 0, "Top": 0, "Width": -4, "Height": 9 }, "Agents": null }, "QuitOnClose": true }""");
        read = OmniGraft.App.Settings.Load(folder);
        Assert.Equal(("Usage", 0, true), (Assert.Single(read.OutPages), read.PagePlaces.Count, read.QuitOnClose));
        Directory.Delete(folder, true);
    }
}
