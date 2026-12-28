using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class SharedAccountTests
{
    public SharedAccountTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private const string Team = "team|YOU@EXAMPLE.COM", Own = "own|YOU@EXAMPLE.COM";
    private readonly Clock clock = new();
    private readonly FakeBackend backend = new() { ChatGpts = { ["first"] = Team, ["second"] = Team, ["other"] = Own }, Left = 50 };

    private async Task<MainModel> Loaded()
    {
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        return model;
    }

    private static AccountRow Row(MainModel model, string name) => model.Rows.Single(r => r.Name == name);
    private List<string> Asked() => backend.Reads.Where(backend.ChatGpts.ContainsKey).ToList();

    [Fact]
    public async Task One_reading_serves_both_and_the_limits_show_once()
    {
        var model = await Loaded();
        var (first, second, other) = (Row(model, "first"), Row(model, "second"), Row(model, "other"));
        // Another workspace of the same email address is an account of its own.
        Assert.Equal(2, Asked().Count);
        Assert.Contains("other", Asked());
        Assert.Equal((2, 0, 2), (first.Limits.Count, second.Limits.Count, other.Limits.Count));
        Assert.Equal(("Also used by “second”.", "Same account as “first”.", ""), (first.SharedText, second.SharedText, other.SharedText));
        Assert.Contains("Same account as “first”.", second.Spoken);
        Assert.DoesNotContain("second", model.Lowest.Select(r => r.Name));
        Assert.Equal("second", second.TrayText);
        Assert.StartsWith("On average over 2 accounts", model.Groups.Single(g => g.Provider == Provider.ChatGpt).Together);
        // Each has the reading in its own past.
        await model.Saved;
        Assert.Equal((2, 2), (backend.History["first"].Count, backend.History["second"].Count));
        Assert.Equal(2, (await model.HistoryAsync(second)).Count);

        // Every entry can still be found, and its limits opened.
        model.Search = "second";
        Assert.True(second.IsMatch && second.HasLimits);
        var reads = backend.Reads.Count;
        model.ListOnce = false;
        Assert.Equal((2, "Uses the same allowance as “first”.", reads), (second.Limits.Count, second.SharedText, backend.Reads.Count));
    }

    [Fact]
    public async Task They_are_known_to_be_the_same_before_the_first_reading()
    {
        backend.Slow = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        var reading = model.RefreshAsync();
        while (Row(model, "second").SignIn is null || Row(model, "first").SignIn is null) await Task.Delay(5);
        model.ShowUsage();
        Assert.Equal("Same account as “first”.", Row(model, "second").SharedText);
        // The person asks for the second one while the first is on its way.
        var asked = model.RefreshOneAsync(Row(model, "second"));
        backend.Slow.SetResult();
        await reading;
        await asked;
        Assert.StartsWith("Updated", Row(model, "second").Asked);
        Assert.Single(Asked(), n => n is "first" or "second");
    }

    [Fact]
    public async Task The_pair_has_one_minute_also_after_a_restart()
    {
        await (await Loaded()).Saved;
        var before = Asked().Count;
        clock.Now = clock.Now.AddSeconds(40);
        // Only what the first one saved is known.
        backend.Figures.Remove(MainModel.Key(backend.Accounts().Single(a => a.Name == "second")));
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshOneAsync(Row(model, "first"));
        await model.RefreshOneAsync(Row(model, "second"));
        Assert.Equal(before, Asked().Count);
        Assert.Equal(2, Row(model, "second").RawLimits.Count);
        clock.Now = clock.Now.AddSeconds(30);
        await model.RefreshOneAsync(Row(model, "second"));
        await model.RefreshOneAsync(Row(model, "first"));
        Assert.Equal(before + 1, Asked().Count);
    }

    [Fact]
    public async Task A_failure_and_a_wait_are_for_both_and_are_told_once()
    {
        var model = await Loaded();
        var (first, second) = (Row(model, "first"), Row(model, "second"));
        clock.Now = clock.Now.AddMinutes(2);
        backend.UsageProblem = new BusyException("Busy.", TimeSpan.FromMinutes(20));
        await model.RefreshOneAsync(second);
        Assert.True(first.UsageFailed && second.UsageFailed);
        Assert.Equal((second.WaitUntil, second.UsageNote, ""), (first.WaitUntil, first.UsageNote, second.ShownNote));
        var reads = backend.Reads.Count;
        clock.Now = clock.Now.AddMinutes(10);
        await model.RefreshOneAsync(first);
        Assert.Equal(reads, backend.Reads.Count);
        // A failure adds nothing to the past.
        await model.Saved;
        Assert.Equal(2, backend.History["first"].Count);
    }

    [Fact]
    public async Task A_limit_that_runs_low_is_told_once_whichever_was_read()
    {
        backend.ChatGpts.Remove("other");
        var model = await Loaded();
        var alerts = new List<string>();
        model.Alert += (_, text) => alerts.Add(text);
        backend.Left = 5;
        foreach (var name in new[] { "second", "first", "second" })
        {
            clock.Now = clock.Now.AddMinutes(2);
            await model.RefreshOneAsync(Row(model, name));
        }
        Assert.StartsWith("first: 5-hour limit", Assert.Single(alerts));
    }

    [Fact]
    public async Task Somebody_else_signing_in_gets_their_own_reading()
    {
        var model = await Loaded();
        backend.ChatGpts["second"] = Own;
        backend.Limits["first"] = [new("Weekly", 11, null)];
        clock.Now = clock.Now.AddMinutes(2);
        await model.RefreshOneAsync(Row(model, "first"));
        Assert.DoesNotContain(Row(model, "second").RawLimits, l => l.Remaining == 11);
        // It is looked at again at the next chance, not only when its time comes.
        await model.RefreshDueAsync();
        Assert.Equal("", Row(model, "first").SharedText);
        Assert.Equal(Row(model, "other"), Row(model, "second").SharesWith);
    }

    [Fact]
    public async Task An_API_key_shares_nothing()
    {
        backend.Allowance = "team";
        var model = await Loaded();
        var (first, second) = (Row(model, "first"), Row(model, "second"));
        (backend.ChatGpts["second"], backend.WithKey) = (null, "second");
        clock.Now = clock.Now.AddMinutes(2);
        backend.UsageProblem = new GraftException("Sign in with a ChatGPT plan, not an API key.");
        await model.RefreshOneAsync(second);
        Assert.Equal((true, false, 2), (second.UsageFailed, first.UsageFailed, first.Limits.Count));
        Assert.Equal(("", "", ""), (first.SharedText, second.SharedText, second.Plan));
        Assert.Empty(second.RawLimits);
        // Nor does it get what the other one brings.
        backend.UsageProblem = null;
        clock.Now = clock.Now.AddMinutes(2);
        await model.RefreshOneAsync(first);
        Assert.Empty(second.RawLimits);
    }

    [Fact]
    public async Task A_sign_in_without_an_ID_shares_what_the_answer_names()
    {
        (backend.ChatGpts["second"], backend.Allowance) = (null, "team");
        var model = await Loaded();
        Assert.Equal("Same account as “first”.", Row(model, "second").SharedText);
        var before = Asked().Count;
        clock.Now = clock.Now.AddMinutes(2);
        backend.Left = 33;
        await model.RefreshOneAsync(Row(model, "first"));
        Assert.Equal((before + 1, 33), (Asked().Count, Row(model, "second").RawLimits[0].Remaining));
    }

    [Fact]
    public async Task A_new_name_shows_at_the_other_entry_at_once()
    {
        var model = await Loaded();
        var (first, second) = (Row(model, "first"), Row(model, "second"));
        Assert.Null(await model.RenameAsync(first, "home"));
        Assert.Equal("Same account as “home”.", second.SharedText);
        model.ListOnce = false;
        Assert.Null(await model.RenameAsync(first, "away"));
        Assert.Equal("Uses the same allowance as “away”.", second.SharedText);
    }

    [Fact]
    public async Task The_levels_of_one_entry_count_whichever_is_read_also_when_both_show_their_limits()
    {
        var model = await Loaded();
        model.ListOnce = false;
        List<string> told = [];
        model.Alert += (title, text) => told.Add(text);
        model.ChooseLevel(MainModel.LinkTo(Row(model, "first")), false, "0");
        model.ChooseLevel(MainModel.LinkTo(Row(model, "second")), false, "50");
        async Task Read(string name, double left)
        {
            backend.Left = left;
            clock.Now += TimeSpan.FromMinutes(2);
            await model.RefreshOneAsync(Row(model, name));
        }
        await Read("second", 45);
        await Read("first", 44);
        Assert.DoesNotContain(told, t => t.Contains("5-hour"));
        model.ChooseLevel(MainModel.LinkTo(Row(model, "first")), false, "50");
        await Read("second", 43);
        Assert.Contains(told, t => t.Contains("5-hour"));
    }

    [Fact]
    public async Task The_limits_show_at_an_entry_that_is_on_screen()
    {
        backend.Open.Add("second");
        backend.Left = 5;
        var model = await Loaded();
        await model.PollAsync();
        var (first, second) = (Row(model, "first"), Row(model, "second"));
        model.Filter = Filter.Open;
        Assert.Equal((false, 2, "Low", "Also used by “first”."), (first.IsMatch, second.Limits.Count, second.Badge, second.SharedText));
        Assert.Equal("Same account as “second”.", first.SharedText);
        model.Filter = Filter.Low;
        Assert.Equal((2, 0), (first.Limits.Count, second.Limits.Count));
        model.Search = "second";
        Assert.Equal((0, 2), (first.Limits.Count, second.Limits.Count));
        // With neither on screen, it is the first one again.
        model.Search = "nothing like it";
        Assert.Equal((2, 0), (first.Limits.Count, second.Limits.Count));
    }

    [Fact]
    public async Task A_search_changes_neither_the_panel_nor_the_mini_window_nor_the_name_in_a_notification()
    {
        backend.ChatGpts.Remove("other");
        var model = await Loaded();
        List<string> told = [];
        model.Alert += (_, text) => told.Add(text);
        model.Search = "second";
        var (first, second) = (Row(model, "first"), Row(model, "second"));
        Assert.Equal((0, 2), (first.Limits.Count, second.Limits.Count));
        Assert.Equal((true, false), (first.PanelTightest is not null, second.PanelTightest is not null));
        Assert.Equal(("Also used by “second”.", "Same account as “first”."), (first.PanelShared, second.PanelShared));
        Assert.Contains(MiniLimits.Of(model), m => m.Name == "ChatGPT first");
        Assert.DoesNotContain(MiniLimits.Of(model), m => m.Name == "ChatGPT second");
        Assert.Contains(first, model.Lowest);
        model.Settings.TrayShows = Settings.SeveralAccounts;
        Assert.Equal((true, false), (model.TrayIcons.Any(i => i.Row == first), model.TrayIcons.Any(i => i.Row == second)));
        backend.Left = 5;
        clock.Now = clock.Now.AddMinutes(2);
        await model.RefreshOneAsync(second);
        Assert.StartsWith("first: 5-hour limit", Assert.Single(told));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Checks_turned_off_while_the_others_are_looked_at_stay_off(bool fails)
    {
        var model = await Loaded();
        var first = Row(model, "first");
        clock.Now = clock.Now.AddMinutes(2);
        if (fails) backend.UsageProblem = new BusyException("Busy.", TimeSpan.FromMinutes(20));
        var looked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var goOn = new ManualResetEventSlim();
        backend.Looking = a => { if (a.Name == "second") { looked.TrySetResult(); goOn.Wait(TimeSpan.FromSeconds(30)); } };
        var reading = model.RefreshOneAsync(first);
        await looked.Task;
        await model.DescribeAsync(first, "", "", true, null);
        goOn.Set();
        await reading;
        Assert.Equal((0, false, "Usage checks are off for this account.", ""), (first.RawLimits.Count, first.UsageFailed, first.UsageNote, first.Asked));
        await model.Saved;
        // A wait still counts when they are turned on again.
        Assert.Equal((0, fails), (backend.Figures[MainModel.Key(first.Account)].Limits.Count, backend.Figures[MainModel.Key(first.Account)].WaitUntil is not null));
    }

    [Fact]
    public async Task Checks_turned_off_while_the_other_one_is_read_stay_off()
    {
        var model = await Loaded();
        var second = Row(model, "second");
        clock.Now = clock.Now.AddMinutes(2);
        backend.Slow = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var before = backend.Reads.Count;
        var reading = model.RefreshOneAsync(Row(model, "first"));
        while (backend.Reads.Count == before) await Task.Delay(5);
        var signIn = second.SignIn = new(true, "you@example.com");
        var asked = model.RefreshOneAsync(second);
        // Once its sign-in has been read, it waits for the first one.
        while (ReferenceEquals(second.SignIn, signIn)) await Task.Delay(5);
        await model.DescribeAsync(second, "", "", true, null);
        backend.Slow.SetResult();
        await reading;
        await asked;
        Assert.Equal((0, "Usage checks are off for this account.", before + 1), (second.RawLimits.Count, second.UsageNote, backend.Reads.Count));
    }

    [Fact]
    public async Task That_a_limit_is_back_is_told_once_also_when_checks_were_off_meanwhile()
    {
        backend.ChatGpts.Remove("other");
        var alerts = new List<string>();
        var model = new MainModel(backend, () => clock.Now);
        model.Alert += (title, _) => { if (title.StartsWith("ChatGPT")) alerts.Add(title); };
        await model.LoadAsync();
        var (first, second) = (Row(model, "first"), Row(model, "second"));
        async Task Turn(bool off)
        {
            await model.DescribeAsync(first, "", "", off, null);
            while (first.Reading) await Task.Delay(5);
        }
        backend.Left = 0;
        await model.RefreshAsync();
        Assert.Equal(["ChatGPT limit used up"], alerts);
        await Turn(off: true);
        clock.Now = clock.Now.AddMinutes(2);
        backend.Left = 100;
        await model.RefreshOneAsync(second);
        Assert.Equal(["ChatGPT limit used up", "ChatGPT account can be used again"], alerts);
        clock.Now = clock.Now.AddMinutes(2);
        await Turn(off: false);
        clock.Now = clock.Now.AddMinutes(2);
        await model.RefreshOneAsync(first);
        Assert.Equal(2, alerts.Count);
        // What is remembered names nobody.
        Assert.All(model.Settings.Alerted.Keys.Where(k => k.StartsWith("chatgpt")), k => Assert.DoesNotContain("example", k, StringComparison.OrdinalIgnoreCase));
    }

    /// A model that has read its accounts, with marks as they were saved before entries shared them.
    private async Task<(MainModel Model, List<string> Alerts)> Told(string mark, DateTimeOffset? resets, params string[] names)
    {
        backend.ChatGpts.Remove("other");
        var (model, alerts) = (await Loaded(), new List<string>());
        model.Alert += (title, _) => { if (title.StartsWith("ChatGPT")) alerts.Add(title); };
        foreach (var name in names) model.Settings.Alerted[$"{MainModel.Key(Row(model, name).Account)}|{mark}"] = resets;
        clock.Now = clock.Now.AddMinutes(2);
        return (model, alerts);
    }

    [Theory]
    [InlineData("first")]
    [InlineData("second")]
    public async Task What_one_entry_told_before_is_known_to_both(string name)
    {
        var (model, alerts) = await Told("5-hour|below 10", AppTests.Now.AddHours(3), name);
        backend.Left = 5;
        await model.RefreshOneAsync(Row(model, "first"));
        clock.Now = clock.Now.AddMinutes(2);
        await model.RefreshOneAsync(Row(model, "second"));
        Assert.Empty(alerts);
        Assert.DoesNotContain(model.Settings.Alerted.Keys, k => k.StartsWith(MainModel.Key(Row(model, name).Account)));
    }

    [Fact]
    public async Task An_old_mark_that_the_other_entry_lacks_says_nothing()
    {
        // The checks of the first one were off when the second one told that it is back.
        var (model, alerts) = await Told("weekly|used up", AppTests.Now.AddDays(-1), "first");
        await model.RefreshOneAsync(Row(model, "first"));
        Assert.Empty(alerts);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(-1, false)]
    [InlineData(3, true)]
    [InlineData(null, false)]
    public async Task That_a_limit_is_back_is_told_once_after_an_update(int? days, bool pair)
    {
        if (!pair) backend.ChatGpts.Remove("second");
        // Three days ahead is back before its time, as after using a saved reset.
        var (model, alerts) = await Told("weekly|used up", days is { } d ? AppTests.Now.AddDays(d) : null, pair ? ["first", "second"] : ["first"]);
        await model.RefreshOneAsync(Row(model, "first"));
        clock.Now = clock.Now.AddMinutes(2);
        await model.RefreshOneAsync(Row(model, pair ? "second" : "first"));
        Assert.Equal(["ChatGPT account can be used again"], alerts);
    }

    [Fact]
    public async Task An_entry_with_its_checks_off_takes_no_part()
    {
        backend.PausedChatGpt = "first";
        var model = await Loaded();
        Assert.Equal(["other", "second"], Asked().Order());
        Assert.Equal((0, 2, ""), (Row(model, "first").RawLimits.Count, Row(model, "second").Limits.Count, Row(model, "second").SharedText));
    }

    [Fact]
    public async Task Claude_accounts_with_the_same_figures_are_not_taken_for_one()
    {
        backend.EveryoneSignedIn = true;
        var model = await Loaded();
        Assert.All(model.Rows.Where(r => r.Account.Provider == Provider.Claude), r => Assert.Equal((2, ""), (r.Limits.Count, r.SharedText)));
    }

    [Fact]
    public void The_choice_is_on_at_first_and_is_kept()
    {
        var root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            Assert.True(Settings.Load(root).ListOnce);
            new Settings { ListOnce = false }.Save(root);
            Assert.False(Settings.Load(root).ListOnce);
        }
        finally { Directory.Delete(root, true); }
    }
}
