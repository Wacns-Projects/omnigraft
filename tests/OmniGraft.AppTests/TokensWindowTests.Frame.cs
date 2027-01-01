using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// The window around the pages: its menu, and the details beside the accounts.
public sealed partial class TokensWindowTests
{
    internal static async Task<(MainModel Model, MainWindow Window)> OpenFrame(IBackend? backend = null, double width = 1180, double height = 780, Action<MainModel>? before = null)
    {
        var model = new MainModel(backend ?? new DemoBackend(), backend is FakeBackend ? () => AppTests.Now : null);
        before?.Invoke(model);
        await model.LoadAsync();
        await Task.WhenAll(model.PollAsync(), model.RefreshAsync());
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        LetGrow(window);
        (window.Width, window.Height) = (width, height);
        window.Show();
        SetActiveWindow(new WindowInteropHelper(window).Handle);
        await Settle(window);
        return (model, window);
    }

    /// Windows keeps a window about as small as the screen, and GitHub's is 1024 wide.
    private static void LetGrow(Window window) => HwndSource.FromHwnd(new WindowInteropHelper(window).EnsureHandle()).AddHook((nint _, int message, nint _, nint sizes, ref bool _) =>
    {
        // WM_GETMINMAXINFO, whose fifth point is the largest size.
        if (message == 0x24) { Marshal.WriteInt32(sizes, 32, 10_000); Marshal.WriteInt32(sizes, 36, 10_000); }
        return 0;
    });

    [Fact]
    public void A_window_here_can_be_larger_than_the_screen() => OnWindowThread(async () =>
    {
        var (_, window) = await OpenFrame(width: SystemParameters.MaximumWindowTrackWidth + 300);
        Assert.Equal(SystemParameters.MaximumWindowTrackWidth + 300, window.ActualWidth, 1.0);
        window.Width += 200;
        await Settle(window);
        Assert.Equal(SystemParameters.MaximumWindowTrackWidth + 500, window.ActualWidth, 1.0);
        window.Close();
    });

    /// The fill of a chosen row can't be told from the others in high contrast, and cards have a fill of their own.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_chosen_account_has_a_mark_in_every_layout(bool cards) => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(before: m => m.Layout = cards ? Layout.Cards : Layout.Full);
        List<System.Windows.Shapes.Rectangle> Marks() => Inside<System.Windows.Shapes.Rectangle>(window.Accounts).Where(r => r.Name == "Mark" && r.IsVisible).ToList();
        Assert.Empty(Marks());
        var row = model.Groups.SelectMany(g => g.Rows).First();
        window.Accounts.Choose(row);
        await Settle(window);
        Assert.Same(row, Assert.Single(Marks()).DataContext);
        window.Close();
    });

    [Fact]
    public void The_offer_to_import_is_below_the_accounts_and_can_be_put_off() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        Assert.NotEqual("", model.ImportOffer);
        var later = Assert.Single(Inside<Button>(window.Accounts), b => Equals(b.Content, "Not now") && b.IsVisible);
        var last = Inside<TextBlock>(window.Accounts).Last(t => t.IsVisible && t.DataContext is AccountRow && t.Text == model.Rows.Last().Name);
        Assert.True(later.TranslatePoint(default, window).Y > last.TranslatePoint(default, window).Y);
        Assert.True(later.Focus());
        later.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await Settle(window);
        Assert.Equal(("", false), (model.ImportOffer, later.IsVisible));
        // The keyboard stays at the end of the list.
        Assert.Same(model.Rows.Last(), Assert.IsAssignableFrom<FrameworkElement>(Keyboard.FocusedElement).DataContext);
        // Reading everything again doesn't bring it back.
        await model.RefreshAsync(asked: true);
        await Settle(window);
        Assert.Equal(("", false), (model.ImportOffer, later.IsVisible));
        window.Close();
    });

    [Fact]
    public void An_account_shows_its_note_in_the_list() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var row = model.Groups.SelectMany(g => g.Rows).First(r => r.Note.Length > 0);
        Assert.Contains(Inside<TextBlock>(window.Accounts), t => t.Name == "NoteText" && t.IsVisible && t.Text == row.Note);
        window.Close();
    });

    /// As if the key were pressed where the keyboard is, with Ctrl held or not.
    internal static async Task Type(Window window, Key key, bool ctrl = false)
    {
        var keys = new byte[256];
        if (ctrl) keys[0x11] = keys[0xA2] = 0x80;
        SetKeyboardState(keys);
        try
        {
            Assert.Equal(ctrl ? ModifierKeys.Control : ModifierKeys.None, Keyboard.Modifiers);
            var on = FocusManager.GetFocusedElement(window) as UIElement ?? window;
            foreach (var half in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.KeyDownEvent })
            {
                var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key) { RoutedEvent = half };
                on.RaiseEvent(e);
                if (e.Handled) break;
            }
        }
        finally { SetKeyboardState(new byte[256]); }
        await Settle(window);
        await Settle(window);
    }

    private static object? HeldIn(Window window) => FocusManager.GetFocusedElement(window);
    private static bool IsIn(Visual whole, object? part) => part is Visual its && whole.IsAncestorOf(its);
    private static List<Place> PlacesOf(MainWindow window) => window.Menu.Items.Cast<MenuPlace>().Select(p => p.Place).ToList();
    private static Button DetailsOf(MainWindow window, AccountRow row) => Inside<Button>(window.Accounts).Single(b => b.DataContext == row && Equals(b.Tag, "details"));
    private static List<Button> LinesIn(DependencyObject whole) => Inside<Button>(whole).Where(b => b.DataContext is ActionLine && b.IsVisible).ToList();

    /// Until the page itself is as wide as this.
    internal static async Task Widen(MainWindow window, double page)
    {
        window.Width += (page - window.Page.ActualWidth) * TextSize.Scale;
        await Settle(window);
        // The menu can have changed its width meanwhile.
        window.Width += (page - window.Page.ActualWidth) * TextSize.Scale;
        await Settle(window);
        Assert.Equal(page, window.Page.ActualWidth, 0.5);
    }

    private static async Task WithText(double scale, Func<Task> work)
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try { await work(); }
        finally { TextSize.Scale = before; }
    }

    [Fact]
    public void Ctrl_and_a_number_open_each_place_with_the_keyboard_in_it_and_it_stays_as_it_was() => OnWindowThread(async () =>
    {
        var (_, window) = await OpenFrame();
        var wanted = new[] { typeof(AccountsPage), typeof(TokensPage), typeof(ChatsPage), typeof(AgentsPage), typeof(SubscriptionsPage), typeof(ToolsPage), typeof(ProjectsPage), typeof(SettingsPage) };
        Assert.Equal(Enum.GetValues<Place>(), PlacesOf(window));
        var pages = new List<AppPage>();
        for (var i = 0; i < wanted.Length; i++)
        {
            await Type(window, Key.D1 + i, ctrl: true);
            Assert.IsType(wanted[i], window.Page);
            Assert.Equal((Place)i, ((MenuPlace)window.Menu.SelectedItem).Place);
            // The sessions are looked for first.
            await Until(window, () => IsIn(window.Page, HeldIn(window)));
            Assert.True(((UIElement)HeldIn(window)!).IsVisible, $"{window.Page.Title}: {HeldIn(window)}");
            Assert.Equal(window.Page, Assert.Single(window.Pages.Children.Cast<AppPage>(), p => p.IsVisible));
            Assert.Equal(window.Page.Title, AutomationProperties.GetName(window.Page));
            pages.Add(window.Page);
        }
        for (var i = 0; i < wanted.Length; i++)
        {
            await Type(window, Key.D1 + i, ctrl: true);
            Assert.Same(pages[i], window.Page);
        }
        var lines = window.Menu.Items.Cast<MenuPlace>().Select(p => (ListBoxItem)window.Menu.ItemContainerGenerator.ContainerFromItem(p)).ToList();
        Assert.Equal(["Accounts", "Usage and cost", "Conversations", "Agents, 1 waiting for you", "Subscriptions", "Tools and skills", "Projects", "Settings"], lines.Select(AutomationProperties.GetName));
        Assert.Equal(Enumerable.Range(1, 8).Select(i => $"Ctrl+{i}"), lines.Select(AutomationProperties.GetAcceleratorKey));
        Assert.Equal("Agents (Ctrl+4)", lines[3].ToolTip);
        window.Close();
    });

    [Fact]
    public void Without_conversations_their_places_are_gone_and_the_numbers_close_up() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        window.Go(Place.Agents);
        model.ShowConversations = false;
        await Settle(window);
        Assert.IsType<AccountsPage>(window.Page);
        Assert.Equal([Place.Accounts, Place.Usage, Place.Subscriptions, Place.Tools, Place.Projects, Place.Settings], PlacesOf(window));
        Assert.DoesNotContain(window.Pages.Children.Cast<AppPage>(), p => p is AgentsPage or ChatsPage);
        foreach (var gone in new[] { Place.Conversations, Place.Agents }) Assert.IsType<AccountsPage>(window.Go(gone));
        await Type(window, Key.D3, ctrl: true);
        Assert.IsType<SubscriptionsPage>(window.Page);
        await Type(window, Key.D7, ctrl: true);
        Assert.IsType<SubscriptionsPage>(window.Page);
        model.ShowConversations = true;
        await Settle(window);
        Assert.Equal(Enum.GetValues<Place>(), PlacesOf(window));
        Assert.IsType<SubscriptionsPage>(window.Page);
        window.Close();
    });

    [Fact]
    public void The_menu_tells_how_many_sessions_wait() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var (model, window) = await OpenFrame(backend);
        var home = backend.Accounts().First(a => a.Name == "work");
        Agent One(string id, AgentState state) => new(home, id, state, null) { Folder = @"C:\work\shop" };
        var place = window.Menu.Items.Cast<MenuPlace>().Single(p => p.Place == Place.Agents);
        model.AlertWhenAgentWaits = true;
        backend.Sessions = _ => [One("a", AgentState.Waiting), One("b", AgentState.Working), One("c", AgentState.Waiting)];
        await model.AgentAlerts.LookAsync();
        await Settle(window);
        var line = (ListBoxItem)window.Menu.ItemContainerGenerator.ContainerFromItem(place);
        Assert.Equal(("2", "Agents, 2 waiting for you"), (place.Count, AutomationProperties.GetName(line)));
        var badge = Inside<TextBlock>(line).Single(t => t.Text == "2");
        Assert.True(badge.IsVisible);
        // Also when there is only room for the pictures, and inside its line.
        window.Width = 500;
        await Settle(window);
        Assert.True(window.IsRail && badge.IsVisible);
        var box = badge.TransformToAncestor(window.Menu).TransformBounds(new(badge.RenderSize));
        Assert.True(box.Left >= 0 && box.Right <= window.Menu.ActualWidth && box.Top >= 0, $"{box}");
        backend.Sessions = _ => [One("a", AgentState.Working)];
        await model.AgentAlerts.LookAsync();
        await Settle(window);
        Assert.Equal(("", "Agents", false), (place.Count, AutomationProperties.GetName(line), badge.IsVisible));
        // The number doesn't need a notification, only a window to be seen in.
        backend.Sessions = _ => [One("a", AgentState.Waiting)];
        await model.AgentAlerts.LookAsync();
        Assert.Equal("1", place.Count);
        model.AlertWhenAgentWaits = false;
        await model.AgentAlerts.LookAsync();
        Assert.Equal("1", place.Count);
        window.Hide();
        await Until(window, () => place.Count == "");
        window.Close();
    });

    [Theory]
    [InlineData(1000, "beside")]
    [InlineData(920, "beside")]
    [InlineData(919, "over")]
    [InlineData(560, "over")]
    [InlineData(559, "fills")]
    [InlineData(400, "fills")]
    public void The_details_stand_where_there_is_room_and_hide_nothing_the_keyboard_can_reach(double width, string how) => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var page = window.Accounts;
        await Widen(window, width);
        var row = model.Rows.First(r => r.Note.Length > 0);
        var (pane, body) = (page.Pane, page.Body);
        Assert.False(pane.IsVisible);
        page.Choose(row);
        await Settle(window);
        Rect Box(FrameworkElement of) => of.TransformToAncestor(page).TransformBounds(new(of.RenderSize));
        Assert.Equal((true, how != "fills"), (pane.IsVisible, body.IsVisible));
        Assert.Equal(width, Box(pane).Right, 0.5);
        Assert.Equal(how == "fills" ? width : 312, pane.ActualWidth, 0.5);
        Assert.Equal(how == "beside" ? width - 312 : width, body.ActualWidth, 0.5);
        // All around with Tab.
        page.TakeKeyboard();
        await Settle(window);
        var reached = new HashSet<object>();
        while (reached.Add(Keyboard.FocusedElement))
        {
            // A link isn't a control.
            _ = Keyboard.FocusedElement is UIElement held ? held.MoveFocus(new(FocusNavigationDirection.Next)) : ((ContentElement)Keyboard.FocusedElement).MoveFocus(new(FocusNavigationDirection.Next));
            await Settle(window);
        }
        Assert.Contains(reached, r => IsIn(pane, r));
        Assert.Contains(reached, r => IsIn(window.Menu, r));
        Assert.Equal(how == "beside", reached.Any(r => IsIn(body, r)));
        page.Choose(null);
        await Settle(window);
        Assert.Equal((false, true, width), (pane.IsVisible, body.IsVisible, Math.Round(body.ActualWidth)));
        Assert.Equal(KeyboardNavigationMode.Continue, KeyboardNavigation.GetTabNavigation(body));
        window.Close();
    });

    [Theory]
    [InlineData(1000)]
    [InlineData(700)]
    [InlineData(400)]
    public void Escape_closes_the_details_and_the_keyboard_goes_back_to_their_button(double width) => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        await Widen(window, width);
        var page = window.Accounts;
        var row = model.Rows.First(r => r.Note.Length > 0);
        var button = DetailsOf(window, row);
        var peer = (IExpandCollapseProvider)UIElementAutomationPeer.CreatePeerForElement(button).GetPattern(PatternInterface.ExpandCollapse);
        Assert.Equal(ExpandCollapseState.Collapsed, peer.ExpandCollapseState);
        button.Focus();
        button.RaiseEvent(new(ButtonBase.ClickEvent));
        await Settle(window);
        Assert.Equal((row, ExpandCollapseState.Expanded), (page.Chosen, peer.ExpandCollapseState));
        Assert.True(IsIn(page.Pane, HeldIn(window)));
        await Type(window, Key.Escape);
        Assert.Null(page.Chosen);
        Assert.Same(button, HeldIn(window));
        Assert.Equal(ExpandCollapseState.Collapsed, peer.ExpandCollapseState);

        // The keyboard is in the menu, as after a click on a row.
        page.Choose(row);
        ((ListBoxItem)window.Menu.ItemContainerGenerator.ContainerFromIndex(0)).Focus();
        await Type(window, Key.Escape);
        Assert.Null(page.Chosen);

        // Closed while a question about the account is in front, such as after Remove.
        button.RaiseEvent(new(ButtonBase.ClickEvent));
        await Settle(window);
        LinesIn(page.Pane)[^1].Focus();
        var question = new Window { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, Owner = window };
        question.Show();
        SetActiveWindow(new WindowInteropHelper(question).Handle);
        await Settle(window);
        page.Choose(null);
        await Settle(window);
        question.Close();
        Assert.Same(button, HeldIn(window));
        window.Close();
    });

    [Fact]
    public void Everything_that_can_be_done_with_an_account_is_in_its_menu_and_in_its_details() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Antigravity = true, ChatGpts = { ["second"] = null } };
        backend.Open.UnionWith(["work", "Default"]);
        var (model, window) = await OpenFrame(backend);
        await model.WatchAsync(@"C:\Users\x\.claude");
        await model.PollAsync();
        var page = window.Accounts;
        Assert.Equal(["Open", "Limits", "Account", "Arrange", "Remove"], page.Actions.Select(a => ActionGroup.NameOf(a.Group)).Distinct());
        Assert.Contains(model.Rows, r => r.Account.LimitsOnly);
        Assert.Contains(model.Rows, r => r.CanClose);
        foreach (var row in model.Rows.ToList())
        {
            // As it was in the menu before there were details.
            var wanted = new (string, bool)[]
            {
                ("Open _terminal as this account", row.OpensApart), ("Open terminal in OmniGraft", row.OpensApart), ("Open terminal in _another folder…", row.OpensApart), ("Remote control from your phone…", row.OpensApart && AppParts.HasRemoteControl(row.Provider)), ("Open terminal in Linux", row.OpensApart && Linux.CanUse(row.Account)), (row.BrowserAction, row.OpensApart), (row.Provider == Provider.Claude ? "Chats, pro_jects and artifacts online…" : "Usage and chats online…", OnlinePages.CanHave(row.Account)), ("Show _folder", true), ("Restart…", row.CanQuit), ("_Close…", row.CanClose), ("_Quit…", row.CanQuit),
                ("Refr_esh usage", row.ChecksUsage), ("L_imits in detail…", row.HasLimits), ("Status _line in the terminal…", !row.Account.LimitsOnly), ("Own figures…", true), (row.SignInAction, row.SignsIn), ("Colour, ta_gs and note…", true), ("Terminal _options…", row.OpensApart), ("Settings and per_missions…", CodeSettings.Has(row.Account)), ("S_hort command and project folders…", row.OpensApart), ("Share con_versations…", ChatShares.CanShare(row.Account) && model.CanShareWith(row).Count > 0), ("Share setup…", model.SetupSources(row).Count > 0), ("Move its files…", model.CanMoveFiles(row)),
                ("Google Cloud project…", GoogleProject.CanSet(row.Account)), ("Login file…", LoginFile.Has(row.Account) && row.SignIn is { SignedIn: true }), ("Repair command sandbox…", LoginFile.Has(row.Account)), ("Re_name…", row.IsExtra),
                ("Move _up", row.ShowsMove), ("Move do_wn", row.ShowsMove), ("Create _desktop shortcut", row.OpensApart), ("_Remove…", row.IsExtra),
            }.Where(w => w.Item2).Select(w => w.Item1).ToList();
            var menu = page.MenuFor(row);
            var items = menu.Items.OfType<MenuItem>().Select(i => (string)i.Header).ToList();
            Assert.Equal(wanted, items);
            // Two with the same letter would only take turns.
            var letters = items.Where(i => i.Contains('_')).Select(i => char.ToLowerInvariant(i[i.IndexOf('_') + 1])).ToList();
            Assert.Equal(letters.Distinct(), letters);
            page.Choose(row);
            await Settle(window);
            var lines = LinesIn(page.Pane);
            Assert.Equal(wanted.Select(w => w.Replace("_", "")).Order(), lines.Select(b => ((ActionLine)b.DataContext).Text).Order());
            Assert.All(lines, b => Assert.EndsWith(", " + row.FullName, AutomationProperties.GetName(b)));
            Assert.Equal(row.CanOpen, page.Pane.OpenButton.IsVisible);
            if (row.IsExtra) Assert.True(((ActionLine)lines[^1].DataContext).Removes);
        }

        // What is chosen is done to this account, from either.
        var work = model.Rows.Single(r => r.Name == "work");
        page.Choose(work);
        await Settle(window);
        Assert.Equal("", work.Asked);
        LinesIn(page.Pane).Single(b => ((ActionLine)b.DataContext).Text == "Refresh usage").RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(window, () => !work.Reading && work.Asked.Length > 0);
        Assert.All(model.Rows.Where(r => r != work), r => Assert.Equal("", r.Asked));
        // The answer stands there, and is there to be read out.
        Assert.Equal(work.Answer, page.Pane.Saying(work.Answer)?.Text);
        backend.Browsers.Add("work");
        page.MenuFor(work).Items.OfType<MenuItem>().Single(i => (string)i.Header == work.BrowserAction).RaiseEvent(new(MenuItem.ClickEvent));
        await Until(window, () => work.Opened.Length > 0);
        Assert.True(page.Pane.Saying(work.Opened) is { } said && IsIn(page.Pane.Others, said));
        window.Close();
    });

    [Fact]
    public void The_keyboard_stays_on_an_action_when_the_account_opens_or_closes() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var (model, window) = await OpenFrame(backend);
        var (page, row) = (window.Accounts, model.Rows.Single(r => r.Name == "work"));
        page.Choose(row);
        await Settle(window);
        string Held() => HeldIn(window) is Button { IsVisible: true } b ? b.DataContext is ActionLine l ? l.Text : b.Name : "nothing";
        LinesIn(page.Pane).Single(b => ((ActionLine)b.DataContext).Text == "Colour, tags and note…").Focus();
        backend.Open.Add("work");
        await model.PollAsync();
        await Settle(window);
        Assert.Equal("Colour, tags and note…", Held());
        LinesIn(page.Pane).Single(b => ((ActionLine)b.DataContext).Text == "Quit…").Focus();
        backend.Open.Clear();
        await model.PollAsync();
        await Settle(window);
        // It is gone.
        Assert.Equal("OpenButton", Held());
        window.Close();
    });

    [Theory]
    [InlineData(1000)]
    [InlineData(400)]
    public void The_details_say_all_that_changes_how_the_figures_are_read(double width) => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { PausedWork = true, WorkReadFrom = "command" };
        var (model, window) = await OpenFrame(backend);
        await Widen(window, width);
        var (page, row) = (window.Accounts, model.Rows.Single(r => r.Name == "work"));
        bool Says(string text) => page.Pane.Saying(text) is not null;
        page.Choose(row);
        await Settle(window);
        Assert.Equal("Usage checks are off for this account.", row.ShownNote);
        Assert.True(Says(row.ShownNote));
        page.Choose(null);

        // Figures of another sign-in, and a reading that failed.
        var (demo, its) = await OpenFrame();
        await Widen(its, width);
        foreach (var one in demo.Rows.Where(r => r.ReadWith.Length + r.ShownNote.Length + r.SharedText.Length > 0).ToList())
        {
            its.Accounts.Choose(one);
            await Settle(its);
            foreach (var text in new[] { one.ReadWith, one.ShownNote, one.SharedText }.Where(t => t.Length > 0))
                Assert.True(its.Accounts.Pane.Saying(text) is not null, $"{one.Name}: {text}");
            Assert.Equal(one.UsageFailed, Inside<TextBlock>(its.Accounts.Pane).Any(t => t.IsVisible && AutomationProperties.GetName(t) == "Problem"));
        }
        Assert.Contains(demo.Rows, r => r.UsageFailed);
        Assert.Contains(demo.Rows, r => r.ReadWith.Length > 0);
        its.Close();
        window.Close();
    });

    /// Longer than its place, so that WPF cuts it there.
    private static bool IsCut(TextBlock text) => LayoutInformation.GetLayoutClip(text) is { Bounds: var seen } && (seen.Width + 0.5 < text.DesiredSize.Width || seen.Width + 0.5 < text.ActualWidth);

    [Fact]
    public void Text_that_is_cut_off_is_noticed() => OnWindowThread(async () =>
    {
        TextBlock One(double width, TextWrapping wrapping) => new() { Text = "Resets tomorrow 6:26 PM", TextWrapping = wrapping, Tag = width };
        var texts = new[] { One(20, TextWrapping.NoWrap), One(20, TextWrapping.Wrap), One(400, TextWrapping.NoWrap), One(400, TextWrapping.Wrap) };
        var all = new StackPanel();
        foreach (var text in texts) all.Children.Add(new Border { Width = (double)text.Tag, Child = text });
        var window = new Window { Content = all, Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, Width = 500, Height = 500 };
        window.Show();
        await Settle(window);
        Assert.Equal([true, false], new[] { IsCut(texts[0]), IsCut(texts[2]) });
        Assert.False(IsCut(texts[3]));
        window.Close();
    });

    [Theory]
    [InlineData(440, 1)]
    [InlineData(1180, 1)]
    [InlineData(440, 2)]
    [InlineData(440, 2.25)]
    public void No_text_of_the_account_list_is_cut_off(double width, double scale) => OnWindowThread(() => WithText(scale, async () =>
    {
        var (model, window) = await OpenFrame(width: width);
        var page = window.Accounts;
        foreach (var layout in Enum.GetValues<Layout>())
        {
            model.Layout = layout;
            await Settle(window);
            foreach (var text in Inside<TextBlock>(page).Where(t => t.IsVisible && t.Text.Length > 0 && t.TextTrimming == TextTrimming.None || t == page.Heading))
            {
                Assert.False(IsCut(text), $"{layout}: “{text.Text}”");
                Assert.InRange(text.TransformToAncestor(page).Transform(new(text.ActualWidth, 0)).X, 0, page.ActualWidth + 0.5);
            }
            window.UpdateLayout();
        }
        var (title, buttons) = (page.Heading, page.HeaderButtons);
        Assert.True(title.TransformToAncestor(page).Transform(new(title.ActualWidth, 0)).X <= buttons.TransformToAncestor(page).Transform(default).X);
        window.Close();
    }));

    [Fact]
    public void The_sessions_are_looked_at_only_while_their_page_is_open() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var looks = 0;
        backend.Sessions = _ => { Interlocked.Increment(ref looks); return []; };
        var (_, window) = await OpenFrame(backend);
        window.Go(Place.Agents);
        await Until(window, () => looks >= 2);
        window.Go(Place.Accounts);
        await Task.Delay(200);
        var before = looks;
        await Task.Delay(4500);
        Assert.Equal(before, looks);
        window.Go(Place.Agents);
        await Until(window, () => looks > before);
        window.Close();
        await Task.Delay(200);
        before = looks;
        await Task.Delay(2500);
        Assert.Equal(before, looks);
    });

    [Theory]
    [InlineData("place")]
    [InlineData("hide")]
    [InlineData("close")]
    public void The_last_box_of_the_settings_is_saved_however_they_are_left(string how) => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(new FakeBackend());
        window.Go(Place.Settings);
        await Settle(window);
        var settings = (SettingsPage)window.Page;
        settings.Choose(settings.Agents);
        await Settle(window);
        var box = Inside<TextBox>(window.Page).Single(b => b.Name == "WordsBox");
        box.Focus();
        box.Text = "rm -rf";
        Assert.Equal("", model.WarnOfWords);
        if (how == "place") await Type(window, Key.D1, ctrl: true);
        else if (how == "hide") window.Hide();
        else window.Close();
        Assert.Equal("rm -rf", model.WarnOfWords);
        if (how != "close") window.Close();
    });

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    public void Below_760_the_menu_is_a_strip_of_pictures(double scale) => OnWindowThread(() => WithText(scale, async () =>
    {
        var (_, window) = await OpenFrame(width: 760 * scale);
        Assert.Equal((false, 212), (window.IsRail, window.Menu.ActualWidth));
        List<TextBlock> Names() => Inside<TextBlock>(window.Menu).Where(t => t.Name == "Label" && t.IsVisible).ToList();
        Assert.Equal(window.Menu.Items.Count, Names().Count);
        window.Width = 759 * scale;
        await Settle(window);
        Assert.Equal((true, 56), (window.IsRail, window.Menu.ActualWidth));
        Assert.Empty(Names());
        // Everybody can still tell what they are.
        Assert.All(window.Menu.Items.Cast<object>(), p => Assert.NotEqual("", AutomationProperties.GetName((DependencyObject)window.Menu.ItemContainerGenerator.ContainerFromItem(p)!)));
        window.Close();
    }));

    [Fact]
    public void The_keys_of_a_page_work_from_the_menu_and_a_place_stays_chosen() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var page = window.Accounts;
        void InMenu() => ((ListBoxItem)window.Menu.ItemContainerGenerator.ContainerFromItem(window.Menu.SelectedItem)).Focus();
        InMenu();
        await Type(window, Key.Enter);
        Assert.True(IsIn(page, HeldIn(window)));
        InMenu();
        await Type(window, Key.F, ctrl: true);
        Assert.Same(page.SearchBox, HeldIn(window));
        // It would be under the details.
        await Widen(window, 700);
        page.Choose(model.Rows.First());
        await Settle(window);
        Assert.True(IsIn(page.Pane, HeldIn(window)));
        await Type(window, Key.F, ctrl: true);
        Assert.Null(page.Chosen);
        Assert.Same(page.SearchBox, HeldIn(window));
        // What Ctrl and a click do.
        window.Menu.UnselectAll();
        await Settle(window);
        Assert.Equal(Place.Accounts, ((MenuPlace)window.Menu.SelectedItem).Place);
        window.Close();
    });

    internal static double ContrastOf(Color a, Color b)
    {
        static double Part(byte b) => b / 255.0 is var v && v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        static double Light(Color c) => 0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B);
        return (Math.Max(Light(a), Light(b)) + 0.05) / (Math.Min(Light(a), Light(b)) + 0.05);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_colours_of_the_apps_can_be_told_from_the_page_and_carry_their_letter(bool isDark)
    {
        var its = new ResourceDictionary();
        AppColours.Dress(its, isDark, isHighContrast: false);
        Color Of(string key) => ((SolidColorBrush)its[key]).Color;
        var page = isDark ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xF3, 0xF3, 0xF3);
        var all = Enum.GetValues<Provider>().Select(p => Of(AppColours.KeyOf(p))).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.All(all, c => Assert.True(ContrastOf(c, page) >= 3, $"{c} on the page: {ContrastOf(c, page):0.00}"));
        Assert.All(all, c => Assert.True(ContrastOf(c, Of("OnAppBrush")) >= 4.5, $"the letter on {c}: {ContrastOf(c, Of("OnAppBrush")):0.00}"));

        // Only the person's own colours count there.
        AppColours.Dress(its, isDark, isHighContrast: true);
        Assert.All(Enum.GetValues<Provider>(), p => Assert.Equal(SystemColors.WindowTextColor, Of(AppColours.KeyOf(p))));
        Assert.Equal(SystemColors.WindowColor, Of("OnAppBrush"));
    }
}
