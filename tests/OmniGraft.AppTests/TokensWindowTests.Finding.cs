using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// The search of Settings, the box to type what to do, and the keys.
public sealed partial class TokensWindowTests
{
    /// By what is on screen, and not by the way the search takes.
    private static async Task<List<(SettingCategory Category, string Name)>> SettingsOnScreen(Window window, SettingsPage page)
    {
        var all = new List<(SettingCategory, string)>();
        foreach (var category in page.Categories.Children.Cast<SettingCategory>())
        {
            page.Choose(category);
            await Idle(window);
            all.AddRange(Inside<SettingLine>(category).Where(l => l.IsVisible).Select(l => (category, l.Text.Replace("_", ""))));
            // One beside the lines couldn't be found.
            Assert.All(Inside<Control>(category).Where(c => c is ButtonBase or ComboBox or TextBox && c is not SettingLine && c.TemplatedParent is null && c.IsVisible), c =>
            {
                DependencyObject? up = c;
                while (up is not (null or SettingLine)) up = VisualTreeHelper.GetParent(up) ?? LogicalTreeHelper.GetParent(up);
                Assert.True(up is SettingLine, $"{category.Title}: {c}");
            });
        }
        return all;
    }

    /// The key goes down and up again, which is when it counts.
    private static async Task Enter(Window window)
    {
        await Type(window, Key.Enter);
        LetGo(window, Key.Enter);
        await Settle(window);
    }

    private static void LetGo(Window window, Key key)
    {
        if (PresentationSource.FromVisual(window) is { } source) (FocusManager.GetFocusedElement(window) as UIElement ?? window).RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyUpEvent });
    }

    private static string InWords(object item, ComboBox list) => list.DisplayMemberPath.Length > 0 ? item.GetType().GetProperty(list.DisplayMemberPath)!.GetValue(item)!.ToString()! : (item as ComboBoxItem)?.Content as string ?? item.ToString()!;

    [Fact]
    public void Every_setting_can_be_found_by_its_name_and_the_search_leads_to_it() => OnWindowThread(async () =>
    {
        var (window, page, model) = await Settings();
        // Folders that are found while the space is measured get lines of their own.
        page.Choose(page.Storage);
        await Until(window, () => model.Storage is { HasReport: true, IsMeasuring: false });
        var shown = await SettingsOnScreen(window, page);
        Assert.True(shown.Count > 60);
        static IEnumerable<string> Told(IEnumerable<(SettingCategory Category, string Name)> all) => all.Select(s => $"{s.Category.Title}: {s.Name}").Order(StringComparer.Ordinal);
        Assert.Equal(Told(shown), Told(SettingFinder.All(page.Categories.Children.Cast<SettingCategory>()).Select(s => (s.Category, s.Name))));
        // Its choices lead to it as well, whether they are written in the page or come from a list.
        var fromLists = 0;
        foreach (var category in page.Categories.Children.Cast<SettingCategory>())
        {
            page.Choose(category);
            await Idle(window);
            foreach (var line in Inside<SettingLine>(category).Where(l => l.IsVisible).ToList())
                foreach (var list in Inside<ComboBox>(line).Where(c => c.IsVisible).ToList())
                    foreach (var choice in list.Items.Cast<object>().Select(i => InWords(i, list)).ToList())
                    {
                        if (list.ItemsSource is not null) fromLists++;
                        Assert.True(page.Find(choice).Any(f => f.Setting.Line == line), $"{line.Text}: {choice}");
                    }
        }
        Assert.True(fromLists > 60);
        // A slow PC can take longer to get there than the frame stays.
        var before = SettingsPage.FrameStays;
        SettingsPage.FrameStays = TimeSpan.FromMinutes(1);
        try
        {
            foreach (var (category, name) in shown)
            {
                var found = page.Find(name).FirstOrDefault(f => f.Setting.Category == category && f.Setting.Name == name).Setting;
                Assert.True(found is not null, $"{category.Title}: {name}");
                page.Go(found);
                await Idle(window);
                Assert.Same(category, page.Category);
                var line = Assert.Single(Inside<SettingLine>(page.Categories), l => l.IsFound);
                Assert.Equal((true, name), (line.IsVisible, line.Text.Replace("_", "")));
                var top = line.TranslatePoint(default, page.Scroller).Y;
                Assert.InRange(top, -0.5, page.Scroller.ViewportHeight - Math.Min(line.ActualHeight, page.Scroller.ViewportHeight) + 0.5);
            }
        }
        finally { SettingsPage.FrameStays = before; }
        window.Close();
    }, minutes: 4);

    [Theory]
    [InlineData("dark", "Theme")]
    [InlineData("DÁRK", "Theme")]
    [InlineData("sounds", "Mute every sound of OmniGraft")]
    [InlineData("autostart", "Start with Windows")]
    [InlineData("tray", "Icon by the clock shows")]
    [InlineData("powershell", "Terminal")]
    [InlineData("hotkey", "Shortcut key for usage")]
    [InlineData("notif sound", "Sound of notifications")]
    [InlineData("quit", "When I close the window")]
    [InlineData("metered", "Download updates by itself")]
    [InlineData("chatgpt", "ChatGPT")]
    [InlineData("german", "Language I speak")]
    [InlineData("letter bar", "Draw it as")]
    [InlineData("least left", "Limit of the icon")]
    public void A_setting_is_found_by_other_words_too(string typed, string expected) => OnWindowThread(async () =>
    {
        var (window, page, _) = await Settings();
        Assert.Contains(expected, page.Find(typed).Select(f => f.Setting.Name));
        window.Close();
    });

    [Fact]
    public void A_match_that_the_name_does_not_explain_says_why() => OnWindowThread(async () =>
    {
        var (window, page, _) = await Settings();
        Assert.Equal("", page.Find("theme")[0].Why);
        Assert.Contains("With the choice “Cards”", page.Find("cards").Select(f => f.Why));
        Assert.Contains("Not on a metered connection.", page.Find("metered").Select(f => f.Why));
        Assert.Equal("With the choice “German”", page.Find("german")[0].Why);
        Assert.Contains("With the choice “Quit OmniGraft”", page.Find("quit").Select(f => f.Why));
        Assert.Equal("Has to do with “minimize”", page.Find("minimize").First(f => f.Setting.Name == "When I close the window").Why);
        // Whatever finds it can be seen in the line, or is told.
        foreach (var setting in SettingFinder.All(page.Categories.Children.Cast<SettingCategory>()))
            foreach (var word in TypedWords.Of(setting.Line.Words + " " + setting.Line.Note))
                foreach (var found in page.Find(word).Where(f => TypedWords.With(word, [f.Setting.Name, f.Setting.Place]) is null))
                    Assert.True(TypedWords.With(word, [found.Why]) is not null, $"{word}: {found.Setting.Name}: {found.Why}");
        // Not on the page now, as there is only one icon.
        Assert.DoesNotContain("Accounts with an icon", page.Find("accounts with an icon").Select(f => f.Setting.Name));
        // The palette also looks through a page that was never on screen.
        var unseen = new SettingsPage(await Demo());
        await Idle(window);
        foreach (var (typed, name) in new[] { ("least left", "Limit of the icon"), ("german", "Language I speak"), ("powershell", "Terminal") })
            Assert.Contains(name, unseen.Find(typed).Select(f => f.Setting.Name));
        Assert.Empty(page.Find(" _ "));
        window.Close();
    });

    [Theory]
    [InlineData(1000, 1)]
    [InlineData(376, 1)]
    [InlineData(1000, 2.25)]
    public void The_search_takes_the_place_of_the_settings_and_leaves_with_Escape(double width, double scale) => OnWindowThread(() => WithText(scale, async () =>
    {
        var (window, page, _) = await Settings(width);
        var told = new List<string>();
        void Hear(string text) => told.Add(text);
        MainWindow.Told += Hear;
        try
        {
            page.Choose(page.Limits);
            page.SearchBox.Focus();
            page.SearchBox.Text = "sound";
            await Idle(window);
            Assert.Equal((true, false, null), (page.Results.IsVisible, page.Scroller.IsVisible, page.CategoryList.SelectedItem));
            var lines = page.Results.Items.Cast<FoundLine>().ToList();
            Assert.Equal(($"{lines.Count} settings", true), (page.FoundText.Text, lines.Count > 2));
            Assert.Equal($"{lines.Count} settings. {lines[0].Spoken}", told[^1]);
            Assert.All(lines, l => Assert.Contains(" › ", l.Place));
            foreach (var part in new FrameworkElement[] { page.SearchBox, page.Results })
                Assert.InRange(part.TransformToAncestor(page).TransformBounds(new(part.RenderSize)).Right, 1, page.ActualWidth + 0.5);
            await Type(window, Key.Down);
            Assert.Equal((1, lines[1].Spoken), (page.Results.SelectedIndex, told[^1]));
            Assert.Same(page.SearchBox, HeldIn(window));
            await Type(window, Key.Escape);
            Assert.Equal(("", true, false), (page.SearchBox.Text, page.Scroller.IsVisible, page.Found.IsVisible));
            Assert.Same(page.Limits, page.Category);
            Assert.True(window.IsVisible);
            // Also from the results themselves, and the next word can be typed at once.
            page.SearchBox.Text = "sound";
            await Idle(window);
            ((ListBoxItem)page.Results.ItemContainerGenerator.ContainerFromIndex(1)).Focus();
            await Type(window, Key.Escape);
            Assert.Equal(("", true), (page.SearchBox.Text, page.Scroller.IsVisible));
            Assert.Same(page.SearchBox, HeldIn(window));
            // Whoever comes back to the page goes on in the search.
            page.SearchBox.Text = "sound";
            await Idle(window);
            ((ListBoxItem)page.Results.ItemContainerGenerator.ContainerFromIndex(1)).Focus();
            Assert.NotSame(page.SearchBox, HeldIn(window));
            page.TakeKeyboard();
            Assert.Same(page.SearchBox, HeldIn(window));
            page.SearchBox.Clear();

            page.SearchBox.Text = "printer";
            await Idle(window);
            Assert.Equal(("No setting fits “printer”.", true), (page.FoundText.Text, page.FoundHelp.IsVisible));
            Assert.Equal($"{page.FoundText.Text} {page.FoundHelp.Text}", told[^1]);
            // A category is a way out as well.
            page.Choose(page.Limits);
            await Idle(window);
            Assert.Equal(("", true), (page.SearchBox.Text, page.Limits.IsVisible));
        }
        finally { MainWindow.Told -= Hear; }
        window.Close();
    }));

    [Fact]
    public void Enter_goes_to_the_setting_and_a_frame_that_moves_nothing_shows_it_for_a_moment() => OnWindowThread(async () =>
    {
        var before = SettingsPage.FrameStays;
        SettingsPage.FrameStays = TimeSpan.FromMilliseconds(600);
        try
        {
            var (window, page, _) = await Settings();
            page.SearchBox.Focus();
            page.SearchBox.Text = "autostart";
            await Idle(window);
            await Enter(window);
            Assert.Same(page.WindowsAndUpdates, page.Category);
            var line = Assert.Single(Inside<SettingLine>(page), l => l.IsFound);
            Assert.True(line.IsKeyboardFocusWithin || IsIn(line, HeldIn(window)));
            Assert.Equal("", page.SearchBox.Text);
            var (size, end) = (line.RenderSize, page.Scroller.ExtentHeight);
            await Until(window, () => !line.IsFound);
            Assert.Equal((size, end), (line.RenderSize, page.Scroller.ExtentHeight));
            window.Close();
        }
        finally { SettingsPage.FrameStays = before; }
    });

    private static List<FoundLine> Fits(MainWindow window, MainModel model, string text) => [.. new PaletteLines(window, model).For(text).Lines];

    [Fact]
    public void The_palette_has_every_page_setting_and_action_under_the_name_of_its_button() => OnWindowThread(async () =>
    {
        var (quits, agrees) = (0, false);
        var asked = new List<string>();
        var model = await Demo();
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, Quit = () => quits++, Confirm = question => { asked.Add(question); return agrees; } };
        window.Show();
        await Settle(window);
        Assert.Equal(["Accounts", "Usage and cost", "Conversations", "Agents", "Subscriptions", "Tools and skills", "Projects", "Settings"], Fits(window, model, "").Take(8).Select(l => l.Name));
        Assert.Equal("Ctrl+2", Fits(window, model, "usage and")[0].Keys);
        foreach (var row in model.Rows)
        {
            var fits = Fits(window, model, row.FullName);
            Assert.Contains(row.CanOpen ? row.ActionSpoken : "Details", fits.Select(l => l.Name));
            foreach (var action in ActionGroup.Of(window.Accounts.Actions, row).SelectMany(g => g.Lines))
                Assert.Contains(Fits(window, model, $"{action.Text} {row.FullName}"), l => l.Name == action.Text && l.Place == row.FullName);
        }
        foreach (var name in new[] { "Refresh usage", "Add account", "Check for updates", "What’s new", "Mini window", "Past notifications", "Keyboard shortcuts" }) Assert.Equal(name, Fits(window, model, name)[0].Name);
        // The setting, with the page changed only when it is chosen.
        Assert.IsType<AccountsPage>(window.Page);
        Fits(window, model, "theme").First(l => l.Name == "Theme").Go();
        await Settle(window);
        Assert.Same(((SettingsPage)window.Page).Look, ((SettingsPage)window.Page).Category);
        Assert.Contains(Inside<SettingLine>(window.Page), l => l.IsFound && l.Text == "_Theme");
        // With an account left out of the list, it is shown again.
        var last = model.Rows.Last();
        model.Search = model.Rows.First().Name + "zzz";
        Fits(window, model, $"details {last.FullName}").First(l => l.Name == "Details" && l.Place == last.FullName).Go();
        await Settle(window);
        Assert.Equal((last, "", true), (window.Accounts.Chosen, model.Search, window.Accounts.IsVisible));
        Assert.Equal(0, quits);
        // One of the accounts comes first, and nothing ends without a question.
        foreach (var typed in new[] { "q", "quit" })
        {
            var fits = Fits(window, model, typed);
            Assert.Equal("Quit…", fits[0].Name);
            Assert.True(fits.FindIndex(l => l.Name == "Quit OmniGraft…") > fits.FindLastIndex(l => l.Name == "Quit…"));
        }
        Fits(window, model, "quit omnigraft")[0].Go();
        Assert.Equal((0, 1), (quits, asked.Count));
        agrees = true;
        Fits(window, model, "quit omnigraft")[0].Go();
        Assert.Equal((1, 2), (quits, asked.Count));
        Assert.StartsWith("Quit OmniGraft?", asked[0]);
        // As the line itself has it.
        foreach (var typed in new[] { "settings theme", "Settings › Look › Theme and colours", "theme setting" }) Assert.Contains(Fits(window, model, typed), l => l.Name == "Theme");
        Assert.Equal(("Settings", "Page"), (Fits(window, model, "settings")[0].Name, Fits(window, model, "settings")[0].Place));
        var tagged = model.Rows.First(r => r.Tags.Count > 0);
        Assert.All(Fits(window, model, tagged.Tags[0]).Where(l => l.Place == tagged.FullName), l => Assert.Equal("#" + tagged.Tags[0], l.Why));
        Assert.Equal("Has to do with “reload”", Fits(window, model, "reload")[0].Why);
        window.Close();
    });

    [Fact]
    public void What_fits_nothing_can_be_searched_in_the_conversations_unless_they_are_off() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var (lines, count) = new PaletteLines(window, model).For("printer");
        Assert.Equal(0, count);
        Assert.Equal("Search conversations for “printer”", Assert.Single(lines).Name);
        lines[0].Go();
        await Settle(window);
        Assert.Equal("printer", Assert.IsType<ChatsPage>(window.Page).SearchBox.Text);
        model.ShowConversations = false;
        await Settle(window);
        Assert.Empty(new PaletteLines(window, model).For("printer").Lines);
        window.Close();
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2.25)]
    public void Ctrl_and_K_open_the_palette_and_Enter_does_what_is_chosen_in_it(double scale) => OnWindowThread(() => WithText(scale, async () =>
    {
        var (model, window) = await OpenFrame();
        async Task During(Func<PaletteWindow, Task> work)
        {
            var done = window.Dispatcher.InvokeAsync(async () =>
            {
                var palette = Assert.IsType<PaletteWindow>(Assert.Single(window.OwnedWindows.Cast<Window>()));
                try { await work(palette); } finally { if (palette.IsVisible) palette.Close(); }
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle).Task.Unwrap();
            await Type(window, Key.K, ctrl: true);
            await done;
            Assert.Empty(window.OwnedWindows);
        }
        await During(async palette =>
        {
            Assert.Same(palette.Box, HeldIn(palette));
            var area = System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea;
            Assert.InRange(At(palette).Bottom - At(palette).Top, 1, area.Height);
            palette.Box.Text = "printer";
            await Settle(palette);
            Assert.True(palette.Note.IsVisible);
            await Type(palette, Key.Escape);
        });
        Assert.IsType<AccountsPage>(window.Page);
        await During(async palette =>
        {
            await Type(palette, Key.Down);
            await Enter(palette);
        });
        Assert.IsType<TokensPage>(window.Page);
        // The same keys close it.
        await During(palette => Type(palette, Key.K, ctrl: true));
        // The box for the shortcut key says itself why this one can't be it.
        model.UsageKey.Choosing = () => { };
        await Type(window, Key.K, ctrl: true);
        Assert.Empty(window.OwnedWindows);
        window.Close();
    }));

    [Fact]
    public void Every_key_of_the_pages_is_in_the_list_of_keys_and_none_is_taken_twice() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var listed = KeyList.Of(model).SelectMany(g => g.Lines).SelectMany(l => l.Keys.Split(", ")).ToList();
        foreach (var place in Enum.GetValues<Place>())
        {
            var keys = window.Go(place).InputBindings.OfType<KeyBinding>().Select(k => (k.Modifiers == ModifierKeys.Control ? "Ctrl+" : "") + k.Key).ToList();
            Assert.All(keys, k => Assert.Contains(k, listed));
            // Any other key can be changed, but for Ctrl+A, which takes all in every list and box. So it is a KeyAction and never one of the page or of WPF's own commands.
            Assert.All(keys, k => Assert.Contains(k, new[] { "Escape", "Ctrl+A" }));
            Assert.All(window.Page.CommandBindings.Cast<CommandBinding>().Select(b => (RoutedCommand)b.Command), c => Assert.All(c.InputGestures.OfType<KeyGesture>(), g => Assert.Contains(g.Key, new[] { Key.Escape, Key.A })));
        }
        Assert.Contains("Ctrl+K", listed);
        Assert.Equal(("Alt+Up, Alt+Down", 10), (KeyList.Of(model)[1].Lines[^1].Keys, KeyList.Of(model)[1].Lines.Count));
        Assert.Equal("Ctrl+8", KeyList.Of(model)[1].Lines[7].Keys);
        Assert.All(Enum.GetValues<KeyAction>(), a => Assert.Contains(model.Keys.Text(a), listed));
        Assert.Equal(Enum.GetValues<KeyAction>().Length, Enum.GetValues<KeyAction>().Select(model.Keys.Text).Distinct().Count());
        model.ShowConversations = false;
        Assert.Equal(window.PlacesNow.Select(p => p.Keys), KeyList.Of(model)[1].Lines.SkipLast(2).Select(l => l.Keys));
        Assert.Equal("Ctrl+6", window.PlacesNow[^1].Keys);
        // What can't be used now isn't there.
        Assert.Equal(["Everywhere in the window", "Pages of the menu"], KeyList.Of(new MainModel(new DemoBackend()) { ShowConversations = false }).Select(g => g.Name));
        Assert.Equal(["Everywhere in the window", "Pages of the menu", "Accounts"], KeyList.Of(model).Select(g => g.Name));
        Assert.Contains("Alt+Up, Alt+Down", KeyList.Of(model)[2].Lines.Select(l => l.Keys));
        model.Sort = SortBy.LeastLeft;
        Assert.DoesNotContain("Alt+Up, Alt+Down", KeyList.Of(model)[2].Lines.Select(l => l.Keys));
        model.Settings.UsageKey = "Ctrl+Alt+U";
        model.UsageKey.Start(_ => "Another program has it.");
        Assert.Equal(3, KeyList.Of(model).Count);
        model.UsageKey.Start(_ => null);
        Assert.Equal("Ctrl+Alt+U", KeyList.Of(model)[3].Lines[0].Keys);
        var dialog = new KeysDialog(model);
        dialog.Show();
        await Settle(dialog);
        Assert.Equal(KeyList.Of(model).Sum(g => g.Lines.Count), Inside<SettingLine>(dialog).Count());
        dialog.Close();
        window.Close();
    });

    /// A keyboard that types Russian or Arabic, or a program that types Japanese, only changes the text and not which key it is.
    [Fact]
    public void A_key_counts_by_its_place_also_when_something_else_took_its_letter() => OnWindowThread(async () =>
    {
        var (_, window) = await OpenFrame();
        KeyEventArgs Press(string? marked)
        {
            var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.K);
            if (marked is not null) typeof(KeyEventArgs).GetMethod(marked, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(e, null);
            return e;
        }
        Assert.NotEqual(Key.K, Press("MarkImeProcessed").Key);
        foreach (var marked in new[] { null, "MarkImeProcessed", "MarkDeadCharProcessed", "MarkSystem" }) Assert.Equal(Key.K, KeyList.Of(Press(marked)));

        // The windows themselves go by it.
        void Send(Window to, Key key)
        {
            var keys = new byte[256];
            keys[0x11] = keys[0xA2] = 0x80;
            SetKeyboardState(keys);
            try
            {
                var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(to)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                typeof(KeyEventArgs).GetMethod("MarkImeProcessed", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(e, null);
                to.RaiseEvent(e);
            }
            finally { SetKeyboardState(new byte[256]); }
        }
        Send(window, Key.D2);
        Assert.IsType<TokensPage>(window.Page);
        var (opened, closed) = (false, false);
        _ = window.Dispatcher.InvokeAsync(() =>
        {
            if (window.OwnedWindows.Cast<Window>().SingleOrDefault() is not PaletteWindow palette) return;
            opened = true;
            Send(palette, Key.K);
            closed = !palette.IsVisible;
            if (!closed) palette.Close();
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Send(window, Key.K);
        Assert.Equal((true, true), (opened, closed));
        window.Close();
    });

    [Fact]
    public void Holding_Enter_does_nothing_until_it_is_let_go() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var palette = window.MakePalette();
        palette.Owner = window;
        palette.Show();
        await Settle(palette);
        void Hold(bool repeats)
        {
            var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(palette)!, 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            if (repeats) typeof(KeyEventArgs).GetMethod("SetRepeat", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(e, [true]);
            palette.Box.RaiseEvent(e);
            Assert.True(e.Handled);
        }
        // Held since before it opened.
        Hold(repeats: true);
        LetGo(palette, Key.Enter);
        Assert.True(palette.IsVisible);
        Hold(repeats: false);
        Hold(repeats: true);
        Assert.Equal((true, null), (palette.IsVisible, palette.Chosen));
        LetGo(palette, Key.Enter);
        Assert.Equal((false, "Accounts"), (palette.IsVisible, palette.Chosen?.Name));
        window.Close();
    });

    [Fact]
    public void An_account_that_is_gone_or_renamed_meanwhile_is_left_alone_and_the_palette_says_so() => OnWindowThread(async () =>
    {
        var backend = new DemoBackend();
        var (model, window) = await OpenFrame(backend);
        var told = new List<string>();
        void Hear(string text) => told.Add(text);
        MainWindow.Told += Hear;
        try
        {
            async Task<PaletteWindow> Choose(string text)
            {
                var palette = window.MakePalette();
                palette.Owner = window;
                palette.Show();
                await Settle(palette);
                palette.Box.Text = text;
                await Settle(palette);
                return palette;
            }
            var research = backend.Accounts().First(a => a.Name == "research");
            var name = model.Rows.First(r => r.Name == "research").FullName;
            var palette = await Choose($"details {name}");
            Assert.Equal(name, ((FoundLine)palette.List.SelectedItem).Place);
            // Another program does it, and the list here doesn't know yet.
            var renamed = backend.Rename(research, "harbour");
            await Enter(palette);
            await Until(palette, () => palette.Note.IsVisible);
            Assert.Equal($"{name} has another name now, so nothing was done.", palette.Note.Text);
            Assert.StartsWith(palette.Note.Text, told[^1]);
            Assert.Equal((true, null, null), (palette.IsVisible, palette.Chosen, window.Accounts.Chosen));
            Assert.Contains(model.Rows, r => r.Name == "harbour");
            palette.Box.Text = "details harbour";
            await Settle(palette);
            Assert.False(palette.Note.IsVisible);
            backend.Remove(renamed, false);
            await Enter(palette);
            await Until(palette, () => palette.Note.IsVisible);
            Assert.EndsWith("is no longer in the list, so nothing was done.", palette.Note.Text);
            Assert.Null(palette.Chosen);
            // It can still be there, but closed elsewhere while the palette is open.
            var open = model.Rows.First(r => r.CanClose && r.IsExtra);
            palette.Box.Text = $"close {open.FullName}";
            await Settle(palette);
            Assert.Equal(("Close…", open.FullName), (((FoundLine)palette.List.SelectedItem).Name, ((FoundLine)palette.List.SelectedItem).Place));
            backend.Close(open.Account);
            await model.PollAsync();
            Assert.False(open.CanClose);
            await Enter(palette);
            await Until(palette, () => palette.Note.IsVisible);
            Assert.Equal($"{open.FullName} has changed, and this can’t be done with it now.", palette.Note.Text);
            Assert.Null(palette.Chosen);
            // One that is there is done.
            var there = model.Rows.First();
            palette.Box.Text = $"details {there.FullName}";
            await Settle(palette);
            await Enter(palette);
            await Until(palette, () => !palette.IsVisible);
            Assert.Equal(("Details", there.FullName), (palette.Chosen!.Name, palette.Chosen.Place));
        }
        finally { MainWindow.Told -= Hear; }
        window.Close();
    });

    [Fact]
    public void A_screen_reader_hears_the_chosen_line_and_how_many_fit() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(new DemoBackend { HasMany = true });
        var told = new List<string>();
        void Hear(string text) => told.Add(text);
        MainWindow.Told += Hear;
        try
        {
            var palette = window.MakePalette();
            palette.Owner = window;
            palette.Show();
            await Until(palette, () => told.Count > 0);
            Assert.Equal("Accounts, Page, Ctrl+1", Assert.Single(told));
            // Pasted as the first thing, before Settings was ever open.
            palette.Box.Text = "german";
            Assert.Contains(palette.List.Items.Cast<FoundLine>(), l => l.Name == "Language I speak");
            palette.Box.Text = "autostart powershell";
            await Settle(palette);
            Assert.StartsWith("Nothing fits", told[^1]);
            // The line that searches the conversations is there too, but fits everything.
            palette.Box.Text = "metered";
            await Settle(palette);
            Assert.Equal(2, palette.List.Items.Count);
            Assert.StartsWith("1 fits. Download updates by itself,", told[^1]);
            palette.Box.Text = "account";
            await Settle(palette);
            var count = new PaletteLines(window, model).For("account").Count;
            Assert.True(count > PaletteLines.Most);
            Assert.StartsWith($"{count} fit. The first 50 are listed. ", told[^1]);
            palette.Box.Clear();
            await Settle(palette);
            Assert.Equal("Accounts, Page, Ctrl+1", told[^1]);
            palette.Close();
        }
        finally { MainWindow.Told -= Hear; }
        window.Close();
    });
}
