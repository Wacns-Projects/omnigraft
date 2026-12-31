using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>The two statements above the accounts.</summary>
public sealed class StripTests
{
    public StripTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private static Limit Weekly(double left, double days = 4, bool extra = false) => new(extra ? "Fable weekly" : "Weekly", left, Now.AddDays(days), TimeSpan.FromDays(7), Extra: extra);
    private static AccountRow Row(Provider app, string name, params Limit[] limits) =>
        new(new() { Provider = app, Name = name, DataDir = @"X:\" + app + name, HomeDir = @"X:\h" + app + name }, true) { RawLimits = limits, Chosen = Listing.Choose(limits, app, new()) };
    private static AccountRow Row(string name, params Limit[] limits) => Row(Provider.Claude, name, limits);

    private static string Say(Settings settings, params AccountRow[] rows)
    {
        var apps = rows.GroupBy(r => r.Provider).Select(g => (IReadOnlyList<AccountRow>)g.ToList()).ToList();
        foreach (var app in apps) { Listing.Join(app, settings); Listing.Rank(app, settings, Now); Listing.Pair(app, settings); }
        var (most, first) = Strip.Of(apps, settings, Now, (_, limit) => Forecast.RunsOut(limit, Now), r => r.ReadAt is { } read && Now - read >= TimeSpan.FromMinutes(15));
        return $"{most?.Name} {most?.Figure}|{first?.Name} {first?.Figure}".Trim();
    }
    private static string Say(params AccountRow[] rows) => Say(new Settings(), rows);

    [Fact]
    public void It_names_the_most_and_the_first_of_all_apps()
    {
        // Three of seven days have passed.
        Assert.Equal("ChatGPT b 90% left|Claude c Weekly limit about " + Wording.When(Now.AddDays(3 * 20 / 80.0), Now),
            Say(Row("a", Weekly(70)), Row(Provider.ChatGpt, "b", Weekly(90)), Row("c", Weekly(20)), Row("d", Weekly(40))));
        Assert.StartsWith("ChatGPT b 10% used|", Say(new Settings { ShowUsed = true }, Row("a", Weekly(70)), Row(Provider.ChatGpt, "b", Weekly(90))));
    }

    [Fact]
    public void It_says_nothing_where_there_is_nothing_to_compare()
    {
        Assert.Equal("|", Say().Replace(" ", ""));
        Assert.Equal("|", Say(Row("a", Weekly(20))).Replace(" ", ""));
        Assert.Equal("|", Say(Row("a", Weekly(20)), Row("b")).Replace(" ", ""));
        // All alike, as the rows write it, and all of them last.
        Assert.Equal("|", Say(Row("a", Weekly(70.2)), Row("b", Weekly(70.9))).Replace(" ", ""));
        // Nothing left anywhere is no "most".
        Assert.DoesNotContain("left", Say(Row("a", Weekly(0)), Row("b", Weekly(0.4, 6.9))));
    }

    [Fact]
    public void What_would_be_lost_with_a_reset_goes_first()
    {
        AccountRow[] rows = [Row("full", Weekly(95)), Row("later", Weekly(60, 0.9)), Row("soon", Weekly(45, 0.5))];
        Assert.StartsWith($"Claude soon 45% left, resets {Wording.When(Now.AddDays(0.5), Now)}|", Say(rows));
        // Too little is left of it, or its short limit is used up, so it can't be used now.
        Assert.StartsWith("Claude full 95% left|", Say(rows[0], Row("little", Weekly(19, 0.5))));
        Assert.StartsWith("Claude full 95% left|", Say(rows[0], Row("out", Weekly(45, 0.5), new Limit("5-hour", 0, Now.AddHours(4), TimeSpan.FromHours(5)))));
    }

    [Fact]
    public void When_all_are_used_up_it_names_the_one_that_is_back_first()
    {
        // The second one waits for both of its limits.
        AccountRow[] rows = [Row("a", Weekly(0, 2)), Row("b", new Limit("5-hour", 0, Now.AddHours(1), TimeSpan.FromHours(5)), Weekly(0, 3)), Row(Provider.ChatGpt, "c", Weekly(0.4, 1.5))];
        Assert.Equal($"ChatGPT c {Wording.When(Now.AddDays(1.5), Now)}|", Say(rows).Trim());
        Assert.Equal("|", Say(Row("a", new Limit("Weekly", 0, null)), Row("b", new Limit("Weekly", 0, null))).Replace(" ", ""));
    }

    [Fact]
    public async Task It_opens_the_one_it_names_or_another_entry_of_the_same_account()
    {
        var backend = new FakeBackend { EveryoneSignedIn = true, Limits = { ["default"] = [new("weekly", 60, AppTests.Now.AddDays(5))], ["work"] = [new("weekly", 90, AppTests.Now.AddDays(5))] } };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        Assert.Equal(("work", "Open"), (model.Best!.Opens!.Name, model.Best.Opens.Action));
        // One that OmniGraft only reads can't be opened.
        var read = new AccountRow(new() { Provider = Provider.ChatGpt, Name = "read", HomeDir = @"X:\read", LimitsOnly = true }, true) { RawLimits = [Weekly(90)], Chosen = Listing.Choose([Weekly(90)], Provider.ChatGpt, new()) };
        IReadOnlyList<AccountRow> all = [read, Row(Provider.ChatGpt, "less", Weekly(50))];
        Listing.Join(all, new()); Listing.Rank(all, new(), Now); Listing.Pair(all, new());
        var best = Strip.Of([all], new(), Now, (_, _) => null, _ => false).Best!;
        Assert.Equal((read, null), (best.Row, best.Opens));
    }

    [Fact]
    public void Old_figures_take_no_part()
    {
        AccountRow[] rows = [Row("old", Weekly(99)), Row("failed", Weekly(10)), Row("a", Weekly(70)), Row("b", Weekly(60))];
        rows[0].Restored = rows[1].UsageFailed = true;
        Assert.Equal("Claude a 70% left|", Say(rows).Trim());
        // Its last reading worked, but that was this morning, and nothing asked since.
        rows[2].LastSuccess = Now.AddHours(-3);
        Assert.Equal("|", Say([.. rows, Row("c", Weekly(60))]).Replace(" ", ""));
    }

    [Fact]
    public void Entries_for_one_account_count_once()
    {
        AccountRow Shared(string name) { var row = Row(Provider.ChatGpt, name, Weekly(80)); row.Allowance = "same"; row.LastSuccess = Now; return row; }
        // Two entries that are one account have nothing to be compared with, and are no tie.
        Assert.Equal("|", Say(Shared("a"), Shared("b")).Replace(" ", ""));
        Assert.StartsWith("ChatGPT a 80% left|", Say(Shared("a"), Shared("b"), Row("c", Weekly(60))));
    }

    [Fact]
    public void One_that_is_used_up_or_only_runs_out_of_a_side_limit_is_not_the_first()
    {
        var usedUp = Row("out", Weekly(0), new Limit("5-hour", 40, Now.AddHours(4), TimeSpan.FromHours(5)));
        Assert.Equal("Claude a 80% left|", Say(usedUp, Row("a", Weekly(80), Weekly(5, 6, extra: true)), Row("b", Weekly(70))).Trim());
    }

    [Fact]
    public async Task The_row_says_it_while_the_line_is_not_there()
    {
        var backend = new FakeBackend { EveryoneSignedIn = true, Limits = { ["default"] = [new("weekly", 60, AppTests.Now.AddDays(5))], ["work"] = [new("weekly", 90, AppTests.Now.AddDays(5))], ["new"] = [new("weekly", 70, AppTests.Now.AddDays(5))] } };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        // On more threads, one can write the line over that of another that saw more.
        Assert.True(OneThread.IsHere);
        var best = model.Rows.Single(r => r.Standing == Standing.MostLeft);
        // The panel by the clock has no line, so there the word stays.
        Assert.Equal(("Claude work", "", "Most left"), (model.Best?.Name, best.Badge, best.PanelBadge));
        model.Search = "work";
        Assert.Equal((null, "Most left"), (model.Best?.Name, best.Badge));
        Assert.Contains("Most left", best.Spoken);
        model.Search = "";
        Assert.Equal("", best.Badge);
    }

    [Fact]
    public async Task It_agrees_with_the_rows_and_leaves_with_a_search()
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        await Task.WhenAll(model.PollAsync(), model.RefreshAsync());
        Assert.Equal("Claude studio", model.Best!.Name);
        Assert.StartsWith("83% left, resets ", model.Best.Figure);
        var first = model.RunsOutFirst!;
        Assert.Equal("Claude work", first.Name);
        Assert.Contains($"the {first.Figure.Replace(" about", " runs out about")}.", first.Row.Outlook);
        Assert.Equal("Low", first.Row.Badge);
        model.Search = "work";
        Assert.Equal((null, null), (model.Best, model.RunsOutFirst));
        model.Search = "";
        Assert.NotNull(model.Best);
        // What the rows no longer say isn't said here either.
        model.ShowPace = false;
        Assert.Null(model.RunsOutFirst);
        model.ShowUsed = true;
        Assert.StartsWith("17% used, resets ", model.Best.Figure);
        // An app that isn't shown can't be named.
        model.Show(Provider.Claude, false);
        Assert.Equal(("Antigravity default", "12% used"), (model.Best.Name, model.Best.Figure));
    }
}
