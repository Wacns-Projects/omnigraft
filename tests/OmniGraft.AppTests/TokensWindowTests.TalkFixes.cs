using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    /// The main window over conversations whose lists and clock the test can change.
    private static async Task<(FakeBackend Backend, Clock Clock, MainWindow Window, ChatsPage Page, ChatsModel Chats)> OpenChats(int count, Func<Chat, DateTimeOffset, Chat>? change = null)
    {
        var (backend, clock) = (new FakeBackend(), new Clock());
        backend.Conversations["work"] = new(Talks(backend, count).Select(c => change?.Invoke(c, clock.Now) ?? c).ToList());
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, Width = 1100, Height = 700 };
        window.Show();
        SetActiveWindow(new System.Windows.Interop.WindowInteropHelper(window).Handle);
        await Settle(window);
        var page = (ChatsPage)window.Go(Place.Conversations);
        var chats = (ChatsModel)page.DataContext;
        await Until(window, () => chats.Rows.Count == count && chats.Status.Length > 0);
        await Task.Delay(100);
        await Settle(window);
        return (backend, clock, window, page, chats);
    }

    private static List<Chat> Talks(FakeBackend backend, int count, double newest = 1)
    {
        var home = backend.Accounts().First(a => a.Name == "work");
        return Enumerable.Range(0, count).Select(i => ChatsModelTests.Made(home, $"t{i}", $"Talk {i}", newest + i * 0.01)).ToList();
    }

    private static void AddTalk(FakeBackend backend, string id, string title) => backend.Conversations["work"] =
        new([ChatsModelTests.Made(backend.Accounts().First(a => a.Name == "work"), id, title, 0.1), .. backend.Conversations["work"].Chats]);

    private static ListBoxItem HoldMenu(MainWindow window, Place place)
    {
        var line = (ListBoxItem)window.Menu.ItemContainerGenerator.ContainerFromItem(window.Menu.Items.Cast<MenuPlace>().Single(p => p.Place == place));
        line.Focus();
        Assert.Same(line, HeldIn(window));
        return line;
    }

    [Fact]
    public void An_open_conversation_does_not_cover_the_list() => OnWindowThread(async () =>
    {
        var backend = new DemoBackend();
        var (_, window) = await OpenFrame(backend);
        (window.Left, window.Top) = (60, 40);
        await Settle(window);
        var chat = backend.LoadChats(backend.Accounts().First(a => a is { Provider: Provider.Claude, IsDefault: true }), default).Chats[4];
        await window.OpenLinkAsync(ChatLink.To(chat)!);
        var reader = Assert.Single(window.Readers);
        await Settle(reader);
        Assert.Null(reader.Owner);
        // In the middle, as far as the screen has room for it.
        var area = SystemParameters.WorkArea;
        Assert.Equal(Math.Clamp(window.Left + (window.ActualWidth - reader.Width) / 2, area.Left, Math.Max(area.Left, area.Right - reader.Width)), reader.Left, 1.0);
        Assert.InRange(reader.Top, area.Top - 0.5, Math.Max(area.Top, area.Bottom - reader.Height) + 0.5);
        // By the clock.
        window.Hide();
        await Settle(reader);
        Assert.True(reader.IsVisible);
        window.Show();
        window.Close();
        await Settle(reader);
        Assert.False(reader.IsVisible);
        Assert.Empty(window.Readers);
    });

    [Fact]
    public void Coming_back_after_a_while_reads_the_list_again() => OnWindowThread(async () =>
    {
        var (backend, clock, window, page, chats) = await OpenChats(80);
        var list = (ListBox)page.FindName("List");
        chats.Selected = chats.Rows[40];
        list.ScrollIntoView(chats.Rows[40]);
        await Settle(window);
        var chosen = chats.Selected!;
        double TopOf() => ((ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(chosen)).TranslatePoint(default, list).Y;
        var top = TopOf();

        AddTalk(backend, "new", "Begun meanwhile");
        clock.Now += TimeSpan.FromSeconds(20);
        window.Go(Place.Accounts);
        await Settle(window);
        window.Go(Place.Conversations);
        await Task.Delay(200);
        await Settle(window);
        Assert.Equal(80, chats.Rows.Count);

        clock.Now += TimeSpan.FromMinutes(1);
        window.Go(Place.Accounts);
        await Settle(window);
        window.Go(Place.Conversations);
        await Until(window, () => chats.Rows.Count == 81);
        await Task.Delay(100);
        await Settle(window);
        Assert.Same(chosen, chats.Selected);
        Assert.Equal(top, TopOf(), 1.0);

        // Also from the clock's side of the screen, and with what is being looked for.
        chats.Search = "Begun";
        await Until(window, () => chats.Rows.Count == 1 && !chats.IsSearching);
        AddTalk(backend, "newer", "Begun later");
        clock.Now += TimeSpan.FromMinutes(2);
        window.Hide();
        window.Show();
        await Until(window, () => chats.Rows.Count == 2);
        Assert.Equal("Begun", chats.Search);
        window.Close();
    });

    [Fact]
    public void Coming_back_after_the_accounts_changed_reads_the_list_again() => OnWindowThread(async () =>
    {
        var (backend, _, window, _, chats) = await OpenChats(3);
        window.Go(Place.Accounts);
        backend.Hidden = "work";
        await ((MainModel)window.DataContext).LoadAsync();
        await Settle(window);
        window.Go(Place.Conversations);
        await Until(window, () => chats.Rows.Count == 0);
        window.Close();
    });

    [Fact]
    public void The_keys_of_Conversations_work_from_the_menu() => OnWindowThread(async () =>
    {
        var (backend, _, window, page, chats) = await OpenChats(3);
        HoldMenu(window, Place.Conversations);
        AddTalk(backend, "new", "Begun meanwhile");
        await Type(window, Key.F5);
        await Until(window, () => chats.Rows.Count == 4);
        HoldMenu(window, Place.Conversations);
        await Type(window, Key.F, ctrl: true);
        Assert.Same(page.FindName("SearchBox"), HeldIn(window));
        chats.Search = "Begun";
        await Until(window, () => chats.Rows.Count == 1 && !chats.IsSearching);
        HoldMenu(window, Place.Conversations);
        await Type(window, Key.Escape);
        Assert.Equal(("", true), (chats.Search, window.IsVisible));
        window.Close();
    });

    [Fact]
    public void The_menu_keeps_the_keyboard_when_Conversations_opens() => OnWindowThread(async () =>
    {
        var (backend, _, window, _, chats) = await OpenChats(3);
        var line = HoldMenu(window, Place.Conversations);
        AddTalk(backend, "new", "Begun meanwhile");
        await chats.LoadAsync();
        await Task.Delay(100);
        await Settle(window);
        Assert.Equal(4, chats.Rows.Count);
        Assert.Same(line, HeldIn(window));
        window.Close();
    });

    [Fact]
    public void The_list_of_helpers_goes_with_the_page() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(new DemoBackend());
        var page = (ChatsPage)window.Go(Place.Conversations);
        var chats = (ChatsModel)page.DataContext;
        await Until(window, () => chats.Rows.Count == 40);
        page.OpenHelpers(chats.Rows[0]);
        var helpers = Assert.Single(window.OwnedWindows.OfType<HelpersWindow>());
        Assert.True(helpers.IsVisible);
        model.ShowConversations = false;
        await Settle(window);
        Assert.False(helpers.IsVisible);
        window.Close();
    });

    [Fact]
    public void A_notification_waits_for_the_open_dialog() => OnWindowThread(async () =>
    {
        var (_, window) = await OpenFrame(new FakeBackend());
        var dialog = new Window { Owner = window, Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, Width = 200, Height = 100 };
        Place? during = null;
        dialog.Loaded += (_, _) => dialog.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            try
            {
                window.ShowAgents();
                window.ShowAgents();
                during = ((MenuPlace)window.Menu.SelectedItem).Place;
            }
            finally { dialog.Close(); }
        });
        dialog.ShowDialog();
        await Settle(window);
        Assert.Equal(Place.Accounts, during);
        Assert.IsType<AgentsPage>(window.Page);
        window.Go(Place.Accounts);
        window.ShowAgents();
        Assert.IsType<AgentsPage>(window.Page);
        window.Close();
    });

    [Fact]
    public void Without_sessions_the_keyboard_and_the_voice_still_come_to_the_page() => OnWindowThread(async () =>
    {
        var (_, window) = await OpenFrame(new FakeBackend());
        var said = new List<string>();
        void Hear(UIElement text) { if (text.Dispatcher == window.Dispatcher && text is TextBlock its) said.Add(its.Text); }
        MainWindow.Announced += Hear;
        try
        {
            var page = (AgentsPage)window.GoTo(Place.Agents);
            var awake = (ComboBox)page.FindName("AwakeBox");
            await Until(window, () => ((AgentsModel)page.DataContext).EmptyText.Length > 0);
            await Settle(window);
            Assert.Same(awake, HeldIn(window));
            Assert.Contains(said, t => t.StartsWith("No session"));
            window.GoTo(Place.Accounts);
            said.Clear();
            window.GoTo(Place.Agents);
            await Settle(window);
            Assert.Same(awake, HeldIn(window));
            Assert.Contains(said, t => t.StartsWith("No session"));
        }
        finally { MainWindow.Announced -= Hear; window.Close(); }
    });

    [Fact]
    public void Keeping_the_PC_awake_stays_in_hand_when_a_session_ends() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var home = backend.Accounts().First(a => a.Name == "work");
        IReadOnlyList<Agent> one = [new(home, "a", AgentState.Working, null) { Folder = @"C:\work\shop" }];
        backend.Sessions = _ => one;
        var model = new AgentsModel(backend, backend.Accounts, () => AppTests.Now, default);
        var window = new PageWindow(new AgentsPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, Width = 480, Height = 700 };
        window.Show();
        SetActiveWindow(new System.Windows.Interop.WindowInteropHelper(window).Handle);
        await Until(window, () => model.Rows.Count == 1);
        await Settle(window);
        var (awake, part, there) = ((ComboBox)window.FindName("AwakeBox"), (FrameworkElement)window.FindName("AwakePart"), (Panel)window.FindName("AwakeThere"));
        Assert.Same(there, part.Parent);
        awake.Focus();
        backend.Sessions = _ => [];
        await Until(window, () => model.Rows.Count == 0);
        Assert.NotSame(there, part.Parent);
        Assert.Same(awake, HeldIn(window));
        Assert.True(awake.IsKeyboardFocusWithin);

        // One who is choosing isn't interrupted.
        awake.IsDropDownOpen = true;
        await Settle(window);
        Assert.True(awake.IsDropDownOpen);
        backend.Sessions = _ => one;
        await Until(window, () => model.Rows.Count == 1);
        Assert.True(awake.IsDropDownOpen);
        awake.IsDropDownOpen = false;
        await Settle(window);
        Assert.Same(there, part.Parent);
        Assert.True(awake.IsVisible);
        Assert.Same(awake, HeldIn(window));
        window.Close();
    });

    [Fact]
    public void The_menu_counts_the_waiting_ones_while_their_page_is_open() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var (model, window) = await OpenFrame(backend);
        var home = backend.Accounts().First(a => a.Name == "work");
        Agent One(string id, AgentState state) => new(home, id, state, null) { Folder = @"C:\work\shop" };
        backend.Sessions = _ => [One("a", AgentState.Waiting), One("b", AgentState.Working), One("c", AgentState.Waiting) with { IsBackground = true }];
        var place = window.Menu.Items.Cast<MenuPlace>().Single(p => p.Place == Place.Agents);
        window.Go(Place.Agents);
        await Until(window, () => place.Count == "1");
        // The look of the notifications, of which none is on.
        await model.AgentAlerts.LookAsync();
        Assert.Equal("1", place.Count);
        // Another page keeps the number, and looks again by itself.
        window.Go(Place.Accounts);
        await Settle(window);
        Assert.Equal("1", place.Count);
        var told = 0;
        model.AgentAlerts.Told += (_, _, _) => told++;
        // Away from the screen nobody looks, and an old number would mislead.
        window.Hide();
        await Until(window, () => place.Count == "");
        var looks = 0;
        backend.Sessions = _ => { looks++; return [One("a", AgentState.Waiting), One("d", AgentState.Waiting)]; };
        await model.AgentAlerts.LookAsync();
        Assert.Equal((0, ""), (looks, place.Count));
        window.Show();
        await Until(window, () => place.Count == "2");
        // Calmly: the next one is only due after a while.
        await model.AgentAlerts.LookAsync();
        Assert.Equal((1, 0), (looks, told));
        model.ShowConversations = false;
        await Settle(window);
        Assert.Equal(0, model.AgentAlerts.Waiting);
        await model.AgentAlerts.LookAsync();
        Assert.Equal(1, looks);
        model.ShowConversations = true;
        await Until(window, () => place.Count == "2");
        // With a notification on, its own look counts.
        model.AlertWhenAgentWaits = true;
        backend.Sessions = _ => [One("a", AgentState.Waiting)];
        await model.AgentAlerts.LookAsync();
        Assert.Equal("1", place.Count);
        window.Close();
    });

    [Fact]
    public void What_waits_is_written_in_the_colour_of_text() => OnWindowThread(async () =>
    {
        var demo = new DemoBackend();
        var model = new AgentsModel(demo, demo.Accounts, () => DateTimeOffset.Now, default);
        var window = new PageWindow(new AgentsPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, Width = 900, Height = 700 };
        // Tests run without the theme, whose colour this is.
        window.Resources["SystemFillColorCautionBrush"] = System.Windows.Media.Brushes.Orange;
        window.Show();
        await Until(window, () => model.Rows.Count == 4);
        var texts = Inside<TextBlock>((ListBox)window.FindName("List")).Where(t => t.DataContext == model.Rows[0]).ToList();
        var waits = texts.Single(t => t.Text == model.Rows[0].WaitText);
        Assert.True(waits.IsVisible);
        Assert.Equal(texts.Single(t => t.Text == model.Rows[0].Title).Foreground.ToString(), waits.Foreground.ToString());
        window.Close();
    });

    [Theory]
    [InlineData("es-ES")]
    [InlineData("en-US")]
    [InlineData("el-GR")]
    public void The_longest_date_fits_in_its_column(string culture) => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var home = backend.Accounts().First(a => a.Name == "work");
        var hours = new[] { new DateTimeOffset(AppTests.Now.Year - 1, 9, 24, 22, 32, 0, AppTests.Now.Offset), new(AppTests.Now.Year, 9, 24, 22, 32, 0, AppTests.Now.Offset) }.Select(d => (AppTests.Now - d).TotalHours).Where(h => h > 0);
        backend.Conversations["work"] = new(hours.Select((h, i) => ChatsModelTests.Made(home, $"d{i}", $"Dated {i}", h)).ToList());
        var model = new ChatsModel(backend, backend.Accounts, () => AppTests.Now, CancellationToken.None);
        var window = Shown(model, 1000, 700);
        await Until(window, () => model.Rows.Count > 0);
        foreach (var row in model.Rows)
        {
            var text = Inside<TextBlock>((ListBox)window.FindName("List")).Single(t => t.Name == "TimeText" && t.DataContext == row);
            Assert.True(text.IsVisible);
            var alone = new TextBlock { Text = text.Text, FontSize = text.FontSize, FontFamily = text.FontFamily };
            alone.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            // A text that is cut off still names its whole width.
            var room = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(text).Width - text.Margin.Left - text.Margin.Right;
            Assert.True(alone.DesiredSize.Width <= room, $"{text.Text}: {alone.DesiredSize.Width} in {room}");
            Assert.Equal(row.When, text.ToolTip);
        }
        window.Close();
    }, culture);

    [Fact]
    public void An_old_answer_about_a_copy_is_gone_when_the_person_comes_back() => OnWindowThread(async () =>
    {
        var (backend, _, window, _, chats) = await OpenChats(2);
        await chats.KeepAsync(backend.Conversations["work"].Chats.Select(c => c with { File = System.IO.Path.Combine(TokenRecords.Home(c.Home), c.Id + ".jsonl") }).ToList());
        await Settle(window);
        Assert.NotEqual("", chats.Kept);
        window.Go(Place.Accounts);
        await Settle(window);
        Assert.Equal("", chats.Kept);
        window.Close();
    });

    [Fact]
    public void What_could_not_be_read_is_said_whole_with_large_text() => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = 2.25;
        try
        {
            var demo = new DemoBackend();
            var model = new ChatsModel(demo, demo.Accounts, () => DateTimeOffset.Now, CancellationToken.None);
            var window = Shown(model, 1000, 620);
            await Until(window, () => model.Rows.Count == 40 && model.Status.Contains("read"));
            var status = (TextBlock)window.FindName("StatusText");
            Assert.True(status.IsVisible && model.KeepText.Length > 0);
            var first = model.Status[..(model.Status.IndexOf('.') + 1)];
            Assert.Contains("couldn’t be read", first);
            // As much as the lines that are shown can hold.
            var alone = new TextBlock { Text = first, FontSize = status.FontSize, FontFamily = status.FontFamily, TextWrapping = status.TextWrapping };
            alone.Measure(new(status.ActualWidth, double.PositiveInfinity));
            Assert.True(alone.DesiredSize.Height <= status.ActualHeight + 0.5 && alone.DesiredSize.Width <= status.ActualWidth, $"{alone.DesiredSize} in {status.RenderSize}");
            if (status.TextWrapping == TextWrapping.NoWrap)
            {
                alone.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
                Assert.True(alone.DesiredSize.Width <= status.ActualWidth, $"{alone.DesiredSize.Width} in {status.ActualWidth}");
            }
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });
}
