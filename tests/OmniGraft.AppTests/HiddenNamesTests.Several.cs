using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

/// Several accounts while names are hidden, and the questions about them.
public sealed partial class HiddenNamesTests
{
    [Fact]
    public void Several_accounts_are_counted_and_not_named() => OnWindowThread(async () =>
    {
        var backend = Planted();
        backend.Lingers.Add(Name);
        backend.Open.Add(Name);
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        var page = window.Accounts;
        model.Several.Wait = () => Task.CompletedTask;
        var questions = new List<string>();
        QuestionBox.Show = (_, text, _, _, _) => { questions.Add(text); return MessageBoxResult.OK; };
        page.ShowSeveral([.. model.Rows], opens: true);
        await Settle(window);
        void Do(string label) => Press(page.SeveralPane.Buttons.Single(b => ((SeveralLine)b.DataContext).Action.Label == label));
        Do("Restart…");
        await Until(window, () => model.Several.IsIdle && questions.Count > 0);
        await Settle(window);
        Assert.Contains(Name, model.Several.Newest);
        model.HideNames = true;
        await Settle(window);
        // What was said before is written anew.
        Assert.Contains("still open", model.Several.Newest);
        Assert.Empty(Leaks(Words(window)));
        page.ShowSeveral([.. model.Rows], opens: true);
        await Settle(window);
        questions.Clear();
        var open = model.Rows.Where(r => r.CanQuit).ToList();
        Assert.Empty(Leaks([SeveralWork.Question([.. open, .. open], true, 1, [])]));
        Assert.Contains("ChatGPT: 2", SeveralWork.Question([.. open, .. open], true, 1, []));
        // Tags and the real names are shown only after a yes.
        var asked = 0;
        HiddenNames.Confirm = (_, _) => { asked++; return false; };
        Do("Colour and tags…");
        Do("Remove…");
        Assert.Equal((2, 0), (asked, questions.Count));
        window.Close();
    });

    [Fact]
    public void Removing_several_names_them_and_leaves_open_ones() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Open = { "work" } };
        var gone = new List<string>();
        backend.Removing = a => gone.Add(a.Name);
        var (model, window) = await OpenFrame(backend);
        var page = window.Accounts;
        page.ShowSeveral([.. model.Rows], opens: true);
        await Settle(window);
        var (question, answer) = ("", MessageBoxResult.Cancel);
        QuestionBox.Show = (_, text, _, _, _) => { question = text; return answer; };
        void Remove() => Press(page.SeveralPane.Buttons.Single(b => ((SeveralLine)b.DataContext).Action.Label == "Remove…"));
        Remove();
        Assert.Contains("Claude: new", question);
        Assert.Contains("Still open, so not removed:\nClaude: work", question);
        Assert.Empty(gone);
        answer = MessageBoxResult.OK;
        Remove();
        await Until(window, () => model.Several.IsIdle && gone.Count > 0);
        Assert.DoesNotContain("work", gone);
        Assert.Contains("new", gone);
        window.Close();
    });

    [Fact]
    public void All_open_accounts_are_closed_from_the_palette_also_those_a_search_leaves_out() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Open = { "work", "new" } };
        var (model, window) = await OpenFrame(backend);
        model.Search = "nothing like this";
        var (question, answer) = ("", MessageBoxResult.Cancel);
        QuestionBox.Show = (_, text, _, _, _) => { question = text; return answer; };
        void Go() => new PaletteLines(window, model).For("close all open").Lines.First(l => l.Name == "Close all open accounts…").Go();
        Go();
        await Until(window, () => model.Several.IsIdle && question.Length > 0);
        Assert.StartsWith("Close 2 accounts?\n\nClaude: work, new", question);
        Assert.Empty(backend.Closing);
        answer = MessageBoxResult.OK;
        Go();
        await Until(window, () => model.Several.IsIdle && backend.Closing.Count > 0);
        Assert.Equal(["work", "new"], backend.Closing);
        Assert.Equal("Closed 2 accounts.", model.Several.Newest);
        Assert.True(window.Accounts.IsPicking);
        // Nothing is left to close.
        Assert.DoesNotContain(new PaletteLines(window, model).For("close all open").Lines, l => l.Name == "Close all open accounts…");
        window.Close();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_header_has_room_for_all_its_buttons(bool hides) => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(before: HiddenNames.Follow);
        var page = window.Accounts;
        model.HideNames = hides;
        await Settle(window);
        Assert.Equal(hides, page.NamesButton.IsVisible);
        foreach (var width in new[] { 368.0, 390, 420, 440, 560, 1000 })
        {
            await Widen(window, width);
            var right = page.AddButton.TranslatePoint(new(page.AddButton.ActualWidth, 0), page).X;
            // Buttons are smaller without the theme of the app, so that the words would be cut off can't be seen here.
            Assert.Equal(width >= (hides ? 435 : 380), page.AddWords.IsVisible);
            Assert.Equal(!page.AddWords.IsVisible, page.AddIcon.IsVisible);
            Assert.Equal("Add account", AutomationProperties.GetName(page.AddButton));
            Assert.True(right <= width - 23 && page.HeaderButtons.DesiredSize.Width <= page.HeaderButtons.ActualWidth + 1, $"{width}: {right}");
            Assert.True(page.Heading.TranslatePoint(new(page.Heading.ActualWidth, 0), page).X <= page.HeaderButtons.TranslatePoint(new(), page).X, $"{width}: the title");
        }
        window.Close();
    });

    private static async Task<List<string>> HeardIn(Window window, Func<Task> does)
    {
        var heard = new List<string>();
        // Windows of other tests have threads of their own.
        void Hear(UIElement text) { if (text.Dispatcher == window.Dispatcher && text is TextBlock its) heard.Add(its.Text); }
        MainWindow.Announced += Hear;
        try { await does(); await Settle(window); await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle); }
        finally { MainWindow.Announced -= Hear; }
        return heard;
    }

    [Fact]
    public void What_came_of_it_is_read_out_once() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Open = { "work" } };
        backend.Launching = a => { backend.Open.Add(a.Name); backend.Windowless.Remove(a.Name); };
        var (model, window) = await OpenFrame(backend);
        var (page, work) = (window.Accounts, model.Rows.Single(r => r.Name == "work"));
        model.Several.Wait = () => Task.CompletedTask;
        QuestionBox.Show = (_, _, _, _, _) => MessageBoxResult.OK;
        page.ShowSeveral([.. model.Rows], opens: true);
        await Settle(window);
        var heard = await HeardIn(window, () => model.Several.RefreshAsync(page.Picked));
        Assert.StartsWith("Refreshed ", Assert.Single(heard));
        page.ShowSeveral([work], opens: true);
        await Settle(window);
        heard = await HeardIn(window, async () => { Press(page.SeveralPane.Buttons.Single(b => ((SeveralLine)b.DataContext).Action.Label == "Restart…")); await Until(window, () => model.Several.IsIdle); });
        Assert.Equal(["Restarted 1 account."], heard);
        // From its details, it stands with the account.
        page.Choose(work);
        await Settle(window);
        heard = await HeardIn(window, async () => { page.Actions.Single(a => a.Label(work) == "Restart…").Do(work); await Until(window, () => model.Several.IsIdle); });
        Assert.Single(heard, h => h.StartsWith("Restarted "));
        Assert.DoesNotContain(heard, h => h.Contains("1 account"));
        Assert.Equal("", model.Message);
        window.Close();
    });

    [Fact]
    public void Of_answers_that_follow_at_once_only_the_last_is_read_out() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(new FakeBackend());
        var work = model.Rows.Single(r => r.Name == "work");
        Assert.Equal(["Restarted."], await HeardIn(window, () => { foreach (var text in new[] { "Looking…", "Restarting…", "Restarted." }) work.Opened = text; return Task.CompletedTask; }));
        window.Close();
    });

    [Fact]
    public void One_account_is_closed_with_the_same_question_and_a_second_press_asks_nothing() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Open = { "work", "new" } };
        var (model, window) = await OpenFrame(backend);
        var (page, work, other) = (window.Accounts, model.Rows.Single(r => r.Name == "work"), model.Rows.Single(r => r.Name == "new"));
        var questions = new List<string>();
        QuestionBox.Show = (_, text, _, _, _) => { questions.Add(text); return MessageBoxResult.OK; };
        var goes = new TaskCompletionSource();
        backend.Sessions = _ => { goes.Task.Wait(); return [new(work.Account, "a", AgentState.Working, null)]; };
        page.Choose(work);
        var close = page.Actions.Single(a => a.Label(work) == "_Close…");
        close.Do(work);
        Assert.Equal("Looking for agents at work…", work.Opened);
        close.Do(work);
        Assert.Equal("Looking for agents at work…", work.Opened);
        close.Do(other);
        Assert.Contains("other accounts", other.Opened);
        goes.SetResult();
        await Until(window, () => model.Several.IsIdle);
        Assert.Equal(SeveralWork.Question([work], false, 1, []), Assert.Single(questions));
        Assert.Contains("1 agent is at work", questions[0]);
        Assert.Equal(["work"], backend.Closing);
        window.Close();
    });

    [Fact]
    public void One_that_fails_and_leaves_the_list_is_told_above_the_pages() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Open = { "work", "new" }, Launching = _ => throw new GraftException("The app is gone.") };
        var (model, window) = await OpenFrame(backend);
        model.Several.Wait = () => Task.CompletedTask;
        QuestionBox.Show = (_, _, _, _, _) => MessageBoxResult.OK;
        var (page, work, other) = (window.Accounts, model.Rows.Single(r => r.Name == "work"), model.Rows.Single(r => r.Name == "new"));
        model.Filter = Filter.Open;
        await Settle(window);
        page.Choose(other);
        page.Actions.Single(a => a.Label(other) == "_Close…").Do(other);
        await Until(window, () => model.Several.IsIdle);
        // It went from the list of open ones, which is what was wanted.
        Assert.Equal((null, ""), (page.Chosen, model.Message));
        page.Choose(work);
        page.Actions.Single(a => a.Label(work) == "Restart…").Do(work);
        await Until(window, () => model.Several.IsIdle);
        Assert.Null(page.Chosen);
        Assert.Equal(("Restarted 0 of 1 account.\nClaude account work: it was closed. The app is gone.", true), (model.Message, model.MessageIsError));
        // It stays, whatever is done next, also when the names are written anew.
        model.Filter = Filter.All;
        page.Pick(work);
        await model.Several.RefreshAsync(page.Picked);
        page.Pick(other);
        (model.HideNames, model.HideNames) = (true, false);
        Assert.StartsWith("Restarted 0 of 1 account.", model.Message);
        window.Close();
    });

    [Fact]
    public void All_open_accounts_are_also_those_of_hidden_apps() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Antigravity = true, Open = { "work", "agy" } };
        var (model, window) = await OpenFrame(backend);
        model.Show(Provider.Antigravity, false);
        await Settle(window);
        Assert.DoesNotContain(model.Rows, r => r.Name == "agy");
        var question = "";
        QuestionBox.Show = (_, text, _, _, _) => { question = text; return MessageBoxResult.OK; };
        window.Accounts.StartPicking();
        await Settle(window);
        Assert.Equal(["work", "agy"], ((SeveralLine)window.Accounts.SeveralPane.Buttons.Single(b => ((SeveralLine)b.DataContext).Action.Label == "Close…").DataContext).Rows.Select(r => r.Name));
        new PaletteLines(window, model).For("close all open").Lines.First(l => l.Name == "Close all open accounts…").Go();
        await Until(window, () => model.Several.IsIdle && question.Length > 0);
        Assert.StartsWith("Close 2 accounts?\n\nClaude: work\nAntigravity: agy", question);
        Assert.Equal(["work", "agy"], backend.Closing);
        // With only that one open, it is there too.
        backend.Open.Add("agy");
        await model.PollAsync();
        Assert.Contains(new PaletteLines(window, model).For("close all open").Lines, l => l.Name == "Close all open accounts…");
        window.Close();
    });

    [Theory]
    // Beside the list, and in the bar under it, which has room for the first line only.
    [InlineData(1200)]
    [InlineData(800)]
    public void What_came_of_it_is_copied_with_the_reasons_and_without_names(int width) => OnWindowThread(async () =>
    {
        var backend = Planted();
        backend.Lingers.Add(Name);
        backend.Open.Add(Name);
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        var page = window.Accounts;
        model.Several.Wait = () => Task.CompletedTask;
        QuestionBox.Show = (_, _, _, _, _) => MessageBoxResult.OK;
        await Widen(window, width);
        // An older message, which is never the newest.
        model.Say("An older message.");
        await Settle(window);
        var row = model.Rows.Single(r => r.RealName == Name);
        page.ShowSeveral([row], opens: false);
        await Settle(window);
        await model.Several.EndAsync([row], true, _ => true);
        await Settle(window);
        var bar = width < 920;
        Assert.Equal((bar, !bar), (page.PickAnswer.IsVisible, page.SeveralPane.IsVisible));
        TextBlock Shown() => bar ? page.PickAnswer : page.SeveralPane.Answer!;
        async Task Check()
        {
            var wanted = $"Restarted 0 of 1 account.\n{row.FullName}: ";
            Assert.StartsWith(wanted, await Newest(window));
            Assert.Contains("still open", messagesCopied![^1]);
            Assert.Equal(bar, Shown().Text.EndsWith("See Actions."));
            // The same from the menu.
            Assert.True(RightClick(Shown()));
            messagesCopied.Clear();
            Messages.MenuFor(Shown()).Items.OfType<MenuItem>().Single().RaiseEvent(new(MenuItem.ClickEvent));
            Assert.StartsWith(wanted, Assert.Single(messagesCopied));
        }
        await Check();
        foreach (var hides in new[] { true, false, true })
        {
            Assert.Empty(await HeardIn(window, async () => { model.HideNames = hides; await Settle(window); }));
            await Check();
            Assert.Equal(hides, HiddenNames.Name(row.Account) != Name);
            if (hides) Assert.Empty(Leaks(messagesCopied!));
        }
        // The buttons are made again when what fits them changes.
        backend.Open.Remove(Name);
        await model.PollAsync();
        await Settle(window);
        await Check();
        if (bar)
        {
            // With the actions open over the list, it stands in both.
            Press(page.ActionsButton);
            await Settle(window);
            Assert.True(page.PickAnswer.IsVisible && page.SeveralPane.Answer!.IsVisible);
            var first = await Newest(window);
            Assert.StartsWith($"Restarted 0 of 1 account.\n{row.FullName}: ", first);
            await PressCopy(window);
            Assert.NotEqual(first, messagesCopied![^1]);
            Assert.True(RightClick(page.PickAnswer));
            page.Leave();
            await Settle(window);
            await Check();
        }
        // It stays the newest where it stands after the window got another width.
        await Widen(window, bar ? 1200 : 800);
        bar = !bar;
        await Settle(window);
        await Check();
        window.Close();
    });

    [Fact]
    public void What_is_told_above_the_pages_is_copied_without_names() => OnWindowThread(async () =>
    {
        var backend = Planted();
        backend.Lingers.Add(Name);
        backend.Open.Add(Name);
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        model.Several.Wait = () => Task.CompletedTask;
        var row = model.Rows.Single(r => r.RealName == Name);
        window.GoTo(Place.Settings);
        await Settle(window);
        await model.Several.EndAsync([row], true, _ => true);
        await Settle(window);
        Assert.StartsWith($"Restarted 0 of 1 account.\n{row.FullName}: ", await Newest(window));
        model.HideNames = true;
        await Settle(window);
        Assert.StartsWith($"Restarted 0 of 1 account.\n{row.FullName}: ", await Newest(window));
        Assert.Empty(Leaks(messagesCopied!));
        Assert.True(RightClick(window.MessageText));
        window.Close();
    });

    [Fact]
    public void The_question_counts_accounts_while_names_are_hidden() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { HasChatGpt = true, ChatGpts = { ["second"] = null }, Open = { "work", "new", "second" } };
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        model.HideNames = true;
        await Settle(window);
        AccountRow Row(string name) => model.Rows.Single(r => r.RealName == name);
        const string stops = "They stop completely, along with anything they are still working on, even without a window. A message that you haven’t sent yet can be lost. You stay signed in.";
        Assert.Equal($"Restart 3 accounts?\n\nClaude: 2\nChatGPT: 1\n\n{stops}\n\n2 agents are at work or wait for an answer in these accounts. What runs in the app stops. What runs in a terminal goes on.\n\n"
            + "A ChatGPT that doesn’t answer within 10 seconds is stopped by force. A Claude that doesn’t close isn’t started again.",
            SeveralWork.Question([Row("work"), Row("new"), Row("second")], true, 2, []));
        Assert.StartsWith($"Close {HiddenNames.FullName(Row("work").Account)}?\n\nIt stops", SeveralWork.Question([Row("work")], false, 0, []));
        Assert.Matches(@"^Claude account \d$", HiddenNames.FullName(Row("work").Account));
        window.Close();
    });

    [Fact]
    public void An_account_called_like_a_word_of_ours_changes_no_sentence() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Open = { "work", "new" } };
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        model.HideNames = true;
        await Settle(window);
        var (page, work, other) = (window.Accounts, model.Rows.Single(r => r.RealName == "work"), model.Rows.Single(r => r.RealName == "new"));
        QuestionBox.Show = (_, _, _, _, _) => MessageBoxResult.OK;
        var goes = new TaskCompletionSource();
        backend.Sessions = _ => { goes.Task.Wait(); return []; };
        page.Actions.Single(a => a.Label(work) == "_Close…").Do(work);
        Assert.Equal("Looking for agents at work…", work.Opened);
        page.Actions.Single(a => a.Label(other) == "_Close…").Do(other);
        Assert.Equal("OmniGraft is still at work on other accounts. Try again when it is done.", other.Opened);
        goes.SetResult();
        await Until(window, () => model.Several.IsIdle);
        Assert.StartsWith("Closed at ", work.Opened);
        window.Close();
    });

    [Fact]
    public void Reasons_of_ours_stay_whole_though_an_account_is_called_like_a_word_in_them() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { HasChatGpt = true, Open = { "work", "new" }, StaysOpen = { "work" } };
        foreach (var name in new[] { "window", "initials", "opened", "list", "tags", "minute" }) backend.ChatGpts[name] = null;
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        model.Several.Wait = () => Task.CompletedTask;
        model.HideNames = true;
        await Settle(window);
        AccountRow Row(string name) => model.AllRows.Single(r => r.RealName == name);
        var (work, other) = (Row("work"), Row("new"));
        string Reason() => model.Several.Newest.Split('\n')[1].Split(": ", 2)[1];
        const string open = "t is still open. It may be asking you something: check its window. To stop it anyway, choose Quit in its menu.";
        await model.Several.EndAsync([work], false, _ => true);
        Assert.Equal(("i" + open, "I" + open), (Reason(), work.Opened));
        await model.Several.EndAsync([work], true, _ => true);
        Assert.Equal("i" + open + " It wasn’t started again.", Reason());
        // Only what comes from outside is searched, and the sentence of ours before it stays.
        backend.Launching = _ => throw new GraftException("The app of window is gone.");
        await model.Several.EndAsync([other], true, _ => true);
        Assert.Equal("it was closed. It couldn’t be opened.", Reason());
        backend.MarkProblem = new UnauthorizedAccessException();
        await model.Several.LabelAsync([work], [], [], "Teal");
        Assert.Equal("The initials, the colour and the picture couldn’t be saved. Windows denied access to a file it needs.", Reason());
        backend.TagsProblem = new UnauthorizedAccessException();
        await model.Several.LabelAsync([work], ["x"], [], null);
        Assert.StartsWith("its tags couldn’t be read, so nothing was changed.", Reason());
        await model.Several.RefreshAsync([work]);
        await model.Several.RefreshAsync([work]);
        Assert.StartsWith("Checked less than a minute ago.", Reason());
        backend.Caution = "Windows has a window for that.";
        backend.Launching = a => backend.Open.Add(a.Name);
        await model.Several.OpenAsync([other]);
        Assert.EndsWith("\nWindows has a window for that.", model.Several.Newest);
        backend.Hidden = "work";
        await model.LoadAsync();
        await model.Several.RefreshAsync([work]);
        Assert.Equal("it isn’t in the list any more.", Reason());
        window.Close();
    });

    [Fact]
    public void A_name_in_a_reason_from_outside_is_left_out_also_when_names_are_hidden_later() => OnWindowThread(async () =>
    {
        var backend = Planted();
        backend.Open.Add(Name);
        backend.UsageProblem = new GraftException($"The file of {Name} is gone.");
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        model.Several.Wait = () => Task.CompletedTask;
        var row = model.Rows.Single(r => r.RealName == Name);
        backend.Launching = _ => throw new GraftException($"The app of {Name} is gone.");
        await model.Several.EndAsync([row], true, _ => true);
        Assert.Contains($"The app of {Name}", model.Several.Newest);
        foreach (var act in new Func<Task>[] { () => Task.CompletedTask, async () => { await model.Several.RefreshAsync([row]); } })
        {
            await act();
            model.HideNames = true;
            await Settle(window);
            Assert.True(model.Several.HasFailed);
            Assert.Empty(Leaks([model.Several.Newest, row.Opened, .. Words(window)]));
            model.HideNames = false;
        }
        window.Close();
    });

    [Fact]
    public void What_waits_for_the_accounts_is_still_said_when_names_are_hidden() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Open = { "work" }, NewVersion = "9.0.0" };
        var (starts, goes) = (new TaskCompletionSource(), new TaskCompletionSource());
        backend.Launching = a => { starts.TrySetResult(); goes.Task.Wait(); backend.Open.Add(a.Name); };
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        model.Several.Wait = () => Task.CompletedTask;
        await model.CheckForUpdateAsync(asked: true);
        var work = model.Several.EndAsync([model.Rows.Single(r => r.RealName == "work")], true, _ => true);
        await starts.Task;
        var update = model.UpdateAsync();
        const string waits = "OmniGraft is still at work on your accounts, and restarts when that is done.";
        // It first looks in the background whether the version is still offered.
        await TokensWindowTests.Until(window, () => model.UpdateStatus == waits);
        model.HideNames = true;
        await Settle(window);
        Assert.Equal(waits, model.UpdateStatus);
        model.HideNames = false;
        var quits = model.QuitWhenDoneAsync();
        const string ends = "OmniGraft quits as soon as it is done with the account it is working on.";
        Assert.Equal(ends, model.Message);
        // An account can be called like a word in this one too.
        backend.ChatGpts["account"] = null;
        backend.HasChatGpt = true;
        await model.LoadAsync();
        model.HideNames = true;
        Assert.Equal(ends, model.Message);
        goes.SetResult();
        await Task.WhenAll(work, update, quits);
        window.Close();
    });
}
