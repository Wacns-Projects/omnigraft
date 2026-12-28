using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// Three entries of Claude: the default one, "work" and "new".
public sealed class SameClaudeTests
{
    public SameClaudeTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static readonly ClaudeLogin Own = new("own", "a"), OwnElsewhere = new("own", "b"), Team = new("team", "c"), Nameless = new(null, "d"), OtherNameless = new(null, "e");
    private readonly Clock clock = new();
    private readonly FakeBackend backend = new() { EveryoneSignedIn = true, Left = 50 };

    private void SignedIn(string name, ClaudeLogin? app, ClaudeLogin? command = null, string? readWith = null)
    {
        backend.Claudes[name] = new(app, command);
        backend.Sources[name] = readWith ?? (app is null ? LimitSource.Command : LimitSource.App);
    }

    private async Task<MainModel> Loaded(bool read = true)
    {
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        if (read) await model.RefreshAsync();
        return model;
    }

    private static AccountRow Row(MainModel model, string name) => model.Rows.Single(r => r.Name == name && r.Provider == Provider.Claude);
    private static AppGroup Claude(MainModel model) => model.Groups.Single(g => g.Provider == Provider.Claude);
    private const string Unsure = "OmniGraft can’t tell whether another Claude entry shares these limits.";

    [Fact]
    public async Task Two_entries_with_the_same_sign_in_show_its_limits_once_with_both_names()
    {
        SignedIn("default", Own);
        SignedIn("work", OwnElsewhere);
        SignedIn("new", Team);
        var model = await Loaded();
        var (first, work, other) = (Row(model, "Default"), Row(model, "work"), Row(model, "new"));
        Assert.Equal((2, 0, 2), (first.Limits.Count, work.Limits.Count, other.Limits.Count));
        Assert.Equal(("Also used by “work”.", "Same account as “Default”.", ""), (first.SharedText, work.SharedText, other.SharedText));
        // Both are told apart from the third for certain.
        Assert.Equal(("", "", ""), (first.UsesText, work.UsesText, other.UsesText));
        Assert.StartsWith("On average over 2 accounts", Claude(model).Together);
        Assert.Equal(["Default", "new"], model.Lowest.Select(r => r.Name).Order());

        model.ListOnce = false;
        Assert.Equal((2, 2), (first.Limits.Count, work.Limits.Count));
        Assert.Equal(("Uses the same allowance as “work”.", "Uses the same allowance as “Default”."), (first.SharedText, work.SharedText));
        // The view changes nothing about what is added up.
        Assert.StartsWith("On average over 2 accounts", Claude(model).Together);
    }

    [Fact]
    public async Task A_sign_in_that_was_copied_joins_those_that_have_it()
    {
        SignedIn("default", Own);
        // Its token is that of the first, and nothing else about it is known.
        SignedIn("work", null, new(null, Own.Token));
        SignedIn("new", OwnElsewhere);
        var model = await Loaded();
        Assert.Equal("Also used by “work” and “new”.", Row(model, "Default").SharedText);
        Assert.Equal("", Claude(model).Together);
        // These two have nothing in common but the first.
        model.ListOnce = false;
        Assert.Equal("Uses the same allowance as “Default” and “new”.", Row(model, "work").SharedText);
        Assert.Equal("Uses the same allowance as “Default” and “work”.", Row(model, "new").SharedText);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Sign_ins_that_name_nobody_are_never_joined(bool once)
    {
        SignedIn("default", null, Nameless);
        SignedIn("work", null, OtherNameless);
        SignedIn("new", new(null, null));
        var model = await Loaded();
        model.ListOnce = once;
        Assert.All(Claude(model).Rows, r => Assert.Equal((2, "", Unsure), (r.Limits.Count, r.SharedText, r.UsesText)));
        Assert.StartsWith("On average over 3 entries", Claude(model).Together);
        Assert.Contains("Some may use the same account.", Claude(model).Together);
    }

    [Fact]
    public async Task An_entry_with_two_sign_ins_shows_both()
    {
        SignedIn("default", Own, Nameless);
        SignedIn("work", Team, new(null, Own.Token));
        SignedIn("new", Team with { Token = "z" }, new(null, "z"));
        var model = await Loaded();
        var (first, work, both) = (Row(model, "Default"), Row(model, "work"), Row(model, "new"));
        // Only what one of the two is read with counts, so the first two stay apart.
        Assert.Equal((2, 2, 0), (first.Limits.Count, work.Limits.Count, both.Limits.Count));
        Assert.Equal("Also signed in: Claude Code. Its limits aren’t read.", first.UsesText);
        Assert.Equal("Also signed in: Claude Code, with the same account as “Default”.", work.UsesText);
        Assert.Equal("Also signed in: Claude Code, with the same account.", both.UsesText);

        model.ListOnce = false;
        Assert.Equal("Also signed in: Claude Code. Its limits aren’t read.", first.SharedText);
        Assert.Equal("Uses the same allowance as “new”.\nAlso signed in: Claude Code, with the same account as “Default”.", work.SharedText);
        Assert.Equal("", work.UsesText);
    }

    [Fact]
    public async Task Until_one_of_two_sign_ins_was_used_it_is_not_said_whose_limits_come()
    {
        SignedIn("default", Own, Nameless);
        SignedIn("work", Own);
        backend.UsageProblem = new GraftException("Down");
        var model = await Loaded();
        Assert.Equal(("", ""), (Row(model, "Default").SharedText, Row(model, "work").SharedText));
        Assert.StartsWith("Signed in twice", Row(model, "Default").UsesText);
    }

    [Fact]
    public async Task Figures_from_before_somebody_else_signed_in_join_nobody()
    {
        // Nothing says whose those were, so they stay until there are newer ones.
        SignedIn("default", OtherNameless);
        SignedIn("work", Own);
        backend.Limits["default"] = Has(25);
        var model = await Loaded();
        SignedIn("default", Own);
        backend.UsageProblem = new GraftException("Down");
        clock.Now += TimeSpan.FromMinutes(20);
        await model.RefreshAsync();
        Assert.Equal((25, 50, ""), (Row(model, "Default").Limits[0].Remaining, Row(model, "work").Limits[0].Remaining, Row(model, "work").SharedText));
        backend.UsageProblem = null;
        clock.Now += TimeSpan.FromMinutes(20);
        await model.RefreshAsync();
        Assert.Equal("Same account as “Default”.", Row(model, "work").SharedText);
    }

    [Fact]
    public async Task Whoever_signs_in_to_the_account_of_another_entry_sees_its_figures_and_none_from_before()
    {
        SignedIn("default", Team);
        SignedIn("work", Own);
        (backend.Limits["default"], backend.UsageProblems["new"]) = (Has(25), new GraftException("Down"));
        var model = await Loaded();
        SignedIn("default", Own);
        backend.UsageProblems["default"] = new GraftException("Down");
        clock.Now += TimeSpan.FromMinutes(4);
        await model.RefreshOneAsync(Row(model, "Default"));
        Assert.Equal((50, 0, "Also used by “work”."), (Row(model, "Default").Limits[0].Remaining, Row(model, "Default").RawLimits.Count, Row(model, "Default").SharedText));
    }

    [Fact]
    public async Task The_choice_and_what_belongs_together_last_over_a_restart()
    {
        SignedIn("default", Own);
        SignedIn("work", OwnElsewhere);
        backend.SettingsIn = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        using var gone = new Gone(backend.SettingsIn);
        var model = await Loaded();
        await model.Saved;
        // Nothing can be read any more, so all comes from what was saved.
        backend.UsageProblem = new GraftException("Down");
        clock.Now += TimeSpan.FromMinutes(5);
        var again = await Loaded();
        Assert.Equal((2, 0, "Same account as “Default”."), (Row(again, "Default").Limits.Count, Row(again, "work").Limits.Count, Row(again, "work").SharedText));
        again.ListOnce = false;
        await again.Saved;
        clock.Now += TimeSpan.FromMinutes(5);
        var third = await Loaded();
        Assert.Equal((false, 2, 2), (third.ListOnce, Row(third, "Default").Limits.Count, Row(third, "work").Limits.Count));
    }

    private sealed class Gone(string folder) : IDisposable { public void Dispose() => Directory.Delete(folder, true); }

    [Fact]
    public async Task An_entry_listed_at_another_still_says_that_its_own_check_failed()
    {
        SignedIn("default", Own);
        SignedIn("work", OwnElsewhere);
        var model = await Loaded();
        backend.UsageProblems["work"] = new GraftException("Its sign-in has expired.");
        clock.Now += TimeSpan.FromMinutes(20);
        await model.RefreshAsync();
        var work = Row(model, "work");
        Assert.Equal((0, "Same account as “Default”.", true, "Its sign-in has expired."), (work.Limits.Count, work.SharedText, work.UsageFailed, work.ShownNote));
        Assert.Equal("", Row(model, "Default").ShownNote);
        backend.UsageProblems.Clear();
        clock.Now += TimeSpan.FromMinutes(20);
        await model.RefreshAsync();
        Assert.Equal("", work.ShownNote);
    }

    private static List<Limit> Has(double left) => [new("5-hour", left, AppTests.Now.AddHours(3)), new("weekly", 60, AppTests.Now.AddDays(3))];

    /// What is left of the 5-hour limit in each place that shows it.
    private static (double? List, double? Panel, double? Mini, double? Lowest, double? Tray) Everywhere(MainModel model, string listed) =>
        (Row(model, listed).Limits.FirstOrDefault()?.Remaining, model.Rows.Where(r => r.Provider == Provider.Claude).Select(r => r.PanelTightest).OfType<LimitRow>().FirstOrDefault()?.Remaining,
            MiniLimits.Of(model).Where(m => m.Provider == Provider.Claude).SelectMany(m => m.Limits).FirstOrDefault()?.Remaining,
            model.Lowest.FirstOrDefault(r => r.Provider == Provider.Claude)?.Usable, model.TrayIcons[0].Shown);

    /// Two entries of one account and nothing else that has figures.
    private async Task<MainModel> Pair()
    {
        SignedIn("default", Own);
        SignedIn("work", OwnElsewhere);
        backend.UsageProblems["new"] = new GraftException("Down");
        var model = await Loaded();
        model.Settings.TrayShows = Settings.LowestLimit;
        return model;
    }

    [Theory]
    [InlineData("work")]
    [InlineData("Default")]
    public async Task The_newest_reading_of_any_entry_shows_everywhere(string read)
    {
        var model = await Pair();
        Assert.Equal((50, 50, 50, 50, 50), Everywhere(model, "Default"));
        clock.Now += TimeSpan.FromMinutes(4);
        (backend.Limits["default"], backend.Limits["work"]) = (Has(read == "work" ? 77 : 3), Has(read == "work" ? 3 : 77));
        await model.RefreshOneAsync(Row(model, read));
        Assert.Equal((3, 3, 3, 3, 3), Everywhere(model, "Default"));
        var (first, work) = (Row(model, "Default"), Row(model, "work"));
        Assert.Equal((clock.Now, clock.Now, "Low"), (first.ReadAt, work.ReadAt, first.Badge));
        Assert.Contains(LimitDetail.Lines(first, first.Chosen[0].Limit, "5-hour", model.Settings, clock.Now), l => l.Name == "Read" && l.Value == Wording.Capital(Wording.At(clock.Now, clock.Now)));
        model.ListOnce = false;
        Assert.Equal((3, 3), (first.Limits[0].Remaining, work.Limits[0].Remaining));
        // Each keeps what it has read itself.
        Assert.Equal(read == "work" ? (50, 3) : (3, 50), (first.RawLimits[0].Remaining, work.RawLimits[0].Remaining));
    }

    [Fact]
    public async Task The_average_goes_by_the_newest_reading()
    {
        SignedIn("default", Own);
        SignedIn("work", OwnElsewhere);
        SignedIn("new", Team);
        var model = await Loaded();
        clock.Now += TimeSpan.FromMinutes(4);
        backend.Limits["work"] = Has(20);
        await model.RefreshOneAsync(Row(model, "work"));
        Assert.StartsWith("On average over 2 accounts: 5-hour 35% left", Claude(model).Together);
        Assert.Equal((Standing.None, Standing.None, Standing.MostLeft), (Row(model, "Default").Standing, Row(model, "work").Standing, Row(model, "new").Standing));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task No_filter_or_search_changes_what_shows_outside_the_main_window(bool hadFigures)
    {
        SignedIn("default", Own);
        SignedIn("work", OwnElsewhere);
        backend.UsageProblems["new"] = new GraftException("Down");
        var expired = new GraftException("Its sign-in has expired.");
        if (!hadFigures) backend.UsageProblems["work"] = expired;
        var model = await Loaded();
        model.Settings.TrayShows = Settings.LowestLimit;
        backend.UsageProblems["work"] = expired;
        clock.Now += TimeSpan.FromMinutes(20);
        backend.Limits["default"] = Has(42);
        await model.RefreshAsync();
        var (first, work) = (Row(model, "Default"), Row(model, "work"));
        string Outside() => string.Join("|", MiniLimits.Of(model).Select(m => $"{m.Name} {string.Join(",", m.Limits.Select(l => l.Spoken))} {m.Note} {m.Details}"))
            + string.Join("|", model.Rows.Select(r => $"{r.Name} {r.PanelTightest} {string.Join(",", r.PanelOthers)} {r.PanelShared} {r.PanelBadge} {r.PanelNote} {r.PanelAge} {r.PanelReadWith} {r.TrayText}"))
            + string.Join("|", model.Lowest.Select(r => r.FullName)) + model.TrayIcons[0].Words;
        var before = Outside();
        Assert.Equal((42, 42, 42, 42, 42), Everywhere(model, "Default"));
        foreach (var filter in new Action[] { () => model.Filter = Filter.Attention, () => model.Search = "work", () => model.Search = "nothing like it" })
        {
            model.ShowAll();
            filter();
            Assert.Equal(before, Outside());
            if (!work.IsMatch) continue;
            // The good figures are listed at the entry that is left, beside what is wrong with it.
            Assert.Equal((false, 42, 2, 0), (first.IsMatch, work.Limits[0].Remaining, work.Limits.Count, first.Limits.Count));
            Assert.Equal((true, "Its sign-in has expired.", "Also used by “Default”.", "Same account as “work”."), (work.UsageFailed, work.ShownNote, work.SharedText, first.SharedText));
        }
        Assert.Equal((first, null), (work.StandsAt, first.StandsAt));
    }

    [Fact]
    public async Task A_failure_leaves_the_figures_of_the_others_current_until_all_have_failed()
    {
        var model = await Pair();
        var read = clock.Now;
        backend.UsageProblems["default"] = new GraftException("Down here.");
        clock.Now += TimeSpan.FromMinutes(4);
        await model.RefreshOneAsync(Row(model, "Default"));
        var first = Row(model, "Default");
        Assert.Equal((true, "Down here.", 50), (first.IsCurrent, first.ShownNote, first.Limits[0].Remaining));
        Assert.Equal((50, 50, 50, 50, 50), Everywhere(model, "Default"));
        backend.UsageProblems["work"] = new GraftException("Down there.");
        await model.RefreshOneAsync(Row(model, "work"));
        Assert.Equal((false, $"Shown as of {Wording.At(read, clock.Now)}. Down here.", "Down there."), (first.IsCurrent, first.ShownNote, Row(model, "work").ShownNote));
        Assert.Empty(model.Lowest);
    }

    [Fact]
    public async Task A_reading_that_comes_while_the_other_is_read_shows_at_once()
    {
        var model = await Pair();
        var answer = backend.Answers["default"] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        clock.Now += TimeSpan.FromMinutes(4);
        backend.Limits["work"] = Has(30);
        var reading = model.RefreshOneAsync(Row(model, "Default"));
        await model.RefreshOneAsync(Row(model, "work"));
        Assert.False(reading.IsCompleted);
        Assert.Equal((30, 30, 30, 30, 30), Everywhere(model, "Default"));
        clock.Now += TimeSpan.FromSeconds(5);
        backend.Limits["default"] = Has(29);
        answer.SetResult();
        await reading;
        Assert.Equal((29, 29, 29, 29, 29), Everywhere(model, "Default"));
    }

    [Fact]
    public async Task Entries_part_when_somebody_else_signs_in_at_one_and_no_old_figures_stay()
    {
        var model = await Pair();
        // Another person of the same organisation, so that only the sign-in itself tells.
        SignedIn("work", Team);
        backend.UsageProblems["work"] = new GraftException("Down");
        clock.Now += TimeSpan.FromMinutes(4);
        backend.Limits["default"] = Has(11);
        await model.RefreshOneAsync(Row(model, "Default"));
        var (first, work) = (Row(model, "Default"), Row(model, "work"));
        void Parted() => Assert.Equal((0, 0, 0, "", "", 11), (work.RawLimits.Count, work.Chosen.Count, work.Limits.Count, work.SharedText, first.SharedText, first.Limits[0].Remaining));
        Parted();
        // Its own look comes at the next chance, and brings nothing back.
        await model.RefreshDueAsync();
        Assert.Contains("work", backend.Reads.TakeLast(2));
        Parted();
    }

    [Fact]
    public async Task An_entry_shows_no_figures_of_the_old_account_while_the_new_one_is_read()
    {
        var model = await Pair();
        SignedIn("work", Team);
        var answer = backend.Answers["work"] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var before = backend.Reads.Count;
        clock.Now += TimeSpan.FromMinutes(4);
        var reading = model.RefreshOneAsync(Row(model, "work"));
        while (backend.Reads.Count == before) await Task.Delay(5);
        Assert.Equal((0, "", ""), (Row(model, "work").Chosen.Count, Row(model, "work").SharedText, Row(model, "Default").SharedText));
        backend.Limits["work"] = Has(88);
        answer.SetResult();
        await reading;
        Assert.Equal((88, 50), (Row(model, "work").Limits[0].Remaining, Row(model, "Default").Limits[0].Remaining));
    }

    [Fact]
    public async Task An_answer_for_another_sign_in_than_was_looked_at_joins_nobody()
    {
        var model = await Pair();
        var answer = backend.Answers["work"] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var before = backend.Reads.Count;
        clock.Now += TimeSpan.FromMinutes(4);
        backend.Limits["work"] = Has(7);
        var reading = model.RefreshOneAsync(Row(model, "work"));
        while (backend.Reads.Count == before) await Task.Delay(5);
        // Somebody else signs in after the look and before the reading.
        SignedIn("work", Team);
        answer.SetResult();
        await reading;
        Assert.Equal((50, ""), (Row(model, "Default").Limits[0].Remaining, Row(model, "Default").SharedText));
    }

    [Fact]
    public async Task After_a_restart_the_newer_of_the_saved_figures_show_with_their_time()
    {
        var model = await Pair();
        clock.Now += TimeSpan.FromMinutes(4);
        var read = clock.Now;
        backend.Limits["work"] = Has(12);
        await model.RefreshOneAsync(Row(model, "work"));
        await model.Saved;
        backend.UsageProblem = new GraftException("Down");
        clock.Now += TimeSpan.FromMinutes(5);
        var again = Row(await Loaded(), "Default");
        Assert.Equal((12, $"Shown as of {Wording.At(read, clock.Now)}. Down"), (again.Limits[0].Remaining, again.ShownNote));
    }

    [Fact]
    public async Task The_history_holds_what_each_of_them_has_read()
    {
        backend.Organisation = "org";
        backend.Source = LimitSource.App;
        var model = await Pair();
        clock.Now += TimeSpan.FromMinutes(4);
        backend.Limits["work"] = Has(30);
        await model.RefreshOneAsync(Row(model, "work"));
        Assert.Equal([50, 50, 30], (await model.HistoryAsync(Row(model, "Default"))).Where(r => r.Name == "5-hour").Select(r => r.Left));
        SignedIn("work", Team);
        clock.Now += TimeSpan.FromMinutes(4);
        await model.RefreshOneAsync(Row(model, "work"));
        Assert.Equal([50], (await model.HistoryAsync(Row(model, "Default"))).Where(r => r.Name == "5-hour").Select(r => r.Left));
    }

    [Fact]
    public async Task The_history_of_a_colleague_who_used_the_entry_before_is_nobody_elses()
    {
        // Both belong to one organisation, which is all that Who says.
        backend.Organisation = "org";
        backend.Source = LimitSource.App;
        SignedIn("default", Own);
        SignedIn("work", Team);
        backend.Limits["work"] = Has(80);
        var model = await Loaded();
        SignedIn("work", OwnElsewhere);
        backend.Limits["work"] = Has(30);
        clock.Now += TimeSpan.FromMinutes(4);
        await model.RefreshOneAsync(Row(model, "work"));
        async Task<List<double>> Past(string name) => (await model.HistoryAsync(Row(model, name))).Where(r => r.Name == "5-hour").Select(r => r.Left).ToList();
        Assert.Equal("Also used by “work”.", Row(model, "Default").SharedText);
        Assert.Equal([50, 30], await Past("Default"));
        Assert.Equal([50, 30], await Past("work"));
        // A reading from before 0.7.0 doesn't say which of the two it is of, so it stays where it was made.
        backend.History["work"] = [.. backend.History["work"].Select(r => r with { Person = null })];
        Assert.Equal([50], await Past("Default"));
        Assert.Equal([80, 50, 30], (await Past("work")).OrderDescending());
    }

    [Fact]
    public async Task Readings_that_name_nobody_stay_in_the_history_of_the_entry_that_made_them()
    {
        SignedIn("default", null, Nameless);
        SignedIn("work", null, OtherNameless);
        backend.Limits["work"] = Has(80);
        var model = await Loaded();
        // The sign-in of the first is copied there, so what was read before is of somebody else.
        SignedIn("work", null, Nameless);
        backend.Limits["work"] = Has(30);
        clock.Now += TimeSpan.FromMinutes(4);
        await model.RefreshOneAsync(Row(model, "work"));
        var first = Row(model, "Default");
        Assert.Equal((30, "Also used by “work”."), (first.Limits[0].Remaining, first.SharedText));
        Assert.Equal([50], (await model.HistoryAsync(first)).Where(r => r.Name == "5-hour").Select(r => r.Left));
    }

    [Theory]
    [InlineData("work")]
    [InlineData("Default")]
    public async Task Choosing_the_other_sign_in_leaves_the_figures_of_the_others_in_view(string last)
    {
        SignedIn("default", Own);
        SignedIn("work", OwnElsewhere, new(null, Own.Token));
        var model = await Loaded();
        model.ListOnce = false;
        clock.Now += TimeSpan.FromMinutes(4);
        backend.Limits[last == "work" ? "work" : "default"] = Has(30);
        await model.RefreshOneAsync(Row(model, last));
        backend.Answers["work"] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await model.DescribeAsync(Row(model, "work"), "", "", false, LimitSource.Command);
        // What the entry had read itself is gone, and nothing else.
        var left = last == "work" ? 50 : 30;
        Assert.Equal((left, left, 0), (Row(model, "Default").Limits[0].Remaining, Row(model, "work").Limits[0].Remaining, Row(model, "work").RawLimits.Count));
    }

    [Fact]
    public async Task Each_entry_tells_what_it_has_read_itself()
    {
        var model = await Pair();
        List<string> told = [];
        model.Alert += (_, text) => told.Add(text);
        clock.Now += TimeSpan.FromMinutes(4);
        backend.Limits["work"] = Has(3);
        await model.RefreshOneAsync(Row(model, "work"));
        clock.Now += TimeSpan.FromMinutes(1);
        backend.Limits["default"] = Has(2);
        await model.RefreshOneAsync(Row(model, "Default"));
        Assert.Equal(["work: 5-hour limit, 3% left", "Default: 5-hour limit, 2% left"], told.Select(t => t.Split('.')[0]));
    }

    [Fact]
    public async Task That_a_limit_is_back_says_nothing_of_what_another_entry_had_read()
    {
        var model = await Pair();
        List<string> told = [];
        model.Alert += (title, text) => told.Add(title + ": " + text);
        async Task Read(string name, double five, double week)
        {
            clock.Now += TimeSpan.FromMinutes(2);
            backend.Limits[name.ToLowerInvariant()] = [Has(five)[0], new("weekly", week, AppTests.Now.AddDays(3))];
            await model.RefreshOneAsync(Row(model, name));
        }
        await Read("Default", 0, 60);
        await Read("work", 50, 0);
        told.Clear();
        await Read("Default", 50, 60);
        Assert.StartsWith("Claude account can be used again: Default: 5-hour", Assert.Single(told));
        Assert.DoesNotContain("still used up", told[0]);
    }

    [Fact]
    public async Task Which_sign_in_was_used_is_only_said_beside_what_was_read_with_it()
    {
        SignedIn("default", null, new(null, OwnElsewhere.Token));
        SignedIn("work", OwnElsewhere);
        var model = await Loaded();
        clock.Now += TimeSpan.FromMinutes(2);
        await model.RefreshOneAsync(Row(model, "Default"));
        Assert.Equal("Read with Claude Code’s sign-in.", Row(model, "Default").ReadWith);
        clock.Now += TimeSpan.FromMinutes(2);
        await model.RefreshOneAsync(Row(model, "work"));
        Assert.Equal(("", "Also used by “work”."), (Row(model, "Default").ReadWith, Row(model, "Default").SharedText));
    }

    [Fact]
    public async Task What_an_entry_says_of_its_own_reading_does_not_stand_beside_newer_figures()
    {
        SignedIn("default", Own, new(null, "x"));
        SignedIn("work", OwnElsewhere, new(null, "y"));
        backend.Limits["default"] = [];
        var model = await Loaded();
        var first = Row(model, "Default");
        Assert.Contains("reports no usage limits", first.UsageNote);
        Assert.Equal((50, "", "", ""), (first.Limits[0].Remaining, first.ShownNote, first.PanelNote, first.ReadWith));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Hidden_limits_and_checks_turned_off_stay_so_in_both_views(bool once)
    {
        SignedIn("default", Own);
        SignedIn("work", OwnElsewhere);
        SignedIn("new", OwnElsewhere);
        backend.PausedWork = true;
        var model = await Loaded();
        model.SaveLimitChoices([new(Provider.Claude, "weekly", Hidden: true)]);
        model.ListOnce = once;
        var (first, work, other) = (Row(model, "Default"), Row(model, "work"), Row(model, "new"));
        Assert.Equal((1, 0, once ? 0 : 1), (first.Limits.Count, work.Limits.Count, other.Limits.Count));
        Assert.All(first.Limits.Concat(other.Limits), l => Assert.Equal("5-hour", l.Name));
        Assert.Equal(("", "", "Usage checks are off for this account."), (work.SharedText, work.UsesText, work.UsageNote));
        Assert.DoesNotContain("work", first.SharedText);
        Assert.DoesNotContain("work", backend.Reads);
    }

    [Fact]
    public async Task Each_entry_keeps_its_own_level_and_is_told_about_by_its_own_name()
    {
        SignedIn("default", Own);
        SignedIn("work", OwnElsewhere);
        var model = new MainModel(backend, () => clock.Now);
        List<string> told = [];
        model.Alert += (_, text) => told.Add(text);
        await model.LoadAsync();
        model.ChooseLevel(MainModel.LinkTo(Row(model, "work")), false, "50");
        await model.RefreshAsync();
        Assert.Null(Row(model, "work").LevelsAt);
        // It runs low while its limits are listed at the other one.
        Assert.Same(Row(model, "Default"), Row(model, "work").ListedAt);
        Assert.Empty(told);
        backend.Left = 30;
        clock.Now += TimeSpan.FromMinutes(20);
        await model.RefreshAsync();
        Assert.StartsWith("work: 5-hour limit", Assert.Single(told));
    }

    [Fact]
    public async Task The_most_left_is_one_allowance_at_all_its_entries()
    {
        SignedIn("default", Own);
        SignedIn("work", OwnElsewhere);
        SignedIn("new", Team);
        backend.Limits["new"] = [new("5-hour", 20, AppTests.Now.AddHours(3))];
        var model = await Loaded();
        model.ListOnce = false;
        Assert.Equal((Standing.MostLeft, Standing.MostLeft), (Row(model, "Default").Standing, Row(model, "work").Standing));
    }
}
