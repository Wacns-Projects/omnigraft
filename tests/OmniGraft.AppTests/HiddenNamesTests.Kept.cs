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

/// What stays, what closes and what is asked when the names are hidden and shown again.
public sealed partial class HiddenNamesTests
{
    [Fact]
    public void Each_of_the_three_choices_hides_what_the_one_before_it_hides()
    {
        var model = new MainModel(new FakeBackend());
        HiddenNames.Follow(model);
        var changed = 0;
        model.NamesChanged += () => changed++;
        Assert.Equal((App.Hiding.Nothing, false, false), (model.Hiding, model.HidesEmails, HiddenNames.Hides));
        model.Hiding = App.Hiding.Emails;
        Assert.Equal((true, false, 0), (model.HidesEmails, HiddenNames.Hides, changed));
        // The key and the menu go back to the choice from before, also after a restart.
        model.HideNames = true;
        Assert.Equal((App.Hiding.Names, true, true, 1), (model.Hiding, model.HidesEmails, HiddenNames.Hides, changed));
        model.HideNames = false;
        Assert.Equal((App.Hiding.Emails, 2), (model.Hiding, changed));
        model.Hiding = App.Hiding.Nothing;
        model.Hiding = App.Hiding.Names;
        model.HideNames = false;
        Assert.Equal(App.Hiding.Nothing, model.Hiding);
    }

    [Fact]
    public async Task What_was_looked_for_is_put_aside_and_comes_back()
    {
        var model = new MainModel(Planted(), () => AppTests.Now);
        HiddenNames.Follow(model);
        await model.LoadAsync();
        model.Tag = "stripes";
        model.Search = Name;
        Assert.Single(model.Rows, r => r.IsMatch);
        model.HideNames = true;
        Assert.Equal(("", "", true), (model.Search, model.Tag, model.CanSearch));
        Assert.All(model.Rows, r => Assert.True(r.IsMatch));
        model.HideNames = false;
        Assert.Equal((Name, "stripes"), (model.Search, model.Tag));
        Assert.Single(model.Rows, r => r.IsMatch);
        // What is typed meanwhile counts more, and says nothing about the tag.
        model.HideNames = true;
        model.Search = "claude";
        model.HideNames = false;
        Assert.Equal(("claude", "stripes"), (model.Search, model.Tag));
    }

    [Fact]
    public void A_page_stays_with_its_choice_and_the_keyboard() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        var page = (ChatsPage)window.GoTo(Place.Conversations);
        var chats = (ChatsModel)page.DataContext;
        await Until(window, () => chats.Rows.Count == 4);
        var box = (TextBox)page.FindName("SearchBox");
        chats.Search = Name;
        await Until(window, () => chats is { IsSearching: false, Rows.Count: > 0 });
        var chosen = chats.Selected = chats.Rows.First(r => r.Chat.Id == "a");
        box.Focus();
        model.HideNames = true;
        await Settle(window);
        Assert.Same(page, window.Page);
        Assert.Equal(("", true, chosen), (box.Text, box.IsKeyboardFocused, chats.Selected));
        AssertHidden(page, "Conversations");
        model.HideNames = false;
        await Settle(window);
        Assert.Equal((Name, true, chosen), (box.Text, box.IsKeyboardFocused, chats.Selected));

        // A line that is written anew has other buttons.
        var plans = (SubscriptionsPage)window.Go(Place.Subscriptions);
        await Until(window, () => Inside<Button>(plans).Any(b => b.Name == "RemoveButton"));
        Inside<Button>(plans).First(b => b.Name == "RemoveButton").Focus();
        model.HideNames = true;
        await Until(window, () => Keyboard.FocusedElement is Button { Name: "RemoveButton", IsVisible: true } on && on.DataContext is SubscriptionLine { Note: "" });

        var usage = (TokensPage)window.Go(Place.Usage);
        await Until(window, () => Leaks(Words(usage)).Count == 0 && usage.Opacity == 1);
        var tab = usage.LimitsTab;
        usage.Tabs.SelectedItem = tab;
        tab.Focus();
        model.HideNames = false;
        await Until(window, () => usage.Opacity == 1);
        Assert.Equal((usage, tab, true), (window.Page, usage.Tabs.SelectedItem, tab.IsKeyboardFocused));
        window.Close();
    });

    [Fact]
    public void An_answer_counts_for_nothing_once_the_names_were_hidden() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        QuestionBox.Show = (_, _, _, _, _) => MessageBoxResult.OK;
        Assert.True(QuestionBox.Asks(window, "Close “zebra”?"));
        QuestionBox.Show = (_, _, _, _, _) => { model.HideNames = true; return MessageBoxResult.OK; };
        Assert.False(QuestionBox.Asks(window, "Close “zebra”?"));
        model.HideNames = false;
        // One of Windows, which has to go from the screen.
        QuestionBox.Show = usualBox;
        var (wasOpen, stays) = (false, false);
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) =>
        {
            if (QuestionBox.Open() is not { Count: > 0 } open) return;
            // It is closed for the test when it is still there at the next look, as nobody else would.
            if (wasOpen) { stays = true; timer.Stop(); foreach (var box in open) PostMessage(box, 0x10, 0, 0); }
            else (wasOpen, model.HideNames) = (true, true);
        };
        timer.Start();
        Assert.Equal(MessageBoxResult.Cancel, QuestionBox.Ask(window, "Bring the logins for zebra?", "Import accounts", MessageBoxButton.YesNoCancel, MessageBoxImage.Question));
        timer.Stop();
        Assert.Equal((true, false), (wasOpen, stays));
        Assert.Empty(QuestionBox.Open());
        window.Close();
    });

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool PostMessage(nint window, uint message, nint more, nint most);

    [Fact]
    public void Hiding_closes_the_dialogs_of_every_window_and_covers_one_that_is_busy() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        var mini = Placed(new MiniWindow(model));
        var limits = Placed(new MiniLimitsDialog(model) { Owner = mini });
        var busy = true;
        var works = Placed(new Window { Owner = window, Title = "Export zebra", Content = new TextBox { Text = Name }, Width = 300, Height = 200 });
        works.Closing += (_, e) => e.Cancel = busy;
        var over = Placed(new Window { Owner = works, Title = Name });
        await Settle(limits);
        Assert.NotEmpty(Leaks(Words(limits)));
        // The small window belongs to no other, and is found by the app or by its owner here.
        model.HideNames = true;
        if (Application.Current is null) Covered.CloseOver([mini]);
        await Settle(window);
        Assert.Equal((false, false, true, true), (limits.IsVisible, over.IsVisible, mini.IsVisible, works.IsVisible));
        Assert.Equal((true, "OmniGraft"), (Covered.Is(works), works.Title));
        Assert.DoesNotContain(Inside<TextBox>(works), t => t.IsVisible);
        Assert.Contains(Inside<TextBlock>(works), t => t.IsVisible && t.Text == Covered.Text && t == FocusManager.GetFocusedElement(works));
        // Its own reason is under the cover, so the cover says that there is one.
        works.Close();
        Assert.Contains(Inside<TextBlock>(works), t => t.IsVisible && t.Text == Covered.Stays);
        void Press(string label) => Inside<Button>(works).Single(b => (string)b.Content == label).RaiseEvent(new(ButtonBase.ClickEvent));
        Press("_Show it anyway");
        Assert.Equal((false, "Export zebra", Name), (Covered.Is(works), works.Title, ((TextBox)works.Content).Text));
        // Hidden again, it comes back by itself with the names, and with the keyboard where it was.
        ((TextBox)works.Content).Focus();
        model.HideNames = false;
        model.HideNames = true;
        Assert.True(Covered.Is(works));
        model.HideNames = false;
        Assert.Equal((false, "Export zebra"), (Covered.Is(works), works.Title));
        Assert.Same(works.Content, FocusManager.GetFocusedElement(works));
        model.HideNames = true;
        busy = false;
        Press("_Close");
        Assert.False(works.IsVisible);
        mini.Close();
        window.Close();
    });

    [Fact]
    public void Real_names_and_tags_of_conversations_are_asked_for_first() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        var page = (ChatsPage)window.Go(Place.Conversations);
        await Until(window, () => ((ChatsModel)page.DataContext).Rows.Count == 4);
        model.HideNames = true;
        var asked = 0;
        HiddenNames.Confirm = (_, _) => { asked++; return false; };
        var row = ((ChatsModel)page.DataContext).Rows.First(r => r.Chat.Id == "a");
        foreach (var action in page.Actions([row]).Where(a => a.Label is "_Rename…" or "_Tags…")) action.Do();
        Assert.Equal(2, asked);
        Assert.Empty(window.OwnedWindows);
        // What is deleted or taken off the list is asked for by its real name, after a yes to that.
        var questions = new List<string>();
        page.Confirm = (_, text) => { questions.Add(text); return false; };
        await page.DeleteAsync([row.Chat]);
        Assert.Equal((3, 0), (asked, questions.Count));
        HiddenNames.Confirm = (_, _) => true;
        await page.DeleteAsync([row.Chat]);
        Assert.StartsWith($"Delete “Plan for {Name}”?", questions[0]);
        var plans = (SubscriptionsPage)window.Go(Place.Subscriptions);
        plans.Confirm = text => { questions.Add(text); return false; };
        await Until(window, () => Inside<Button>(plans).Any(b => b.Name == "RemoveButton"));
        Inside<Button>(plans).First(b => b.Name == "RemoveButton").RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.StartsWith($"Remove “Plan of {Name}” from your list?", questions[1]);
        // And an account isn't removed under a name that somebody could mistake for another.
        var dialog = Placed(new RemoveDialog(null, model, model.Rows.First(r => r.RealName == Name)));
        Assert.Equal($"Remove “{Name}” from OmniGraft?", ((TextBlock)dialog.FindName("Question")).Text);
        dialog.Close();
        window.Close();
    });

    [Fact]
    public async Task An_error_and_the_way_to_go_on_name_nobody()
    {
        Hiding(Made(Provider.Claude, Name));
        Assert.Equal("“Plan for Claude 1”: it is open.", Problem.Describe(new GraftException($"“Plan for {Name}”: it is open."), "It didn’t work."));
        Assert.Equal("It didn’t work.", Problem.Describe(new GraftException($"The {Name} is open."), "It didn’t work."));
        Assert.Equal("It didn’t work.", Problem.Describe(new System.IO.IOException($"The process can’t open {Name}."), "It didn’t work."));

        var backend = Planted();
        var model = new MainModel(backend, () => AppTests.Now);
        HiddenNames.Follow(model);
        HiddenNames.Learn(model, [Home(Name)]);
        model.HideNames = true;
        var chat = backend.Conversations["default"].Chats[1];
        async Task<string> Resume(ChatResume found)
        {
            backend.Resuming = _ => found;
            var talk = model.Conversation(chat, "", null);
            await talk.ReadAsync();
            for (var i = 0; talk.ResumeText.Length == 0; i++) { Assert.True(i < 500); await Task.Delay(10); }
            return talk.ResumeText;
        }
        Assert.Equal(@"Goes on as Claude 1 (added folder) in C:\src\client-Claude 1", await Resume(new(null, $@"C:\src\client-{Name}")));
        Assert.Equal("This conversation can’t be continued now.", await Resume(new($"The folder of {Name} is gone.")));
    }

    [Fact]
    public async Task What_is_asked_names_the_account_as_it_is_called_now()
    {
        var model = new MainModel(new FakeBackend());
        HiddenNames.Follow(model);
        await model.LoadAsync();
        var account = Made(Provider.Claude, "b");
        HiddenNames.Learn(model, [Made(Provider.ChatGpt, "b"), account]);
        var asks = AskModel.Of(AskModelTests.Request("Bash", new { command = "dir" }) with { Folder = @"C:\src\client-b" }, () => HiddenNames.Name(account), "Plan for b")!;
        Assert.Equal(("Account: b", "Conversation: Plan for b"), (asks.AccountLine, asks.ChatLine));
        model.HideNames = true;
        var told = new List<string?>();
        asks.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        asks.NamesChanged();
        Assert.Contains("AccountLine", told);
        var name = HiddenNames.Name(account);
        Assert.Matches(@"^Claude \d$", name);
        Assert.Equal(($"Account: {name}", @"Folder: C:\src\client-hidden name", "Conversation: Plan for hidden name"), (asks.AccountLine, asks.FolderLine, asks.ChatLine));
        Assert.Contains(name, asks.Spoken);
    }

    [Fact]
    public void A_notification_from_the_night_is_told_with_the_name_of_now()
    {
        var model = Hiding(Made(Provider.Claude, "limit"), Made(Provider.Claude, "b", 2));
        var saved = JsonSerializer.Deserialize<HeldNotice>(JsonSerializer.Serialize(new HeldNotice(AppTests.Now, "Claude usage is low", "limit: 5-hour limit, 6% left.", App: Provider.Claude, Name: "limit")))!;
        // Only the name goes, and not each word like it.
        Assert.Equal("Claude 1: 5-hour limit, 6% left.", saved.Worded(AppTests.Now));
        Assert.Equal("Claude 2 is low", new HeldNotice(AppTests.Now, "b is low", "").Heading);
        model.HideNames = false;
        Assert.Equal("limit: 5-hour limit, 6% left.", saved.Worded(AppTests.Now));
    }

    [Fact]
    public void The_choice_of_the_menu_by_the_clock_has_no_names_and_stays_open() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        var dialog = new TrayMenuDialog(model) { Owner = window };
        Placed(dialog);
        await Settle(dialog);
        Assert.Empty(Leaks(Words(dialog)));
        model.HideNames = true;
        await Settle(dialog);
        Assert.Equal((true, false), (dialog.IsVisible, Covered.Is(dialog)));
        dialog.Close();
        window.Close();
    });

    [Fact]
    public void An_icon_by_the_clock_never_has_the_number_of_another_account()
    {
        AccountRow Row(Account account) => new(account, true);
        var (one, two, other) = (Made(Provider.Claude, "a"), Made(Provider.Claude, "b", 2), Made(Provider.ChatGpt, "c", 3));
        Hiding(one, two, other);
        // A letter where two apps have the same number.
        Assert.Equal(["1", "2", "G"], MainModel.MarksOf([Row(one), Row(two), Row(other)]));
        // The initials of the app’s own account are out of sight too.
        Assert.Equal(["C", "1", "G"], MainModel.MarksOf([Row(Account.Default(Provider.Claude) with { Initials = "NW" }), Row(one), Row(Account.Default(Provider.ChatGpt))]));
        // Whatever is chosen, a number is that of the account itself, and no two marks are the same.
        AccountRow[] all = [.. new[] { Account.Default(Provider.Claude), one, two, Made(Provider.Claude, "d", 4), Account.Default(Provider.ChatGpt), other, Made(Provider.ChatGpt, "e", 5), Account.Default(Provider.Antigravity), Made(Provider.Antigravity, "f", 6), Made(Provider.Antigravity, "g", 7) }.Select(Row)];
        for (var chosen = 1; chosen < 1 << all.Length; chosen++)
        {
            var some = all.Where((_, i) => (chosen >> i & 1) == 1).ToList();
            if (some.Count > MainModel.MostTrayIcons) continue;
            var marks = MainModel.MarksOf(some);
            Assert.Equal(some.Count, marks.Distinct().Count());
            Assert.All(some.Zip(marks), m => Assert.True(!char.IsDigit(m.Second[0]) || m.Second == m.First.Letter && !m.First.Account.IsDefault));
        }
    }

    [Fact]
    public void That_a_browser_opened_is_said_also_when_an_account_is_called_like_it() => OnWindowThread(async () =>
    {
        var (model, _) = await OpenFrame(Planted("Edge"), before: HiddenNames.Follow);
        var row = model.Rows.First(r => r.RealName == "Edge");
        model.HideNames = true;
        Assert.Null(await model.OpenBrowserAsync(row));
        Assert.StartsWith("Opened ", row.Opened);
        Assert.EndsWith(" in Microsoft Edge.", row.Opened);
        model.HideNames = false;
    });

    [Fact]
    public void Why_a_terminal_did_not_open_loses_the_names_when_they_are_hidden_later() => OnWindowThread(async () =>
    {
        var backend = Planted();
        var (model, _) = await OpenFrame(backend, before: HiddenNames.Follow);
        var row = model.Rows.First(r => r.RealName == Name);
        foreach (var folder in new[] { $@"C:\Projects\{Name}", $@"C:\Projects\my{Name}site" })
        {
            backend.TerminalProblem = new GraftException($"{folder} is missing.");
            await model.OpenTerminalAsync(row);
            Assert.Equal($"{folder} is missing.", row.Opened);
            model.HideNames = true;
            Assert.All([row.Opened, row.Answer, row.ReadNote], t => Assert.DoesNotContain(Name, t));
            Assert.NotEmpty(row.Opened);
            model.HideNames = false;
            Assert.Equal($"{folder} is missing.", row.Opened);
        }
        // Said as an error, as nothing was opened.
        model.HideNames = true;
        Assert.Equal("The terminal couldn’t be opened.", row.Opened);
        backend.TerminalProblem = null;
        await model.OpenTerminalAsync(row);
        Assert.Equal("Opened a terminal.", row.Opened);
        model.HideNames = false;
    });

    [Fact]
    public void A_shortcut_names_nobody_while_names_are_hidden()
    {
        var problem = new GraftException("There is no Claude account called “zebra” any more.");
        Assert.DoesNotContain(Name, Program.WhyNotOpened(problem, Provider.Claude, Name, hides: true));
        Assert.Contains(Name, Program.WhyNotOpened(problem, Provider.Claude, Name, hides: false));
        Assert.Contains($"“{Name}”", Program.WhyNotOpened(new InvalidOperationException(), Provider.Claude, Name, hides: false));
    }

    [Fact]
    public void An_account_that_is_called_like_a_button_garbles_nothing() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted("open"), before: HiddenNames.Follow);
        List<string> Buttons() => Inside<Button>(window).Where(b => b.IsVisible).Select(b => $"{b.Content}").Where(t => t.Contains("pen")).Distinct().ToList();
        var before = Buttons();
        Assert.NotEmpty(before);
        model.HideNames = true;
        await Settle(window);
        Assert.Equal(before, Buttons());
        window.Close();
    });
}
