using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    private static PageWindow Shown(ChatsModel model, double width, double height, Action<Chat, string, StepPlace?>? open = null)
    {
        var window = new PageWindow(new ChatsPage(model) { OpenChat = open ?? ((_, _, _) => { }) }) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        window.Show();
        (window.Width, window.Height) = (width, height);
        SetActiveWindow(new WindowInteropHelper(window).Handle);
        return window;
    }

    [Fact]
    public void Copying_to_another_account_says_that_the_total_counts_it_once() => OnWindowThread(async () =>
    {
        var main = new MainModel(new DemoBackend());
        await main.LoadAsync();
        var model = main.Chats();
        var window = Shown(model, 700, 700);
        await Until(window, () => model.Rows.Count > 5);
        var (page, asked) = (window.PageAs<ChatsPage>(), new List<string>());
        page.Confirm = (_, text) => { asked.Add(text); return false; };
        var chats = model.Rows.Take(2).Select(r => r.Chat).ToList();
        await page.CopyAsync([chats[0]], main.Rows.First().Account);
        await page.CopyAsync(chats, main.Rows.First().Account);
        Assert.EndsWith("Usage and cost shows what it used so far at both accounts, and counts it once in the total.", asked[0]);
        Assert.EndsWith("Usage and cost shows what they used so far at both accounts, and counts them once in the total.", asked[1]);
        window.Close();
    });

    [Fact]
    public void Several_conversations_are_organised_at_once() => OnWindowThread(async () =>
    {
        var main = new MainModel(new DemoBackend());
        await main.LoadAsync();
        var model = main.Chats();
        // The rows below are of apps whose conversations can be kept.
        model.Group = GroupBy.Project;
        var window = Shown(model, 700, 700);
        await Until(window, () => model.Rows.Count > 5);
        var list = (ListBox)window.FindName("List");
        var its = model.Rows.Where(r => !r.Chat.HasCopy).Skip(2).Take(2).ToList();
        list.SelectedItems.Clear();
        foreach (var row in its) list.SelectedItems.Add(row);
        await Settle(window);
        MenuItem Item(string text) => window.PageAs<ChatsPage>().SortMenu(list.SelectedItems.Cast<ChatRow>().ToList()).Items.OfType<MenuItem>().Single(i => ((string)i.Header).Contains(text));
        Assert.Equal(["_Pin 2 conversations", "_Tags of 2 conversations…", "_Hide 2 conversations", "_Keep copies of 2 conversations"], window.PageAs<ChatsPage>().SortMenu(its).Items.OfType<MenuItem>().Select(i => i.Header));
        Item("_Pin").RaiseEvent(new(MenuItem.ClickEvent));
        await Settle(window);
        Assert.Equal(its.Select(r => r.Chat.Key).Order(), model.Rows.Take(2).Select(r => r.Chat.Key).Order());
        Assert.StartsWith("Pinned (2)", model.Rows[0].Heading);
        var before = model.Rows.Count;
        window.PageAs<ChatsPage>().SortMenu([model.Rows[0]]).Items.OfType<MenuItem>().Single(i => (string)i.Header == "_Hide").RaiseEvent(new(MenuItem.ClickEvent));
        await Settle(window);
        Assert.Equal(before - 1, model.Rows.Count);
        var box = (ComboBox)window.FindName("ViewBox");
        Assert.Equal(["All", "Pinned", "Hidden"], box.Items.Cast<KeyValuePair<string, string>>().Select(c => c.Value));
        box.SelectedIndex = 2;
        await Settle(window);
        Assert.Single(model.Rows);
        window.Close();
    });

    [Fact]
    public void A_conversation_is_copied_to_another_account_and_shown_in_ChatGPT_again() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { ChatGpts = { ["second"] = null } };
        var main = new MainModel(backend);
        await main.LoadAsync();
        var home = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "og-none");
        var account = backend.Accounts().First(a => a is { Provider: Provider.ChatGpt }) with { HomeDir = home };
        const string id = "00000000-0000-4000-8000-000000000001";
        backend.Conversations[account.Name] = new([ChatsModelTests.Made(account, id, "Trip", 3) with { File = System.IO.Path.Combine(home, "sessions", id + ".jsonl"), IsUnlisted = true }]);
        var model = main.Chats();
        var window = Shown(model, 700, 700);
        await Until(window, () => model.Rows.Count == 1);
        MenuItem Item(string text) => window.PageAs<ChatsPage>().SortMenu([model.Rows[0]]).Items.OfType<MenuItem>().Single(i => (string)i.Header == text);
        Assert.Contains("not in ChatGPT’s list", model.Rows[0].Detail);
        var target = Item("_Copy to another account").Items.Cast<MenuItem>().First();
        var asked = "";
        window.PageAs<ChatsPage>().Confirm = (_, text) => { asked = text; return false; };
        target.RaiseEvent(new(MenuItem.ClickEvent));
        Assert.StartsWith("Copy “Trip” to ChatGPT: ", asked);
        Assert.Contains("sends its text to that account", asked);
        Assert.Empty(backend.Copied);
        window.PageAs<ChatsPage>().Confirm = (_, _) => true;
        target.RaiseEvent(new(MenuItem.ClickEvent));
        await Until(window, () => model.Kept.StartsWith("1 conversation is copied"));
        Assert.StartsWith(id + " to ", Assert.Single(backend.Copied));
        await Settle(window);
        Item("Show in Chat_GPT again").RaiseEvent(new(MenuItem.ClickEvent));
        await Until(window, () => model.Kept.Contains("list again"));
        Assert.Equal(id + " shown", backend.Copied[^1]);
        window.Close();
    });

    [Fact]
    public void Conversations_go_to_another_PC_and_come_from_one() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var main = new MainModel(backend);
        await main.LoadAsync();
        var account = backend.Accounts().First(a => a is { Provider: Provider.Claude }) with { HomeDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "og-none") };
        const string id = "00000000-0000-4000-8000-000000000001";
        backend.Conversations[account.Name] = new([ChatsModelTests.Made(account, id, "Trip", 3) with { File = System.IO.Path.Combine(account.HomeDir!, "projects", "p", id + ".jsonl") }]);
        var model = main.Chats();
        var window = Shown(model, 700, 700);
        await Until(window, () => model.Rows.Count == 1);
        var asked = "";
        window.PageAs<ChatsPage>().Confirm = (_, text) => { asked = text; return true; };
        window.PageAs<ChatsPage>().ChooseNewPackage = () => @"X:\trip.omnigraft-chats";
        window.PageAs<ChatsPage>().SortMenu([model.Rows[0]]).Items.OfType<MenuItem>().Single(i => (string)i.Header == "Sa_ve for another PC…").RaiseEvent(new(MenuItem.ClickEvent));
        await Until(window, () => model.Kept.Contains("trip.omnigraft-chats"));
        Assert.Contains("isn’t encrypted", asked);
        Assert.Equal(@"1 in X:\trip.omnigraft-chats", Assert.Single(backend.Copied));
        await Settle(window);

        void Add() => ((MenuItem)window.PageAs<ChatsPage>().ExportsMenu().Items[1]!).Items.Cast<MenuItem>().First(i => ((string)i.Header).StartsWith("Claude")).RaiseEvent(new(MenuItem.ClickEvent));
        window.PageAs<ChatsPage>().ChoosePackage = () => @"X:\trip.omnigraft-chats";
        backend.Packed = [new(Provider.ChatGpt, id, "Other", "", default, null, [])];
        Add();
        await Until(window, () => model.ExportAnswer.Length > 0);
        Assert.StartsWith("This file has no conversations of Claude", model.ExportAnswer);
        Assert.Single(backend.Copied);
        backend.Packed = [.. backend.Packed, new(Provider.Claude, id, "Trip", "", default, null, [])];
        Add();
        await Until(window, () => model.ExportAnswer.StartsWith("Added"));
        Assert.Contains("• Trip", asked);
        Assert.DoesNotContain("Other", asked);
        Assert.Contains("people you trust", asked);
        Assert.Contains("1 conversation of another app isn’t added", asked);
        Assert.Equal("Added 1 conversation. 1 conversation was there already.", model.ExportAnswer);
        window.Close();
    });

    [Fact]
    public void Conversations_are_deleted_and_restored_from_the_menu() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { DeletingNotes = ["Another conversation goes on from this one."] };
        var main = new MainModel(backend);
        await main.LoadAsync();
        var account = backend.Accounts().First(a => a is { Provider: Provider.Claude });
        account = account with { HomeDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "og-none") };
        const string id = "00000000-0000-4000-8000-000000000001";
        backend.Conversations[account.Name] = new([ChatsModelTests.Made(account, id, "Trip", 3) with { File = System.IO.Path.Combine(account.HomeDir!, "projects", "p", id + ".jsonl") }]);
        var model = main.Chats();
        var window = Shown(model, 700, 700);
        await Until(window, () => model.Rows.Count == 1);
        void Choose(string text) => window.PageAs<ChatsPage>().SortMenu([model.Rows[0]]).Items.OfType<MenuItem>().Single(i => (string)i.Header == text).RaiseEvent(new(MenuItem.ClickEvent));
        var asked = "";
        window.PageAs<ChatsPage>().Confirm = (_, text) => { asked = text; return false; };
        Choose("_Delete…");
        await Until(window, () => asked.Length > 0);
        Assert.Contains("“Trip”", asked);
        Assert.EndsWith("goes on from this one.", asked);
        Assert.Empty(backend.Deleted);
        window.PageAs<ChatsPage>().Confirm = (_, _) => true;
        Choose("_Delete…");
        // The list is read again after the answer.
        await Until(window, () => model.Kept.StartsWith("1 conversation is deleted") && model.ViewChoices.Any(c => c.Key == ChatsModel.Deleted));
        model.View = ChatsModel.Deleted;
        await Until(window, () => model.Rows.Count == 1);
        Assert.Equal(["_Restore", "_Delete for good…"], window.PageAs<ChatsPage>().SortMenu([model.Rows[0]]).Items.OfType<MenuItem>().Select(i => i.Header));
        Choose("_Restore");
        await Until(window, () => model.Kept == "1 conversation is back." && model.Rows is [{ Chat.Deleted: null }]);
        Assert.Empty(backend.Deleted);
        Choose("_Delete…");
        await Until(window, () => backend.Deleted.Count == 1 && model.ViewChoices.Any(c => c.Key == ChatsModel.Deleted));
        model.View = ChatsModel.Deleted;
        await Until(window, () => model.Rows.Count == 1);
        Choose("_Delete for good…");
        await Until(window, () => model.Kept.Contains("Recycle Bin"));
        Assert.Empty(backend.Deleted);
        window.Close();
    });

    [Fact]
    public void Exports_are_opened_and_removed_from_their_button() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var export = new Account { Provider = Provider.Claude, Name = "claude.ai export of 2030-05-14", DataDir = @"X:\export", HomeDir = @"X:\export", IsExport = true };
        backend.Conversations[export.Name] = new([ChatsModelTests.Made(export, "e", "Trip", 3, "claude.ai")]);
        backend.Opening = _ => (export, 1, 0);
        var main = new MainModel(backend);
        await main.LoadAsync();
        var model = main.Chats();
        var window = Shown(model, 400, 700);
        await Until(window, () => model.EmptyText.Length > 0);
        void Open() => window.PageAs<ChatsPage>().ExportsMenu().Items.Cast<MenuItem>().First().RaiseEvent(new(MenuItem.ClickEvent));
        // Nothing chosen changes nothing.
        window.PageAs<ChatsPage>().ChooseExport = () => [];
        Open();
        await Settle(window);
        Assert.Equal("", model.ExportAnswer);
        window.PageAs<ChatsPage>().ChooseExport = () => [@"X:\data.zip"];
        Open();
        await Until(window, () => model.Rows.Count == 1);
        var answer = (TextBlock)window.FindName("ExportText");
        Assert.True(answer.IsVisible);
        Assert.StartsWith("Opened 1 conversation", answer.Text);

        MenuItem Remove() => window.PageAs<ChatsPage>().ExportsMenu().Items.Cast<MenuItem>().Single(i => ((string)i.Header).StartsWith("Remove"));
        window.PageAs<ChatsPage>().Confirm = (_, _) => false;
        Remove().RaiseEvent(new(MenuItem.ClickEvent));
        await Settle(window);
        Assert.Single(backend.Opened);
        var asked = "";
        window.PageAs<ChatsPage>().Confirm = (_, text) => { asked = text; return true; };
        Remove().RaiseEvent(new(MenuItem.ClickEvent));
        await Until(window, () => model.Exports.Count == 0);
        Assert.Contains(export.Name, asked);
        Assert.Empty(backend.Opened);
        window.Close();
    });

    internal static async Task Until(Window window, Func<bool> done, [CallerArgumentExpression(nameof(done))] string what = "")
    {
        for (var i = 0; !done(); i++) { Assert.True(i < 2000, $"It never came: {what}"); await Task.Delay(5); }
        await Settle(window);
    }

    private static void Press(Window window, UIElement on, Key key)
    {
        var source = PresentationSource.FromVisual(window)!;
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        on.RaiseEvent(e);
        if (!e.Handled) on.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
    }

    /// Doesn't end a search before it may, or a slow PC would never see one that goes on.
    private sealed class HeldSearch : DemoBackend, IBackend
    {
        public ManualResetEventSlim MayEnd { get; } = new();

        int IBackend.SearchChats(IReadOnlyList<Chat> chats, string words, Action<ChatMatch> found, IProgress<double> progress, CancellationToken cancel)
        {
            var unread = SearchChats(chats, words, found, progress, cancel);
            MayEnd.Wait(cancel);
            return unread;
        }
    }

    [Theory]
    [InlineData(360, 1)]
    [InlineData(720, 1)]
    [InlineData(540, 2.25)]
    [InlineData(1500, 2.25)]
    // The height of a screen with 768 lines.
    [InlineData(540, 2.25, 768)]
    [InlineData(540, 2.25, 740)]
    public void The_list_of_conversations_fits_and_opens_at_the_place_found(double width, double scale, double height = 0) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var backend = new HeldSearch();
            var main = new MainModel(backend);
            await main.LoadAsync();
            var model = main.Chats();
            (Chat Chat, string Words, StepPlace? Place)? opened = null;
            var window = Shown(model, width, 380 * scale, (chat, words, place) => opened = (chat, words, place));
            // A larger screen would let it have more.
            if (height > 0) (window.MinHeight, window.Height) = (0, height);
            T Find<T>(string name) => (T)window.FindName(name);
            var (root, list, box, open) = (Find<FrameworkElement>("Root"), Find<ListBox>("List"), Find<TextBox>("SearchBox"), Find<Button>("OpenButton"));
            await Until(window, () => model.Rows.Count == 40 && model.Status.Contains("40 "));
            void Fits()
            {
                foreach (var part in Inside<FrameworkElement>(root).Where(p => p is ButtonBase or ComboBox or TextBox or TextBlock { Text.Length: > 0 } && p.IsVisible && p.ActualWidth > 0))
                    Assert.InRange(part.TransformToAncestor(root).TransformBounds(new(0, 0, part.ActualWidth, 1)).Right, 1, root.ActualWidth + 0.5);
                foreach (var button in Inside<Button>(root).Where(b => b.IsVisible && b.Name.Length > 0))
                    Assert.InRange(button.TransformToAncestor(root).Transform(new(0, button.ActualHeight)).Y, 1, root.ActualHeight + 0.5);
                // What doesn't fit beside its label is cut off by the panel around both.
                foreach (var choice in new[] { Find<ComboBox>("AccountBox"), Find<ComboBox>("GroupBox") })
                    Assert.InRange(choice.TransformToAncestor((Visual)choice.Parent).Transform(new(choice.ActualWidth, 0)).X, 1, ((FrameworkElement)choice.Parent).ActualWidth + 0.5);
                Assert.True(list.ActualHeight > 60, $"{list.ActualHeight}");
            }
            Fits();
            Assert.False(open.IsEnabled);
            Assert.All(Inside<Control>(root).Where(c => c is TextBox { Name: "SearchBox" } or ComboBox or Button { Name.Length: > 0 }), c => Assert.NotEqual("", UIElementAutomationPeer.CreatePeerForElement(c).GetName()));

            // Down goes into the list, and Enter opens.
            box.Focus();
            Press(window, box, Key.Down);
            Assert.Same(model.Rows[0], model.Selected);
            Assert.True(open.IsEnabled);
            var item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
            Assert.Same(item, FocusManager.GetFocusedElement(window));
            Assert.Equal(model.Rows[0].Spoken, AutomationProperties.GetName(item));
            // A screen reader can go from group to group.
            var heading = Inside<TextBlock>(item).First(t => t.Text == model.Rows[0].Heading);
            var peer = UIElementAutomationPeer.CreatePeerForElement(heading);
            Assert.Equal((AutomationHeadingLevel.Level2, true), (peer.GetHeadingLevel(), peer.IsControlElement()));
            Press(window, item, Key.Enter);
            Assert.Equal((model.Rows[0].Chat, "", null), opened);

            model.Search = "discount";
            await Until(window, () => model.IsSearching && model.Status.Contains('%'));
            Fits();
            backend.MayEnd.Set();
            await Until(window, () => !model.IsSearching);
            Fits();
            Assert.Contains(Inside<TextBlock>(list), t => t.Inlines.OfType<System.Windows.Documents.Run>().Any(r => r.Text == "discount" && r.FontWeight == FontWeights.SemiBold));
            open.RaiseEvent(new(ButtonBase.ClickEvent));
            Assert.Equal((model.Selected!.Chat, "discount", model.Selected.Hits[0].Place), opened);

            model.Search = "no such words";
            await Until(window, () => model.CanClear);
            Fits();
            ApplicationCommands.Close.Execute(null, box);
            await Settle(window);
            Assert.Equal(("", 40, true), (model.Search, model.Rows.Count, window.IsVisible));
            ApplicationCommands.Close.Execute(null, box);
            Assert.False(window.IsVisible);
        }
        finally { TextSize.Scale = before; }
    }, "en-GB");

    [Fact]
    public void A_link_opens_its_conversation_at_its_step() => OnWindowThread(async () =>
    {
        var backend = new DemoBackend();
        var model = new MainModel(backend);
        await model.LoadAsync();
        var main = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        main.Show();
        await Settle(main);
        var chat = backend.LoadChats(backend.Accounts().First(a => a is { Provider: Provider.Claude, IsDefault: true }), default).Chats[4];
        var place = backend.ReadChat(chat, new Progress<double>(), default).Steps[^1].Place;
        async Task<ChatModel> Reader()
        {
            var reader = Assert.Single(main.Readers);
            var read = (ChatModel)reader.DataContext;
            await Until(reader, () => read.IsReady);
            await SettleReader(reader);
            return read;
        }

        await main.OpenLinkAsync(ChatLink.To(chat, place)!);
        var shown = await Reader();
        Assert.Equal((chat.Key, place, ""), (shown.Chat.Key, shown.Selected!.Step.Place, shown.Lost));
        // Open already, with words that are being looked for.
        await shown.ShowAsync("discount", place);
        await main.OpenLinkAsync(ChatLink.To(chat, place)! with { Offset = 999_999 });
        Assert.Same(shown, await Reader());
        Assert.Equal((true, "discount"), (shown.Lost.Length > 0, shown.Words));
        await main.OpenLinkAsync(ChatLink.To(chat, place)!);
        Assert.Equal((place, "", "discount"), ((await Reader()).Selected!.Step.Place, shown.Lost, shown.Words));
        main.Readers.Single().Close();
        await main.OpenLinkAsync(ChatLink.To(chat, place)! with { Offset = 999_999 });
        Assert.NotEqual("", (await Reader()).Lost);

        // Turned off, so a link shows nothing either.
        model.ShowConversations = false;
        await main.OpenLinkAsync(ChatLink.To(chat)!);
        Assert.Empty(main.Readers);
        Assert.Contains("turned off", model.Message);
        main.Close();
    });

    [Fact]
    public void The_menu_opens_the_list_and_one_window_for_each_conversation() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        var main = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        main.Show();
        await Settle(main);
        bool IsInMenu() => main.Menu.Items.Cast<MenuPlace>().Any(p => p.Place == Place.Conversations);
        var list = Assert.IsType<ChatsPage>(main.Go(Place.Conversations));
        main.Go(Place.Accounts);
        Assert.Same(list, main.Go(Place.Conversations));
        var chats = (ChatsModel)list.DataContext;
        await Until(main, () => chats.Rows.Count == 40);
        List<ChatWindow> Readers() => main.Readers.ToList();

        chats.Selected = chats.Rows[0];
        var open = (Button)list.FindName("OpenButton");
        open.RaiseEvent(new(ButtonBase.ClickEvent));
        var reader = Assert.Single(Readers());
        var read = (ChatModel)reader.DataContext;
        await Until(reader, () => read.IsReady);
        Assert.Equal((chats.Rows[0].Chat.Key, ""), (read.Chat.Key, read.Words));

        // The same one again, now at the words that were looked for.
        chats.Search = "discount";
        await Until(main, () => chats.Rows.Any(r => r.Chat.Key == read.Chat.Key && r.Hits.Count > 0) && !chats.IsSearching);
        chats.Selected = chats.Rows.First(r => r.Chat.Key == read.Chat.Key);
        open.RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.Same(reader, Assert.Single(Readers()));
        await Until(reader, () => read.CanStep);
        Assert.Equal("discount", read.Words);
        Assert.Equal(chats.Selected!.Hits[0].Place, read.Selected!.Step.Place);

        chats.Selected = chats.Rows.First(r => r.Chat.Key != read.Chat.Key);
        open.RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.Equal(2, Readers().Count);

        // Its record was moved, such as when Codex archives it. The open window knows only the old place.
        list.OpenChat(read.Chat with { File = read.Chat.File + ".moved" }, "", null);
        Assert.Equal(2, Readers().Count);
        Assert.DoesNotContain(reader, Readers());
        Assert.Contains(Readers(), r => ((ChatModel)r.DataContext).Chat.File.EndsWith(".moved"));

        // Without the feature, nothing of a conversation stays on screen. A window that is closing can bring another one forward, and that one tells of a change.
        foreach (var its in Readers()) its.Closing += (_, _) => model.LookAtClaudeLinks();
        model.ShowConversations = false;
        await Settle(main);
        Assert.Empty(main.Readers);
        Assert.False(IsInMenu());
        Assert.IsType<AccountsPage>(main.Page);
        main.ShowAgents();
        Assert.IsType<AccountsPage>(main.Page);
        model.ShowConversations = true;
        await Settle(main);
        Assert.True(IsInMenu());
        Assert.NotSame(list, Assert.IsType<ChatsPage>(main.Go(Place.Conversations)));
        main.Close();
    });

    [Fact]
    public void A_long_list_makes_few_rows_and_keeps_the_keyboard() => OnWindowThread(async () =>
    {
        var work = new Account { Provider = Provider.Claude, Name = "work", DataDir = @"X:\work", HomeDir = @"X:\hwork" };
        var chats = Enumerable.Range(0, 5000).Select(i => ChatsModelTests.Made(work, $"id{i}", $"Chat {i}", i, $@"C:\code\p{i % 7}")).ToList();
        var backend = new FakeBackend { Conversations = { ["work"] = new(chats) } };
        var model = new ChatsModel(backend, () => [work], () => AppTests.Now, CancellationToken.None);
        var window = Shown(model, 720, 700);
        var list = (ListBox)window.FindName("List");
        await Until(window, () => model.Rows.Count == 5000);
        Assert.InRange(Inside<ListBoxItem>(list).Count(), 5, 99);

        // Far down, where no row is made yet.
        model.Selected = model.Rows[4000];
        await Settle(window);
        var chosen = model.Rows[4000];
        list.ScrollIntoView(chosen);
        await Settle(window);
        ((ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(chosen)).Focus();
        bool Has(ChatRow row) => FocusManager.GetFocusedElement(window) is ListBoxItem { IsVisible: true } held && held.DataContext == row;
        Assert.True(Has(chosen));
        Assert.InRange(Inside<ListBoxItem>(list).Count(), 5, 99);
        // A few new ones, then the whole list anew.
        backend.Conversations["work"] = new([.. chats, ChatsModelTests.Made(work, "new", "New", 0)]);
        await model.LoadAsync();
        await Settle(window);
        Assert.Same(chosen, list.SelectedItem);
        if (window.IsActive) Assert.True(Has(chosen));
        model.Group = GroupBy.Date;
        await Settle(window);
        Assert.Same(chosen, list.SelectedItem);
        if (window.IsActive) Assert.True(Has(chosen));
        backend.Conversations["work"] = new([]);
        await model.LoadAsync();
        await Settle(window);
        if (window.IsActive) Assert.Same(window.FindName("SearchBox"), FocusManager.GetFocusedElement(window));
        window.Close();
    });

    [Fact]
    public void Another_search_shows_its_first_rows_and_a_refresh_stays_there() => OnWindowThread(async () =>
    {
        var work = new Account { Provider = Provider.Claude, Name = "work", DataDir = @"X:\work", HomeDir = @"X:\hwork" };
        var backend = new FakeBackend { Conversations = { ["work"] = new(Enumerable.Range(0, 1000).Select(i => ChatsModelTests.Made(work, $"id{i}", $"Chat {i}", i)).ToList()) } };
        var model = new ChatsModel(backend, () => [work], () => AppTests.Now, CancellationToken.None);
        var window = Shown(model, 720, 700);
        var list = (ListBox)window.FindName("List");
        await Until(window, () => model.Rows.Count == 1000);
        var scroller = Inside<ScrollViewer>(list).First();
        async Task Down() { scroller.ScrollToVerticalOffset(9000); await Settle(window); Assert.InRange(scroller.VerticalOffset, 8000, 10_000); }
        await Down();
        await model.LoadAsync();
        await Settle(window);
        Assert.InRange(scroller.VerticalOffset, 8000, 10_000);
        model.Search = "1";
        await Settle(window);
        Assert.Equal(0, scroller.VerticalOffset);
        // What was chosen is in sight again without the search.
        model.Selected = model.Rows.Single(r => r.Title == "Chat 710");
        await Down();
        model.Search = "";
        await Settle(window);
        Assert.True(list.ItemContainerGenerator.ContainerFromItem(model.Selected) is ListBoxItem item && item.TranslatePoint(default, scroller).Y is var top && top > -1 && top < scroller.ViewportHeight);
        window.Close();
    });
}
