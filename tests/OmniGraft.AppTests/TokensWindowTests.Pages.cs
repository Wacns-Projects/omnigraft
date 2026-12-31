using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// The person's own choice of pages in the menu.
public sealed partial class TokensWindowTests
{
    private static MenuPlace LineOf(MainWindow window, Place page) => window.Reachable.Single(p => p.Place == page);
    private static ListBoxItem? ItemOf(MainWindow window, Place page) => (ListBoxItem?)window.Menu.ItemContainerGenerator.ContainerFromItem(LineOf(window, page));
    private static string MenuOf(MainWindow window) => string.Join(",", PlacesOf(window));

    /// As with every key while Alt is held.
    private static async Task TypeWithAlt(Window window, Key key)
    {
        var keys = new byte[256];
        keys[0x12] = keys[0xA4] = 0x80;
        SetKeyboardState(keys);
        try
        {
            var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            typeof(KeyEventArgs).GetMethod("MarkSystem", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(e, null);
            ((UIElement)HeldIn(window)!).RaiseEvent(e);
        }
        finally { SetKeyboardState(new byte[256]); }
        await Settle(window);
    }

    [Fact]
    public void A_hidden_page_is_out_of_the_menu_and_its_numbers_but_opens_from_elsewhere() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        model.ShowPage(Place.Usage, false);
        model.ShowPage(Place.Accounts, false);
        await Settle(window);
        Assert.Equal("Accounts,Conversations,Agents,Subscriptions,Tools,Projects,Settings", MenuOf(window));
        await Type(window, Key.D2, ctrl: true);
        Assert.IsType<ChatsPage>(window.Page);

        // While it is open it stands last, without a number.
        window.GoTo(Place.Usage);
        await Settle(window);
        Assert.IsType<TokensPage>(window.Page);
        Assert.Equal("Accounts,Conversations,Agents,Subscriptions,Tools,Projects,Settings,Usage", MenuOf(window));
        var line = ItemOf(window, Place.Usage)!;
        Assert.Equal((true, "Usage and cost, in the menu only while it is open", "", "Usage and cost. In the menu only while it is open"),
            (line.IsSelected, AutomationProperties.GetName(line), AutomationProperties.GetAcceleratorKey(line), line.ToolTip));
        line.Focus();
        await Type(window, Key.D8, ctrl: true);
        // It would go on in the page.
        Assert.Same(line, HeldIn(window));
        // With the arrows of the menu too, where the line goes away in the middle of the choice.
        await Type(window, Key.Up);
        Assert.IsType<SettingsPage>(window.Page);
        Assert.Equal("Accounts,Conversations,Agents,Subscriptions,Tools,Projects,Settings", MenuOf(window));
        Assert.Same(ItemOf(window, Place.Settings), HeldIn(window));

        // As when OmniGraft was closed with it.
        window.ComeBackTo("Usage");
        Assert.IsType<TokensPage>(window.Page);
        model.ShowPage(Place.Usage, true);
        await Settle(window);
        Assert.Equal(("Accounts,Usage,Conversations,Agents,Subscriptions,Tools,Projects,Settings", "Ctrl+2"), (MenuOf(window), LineOf(window, Place.Usage).Keys));
        Assert.IsType<TokensPage>(window.Page);
        window.Close();
    });

    [Fact]
    public void The_palette_opens_a_hidden_page_and_says_how_to_show_it_again() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        model.ShowPage(Place.Subscriptions, false);
        model.ShowPage(Place.Conversations, false);
        await Settle(window);
        foreach (var typed in new[] { "", "subscriptions" })
        {
            var found = new PaletteLines(window, model).For(typed).Lines.First(l => l.Place == "Page" && l.Name == "Subscriptions");
            Assert.Equal(("Hidden from the menu. Settings › Look shows it there again", ""), (found.Why, found.Keys));
        }
        Assert.Equal(("", "Ctrl+2"), new PaletteLines(window, model).For("").Lines.Where(l => l.Name == "Usage and cost").Select(l => (l.Why, l.Keys)).Single());
        var search = new PaletteLines(window, model).For("printer").Lines.Single(l => l.Name.StartsWith("Search conversations"));
        search.Go();
        Assert.IsType<ChatsPage>(window.Page);
        // Off is more than hidden.
        model.ShowConversations = false;
        await Settle(window);
        Assert.DoesNotContain(new PaletteLines(window, model).For("").Lines, l => l.Name == "Conversations");
        Assert.IsType<AccountsPage>(window.Go(Place.Conversations));
        window.Close();
    });

    [Fact]
    public void No_session_is_counted_for_a_menu_without_Agents() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var (model, window) = await OpenFrame(backend);
        Assert.True(model.AgentAlerts.IsShown());
        model.ShowPage(Place.Agents, false);
        await Settle(window);
        Assert.False(model.AgentAlerts.IsShown());
        window.ShowAgents();
        Assert.IsType<AgentsPage>(window.Page);
        Assert.True(model.AgentAlerts.IsShown());
        window.Go(Place.Accounts);
        Assert.False(model.AgentAlerts.IsShown());
        window.Close();
    });

    [Fact]
    public void Alt_and_an_arrow_move_a_page_with_the_keyboard_on_it() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var told = new List<string>();
        void Hear(string text) => told.Add(text);
        MainWindow.Told += Hear;
        try
        {
            model.ShowPage(Place.Conversations, false);
            await Settle(window);
            ItemOf(window, Place.Agents)!.Focus();
            var page = window.Page;
            await TypeWithAlt(window, Key.Up);
            // Past the one that is seen, not past the hidden one.
            Assert.Equal("Accounts,Agents,Usage,Subscriptions,Tools,Projects,Settings", MenuOf(window));
            Assert.Same(ItemOf(window, Place.Agents), HeldIn(window));
            Assert.Equal(("Agents: place 2 of 7", "Ctrl+2"), (told[^1], LineOf(window, Place.Agents).Keys));
            await TypeWithAlt(window, Key.Up);
            await TypeWithAlt(window, Key.Up);
            Assert.Equal("Agents,Accounts,Usage,Subscriptions,Tools,Projects,Settings", MenuOf(window));
            await TypeWithAlt(window, Key.Down);
            Assert.Equal("Accounts,Agents,Usage,Subscriptions,Tools,Projects,Settings", MenuOf(window));
            // Moving isn't opening.
            Assert.Same(page, window.Page);
        }
        finally { MainWindow.Told -= Hear; }
        window.Close();
    });

    private static Point MiddleOf(MainWindow window, Place page, double below = 0)
    {
        var line = ItemOf(window, page)!;
        return line.TranslatePoint(new(line.ActualWidth / 2, line.ActualHeight / 2 + below), window.Menu);
    }

    [Fact]
    public void The_menu_scrolls_while_a_page_is_held_at_its_edge() => OnWindowThread(async () =>
    {
        var (_, window) = await OpenFrame();
        (window.MinHeight, window.Height) = (0, 260);
        await Settle(window);
        var (drag, page) = (window.Dragging, window.Page);
        var scroller = Inside<ScrollViewer>(window.Menu).First();
        Assert.InRange(scroller.ScrollableHeight, 20, 1000);
        async Task Until(Func<bool> there) { for (var i = 0; !there(); i++) { Assert.True(i < 300); await Task.Delay(10); } await Settle(window); }

        drag.Press(LineOf(window, Place.Accounts), MiddleOf(window, Place.Accounts));
        drag.Over(new(20, window.Menu.ActualHeight + 30));
        // The mouse stays where it is, and the last line comes to it.
        await Until(() => scroller.VerticalOffset >= scroller.ScrollableHeight);
        Assert.Equal((LineOf(window, Place.Settings), true), drag.Spot);
        drag.Over(new(20, -30));
        await Until(() => scroller.VerticalOffset <= 0);
        drag.Over(new(20, window.Menu.ActualHeight + 30));
        await Until(() => scroller.VerticalOffset >= scroller.ScrollableHeight);
        drag.Let();
        await Settle(window);
        Assert.Equal("Usage,Conversations,Agents,Subscriptions,Tools,Projects,Settings,Accounts", MenuOf(window));
        Assert.Same(page, window.Page);
        // Afterwards it stays where it is.
        scroller.ScrollToVerticalOffset(0);
        await Task.Delay(150);
        await Settle(window);
        Assert.Equal(0, scroller.VerticalOffset);
        window.Close();
    });

    [Fact]
    public void A_page_is_dragged_to_where_the_line_shows() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var (drag, page) = (window.Dragging, window.Page);
        MenuPlace Line(Place its) => LineOf(window, its);
        drag.Press(Line(Place.Subscriptions), MiddleOf(window, Place.Subscriptions));
        // A hand that shakes only clicks.
        drag.Over(MiddleOf(window, Place.Subscriptions, 3));
        Assert.Null(drag.Dragged);
        drag.Over(MiddleOf(window, Place.Usage, -8));
        Assert.Equal((Line(Place.Subscriptions), (Line(Place.Usage), false), Drop.Above, true), (drag.Dragged, drag.Spot, Line(Place.Usage).Drop, Line(Place.Subscriptions).IsDragged));
        drag.Over(MiddleOf(window, Place.Usage, 8));
        Assert.Equal((Drop.Below, (Line(Place.Usage), true)), (Line(Place.Usage).Drop, drag.Spot));
        // A list that holds the mouse itself scrolls and chooses while the mouse is above or below it.
        Assert.IsType<ScrollViewer>(drag.Holder);
        drag.Over(new(20, -60));
        Assert.Equal((Line(Place.Accounts), false), drag.Spot);
        drag.Over(new(20, window.Menu.ActualHeight + 60));
        Assert.Null(drag.Spot);
        // As it would by scrolling.
        window.Menu.SelectedItem = Line(Place.Settings);
        await Settle(window);
        Assert.Equal((page, Line(Place.Accounts)), (window.Page, window.Menu.SelectedItem));
        // Beside itself it stays, and nothing says otherwise.
        drag.Over(MiddleOf(window, Place.Agents, 8));
        Assert.Equal((null, Drop.None, Drop.None), (drag.Spot, Line(Place.Usage).Drop, Line(Place.Agents).Drop));
        drag.Over(MiddleOf(window, Place.Usage, 8));
        drag.Let();
        Assert.Equal("Accounts,Usage,Subscriptions,Conversations,Agents,Tools,Projects,Settings", MenuOf(window));
        Assert.Equal((null, false, Drop.None), (drag.Dragged, Line(Place.Subscriptions).IsDragged, Line(Place.Usage).Drop));
        Assert.Same(page, window.Page);

        // Escape gives up.
        drag.Press(Line(Place.Settings), MiddleOf(window, Place.Settings));
        drag.Over(MiddleOf(window, Place.Accounts, -8));
        Assert.NotNull(drag.Spot);
        var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        window.RaiseEvent(escape);
        Assert.True(escape.Handled && drag.Dragged is null);
        drag.Let();
        Assert.Equal("Accounts,Usage,Subscriptions,Conversations,Agents,Tools,Projects,Settings", MenuOf(window));

        // A finger only chooses, and one that is hidden has no place.
        drag.Press(Line(Place.Settings), MiddleOf(window, Place.Settings), isTouch: true);
        drag.Over(MiddleOf(window, Place.Accounts, -8));
        Assert.Null(drag.Dragged);
        model.ShowPage(Place.Usage, false);
        window.Go(Place.Usage);
        await Settle(window);
        drag.Press(Line(Place.Usage), MiddleOf(window, Place.Usage));
        drag.Over(MiddleOf(window, Place.Accounts, -8));
        Assert.Null(drag.Dragged);
        // Nor is there one beside it.
        drag.Press(Line(Place.Accounts), MiddleOf(window, Place.Accounts));
        drag.Over(MiddleOf(window, Place.Usage));
        Assert.NotEqual(Line(Place.Usage), drag.Spot?.Beside);
        drag.Cancel();
        window.Close();
    });

    [Fact]
    public void A_click_opens_a_page_when_the_button_is_let_go() => OnWindowThread(async () =>
    {
        var (_, window) = await OpenFrame();
        bool Mouse(Place on, RoutedEvent what, MouseButton button = MouseButton.Left)
        {
            var e = new MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, button) { RoutedEvent = what };
            ItemOf(window, on)!.RaiseEvent(e);
            return e.Handled;
        }
        Mouse(Place.Agents, UIElement.PreviewMouseDownEvent);
        Assert.IsType<AccountsPage>(window.Page);
        Mouse(Place.Agents, UIElement.PreviewMouseUpEvent);
        Assert.IsType<AgentsPage>(window.Page);
        Assert.Same(ItemOf(window, Place.Agents), HeldIn(window));
        // Let go over another one, it is neither.
        Mouse(Place.Usage, UIElement.PreviewMouseDownEvent);
        Mouse(Place.Settings, UIElement.PreviewMouseUpEvent);
        Assert.IsType<AgentsPage>(window.Page);
        // The other button is only for the menu of the line.
        Assert.True(Mouse(Place.Usage, UIElement.PreviewMouseDownEvent, MouseButton.Right));
        await Settle(window);
        window.Close();
    });

    [Fact]
    public void The_menu_of_a_page_moves_hides_and_shows_it() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var told = new List<string>();
        MainWindow.Told += told.Add;
        window.Closed += (_, _) => MainWindow.Told -= told.Add;
        string Items(Place page) => string.Join(",", window.MenuFor(LineOf(window, page)).Items.OfType<MenuItem>().Select(i => $"{i.Header}".Replace("_", "") + (i.IsEnabled ? "" : " (off)")));
        async Task Do(Place page, string label)
        {
            window.MenuFor(LineOf(window, page)).Items.OfType<MenuItem>().Single(i => $"{i.Header}".Replace("_", "") == label).RaiseEvent(new(MenuItem.ClickEvent));
            await Settle(window);
        }
        Assert.Equal("Move up (off),Move down,Choose pages…", Items(Place.Accounts));
        Assert.Equal("Move up,Move down (off),Choose pages…", Items(Place.Settings));
        Assert.Equal("Open in its own window,Move up,Move down,Hide from the menu,Choose pages…", Items(Place.Usage));
        // How it comes back is said before it is gone, and what goes with it.
        string Tip(Place page) => (string)window.MenuFor(LineOf(window, page)).Items.OfType<MenuItem>().Single(i => $"{i.Header}".StartsWith("_Hide")).ToolTip;
        Assert.Contains("Choose pages…", Tip(Place.Usage));
        Assert.DoesNotContain("sessions", Tip(Place.Usage));
        Assert.Contains("how many sessions wait", Tip(Place.Agents));
        await Do(Place.Usage, "Move down");
        Assert.Equal("Accounts,Conversations,Usage,Agents,Subscriptions,Tools,Projects,Settings", MenuOf(window));

        // The open one is left, or it would seem to stay.
        window.Go(Place.Usage);
        await Do(Place.Usage, "Hide from the menu");
        Assert.IsType<AccountsPage>(window.Page);
        Assert.Equal("Accounts,Conversations,Agents,Subscriptions,Tools,Projects,Settings", MenuOf(window));
        // The page that is open now has the keyboard, and it is said.
        Assert.Same(ItemOf(window, Place.Accounts), HeldIn(window));
        Assert.Equal("Usage and cost is hidden from the menu. Ctrl+K still opens it. Accounts is open now", told[^1]);
        window.Go(Place.Usage);
        await Settle(window);
        window.MovePlace(LineOf(window, Place.Usage), up: true);
        Assert.Equal("Usage and cost is hidden from the menu. Settings › Look shows it there again, and then it can be moved", told[^1]);
        Assert.Equal("Open in its own window,Show in the menu,Choose pages…", Items(Place.Usage));
        await Do(Place.Usage, "Show in the menu");
        Assert.Equal("Accounts,Conversations,Usage,Agents,Subscriptions,Tools,Projects,Settings", MenuOf(window));
        Assert.IsType<TokensPage>(window.Page);

        await Do(Place.Subscriptions, "Choose pages…");
        var settings = Assert.IsType<SettingsPage>(window.Page);
        Assert.Same(settings.Look, settings.Category);
        var held = Assert.IsType<CheckBox>(HeldIn(window));
        Assert.Equal(("Show Subscriptions in the menu", true), (AutomationProperties.GetName(held), held.IsChecked));

        // With the key for it, on the line that has the keyboard.
        ItemOf(window, Place.Agents)!.Focus();
        var asked = (ContextMenuEventArgs)Activator.CreateInstance(typeof(ContextMenuEventArgs), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, [ItemOf(window, Place.Agents), true, -1.0, -1.0], null)!;
        asked.RoutedEvent = FrameworkElement.ContextMenuOpeningEvent;
        ItemOf(window, Place.Agents)!.RaiseEvent(asked);
        var menu = ItemOf(window, Place.Agents)!.ContextMenu;
        Assert.True(asked.Handled && menu.IsOpen);
        menu.IsOpen = false;
        await Settle(window);
        window.Close();
    });

    [Fact]
    public void Settings_list_the_pages_and_follow_the_menu() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var page = (SettingsPage)window.Go(Place.Settings);
        await Settle(window);
        List<PageLine> Lines() => page.PagesBox.List.Items.Cast<PageLine>().ToList();
        T Part<T>(Place its, string name) where T : FrameworkElement => Inside<T>(page.PagesBox).Single(e => e.Name == name && e.DataContext is PageLine line && line.Page == its);
        void Press(Button button) => ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
        Assert.Equal(Enum.GetValues<Place>(), Lines().Select(l => l.Page));
        foreach (var its in Enum.GetValues<Place>())
        {
            var stays = its is Place.Accounts or Place.Settings;
            Assert.Equal((!stays, !stays), (Part<CheckBox>(its, "ShownChoice").IsVisible, Part<CheckBox>(its, "ShownChoice").IsEnabled));
            Assert.Equal(stays ? 1 : 0, Inside<TextBlock>(page.PagesBox).Count(t => t.IsVisible && t.Text == "Always shown" && ((PageLine)t.DataContext).Page == its));
            // The same size beside every page.
            Assert.Equal(Part<Button>(Place.Usage, "UpButton").ActualHeight, Part<Button>(its, "UpButton").ActualHeight, 0.5);
        }
        Assert.Equal((false, false), (Part<Button>(Place.Accounts, "UpButton").IsEnabled, Part<Button>(Place.Settings, "DownButton").IsEnabled));

        Part<CheckBox>(Place.Agents, "ShownChoice").IsChecked = false;
        await Settle(window);
        Assert.Equal("Accounts,Usage,Conversations,Subscriptions,Tools,Projects,Settings", MenuOf(window));
        Assert.Contains("how many sessions wait", Lines().Single(l => l.Page == Place.Agents).Note);
        var down = Part<Button>(Place.Usage, "DownButton");
        down.Focus();
        Press(down);
        await Settle(window);
        Assert.Equal("Accounts,Conversations,Usage,Subscriptions,Tools,Projects,Settings", MenuOf(window));
        Assert.Same(Part<Button>(Place.Usage, "DownButton"), HeldIn(window));
        // Changed in the menu.
        window.MovePlace(LineOf(window, Place.Usage), up: true);
        await Settle(window);
        Assert.Equal(Enum.GetValues<Place>(), Lines().Select(l => l.Page));

        Assert.False(page.PagesBox.PutBackButton.IsEnabled);
        model.MovePage(Place.Settings, Place.Accounts, after: false);
        await Settle(window);
        page.PagesBox.PutBackButton.Focus();
        Press(page.PagesBox.PutBackButton);
        await Settle(window);
        Assert.Equal("Accounts,Usage,Conversations,Subscriptions,Tools,Projects,Settings", MenuOf(window));
        Assert.Same(Part<Button>(Place.Accounts, "DownButton"), HeldIn(window));
        Assert.Equal("Ctrl+7", model.Keys.Text(KeyAction.Settings));

        // What is off can't be shown here, and the line says where it can.
        model.ShowConversations = false;
        await Settle(window);
        var off = Part<CheckBox>(Place.Conversations, "ShownChoice");
        Assert.Equal((false, false), (off.IsEnabled, off.IsChecked));
        Assert.Contains("Show conversations", Lines().Single(l => l.Page == Place.Conversations).Note);
        model.ShowConversations = true;
        await Settle(window);
        Assert.Equal((true, false), (Part<CheckBox>(Place.Conversations, "ShownChoice").IsChecked, Part<CheckBox>(Place.Agents, "ShownChoice").IsChecked));
        page.SearchBox.Text = "subscriptions";
        await Settle(window);
        foreach (var typed in new[] { "subscriptions", "hide subscriptions", "reorder", "reorder pages", "sidebar", "hide page", "hide pages" })
            Assert.Contains(SettingFinder.Find(page.Categories.Children.Cast<SettingCategory>(), typed), f => f.Setting.Item is PageLine { Page: Place.Subscriptions });
        window.Close();
    });
}
