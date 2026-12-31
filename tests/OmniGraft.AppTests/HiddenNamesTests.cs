using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;
using Forms = System.Windows.Forms;

namespace OmniGraft.AppTests;

/// Whose setting counts is one for the whole app, so nothing else may run beside these.
[CollectionDefinition("Hidden names", DisableParallelization = true)]
public sealed class HiddenNamesAlone;

[Collection("Hidden names")]
public sealed partial class HiddenNamesTests : IDisposable
{
    public HiddenNamesTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private readonly Func<Window?, string, bool> usual = HiddenNames.Confirm;
    private readonly Func<Window?, string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult> usualBox = QuestionBox.Show;
    public void Dispose() { HiddenNames.Follow(null); (HiddenNames.Confirm, QuestionBox.Show, secrets) = (usual, usualBox, [Name, .. Others]); }

    private static Account Made(Provider app, string name, int day = 1) => new() { Provider = app, Name = name, DataDir = $@"X:\{app}\{name}", HomeDir = $@"X:\h\{app}\{name}", Created = new(2026, 1, day, 0, 0, 0, default) };

    /// A model with these accounts, whose names are hidden.
    private static MainModel Hiding(params Account[] accounts)
    {
        var model = new MainModel(new FakeBackend());
        HiddenNames.Follow(model);
        HiddenNames.Learn(model, accounts);
        model.HideNames = true;
        return model;
    }

    [Fact]
    public void An_account_keeps_its_number_whatever_happens_to_the_list()
    {
        var (old, young, other) = (Made(Provider.Claude, "zebra", 1), Made(Provider.Claude, "apple", 2), Made(Provider.ChatGpt, "zebra", 3));
        var model = Hiding(young, other, old);
        Assert.Equal(["Claude 1", "Claude 2", "ChatGPT 1", "Default"], new[] { old, young, other, Account.Default(Provider.Claude) }.Select(HiddenNames.Name));
        Assert.Equal(("Claude account 2", "2", "Claude 2"), (HiddenNames.FullName(young), HiddenNames.Letter(young with { Initials = "AN" }), HiddenNames.WithApp(young, ": ")));
        // Renamed, with the old name still in a message, and one that was added before all others in its folder.
        Assert.Equal("Claude 2", HiddenNames.Name(young with { Name = "pear" }));
        Assert.Equal("“Claude 2” and “Claude 2”", HiddenNames.Said("“apple” and “pear”", ""));
        Assert.Equal("Claude 3", HiddenNames.Name(Made(Provider.Claude, "first", 1)));
        model.HideNames = false;
        Assert.Equal(("apple", "AN", "“apple”"), (HiddenNames.Name(young), HiddenNames.Letter(young with { Initials = "AN" }), HiddenNames.Said("“apple”", "")));
        model.HideNames = true;
        Assert.Equal("Claude 2", HiddenNames.Name(young));
    }

    private static void HideSeven() => Hiding(Made(Provider.Claude, "zebra", 1), Made(Provider.Claude, "zebra-billing", 2), Made(Provider.Claude, "a", 3), Made(Provider.Claude, "both", 4), Made(Provider.ChatGpt, "both", 5),
        Made(Provider.Claude, "ChatGPT", 6), Made(Provider.Claude, "2", 7));

    [Theory]
    [InlineData("“zebra” is open.", "“Claude 1” is open.")]
    [InlineData("There is already a Claude account called 'zebra'.", "There is already a Claude account called 'Claude 1'.")]
    [InlineData("Claude account zebra couldn’t be opened.", "Claude account 1 couldn’t be opened.")]
    [InlineData(@"C:\claude\zebra\x.json can't be read.", @"C:\claude\Claude 1\x.json can't be read.")]
    // One sign is only a name where nothing else can stand.
    [InlineData(@"“a” in C:\a\b, a file", @"“Claude 3” in C:\Claude 3\b, a file")]
    [InlineData("“both”", "“hidden name”")]
    // An account that is called like an app would take that word everywhere, so only between quotes.
    [InlineData(@"C:\claude\x and “ChatGPT” of ChatGPT", @"C:\claude\x and “Claude 5” of ChatGPT")]
    [InlineData("Signed in as zoe.b@mail.example.com.", "Signed in as hidden email.")]
    [InlineData("On 1/2 at 2", "On 1/2 at 2")]
    // The title of a conversation, and one that has a folder in it.
    [InlineData("“Plan for zebra”: it is open.", "“Plan for Claude 1”: it is open.")]
    [InlineData(@"“C:\zebras” is gone.", @"“C:\hidden name” is gone.")]
    // Nobody knows what else such a message says.
    [InlineData("The zebra is not there", "instead")]
    [InlineData(@"C:\zebras\x can't be read.", "instead")]
    public void A_name_is_taken_out_of_a_message_or_another_one_is_shown(string text, string wanted)
    {
        HideSeven();
        Assert.Equal(wanted, HiddenNames.Said(text, "instead"));
    }

    [Theory]
    [InlineData(@"C:\Users\you\Zebra\src", @"C:\Users\you\Claude 1\src")]
    [InlineData(@"C:\claude\zebra-2", @"C:\claude\Claude 1-2")]
    [InlineData("/home/you/zebra/src", "/home/you/Claude 1/src")]
    [InlineData(@"C:\work\client-zebra", @"C:\work\client-Claude 1")]
    [InlineData(@"C:\work\zebra_site\src", @"C:\work\Claude 1_site\src")]
    [InlineData(@"C:\zebra-billing\x", @"C:\Claude 2\x")]
    // It can’t be told from the rest there.
    [InlineData(@"C:\zebras\x", @"C:\hidden name\x")]
    [InlineData(@"C:\a\bay", @"C:\Claude 3\bay")]
    // The letter of a disk is no name, and a folder of its own name is one.
    [InlineData(@"A:\x", @"A:\x")]
    // Both apps have one. The path says which, or nobody does.
    [InlineData(@"D:\claude\both\x", @"D:\claude\Claude 4\x")]
    [InlineData(@"D:\chatgpt\both\x", @"D:\chatgpt\ChatGPT 1\x")]
    [InlineData(@"D:\x\both", @"D:\x\hidden name")]
    public void And_out_of_a_folder(string path, string wanted)
    {
        HideSeven();
        Assert.Equal(wanted, HiddenNames.Folder(path));
    }

    [Theory]
    [InlineData(@"X:\home\profiles\claude\oldwhale")]
    [InlineData(@"X:\home\profiles\claude\oldwhale-1a2b3c")]
    public void The_name_an_account_had_before_is_known_from_its_folder(string folder)
    {
        Hiding(Made(Provider.Claude, "zebra") with { DataDir = folder + @"\data", HomeDir = folder + @"\home" });
        Assert.Equal((@"X:\home\profiles\claude\Claude 1\home", "Plan for Claude 1", @"C:\work\Claude 1"), (HiddenNames.Folder(folder + @"\home"), HiddenNames.Own("Plan for oldwhale"), HiddenNames.Folder(@"C:\work\oldwhale")));
    }

    [Theory]
    [InlineData("Plan for zebra: the budget", "Plan for Claude 1: the budget")]
    [InlineData("Claude zebra", "Claude 1")]
    [InlineData("A zebrafish, a c", "A zebrafish, a c")]
    [InlineData("ChatGPT both", "ChatGPT 1")]
    [InlineData("client-zebra and zebra_2", "client-Claude 1 and Claude 1_2")]
    [InlineData("Ask b", "Ask Claude 3")]
    public void And_out_of_what_a_person_wrote(string text, string wanted)
    {
        Hiding(Made(Provider.Claude, "zebra", 1), Made(Provider.Claude, "a", 2), Made(Provider.Claude, "b", 3), Made(Provider.Claude, "both", 4), Made(Provider.ChatGpt, "both", 5));
        Assert.Equal(wanted, HiddenNames.Own(text));
        Assert.True(HiddenNames.Has("a zebra"));
        Assert.False(HiddenNames.Has("nothing"));
    }

    [Fact]
    public void Every_app_before_a_name_says_whose_it_is()
    {
        var apps = Enum.GetValues<Provider>();
        // All have one of that name, so only the app tells them apart.
        Hiding([.. apps.Select((p, i) => Made(p, "zebra", i + 1))]);
        Assert.All(apps, p => Assert.Equal($"Pay {Providers.Label(p)} 1", HiddenNames.Own($"Pay {Providers.Label(p)} zebra")));
    }

    [Fact]
    public void A_notification_that_was_held_back_is_told_without_the_name()
    {
        Hiding(Made(Provider.Claude, "zebra"), Made(Provider.Claude, "b", 2));
        Assert.Equal("Claude 1: 5-hour limit, 6% left.\nClaude 2: Weekly limit.", HiddenNames.Notice("zebra: 5-hour limit, 6% left.\nb: Weekly limit."));
    }

    [Fact]
    public async Task What_is_saved_or_handed_on_has_the_real_name()
    {
        var backend = Planted();
        var model = new MainModel(backend, () => AppTests.Now);
        HiddenNames.Follow(model);
        model.HideNames = true;
        await model.LoadAsync();
        var row = model.Rows.Single(r => r.RealName == Name);
        Assert.Equal(("ChatGPT 1", Name), (row.Name, row.Account.Name));
        // Its tags are out of sight, and the search doesn't give them away.
        Assert.Empty(row.Tags);
        Assert.False(row.Matches("stripes"));
        Assert.DoesNotContain(model.ShownChoices, c => $"{c}".Contains("stripes"));
        Assert.Contains("stripes", model.TagNames);
        // An icon by the clock has the number in place of a letter of the name.
        Assert.Equal(["1"], MainModel.MarksOf([row]));
        Assert.Equal("1", HiddenNames.ForPicture(row.Account).Name);
    }

    private const string Name = "zebra";
    /// A place that was added, called like the account of the other app. Only its folder still has the name it had before.
    private static Account Home(string name) => new() { Provider = Provider.Claude, Name = name, DataDir = @"X:\old\profiles\claude\oldwhale-1a2b3c", HomeDir = @"X:\old\profiles\claude\oldwhale-1a2b3c\home", IsPlace = true };
    private static FakeBackend Planted(string name = Name)
    {
        var home = Home(name);
        Chat Talk(Account whose, string id, string title, string folder) => new(whose, id, $@"X:\{name}\{id}.jsonl", title, folder, AppTests.Now.AddHours(-2)) { Branch = $"feature/{name}" };
        var chats = new List<Chat> { Talk(Account.Default(Provider.Claude), "a", $"Plan for {name}", $@"C:\work\{name}"), Talk(home, "b", "Another", $@"C:\work\client-{name}\src"), Talk(home, "c", $"The client-{name} site", $@"C:\other\client-{name}"), Talk(home, "d", "Fourth", @"C:\work\oldwhale") };
        chats[0] = chats[0] with { ListedBy = home };
        var backend = new FakeBackend
        {
            Measuring = (all, _, _) => Measured([.. all.Append(home).DistinctBy(a => (a.Provider, a.Name))]),
            ChatGpts = { [name] = null }, Tags = { [name] = ("stripes", name) }, Email = $"{name}@example.com", EveryoneSignedIn = true,
            Conversations = { ["default"] = new(chats) },
            Sessions = _ => [new(home, "s", AgentState.Waiting, AppTests.Now) { Folder = $@"C:\work\{name}", Chat = chats[0], WaitingFor = $"{name}_plan", Steps = [$"Reads client-{name}"] }, new(home, "t", AgentState.Working, AppTests.Now) { Folder = $@"C:\work\{name}-site" }],
            Tokens = { ["default"] = [new(AppTests.Now.AddHours(-1), "claude-opus-4-1", $@"C:\work\client-{name}", "s", 1000, 0, 0, 0, 100)], [name] = [new(AppTests.Now.AddHours(-1), "gpt-5", $@"C:\work\{name}", "s", 1000, 0, 0, 0, 100)] },
            Subscriptions = [new(Guid.NewGuid(), $"Plan of {name}", new(20, "USD"), Every.Month, new(2026, 12, 30)) { Note = "stripes", Account = new($@"X:\{name}", default) }],
        };
        // The same word is a tag as well.
        backend.ChangeChatNotes([chats[0]], n => n with { Tags = [name] });
        return backend;
    }

    private static readonly LeftSpace Drift = new(@"X:\old\profiles\claude\driftwood-1a2b3c", Provider.Claude, "driftwood-1a2b3c", Takes(5), true), Client = new(@"X:\old\profiles\claude\old-client", Provider.Claude, "old-client", Takes(3), false);
    private static SpaceUse Takes(int caches) => new(new Dictionary<SpaceKind, long> { [SpaceKind.Caches] = caches << 20 }, new Dictionary<CacheKind, long> { [CacheKind.Pages] = caches << 20 }, 1, 0, AppTests.Now);
    private static SpaceReport Measured(IReadOnlyList<Account> all) => new([.. all.Select(a => new AccountSpace(a, Takes(7), []))], SpaceUse.None, [Drift, Client], true, TimeSpan.FromSeconds(3), 9);

    /// All that can be read in a part, by eye, by mouse or by a screen reader, whether it is on screen now or not.
    private static IEnumerable<string> Words(DependencyObject whole)
    {
        foreach (var part in Inside<DependencyObject>(whole).Prepend(whole))
        {
            yield return AutomationProperties.GetName(part) ?? "";
            yield return AutomationProperties.GetHelpText(part) ?? "";
            if (part is Window window) yield return window.Title;
            if (part is TextBlock text) yield return new TextRange(text.ContentStart, text.ContentEnd).Text + text.Text;
            if (part is TextBox box) yield return box.Text;
            if (part is ContentControl { Content: string content }) yield return content;
            if (part is FrameworkElement { ToolTip: { } tip }) yield return tip is ToolTip { Content: var its } ? $"{its}" : $"{tip}";
            if (part is ItemsControl list)
                foreach (var item in list.Items) yield return list.DisplayMemberPath is { Length: > 0 } path ? $"{item?.GetType().GetProperty(path)?.GetValue(item)}" : $"{item}";
        }
    }

    private static readonly string[] Others = ["oldwhale", "stripes", "keepsake", "driftwood", "old-client"];
    private static string[] secrets = [Name, .. Others];
    /// As a word, or a name of one letter would be everywhere.
    private static List<string> Leaks(IEnumerable<string> words) => words.Where(w => secrets.Any(s => System.Text.RegularExpressions.Regex.IsMatch(w, @$"(?<![\p{{L}}\p{{N}}]){System.Text.RegularExpressions.Regex.Escape(s)}(?![\p{{L}}\p{{N}}])", System.Text.RegularExpressions.RegexOptions.IgnoreCase))).Distinct().ToList();
    private static void AssertHidden(DependencyObject whole, string where) => Assert.Equal("", string.Concat(Leaks(Words(whole)).Select(l => $"{where}: {l} | ")));

    private static async Task Until(Window window, Func<bool> done, string what = "It")
    {
        for (var i = 0; !done(); i++) { if (i == 200) Assert.Equal("", $"{what} never came"); await Task.Delay(50); }
        await Settle(window);
    }

    private static T Placed<T>(T window) where T : Window
    {
        (window.Left, window.Top, window.WindowStartupLocation, window.ShowActivated) = (-20_000, 0, WindowStartupLocation.Manual, false);
        window.Show();
        return window;
    }

    /// With the names in sight first, or this test would see nothing wrong in a page that was empty. Then hidden, with every page open already.
    [Theory]
    [InlineData(Name, false)]
    [InlineData(Name, true)]
    // One letter, a word that people use, and one with a sign in it.
    [InlineData("q", false)]
    [InlineData("harvest", false)]
    [InlineData("north-wind", false)]
    public void No_page_shows_a_name_once_they_are_hidden(string name, bool demo) => OnWindowThread(async () =>
    {
        secrets = [name, .. Others];
        IBackend backend = demo ? Renamed() : Planted(name);
        // As in the app, where the lists of a page know all accounts before they write a row.
        var (model, window) = await OpenFrame(backend, before: m => { HiddenNames.Follow(m); if (!demo) HiddenNames.Learn(m, [Home(name)]); });
        // One of the models that OpenFrame made is followed from its first account on.
        Assert.False(HiddenNames.Hides);
        var row = model.Rows.First(r => r.Name.StartsWith(name));
        window.Accounts.Choose(row);
        var places = Enum.GetValues<Place>();
        Place[] wanted = demo ? [Place.Accounts, Place.Usage] : [Place.Accounts, Place.Usage, Place.Conversations, Place.Agents, Place.Subscriptions];
        async Task Visit(Action<string, DependencyObject> look)
        {
            foreach (var place in places)
            {
                var page = window.Go(place);
                // What an account is called here, by the one name or by the other.
                if (wanted.Contains(place)) await Until(window, () => Words(page).Any(w => model.HideNames ? System.Text.RegularExpressions.Regex.IsMatch(w, @"\b(Claude|ChatGPT)( account)? \d") : Leaks([w]).Count > 0), $"{place}, hidden: {model.HideNames}");
                await Task.Delay(200);
                await Settle(window);
                look($"{place}", window);
                if (page is not SettingsPage settings) continue;
                foreach (var category in settings.Categories.Children.OfType<SettingCategory>())
                {
                    settings.Choose(category);
                    if (category == settings.Storage) await Until(window, () => model.Storage is { HasReport: true, IsMeasuring: false }, "The space");
                    await Settle(window);
                    look(category == settings.Storage ? "Storage" : category.Title, category);
                }
                foreach (var typed in new[] { "clock", "removed", "account" })
                {
                    settings.SearchBox.Text = typed;
                    await Settle(window);
                    look("Search", settings);
                }
                settings.SearchBox.Clear();
            }
            foreach (var typed in new[] { "", "details", "open", "removed", "clock" })
            {
                var palette = Placed(window.MakePalette());
                palette.Box.Text = typed;
                await Settle(palette);
                look("Palette", palette);
                palette.Close();
            }
        }
        var seen = new List<string>();
        await Visit((place, page) => { if (Leaks(Words(page)).Count > 0) seen.Add(place); });
        Assert.Empty(wanted.Select(p => $"{p}").Concat(["Storage", "Search", "Palette"]).Except(seen));
        var others = new Window[] { Placed(new TrayPanel(model, () => { })), Placed(new MiniWindow(model)) };
        if (!demo) foreach (var other in others) await Until(other, () => Leaks(Words(other)).Count > 0, other.GetType().Name);

        model.Say($"“{row.Name}” is still open, and {name} too.");
        model.HideNames = true;
        await Settle(window);
        AssertHidden(window, "at once");
        await Visit((place, page) => AssertHidden(page, place));
        foreach (var other in others) { await Settle(other); AssertHidden(other, other.GetType().Name); other.Close(); }

        row = model.Rows.First(r => r.RealName.StartsWith(name));
        var usage = model.Tokens();
        foreach (var dialog in new Window[] { new LimitWindow(null, model, row), new LevelsDialog(model), new TrayAccountsDialog(model), new ExportAccountsDialog(model), new AnswersDialog(model),
            new BrowserDialog(null, model, row), new OnlineWindow(model, row, _ => { }), new MiniLimitsDialog(model), new WidgetsDialog(model), new WidgetWindow(model, new("1", WidgetKind.Accounts)), new WidgetWindow(model, new("2", WidgetKind.Limits, MainModel.Key(row.Account))), new LimitsDialog(model), new ShareDialog(null, model, row), new BrowserSignInDialog(null, new(model, row)), new CachesDialog(CachesDialog.Caches, [new CacheLine(new(row.Account, Takes(7), []), false)]), new SubscriptionDialog(null, model, null), new SharePictureDialog(usage) })
        {
            Placed(dialog);
            await Settle(dialog);
            AssertHidden(dialog, dialog.GetType().Name);
            dialog.Close();
        }

        // By the clock.
        using var menu = new Forms.ContextMenuStrip();
        Tray.Fill(menu.Items, model, () => { }, () => { });
        Assert.Empty(Leaks(menu.Items.Cast<Forms.ToolStripItem>().SelectMany(i => new[] { i.Text ?? "", i.AccessibleName ?? "", i.ToolTipText ?? "" })));
        Assert.Empty(Leaks([Tray.Hint(model.Lowest, $"Plan for {name}"), .. model.TrayIcons.Select(i => Tray.Hint(i, name)), .. model.TrayIcons.Select(i => i.Words)]));

        // And back, with nothing lost.
        model.HideNames = false;
        await Settle(window);
        window.Go(Place.Accounts);
        await Settle(window);
        Assert.NotEmpty(Leaks(Words(window)));
        window.Close();
    }, minutes: 3);

    private static DemoBackend Renamed()
    {
        var backend = new DemoBackend();
        var i = 0;
        foreach (var account in backend.Accounts().Where(a => !a.IsDefault).ToList())
        {
            var its = backend.Rename(account, $"{Name}{(i++ == 0 ? "" : $"-{i}")}");
            backend.Describe(its, "stripes", "keepsake", false, its.ReadFrom);
        }
        return backend;
    }

    [Fact]
    public void A_conversation_and_its_window_have_neutral_names_but_a_file_the_real_ones() => OnWindowThread(async () =>
    {
        var backend = Planted();
        backend.Reading = _ => new([new ChatStep(StepKind.Prompt, null, "", "Hello", new("", 0, 0))], false);
        var model = new MainModel(backend, () => AppTests.Now);
        HiddenNames.Follow(model);
        await model.LoadAsync();
        model.HideNames = true;
        var chat = backend.Conversations["default"].Chats[0];
        HiddenNames.Learn(model, [chat.ListedBy!]);
        var talk = model.Conversation(chat, "", null);
        var window = Placed(new ChatWindow(talk));
        await Until(window, () => talk.Rows.Count > 0);
        AssertHidden(window, "the conversation");
        var file = System.IO.Path.GetTempFileName() + ".txt";
        await talk.SaveAsync(file, new Progress<double>());
        var saved = System.IO.File.ReadAllText(file);
        Assert.Contains($"Plan for {Name}", saved);
        // The other is of the account itself.
        var other = model.Conversation(backend.Conversations["default"].Chats[1], "", null);
        var second = Placed(new ChatWindow(other));
        await Until(second, () => other.Rows.Count > 0);
        await other.SaveAsync(file, new Progress<double>());
        second.Close();
        Assert.Contains($"Claude: {Name}", System.IO.File.ReadAllText(file));
        System.IO.File.Delete(file);
        window.Close();
    });

    [Fact]
    public void Hiding_closes_a_window_that_has_a_real_name_and_asks_before_another_opens() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Renamed(), before: HiddenNames.Follow);
        var row = model.Rows.First(r => r.Name.StartsWith(Name));
        window.Accounts.Choose(row);
        await Settle(window);
        var dialog = Placed(new DetailsDialog(window, model, row));
        await Settle(dialog);
        Assert.NotEmpty(Leaks(Words(dialog)));
        async Task Keys()
        {
            var held = new byte[256];
            held[0x11] = held[0xA2] = held[0x10] = held[0xA0] = 0x80;
            SetKeyboardState(held);
            try { window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.H) { RoutedEvent = Keyboard.PreviewKeyDownEvent }); }
            finally { SetKeyboardState(new byte[256]); }
            await Settle(window);
        }
        var button = (Button)window.Accounts.FindName("NamesButton");
        Assert.False(button.IsVisible);
        await Keys();
        Assert.True(model.HideNames);
        Assert.False(dialog.IsVisible);
        Assert.True(button.IsVisible);

        var asked = 0;
        HiddenNames.Confirm = (_, _) => { asked++; return false; };
        var lines = Inside<Button>(window.Accounts.Pane).Select(b => b.DataContext).OfType<ActionLine>().Distinct().Where(l => l.Text is "Rename…" or "Colour, tags and note…" or "Terminal options…" or "Short command and project folders…" or "Status line in the terminal…" or "Open terminal in another folder…" or "Remove…").ToList();
        Assert.Equal(7, lines.Count);
        foreach (var line in lines) line.Action.Do(line.Row);
        Assert.Equal(7, asked);
        Assert.Empty(window.OwnedWindows);

        button.RaiseEvent(new(ButtonBase.ClickEvent));
        await Settle(window);
        Assert.False(model.HideNames);
        await Keys();
        await Keys();
        Assert.False(model.HideNames);
        window.Close();
    });

    [Theory]
    [InlineData(440)]
    [InlineData(700)]
    [InlineData(1180)]
    public void The_way_back_pushes_nothing_out_of_the_window(double width) => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(width: width, before: HiddenNames.Follow);
        model.HideNames = true;
        await Settle(window);
        var add = (Button)window.Accounts.FindName("AddButton");
        // Not against the page, which gets as wide as what is in it.
        Assert.InRange(add.TransformToAncestor(window).Transform(new(add.ActualWidth, 0)).X, 1, ((FrameworkElement)window.Content).ActualWidth - 16);
        window.Close();
    });

    [Fact]
    public void The_menu_by_the_clock_hides_names_too()
    {
        var model = Hiding(Made(Provider.Claude, Name));
        using var menu = new Forms.ContextMenuStrip();
        Tray.Fill(menu.Items, model, () => { }, () => { });
        var its = menu.Items.OfType<Forms.ToolStripMenuItem>().Single(i => i.Text == "Hide names and emails");
        Assert.True(its.Checked);
        its.PerformClick();
        Assert.False(model.HideNames);
    }
}
