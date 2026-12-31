using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

/// The keys of the windows, the one that shows OmniGraft from any program, and where its window stands.
[Collection("Hidden names")]
public sealed class KeysTests : IDisposable
{
    private readonly Func<Window?, string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult> asks = QuestionBox.Show;
    public void Dispose() { HiddenNames.Follow(null); QuestionBox.Show = asks; }

    private static KeyCombination Read(string key) => KeyCombination.Read(key)!;
    private const ModifierKeys Ctrl = ModifierKeys.Control, Shift = ModifierKeys.Shift;

    private static async Task Settle(Window window)
    {
        for (var i = 0; i < 3; i++) { await Task.Delay(5); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); }
    }

    /// Only told to our own window, as nothing is sent to the PC.
    private static async Task<bool> Press(Window window, string keys, bool repeats = false)
    {
        var parts = keys.Split('+');
        var state = new byte[256];
        if (parts.Contains("Ctrl")) state[0x11] = state[0xA2] = 0x80;
        if (parts.Contains("Shift")) state[0x10] = state[0xA0] = 0x80;
        SetKeyboardState(state);
        var handled = false;
        try
        {
            var on = FocusManager.GetFocusedElement(window) as UIElement ?? window;
            var key = KeyCombination.Read(keys) is { } read ? KeyInterop.KeyFromVirtualKey(read.Key) : Enum.Parse<Key>(parts[^1]);
            foreach (var half in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.KeyDownEvent })
            {
                if (handled) break;
                var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key) { RoutedEvent = half };
                if (repeats) typeof(KeyEventArgs).GetMethod("SetRepeat", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(e, [true]);
                on.RaiseEvent(e);
                handled = e.Handled;
            }
        }
        finally { SetKeyboardState(new byte[256]); }
        await Settle(window);
        return handled;
    }

    private static T Shown<T>(T window) where T : Window
    {
        (window.Left, window.Top, window.WindowStartupLocation) = (-20_000, 0, WindowStartupLocation.Manual);
        window.Show();
        return window;
    }

    [Theory]
    [InlineData("Ctrl+J", true)]
    [InlineData("Ctrl+Shift+7", true)]
    [InlineData("F6", true)]
    [InlineData("Shift+F2", true)]
    [InlineData("Ctrl+F12", true)]
    [InlineData("F1", false)]
    [InlineData("Ctrl+F4", false)]
    [InlineData("Shift+F10", false)]
    [InlineData("J", false)]
    [InlineData("Shift+J", false)]
    [InlineData("Alt+J", false)]
    [InlineData("Ctrl+Alt+J", false)]
    [InlineData("Alt+F6", false)]
    [InlineData("Ctrl+A", false)]
    [InlineData("Ctrl+C", false)]
    [InlineData("Ctrl+V", false)]
    [InlineData("Ctrl+X", false)]
    [InlineData("Ctrl+Z", false)]
    [InlineData("Ctrl+Y", false)]
    [InlineData("Ctrl+Shift+Z", false)]
    [InlineData("Ctrl+Left", false)]
    [InlineData("Ctrl+Home", false)]
    [InlineData("Shift+Insert", false)]
    [InlineData("Ctrl+Space", false)]
    [InlineData("Page Down", false)]
    public void Only_keys_that_nobody_relies_on_can_be_chosen(string key, bool free)
    {
        var settings = new Settings();
        var keys = new AppKeys(settings, () => { });
        Assert.Equal(free, keys.Choose(KeyAction.Palette, Read(key)) is null);
        Assert.Equal(free ? key : "Ctrl+K", keys.Text(KeyAction.Palette));
        // Nor by writing it into the file.
        Assert.Equal(free ? 1 : 0, AppKeys.Checked(new() { ["Palette"] = key }).Count);
    }

    [Fact]
    public void Keys_without_a_letter_or_number_of_their_own_cannot_be_chosen()
    {
        foreach (var key in new[] { Key.Delete, Key.Back, Key.OemPlus, Key.Apps, Key.NumPad1, Key.Tab, Key.Enter, Key.Escape })
            Assert.NotNull(AppKeys.Reserved(AppKeys.Of(key, Ctrl)));
    }

    [Fact]
    public void Two_actions_never_have_one_key_and_the_other_is_named()
    {
        var (settings, saves) = (new Settings(), 0);
        var keys = new AppKeys(settings, () => saves++) { Elsewhere = k => k == Read("Ctrl+Shift+U") ? "It is for usage." : null };
        Assert.Equal("F5 already does this in OmniGraft: Refresh, on a page that can be refreshed.", keys.Choose(KeyAction.Palette, Read("F5")));
        Assert.Equal("It is for usage.", keys.Choose(KeyAction.Palette, Read("Ctrl+Shift+U")));
        Assert.Equal((0, 0), (saves, settings.Keys.Count));

        Assert.Null(keys.Choose(KeyAction.Refresh, Read("F6")));
        Assert.Null(keys.Choose(KeyAction.Palette, Read("F5")));
        Assert.Equal(("F6", "F5", 2), (keys.Text(KeyAction.Refresh), keys.Text(KeyAction.Palette), saves));
        // Its original is somebody else's now.
        Assert.StartsWith("F5 already does this", keys.GoBack(KeyAction.Refresh));
        Assert.Equal("F6", keys.Text(KeyAction.Refresh));
        Assert.Null(keys.GoBack(KeyAction.Palette));
        Assert.Null(keys.GoBack(KeyAction.Refresh));
        Assert.False(keys.AnyChanged);

        keys.TakeAway(KeyAction.Refresh);
        Assert.Equal(("", true, ""), (keys.Text(KeyAction.Refresh), keys.IsChanged(KeyAction.Refresh), keys.WhyNone(KeyAction.Refresh)));
        Assert.Null(keys.Holder(Read("F5")));
        // Its original can be pressed again, also one that nobody else could choose.
        keys.TakeAway(KeyAction.PreviousMessage);
        Assert.Null(keys.Choose(KeyAction.PreviousMessage, Read("Ctrl+Up")));
        Assert.False(keys.IsChanged(KeyAction.PreviousMessage));
        keys.GoBackForAll();
        Assert.Equal("F5", keys.Text(KeyAction.Refresh));
    }

    [Fact]
    public void The_numbers_follow_the_menu_and_a_chosen_key_stays_with_its_page()
    {
        var settings = new Settings();
        var keys = new AppKeys(settings, () => { });
        MenuPages.Move(settings, Place.Subscriptions, Place.Accounts, after: true);
        settings.HiddenPages = ["Usage"];
        Assert.Equal([KeyAction.Accounts, KeyAction.Subscriptions, KeyAction.Conversations, KeyAction.Agents, KeyAction.Tools, KeyAction.Projects, KeyAction.Settings, KeyAction.Usage], keys.Pages);
        Assert.Equal(["Ctrl+1", "Ctrl+2", "Ctrl+3", "Ctrl+4", "Ctrl+5", "Ctrl+6", "Ctrl+7", ""], keys.Pages.Select(keys.Text));
        Assert.Equal((null, "", true, false), (keys.Original(KeyAction.Usage), keys.WhyNone(KeyAction.Usage), keys.IsHiddenPage(KeyAction.Usage), keys.IsHiddenPage(KeyAction.Palette)));
        // The number that a hidden page had is free for it, and it has no other.
        Assert.Null(keys.Choose(KeyAction.Usage, Read("Ctrl+8")));
        Assert.Null(keys.Choose(KeyAction.Agents, Read("F7")));
        MenuPages.Move(settings, Place.Agents, Place.Accounts, after: false);
        Assert.Equal(("Ctrl+8", "F7", "Ctrl+2"), (keys.Text(KeyAction.Usage), keys.Text(KeyAction.Agents), keys.Text(KeyAction.Accounts)));
        Assert.Null(keys.GoBack(KeyAction.Usage));
        Assert.Equal((false, ""), (keys.IsChanged(KeyAction.Usage), keys.Text(KeyAction.Usage)));
        settings.HiddenPages = [];
        Assert.Equal("Ctrl+4", keys.Text(KeyAction.Usage));
    }

    [Fact]
    public void A_hidden_page_opens_with_its_own_key_and_every_text_names_the_key_in_use() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var told = new List<string>();
        MainWindow.Told += told.Add;
        window.Closed += (_, _) => MainWindow.Told -= told.Add;
        MenuPlace Line(Place its) => window.Reachable.Single(p => p.Place == its);
        string Tip(Place its) => (string)window.MenuFor(Line(its)).Items.OfType<MenuItem>().Single(i => (string)i.Header == "_Hide from the menu").ToolTip;

        Assert.Null(model.Keys.Choose(KeyAction.Palette, Read("Ctrl+J")));
        Assert.Contains("Ctrl+J still opens a hidden page", model.PagesNote);
        Assert.StartsWith("Ctrl+J still opens it, and", Tip(Place.Usage));
        window.HidePlace(Line(Place.Usage));
        Assert.Equal("Usage and cost is hidden from the menu. Ctrl+J still opens it", told[^1]);
        await Settle(window);
        // The number is that of the page that is there now.
        Assert.True(await Press(window, "Ctrl+2"));
        Assert.IsType<ChatsPage>(window.Page);
        Assert.False(await Press(window, "Ctrl+8"));

        Assert.Null(model.Keys.Choose(KeyAction.Subscriptions, Read("F7")));
        window.HidePlace(Line(Place.Subscriptions));
        Assert.Equal("Subscriptions is hidden from the menu. F7 still opens it", told[^1]);
        await Settle(window);
        Assert.True(await Press(window, "F7"));
        Assert.IsType<SubscriptionsPage>(window.Page);
        Assert.Equal("Subscriptions (F7). In the menu only while it is open", Line(Place.Subscriptions).Hint);

        var dialog = Shown(new KeysDialog(model));
        await Settle(dialog);
        Assert.Equal("Hidden from the menu, so it has no number. Your key still opens it", dialog.Of(KeyAction.Subscriptions).Line.Note);
        Assert.Equal("Hidden from the menu, so it has no number. You can choose a key for it", dialog.Of(KeyAction.Usage).Line.Note);
        Assert.Equal((Visibility.Collapsed, KeyList.None), (dialog.Of(KeyAction.Usage).Back.Visibility, dialog.Of(KeyAction.Usage).Button.Content));
        // “No key” is kept when the page is shown again, so the line says so and offers the way back.
        var own = dialog.Of(KeyAction.Subscriptions);
        void Click(Button button) => button.RaiseEvent(new(ButtonBase.ClickEvent));
        Click(own.Button);
        Click(own.None);
        Assert.Equal("Hidden from the menu, so it has no number. You chose no key, so it gets none in the menu either", own.Line.Note);
        Assert.Equal((Visibility.Visible, "Original: its number in the menu"), (own.Back.Visibility, own.Back.Content));
        Click(own.Button);
        Click(own.Back);
        Assert.Equal("Hidden from the menu, so it has no number. You can choose a key for it", own.Line.Note);
        model.ShowPage(Place.Subscriptions, true);
        Assert.Equal(("Ctrl+4", "Ctrl+4"), (own.Button.Content, model.Keys.Text(KeyAction.Subscriptions)));
        Assert.Null(model.Keys.Choose(KeyAction.Agents, Read("F8")));
        Assert.Equal("Originally Ctrl+3, its place in the menu. Your key stays when you move it", dialog.Of(KeyAction.Agents).Line.Note);
        dialog.Close();

        model.Keys.TakeAway(KeyAction.Palette);
        window.HidePlace(Line(Place.Conversations));
        Assert.Equal("Conversations is hidden from the menu. Settings › Look shows it there again", told[^1]);
        Assert.DoesNotContain("Ctrl", model.PagesNote);
        window.Close();
    });

    [Fact]
    public void A_chosen_key_goes_before_the_original_of_a_page_that_comes_later()
    {
        var settings = new Settings { ShowConversations = false };
        var keys = new AppKeys(settings, () => { });
        Assert.Equal("Ctrl+6", keys.Text(KeyAction.Settings));
        Assert.Equal("", keys.Text(KeyAction.Agents));
        Assert.Null(keys.Choose(KeyAction.Palette, Read("Ctrl+8")));
        Assert.Null(keys.Choose(KeyAction.Find, Read("F3")));
        settings.ShowConversations = true;
        Assert.Equal(("Ctrl+8", "", "F3", "", "Ctrl+4"), (keys.Text(KeyAction.Palette), keys.Text(KeyAction.Settings), keys.Text(KeyAction.Find), keys.Text(KeyAction.NextPlace), keys.Text(KeyAction.Agents)));
        Assert.Equal("Ctrl+8 already does this in OmniGraft: Go somewhere or do something by typing it.", keys.WhyNone(KeyAction.Settings));

        // Also when the other one stands before it in the menu.
        (settings.ShowConversations, _) = (false, settings.Keys.Remove("Palette"));
        Assert.Null(keys.Choose(KeyAction.Settings, Read("Ctrl+7")));
        settings.ShowConversations = true;
        Assert.Equal(("Ctrl+7", ""), (keys.Text(KeyAction.Settings), keys.Text(KeyAction.Projects)));
    }

    [Fact]
    public void A_key_chosen_before_it_became_the_original_can_still_go_back_to_it()
    {
        var settings = new Settings { ShowConversations = false };
        var keys = new AppKeys(settings, () => { });
        Assert.Null(keys.Choose(KeyAction.Settings, Read("Ctrl+8")));
        settings.ShowConversations = true;
        Assert.True(keys.AnyChanged);
        Assert.Null(keys.GoBack(KeyAction.Settings));
        Assert.Equal((false, "Ctrl+8"), (keys.AnyChanged, keys.Text(KeyAction.Settings)));
    }

    [Fact]
    public void What_was_chosen_is_there_after_a_restart_and_one_wrong_entry_costs_only_itself()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var first = Settings.Load(folder);
            Assert.Equal((0, "", false, false), (first.Keys.Count, first.OpenKey, first.WindowOnTop, first.OutOfTaskbar));
            new Settings { Keys = { ["Palette"] = "Ctrl+J", ["Refresh"] = "", ["Names"] = "Ctrl+C", ["Newer"] = "F9" }, OpenKey = "Ctrl+Shift+O", WindowOnTop = true, OutOfTaskbar = true }.Save(folder);
            var read = Settings.Load(folder);
            Assert.Equal(["Newer=F9", "Palette=Ctrl+J", "Refresh="], read.Keys.Select(k => $"{k.Key}={k.Value}").Order());
            Assert.Equal(("Ctrl+Shift+O", true, true), (read.OpenKey, read.WindowOnTop, read.OutOfTaskbar));
            File.WriteAllText(Path.Combine(folder, "settings.json"), """{"Keys":null,"OpenKey":"Ctrl+Shift+U","UsageKey":"Ctrl+Shift+U"}""");
            read = Settings.Load(folder);
            Assert.Equal((0, "", "Ctrl+Shift+U"), (read.Keys.Count, read.OpenKey, read.UsageKey));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void The_keys_for_every_program_and_those_of_the_window_say_who_has_one()
    {
        var model = new MainModel(new FakeBackend());
        var asked = 0;
        model.UsageKey.Start(_ => { asked++; return null; });
        model.OpenKey.Start(k => { asked++; return k?.Key == 'K' ? $"Another program already uses {k}." : null; });
        Assert.StartsWith("Off. ", model.OpenKey.State);
        model.OpenKey.Choose(Read("Ctrl+Shift+O"));
        Assert.Equal(("Ctrl+Shift+O", true, 1), (model.Settings.OpenKey, model.OpenKey.Works, asked));

        model.UsageKey.Choose(Read("Ctrl+Shift+O"));
        Assert.Equal("Ctrl+Shift+O is your shortcut key to show OmniGraft. Press another combination.", model.UsageKey.State);
        model.OpenKey.Choose(Read("Ctrl+Shift+H"));
        Assert.Equal("Ctrl+Shift+H already does this in OmniGraft: Hide names and emails, or show them again. Press another combination. Ctrl+Shift+O still works.", model.OpenKey.State);
        // Windows wasn't asked, as it would only say that another program has it.
        Assert.Equal(1, asked);
        model.OpenKey.Choose(Read("Ctrl+Shift+K"));
        Assert.Equal("Another program already uses Ctrl+Shift+K. Press another combination. Ctrl+Shift+O still works.", model.OpenKey.State);
        Assert.Equal(("Ctrl+Shift+O", true), (model.Settings.OpenKey, model.OpenKey.Works));
        Assert.Equal("Ctrl+Shift+O is your shortcut key to show OmniGraft.", model.Keys.Choose(KeyAction.Find, Read("Ctrl+Shift+O")));

        // Free again after the window's own use of it was changed.
        Assert.Null(model.Keys.Choose(KeyAction.Names, Read("Ctrl+J")));
        model.OpenKey.Choose(Read("Ctrl+Shift+H"));
        Assert.Equal("Ctrl+Shift+H", model.OpenKey.Text);
        Assert.Equal("Ctrl+Shift+H is your shortcut key to show OmniGraft.", model.Keys.GoBack(KeyAction.Names));
        Assert.Contains(KeyList.Of(model)[^1].Lines, l => l.Keys == "Ctrl+Shift+H" && l.Does.StartsWith("Show OmniGraft"));
        model.OpenKey.TurnOff();
        Assert.Equal(("", false), (model.Settings.OpenKey, model.OpenKey.IsOn));
    }

    [Fact]
    public void A_key_for_every_program_goes_to_the_box_in_which_one_is_being_chosen()
    {
        var model = new MainModel(new FakeBackend());
        model.UsageKey.Start(_ => null);
        model.OpenKey.Start(_ => null);
        model.UsageKey.Choose(Read("Ctrl+Shift+U"));
        model.OpenKey.Choose(Read("Ctrl+Shift+O"));
        var (acted, told, said) = (0, 0, "");
        model.Pressed(model.OpenKey, () => acted++);
        Assert.Equal((1, false), (acted, model.IsChoosingKey));
        model.OpenKey.Choosing = () => told++;
        // In its own box, right after it was chosen, it is being tried.
        model.Pressed(model.OpenKey, () => acted++);
        Assert.Equal((2, 0), (acted, told));
        (model.OpenKey.Choosing, model.UsageKey.Choosing) = (null, () => told++);
        model.Pressed(model.UsageKey, () => acted++);
        Assert.Equal((3, 0), (acted, told));
        (model.OpenKey.Choosing, model.UsageKey.Choosing) = (() => told++, null);
        acted = 1;
        model.Pressed(model.UsageKey, () => acted++);
        Assert.Equal((1, 1, true), (acted, told, model.IsChoosingKey));
        Assert.StartsWith("Ctrl+Shift+U is your shortcut key for usage.", model.OpenKey.State);
        (model.OpenKey.Choosing, model.Keys.Choosing) = (null, text => said = text);
        model.Pressed(model.OpenKey, () => acted++);
        Assert.Equal((1, "Ctrl+Shift+O is your shortcut key to show OmniGraft."), (acted, said));
        Assert.True(model.Dictation.IsForAnother("F9"));
        Assert.Equal("F9 is your key for dictation.", said);
        model.Keys.Choosing = null;
        Assert.False(model.Dictation.IsForAnother("F9"));
    }

    [Fact]
    public void A_changed_key_works_at_once_and_the_original_no_longer_does() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        model.Settings.Keys.Clear();
        foreach (var (action, key) in new[] { (KeyAction.Find, "Ctrl+J"), (KeyAction.Usage, "F7"), (KeyAction.Refresh, "Ctrl+Shift+R"), (KeyAction.Names, "F8"), (KeyAction.AddAccount, "Ctrl+M") }) Assert.Null(model.Keys.Choose(action, Read(key)));
        await Settle(window);
        Assert.Equal("Usage and cost (F7)", window.PlacesNow.Single(p => p.Place == Place.Usage).Hint);
        window.Go(Place.Conversations);
        await Settle(window);
        var box = Assert.IsType<ChatsPage>(window.Page).SearchBox;
        window.Menu.Focus();
        // WPF's own commands would still do it.
        Assert.False(await Press(window, "Ctrl+F"));
        Assert.NotSame(box, FocusManager.GetFocusedElement(window));
        Assert.True(await Press(window, "Ctrl+J"));
        Assert.Same(box, FocusManager.GetFocusedElement(window));
        foreach (var old in new[] { "F5", "Ctrl+N", "Ctrl+Shift+H", "Ctrl+2" }) Assert.False(await Press(window, old), old);
        Assert.IsType<ChatsPage>(window.Page);
        foreach (var place in new[] { Place.Accounts, Place.Usage, Place.Settings })
        {
            window.Go(place);
            await Settle(window);
            foreach (var old in new[] { "Ctrl+F", "F5", "Ctrl+N" }) Assert.False(await Press(window, old), $"{old} on {place}");
        }
        window.Go(Place.Conversations);
        await Settle(window);
        Assert.True(await Press(window, "Ctrl+Shift+R"));
        Assert.True(await Press(window, "F8"));
        Assert.True(model.HideNames);
        // Held, it counts once.
        Assert.True(await Press(window, "F8", repeats: true));
        Assert.True(model.HideNames);
        model.HideNames = false;
        Assert.True(await Press(window, "F7"));
        Assert.IsType<TokensPage>(window.Page);
        // While one is being chosen, it does nothing.
        model.OpenKey.Choosing = () => { };
        Assert.False(await Press(window, "F8"));
        Assert.False(model.HideNames);
        window.Close();
    });

    private static IEnumerable<string> Words(DependencyObject whole) => Inside<FrameworkElement>(whole).SelectMany(p => new[]
    {
        p.ToolTip as string, (p as TextBlock)?.Text, AutomationProperties.GetName(p), AutomationProperties.GetHelpText(p), AutomationProperties.GetAcceleratorKey(p), (p as MenuItem)?.InputGestureText,
    }).Where(t => !string.IsNullOrEmpty(t)).Select(t => t!.Replace("\u2060", ""));

    [Fact]
    public void Every_place_that_shows_a_key_shows_the_one_in_use() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var actions = Enum.GetValues<KeyAction>();
        var originals = actions.Select(a => model.Keys.Original(a)!.ToString()).ToList();
        // Of the keys on the pages, these can't be changed, and hold one that can: Ctrl+Enter, Alt+Up.
        var pattern = new System.Text.RegularExpressions.Regex($@"(?<![\w+])({string.Join('|', originals.Select(System.Text.RegularExpressions.Regex.Escape))})(?![\w+])");
        List<string> Seen()
        {
            var seen = new List<string>();
            foreach (var place in Enum.GetValues<Place>())
            {
                window.Go(place);
                window.UpdateLayout();
                if (window.Page is SettingsPage page)
                    foreach (var category in page.Categories.Children.OfType<SettingCategory>()) { page.Choose(category); window.UpdateLayout(); seen.AddRange(Words(window)); }
                else seen.AddRange(Words(window));
            }
            seen.AddRange(new PaletteLines(window, model).For("").Lines.Select(l => l.Keys));
            return seen;
        }
        model.HideNames = true;
        // It finds them while they are the original ones.
        var found = Seen().SelectMany(t => pattern.Matches(t)).Select(m => m.Value).Distinct().ToList();
        foreach (var key in new[] { "Ctrl+K", "Ctrl+Shift+H", "Ctrl+Shift+C", "Ctrl+F", "F5", "Ctrl+N", "Ctrl+1", "Ctrl+8" }) Assert.Contains(key, found);

        for (var i = 0; i < actions.Length; i++) Assert.Null(model.Keys.Choose(actions[i], Read($"Ctrl+Shift+F{(i < 5 ? i + 5 : i + 6)}")));
        await Settle(window);
        var now = Seen();
        Assert.DoesNotContain(now, t => pattern.IsMatch(t));
        foreach (var action in actions.Take(12)) Assert.Contains(now, t => t.Contains(model.Keys.Text(action)));

        foreach (var action in actions) model.Keys.TakeAway(action);
        await Settle(window);
        now = Seen();
        Assert.DoesNotContain(now, t => pattern.IsMatch(t) || t.Contains("Ctrl+Shift+F") || t.Contains("()") || t.Contains(KeyList.None + ")"));
        Assert.Contains("Refresh usage", now);
        Assert.Contains("Look for new conversations (Alt+R)", now);
        window.Close();
    });

    [Fact]
    public void An_open_conversation_and_the_limits_go_by_the_same_keys() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        var backend = new DemoBackend();
        var chat = backend.LoadChats(backend.Accounts().First(a => a is { Provider: Provider.Claude, IsDefault: true }), default).Chats[0];
        var reader = new ChatWindow(model.Conversation(chat, "", null));
        KeyTip.SetKeys(reader, model.Keys);
        Shown(reader);
        await Settle(reader);
        var previous = Inside<Button>(reader).Single(b => AutomationProperties.GetName(b) == "Previous place");
        Assert.Equal("Shift+F3", previous.ToolTip);
        Assert.Equal("F3", reader.NextButton.ToolTip);
        Assert.Null(model.Keys.Choose(KeyAction.Find, Read("Ctrl+J")));
        Assert.Null(model.Keys.Choose(KeyAction.PreviousPlace, Read("F2")));
        Assert.Null(model.Keys.Choose(KeyAction.NextPlace, Read("F7")));
        await Settle(reader);
        Assert.Equal("F7", reader.NextButton.ToolTip);
        Assert.DoesNotContain(Words(reader), t => System.Text.RegularExpressions.Regex.IsMatch(t, @"\bF3\b|Ctrl\+F\b"));
        Assert.Equal(("F2", "Words in this conversation (Ctrl+J)"), (previous.ToolTip, reader.FindBox.ToolTip));
        reader.List.Focus();
        Assert.False(await Press(reader, "Ctrl+F"));
        Assert.True(await Press(reader, "F2"));
        Assert.False(await Press(reader, "Shift+F3"));
        Assert.True(await Press(reader, "Ctrl+J"));
        Assert.Same(reader.FindBox, FocusManager.GetFocusedElement(reader));
        reader.Close();

        await Task.WhenAll(model.PollAsync(), model.RefreshAsync());
        var limits = Shown(new LimitWindow(null, model, model.Rows.First(r => r.HasLimits)));
        await Settle(limits);
        Assert.Null(model.Keys.Choose(KeyAction.Refresh, Read("F6")));
        await Settle(limits);
        Assert.Equal("F6", limits.RefreshButton.ToolTip);
        Assert.False(await Press(limits, "F5"));
        Assert.True(await Press(limits, "F6"));
        limits.Close();
    });

    [Fact]
    public void A_key_is_changed_taken_away_and_given_back_in_the_list_with_the_keyboard_alone() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        var dialog = Shown(new KeysDialog(model));
        await Settle(dialog);
        var its = dialog.Of(KeyAction.Palette);
        var (told, read) = (new List<string>(), 0);
        void Hear(string text) => told.Add(text);
        void Read1(UIElement part) => read++;
        MainWindow.Told += Hear;
        MainWindow.Announced += Read1;
        try
        {
            Assert.Same(its.Button, FocusManager.GetFocusedElement(dialog));
            Assert.Equal(("Ctrl+K", "Go somewhere or do something by typing it, Ctrl+K", false), (its.Button.Content, AutomationProperties.GetName(its.Button), dialog.AllButton.IsEnabled));
            void Click(Button button) => button.RaiseEvent(new(ButtonBase.ClickEvent));

            Click(its.Button);
            await Settle(dialog);
            Assert.Equal((true, true, "Press a key…", 1), (its.IsOpen, model.IsChoosingKey, its.Button.Content, read));
            Assert.EndsWith("Esc keeps Ctrl+K.", its.Said);
            // The keyboard can go on to the buttons below and out of the line.
            foreach (var key in new[] { "Tab", "Shift+Tab", "LeftCtrl", "Enter" }) Assert.False(its.Press(Enum.Parse<Key>(key.Split('+')[^1]), key.Contains('+') ? Shift : 0), key);
            Assert.False(its.Press(Key.F4, ModifierKeys.Alt));

            Assert.True(await Press(dialog, "F5"));
            Assert.Equal((true, 2, "Ctrl+K"), (its.IsOpen, read, model.Keys.Text(KeyAction.Palette)));
            Assert.Equal("F5 already does this in OmniGraft: Refresh, on a page that can be refreshed. Ctrl+K stays. Press another one.", its.Said);
            // Escape leaves the line and not the window, also while it is still held.
            Assert.True(await Press(dialog, "Escape"));
            Assert.Equal((false, false, "Ctrl+K", true), (its.IsOpen, model.IsChoosingKey, its.Button.Content, dialog.IsVisible));
            Assert.True(await Press(dialog, "Escape", repeats: true));
            Assert.Same(its.Button, FocusManager.GetFocusedElement(dialog));

            Click(its.Button);
            Assert.True(await Press(dialog, "Ctrl+J"));
            Assert.Equal((false, "Ctrl+J", "Originally Ctrl+K", true), (its.IsOpen, its.Button.Content, its.Line.Note, dialog.AllButton.IsEnabled));
            Assert.Equal("Go somewhere or do something by typing it: Ctrl+J", told[^1]);
            Assert.Same(its.Button, FocusManager.GetFocusedElement(dialog));

            // Only one line waits for a key.
            Click(its.Button);
            var other = dialog.Of(KeyAction.Refresh);
            Click(other.Button);
            Assert.Equal((false, true, true), (its.IsOpen, other.IsOpen, model.IsChoosingKey));
            Assert.True(other.None.Focus());
            Click(other.None);
            Assert.Same(other.Button, FocusManager.GetFocusedElement(dialog));
            Assert.Equal(("None", false), (other.Button.Content, other.IsOpen));
            Assert.EndsWith(": no key", told[^1]);
            Assert.Equal("Refresh, on a page that can be refreshed, no key", AutomationProperties.GetName(other.Button));
            Click(other.Button);
            Assert.EndsWith("Esc leaves it without one.", other.Said);
            Assert.False(other.None.IsVisible);
            Click(other.Back);
            Assert.Equal(("F5", ""), (other.Button.Content, other.Line.Note));

            // All of them, but only after a yes.
            Assert.Null(model.Keys.Choose(KeyAction.Find, Read("F6")));
            QuestionBox.Show = (_, _, _, _, _) => MessageBoxResult.Cancel;
            Click(dialog.AllButton);
            Assert.True(model.Keys.AnyChanged);
            QuestionBox.Show = (_, _, _, _, _) => MessageBoxResult.OK;
            Click(dialog.AllButton);
            Assert.Equal((false, "Ctrl+K", "Ctrl+F", false), (model.Keys.AnyChanged, its.Button.Content, dialog.Of(KeyAction.Find).Button.Content, dialog.AllButton.IsEnabled));
            Assert.Same(dialog.CloseButton, FocusManager.GetFocusedElement(dialog));
            Assert.Equal("All keys are the original ones again.", told[^1]);

            Click(its.Button);
            model.Pressed(model.OpenKey, () => Assert.Fail("The window would have gone away."));
            Assert.Contains("your shortcut key to show OmniGraft", its.Said);
            dialog.Close();
            Assert.False(model.IsChoosingKey);
        }
        finally { MainWindow.Told -= Hear; MainWindow.Announced -= Read1; }
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2.25)]
    public void The_box_for_the_key_that_shows_OmniGraft_is_found_in_Settings(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var (model, window) = await OpenFrame();
            await Settle(window);
            foreach (var (typed, name) in new[] { ("shortcut anywhere", "Shortcut key to show OmniGraft"), ("always on top", "Keep the window above others"), ("taskbar button", "Leave the window out of the taskbar"), ("remap keys", "Keyboard shortcuts") })
                Assert.Contains(new PaletteLines(window, model).For(typed).Lines, l => l.Name == name && l.Place.StartsWith("Settings"));
            model.OpenKey.Start(k => k?.Key == 'K' ? $"Another program already uses {k}." : null);
            var page = window.SettingsHere;
            window.Go(Place.Settings);
            page.Choose(page.WindowsAndUpdates);
            await Settle(window);
            var box = page.OpenKeyBox;
            var (text, off) = ((TextBox)box.FindName("KeyBox"), (Button)box.FindName("OffButton"));
            Assert.Equal(("Shortcut key to show OmniGraft", "Turn off the shortcut key to show OmniGraft"), (AutomationProperties.GetName(text), AutomationProperties.GetName(off)));
            Assert.Equal(("Shortcut key for usage", "Turn off the shortcut key for usage"), (AutomationProperties.GetName((TextBox)page.UsageKeyBox.FindName("KeyBox")) is { Length: > 0 } usage ? usage : page.UsageKeyBox.Label, page.UsageKeyBox.OffName));
            Assert.False(box.Take(Key.Tab, 0));
            Assert.True(box.Take(Key.O, Ctrl | Shift));
            Assert.True(box.Take(Key.K, Ctrl | Shift));
            await Settle(window);
            Assert.Equal("Ctrl+Shift+O", text.Text);
            Assert.StartsWith("Another program already uses Ctrl+Shift+K.", ((TextBlock)box.FindName("StateText")).Text);
            Assert.Equal("", model.Settings.UsageKey);
            foreach (var part in new FrameworkElement[] { text, off }) Assert.InRange(part.TransformToAncestor(box).TransformBounds(new(part.RenderSize)).Right, 1, box.ActualWidth + 0.5);
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    /// With combinations no keyboard has, as the PC may be in use.
    [Fact]
    public void Two_keys_for_every_program_work_side_by_side() => OnWindowThread(async () =>
    {
        var (usage, open) = (0, 0);
        using var one = new HotKey(() => usage++);
        using var other = new HotKey(() => open++);
        Assert.Null(one.Take(Read("Ctrl+Alt+Shift+F22")));
        Assert.Null(other.Take(Read("Ctrl+Alt+Shift+F21")));
        SendMessage(other.Window, 0x0312, 1, 0);
        Assert.Equal((0, 1), (usage, open));
        await Task.CompletedTask;
    });
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint SendMessage(nint window, int message, nint w, nint l);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int GetWindowLong(nint window, int what);
    private static bool IsOnScreen(Window window) => IsWindowVisible(new WindowInteropHelper(window).Handle);
    private static bool IsTopmost(Window window) => (GetWindowLong(new WindowInteropHelper(window).Handle, -20) & 8) != 0;
    /// Windows makes a button for a window that has this, or that nobody owns.
    private static bool HasButton(Window window) => (GetWindowLong(new WindowInteropHelper(window).Handle, -20) & 0x40000) != 0;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_key_shows_the_window_and_hides_it_when_it_is_in_front(bool outOfTaskbar) => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        // The X would end OmniGraft. The key never does.
        (model.QuitOnClose, model.OutOfTaskbar) = (true, outOfTaskbar);
        var (front, hasIcon) = (false, true);
        var window = new MainWindow(model);
        var keeper = new WindowKeeper(window, model) { InFront = () => front ? WindowFamily.Handle(window) : 0, HasIcon = () => hasIcon };
        keeper.Toggle();
        await Settle(window);
        Assert.True(IsOnScreen(window));
        // Another program is in front of it.
        keeper.Toggle();
        Assert.True(IsOnScreen(window));
        front = true;
        keeper.Toggle();
        await Settle(window);
        Assert.False(window.IsVisible);
        Assert.NotNull(model.Settings.WindowPlace);
        front = false;
        keeper.Toggle();
        await Settle(window);
        Assert.True(IsOnScreen(window));

        // A dialog goes and comes with it, with what is in it.
        var dialog = new KeysDialog(model) { Owner = window };
        _ = window.Dispatcher.BeginInvoke(() => dialog.ShowDialog());
        await Settle(dialog);
        Assert.True(IsOnScreen(dialog));
        front = true;
        keeper.Toggle();
        await Settle(window);
        Assert.False(IsOnScreen(dialog));
        // The taskbar still shows that something waits.
        Assert.True(outOfTaskbar ? !IsOnScreen(window) : IsOnScreen(window) && window.WindowState == WindowState.Minimized);
        front = false;
        keeper.Toggle();
        await Settle(window);
        Assert.Equal((true, true, WindowState.Normal), (IsOnScreen(window), IsOnScreen(dialog), window.WindowState));
        dialog.Close();
        await Settle(window);

        // Without its icon it has to stay where it can be found.
        (hasIcon, front) = (false, true);
        keeper.Toggle();
        Assert.Equal((true, WindowState.Minimized), (window.IsVisible, window.WindowState));
        window.Close();
    });

    [Fact]
    public void The_window_stays_above_others_with_its_conversations_and_leaves_the_taskbar_only_while_the_icon_is_there() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var hasIcon = true;
        var keeper = new WindowKeeper(window, model) { HasIcon = () => hasIcon };
        keeper.Show();
        await Settle(window);
        Assert.Equal((false, true), (IsTopmost(window), HasButton(window)));
        window.Go(Place.Conversations);
        var backend = new DemoBackend();
        await Settle(window);
        var chats = (ChatsPage)window.Page;
        chats.OpenChat!(backend.LoadChats(backend.Accounts().First(a => a is { Provider: Provider.Claude, IsDefault: true }), default).Chats[0], "", null);
        var reader = Assert.Single(window.Readers);
        model.WindowOnTop = true;
        await Settle(window);
        Assert.Equal((true, true), (IsTopmost(window), IsTopmost(reader)));
        model.WindowOnTop = false;
        await Settle(window);
        Assert.Equal((false, false), (IsTopmost(window), IsTopmost(reader)));
        reader.Close();

        model.OutOfTaskbar = true;
        await Settle(window);
        Assert.Equal((false, true, true), (HasButton(window), window.IsVisible, IsOnScreen(window)));
        // Minimized, it would leave only the end of a title bar on the desktop.
        window.WindowState = WindowState.Minimized;
        await Settle(window);
        Assert.False(IsOnScreen(window));
        keeper.Show();
        await Settle(window);
        Assert.Equal((WindowState.Normal, true), (window.WindowState, IsOnScreen(window)));
        // Explorer is gone, and its icon with it.
        hasIcon = false;
        keeper.LookForIcon();
        Assert.Equal((true, true), (HasButton(window), IsOnScreen(window)));
        hasIcon = true;
        keeper.LookForIcon();
        Assert.False(HasButton(window));
        model.OutOfTaskbar = false;
        Assert.True(HasButton(window));
        window.Close();
    });

    private delegate bool Look(nint window, nint more);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint thread, Look look, nint more);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern int GetClassName(nint window, System.Text.StringBuilder name, int size);

    /// The windows of this thread that can be seen, the highest first.
    private static List<nint> OnScreen()
    {
        var found = new List<nint>();
        EnumThreadWindows(GetCurrentThreadId(), (w, _) => { if (IsWindowVisible(w)) found.Add(w); return true; }, 0);
        return found;
    }

    /// The small windows of Windows itself, such as a question.
    private static List<nint> Natives() => [.. OnScreen().Where(w => { var name = new System.Text.StringBuilder(16); GetClassName(w, name, 16); return name.ToString() == "#32770"; })];
    private static async Task<nint> Native() { for (var i = 0; i < 400; i++) { if (Natives() is [var found, ..]) return found; await Task.Delay(5); } throw new Xunit.Sdk.XunitException("No question came."); }
    private static void Cancel(nint question) => SendMessage(question, 0x111 /* WM_COMMAND */, 2, 0);

    [Fact]
    public void A_question_that_belongs_to_no_window_comes_above_one_that_is_kept_on_top() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        model.WindowOnTop = true;
        await Settle(window);
        // The menu of the icon has the keyboard, and isn't above others.
        var menu = Shown(new Window { Width = 100, Height = 100 });
        menu.Activate();
        await Settle(menu);
        var answer = MessageBoxResult.None;
        _ = window.Dispatcher.BeginInvoke(() => answer = asks(null, "Quit?", "OmniGraft", MessageBoxButton.OKCancel, MessageBoxImage.Question));
        var question = await Native();
        var all = OnScreen();
        Assert.True((GetWindowLong(question, -20) & 8) != 0);
        Assert.True(all.IndexOf(question) < all.IndexOf(WindowFamily.Handle(window)));
        Cancel(question);
        await Settle(window);
        Assert.Equal(MessageBoxResult.Cancel, answer);
        menu.Close();
        window.Close();
    });

    [Fact]
    public void A_question_of_an_agent_stays_above_the_window_and_its_dialogs() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        model.WindowOnTop = true;
        var ask = new AskWindow(AskModel.Of(AskModelTests.Request("Bash", new { command = "dir" }), () => "work")!, 0);
        ask.Show();
        await Settle(window);
        bool IsAbove(Window other) { var all = OnScreen(); return all.IndexOf(WindowFamily.Handle(ask)) < all.IndexOf(WindowFamily.Handle(other)); }
        var at = PlaceOf(ask);
        MoveTo(WindowFamily.Handle(window), at.Left, at.Top);
        // As a click on the window does it.
        SetWindowPos(WindowFamily.Handle(window), 0, 0, 0, 0, 0, 0x13);
        Assert.True(IsAbove(window));
        var dialog = new KeysDialog(model) { Owner = window };
        _ = window.Dispatcher.BeginInvoke(() => dialog.ShowDialog());
        await Settle(dialog);
        Assert.True(IsOnScreen(dialog));
        MoveTo(WindowFamily.Handle(dialog), at.Left, at.Top);
        Assert.True(IsAbove(dialog));
        // A file dialog of Windows takes the keyboard from it.
        SetWindowPos(WindowFamily.Handle(dialog), 0, 0, 0, 0, 0, 0x13);
        dialog.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, dialog, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
        await Settle(dialog);
        Assert.True(IsAbove(dialog));
        dialog.Close();
        ask.Close();
        window.Close();
    });
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [Fact]
    public void What_stays_on_top_comes_back_above_the_window_by_itself_and_in_its_order() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var mini = new MiniWindow(model);
        mini.Open();
        var bar = Shown(new DictationBar(model.Dictation.Example("")));
        var ask = new AskWindow(AskModel.Of(AskModelTests.Request("Bash", new { command = "dir" }), () => "work")!, 0);
        ask.Show();
        await model.LoadAsync();
        model.MiniForm = MiniForm.RightEdge;
        await WithEdge(model, async edge =>
        {
            await Settle(window);
            Window[] kept = [ask, bar, edge, mini];
            void AreAbove(params nint[] others)
            {
                var all = OnScreen();
                var places = kept.Select(k => all.IndexOf(WindowFamily.Handle(k))).ToList();
                Assert.DoesNotContain(-1, places);
                Assert.True(places[0] < places[1] && places[1] < places[2] && places[1] < places[3], string.Join(",", places));
                Assert.All(others, o => Assert.True(places.Max() < all.IndexOf(o), $"{string.Join(",", places)} over {all.IndexOf(o)}"));
            }
            var (main, active) = (WindowFamily.Handle(window), GetActiveWindow());
            // All at one place, as only what is covered moves.
            var at = PlaceOf(edge);
            foreach (var other in kept.Append(window).Where(o => o != edge)) MoveTo(WindowFamily.Handle(other), at.Left, at.Top);
            AreAbove();
            // Turned on in the window itself, which moves no keyboard.
            model.WindowOnTop = true;
            AreAbove(main);
            // It rises, whatever did that.
            const uint keepPlaceAndFocus = 0x13;
            SetWindowPos(main, 0, 0, 0, 0, 0, keepPlaceAndFocus);
            AreAbove(main);
            Assert.Equal(active, GetActiveWindow());
            // Nothing moves when nothing is covered.
            var moves = 0;
            foreach (var one in kept) HwndSource.FromHwnd(WindowFamily.Handle(one))!.AddHook((nint _, int message, nint _, nint _, ref bool _) => { if (message == 0x46) moves++; return 0; }); // WM_WINDOWPOSCHANGING
            window.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, window) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
            Assert.Equal(0, moves);
            // A question of Windows takes the window along.
            _ = window.Dispatcher.BeginInvoke(() => asks(window, "Sure?", "OmniGraft", MessageBoxButton.OKCancel, MessageBoxImage.Question));
            var native = await Native();
            await Settle(window);
            MoveTo(native, at.Left, at.Top);
            SetWindowPos(main, 1, 0, 0, 0, 0, keepPlaceAndFocus);
            SetWindowPos(native, 0, 0, 0, 0, 0, keepPlaceAndFocus);
            AreAbove(main, native);
            SendMessage(native, 0x10, 0, 0);
            await Settle(window);
            // One that isn't kept above others any more is left where it is.
            model.MiniOnTop = false;
            SetWindowPos(main, 0, 0, 0, 0, 0, keepPlaceAndFocus);
            var all = OnScreen();
            Assert.True(all.IndexOf(main) < all.IndexOf(WindowFamily.Handle(mini)));
            Assert.True(all.IndexOf(WindowFamily.Handle(edge)) < all.IndexOf(main));
        });
        foreach (var other in new Window[] { ask, bar, mini, window }) other.Close();
    });

    private static void MoveTo(nint window, int left, int top) => SetWindowPos(window, 0, left, top, 0, 0, 0x1 | 0x4 | 0x10);
    private static (int Left, int Top, int Right, int Bottom) PlaceOf(Window window) { Assert.True(GetWindowRect(WindowFamily.Handle(window), out var r)); return (r.Left, r.Top, r.Right, r.Bottom); }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private struct Sides { public int Left, Top, Right, Bottom; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Sides sides);

    [Fact]
    public void Limits_come_back_on_top_only_when_they_are_covered_also_by_a_move() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        model.WindowOnTop = true;
        var mini = new MiniWindow(model);
        mini.Open();
        // As the film of another program that stays on top itself.
        var film = Shown(new Window { Width = 400, Height = 400, WindowStyle = WindowStyle.None, Topmost = true });
        await Settle(window);
        var (main, its) = (WindowFamily.Handle(window), WindowFamily.Handle(mini));
        bool IsAbove(nint one, nint other) { var all = OnScreen(); return all.IndexOf(one) < all.IndexOf(other); }
        var at = PlaceOf(mini);
        MoveTo(WindowFamily.Handle(film), at.Left, at.Top);
        MoveTo(main, at.Right + 50, at.Top);
        // A click on the window, which is beside it.
        SetWindowPos(main, 0, 0, 0, 0, 0, 0x13);
        Assert.True(IsAbove(WindowFamily.Handle(film), its));
        // Moved over it.
        MoveTo(main, at.Left, at.Top);
        Assert.True(IsAbove(its, main));

        // The same with a dialog.
        MoveTo(main, at.Right + 50, at.Top);
        var dialog = new KeysDialog(model) { Owner = window };
        _ = window.Dispatcher.BeginInvoke(() => dialog.ShowDialog());
        await Settle(dialog);
        var over = WindowFamily.Handle(dialog);
        MoveTo(over, at.Right + 50, at.Top);
        SetWindowPos(over, 0, 0, 0, 0, 0, 0x13);
        dialog.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, dialog) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
        Assert.True(IsAbove(over, its));
        MoveTo(over, at.Left, at.Top);
        Assert.True(IsAbove(its, over));
        dialog.Close();
        foreach (var w in new[] { film, mini, window }) w.Close();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_dialog_of_a_mini_window_that_is_not_on_top_is_never_under_the_window_it_locks(bool isMinimized) => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        nint front = 0;
        var keeper = new WindowKeeper(window, model) { InFront = () => front };
        keeper.Show();
        (model.WindowOnTop, model.MiniOnTop) = (true, false);
        var mini = new MiniWindow(model);
        mini.Open();
        await Settle(window);
        var at = PlaceOf(mini);
        MoveTo(WindowFamily.Handle(window), at.Left - 100, at.Top - 100);
        if (isMinimized) window.WindowState = WindowState.Minimized;
        var limits = new MiniLimitsDialog(model) { Owner = mini };
        _ = window.Dispatcher.BeginInvoke(() => limits.ShowDialog());
        await Settle(limits);
        MoveTo(WindowFamily.Handle(limits), at.Left, at.Top);
        if (isMinimized) keeper.Toggle();
        await Settle(limits);
        var all = OnScreen();
        Assert.Equal((WindowState.Normal, false), (window.WindowState, WindowFamily.CanBeUsed(WindowFamily.Handle(window))));
        Assert.True(all.IndexOf(WindowFamily.Handle(limits)) < all.IndexOf(WindowFamily.Handle(window)));
        Assert.Equal(WindowFamily.Handle(limits), GetActiveWindow());
        limits.Close();
        foreach (var w in new Window[] { mini, window }) w.Close();
    });

    [Fact]
    public void The_panel_by_the_clock_lies_over_the_limits_and_a_page_is_dragged_on_while_they_rise() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        model.WindowOnTop = true;
        var mini = new MiniWindow(model);
        mini.Open();
        var ask = new AskWindow(AskModel.Of(AskModelTests.Request("Bash", new { command = "dir" }), () => "work")!, 0);
        ask.Show();
        await Settle(window);
        // All at one place, as only what is covered moves.
        var at = PlaceOf(window);
        foreach (var other in new Window[] { ask, mini }) MoveTo(WindowFamily.Handle(other), at.Left, at.Top);
        void Rise() => SetWindowPos(WindowFamily.Handle(window), 0, 0, 0, 0, 0, 0x13);
        int At(Window its) => OnScreen().IndexOf(WindowFamily.Handle(its));

        MenuPlace Line(Place its) => window.Reachable.Single(p => p.Place == its);
        Point Middle(Place its, double down) { var item = (ListBoxItem)window.Menu.ItemContainerGenerator.ContainerFromItem(Line(its)); return item.TranslatePoint(new(20, item.ActualHeight / 2 + down), window.Menu); }
        var drag = window.Dragging;
        drag.Press(Line(Place.Subscriptions), Middle(Place.Subscriptions, 0));
        drag.Over(Middle(Place.Usage, -8));
        var spot = drag.Spot;
        Rise();
        await Settle(window);
        Assert.True(At(mini) < At(window));
        Assert.Equal((Line(Place.Subscriptions), spot), (drag.Dragged, drag.Spot));
        drag.Let();
        Assert.Equal(Place.Subscriptions, window.PlacesNow[1].Place);

        var panel = new TrayPanel(model, () => { }) { Left = -20_000, Top = 0 };
        panel.Show();
        panel.Activate();
        await Settle(panel);
        MoveTo(WindowFamily.Handle(panel), at.Left, at.Top);
        // Whatever makes the limits look where they are.
        panel.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, panel) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
        await Settle(panel);
        Assert.True(panel.IsVisible);
        Assert.True(At(ask) < At(panel) && At(panel) < At(mini) && At(mini) < At(window), $"{At(ask)} {At(panel)} {At(mini)} {At(window)}");
        panel.Hide();
        foreach (var other in new Window[] { panel, ask, mini, window }) other.Close();
    });

    [Fact]
    public void The_window_comes_forward_behind_a_dialog_of_the_mini_window() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        nint front = 0;
        var keeper = new WindowKeeper(window, model) { InFront = () => front };
        keeper.Show();
        model.MiniOnTop = false;
        var mini = new MiniWindow(model);
        mini.Open();
        // As a browser over all of it.
        var other = Shown(new Window { Width = 300, Height = 300 });
        var limits = new MiniLimitsDialog(model) { Owner = mini };
        _ = window.Dispatcher.BeginInvoke(() => limits.ShowDialog());
        await Settle(limits);
        SetWindowPos(WindowFamily.Handle(window), 1, 0, 0, 0, 0, 0x13);
        SetWindowPos(WindowFamily.Handle(other), 0, 0, 0, 0, 0, 0x13);
        Assert.False(WindowFamily.CanBeUsed(WindowFamily.Handle(window)));
        keeper.Toggle();
        await Settle(limits);
        var all = OnScreen();
        int At(Window w) => all.IndexOf(WindowFamily.Handle(w));
        Assert.True(At(window) < At(other), $"{At(window)} {At(other)}");
        Assert.True(At(limits) < At(window));
        Assert.Equal(WindowFamily.Handle(limits), GetActiveWindow());
        limits.Close();
        foreach (var w in new[] { other, mini, window }) w.Close();
    });

    [Fact]
    public void A_dialog_that_is_away_while_names_are_hidden_comes_back_covered() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(before: HiddenNames.Follow);
        nint front = 0;
        var keeper = new WindowKeeper(window, model) { InFront = () => front };
        keeper.Show();
        var typed = new DetailsDialog(window, model, model.Rows.First(r => r.IsExtra));
        _ = window.Dispatcher.BeginInvoke(() => typed.ShowDialog());
        await Settle(typed);
        var (box, title) = ((TextBox)typed.FindName("NoteBox"), typed.Title);
        box.Text = "zw";
        front = WindowFamily.Handle(typed);
        keeper.Toggle();
        await Settle(window);
        Assert.False(IsOnScreen(typed));
        model.HideNames = true;
        await Settle(window);
        front = 0;
        keeper.Toggle();
        await Settle(typed);
        Assert.Equal((true, true, "OmniGraft", false), (IsOnScreen(typed), Covered.Is(typed), typed.Title, box.IsVisible));
        // The keyboard is at what is said about it.
        Assert.Equal(Covered.Text, (FocusManager.GetFocusedElement(typed) as TextBlock)?.Text);
        model.HideNames = false;
        await Settle(typed);
        Assert.Equal((false, title, "zw", true), (Covered.Is(typed), typed.Title, box.Text, box.IsVisible));
        typed.Close();
        window.Close();
    });

    [Fact]
    public void Dictation_that_works_keeps_its_key_when_its_page_is_opened() => OnWindowThread(async () =>
    {
        var folder = System.IO.Directory.CreateTempSubdirectory("og-speech-").FullName;
        var speech = SpeechModel.All[0];
        using (var file = System.IO.File.Create(System.IO.Path.Combine(folder, speech.File))) file.SetLength(speech.Bytes);
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        model.Dictation.IsSupported = () => true;
        var desk = new FakeDesk();
        model.Dictation.Start(desk, new FakeMicrophone(), new FakeRecogniser(), new(folder));
        await model.Dictation.Tidied;
        Assert.Null(model.Keys.Choose(KeyAction.NextPlace, Read("F9")));
        model.ShowConversations = false;
        model.Dictation.On = true;
        Assert.True(model.Dictation.Works);
        // The action is there again, without its key.
        model.ShowConversations = true;
        Assert.Equal("", model.Keys.Text(KeyAction.NextPlace));
        var window = Shown(new Window { Content = new DictationBox { DataContext = model.Dictation }, Width = 600, Height = 900 });
        await Settle(window);
        model.Dictation.AlsoCopy = !model.Dictation.AlsoCopy;
        Assert.Equal((true, "", 0x78, ""), (model.Dictation.Works, model.Dictation.KeyProblem, desk.Key, model.Keys.Text(KeyAction.NextPlace)));
        // Turned off and on again, it asks like everything else.
        model.Dictation.On = false;
        model.Dictation.On = true;
        Assert.Equal((false, "F9"), (model.Dictation.Works, model.Keys.Text(KeyAction.NextPlace)));
        window.Close();
        model.Dictation.Dispose();
        System.IO.Directory.Delete(folder, true);
    });

    [Fact]
    public void A_question_of_Windows_belongs_to_the_window_and_goes_and_comes_with_it() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        nint front = 0;
        var keeper = new WindowKeeper(window, model) { InFront = () => front };
        keeper.Show();
        await Settle(window);
        _ = window.Dispatcher.BeginInvoke(() => asks(window, "Sure?", "OmniGraft", MessageBoxButton.OKCancel, MessageBoxImage.Question));
        front = await Native();
        // It has the keyboard, so the window is in front, and nothing stays behind alone.
        keeper.Toggle();
        await Settle(window);
        Assert.Empty(Natives());
        Assert.Equal((true, WindowState.Minimized), (IsOnScreen(window), window.WindowState));
        var question = front;
        front = 0;
        keeper.Toggle();
        await Settle(window);
        Assert.Equal((WindowState.Normal, question), (window.WindowState, Assert.Single(Natives())));
        // The keyboard is at the question, which is all that can be answered.
        Assert.Equal((false, question), (window.IsActive, GetActiveWindow()));
        Cancel(question);
        await Settle(window);

        // Asked from a dialog, it goes with both.
        var dialog = new KeysDialog(model) { Owner = window };
        _ = window.Dispatcher.BeginInvoke(() => dialog.ShowDialog());
        await Settle(dialog);
        _ = window.Dispatcher.BeginInvoke(() => asks(dialog, "Sure?", "OmniGraft", MessageBoxButton.OKCancel, MessageBoxImage.Question));
        question = front = await Native();
        keeper.Toggle();
        await Settle(window);
        Assert.Empty(Natives());
        Assert.False(IsOnScreen(dialog));
        front = 0;
        keeper.Toggle();
        await Settle(window);
        Assert.Equal((true, question), (IsOnScreen(dialog), Assert.Single(Natives())));
        Assert.Equal(question, GetActiveWindow());

        // Opened from the taskbar instead.
        front = question;
        keeper.Toggle();
        await Settle(window);
        window.WindowState = WindowState.Normal;
        window.Activate();
        await Settle(window);
        Assert.Equal((question, question), (Assert.Single(Natives()), GetActiveWindow()));

        // Names are hidden while it is away. It can have one in it, so it doesn't come back.
        keeper.Toggle();
        await Settle(window);
        QuestionBox.CloseAll();
        await Settle(window);
        front = 0;
        keeper.Toggle();
        await Settle(window);
        Assert.Equal((true, 0), (IsOnScreen(dialog), Natives().Count));
        dialog.Close();
        window.Close();
    });
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetActiveWindow();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_window_opened_from_it_goes_and_comes_with_it(bool outOfTaskbar) => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        nint front = 0;
        var keeper = new WindowKeeper(window, model) { InFront = () => front };
        model.OutOfTaskbar = outOfTaskbar;
        keeper.Show();
        // Like the list of an agent's helpers, which doesn't keep the window waiting.
        var list = Shown(new Window { Owner = window, Width = 200, Height = 200 });
        await Settle(window);
        front = WindowFamily.Handle(list);
        for (var again = 0; again < 2; again++)
        {
            keeper.Toggle();
            await Settle(window);
            Assert.Equal((false, false), (IsOnScreen(window), IsOnScreen(list)));
            keeper.Toggle();
            await Settle(window);
            Assert.Equal((true, true, WindowState.Normal), (IsOnScreen(window), IsOnScreen(list), window.WindowState));
        }
        // The X hides both as well.
        Assert.True(keeper.Close());
        await Settle(window);
        Assert.Equal((false, false), (IsOnScreen(window), IsOnScreen(list)));
        window.Close();
    });

    [Fact]
    public void The_window_can_always_be_reached_by_a_button_or_by_the_icon() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var hasIcon = true;
        nint front = 0;
        var keeper = new WindowKeeper(window, model) { HasIcon = () => hasIcon, InFront = () => front };
        keeper.Show();
        await Settle(window);
        front = WindowFamily.Handle(window);
        // Its button is taken away while it is down there: no end of a title bar stays on the desktop.
        window.WindowState = WindowState.Minimized;
        await Settle(window);
        model.OutOfTaskbar = true;
        await Settle(window);
        Assert.False(IsOnScreen(window));

        // Explorer starts anew, and the icon isn't there when the window goes away.
        foreach (var way in new Action[] { () => window.WindowState = WindowState.Minimized, keeper.Toggle, () => keeper.Close() })
        {
            hasIcon = true;
            keeper.Show();
            await Settle(window);
            Assert.Equal((true, false), (IsOnScreen(window), HasButton(window)));
            hasIcon = false;
            way();
            await Settle(window);
            Assert.Equal((true, true, WindowState.Minimized), (IsOnScreen(window), HasButton(window), window.WindowState));
        }
        window.Close();
    });

    [Fact]
    public void A_click_further_down_reaches_its_button_while_a_line_is_open() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        var dialog = Shown(new KeysDialog(model));
        await Settle(dialog);
        var (first, next) = (dialog.Of(KeyAction.Palette), dialog.Of(KeyAction.Names));
        first.Open();
        await Settle(dialog);
        double Top() => next.Button.TranslatePoint(new(), dialog.Groups).Y;
        void Mouse1(RoutedEvent what) => next.Button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = what });
        var before = Top();
        // What WPF makes of a press: these two, and the click only if the button is still under the mouse at the end.
        Mouse1(Mouse.PreviewMouseDownEvent);
        AppPage.GiveKeyboard(next.Button);
        await Settle(dialog);
        // Its place stays, and no key counts any more.
        Assert.Equal((before, true, false, false), (Top(), first.IsOpen, first.IsWaiting, model.IsChoosingKey));
        Mouse1(Mouse.PreviewMouseUpEvent);
        next.Button.RaiseEvent(new(ButtonBase.ClickEvent));
        await Settle(dialog);
        Assert.Equal((false, true, true), (first.IsOpen, next.IsWaiting, Top() < before));

        // With the keyboard, a line closes as soon as it is left.
        AppPage.GiveKeyboard(first.Button);
        await Settle(dialog);
        Assert.False(next.IsOpen);
        dialog.Close();
    });

    [Fact]
    public void Choosing_a_key_says_how_it_ended_and_goes_on_after_a_refusal() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        var dialog = Shown(new KeysDialog(model));
        await Settle(dialog);
        var told = new List<string>();
        MainWindow.Told += told.Add;
        try
        {
            void Click(Button button) => button.RaiseEvent(new(ButtonBase.ClickEvent));
            var its = dialog.Of(KeyAction.Palette);
            Click(its.Button);
            await Settle(dialog);
            Assert.EndsWith("Ctrl+K, press a key", AutomationProperties.GetName(its.Button));
            Assert.True(await Press(dialog, "Escape"));
            Assert.Equal("Ctrl+K stays.", told[^1]);
            Click(its.Button);
            Click(its.Button);
            Assert.Equal((2, "Ctrl+K stays.", false), (told.Count, told[^1], its.IsOpen));

            // The original one was given to something else meanwhile.
            Assert.Null(model.Keys.Choose(KeyAction.Palette, Read("Ctrl+J")));
            Assert.Null(model.Keys.Choose(KeyAction.Find, Read("Ctrl+K")));
            Click(its.Button);
            await Settle(dialog);
            its.Back.Focus();
            Click(its.Back);
            await Settle(dialog);
            Assert.StartsWith("Ctrl+K already does this", its.Said);
            Assert.Same(its.Button, FocusManager.GetFocusedElement(dialog));
            // A key counts on the buttons below as well.
            its.None.Focus();
            await Press(dialog, "Space");
            Assert.StartsWith("Ctrl+K already does this", its.Said);
            Assert.True(await Press(dialog, "Ctrl+M"));
            Assert.Equal(("Ctrl+M", false), (model.Keys.Text(KeyAction.Palette), its.IsOpen));

            // Going back for all says which of them has none.
            model.OpenKey.Start(_ => null);
            Assert.Null(model.Keys.Choose(KeyAction.Names, Read("Ctrl+J")));
            model.OpenKey.Choose(Read("Ctrl+Shift+H"));
            QuestionBox.Show = (_, _, _, _, _) => MessageBoxResult.OK;
            Click(dialog.AllButton);
            await Settle(dialog);
            Assert.Equal((Visibility.Visible, dialog.AllText.Text), (dialog.AllText.Visibility, told[^1]));
            Assert.EndsWith("without a key: Hide names and emails, or show them again.", dialog.AllText.Text);
            model.OpenKey.TurnOff();
            Assert.Null(model.Keys.Choose(KeyAction.Names, Read("Ctrl+J")));
            Assert.Equal(Visibility.Collapsed, dialog.AllText.Visibility);
            Click(dialog.AllButton);
            Assert.Equal("All keys are the original ones again.", dialog.AllText.Text);
        }
        finally { MainWindow.Told -= told.Add; }
        dialog.Close();
    });

    [Fact]
    public void Dictation_never_takes_a_key_that_the_person_gave_to_something_else() => OnWindowThread(async () =>
    {
        var folder = System.IO.Directory.CreateTempSubdirectory("og-speech-").FullName;
        var speech = SpeechModel.All[0];
        using (var file = System.IO.File.Create(System.IO.Path.Combine(folder, speech.File))) file.SetLength(speech.Bytes);
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        model.Dictation.IsSupported = () => true;
        Assert.Null(model.Keys.Choose(KeyAction.Names, Read("F9")));
        var desk = new FakeDesk();
        model.Dictation.Start(desk, new FakeMicrophone(), new FakeRecogniser(), new(folder));
        await model.Dictation.Tidied;
        model.Dictation.On = true;
        const string names = "Hide names and emails, or show them again";
        Assert.Equal((false, null, "F9"), (model.Dictation.Works, desk.Key, model.Keys.Text(KeyAction.Names)));
        Assert.Equal($"Not ready yet. F9 already does this in OmniGraft: {names}.", model.Dictation.State);
        var box = new DictationBox { DataContext = model.Dictation };
        var window = Shown(new Window { Content = box, Width = 600, Height = 900 });
        await Settle(window);
        var (text, take) = ((TextBlock)box.FindName("KeyText"), (Button)box.FindName("TakeKeyButton"));
        Assert.Equal((true, true, "Use F9 for dictation"), (text.IsVisible, text.Text.Contains(names), take.Content));

        Assert.EndsWith("or use F9 for dictation. That then goes back to its original key.", text.Text);
        // What would really become of it.
        Assert.Null(model.Keys.Choose(KeyAction.Palette, Read("Ctrl+Shift+H")));
        Assert.EndsWith("That then has no key, as something else has Ctrl+Shift+H.", text.Text);
        Assert.Null(model.Keys.GoBack(KeyAction.Palette));
        Assert.Null(model.Keys.Choose(KeyAction.Names, Read("Ctrl+J")));
        model.Dictation.On = false;
        Assert.Null(model.Keys.Choose(KeyAction.Subscriptions, Read("F9")));
        model.Dictation.On = true;
        Assert.EndsWith("That then goes back to its original key.", text.Text);
        model.ShowPage(Place.Subscriptions, false);
        Assert.EndsWith("That page then has no key, as it is hidden from the menu.", text.Text);
        model.Dictation.TakeKey();
        Assert.Equal((true, ""), (model.Dictation.Works, model.Keys.Text(KeyAction.Subscriptions)));
        model.Dictation.On = false;
        Assert.Null(model.Keys.Choose(KeyAction.Names, Read("F9")));
        model.Dictation.On = true;

        // Another key, and back to that one while dictation works.
        model.Dictation.Key = "F8";
        Assert.Equal((true, false), (model.Dictation.Works, take.IsVisible));
        model.Dictation.Key = "F9";
        Assert.Equal((false, "F9"), (model.Dictation.Works, model.Keys.Text(KeyAction.Names)));
        // The person gives the action another key.
        Assert.Null(model.Keys.Choose(KeyAction.Names, Read("Ctrl+J")));
        Assert.Equal((true, 0x78), (model.Dictation.Works, desk.Key));

        model.Dictation.On = false;
        Assert.Null(model.Keys.Choose(KeyAction.Names, Read("F9")));
        model.Dictation.On = true;
        await Settle(window);
        // Another program has it as well. The action keeps it then.
        desk.Taken = true;
        take.Focus();
        take.RaiseEvent(new(ButtonBase.ClickEvent));
        await Settle(window);
        Assert.Equal((false, "F9", true), (model.Dictation.Works, model.Keys.Text(KeyAction.Names), take.IsVisible));
        Assert.Equal($"F9 already does this in OmniGraft: {names}. Another program uses F9 too, so dictation can’t have it. Choose another key above.", text.Text);
        Assert.True(Messages.IsMessage(text));
        Assert.Same(take, FocusManager.GetFocusedElement(window));
        desk.Taken = false;
        take.Focus();
        take.RaiseEvent(new(ButtonBase.ClickEvent));
        await Settle(window);
        Assert.Equal((true, KeyList.Names, false), (model.Dictation.Works, model.Keys.Text(KeyAction.Names), take.IsVisible));
        Assert.Same(box.FindName("KeyChoice"), FocusManager.GetFocusedElement(window));
        window.Close();
        model.Dictation.Dispose();
        System.IO.Directory.Delete(folder, true);
    });

    [Fact]
    public void The_key_that_copies_messages_can_be_changed_and_counts_in_every_window() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        messagesCopied = [];
        model.Say("The folder is gone.", true);
        await Settle(window);
        MainWindow.Announce(window.MessageText);
        Assert.Null(model.Keys.Choose(KeyAction.CopyMessage, Read("Ctrl+J")));
        await PressCopy(window);
        Assert.Empty(messagesCopied);
        Assert.True(await Press(window, "Ctrl+J"));
        Assert.Equal(["The folder is gone."], messagesCopied);
        Assert.Equal("Ctrl+J", ((MenuItem)Messages.MenuFor(window.MessageText).Items[0]).InputGestureText);

        // In a dialog, and in one that was opened from that.
        var text = new TextBlock { Text = "It couldn’t be saved." };
        Messages.SetIsMessage(text, true);
        var dialog = Shown(new Window { Owner = window, Width = 200, Height = 200 });
        var second = Shown(new Window { Owner = dialog, Content = text, Width = 200, Height = 200 });
        await Settle(second);
        await PressCopy(second);
        Assert.True(await Press(second, "Ctrl+J"));
        Assert.Equal(["The folder is gone.", "It couldn’t be saved."], messagesCopied);
        second.Close();
        dialog.Close();

        // Who has it is said, before what is wrong with a letter for editing text. Ctrl+A stays with that.
        Assert.Null(model.Keys.GoBack(KeyAction.CopyMessage));
        Assert.StartsWith("Ctrl+Shift+C already does this in OmniGraft: Copy the newest message", model.Keys.Choose(KeyAction.Find, Read("Ctrl+Shift+C")));
        Assert.Equal("Ctrl+A is for editing text.", model.Keys.Choose(KeyAction.Find, Read("Ctrl+A")));
        // Taken away, the menu of a message still copies it.
        model.Keys.TakeAway(KeyAction.CopyMessage);
        await PressCopy(window);
        Assert.Equal(2, messagesCopied.Count);
        Assert.Equal("", ((MenuItem)Messages.MenuFor(window.MessageText).Items[0]).InputGestureText);
        window.Close();
    });

    [Fact]
    public void What_is_wrong_with_a_key_can_be_copied_as_a_message() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        model.OpenKey.Start(_ => null);
        Assert.Null(model.Keys.Choose(KeyAction.Names, Read("Ctrl+J")));
        model.OpenKey.Choose(Read("Ctrl+Shift+H"));
        var dialog = Shown(new KeysDialog(model));
        QuestionBox.Show = (_, _, _, _, _) => MessageBoxResult.OK;
        dialog.AllButton.RaiseEvent(new(ButtonBase.ClickEvent));
        await Settle(dialog);
        List<string> Said() => [.. Inside<TextBlock>(dialog).Where(Messages.IsMessage).Select(t => t.Text)];
        Assert.Equal(["Ctrl+Shift+H is your shortcut key to show OmniGraft.", dialog.AllText.Text], Said().OrderBy(t => t == dialog.AllText.Text));
        var its = dialog.Of(KeyAction.Palette);
        its.Open();
        Assert.True(await Press(dialog, "Ctrl+F"));
        Assert.Contains(its.Said, Said());
        dialog.Close();
    });

    [Fact]
    public void The_way_to_the_rings_names_the_key_in_use_also_while_the_list_is_open() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend()) { GoToRings = () => { } };
        await model.LoadAsync();
        var dialog = Shown(new KeysDialog(model));
        IEnumerable<string> Texts() => Inside<TextBlock>(dialog).Select(t => t.Text);
        Assert.Contains("Ctrl+K, Go to the rings", Texts());
        Assert.Null(model.Keys.Choose(KeyAction.Palette, Read("Ctrl+J")));
        await Settle(dialog);
        Assert.Contains("Ctrl+J, Go to the rings", Texts());
        model.Keys.TakeAway(KeyAction.Palette);
        await Settle(dialog);
        Assert.DoesNotContain(Texts(), t => t.EndsWith(", Go to the rings"));
        dialog.Close();
    });

    [Fact]
    public void With_the_mini_window_hidden_from_the_menu_the_line_of_the_rings_follows_the_key_too() => OnWindowThread(async () =>
    {
        const string Give = "Give them the keyboard", InMenu = Give + ". Go to the rings is also in the menu of the icon by the clock";
        foreach (var hasKey in new[] { true, false })
        {
            var model = new MainModel(new DemoBackend()) { GoToRings = () => { } };
            await model.LoadAsync();
            model.ShowTrayItem(TrayItem.Mini, false);
            if (!hasKey) model.Keys.TakeAway(KeyAction.Palette);
            var dialog = Shown(new KeysDialog(model));
            (string, string) Line() { var line = Inside<SettingLine>(dialog).Single(l => l.Text.StartsWith(Give)); return (line.Text, ((TextBlock)line.Content).Text); }
            Assert.Equal(hasKey ? (Give, "Ctrl+K, Go to the rings") : (InMenu, "None"), Line());
            if (hasKey)
            {
                model.Keys.TakeAway(KeyAction.Palette);
                await Settle(dialog);
                Assert.Equal((InMenu, "None"), Line());
            }
            Assert.Null(model.Keys.Choose(KeyAction.Palette, Read("Ctrl+J")));
            await Settle(dialog);
            Assert.Equal((Give, "Ctrl+J, Go to the rings"), Line());
            dialog.Close();
        }
    });

    [Fact]
    public void The_rings_at_the_edge_are_no_part_of_the_window_that_the_key_hides() => OnWindowThread(async () =>
    {
        var model = await AtEdge();
        var window = new MainWindow(model);
        nint front = 0;
        var keeper = new WindowKeeper(window, model) { InFront = () => front };
        keeper.Show();
        await Settle(window);
        await WithEdge(model, async edge =>
        {
            var (its, rings) = (WindowFamily.Handle(window), WindowFamily.Handle(edge));
            Assert.False(WindowFamily.Has(its, rings));
            Assert.DoesNotContain(rings, WindowFamily.Others(its));
            front = its;
            keeper.Toggle();
            Assert.Equal((false, true), (IsOnScreen(window), IsOnScreen(edge)));
            // The person is at the rings, not in the window.
            front = 0;
            keeper.Toggle();
            front = rings;
            keeper.Toggle();
            await Settle(window);
            Assert.Equal((true, true), (IsOnScreen(window), IsOnScreen(edge)));
        });
        window.Close();
    });

    [Fact]
    public void While_quitting_waits_for_accounts_the_key_still_hides_and_shows_the_window() => OnWindowThread(async () =>
    {
        var (backend, model, rows) = await SeveralWorkTests.Make("work");
        (model.QuitOnClose, model.OutOfTaskbar) = (true, true);
        var (starts, goes) = (new TaskCompletionSource(), new TaskCompletionSource());
        var usual = backend.Launching!;
        backend.Launching = a => { starts.SetResult(); goes.Task.Wait(); usual(a); };
        var window = new MainWindow(model);
        nint front = 0;
        var keeper = new WindowKeeper(window, model) { InFront = () => front };
        keeper.Show();
        await Settle(window);
        var work = model.Several.EndAsync(rows(["work"]), restarts: true, _ => true);
        await starts.Task;
        // The X means to quit, and that waits. The window stays, to say so.
        Assert.False(keeper.Close());
        var quit = model.Several.QuitAsync();
        await Settle(window);
        Assert.Equal((false, true), (quit.IsCompleted, IsOnScreen(window)));
        front = WindowFamily.Handle(window);
        keeper.Toggle();
        Assert.Equal((false, false), (quit.IsCompleted, IsOnScreen(window)));
        front = 0;
        keeper.Toggle();
        await Settle(window);
        Assert.Equal((false, true), (quit.IsCompleted, IsOnScreen(window)));
        goes.SetResult();
        await quit;
        await work;
        Assert.Equal(["work"], backend.Closing);
        window.Close();
    });

    [Fact]
    public void Without_the_icon_OmniGraft_can_be_quit_beside_the_switch() => OnWindowThread(async () =>
    {
        var model = new MainModel(new FakeBackend(), () => AppTests.Now);
        await model.LoadAsync();
        var (quits, says) = (0, false);
        List<string> asked = [];
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, Quit = () => quits++ };
        QuestionBox.Show = (_, text, _, _, _) => { asked.Add(text); return says ? MessageBoxResult.OK : MessageBoxResult.Cancel; };
        try
        {
            window.Show();
            window.GoTo(Place.Settings);
            var page = window.SettingsHere;
            page.Choose(page.WindowsAndUpdates);
            await Settle(window);
            Button? Quits() => Inside<Button>(page.WindowsAndUpdates).SingleOrDefault(b => b.IsVisible && (b.Content as string)?.Replace("_", "") == "Quit OmniGraft");
            Assert.Null(Quits());
            page.IconChoice.IsChecked = false;
            await Settle(window);
            Assert.NotNull(Quits());
            Assert.Contains("quit", model.TrayIconNote);
            Quits()!.RaiseEvent(new(ButtonBase.ClickEvent));
            Assert.Equal((1, 0), (asked.Count, quits));
            Assert.StartsWith("Quit OmniGraft?", asked[0]);
            says = true;
            Quits()!.RaiseEvent(new(ButtonBase.ClickEvent));
            Assert.Equal(1, quits);
        }
        finally { window.Close(); }
    });
}
