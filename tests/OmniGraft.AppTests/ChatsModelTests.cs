using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class ChatsModelTests
{
    public ChatsModelTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static readonly Account Work = new() { Provider = Provider.Claude, Name = "work", DataDir = @"X:\work", HomeDir = @"X:\hwork" };
    private static readonly Account Usual = Account.Default(Provider.Claude);

    internal static Chat Made(Account home, string id, string title, double hoursAgo, string folder = @"C:\code\shop") =>
        new(home, id, $@"X:\{home.Name}\{id}.jsonl", title, folder, AppTests.Now.AddHours(-hoursAgo));
    private static ChatMatch Found(Chat chat, int more = 0) => new(chat, [new(StepKind.Prompt, "", "why is the Total wrong", new(chat.File, 40, 1))], more);

    private static ChatsModel Model(FakeBackend backend, Clock? clock = null, int pause = 20) =>
        new(backend, () => [Usual, Work], () => (clock ?? new()).Now, CancellationToken.None) { Pause = TimeSpan.FromMilliseconds(pause) };

    private static async Task Until(Func<bool> done) { for (var i = 0; !done(); i++) { Assert.True(i < 2000); await Task.Delay(5); } }
    private static IEnumerable<string> Titles(ChatsModel model) => model.Rows.Select(r => r.Title);

    private static FakeBackend Three() => new()
    {
        Conversations =
        {
            ["default"] = new([Made(Usual, "a", "Old", 50), Made(Usual, "b", "New", 1, @"C:\code\site")]),
            ["work"] = new([Made(Work, "c", "Middle", 2) with { Branch = "main", Archived = true }], Unreadable: 1, Copies: 2),
        },
    };

    [Fact]
    public async Task Chats_are_grouped_by_project_date_or_app()
    {
        await Task.Yield();
        var backend = Three();
        var model = Model(backend);
        await model.LoadAsync();
        // The project with the newest chat comes first.
        Assert.Equal(["New", "Middle", "Old"], Titles(model));
        Assert.Equal(["site (1)", "shop (2)", ""], model.Rows.Select(r => r.Heading));
        Assert.Equal("1 conversation couldn’t be read. 3 conversations. 2 copies of Claude chats in ChatGPT are left out.", model.Status);
        Assert.Equal("Claude: work · main · archived", model.Rows[1].Detail);
        Assert.StartsWith("Middle, Claude work, shop, today ", model.Rows[1].Spoken);
        Assert.EndsWith(", archived", model.Rows[1].Spoken);

        model.Group = GroupBy.App;
        Assert.Equal(["Claude (3)", "", ""], model.Rows.Select(r => r.Heading));
        Assert.Equal("Claude: work · shop · main · archived", model.Rows[1].Detail);
        model.Group = GroupBy.Date;
        Assert.Equal(["Today (2)", "", "Last 7 days (1)"], model.Rows.Select(r => r.Heading));

        model.Account = model.AccountChoices.Single(c => c.Value == "Claude: Default").Key;
        Assert.Equal(["New", "Old"], Titles(model));
        Assert.Equal("2 conversations.", model.Status);
    }

    [Fact]
    public async Task Conversations_can_be_pinned_named_tagged_and_hidden()
    {
        await Task.Yield();
        var model = Model(Three());
        await model.LoadAsync();
        ChatRow Row(string id) => model.Rows.Single(r => r.Chat.Id == id);
        Assert.Equal(["All"], model.ViewChoices.Select(c => c.Value));

        var old = Row("a");
        model.Selected = old;
        model.Sort([old], n => n with { Pinned = true, Name = "Mine", Tags = ["bug"] });
        // The same row, now at the top and with its project beside it.
        Assert.Same(old, model.Rows[0]);
        Assert.Same(old, model.Selected);
        Assert.Equal(["Mine", "New", "Middle"], Titles(model));
        Assert.Equal(["Pinned (1)", "site (1)", "shop (1)"], model.Rows.Select(r => r.Heading));
        Assert.Equal("Claude: Default · shop · #bug", old.Detail);
        Assert.Contains(", pinned, tags: bug", old.Spoken);
        Assert.Equal(["All", "Pinned", "#bug"], model.ViewChoices.Select(c => c.Value));

        model.Sort([Row("b"), Row("c")], n => n with { Hidden = true });
        Assert.Equal(["Mine"], Titles(model));
        Assert.Contains("2 conversations hidden.", model.Status);
        model.Search = "new";
        await Until(() => !model.IsSearching);
        Assert.StartsWith("Only hidden conversations have these words", model.EmptyText);
        // By its tag, by its new name and by its own title.
        foreach (var words in new[] { "#bug", "mine", "old" })
        {
            model.Search = words;
            await Until(() => !model.IsSearching);
            Assert.Equal(["Mine"], Titles(model));
        }
        model.Search = "";

        model.View = ChatsModel.Hidden;
        Assert.Equal(["New", "Middle"], Titles(model));
        model.Sort(model.Rows.ToList(), n => n with { Hidden = false });
        // None is left, so all show again.
        Assert.Equal(ChatsModel.Current, model.View);
        Assert.Equal(3, model.Rows.Count);
        model.View = "#bug";
        Assert.Equal(["Mine"], Titles(model));
        model.Sort([old], _ => new());
        Assert.Equal(["New", "Middle", "Old"], Titles(model));
    }

    [Fact]
    public async Task Copies_are_left_out_until_they_are_asked_for()
    {
        await Task.Yield();
        var backend = Three();
        backend.Conversations["work"] = new([Made(Work, "c", "Middle", 2), Made(Work, "d", "Copy", 3) with { CopyOf = "c" }]);
        var model = Model(backend);
        await model.LoadAsync();
        Assert.Equal(["New", "Middle", "Old"], Titles(model));
        Assert.Contains("1 copy is left out.", model.Status);
        Assert.Equal(["All", "Copies"], model.ViewChoices.Select(c => c.Value));
        model.View = ChatsModel.Copies;
        Assert.Equal(["Copy"], Titles(model));
        model.View = ChatsModel.Current;
        // With the other one hidden, neither would be seen.
        model.Sort(model.Rows.Where(r => r.Title == "Middle").ToList(), n => n with { Hidden = true });
        Assert.Equal(["New", "Copy", "Old"], Titles(model));
        backend.ChangeChatNotes([Made(Work, "c", "Middle", 2)], n => n with { Hidden = false });
        await model.LoadAsync();
        model.View = ChatsModel.Copies;
        // One the person sorted is shown like any other.
        model.Sort([model.Rows[0]], n => n with { Pinned = true });
        Assert.Equal(ChatsModel.Current, model.View);
        Assert.Equal(["Copy", "New", "Middle", "Old"], Titles(model));
    }

    [Fact]
    public async Task What_is_deleted_soon_says_so_and_can_be_kept()
    {
        await Task.Yield();
        var backend = Three();
        var soon = Made(Work, "c", "Soon", 2) with { EndsOn = AppTests.Now.AddDays(3.5), File = Path.Combine(TokenHome(Work), "c.jsonl") };
        backend.Conversations["work"] = new([soon, soon with { Id = "d", Title = "Later", EndsOn = AppTests.Now.AddDays(20) }]);
        var model = Model(backend);
        await model.LoadAsync();
        Assert.Equal("_Keep a copy of 1 that is deleted soon", model.KeepText);
        backend.KeepProblem = new GraftException("There is too little room.");
        await model.KeepEndingAsync();
        Assert.Contains("too little room", model.Kept);
        Assert.NotEqual("", model.KeepText);
        backend.KeepProblem = null;
        backend.Conversations["work"] = new([soon with { HasCopy = true }]);
        await model.KeepEndingAsync();
        Assert.Equal("c", Assert.Single(backend.KeptChats).Id);
        Assert.Equal(("1 copy is kept.", ""), (model.Kept, model.KeepText));
    }

    [Fact]
    public async Task An_opened_export_is_shown_and_can_be_removed()
    {
        await Task.Yield();
        var backend = Three();
        var export = new Account { Provider = Provider.Claude, Name = "claude.ai export of 2030-05-14", DataDir = @"X:\export", HomeDir = @"X:\export", IsExport = true };
        var model = Model(backend);
        await model.LoadAsync();
        await model.OpenExportAsync([@"X:\wrong.zip"]);
        Assert.Contains("No conversations of claude.ai", model.ExportAnswer);
        Assert.Equal((true, 3), (model.CanChangeExports, model.Rows.Count));

        backend.Conversations[export.Name] = new([Made(export, "e", "Trip", 3, "claude.ai")]);
        backend.Opening = files => (export, files.Count, 2);
        await model.OpenExportAsync([@"X:\data.zip"]);
        Assert.StartsWith("Opened 1 conversation.", model.ExportAnswer);
        Assert.Equal(["Trip"], Titles(model));
        Assert.Contains(model.AccountChoices, c => c.Value == "Claude: claude.ai export of 2030-05-14");

        await model.CloseExportAsync(Assert.Single(model.Exports));
        Assert.Contains("Recycle Bin", model.ExportAnswer);
        Assert.Equal((0, 3), (model.Exports.Count, model.Rows.Count));
    }

    [Fact]
    public async Task Deleted_ones_have_a_view_of_their_own_and_come_back()
    {
        await Task.Yield();
        var home = Path.Combine(Path.GetTempPath(), "og-none");
        var work = Work with { HomeDir = home };
        Chat In(string id, string title, double ago) => Made(work, id, title, ago) with { File = Path.Combine(home, "projects", "p", id + ".jsonl") };
        const string one = "00000000-0000-4000-8000-000000000001", two = "00000000-0000-4000-8000-000000000002";
        var backend = new FakeBackend { Conversations = { ["work"] = new([In(one, "One", 1), In(two, "Two", 2)]) } };
        var model = Model(backend);
        await model.LoadAsync();
        Assert.DoesNotContain(model.ViewChoices, c => c.Key == ChatsModel.Deleted);
        backend.DeleteProblem = new GraftException("This conversation is open in Claude Code.");
        await model.DeleteAsync([model.Rows[0].Chat]);
        Assert.Contains("is open in Claude Code", model.Kept);
        Assert.Equal(["One", "Two"], Titles(model));

        backend.DeleteProblem = null;
        await model.DeleteAsync([model.Rows[0].Chat]);
        Assert.StartsWith("1 conversation is deleted.", model.Kept);
        Assert.Equal(["Two"], Titles(model));
        model.View = ChatsModel.Deleted;
        Assert.Equal(["One"], Titles(model));
        Assert.Contains("deleted today", model.Rows[0].Detail);
        Assert.Contains("room", model.Status);
        model.Selected = model.Rows[0];
        Assert.Equal((false, true), (model.CanOpen, model.CanSort));
        model.Search = "tw";
        Assert.Empty(model.Rows);
        model.Search = "";
        model.Account = $"Claude/{Usual.DataDir}";
        Assert.Empty(model.Rows);
        model.Account = "";

        await model.RestoreAsync([model.Rows[0].Chat]);
        Assert.Equal("1 conversation is back.", model.Kept);
        // Nothing is left there, so all are shown again.
        Assert.Equal((ChatsModel.Current, 2), (model.View, model.Rows.Count));

        backend.Deleted.Add(In(one, "One", 1) with { Deleted = new("x", AppTests.Now, false) });
        await model.LoadAsync();
        model.View = ChatsModel.Deleted;
        Assert.Contains("interrupted", model.Rows[0].Detail);
        await model.ForgetDeletedAsync([model.Rows[0].Chat]);
        Assert.Single(backend.Deleted);
        await model.FinishDeletingAsync([model.Rows[0].Chat]);
        Assert.Single(backend.Finished);

        // One that is back, of which earlier versions of files are left.
        backend.Deleted.Clear();
        backend.Deleted.Add(In(one, "One", 1) with { Deleted = new("x", AppTests.Now, true, @"x\older") });
        await model.LoadAsync();
        model.View = ChatsModel.Deleted;
        Assert.Contains("restored, earlier versions of files left", model.Rows[0].Detail);
        await model.RestoreAsync([model.Rows[0].Chat]);
        Assert.Single(backend.Deleted);
        await model.ForgetDeletedAsync([model.Rows[0].Chat]);
        Assert.Empty(backend.Deleted);
    }

    private static string TokenHome(Account account) => account.HomeDir!;

    [Theory]
    [InlineData(-1, "when it next starts")]
    [InlineData(5, "within a day")]
    [InlineData(30, "tomorrow")]
    [InlineData(80, "in 3 days")]
    public void The_end_is_told_in_days(int hours, string text) => Assert.Equal("Claude Code deletes it " + text, ChatsModel.EndOf(TimeSpan.FromHours(hours), Provider.Claude));

    [Fact]
    public async Task Notes_that_cannot_be_read_hide_nothing_and_are_told()
    {
        await Task.Yield();
        var backend = Three();
        backend.NotesProblem = new GraftException("conversations.json can't be read.");
        var model = Model(backend);
        await model.LoadAsync();
        Assert.Equal(3, model.Rows.Count);
        Assert.Contains("can't be read", model.Problem);
        Assert.NotNull(model.SortProblem);
        backend.NotesProblem = null;
        await model.LoadAsync();
        Assert.Equal(("", null), (model.Problem, model.SortProblem));
    }

    [Fact]
    public async Task A_link_finds_its_conversation_whatever_is_shown_and_looks_again_for_a_new_one()
    {
        await Task.Yield();
        var (id, other) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        var backend = Three();
        backend.Conversations["work"] = new([Made(Work, id, "Linked", 2)]);
        var model = Model(backend);
        // Also before the list was ever read.
        Assert.Equal("Linked", (await model.FindAsync(new(Provider.Claude, id)))!.Title);
        (model.Account, model.Search) = (model.AccountChoices.Single(c => c.Value == "Claude: Default").Key, "Old");
        Assert.Equal("Linked", (await model.FindAsync(new(Provider.Claude, id)))!.Title);

        Assert.Null(await model.FindAsync(new(Provider.ChatGpt, id)));
        Assert.Contains("wasn’t found", model.Problem);
        backend.Conversations["default"] = new([Made(Usual, other, "Newer", 0), Made(Usual, id, "Copy", 1)]);
        Assert.Equal("Newer", (await model.FindAsync(new(Provider.Claude, other)))!.Title);
        Assert.Equal("", model.Problem);
        Assert.Equal("Copy", (await model.FindAsync(new(Provider.Claude, id)))!.Title);
    }

    [Fact]
    public async Task Copies_of_a_project_belong_to_it_and_equal_names_show_the_path()
    {
        await Task.Yield();
        var backend = new FakeBackend { Conversations = { ["work"] = new([Made(Work, "a", "", 1), Made(Work, "b", "Two", 2, @"C:\code\shop\.claude\worktrees\x"), Made(Work, "c", "Three", 3, @"D:\old\shop"), Made(Work, "d", "Four", 9, "")]) } };
        var model = Model(backend);
        backend.Lister = c => c.Id == "c" ? Usual : null;
        await model.LoadAsync();
        Assert.Equal([@"C:\code\shop (2)", "", @"D:\old\shop (1)", "Folder not recorded (1)"], model.Rows.Select(r => r.Heading));
        Assert.Equal("Without a title", model.Rows[0].Title);
        Assert.Equal("Claude: work · listed by Claude: Default", model.Rows[2].Detail);
    }

    [Fact]
    public async Task An_account_that_fails_keeps_the_others_and_what_was_read_before()
    {
        await Task.Yield();
        var backend = Three();
        backend.ChatProblems["work"] = new IOException("busy");
        var model = Model(backend);
        await model.LoadAsync();
        Assert.Equal(["New", "Old"], Titles(model));
        Assert.Equal("The conversations of Claude: work couldn’t be read. Try again in a moment.", model.Problem);
        backend.ChatProblems.Clear();
        await model.LoadAsync();
        Assert.Equal(("", 3), (model.Problem, model.Rows.Count));
        backend.ChatProblems["work"] = new IOException("busy");
        await model.LoadAsync();
        Assert.Equal(3, model.Rows.Count);
    }

    [Fact]
    public async Task A_damaged_record_ends_neither_the_list_nor_the_search_for_good()
    {
        await Task.Yield();
        var backend = Three();
        backend.ChatProblems["work"] = new InvalidDataException("damaged");
        var model = Model(backend);
        await model.LoadAsync();
        Assert.Equal(["New", "Old"], Titles(model));
        Assert.StartsWith("The conversations of Claude: work couldn’t be read.", model.Problem);
        backend.Searching = (_, _, _, _, _) => throw new InvalidDataException("damaged");
        model.Search = "total";
        await Until(() => !model.IsSearching);
        Assert.Contains("The search couldn’t be finished.", model.Problem);
    }

    [Fact]
    public async Task Without_chats_it_says_where_others_are()
    {
        await Task.Yield();
        var backend = new FakeBackend();
        var model = Model(backend);
        Assert.Equal("", model.EmptyText);
        await model.LoadAsync();
        Assert.StartsWith("No conversations of Claude Code, Codex or Antigravity were found on this PC. Chats on claude.ai", model.EmptyText);
        Assert.False(model.CanClear);
        // They may be there, but can't be read.
        backend.ChatProblems["work"] = new IOException("busy");
        await model.LoadAsync();
        Assert.Equal("", model.EmptyText);
    }

    /// Its model is kept, and an update that installs by itself would wait for it for ever.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASearchEndsWithItsPage(bool isLoaded)
    {
        await Task.Yield();
        var model = Model(Three(), pause: 1000);
        if (isLoaded) await model.LoadAsync();
        model.Search = "mid";
        Assert.True(model.IsAtWork);
        model.Close();
        Assert.False(model.IsAtWork);
        await Task.Delay(1500);
        Assert.False(model.IsAtWork);
        model.Search = "old";
        Assert.False(model.IsAtWork);
    }

    [Fact]
    public async Task Titles_are_found_at_once_and_the_text_after_a_pause()
    {
        await Task.Yield();
        var backend = Three();
        var asked = new List<string>();
        backend.Searching = (chats, words, found, _, _) => { asked.Add(words); found(Found(chats.Single(c => c.Id == "a"), 12)); };
        // Long enough to look at what is there before the search begins.
        var model = Model(backend, pause: 1000);
        await model.LoadAsync();
        model.Search = "mid";
        Assert.Equal(["Middle"], Titles(model));
        Assert.True(model.IsSearching);
        Assert.Equal("Searching… 1 conversation so far.", model.Status);
        await Until(() => !model.IsSearching);
        Assert.Equal(["mid"], asked);
        Assert.Equal(["Middle", "Old"], Titles(model));
        Assert.Equal("2 conversations found.", model.Status);
        var row = model.Rows[1];
        Assert.Equal(("You", "why is the Total wrong", "and 12 more"), (row.Hits[0].Label, row.Hits[0].Text, row.More));
        Assert.EndsWith(", 13 matches", row.Spoken);

        // One letter would be in nearly every text.
        model.Search = "x";
        Assert.False(model.IsSearching);
        Assert.StartsWith("No title, folder or ID contains “x”.", model.EmptyText);
        Assert.True(model.CanClear);
        model.Search = "";
        Assert.Equal((3, 0), (model.Rows.Count, model.Rows.Sum(r => r.Hits.Count)));
        Assert.Single(asked);
    }

    [Fact]
    public async Task An_outdated_answer_is_dropped()
    {
        await Task.Yield();
        var backend = Three();
        using var goOn = new ManualResetEventSlim();
        var begun = false;
        backend.Searching = (chats, words, found, _, _) =>
        {
            // One that doesn't notice that nobody waits for it any more.
            if (words == "first") { begun = true; goOn.Wait(TimeSpan.FromSeconds(20)); found(Found(chats.Single(c => c.Id == "a"))); backend.Unsearched = 5; }
            else found(Found(chats.Single(c => c.Id == "c")));
        };
        var model = Model(backend);
        await model.LoadAsync();
        model.Search = "first";
        await Until(() => begun);
        model.Search = "second";
        await Until(() => !model.IsSearching);
        goOn.Set();
        await Task.Delay(200);
        Assert.Equal(["Middle"], Titles(model));
        Assert.Equal("1 conversation found.", model.Status);
    }

    [Fact]
    public async Task A_search_can_be_stopped_and_says_how_far_it_came()
    {
        await Task.Yield();
        var backend = Three();
        backend.Searching = (chats, _, found, progress, cancel) =>
        {
            found(Found(chats[0]));
            progress.Report(0.617);
            cancel.WaitHandle.WaitOne(TimeSpan.FromSeconds(20));
            cancel.ThrowIfCancellationRequested();
        };
        var clock = new Clock();
        var model = Model(backend, clock);
        await model.LoadAsync();
        var told = 0;
        model.Told += () => told++;
        model.Search = "total";
        await Until(() => model.Status == "Searching: 61%. 1 conversation so far.");
        await Task.Delay(250);
        Assert.Equal(0, told);
        clock.Now = clock.Now.AddSeconds(5);
        await Until(() => told > 0);
        await Task.Delay(250);
        Assert.Equal(1, told);
        model.Stop();
        Assert.Equal(("Stopped at 61%. 1 conversation so far.", 2, false), (model.Status, told, model.IsSearching));
        await Task.Delay(100);
        Assert.Equal(2, told);
        // Enter begins again.
        backend.Searching = (_, _, _, _, _) => { };
        await model.SearchNowAsync();
        Assert.Equal("Nothing found for “total”. Helper agents aren’t searched.", model.EmptyText);
    }

    [Fact]
    public async Task Helper_agents_are_searched_when_asked()
    {
        await Task.Yield();
        static Chat Helper(Chat of, int i) => of with { Id = $"{of.Id}/{i}", File = $"{of.File}.{i}", Last = of.Last.AddMinutes(-i), Helper = new("call") };
        var backend = Three();
        backend.Searching = (chats, _, found, _, _) => found(Found(chats.Single(c => c.Id == "a")));
        var model = Model(backend);
        await model.LoadAsync();
        Assert.False(model.CanSearchHelpers);
        model.Search = "total";
        Assert.False(model.CanSearchHelpers);
        await Until(() => model.CanSearchHelpers);
        Assert.Equal(["Old"], Titles(model));

        using var goOn = new ManualResetEventSlim();
        backend.SearchingHelpers = (chats, found, cancel) =>
        {
            var one = chats.Single(c => c.Id == "c");
            found(one, Found(Helper(one, 1)));
            goOn.Wait(cancel);
            found(one, Found(Helper(one, 2)));
        };
        var searching = model.SearchHelpersAsync();
        await Until(() => model.Rows.Count == 2);
        Assert.Equal(("Also in 1 helper agent…", ""), (model.Rows[0].HelperText, model.Rows[1].HelperText));
        Assert.StartsWith("Searching helper agents: 0%. 2 conversations", model.Status);
        // An update that installs by itself waits for it.
        Assert.True(model.IsAtWork);
        goOn.Set();
        await searching;
        Assert.False(model.IsAtWork);
        Assert.Equal(("Also in 2 helper agents…", "2 conversations found.", false), (model.Rows[0].HelperText, model.Status, model.CanSearchHelpers));
        Assert.EndsWith("found in 2 helper agents", model.Rows[0].Spoken);
        var (list, placeIn) = model.ListHelpers(model.Rows[0]);
        Assert.Equal(["c/2", "c/1"], list.Rows.Select(r => r.Chat.Id));
        Assert.Equal(list.Rows[1].Chat.File, placeIn(list.Rows[1].Chat)!.Value.File);

        // Other words begin with the conversations again, and what was found by those before is gone.
        backend.Searching = null;
        foreach (var i in new[] { 1, 2 })
        {
            model.Search = "word" + i;
            await Until(() => model.CanSearchHelpers);
            backend.SearchingHelpers = (chats, found, _) => found(chats.Single(c => c.Id == "c"), Found(Helper(chats.Single(c => c.Id == "c"), i)));
            await model.SearchHelpersAsync();
            Assert.Equal($"c/{i}", Assert.Single(Assert.Single(model.Rows).Helpers).Chat.Id);
        }
        backend.SearchingHelpers = (_, _, cancel) => { cancel.WaitHandle.WaitOne(TimeSpan.FromSeconds(20)); cancel.ThrowIfCancellationRequested(); };
        model.Search = "totals";
        Assert.Empty(model.Rows);
        await Until(() => model.CanSearchHelpers);
        _ = model.SearchHelpersAsync();
        model.Stop();
        Assert.Equal((true, "Stopped at 0%. No conversations so far."), (model.CanSearchHelpers, model.Status));
        (backend.SearchingHelpers, backend.Unsearched) = (null, 3);
        await model.SearchHelpersAsync();
        Assert.Equal("Nothing found for “totals”. Claude’s helper agents don’t have it either. 3 helper agents couldn’t be searched to the end.", model.EmptyText);
        model.Close();
    }

    [Fact]
    public async Task A_search_that_fails_says_so_and_a_closed_window_ends_it()
    {
        await Task.Yield();
        var backend = Three();
        backend.Searching = (_, _, _, _, _) => throw new IOException("gone");
        var model = Model(backend);
        await model.LoadAsync();
        model.Search = "total";
        await Until(() => model.Problem.Length > 0);
        Assert.StartsWith("The search couldn’t be finished.", model.Problem);
        var (begun, ended) = (false, false);
        backend.Searching = (_, _, _, _, cancel) => { begun = true; cancel.WaitHandle.WaitOne(TimeSpan.FromSeconds(20)); ended = cancel.IsCancellationRequested; };
        model.Search = "again";
        Assert.Equal("", model.Problem);
        // One that hasn't begun is never begun after that.
        await Until(() => begun);
        var shown = 0;
        model.Shown += () => shown++;
        model.Close();
        await Until(() => ended);
        await Task.Delay(150);
        Assert.Equal(0, shown);
    }

    [Fact]
    public async Task The_grouping_is_remembered_and_nothing_else()
    {
        var main = new MainModel(new DemoBackend());
        await main.LoadAsync();
        var first = main.Chats();
        Assert.Equal(GroupBy.Date, first.Group);
        (first.Group, first.Search) = (GroupBy.Project, "discount");
        first.Close();
        var second = main.Chats();
        Assert.Equal((GroupBy.Project, GroupBy.Project, ""), (second.Group, main.Settings.GroupChats, second.Search));
        second.Close();
    }

    [Fact]
    public async Task It_says_how_many_could_not_be_searched()
    {
        await Task.Yield();
        var backend = Three();
        backend.Searching = (chats, _, found, _, _) => found(Found(chats[0]));
        backend.Unsearched = 2;
        var model = Model(backend);
        await model.LoadAsync();
        model.Search = "total";
        await Until(() => !model.IsSearching);
        Assert.Equal("2 conversations couldn’t be searched to the end. 1 conversation found.", model.Status);
        backend.Searching = null;
        await model.SearchNowAsync();
        Assert.Equal("Nothing found for “total”. Helper agents aren’t searched. 2 conversations couldn’t be searched to the end.", model.EmptyText);
        backend.Unsearched = 0;
        await model.SearchNowAsync();
        Assert.Equal("Nothing found for “total”. Helper agents aren’t searched.", model.EmptyText);
    }

    [Fact]
    public async Task The_chosen_chat_stays_chosen()
    {
        await Task.Yield();
        var backend = Three();
        // The same id in two accounts.
        backend.Conversations["work"] = new([Made(Work, "a", "Copy", 2), Made(Work, "d", "Next", 3)]);
        var model = Model(backend);
        model.Group = GroupBy.App;
        await model.LoadAsync();
        Assert.Null(model.Selected);
        var copy = model.Rows.Single(r => r.Title == "Copy");
        model.Selected = copy;
        backend.Conversations["default"] = new([.. backend.Conversations["default"].Chats, Made(Usual, "z", "Newest", 0)]);
        await model.LoadAsync();
        Assert.Same(copy, model.Selected);
        // Hidden by a search and back again.
        model.Search = "Old";
        Assert.Equal((null, false), (model.Selected, model.CanOpen));
        model.Search = "";
        Assert.Same(copy, model.Selected);
        // The next one takes the place of one that is gone.
        backend.Conversations["work"] = new([Made(Work, "d", "Next", 3)]);
        await model.LoadAsync();
        Assert.Equal("Next", model.Selected!.Title);
    }

    [Fact]
    public async Task A_refresh_keeps_what_was_found_until_the_new_answer()
    {
        await Task.Yield();
        var backend = Three();
        backend.Searching = (chats, _, found, _, _) => { foreach (var chat in chats) found(Found(chat)); };
        var model = Model(backend);
        await model.LoadAsync();
        model.Search = "total";
        await Until(() => !model.IsSearching);
        Assert.Equal(3, model.Rows.Count);
        var fewest = 3;
        model.Shown += () => fewest = Math.Min(fewest, model.Rows.Count);
        await model.LoadAsync();
        Assert.Equal(3, fewest);
        backend.Searching = (chats, _, found, _, _) => found(Found(chats[0]));
        await model.LoadAsync();
        Assert.Equal(["New"], Titles(model));
    }

    [Fact]
    public void Words_are_marked()
    {
        Assert.Equal([("a ", false), ("Total", true), (" of ", false), ("total", true)], Marked.Split("a Total of total", ["tot", "total"]));
        Assert.Equal([("plain", false)], Marked.Split("plain", ["x"]));
    }

    [Fact]
    public void Many_changes_and_few_give_the_same_rows()
    {
        var all = Enumerable.Range(0, 300).Select(i => new ChatRow(Made(Work, $"{i}", "", i))).ToList();
        var (list, resets) = (new ChatRows(), 0);
        list.CollectionChanged += (_, e) => resets += e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset ? 1 : 0;
        list.Show(all);
        Assert.Equal((300, 1), (list.Count, resets));
        List<ChatRow> next = [all[7], .. all.Skip(20).Where(r => r != all[40]), all[3]];
        list.Show(next);
        Assert.Equal(next, list);
        List<ChatRow> fewer = [.. next.Take(5), new(Made(Work, "n", "", 1)), .. next.Skip(8)];
        list.Show(fewer);
        Assert.Equal(fewer, list);
        list.Show([.. fewer.Skip(1).Take(3), fewer[0], .. fewer.Skip(4)]);
        Assert.Equal((fewer[1], fewer[0], 2), (list[0], list[3], resets));
    }

    [Fact]
    public void Times_say_the_day_and_an_older_year()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new("en-GB");
        try
        {
            var now = new DateTimeOffset(new DateTime(2030, 6, 12, 14, 0, 0));
            Assert.Equal(["Today 14:00", "Yesterday 14:00", "2 June 14:00", "12 June 2029"], new[] { now, now.AddDays(-1), now.AddDays(-10), now.AddYears(-1) }.Select(t => ChatsModel.TimeOf(t, now)));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }
}
