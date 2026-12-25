using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

/// Names that are switched while something is under way, and what must not be lost by it.
public sealed partial class HiddenNamesTests
{
    private static void Press(Button button) => button.RaiseEvent(new(ButtonBase.ClickEvent));

    [Fact]
    public void Every_change_between_the_three_choices_reaches_all_texts_on_screen() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        var row = model.Rows.First(r => r.RealName == Name);
        await model.DescribeAsync(row, null, "keepsake of mine", row.Account.Paused, row.Account.ReadFrom);
        await model.MarkAsync(row, "ZW", null);
        window.Accounts.Choose(row);
        Window[] all = [window, Placed(new TrayPanel(model, () => { })), Placed(new MiniWindow(model))];
        async Task<string[][]> ReadAll()
        {
            foreach (var one in all) await Settle(one);
            return [.. all.Select(w => Words(w).Concat(Inside<AccountMark>(w).Select(m => $"The square: {m.Sign}")).ToArray())];
        }
        static List<string> Read(string[] its) => its.Where(w => w.Length > 0).Distinct().Order().ToList();
        var first = new Dictionary<App.Hiding, string[][]>();
        async Task Check(string how)
        {
            var words = await ReadAll();
            foreach (var (one, its) in all.Zip(words))
            {
                var where = $"{one.GetType().Name}, {how}";
                Assert.True(Leaks(its).Count > 0 != model.HideNames, $"{where}: {string.Join(" | ", Leaks(its))}");
                Assert.True(its.Contains("The square: ZW") != model.HideNames || one is not MainWindow, where + ": the initials");
                Assert.True(!model.HidesEmails || !its.Any(w => w.Contains("@example.com")), where + ": an email");
            }
            if (!first.TryAdd(model.Hiding, words)) for (var i = 0; i < all.Length; i++) Assert.Equal(Read(first[model.Hiding][i]), Read(words[i]));
        }
        // A button that was out of sight has its words only once it was shown.
        model.Hiding = App.Hiding.Names;
        await ReadAll();
        model.Hiding = App.Hiding.Nothing;
        await Check("at first");
        Assert.Contains(first[App.Hiding.Nothing][0], w => w.Contains("@example.com"));
        Assert.Contains(first[App.Hiding.Nothing][0], w => w.Contains("stripes"));
        Assert.Contains(first[App.Hiding.Nothing][0], w => w.Contains("keepsake"));
        // Each of the six changes once.
        foreach (var next in new[] { App.Hiding.Emails, App.Hiding.Names, App.Hiding.Nothing, App.Hiding.Names, App.Hiding.Emails, App.Hiding.Nothing })
        {
            var before = model.Hiding;
            model.Hiding = next;
            await Check($"{before} to {next}");
        }
        // And by the key, with emails hidden before.
        model.Hiding = App.Hiding.Emails;
        foreach (var hides in new[] { true, false })
        {
            model.HideNames = hides;
            await Check($"the key: {hides}");
        }
        foreach (var one in Enumerable.Reverse(all)) one.Close();
    });

    /// Its names are switched while it is at work, by what the backend does then.
    [Fact]
    public async Task A_count_names_whom_it_could_not_read_as_they_are_called_at_the_end()
    {
        var backend = new FakeBackend { TokenProblem = new IOException("in use") };
        var main = new MainModel(backend, () => AppTests.Now);
        HiddenNames.Follow(main);
        await main.LoadAsync();
        var usage = main.Tokens();
        void Switch(bool hides) { main.HideNames = hides; usage.NamesChanged(); }
        var order = new List<string>();
        backend.Counting = a => { order.Add(a.Name); if (a.Name == "new") Switch(true); };
        await usage.CountAsync();
        Assert.True(order.IndexOf("work") < order.IndexOf("new"));
        Assert.Matches(@"^The records of Claude.* \d couldn’t be read", usage.Problem);
        Assert.DoesNotContain("work", usage.Problem);
        Switch(false);
        Assert.Contains("work couldn’t be read", usage.Problem);
        Switch(true);
        Assert.DoesNotContain("work", usage.Problem);
    }

    [Fact]
    public void The_list_of_conversations_does_the_same() => OnWindowThread(async () =>
    {
        var backend = Planted();
        backend.ChatProblems["work"] = new IOException("in use");
        var main = new MainModel(backend, () => AppTests.Now);
        HiddenNames.Follow(main);
        await main.LoadAsync();
        var chats = main.Chats();
        void Switch(bool hides) { main.HideNames = hides; chats.NamesChanged(); }
        using var failed = new ManualResetEventSlim();
        using var goes = new ManualResetEventSlim();
        backend.LoadingChats = a => { if (a.Name == "work") failed.Set(); else if (a is { IsDefault: true, Provider: Provider.Claude }) goes.Wait(TimeSpan.FromSeconds(20)); };
        var work = chats.LoadAsync();
        while (!failed.IsSet) await Task.Delay(5);
        // The answer of the one that failed has come by then.
        await Task.Delay(200);
        Switch(true);
        goes.Set();
        await work;
        Assert.Matches(@"The conversations of Claude.* \d couldn’t be read", chats.Problem);
        Assert.DoesNotContain("work", chats.Problem);
        Switch(false);
        Assert.Contains("work couldn’t be read", chats.Problem);
        // What was searched comes back, unless something else was typed meanwhile.
        chats.Search = "one";
        Switch(true);
        Assert.Equal("", chats.Search);
        Switch(false);
        Assert.Equal("one", chats.Search);
        Switch(true);
        chats.Search = "two";
        Switch(false);
        Assert.Equal("two", chats.Search);
        Switch(true);
        chats.Search = "three";
        chats.Search = "";
        Switch(false);
        Assert.Equal("", chats.Search);
    });

    [Fact]
    public void Late_answers_in_the_message_bar_name_nobody() => OnWindowThread(async () =>
    {
        var backend = Planted();
        (backend.Caution, backend.HasChatGpt) = ("Something to know.", true);
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        void Hide() => window.Dispatcher.Invoke(() => model.HideNames = true);
        async Task Said(string hidden, string real, string shown)
        {
            await Until(window, () => model.Message.Contains(shown), $"{shown} after {model.Message}");
            Assert.Contains(hidden, model.Message);
            Assert.DoesNotContain(real, model.Message);
            // It says the name again with the others, also when it was first written without it.
            model.HideNames = false;
            Assert.Contains(real, model.Message);
        }
        backend.Cautioning = Hide;
        Assert.Null(await model.AddAsync(Provider.ChatGpt, "acme"));
        await Said("Added “ChatGPT 2”.", "acme", "Something to know.");

        backend.MakingShortcut = _ => Hide();
        window.Accounts.Choose(model.Rows.First(r => r.RealName == Name));
        await Settle(window);
        var line = Inside<Button>(window.Accounts.Pane).Select(b => b.DataContext).OfType<ActionLine>().First(l => l.Text.Contains("shortcut"));
        line.Action.Do(line.Row);
        await Said("ChatGPT 1", Name, "shortcut");
        window.Close();
    });

    [Fact]
    public async Task An_import_from_another_tool_names_the_accounts_as_they_are_called_at_the_end()
    {
        var backend = new FakeBackend { Offer = new(Provider.Claude, "side", "Codex Account Switcher", null, "s", new(Provider.ChatGpt, "side", "s")), LoginProblem = new GraftException("It is open.") };
        var model = new MainModel(backend, () => AppTests.Now);
        HiddenNames.Follow(model);
        await model.LoadAsync();
        backend.Bringing = () => model.HideNames = true;
        await model.ImportAsync(withLogins: true);
        Assert.StartsWith("Imported Claude 3.", model.Message);
        Assert.DoesNotContain("side", model.Message);
        model.HideNames = false;
        Assert.StartsWith("Imported side.", model.Message);
        Assert.Contains("Open side and sign in once.", model.Message);
    }

    [Fact]
    public void What_is_added_while_names_are_hidden_is_said_without_them() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        model.HideNames = true;
        var plans = (SubscriptionsPage)window.Go(Place.Subscriptions);
        await Settle(window);
        plans.OpenDialog = _ => $"Claude {Name}";
        Press((Button)plans.FindName("AddButton"));
        Assert.Equal("Added “ChatGPT 1”.", ((TextBlock)plans.FindName("Status")).Text.Replace("Claude ChatGPT", "ChatGPT"));

        var dialog = Placed(new SignInsDialog(model) { Choose = () => @"X:\side\.claude" });
        await Settle(dialog);
        Press((Button)dialog.FindName("ChooseButton"));
        await Until(dialog, () => ((TextBlock)dialog.FindName("Status")).Text.StartsWith("Added as “"));
        Assert.StartsWith("Added as “Claude 3”.", ((TextBlock)dialog.FindName("Status")).Text);
        dialog.Close();
        window.Close();
    });

    /// "work" became "acme" and kept its folder, and another one is called "work" now.
    private static (Account Acme, Account Work) Swapped() => (
        Made(Provider.Claude, "acme", 1) with { DataDir = @"X:\g\profiles\claude\work\data", HomeDir = @"X:\g\profiles\claude\work\home" },
        Made(Provider.Claude, "work", 2) with { DataDir = @"X:\g\profiles\claude\work-1a2b3c\data", HomeDir = @"X:\g\profiles\claude\work-1a2b3c\home" });

    [Fact]
    public void A_notification_is_about_the_account_of_its_key_and_not_of_its_name()
    {
        var (acme, work) = Swapped();
        var model = Hiding(acme, work);
        HeldNotice Kept(string? key) => JsonSerializer.Deserialize<HeldNotice>(JsonSerializer.Serialize(new HeldNotice(AppTests.Now, "Claude limit used up", "work: Weekly limit.", App: Provider.Claude, Name: "work", Key: key)))!;
        Assert.Equal("Claude 2: Weekly limit.", Kept(MainModel.Key(work)).Worded(AppTests.Now));
        Assert.Equal("Claude 1: Weekly limit.", Kept(MainModel.Key(acme)).Worded(AppTests.Now));
        // From an older version, or of an account nobody knows here.
        Assert.Equal("hidden name: Weekly limit.", Kept(null).Worded(AppTests.Now));
        Assert.Equal("hidden name: Weekly limit.", Kept(@"X:\gone").Worded(AppTests.Now));
        Assert.Equal("Default: Weekly limit.", Kept(MainModel.Key(Account.Default(Provider.Claude))).Worded(AppTests.Now));
        model.HideNames = false;
        Assert.Equal("work: Weekly limit.", Kept(null).Worded(AppTests.Now));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task And_what_is_told_of_a_limit_has_the_key(bool quiet)
    {
        var (acme, work) = Swapped();
        var backend = new FakeBackend { Limits = { ["work"] = [new("5-hour", 50, AppTests.Now.AddHours(3), TimeSpan.FromHours(5))] } };
        var now = AppTests.Now;
        var model = new MainModel(backend, () => now);
        HiddenNames.Follow(model);
        // Its own folder is not the first that was called so.
        HiddenNames.Learn(model, [acme]);
        await model.LoadAsync();
        model.HideNames = true;
        (model.Settings.QuietAtNight, model.Settings.QuietFrom, model.Settings.QuietTo) = (quiet, 0, 1439);
        var told = new List<string>();
        model.Alert += (_, text) => told.Add(text);
        var row = model.Rows.Single(r => r.RealName == "work");
        await model.RefreshOneAsync(row);
        now += TimeSpan.FromMinutes(2);
        backend.Limits["work"] = [new("5-hour", 0, AppTests.Now.AddHours(3), TimeSpan.FromHours(5))];
        await model.RefreshOneAsync(row);
        if (quiet) { Assert.Empty(told); model.Settings.QuietAtNight = false; model.TellHeld(); }
        Assert.Contains(row.Name + ": ", Assert.Single(told));
        Assert.Matches(@"^Claude [23]$", row.Name);
    }

    [Fact]
    public async Task An_export_and_an_import_name_the_account_of_the_right_app()
    {
        var backend = new FakeBackend { ChatGpts = { ["work"] = null }, HasLoginToTake = a => a is { Provider: Provider.ChatGpt, IsDefault: false } };
        var model = new MainModel(backend, () => AppTests.Now);
        HiddenNames.Follow(model);
        await model.LoadAsync();
        backend.Exporting = () => model.HideNames = true;
        var said = await model.ExportAccountsAsync(@"C:\x\mine.omnigraft-accounts", model.Rows.Where(r => r.RealName == "work").ToList(), "a password");
        Assert.Contains("The login of “ChatGPT 1” is in it.", said());
        Assert.DoesNotContain("Claude", said());
        model.HideNames = false;
        Assert.Contains("The login of “work” is in it.", said());

        var work = model.Rows.First(r => r.RealName == "work" && r.Account.Provider == Provider.Claude).Account;
        backend.Importing = () => model.HideNames = true;
        AccountOffer Offer(Provider app, string name) => new() { App = app, Name = name, HasLogin = app == Provider.ChatGpt };
        var (done, answer) = await model.ImportAccountsAsync([Offer(Provider.ChatGpt, "work"), Offer(Provider.Claude, "work")], false, ["left", "other"]);
        Assert.True(done);
        var claude = HiddenNames.Name(work);
        Assert.Equal($"Imported “ChatGPT 1” and “{claude}”. Open “{claude}” and sign in once. Keep the file: it still has the login of 2 accounts, which you didn’t import.", answer()[..answer().IndexOf(" import.")] + " import.");
        model.HideNames = false;
        Assert.Contains("the login of “left” and “other”", answer());
    }

    [Fact]
    public void An_export_keeps_its_password_on_screen_when_names_are_hidden() => OnWindowThread(async () =>
    {
        var backend = Planted();
        backend.HasLoginToTake = a => a.Name == Name;
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        var export = Placed(new ExportAccountsDialog(model) { Owner = window, Choose = () => $@"C:\x\{Name}.omnigraft-accounts" });
        var (password, status) = ((TextBox)export.FindName("PasswordBox"), (TextBlock)export.FindName("Status"));
        ((CheckBox)export.FindName("WithLogins")).IsChecked = true;
        await Settle(export);
        var its = password.Text;
        Assert.True(its.Length > 10);
        Assert.NotEmpty(Leaks(Words(export)));
        backend.Exporting = () => window.Dispatcher.Invoke(() => model.HideNames = true);
        Press((Button)export.FindName("SaveButton"));
        await Until(window, () => status.Text.StartsWith("Saved "));
        AssertHidden(export, "the export");
        Assert.Contains("The login of “ChatGPT 1” is in it.", status.Text);
        Assert.Equal((true, true, its, false), (export.IsVisible, password.IsVisible, password.Text, Covered.Is(export)));
        // The same when it is done already.
        model.HideNames = false;
        Assert.Contains($"The login of “{Name}” is in it.", status.Text);
        model.HideNames = true;
        await Settle(export);
        AssertHidden(export, "the export");
        Assert.Equal((true, its), (password.IsVisible, password.Text));
        export.Close();
        Assert.False(export.IsVisible);
        window.Close();
    });

    [Fact]
    public void A_sign_in_in_the_browser_goes_on_when_names_are_hidden() => OnWindowThread(async () =>
    {
        var its = new SignInTry();
        HiddenNames.Follow(its.Model);
        await its.Model.LoadAsync();
        var window = Placed(new MainWindow(its.Model));
        var dialog = Placed(new BrowserSignInDialog(window, its.For("fresh")));
        await Settle(dialog);
        Press((Button)dialog.FindName("MainButton"));
        await Until(dialog, () => its.Backend.Pages.Count == 1);
        its.Model.HideNames = true;
        await Settle(dialog);
        var name = its.Model.AllRows.Single(r => r.RealName == "fresh").Name;
        Assert.Equal((true, false, 0, $"Sign in to “{name}”"), (dialog.IsVisible, Covered.Is(dialog), its.Cancelled, dialog.Title));
        Assert.DoesNotContain(Words(dialog), w => w.Contains("fresh"));
        its.End.SetResult("b|YOU");
        var status = (TextBlock)dialog.FindName("StatusText");
        await Until(dialog, () => status.Text == "Signed in.");
        its.Model.HideNames = false;
        await Settle(dialog);
        Assert.Equal(("Signed in as you@example.com.", "Sign in to “fresh”"), (status.Text, dialog.Title));
        its.Model.HideNames = true;
        await Settle(dialog);
        Assert.Equal("Signed in.", status.Text);
        dialog.Close();
        // Only the person cancels.
        its.Model.HideNames = false;
        dialog = Placed(new BrowserSignInDialog(window, its.For("fresh")));
        its.End = new();
        Press((Button)dialog.FindName("MainButton"));
        await Until(dialog, () => its.Backend.Pages.Count == 2);
        dialog.Close();
        await Until(window, () => its.Cancelled == 1);
        window.Close();
    });

    [Fact]
    public void What_was_typed_in_a_dialog_is_there_again_and_an_untouched_one_closes() => OnWindowThread(async () =>
    {
        var backend = Planted();
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        AccountRow Row() => model.Rows.First(r => r.RealName == Name);
        (string What, Func<Window> Make, string Box)[] all =
        [
            ("rename", () => NameDialog.Rename(window, model, Row()), "NameBox"), ("add", () => NameDialog.Add(window, model), "NameBox"),
            ("details", () => new DetailsDialog(window, model, Row()), "NoteBox"), ("tags", () => new DetailsDialog(window, model, Row()), "TagsBox"), ("initials", () => new DetailsDialog(window, model, Row()), "InitialsBox"),
            ("start", () => new StartDialog(window, model, Row()), "OptionsBox"), ("variable", () => new StartDialog(window, model, Row()), "NameBox"),
            ("subscription", () => new SubscriptionDialog(window, model, null), "NameBox"), ("its price", () => new SubscriptionDialog(window, model, null), "PriceBox"),
        ];
        foreach (var (what, make, name) in all)
        {
            foreach (var typed in new[] { false, true })
            {
                var dialog = Placed(make());
                if (dialog is StartDialog) await Until(dialog, () => ((UIElement)dialog.FindName("Parts")).IsEnabled);
                await Settle(dialog);
                var box = (TextBox)dialog.FindName(name);
                if (typed) box.Text = "zw";
                var title = dialog.Title;
                model.HideNames = true;
                await Settle(window);
                Assert.True(dialog.IsVisible == typed, $"{what}, typed: {typed}");
                if (typed)
                {
                    Assert.True(Covered.Is(dialog) && !box.IsVisible, what);
                    AssertHidden(dialog, what);
                }
                model.HideNames = false;
                await Settle(window);
                if (!typed) continue;
                Assert.Equal((what, false, title, true, "zw"), (what, Covered.Is(dialog), dialog.Title, box.IsVisible, box.Text));
                dialog.Close();
                Assert.False(dialog.IsVisible, what);
            }
        }
        window.Close();
    });

    [Fact]
    public void A_file_with_accounts_stays_until_they_are_imported() => OnWindowThread(async () =>
    {
        var backend = Planted();
        backend.LookingAtFile = (_, _) => [new() { App = Provider.ChatGpt, Name = "acme", HasLogin = true }];
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        async Task<ImportAccountsDialog> Opened()
        {
            var its = Placed(new ImportAccountsDialog(model) { Owner = window, Choose = () => @"C:\x\acme.omnigraft-accounts" });
            Press((Button)its.FindName("ChooseButton"));
            await Until(its, () => ((ItemsControl)its.FindName("List")).Items.Count == 1);
            return its;
        }
        var dialog = await Opened();
        ((OfferLine)((ItemsControl)dialog.FindName("List")).Items[0]!).Name = "mended";
        model.HideNames = true;
        Assert.True(Covered.Is(dialog));
        Assert.DoesNotContain(Words(dialog), w => w.Contains("acme") || w.Contains("mended"));
        model.HideNames = false;
        Assert.Equal((false, "mended"), (Covered.Is(dialog), ((OfferLine)((ItemsControl)dialog.FindName("List")).Items[0]!).Name));
        // One that fails is there to try again, and one that is done says so in the window.
        void Hide() => window.Dispatcher.Invoke(() => model.HideNames = true);
        (backend.ImportProblem, backend.Importing) = (new GraftException("It is open."), Hide);
        Press((Button)dialog.FindName("ImportButton"));
        await Until(window, () => ((TextBlock)dialog.FindName("Status")).Text == "It is open.");
        Assert.True(Covered.Is(dialog));
        model.HideNames = false;
        backend.ImportProblem = null;
        Press((Button)dialog.FindName("ImportButton"));
        await Until(window, () => !dialog.IsVisible);
        Assert.StartsWith("Imported “ChatGPT ", model.Message);
        Assert.DoesNotContain("mended", model.Message);
        window.Close();
    });

    [Fact]
    public void A_name_typed_for_a_folder_is_saved_and_a_refused_one_stays() => OnWindowThread(async () =>
    {
        var root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
            var usage = model.Tokens();
            Assert.Equal("", (await usage.AddPlaceAsync(PlacesTests.Made(root, "Attic"))).Problem);
            await Until(window, () => usage.CanCount);
            async Task<(PlacesDialog, TextBox)> Opened()
            {
                var its = Placed(new PlacesDialog(usage) { Owner = window });
                await Settle(its);
                var name = Inside<TextBox>(its).Single(b => b.Name == "NameBox");
                name.Focus();
                return (its, name);
            }
            var (dialog, box) = await Opened();
            box.Text = "cellar";
            model.HideNames = true;
            Assert.False(dialog.IsVisible);
            Assert.Equal("cellar", Assert.Single(usage.Choices.Places).Name);
            model.HideNames = false;
            (dialog, box) = await Opened();
            box.Text = "work";
            model.HideNames = true;
            Assert.Equal((true, true), (dialog.IsVisible, Covered.Is(dialog)));
            model.HideNames = false;
            Assert.NotEqual("", ((PlaceLine)box.DataContext).Answer);
            dialog.Close();
            window.Close();
        }
        finally { Directory.Delete(root, true); }
    });

    [Fact]
    public void A_price_that_is_not_saved_stays_under_the_cover() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        var usage = model.Tokens();
        await usage.CountAsync();
        var dialog = Placed(new PricesDialog(usage) { Owner = window });
        await Settle(dialog);
        var list = (ItemsControl)dialog.FindName("List");
        ((PriceLine)list.Items[0]!).Kind = PriceKind.Own;
        await Settle(dialog);
        var box = Inside<TextBox>(list.ItemContainerGenerator.ContainerFromIndex(0)).First(b => b.IsVisible && b.TemplatedParent is not ComboBox);
        box.Focus();
        box.Text = "a lot";
        model.HideNames = true;
        Assert.Equal((true, true), (dialog.IsVisible, Covered.Is(dialog)));
        model.HideNames = false;
        Assert.Equal((false, "a lot"), (Covered.Is(dialog), box.Text));
        dialog.Close();
        dialog.Close();
        window.Close();
    });

    [Fact]
    public void A_conversation_that_is_being_saved_is_covered_and_not_cut_off() => OnWindowThread(async () =>
    {
        var backend = Planted();
        backend.Reading = _ => new([new ChatStep(StepKind.Prompt, null, "", "Hello", new("", 0, 0))], false);
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        var talk = model.Conversation(backend.Conversations["default"].Chats[0], "", null);
        var reader = Placed(new ChatWindow(talk));
        await Until(reader, () => talk.Rows.Count > 0);
        var file = Path.GetTempFileName() + ".txt";
        using var goes = new ManualResetEventSlim();
        backend.ReadingWhole = () => goes.Wait(TimeSpan.FromSeconds(20));
        var work = reader.SaveAsync(file);
        Covered.Close(reader);
        Assert.Equal((true, true), (reader.IsVisible, Covered.Is(reader)));
        goes.Set();
        await work;
        Assert.Contains("Hello", File.ReadAllText(file));
        File.Delete(file);
        Covered.Show(reader);
        Covered.Close(reader);
        Assert.False(reader.IsVisible);
        window.Close();
    });

    [Fact]
    public void What_was_put_aside_comes_back_in_the_window_too() => OnWindowThread(async () =>
    {
        // The boxes write back what they show while the page is written anew.
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        window.Accounts.FilterButton.IsChecked = true;
        await Settle(window);
        var box = (TextBox)window.Accounts.FindName("SearchBox");
        foreach (var listed in new[] { "#stripes", "Open" })
        {
            model.Shown = listed;
            box.Text = Name;
            await Settle(window);
            Assert.Equal((listed, Name), (model.Shown, model.Search));
            model.HideNames = true;
            await Settle(window);
            Assert.Equal((listed == "Open" ? "Open" : "All", "", ""), (model.Shown, model.Search, box.Text));
            model.HideNames = false;
            await Settle(window);
            Assert.Equal((listed, Name, Name), (model.Shown, model.Search, box.Text));
        }
        window.Close();
    });

    [Fact]
    public async Task What_was_done_with_an_account_is_said_with_the_name_of_now()
    {
        var backend = Planted();
        backend.Stubborn = true;
        backend.Removing = _ => { };
        var model = new MainModel(backend, () => AppTests.Now);
        HiddenNames.Follow(model);
        await model.LoadAsync();
        AccountRow Row() => model.Rows.First(r => r.RealName == "work");
        async Task Said(Func<Task> action, string rest)
        {
            model.HideNames = false;
            await action();
            Assert.Contains(rest, model.Message);
            Assert.Contains("work", model.Message);
            model.HideNames = true;
            Assert.Contains(rest, model.Message);
            Assert.DoesNotContain("work", model.Message);
            Assert.Matches(@"Claude (account )?\d", model.Message);
            model.HideNames = false;
            Assert.Contains("work", model.Message);
        }
        await Said(() => model.CloseAsync(Row()), "is still open");
        backend.Launching = _ => throw new InvalidOperationException();
        await Said(() => model.OpenAsync(Row()), "couldn’t be opened");
        await Said(() => model.RenameAsync(Row(), "work"), "Renamed to");
        await Said(() => model.RemoveAsync(Row(), false), "Removed");
        // The palette looks the account up before it does something, and then says why it didn't.
        var row = Row();
        backend.Hidden = "work";
        backend.Listing = () => model.HideNames = true;
        var problem = await model.LookAgainAsync(row, row.Account);
        Assert.Matches(@"^Claude account \d is no longer in the list", problem);
    }

    [Fact]
    public void A_dialog_at_work_stays_and_a_conversation_comes_back_with_the_names() => OnWindowThread(async () =>
    {
        var backend = Planted();
        backend.Reading = _ => new([new ChatStep(StepKind.Prompt, null, "", "Hello", new("", 0, 0))], false);
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        void Hide() => window.Dispatcher.Invoke(() => model.HideNames = true);
        var row = model.Rows.First(r => r.RealName == "work");
        // It fails while it is covered, and the reason is there when names are shown.
        backend.NoBrowser = "No browser was found.";
        backend.OpeningBrowser = Hide;
        var browser = Placed(new BrowserDialog(window, model, row));
        await Settle(browser);
        Press((Button)browser.FindName("Accept"));
        await Until(window, () => ((Button)browser.FindName("Accept")).IsEnabled);
        Assert.Equal((true, true), (browser.IsVisible, Covered.Is(browser)));
        model.HideNames = false;
        Assert.False(Covered.Is(browser));
        Assert.Contains(Words(browser), w => w.Contains("No browser was found."));
        browser.Close();

        backend.TerminalProblem = new GraftException("It can’t be opened.");
        backend.OpeningTerminal = Hide;
        var folder = Placed(new TerminalFolderDialog(window, model, row));
        await Settle(folder);
        await folder.OpenAsync(@"C:\work");
        Assert.True(Covered.Is(folder));
        model.HideNames = false;
        Assert.Contains(Words(folder), w => w.Contains("It can’t be opened."));
        folder.Close();

        // The windows of conversations are no dialogs, and are found by the main window.
        var page = (ChatsPage)window.Go(Place.Conversations);
        await Until(window, () => ((ChatsModel)page.DataContext).Rows.Count == 4);
        ChatWindow Reader() => window.Readers.Single();
        page.OpenChat(backend.Conversations["default"].Chats[0], "", null);
        await Until(window, () => ((ChatModel)Reader().DataContext).Rows.Count > 0);
        using var goes = new ManualResetEventSlim();
        backend.ReadingWhole = () => goes.Wait(TimeSpan.FromSeconds(20));
        var (reader, file) = (Reader(), Path.GetTempFileName() + ".txt");
        var work = reader.SaveAsync(file);
        model.HideNames = true;
        Assert.True(Covered.Is(reader));
        model.HideNames = false;
        Assert.False(Covered.Is(reader));
        goes.Set();
        await work;
        File.Delete(file);
        model.HideNames = true;
        Assert.Empty(window.Readers);
        window.Close();
    });

    [Fact]
    public async Task A_search_comes_back_beside_a_filter_that_was_chosen_before()
    {
        var model = new MainModel(Planted(), () => AppTests.Now);
        HiddenNames.Follow(model);
        await model.LoadAsync();
        (model.Shown, model.Search) = ("Open", Name);
        model.HideNames = true;
        Assert.Equal(("Open", ""), (model.Shown, model.Search));
        model.HideNames = false;
        Assert.Equal(("Open", Name), (model.Shown, model.Search));
        // Emptied by the person is a choice too.
        model.HideNames = true;
        model.Search = "a";
        model.Search = "";
        model.HideNames = false;
        Assert.Equal(("Open", ""), (model.Shown, model.Search));
        model.Search = Name;
        model.HideNames = true;
        model.ShowAll();
        model.HideNames = false;
        Assert.Equal(("All", ""), (model.Shown, model.Search));
    }
}
