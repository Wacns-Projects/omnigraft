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

    [Fact]
    public async Task Tokens_that_cannot_be_counted_are_not_shown_as_none()
    {
        var (backend, main, clock, row) = await Made(TimeSpan.Zero);
        backend.Limits["work"] = [new("Weekly", 50, clock.Now.AddDays(3), TimeSpan.FromDays(7))];
        clock.Now += TimeSpan.FromMinutes(2);
        await main.RefreshAsync();
        Assert.True(row.HasLimits);
        var model = main.Tokens();
        await model.CountAsync();
        Assert.True(model.HasReset);
        Assert.DoesNotContain(model.SinceReset, l => l.Provider == Provider.Grok);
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
