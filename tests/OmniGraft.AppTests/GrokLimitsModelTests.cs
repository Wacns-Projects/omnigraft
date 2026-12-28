using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using Settings = OmniGraft.App.Settings;

namespace OmniGraft.AppTests;

/// <summary>Limits that are only as new as the last use of the app, as Grok writes them down itself.</summary>
public sealed class GrokLimitsModelTests
{
    private const string Reason = "Use Grok once in this account, then look again.";
    public GrokLimitsModelTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static async Task<(FakeBackend Backend, MainModel Model, Clock Clock, AccountRow Row)> Made(TimeSpan? age, Action<Settings>? change = null, string? email = "you@example.com")
    {
        var clock = new Clock();
        var backend = new FakeBackend { KimiGrok = true, NewerOnes = { (Provider.Grok, "side") }, Email = email, NotedAt = clock.Now - age };
        backend.Limits["side"] = [new("Weekly", 62, clock.Now.AddDays(3), TimeSpan.FromDays(7))];
        if (age is null) backend.UsageProblems["side"] = new NotNotedException(Reason);
        change?.Invoke(backend.LoadSettings());
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        return (backend, model, clock, model.AllRows.Single(r => r.Name == "side"));
    }

    [Fact]
    public async Task Old_figures_show_their_own_time_and_not_that_of_the_look()
    {
        var (backend, model, clock, row) = await Made(TimeSpan.FromHours(3));
        Assert.Equal((clock.Now.AddHours(-3), false, "As of " + Wording.At(clock.Now.AddHours(-3), clock.Now)), (row.LastSuccess, row.IsCurrent, row.Age));
        Assert.Equal(62, row.LowestLeft);
        Assert.False(row.UsageFailed || row.HasPlenty);
        Assert.DoesNotContain("5-hour", row.Outlook);
        clock.Now += TimeSpan.FromMinutes(2);
        Assert.True(await model.RefreshOneAsync(row));
        await model.Saved;
        // “Updated 10:02” would say that they are of now.
        Assert.Equal("As of " + Wording.At(AppTests.Now.AddHours(-3), clock.Now), row.ReadNote);
        Assert.Equal(clock.Now.AddMinutes(-2).AddHours(-3), backend.Figures.Values.Single(f => f.Limits.Any(l => l.Name == "Weekly")).Read);
    }

    [Fact]
    public async Task New_ones_are_like_those_of_any_other_app()
    {
        var (_, _, _, row) = await Made(TimeSpan.FromMinutes(4));
        Assert.Equal((true, ""), (row.IsCurrent, row.Age));
        Assert.True(row.HasPlenty);
    }

    [Fact]
    public async Task The_same_figures_are_one_point_in_the_history()
    {
        var (backend, model, clock, row) = await Made(TimeSpan.FromHours(3));
        for (var i = 0; i < 3; i++) { clock.Now += TimeSpan.FromHours(1); await model.RefreshOneAsync(row); }
        Assert.Equal([AppTests.Now.AddHours(-3)], (await model.HistoryAsync(row)).Select(r => r.At));
        backend.NotedAt = clock.Now;
        clock.Now += TimeSpan.FromMinutes(1);
        await model.RefreshOneAsync(row);
        Assert.Equal(2, (await model.HistoryAsync(row)).Count);
    }

    // On the time line of resets, with the reasons why none is known, and in the notice that an account can be used again.

    [Fact]
    public async Task The_calendar_says_when_Grok_wrote_its_figure_down()
    {
        var (_, model, clock, _) = await Made(TimeSpan.FromHours(3));
        var mark = Assert.Single(Assert.Single(model.ResetRows(), r => r.App == Provider.Grok).All);
        Assert.Equal((true, ResetKind.Long, clock.Now.AddDays(3)), (mark.IsOld, mark.What.Kind, mark.Moment));
        Assert.Contains("As of " + Wording.At(clock.Now.AddHours(-3), clock.Now), mark.Words);
        var entries = model.CalendarEntries();
        Assert.Contains("62% left when Grok wrote it down on ", Assert.Single(entries, e => e.Title.Contains("side")).Text);
        Assert.All(entries.Where(e => !e.Title.Contains("side")), e => Assert.Contains(" when OmniGraft read it on ", e.Text));
    }

    private static string Why(MainModel model) => Assert.Single(model.WithoutReset(), l => l.Contains("side")).Split(':')[0];

    [Fact]
    public async Task Without_a_reset_it_says_only_what_is_known_of_Grok()
    {
        var (_, nobody, _, _) = await Made(null, email: null);
        Assert.Equal("No limit is shown for a sign-in without an email address", Why(nobody));
        var (_, unused, _, _) = await Made(null);
        Assert.Equal("Not read yet", Why(unused));
        // Nobody knows whether Grok was used since the last look.
        var (backend, model, clock, row) = await Made(TimeSpan.FromHours(3));
        clock.Now += TimeSpan.FromDays(4);
        backend.UsageProblems["side"] = new NotNotedException(Reason);
        await model.RefreshOneAsync(row);
        Assert.DoesNotContain(model.ResetRows(), r => r.App == Provider.Grok);
        Assert.Equal("Reset since the last reading", Why(model));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public async Task What_is_held_back_about_Grok_is_told_while_it_is_true_and_can_open_it(bool isAnother, bool isMuted, bool isTold)
    {
        var (backend, model, clock, row) = await Made(TimeSpan.Zero, s => (s.QuietAtNight, s.QuietFrom, s.QuietTo, s.AlertWhenUsedUp) = (true, 10 * 60 + 3, 11 * 60, false));
        async Task Read(double left, double age)
        {
            clock.Now += TimeSpan.FromMinutes(2);
            backend.Limits["side"] = [new("Weekly", left, AppTests.Now.AddDays(3), TimeSpan.FromDays(7))];
            backend.NotedAt = clock.Now.AddMinutes(-age);
            await model.RefreshOneAsync(row);
        }
        await Read(0, 0);
        // Old figures say nothing.
        await Read(100, 60);
        Assert.Empty(model.Settings.Held);
        await Read(100, 0);
        Assert.Single(model.Settings.Held);
        if (isMuted) model.TellsOfGrok = false;
        clock.Now = AppTests.Now.AddHours(1.1);
        if (isAnother) (backend.Email, backend.UsageProblems["side"]) = (null, new NotNotedException(Reason));
        await model.RefreshOneAsync(row);
        Assert.False(row.IsCurrent && row.LastSuccess is not null);
        var told = new List<(string Title, AccountLink? Opens)>();
        model.Alert += (title, _) => told.Add((title, model.AlertOpens));
        model.TellHeld();
        Assert.Equal(isTold ? [("Grok account can be used again", MainModel.LinkTo(row))] : [], told);
        Assert.Empty(model.Settings.Held);
    }

    // Nothing tells or warns as if old figures were of now.

    [Fact]
    public async Task Nobody_is_warned_with_old_figures()
    {
        var (backend, model, clock, row) = await Made(TimeSpan.FromHours(3), s => { s.AlertBelow = 20; s.AlertWhenUsedUp = s.AlertWhenMuchLeft = s.AlertWhenTooFast = s.AlertWhenBack = true; });
        var told = new List<string>();
        model.Alert += (title, text) => told.Add($"{title}: {text}");
        async Task Read(double left, double days, TimeSpan age)
        {
            clock.Now += TimeSpan.FromMinutes(2);
            backend.Limits["side"] = [new("Weekly", left, clock.Now.AddDays(days), TimeSpan.FromDays(7))];
            backend.NotedAt = clock.Now - age;
            Assert.True(await model.RefreshOneAsync(row));
        }
        // Low, used up, much left before a reset, and too fast.
        foreach (var (left, days) in new[] { (4.0, 3.0), (0, 3), (90, 0.5), (30, 5) }) await Read(left, days, TimeSpan.FromHours(3));
        Assert.Empty(told);
        Assert.Empty(model.Settings.Alerted);
        await Read(4, 3, TimeSpan.FromMinutes(1));
        Assert.Contains("Grok usage is low", Assert.Single(told));
    }

    [Fact]
    public async Task Whether_a_limit_is_used_too_fast_is_told_by_the_time_of_the_figures()
    {
        var (backend, model, clock, row) = await Made(TimeSpan.Zero, s => { s.AlertBelow = 20; s.AlertWhenTooFast = true; s.RefreshEvery = 60; });
        clock.Now += TimeSpan.FromMinutes(70);
        var noted = clock.Now.AddMinutes(-50);
        // 40 % in the first hour. Counted up to now it would look fine.
        backend.Limits["side"] = [new("5-hour", 60, noted.AddHours(4), TimeSpan.FromHours(5))];
        backend.NotedAt = noted;
        var told = new List<string>();
        model.Alert += (title, text) => told.Add($"{title}: {text}");
        await model.RefreshOneAsync(row);
        Assert.Contains("may run out early", Assert.Single(told));
        Assert.Contains(Wording.When(noted.AddHours(1.5), clock.Now), told[0]);
    }

    [Fact]
    public async Task The_menu_by_the_clock_says_of_when_an_old_figure_is()
    {
        var (backend, model, clock, row) = await Made(TimeSpan.FromHours(3));
        Assert.Equal($"side: 62% left as of {Wording.At(clock.Now.AddHours(-3), clock.Now)}", row.TrayText);
        clock.Now += TimeSpan.FromMinutes(2);
        backend.NotedAt = clock.Now;
        await model.RefreshOneAsync(row);
        Assert.Equal("side: 62% left", row.TrayText);
        backend.UsageProblems["side"] = new NotNotedException(Reason);
        clock.Now += TimeSpan.FromHours(2);
        await model.RefreshOneAsync(row);
        Assert.Equal($"side: 62% left as of {Wording.At(clock.Now.AddHours(-2), clock.Now)}", row.TrayText);
    }

    private static TokenUse Used(DateTimeOffset at, long tokens) => new(at, "grok-4.6", @"C:\work\shop", "s", tokens, 0, 0, 0, 0);

    [Fact]
    public async Task Tokens_since_the_reset_go_on_after_the_figure_and_the_figure_says_of_when_it_is()
    {
        var (backend, main, clock, _) = await Made(TimeSpan.FromHours(3));
        // The week began four days ago. What came before it doesn't count, and what came after the figure does.
        backend.Tokens["side"] = [Used(clock.Now.AddDays(-5), 7000), Used(clock.Now.AddDays(-1), 1000), Used(clock.Now.AddHours(-1), 500)];
        var model = main.Tokens();
        await model.CountAsync();
        var line = Assert.Single(model.SinceReset, l => l.Provider == Provider.Grok);
        Assert.Equal(("side", "Weekly", "1.5 K"), (line.Owner.Split(": ")[^1], line.Limit, line.Tokens));
        Assert.Equal("62% left as of " + Wording.At(clock.Now.AddHours(-3), clock.Now), line.LimitText);
        Assert.DoesNotContain(model.SinceReset, l => l.Provider == Provider.Kimi);
    }

    [Fact]
    public async Task A_week_that_was_unused_long_ago_is_counted_anew_and_never_said_to_be_unused()
    {
        var (backend, main, clock, row) = await Made(TimeSpan.Zero);
        var model = main.Tokens();
        await model.CountAsync();
        // A new week began after that count, and Grok wrote down that nothing was used yet. Then it was used for three hours.
        clock.Now += TimeSpan.FromDays(4);
        backend.Limits["side"] = [new("Weekly", 100, clock.Now.AddDays(7).AddHours(-4), TimeSpan.FromDays(7))];
        backend.NotedAt = clock.Now.AddHours(-3);
        backend.Tokens["side"] = [Used(clock.Now.AddHours(-1), 500)];
        Assert.True(await main.RefreshOneAsync(row));
        await model.LookAgainAsync();
        Assert.Equal("500", Assert.Single(model.SinceReset, l => l.Provider == Provider.Grok).Tokens);
        // Once is enough.
        var counts = backend.Counts.Count;
        await model.LookAgainAsync();
        Assert.Equal(counts, backend.Counts.Count);
    }

    [Fact]
    public async Task Its_tokens_are_compared_with_its_plan()
    {
        var (backend, main, clock, row) = await Made(TimeSpan.FromHours(3));
        backend.Tokens["side"] = [Used(clock.Now.AddDays(-1), 1_000_000)];
        backend.Subscriptions = [new(Guid.NewGuid(), "Grok SuperGrok", new(10, "USD"), Every.Month, DateOnly.FromDateTime(clock.Now.LocalDateTime).AddDays(9)) { Account = MainModel.LinkTo(row) }];
        await main.Subscriptions.LoadAsync();
        Assert.Contains(main.Payable, p => p.Link == MainModel.LinkTo(row));
        var model = main.Tokens();
        await model.CountAsync();
        Assert.Equal(Provider.Grok, Assert.Single(model.Plans).Provider);
    }

    /// Grok before 1.0.14 saves no counts, and none of a turn that was stopped.
    [Theory]
    [InlineData(-1, true)]
    [InlineData(-6, false)]
    public async Task Use_that_wasnt_recorded_is_not_zero(int day, bool isUnknown)
    {
        var (backend, main, clock, row) = await Made(TimeSpan.FromHours(3));
        // The week began four days ago, and the only counts are from before.
        backend.Tokens["side"] = [Used(clock.Now.AddDays(-40), 7000)];
        backend.LastUse = clock.Now.AddDays(day);
        backend.Subscriptions = [new(Guid.NewGuid(), "Grok SuperGrok", new(10, "USD"), Every.Month, DateOnly.FromDateTime(clock.Now.LocalDateTime).AddDays(9)) { Account = MainModel.LinkTo(row) }];
        await main.Subscriptions.LoadAsync();
        var model = main.Tokens();
        await model.CountAsync();
        var line = Assert.Single(model.SinceReset, l => l.Provider == Provider.Grok);
        Assert.Equal(isUnknown ? ("", "") : ("0", "$0.00"), (line.Tokens, line.Price));
        Assert.EndsWith(isUnknown ? ", tokens not recorded" : ", 0 tokens, $0.00", line.ToString());
        // Both are in the thirty days that are compared with the plan.
        var plan = Assert.Single(model.Plans);
        Assert.Equal(("", null), (plan.Result, plan.Times));
        Assert.Contains("saved no counts", plan.Detail);
        Assert.DoesNotContain("$0.00", plan.Detail);
        // Really unused.
        backend.LastUse = clock.Now.AddDays(-41);
        await model.CountAsync();
        Assert.Equal("0% of the plan price", Assert.Single(model.Plans).Result);
    }

    [Fact]
    public async Task A_sign_in_that_names_nobody_has_tokens_and_a_plan_but_no_line_of_a_limit()
    {
        var (backend, main, clock, row) = await Made(TimeSpan.Zero);
        backend.Tokens["side"] = [Used(clock.Now.AddDays(-1), 1_000_000)];
        backend.Subscriptions = [new(Guid.NewGuid(), "Grok SuperGrok", new(10, "USD"), Every.Month, DateOnly.FromDateTime(clock.Now.LocalDateTime).AddDays(9)) { Account = MainModel.LinkTo(row) }];
        await main.Subscriptions.LoadAsync();
        var model = main.Tokens();
        await model.CountAsync();
        Assert.Contains(model.SinceReset, l => l.Provider == Provider.Grok);
        backend.Email = null;
        backend.UsageProblems["side"] = new NotNotedException(Reason);
        clock.Now += TimeSpan.FromMinutes(2);
        await main.RefreshOneAsync(row);
        await model.LookAgainAsync();
        // Neither the figure of before nor one of zero.
        Assert.DoesNotContain(model.SinceReset, l => l.Provider == Provider.Grok);
        Assert.Equal((true, "1 M"), (model.HasUse, model.Total));
        Assert.Equal(Provider.Grok, Assert.Single(model.Plans).Provider);
    }

    /// Below a bar that is partly used, no tokens at all would look like a fault.
    [Fact]
    public void The_example_has_tokens_for_each_Grok_with_a_limit()
    {
        var backend = new DemoBackend { HasNewer = true };
        Assert.NotEmpty(backend.CountTokens(backend.Accounts().Single(a => a.Provider == Provider.Grok && a.Name == "work"), new Progress<double>(), default).Uses);
    }

    [Fact]
    public async Task Nothing_written_down_yet_is_no_failure_and_never_zero()
    {
        var (backend, model, clock, row) = await Made(null);
        Assert.Equal((Reason, false, false, false), (row.UsageNote, row.UsageFailed, row.HasLimits, row.IsUrgent));
        // Within the minute it isn't looked at again, and the reason stays.
        var first = backend.Reads.Count(r => r == "side");
        await model.RefreshOneAsync(row);
        Assert.Equal((first, Reason), (backend.Reads.Count(r => r == "side"), row.UsageNote));
        clock.Now += TimeSpan.FromMinutes(2);
        Assert.False(await model.RefreshOneAsync(row));
        Assert.Equal("Grok hasn’t written anything newer.", row.ReadNote);
        // It is looked at as often as any other account, not every minute as while Antigravity works.
        var reads = backend.Reads.Count(r => r == "side");
        clock.Now += TimeSpan.FromMinutes(1);
        await model.RefreshDueAsync();
        Assert.Equal(reads, backend.Reads.Count(r => r == "side"));
    }

    [Fact]
    public async Task Figures_stay_with_their_time_when_there_is_nothing_newer()
    {
        var (backend, model, clock, row) = await Made(TimeSpan.Zero);
        backend.UsageProblems["side"] = new NotNotedException(Reason);
        clock.Now += TimeSpan.FromHours(1);
        await model.RefreshOneAsync(row);
        Assert.Equal(($"Shown as of {Wording.At(AppTests.Now, clock.Now)}. {Reason}", 62, false), (row.UsageNote, row.LowestLeft, row.IsCurrent));
    }

    [Fact]
    public async Task Of_a_sign_in_that_names_nobody_nothing_old_stays()
    {
        var (backend, model, clock, row) = await Made(TimeSpan.Zero, email: null);
        Assert.Equal(62, row.LowestLeft);
        // Grok says that the key is newer than its figures, so they could be of somebody else.
        backend.UsageProblems["side"] = new NotNotedException(Reason);
        clock.Now += TimeSpan.FromHours(1);
        await model.RefreshOneAsync(row);
        Assert.Equal((Reason, false, null), (row.UsageNote, row.HasLimits, row.LastSuccess));
    }

    [Fact]
    public async Task Figures_go_with_the_next_look_when_a_sign_in_that_names_nobody_follows()
    {
        var (backend, model, clock, row) = await Made(TimeSpan.Zero);
        Assert.Equal(62, row.LowestLeft);
        backend.Email = null;
        // Also when nothing can be read just then, as something else has read a moment ago.
        clock.Now += TimeSpan.FromMinutes(2);
        backend.UsageProblems["side"] = new TooSoonException("Too soon.", clock.Now.AddSeconds(40));
        await model.RefreshOneAsync(row);
        Assert.False(row.HasLimits);
    }

    [Fact]
    public async Task Offline_they_are_still_read_as_nobody_is_asked()
    {
        var (backend, _, _, row) = await Made(TimeSpan.Zero, s => s.Offline = true);
        Assert.Equal((62, ""), (row.LowestLeft, row.UsageNote));
        Assert.All(backend.Reads, r => Assert.Contains(r, new[] { "side", Account.DefaultName }));
        Assert.DoesNotContain("work", backend.Reads);
    }
}
