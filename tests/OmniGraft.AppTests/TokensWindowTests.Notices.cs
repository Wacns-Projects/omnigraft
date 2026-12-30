using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    private static async Task<(MainModel Model, PastNoticesDialog Dialog)> OpenPast(DemoBackend? backend = null)
    {
        var model = new MainModel(backend ?? new DemoBackend());
        await model.LoadAsync();
        await model.RefreshAsync();
        var dialog = new PastNoticesDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Show();
        await dialog.Ready;
        await Settle(dialog);
        return (model, dialog);
    }

    private static PastNoticeRow RowOf(PastNoticesDialog dialog, Func<PastNoticeRow, bool> which) => dialog.List.Items.Cast<PastNoticeRow>().First(which);

    [Fact]
    public void A_past_notification_leads_with_Enter_and_the_list_closes_first() => OnWindowThread(async () =>
    {
        var (_, dialog) = await OpenPast();
        Assert.True(dialog.List.IsKeyboardFocusWithin);
        Assert.Equal(0, dialog.List.SelectedIndex);
        await Type(dialog, Key.Enter);
        await Settle(dialog);
        Assert.False(dialog.IsVisible);
        Assert.NotNull(dialog.Chosen);
    });

    [Fact]
    public void One_whose_account_is_gone_says_so_beside_it_and_the_list_stays() => OnWindowThread(async () =>
    {
        var (_, dialog) = await OpenPast();
        var row = RowOf(dialog, r => r.Text.StartsWith(PastNoticesModel.Removed));
        List<string> heard = [];
        void Hear(string text) => heard.Add(text);
        MainWindow.Told += Hear;
        try { await dialog.LeadAsync(row); }
        finally { MainWindow.Told -= Hear; }
        Assert.True(dialog.IsVisible);
        Assert.Null(dialog.Chosen);
        Assert.Equal((row.Answer, "This account isn’t in the list of accounts any more."), (Assert.Single(heard), row.Answer));
        dialog.Close();
    });

    [Fact]
    public void The_list_is_cleared_only_after_a_yes() => OnWindowThread(async () =>
    {
        var (model, dialog) = await OpenPast();
        List<string> asked = [];
        var answer = false;
        dialog.Confirm = text => { asked.Add(text); return answer; };
        var many = dialog.List.Items.Count;
        dialog.ClearButton.RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.Equal(many, (await model.LoadNoticesAsync()).Notices.Count);
        Assert.Contains($"all {many} notifications", Assert.Single(asked));
        answer = true;
        dialog.ClearButton.RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.Empty((await model.LoadNoticesAsync()).Notices);
        await Until(dialog, () => dialog.CloseButton.IsKeyboardFocused);
        Assert.Equal((false, true, "No notifications yet"), (dialog.ClearButton.IsEnabled, dialog.CloseButton.IsKeyboardFocused, dialog.EmptyTitle.Text));
        dialog.Close();
    });

    [Fact]
    public void One_that_comes_while_the_list_is_open_is_added_and_the_chosen_one_stays() => OnWindowThread(async () =>
    {
        var (model, dialog) = await OpenPast();
        dialog.List.SelectedIndex = 2;
        var (chosen, many) = (((PastNoticeRow)dialog.List.SelectedItem).Notice.Id, dialog.List.Items.Count);
        await Comes(model, dialog);
        Assert.Equal((many + 1, 3, chosen), (dialog.List.Items.Count, dialog.List.SelectedIndex, ((PastNoticeRow)dialog.List.SelectedItem).Notice.Id));
        dialog.Close();
    });

    private static async Task Comes(MainModel model, PastNoticesDialog dialog)
    {
        var many = dialog.List.Items.Count;
        model.MayTellOfUpdate(Provider.Claude);
        for (var i = 0; dialog.List.Items.Count == many; i++) { Assert.True(i < 1000); await Task.Delay(5); }
        await Settle(dialog);
    }

    [Fact]
    public void What_is_being_read_stays_where_it_is_when_one_comes() => OnWindowThread(async () =>
    {
        var (model, dialog) = await OpenPast();
        dialog.Height = dialog.MinHeight;
        await Settle(dialog);
        var gone = RowOf(dialog, r => r.Text.StartsWith(PastNoticesModel.Removed)).Notice.Id;
        await dialog.LeadAsync(RowOf(dialog, r => r.Notice.Id == gone));
        var scroller = Inside<ScrollViewer>(dialog.List).First();
        // As with the wheel, which doesn't choose another row. The first is still the chosen one.
        Assert.Equal(0, dialog.List.SelectedIndex);
        Assert.True(dialog.List.IsKeyboardFocusWithin);
        Assert.True(scroller.ScrollableHeight > 0 && scroller.VerticalOffset > 50, $"{scroller.VerticalOffset} of {scroller.ScrollableHeight}");
        double Top() => ((ListBoxItem)dialog.List.ItemContainerGenerator.ContainerFromItem(RowOf(dialog, r => r.Notice.Id == gone))).TranslatePoint(new(), dialog.List).Y;
        var top = Top();
        for (var i = 0; i < 8; i++)
        {
            await Comes(model, dialog);
            Assert.Equal(top, Top(), 1.5);
        }
        Assert.Equal("This account isn’t in the list of accounts any more.", RowOf(dialog, r => r.Notice.Id == gone).Answer);
        dialog.Close();
    });

    [Fact]
    public void An_answer_right_after_the_list_opened_stays_in_sight() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var dialog = new PastNoticesDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Height = dialog.MinHeight;
        dialog.Show();
        await dialog.Ready;
        var row = RowOf(dialog, r => r.Text.StartsWith(PastNoticesModel.Removed));
        await dialog.LeadAsync(row);
        await Settle(dialog);
        Assert.True(Inside<ScrollViewer>(dialog.List).First().VerticalOffset > 50);
        dialog.Close();
    });

    [Fact]
    public void An_answer_that_comes_after_the_list_was_read_again_stands_in_the_row_on_screen() => OnWindowThread(async () =>
    {
        var (model, dialog) = await OpenPast();
        var old = RowOf(dialog, r => r.Text.StartsWith(PastNoticesModel.Removed));
        await Comes(model, dialog);
        await dialog.LeadAsync(old);
        Assert.NotEqual("", RowOf(dialog, r => r.Notice.Id == old.Notice.Id).Answer);
        dialog.Close();
    });

    [Fact]
    public void One_that_comes_while_the_question_is_open_isnt_deleted() => OnWindowThread(async () =>
    {
        var (model, dialog) = await OpenPast();
        dialog.Confirm = _ => { model.MayTellOfUpdate(Provider.Claude); return true; };
        List<string> heard = [];
        void Hear(string text) => heard.Add(text);
        MainWindow.Told += Hear;
        try
        {
            dialog.ClearButton.RaiseEvent(new(ButtonBase.ClickEvent));
            for (var i = 0; heard.Count == 0; i++) { Assert.True(i < 1000); await Task.Delay(5); }
        }
        finally { MainWindow.Told -= Hear; }
        Assert.Equal("Claude was updated", Assert.Single((await model.LoadNoticesAsync()).Notices).Title);
        Assert.Equal("Deleted. 1 notification has come since.", Assert.Single(heard));
        Assert.Single(dialog.List.Items);
        dialog.Close();
    });

    [Fact]
    public void A_notification_with_hidden_details_shows_them_in_the_window_after_a_click() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var panel = new TrayPanel(model, () => { });
        List<string> done = [];
        List<(string, string, string)> popped = [];
        using (var tray = new Tray(model, () => done.Add("show"), panel, () => { }) { Pop = (title, text, sound) => popped.Add((title, text, sound)) })
        {
            tray.Tell("Claude usage is low", "work: 4% left", "", () => done.Add("go"), Undetailed.Account);
            tray.Follow();
            Assert.Equal((("Claude usage is low", "work: 4% left", ""), ""), (popped[^1], model.Message));
            Assert.Equal(["go"], done);
            // Also for a bundle, and without the list.
            (model.HideDetails, model.KeepNotices) = (true, false);
            tray.Tell("In your quiet hours", "At 9:00: Claude usage is low.\nAt 9:10: An agent waits.", "", () => done.Add("go"));
            Assert.Equal(("OmniGraft", Undetailed.Any, ""), popped[^1]);
            Assert.Equal("", model.Message);
            tray.Follow();
            Assert.Equal((2, true), (done.Count, model.Message.EndsWith(": In your quiet hours\nAt 9:00: Claude usage is low.\nAt 9:10: An agent waits.")));
            // Without a place of its own, the window is shown first.
            tray.Tell("OmniGraft", "Something else", undetailed: Undetailed.Any);
            tray.Follow();
            Assert.Equal(("show", true), (done[^1], model.Message.EndsWith(": Something else")));
            Assert.DoesNotContain("quiet hours", model.Message);
            // Two that look the same: a click on either shows both.
            tray.Tell("Claude usage is low", "work: 4% left", "", null, Undetailed.Account);
            tray.Tell("ChatGPT limit used up", "research: 5-hour limit", "", null, Undetailed.Account);
            tray.Follow();
            Assert.Matches("research(.|\n)*work", model.Message);
        }
        panel.Close();
    });

    [Fact]
    public void What_was_left_out_is_read_out_once_the_keyboard_is_on_the_page() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        await Idle(window);
        List<string> order = [];
        void Hear(System.Windows.UIElement text) { if (text == window.MessageText) order.Add("read"); }
        void HearTold(string text) => order.Add(text);
        window.PreviewGotKeyboardFocus += (_, _) => order.Add("moved");
        MainWindow.Announced += Hear;
        MainWindow.Told += HearTold;
        try
        {
            for (var i = 0; i < 20; i++) model.Withhold("Claude usage is low", $"work: {i}% left.");
            window.GoTo(Place.Settings);
            model.SayWithheld();
            // Such as a page that takes the keyboard a moment later.
            _ = window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => window.Menu.Focus());
            await Idle(window);
            Assert.Equal(["moved", "read"], order.Distinct());
            Assert.Equal("read", order[^1]);
            // It can be scrolled with the keys, and leaves room for the page.
            Assert.True(window.MessageScroller is { Focusable: true, ScrollableHeight: > 0, ActualHeight: <= 168 });
            // The bar is drawn over what it scrolls, so the text must leave room for it.
            Assert.True(window.MessageScroller.ViewportWidth - window.MessageText.ActualWidth >= 16);
            // The next ones are seen from their start, also after somebody read the last ones to the end.
            window.MessageScroller.ScrollToEnd();
            await Idle(window);
            Assert.True(window.MessageScroller.VerticalOffset > 0);
            for (var i = 0; i < 20; i++) model.Withhold("ChatGPT usage is low", $"work: {i}% left.");
            model.SayWithheld();
            await Idle(window);
            Assert.Equal(0, window.MessageScroller.VerticalOffset);
            order.Clear();
            model.Say("");
            model.ClaudeUpdates.Show(DemoBackend.Newest, [], [model.AllRows.First(r => r is { Provider: Provider.Claude, IsExtra: true }).Account], null);
            await Idle(window);
            order.Clear();
            model.Withhold(Undetailed.Title, model.ClaudeUpdates.Text);
            model.SayWithheld();
            await Idle(window);
            // It stands on the page already.
            Assert.Equal(("", model.ClaudeUpdates.Text), (model.Message, Assert.Single(order)));
        }
        finally { MainWindow.Announced -= Hear; MainWindow.Told -= HearTold; }
        window.Close();
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_choice_in_the_list_goes_before_a_notification_that_was_clicked_earlier(bool chooses) => OnWindowThread(async () =>
    {
        var model = await Demo();
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        await Idle(window);
        window.GoTo(Place.Settings);
        Exception? problem = null;
        _ = window.Dispatcher.BeginInvoke(async () =>
        {
            var dialog = window.OwnedWindows.OfType<PastNoticesDialog>().Single();
            try
            {
                await dialog.Ready;
                window.ShowAgents();
                if (chooses) await dialog.LeadAsync(RowOf(dialog, r => r.Notice.Kind == NoticeKind.Budget));
            }
            catch (Exception e) { problem = e; }
            finally { if (dialog.IsVisible) dialog.Close(); }
        });
        window.ShowNotices();
        await Settle(window);
        Assert.Null(problem);
        Assert.Equal(chooses ? Place.Usage : Place.Agents, ((MenuPlace)window.Menu.SelectedItem).Place);
        // The next one leads there as ever.
        window.ShowAgents();
        Assert.IsType<AgentsPage>(window.Page);
        window.Close();
    });

    [Fact]
    public void Clearing_takes_also_what_the_list_leaves_out() => OnWindowThread(async () =>
    {
        var backend = new DemoBackend { HasOnlyOldNotices = true };
        var (model, dialog) = await OpenPast(backend);
        Assert.Equal((2, true), ((await model.LoadNoticesAsync()).LeftOut.Count, dialog.ClearButton.IsEnabled));
        dialog.Confirm = _ => true;
        dialog.ClearButton.RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(dialog, () => !dialog.ClearButton.IsEnabled);
        Assert.Empty((await model.LoadNoticesAsync()).LeftOut);
        dialog.Close();
    });

    [Fact]
    public void Notifications_in_Settings_are_grouped_by_question_and_nothing_is_missing() => OnWindowThread(async () =>
    {
        var (window, page, model) = await Settings();
        page.Choose(page.Notifications);
        await Idle(window);
        var cards = Inside<SettingCard>(page.Notifications).ToList();
        Assert.Equal(["About limits", "Which apps", "When they come", "How they look and sound", "Past notifications", "More"], cards.Select(c => c.Heading));
        Assert.Equal([10, 3, 3, 3, 2, 3], cards.Select(c => c.Items.OfType<UIElement>().Count(l => l.Visibility == Visibility.Visible)));
        // Each note is short, and what it says about the line stands alone in the search.
        Assert.All(cards, c => Assert.InRange(c.Note.Split(". ").Length, 1, 2));
        Assert.Equal("When they come", page.Find("quiet hours")[0].Setting.Heading);
        foreach (var (typed, name) in new[] { ("mute", "Tell me about Claude"), ("share screen", "Hide details in notifications"), ("do not disturb", "Hold notifications back in quiet hours"), ("in front", "Hold limit notifications back while I use OmniGraft"), ("program", "Run a program on a limit event"), ("history", "Look back at notifications") })
            Assert.True(page.Find(typed).Any(f => f.Setting.Name == name), $"{typed}: {string.Join(", ", page.Find(typed).Select(f => f.Setting.Name))}");
        // Every choice still changes what it changed before.
        void Click(string name) => ((CheckBox)Inside<SettingLine>(page.Notifications).Single(l => l.Text.Replace("_", "") == name).Named!).IsChecked ^= true;
        var s = model.Settings;
        foreach (var (name, value) in new (string, Func<bool>)[]
        {
            ("Tell me when a limit is used up", () => s.AlertWhenUsedUp), ("Tell me when an account can be used again", () => s.AlertWhenBack), ("Tell me when I use a limit too fast", () => s.AlertWhenTooFast),
            ("Tell me when much is left shortly before a reset", () => s.AlertWhenMuchLeft), ("Tell me 2 days before a saved reset of ChatGPT expires", () => s.AlertBeforeExpiry), ("Tell me 3 days before a sign-in to Claude Code ends", () => s.AlertBeforeSignInEnds),
            ("Tell me when a limit resets before its time", () => s.AlertWhenResetEarly), ("Tell me when one percent of a limit seems to buy less or more", () => s.AlertWhenWorthChanges),
            ("Tell me about Claude", () => s.MutedApps.Contains(Provider.Claude)), ("Tell me about ChatGPT", () => s.MutedApps.Contains(Provider.ChatGpt)), ("Tell me about Antigravity", () => s.MutedApps.Contains(Provider.Antigravity)),
            ("Hold notifications back in quiet hours", () => s.QuietAtNight), ("Hold limit notifications back while I use OmniGraft", () => s.QuietInFront), ("Hide details in notifications", () => s.HideDetails),
            ("Mute every sound of OmniGraft", () => s.MuteSounds), ("Keep a list of notifications", () => s.KeepNotices),
        })
        {
            var before = value();
            Click(name);
            Assert.True(value() != before, name);
        }
        window.Close();
    });

    [Fact]
    public void What_an_update_closed_stands_over_the_list_while_Claude_is_hidden() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        await Idle(window);
        var note = Inside<AppUpdateNote>(window.Accounts.UpdateOnTop).Single(n => n.DataContext == model.ClaudeUpdates);
        model.Show(Provider.Claude, false);
        await Idle(window);
        Assert.False(note.IsVisible);
        List<System.Windows.UIElement> heard = [];
        void Hear(System.Windows.UIElement text) => heard.Add(text);
        MainWindow.Announced += Hear;
        try
        {
            model.ClaudeUpdates.Show(DemoBackend.Newest, [], [model.AllRows.First(r => r is { Provider: Provider.Claude, IsExtra: true }).Account], null);
            await Idle(window);
        }
        finally { MainWindow.Announced -= Hear; }
        Assert.True(note.IsVisible && note.AgainButton.IsVisible);
        Assert.Equal([note.Said], heard);
        model.Show(Provider.Claude, true);
        await Idle(window);
        Assert.False(note.IsVisible);
        Assert.Single(Inside<AppUpdateNote>(window.Accounts), n => n.Said.IsVisible);
        window.Close();
    });

    [Theory]
    [InlineData("KimiSwitch", Provider.Kimi, true)]
    [InlineData("KimiSwitch", Provider.Kimi, false)]
    [InlineData("GrokSwitch", Provider.Grok, true)]
    [InlineData("GrokSwitch", Provider.Grok, false)]
    public void Kimi_and_Grok_have_a_switch_of_their_own_only_where_they_are(string name, Provider app, bool isHere) => OnWindowThread(async () =>
    {
        var model = new MainModel(new FakeBackend { KimiGrok = isHere }, () => AppTests.Now);
        await model.LoadAsync();
        var page = new SettingsPage(model);
        var window = new PageWindow(page) { Left = -20_000, Top = 0, Width = 1000, Height = 700, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        page.Choose(page.Notifications);
        await Idle(window);
        var its = Assert.IsType<CheckBox>(page.FindName(name));
        Assert.Equal((isHere, true), (its.IsVisible, its.IsChecked));
        its.IsChecked = false;
        Assert.Equal([app], model.Settings.MutedApps);
        window.Close();
    });

    /// Such as with the extension of an editor alone. Its sessions are told of, so they can be muted.
    [Theory]
    [InlineData(Provider.Kimi), InlineData(Provider.Grok)]
    public async Task An_app_without_its_command_can_be_muted_when_it_has_sessions(Provider app)
    {
        var model = new MainModel(new FakeBackend { Chats = { app } }, () => AppTests.Now);
        await model.LoadAsync();
        Assert.Equal((app == Provider.Kimi, app == Provider.Grok), (model.HasKimi, model.HasGrok));
    }

    [Fact]
    public void Only_a_session_that_the_app_can_end_can_be_stopped_in_the_demo()
    {
        var demo = new DemoBackend { HasNewer = true };
        var agents = demo.Agents(demo.Accounts(), default);
        Assert.Contains(agents, a => a.Home.Provider == Provider.Grok);
        Assert.All(agents, a => Assert.Equal(a.Home.Provider is Provider.Claude or Provider.Kimi, a.Process > 0));
    }

    [Fact]
    public void Apps_are_muted_in_Settings_and_the_levels_say_that_they_dont_count() => OnWindowThread(async () =>
    {
        var (window, page, model) = await Settings();
        page.Choose(page.Notifications);
        await Idle(window);
        Assert.Equal("", model.MutedNote);
        Assert.Equal(model.MutingNote, page.AppsCard.Note);
        ((CheckBox)page.FindName("ChatGptSwitch")).IsChecked = false;
        ((CheckBox)page.FindName("DetailsSwitch")).IsChecked = true;
        ((CheckBox)page.FindName("PastSwitch")).IsChecked = false;
        Assert.Equal([Provider.ChatGpt], model.Settings.MutedApps);
        Assert.Equal((true, false), (model.Settings.HideDetails, model.Settings.KeepNotices));
        Assert.Contains("lost", page.AppsCard.Note);
        var levels = new LevelsDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        levels.Show();
        await Idle(levels);
        Assert.StartsWith("ChatGPT is muted in Settings", levels.Muted.Text);
        Assert.True(levels.Muted.IsVisible);
        levels.Close();
        window.Close();
    });

    [Fact]
    public void What_is_held_back_and_what_was_not_saved_is_read_out_in_Settings_once() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var (window, page, model) = await SettingsOf(backend, p => p.Notifications);
        async Task<string[]> Said(Action change) => [.. (await Heard(async () => { change(); await Idle(window); })).Cast<TextBlock>().Select(t => t.Name)];
        model.IsInFront = () => true;
        model.QuietInFront = true;
        void Hold() { model.Quiet.Hold("Claude usage is low", "work: 4% left.", keep: false, aboutLimit: true); model.TellHeld(); }
        Assert.Equal(["FrontState"], await Said(Hold));
        Assert.StartsWith("1 notification is held back until", await Newest(window));
        // It looks again every few seconds.
        Assert.Empty(await Said(model.TellHeld));
        Assert.Empty(await Said(() => model.HideNames = true));
        Assert.StartsWith("1 notification is held back until", await Newest(window));
        (model.QuietFrom, model.QuietTo) = (0, 0);
        await Idle(window);
        Assert.Equal(["QuietState"], await Said(() => model.QuietAtNight = true));
        Assert.StartsWith("Choose two different times", await Newest(window));
        backend.NoticesProblem = new GraftException("The disk is full.");
        var agent = new Agent(backend.Accounts().First(a => a.Name == "work"), "a", AgentState.Waiting, null);
        // Saving is in turn, so after a read that came later, the answer is there.
        async Task<string[]> Failed() => [.. (await Heard(async () =>
        {
            model.MayTell("An agent waits", "", [agent]);
            await Assert.ThrowsAsync<GraftException>(model.LoadNoticesAsync);
            await Idle(window);
        })).Cast<TextBlock>().Select(t => t.Name)];
        Assert.Equal(["NoticesProblem"], await Failed());
        Assert.Equal("The disk is full.", await Newest(window));
        // The next one fails in the same way.
        Assert.Empty(await Failed());
        Assert.Empty(await Said(() => model.HideNames = false));
        Assert.Equal("The disk is full.", await Newest(window));
        // Another category is on screen.
        page.Choose(page.Look);
        await Idle(window);
        Assert.Empty(await Said(Hold));
        window.Close();
    });
}
