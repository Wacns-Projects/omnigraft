using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>What the list shows, in which order, and what it says about each account.</summary>
public sealed class ListingTests
{
    public ListingTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Week = TimeSpan.FromDays(7), FiveHours = TimeSpan.FromHours(5);

    private static AccountRow Row(string name, params Limit[] limits)
    {
        var row = new AccountRow(new() { Provider = Provider.Claude, Name = name, DataDir = @"X:\" + name, HomeDir = @"X:\h" + name }, true) { RawLimits = limits };
        row.Chosen = Listing.Choose(limits, Provider.Claude, new());
        return row;
    }

    private static AccountRow Weekly(string name, double left, double days = 4) => Row(name, new Limit("Weekly", left, Now.AddDays(days), Week));

    private static string Names(IEnumerable<AccountRow> rows) => string.Join(" ", rows.Select(r => r.Name));

    [Fact]
    public void Accounts_sort_with_unknown_ones_last()
    {
        AccountRow[] rows = [Weekly("a", 50, 1), Row("none"), Weekly("b", 5, 3), Weekly("c", 90, 2)];
        (rows[1].IsOpen, rows[2].Plan, rows[3].Plan) = (true, "Pro", "Max 5x");
        Assert.Equal("a none b c", Names(Listing.Sort(rows, SortBy.MyOrder)));
        Assert.Equal("b a c none", Names(Listing.Sort(rows, SortBy.LeastLeft)));
        Assert.Equal("c a b none", Names(Listing.Sort(rows, SortBy.MostLeft)));
        Assert.Equal("a c b none", Names(Listing.Sort(rows, SortBy.SoonestReset)));
        Assert.Equal("c b a none", Names(Listing.Sort(rows, SortBy.Plan)));
        Assert.Equal("none a b c", Names(Listing.Sort(rows, SortBy.OpenFirst)));
    }

    [Theory]
    [InlineData("Team", "Team plan, team account")]
    [InlineData("Business", "Business plan, team account")]
    [InlineData("Enterprise", "Enterprise plan, team account")]
    [InlineData("Edu", "Edu plan")]
    [InlineData("Max 5x", "Max 5x plan")]
    [InlineData("", "")]
    public void Team_accounts_are_marked_by_their_plan(string plan, string text)
    {
        var row = Row("a");
        row.Plan = plan;
        var team = text.EndsWith("team account");
        Assert.Equal((text, team, team), (row.PlanText, row.Spoken.Contains("team account"), row.Matches("team")));
        Assert.Equal(plan.Length == 0 ? null : team, new UsageReport([], plan.Length == 0 ? null : plan).IsTeam);
        row.SignIn = new(false, null);
        Assert.Equal("", row.PlanText);
    }

    [Fact]
    public void What_stands_out_is_the_most_urgent_thing()
    {
        AccountRow[] rows = [Weekly("out", 0), Weekly("low", 9.9), Weekly("soon", 60, 0.5), Weekly("most", 80), Weekly("plain", 70), Weekly("old", 99), Weekly("failed", 1)];
        rows[5].Restored = rows[6].UsageFailed = true;
        Listing.Rank(rows, new(), Now);
        Assert.Equal([Standing.UsedUp, Standing.Low, Standing.ResetsSoon, Standing.MostLeft, Standing.None, Standing.None, Standing.None], rows.Select(r => r.Standing));
        Assert.Equal("out low", Names(rows.Where(r => Listing.Fits(r, Filter.Low))));
        Assert.Equal("soon most plain", Names(rows.Where(r => Listing.Fits(r, Filter.Plenty))));
        Assert.Equal("failed", Names(rows.Where(r => Listing.Fits(r, Filter.Attention))));
        // Neither of two equals is the best, and one alone has nothing to be compared with.
        AccountRow[] equal = [Weekly("a", 80), Weekly("b", 80)];
        Listing.Rank(equal, new(), Now);
        Assert.All(equal, r => Assert.Equal(Standing.None, r.Standing));
        Listing.Rank([equal[0]], new(), Now);
        Assert.Equal(Standing.None, equal[0].Standing);
        // Every 5-hour limit resets soon.
        var five = Row("five", new Limit("5-hour", 60, Now.AddHours(1), FiveHours));
        Listing.Rank([five], new(), Now);
        Assert.Equal(Standing.None, five.Standing);
    }

    [Fact]
    public void Together_averages_the_current_figures_of_an_app()
    {
        AccountRow[] rows = [Weekly("a", 40), Weekly("b", 5), Weekly("old", 100)];
        rows[2].Restored = true;
        Listing.Rank(rows, new(), Now);
        Assert.Equal("On average over 2 accounts: Weekly 22% left. 1 is running low.", Listing.Together(rows, new()));
        Assert.Equal("On average over 2 accounts: Weekly 78% used. 1 is running low.", Listing.Together(rows, new() { ShowUsed = true }));
        Assert.Equal("", Listing.Together(rows[1..], new()));
        Assert.Equal("", Listing.Together([Weekly("a", 40), Row("b", new Limit("30-day", 9, null))], new()));
    }

    [Fact]
    public void Limits_are_hidden_renamed_and_ordered_for_one_app_only()
    {
        Limit[] limits = [new("5-hour", 50, null), new("Weekly", 20, null), new("New", 10, null)];
        var settings = new Settings { Limits = { new(Provider.Claude, "Weekly", "Week"), new(Provider.Claude, "5-hour", Hidden: true) } };
        Assert.Equal(["Week", "New"], Listing.Choose(limits, Provider.Claude, settings).Select(l => l.Label));
        Assert.Equal(["5-hour", "Weekly", "New"], Listing.Choose(limits, Provider.ChatGpt, settings).Select(l => l.Label));
        settings.TightestFirst = true;
        Assert.Equal(["New", "Week"], Listing.Choose(limits, Provider.Claude, settings).Select(l => l.Label));
    }

    [Fact]
    public void Pinned_limits_stay_at_the_top()
    {
        Limit[] limits = [new("5-hour", 50, null), new("Weekly", 90, null), new("Opus", 80, null), new("Design", 5, null), new("New", 10, null)];
        var settings = new Settings
        {
            Limits = { new(Provider.Claude, "5-hour"), new(Provider.Claude, "Weekly", "Week", Pinned: true), new(Provider.Claude, "Opus", Pinned: true), new(Provider.Claude, "Design", Hidden: true, Pinned: true) },
        };
        string Order(Provider app) => string.Join(" ", Listing.Choose(limits, app, settings).Select(l => l.Label));
        Assert.Equal("Week Opus 5-hour New", Order(Provider.Claude));
        Assert.Equal("5-hour Weekly Opus Design New", Order(Provider.ChatGpt));
        // The pinned ones keep the person's order even then.
        settings.TightestFirst = true;
        Assert.Equal("Week Opus New 5-hour", Order(Provider.Claude));
    }

    [Fact]
    public async Task One_line_shows_the_pinned_limit_and_the_badge_still_warns_about_another()
    {
        var model = await Demo();
        var work = model.Rows.Single(r => r.Name == "work" && r.Account.Provider == Provider.Claude);
        Assert.Equal("5-hour", work.Tightest!.Name);
        var (left, tray) = (work.Usable, work.TrayText);
        model.SaveLimitChoices(model.LimitChoices().Select(c => c with { Pinned = c.Name == "Weekly" }));
        Assert.Equal("Weekly", work.Tightest!.Name);
        Assert.Equal("Weekly", work.Limits[0].Name);
        Assert.Equal(("Low", left, tray), (work.Badge, work.Usable, work.TrayText));
        // The dialog lists them as the accounts do.
        Assert.Equal(["Weekly", "5-hour"], model.LimitChoices().Take(2).Select(c => c.Name));
    }

    [Fact]
    public async Task A_pinned_limit_does_not_hide_a_low_one_when_the_figures_are_old()
    {
        var model = await Demo();
        model.SaveLimitChoices(model.LimitChoices().Select(c => c with { Pinned = c.Name == "Weekly" }));
        var work = model.Rows.Single(r => r.Name == "work" && r.Account.Provider == Provider.Claude);
        // Neither has a badge that would tell.
        work.UsageFailed = true;
        Assert.Equal("5-hour", work.Tightest!.Name);
        (work.UsageFailed, work.Restored) = (false, true);
        Assert.Equal("5-hour", work.Tightest!.Name);
        model.RedBelow = 1;
        Assert.Equal((true, "Weekly"), (work.Restored, work.Tightest!.Name));
    }

    [Fact]
    public void Every_control_for_a_limit_names_its_app()
    {
        var spoken = new[] { Provider.Claude, Provider.ChatGpt }.Select(app => new LimitLine(new(app, "Weekly"), () => { }, _ => { }))
            .SelectMany(l => new[] { l.ShowSpoken, l.NameSpoken, l.PinSpoken, l.UpSpoken, l.DownSpoken }).ToList();
        Assert.Equal(spoken.Count, spoken.Distinct().Count());
    }

    [Fact]
    public void A_limit_for_one_kind_of_work_does_not_make_the_account_look_used_up()
    {
        var row = Row("a", new Limit("Weekly", 70, Now.AddDays(4), Week), new Limit("Spark weekly", 0, Now.AddHours(3), Week, Extra: true));
        Listing.Rank([row], new(), Now);
        Assert.Equal((70.0, Standing.None), (row.LowestLeft, row.Standing));
        Assert.Equal(0, Row("b", new Limit("Spark weekly", 0, null, Week, Extra: true)).LowestLeft);
    }

    [Fact]
    public void An_account_the_service_stopped_is_never_the_best_one()
    {
        AccountRow[] rows = [Weekly("stopped", 90), Weekly("b", 40), Weekly("c", 50)];
        rows[0].Stopped = "The workspace has no credits left.";
        Listing.Rank(rows, new(), Now);
        Assert.Equal([Standing.UsedUp, Standing.None, Standing.MostLeft], rows.Select(r => r.Standing));
        Assert.Equal("c b stopped", Names(Listing.Sort(rows, SortBy.MostLeft)));
        Assert.False(rows[0].HasPlenty);
        Assert.DoesNotContain("90", rows[0].TrayText);
    }

    [Fact]
    public void One_line_shows_the_tightest_limit_even_when_all_are_for_one_kind_of_work()
    {
        var row = Row("a", new Limit("One weekly", 70, null, Week, Extra: true), new Limit("Two weekly", 20, null, Week, Extra: true));
        row.Limits = row.Chosen.Select(l => LimitRow.From(l.Limit, new(), Now)).ToList();
        Assert.Equal((20.0, 20.0), (row.Tightest!.Remaining, row.LowestLeft));
        row.Limits = [];
        Assert.Null(row.Tightest);
    }

    [Fact]
    public void One_allowance_counts_once()
    {
        AccountRow[] rows = [Weekly("a", 40), Weekly("b", 40), Weekly("c", 80)];
        rows[0].Allowance = rows[1].Allowance = "same";
        rows[0].LastSuccess = rows[1].LastSuccess = Now;
        Listing.Join(rows, new());
        Listing.Rank(rows, new(), Now);
        Listing.Pair(rows, new());
        Assert.Equal((rows[1], rows[0], null), (rows[0].SharesWith, rows[1].SharesWith, rows[2].SharesWith));
        Assert.StartsWith("On average over 2 accounts: Weekly 60% left.", Listing.Together(rows, new()));
    }

    [Fact]
    public void Figures_from_before_somebody_else_signed_in_are_nobodys_newest()
    {
        AccountRow[] rows = [Weekly("a", 40), Weekly("b", 90)];
        foreach (var row in rows)
        {
            row.SignIn = new(true, null) { Allowance = "same" };
            (row.Who, row.LastSuccess) = (Figures.WhoIs(row.Account, row.SignIn), Now);
        }
        rows[1].LastSuccess = Now.AddMinutes(1);
        Listing.Join(rows, new());
        Assert.Equal([rows[1], rows[1]], rows.Select(r => r.Newest));
        rows[1].Who = "somebody else";
        Listing.Join(rows, new());
        Assert.Equal([rows[0], rows[0]], rows.Select(r => r.Newest));
    }

    [Fact]
    public void Money_and_credits_read_naturally()
    {
        var english = System.Globalization.CultureInfo.InvariantCulture;
        Assert.Equal(["Extra usage this month: $4.20 of $50.00 spent.", "Credits left: 12.00 EUR."],
            Wording.Spending(new(new(4.2m, "USD"), new(50, "USD"), new(12, "EUR")), english));
        Assert.Equal(["Credits left: 1,234."], Wording.Spending(new(Balance: new(1234, null)), english));
        Assert.Equal(["Credits: unlimited."], Wording.Spending(new(Unlimited: true), english));
        Assert.Empty(Wording.Spending(null));
    }

    [Theory]
    [InlineData(9.9, true, false)]
    [InlineData(10, false, true)]
    [InlineData(29.9, false, true)]
    [InlineData(30, false, false)]
    public void Bars_turn_amber_and_then_red(double left, bool red, bool amber)
    {
        var row = LimitRow.From(new("Weekly", left, null), new(), Now);
        Assert.Equal((red, amber), (row.IsLow, row.IsAmber));
        Assert.False(LimitRow.From(new("Weekly", left, null), new() { AmberBelow = 0 }, Now).IsAmber);
    }

    [Fact]
    public void An_unknown_reset_says_so()
    {
        Assert.Equal("Starts when used", LimitRow.From(new("5-hour", 100, null), new(), Now).Resets);
        Assert.Equal("Reset time unknown", LimitRow.From(new("5-hour", 60, null), new() { ShowCountdown = true }, Now).Resets);
    }

    [Fact]
    public void Rows_fold_by_layout_and_open_by_hand()
    {
        // The window has to hear that the first reading has come.
        var old = Weekly("old", 80);
        (old.Layout, old.Restored) = (Layout.FoldPlenty, true);
        var told = 0;
        old.PropertyChanged += (_, _) => told++;
        old.Restored = false;
        Assert.Equal((1, true), (told, old.IsFolded));
        var row = Weekly("a", 80);
        Assert.False(row.CanFold);
        row.Layout = Layout.FoldPlenty;
        Assert.True(row.IsFolded);
        row.Fold();
        Assert.True(row is { IsFolded: false, CanFold: true });
        row.Standing = Standing.Low;
        Assert.False(row.CanFold);
        row.Layout = Layout.Lines;
        Assert.True(row.IsFolded);
    }

    [Fact]
    public void Choices_are_saved_and_bad_ones_cost_only_themselves()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            new Settings { Sort = SortBy.LeastLeft, Layout = Layout.Cards, HiddenApps = { Provider.Antigravity }, Limits = { new(Provider.Claude, "Weekly", "Week", true) } }.Save(folder);
            var read = Settings.Load(folder);
            Assert.Equal((SortBy.LeastLeft, Layout.Cards), (read.Sort, read.Layout));
            Assert.Equal([Provider.Antigravity], read.HiddenApps);
            Assert.Equal([new(Provider.Claude, "Weekly", "Week", true)], read.Limits);
            new Settings { Limits = { new(Provider.Claude, "Weekly", Pinned: true) } }.Save(folder);
            Assert.True(Settings.Load(folder).Limits[0].Pinned);
            // As saved before limits could be pinned.
            File.WriteAllText(Path.Combine(folder, "settings.json"), """{ "Limits": [{ "App": 0, "Name": "Weekly", "Label": "Week", "Hidden": true }] }""");
            Assert.Equal([new(Provider.Claude, "Weekly", "Week", true)], Settings.Load(folder).Limits);
            File.WriteAllText(Path.Combine(folder, "settings.json"), """{ "Sort": 99, "Layout": "Round", "HiddenApps": [7, "Claude"], "Limits": [null, { "Name": "" }], "RedBelow": 3, "AlertBelow": 20 }""");
            read = Settings.Load(folder);
            Assert.Equal((SortBy.MyOrder, Layout.Full, 10, 30), (read.Sort, read.Layout, read.RedBelow, read.AmberBelow));
            Assert.Empty(read.Limits);
            // Whoever chose another level before still sees red at that level.
            File.WriteAllText(Path.Combine(folder, "settings.json"), """{ "AlertBelow": 20 }""");
            Assert.Equal(20, Settings.Load(folder).RedBelow);
        }
        finally { Directory.Delete(folder, true); }
    }

    private static async Task<MainModel> Demo()
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        await Task.WhenAll(model.PollAsync(), model.RefreshAsync());
        return model;
    }

    [Fact]
    public async Task The_list_follows_the_choices_and_a_hidden_app_is_gone_everywhere()
    {
        var model = await Demo();
        Assert.Equal("Default work studio", Names(model.Groups[0].Listed));
        model.Sort = SortBy.LeastLeft;
        Assert.Equal("work Default studio", Names(model.Groups[0].Listed));
        Assert.True(model.Groups[0].Listed[0].IsFirst);
        Assert.False(model.Groups[0].Rows[1].ShowsMove);
        model.Filter = Filter.Low;
        Assert.Equal(("work", false), (Names(model.Groups[0].Listed), model.Groups[1].ShowsGroup));
        model.Show(Provider.Claude, false);
        Assert.True(model.FindsNothing);
        Assert.DoesNotContain(model.Rows, r => r.Account.Provider == Provider.Claude);
        Assert.False(model.Groups[0].ShowsInPanel || model.Groups[0].HasRows);
        model.ShowAll();
        Assert.False(model.FindsNothing);
        model.Show(Provider.ChatGpt, false);
        model.Show(Provider.Antigravity, false);
        Assert.True(model.HidesEverything);
        // One that is added there must not seem lost.
        Assert.Null(await model.AddAsync(Provider.ChatGpt, "fresh"));
        Assert.True(model.Shows(Provider.ChatGpt));
        Assert.Contains(model.Groups[1].Listed, r => r.Name == "fresh");
    }

    [Fact]
    public void The_order_of_the_apps_is_saved_and_a_bad_one_repaired()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            Provider[] usual = [Provider.Claude, Provider.ChatGpt, Provider.Antigravity, Provider.Kimi, Provider.Grok];
            Assert.Equal(usual, Settings.Load(folder).AppOrder);
            new Settings { AppOrder = [Provider.Antigravity, Provider.Claude, Provider.ChatGpt] }.Save(folder);
            Assert.Equal([Provider.Antigravity, Provider.Claude, Provider.ChatGpt, Provider.Kimi, Provider.Grok], Settings.Load(folder).AppOrder);
            void Reads(string order, params Provider[] expected)
            {
                File.WriteAllText(Path.Combine(folder, "settings.json"), $$"""{ {{order}} "RedBelow": 20 }""");
                var read = Settings.Load(folder);
                Assert.Equal(expected, read.AppOrder);
                Assert.Equal(20, read.RedBelow);
            }
            Reads("", usual);
            Reads("\"AppOrder\": null,", usual);
            Reads("\"AppOrder\": \"Claude\",", usual);
            Reads("\"AppOrder\": [2, 7, 2],", Provider.Antigravity, Provider.Claude, Provider.ChatGpt, Provider.Kimi, Provider.Grok);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Moving_an_app_moves_it_everywhere_and_keeps_its_rows()
    {
        var model = await Demo();
        var (claude, rows) = (model.Groups[0], model.Groups[0].Rows.ToList());
        // What the tray builds from when it hears of the change.
        var heard = "";
        model.UsageShown += () => heard = string.Join(" ", model.Groups.Select(g => g.Label));
        model.MoveApp(Provider.Claude, up: true);
        Assert.Equal("", heard);
        model.MoveApp(Provider.Claude, up: false);
        Assert.Equal("ChatGPT Claude Antigravity Kimi Grok", heard);
        Assert.Same(claude, model.Groups[1]);
        Assert.Equal(rows, claude.Rows);
        Provider[] moved = [Provider.ChatGpt, Provider.Claude, Provider.Antigravity];
        Assert.Equal(moved, model.Rows.Select(r => r.Account.Provider).Distinct());
        Assert.Equal(moved, model.LimitChoices().Select(l => l.App).Distinct());
        Assert.StartsWith("ChatGPT", model.TrayChoices[2].Value);
        // The list comes in the same order when OmniGraft starts again.
        var again = new FakeBackend();
        again.LoadSettings().AppOrder = [Provider.Antigravity, Provider.ChatGpt, Provider.Claude, Provider.Grok, Provider.Kimi];
        Assert.Equal(["Antigravity", "ChatGPT", "Claude", "Grok", "Kimi"], new MainModel(again).Groups.Select(g => g.Label));
    }

    private static string[] About(AccountRow row, Settings? settings = null, DateTimeOffset? now = null) =>
        LimitDetail.Lines(row, row.Chosen[0].Limit, row.Chosen[0].Label, settings ?? new(), now ?? Now).Select(l => l.ToString()).ToArray();

    [Fact]
    public void A_limit_in_detail_says_all_that_is_known()
    {
        // 2 of 5 hours have gone by.
        var row = Row("a", new Limit("5-hour", 25, Now.AddHours(3), FiveHours));
        (row.LastSuccess, row.Source) = (Now, LimitSource.Command);
        row.Chosen = [(row.RawLimits[0], "short one", false)];
        string[] expected =
        [
            "Renamed from: 5-hour", "Left and used: 25% left, 75% used", $"Resets: {Wording.When(Now.AddHours(3), Now)}, in 3 h 0 min", "Length: 5 hours from one reset to the next",
            "Covers: The service names no single model", $"Pace: Even use would be at 60% left. At this pace it runs out about {Wording.When(Now.AddMinutes(40), Now)}.",
            $"Read: {Wording.At(Now, Now)}", "Read with: Claude Code’s sign-in",
        ];
        Assert.Equal(expected, About(row));
        // Both figures stay, whichever the person prefers.
        var used = About(row, new() { ShowUsed = true });
        Assert.Equal(expected[1], used[1]);
        Assert.StartsWith("Pace: Even use would be at 40% used.", used[5]);
        Assert.DoesNotContain(About(row, new() { ShowPace = false }), l => l.StartsWith("Pace"));
        // The time it named has gone by, and nothing newer is known.
        Assert.Contains("Pace: Even use would be at 60% left.", About(row, now: Now.AddHours(1)));
        Assert.Contains("Resets: Now", About(row, now: Now.AddHours(3)));
        Assert.DoesNotContain(About(row, now: Now.AddHours(3)), l => l.StartsWith("Pace"));
        // Old figures say nothing about the pace now, nor what the service would call it.
        row.UsageFailed = true;
        Assert.Equal(expected.Where(l => !l.StartsWith("Pace") && !l.StartsWith("Covers")), About(row));
        (row.UsageFailed, row.Restored) = (false, true);
        Assert.Equal(expected.Where(l => !l.StartsWith("Pace") && !l.StartsWith("Covers")), About(row));
    }

    [Fact]
    public void A_limit_in_detail_leaves_out_what_is_not_known()
    {
        string[] Lines(Limit limit) { var row = Row("a", limit); row.LastSuccess = Now; return About(row); }
        var read = $"Read: {Wording.At(Now, Now)}";
        // An extra limit without a name, as for personal spending.
        Assert.Equal(["Left and used: 60% left, 40% used", "Resets: Reset time unknown", read], Lines(new("Spending", 60, null, Extra: true)));
        Assert.Equal(["Left and used: 100% left, 0% used", "Resets: Starts when used", "Length: 7 days from one reset to the next", "Covers: Only Example", read],
            Lines(new("Example weekly", 100, null, Week, Extra: true) { Covers = "Example" }));
        Assert.Contains("Covers: Gemini Models", Lines(new("Gemini weekly", 100, null, Week) { Covers = "Gemini Models" }));
        Assert.Contains("Left and used: None left, all used", Lines(new("5-hour", 0, Now.AddHours(1), FiveHours)));
        Assert.Contains("Pace: Even use would be at 40% left.", Lines(new("5-hour", 0, Now.AddHours(2), FiveHours)));
        Assert.Contains("Pace: Even use would be at 40% left. At this pace it lasts until the reset.", Lines(new("5-hour", 50, Now.AddHours(2), FiveHours)));
    }

    [Theory]
    [InlineData(300, "5 hours")]
    [InlineData(60, "1 hour")]
    [InlineData(90, "90 minutes")]
    [InlineData(1, "1 minute")]
    [InlineData(1440, "1 day")]
    [InlineData(1500, "25 hours")]
    [InlineData(43200, "30 days")]
    [InlineData(0, "")]
    [InlineData(-300, "")]
    [InlineData(null, "")]
    public void The_length_of_a_limit_is_in_words(int? minutes, string expected) =>
        Assert.Equal(expected, Wording.Length(minutes is { } m ? TimeSpan.FromMinutes(m) : null));

    [Fact]
    public async Task A_hidden_limit_counts_nowhere()
    {
        var model = await Demo();
        var work = model.Rows.Single(r => r.Name == "work" && r.Account.Provider == Provider.Claude);
        Assert.Equal(Standing.Low, work.Standing);
        var choices = model.LimitChoices();
        Assert.Equal(7, choices.Count);
        model.SaveLimitChoices(choices.Select(c => c with { Hidden = c.Name == "5-hour" }));
        Assert.Equal((1, 41.0, false), (work.Limits.Count, work.LowestLeft, work.IsUrgent));
        model.SaveLimitChoices(choices.Select(c => c with { Hidden = true }));
        Assert.Contains("Every limit of this account is hidden", work.Outlook);
        Assert.Equal(7, model.LimitChoices().Count);
    }
}
