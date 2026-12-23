using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class LimitHistoryTests
{
    public LimitHistoryTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static async Task<(MainModel Model, AccountRow Row)> Loaded(FakeBackend backend, Clock clock)
    {
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        return (model, model.Rows.Single(r => r.Name == "work"));
    }

    private static async Task Again(MainModel model, Clock clock)
    {
        clock.Now = clock.Now.AddMinutes(2);
        await model.RefreshAsync(asked: true);
        await model.Saved;
    }

    [Fact]
    public async Task A_reading_is_kept_only_when_it_worked_and_the_person_wants_it()
    {
        var (backend, clock) = (new FakeBackend { Source = LimitSource.App, Organisation = "A" }, new Clock());
        var (model, row) = await Loaded(backend, clock);
        await model.Saved;
        Assert.Equal(new LimitReading(AppTests.Now, "5-hour", 6, AppTests.Now.AddHours(3), "app", "A"), backend.History["work"][0]);
        Assert.Equal(["5-hour", "weekly"], (await model.HistoryAsync(row)).Select(r => r.Name));
        var reads = backend.Reads.Count;
        await model.HistoryAsync(row);
        Assert.Equal(reads, backend.Reads.Count);

        backend.UsageProblem = new GraftException("No answer.");
        await Again(model, clock);
        backend.UsageProblem = null;
        model.KeepHistory = false;
        await Again(model, clock);
        Assert.Equal(2, backend.History["work"].Count);
        model.KeepHistory = true;
        await Again(model, clock);
        Assert.Equal(4, backend.History["work"].Count);
    }

    [Fact]
    public async Task Only_the_past_of_who_is_signed_in_now_is_shown()
    {
        var (backend, clock) = (new FakeBackend { Source = LimitSource.App, Organisation = "A", Left = 50 }, new Clock());
        var (model, row) = await Loaded(backend, clock);
        async Task<List<double>> Shown() => (await model.HistoryAsync(row)).Where(r => r.Name == "5-hour").Select(r => r.Left).ToList();
        (backend.Organisation, backend.Left) = ("B", 40);
        await Again(model, clock);
        Assert.Equal([40], await Shown());
        (backend.Source, backend.Organisation, backend.Left) = (LimitSource.Command, null, 30);
        await Again(model, clock);
        Assert.Equal([30], await Shown());
        (backend.Source, backend.Organisation, backend.Left) = (LimitSource.App, "A", 20);
        await Again(model, clock);
        Assert.Equal([50, 20], await Shown());

        // Nobody's figures are shown, so nobody's past is either. The readings that name nobody are gone for good.
        backend.SignedOut = true;
        await Again(model, clock);
        Assert.Empty(await Shown());
        Assert.Equal([50, 40, 20], backend.History["work"].Where(r => r.Name == "5-hour").Select(r => r.Left));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_sign_out_seen_while_checks_are_off_or_the_file_is_in_use_still_erases_what_names_nobody(bool paused)
    {
        var (backend, clock) = (new FakeBackend { Source = LimitSource.Command, Left = 50 }, new Clock());
        var (model, row) = await Loaded(backend, clock);
        await model.Saved;
        Assert.Equal(2, backend.History["work"].Count);
        if (paused) await model.DescribeAsync(row, "", "", paused: backend.PausedWork = true, LimitSource.Command);
        else backend.HistoryProblem = new IOException("In use.");
        // The change looks at the account by itself, and a second look meanwhile is left out.
        while (row.Reading) await Task.Yield();
        backend.SignedOut = true;
        await Again(model, clock);
        Assert.Equal(paused ? 0 : 2, backend.History["work"].Count);
        backend.HistoryProblem = null;
        await Again(model, clock);
        Assert.Empty(backend.History["work"]);
    }

    [Fact]
    public async Task Signing_out_of_Claude_Code_alone_erases_only_its_past()
    {
        var (backend, clock) = (new FakeBackend { Source = LimitSource.App }, new Clock());
        var (model, _) = await Loaded(backend, clock);
        backend.Source = LimitSource.Command;
        await Again(model, clock);
        Assert.Equal(["app", "app", "command", "command"], backend.History["work"].Select(r => r.Source));
        (backend.Source, backend.OutOfCommand) = (LimitSource.App, true);
        await Again(model, clock);
        Assert.Equal(["app", "app", "app", "app"], backend.History["work"].Select(r => r.Source));
    }

    [Fact]
    public async Task Two_workspaces_of_one_email_address_have_a_past_each()
    {
        var (backend, clock) = (new FakeBackend { Email = "you@example.com", Allowance = "own", Left = 50 }, new Clock());
        var (model, row) = await Loaded(backend, clock);
        async Task<List<double>> Shown(MainModel model, AccountRow row) => (await model.HistoryAsync(row)).Where(r => r.Name == "5-hour").Select(r => r.Left).ToList();
        (backend.Allowance, backend.Left) = ("shared", 90);
        await Again(model, clock);
        Assert.Equal([90], await Shown(model, row));
        (backend.Allowance, backend.Left) = ("own", 40);
        await Again(model, clock);
        Assert.Equal([50, 40], await Shown(model, row));
        Assert.All(backend.History["work"], r => Assert.Matches("^[0-9A-F]{8}$", r.Who));

        // Also after a restart, before anything is read.
        var next = new MainModel(backend, () => clock.Now);
        await next.LoadAsync();
        Assert.Equal([50, 40], await Shown(next, next.Rows.Single(r => r.Name == "work")));
    }

    [Fact]
    public async Task Nothing_older_than_90_days_is_shown_or_stays_when_the_history_is_off()
    {
        var (backend, clock) = (new FakeBackend(), new Clock());
        backend.History["work"] = [new(clock.Now.AddDays(-91), "5-hour", 1, null), new(clock.Now.AddDays(-89), "5-hour", 2, null)];
        var (model, row) = await Loaded(backend, clock);
        Assert.Equal([2, 6, 60], (await model.HistoryAsync(row)).Select(r => r.Left));
        model.KeepHistory = false;
        await Again(model, clock);
        Assert.Single(backend.Trims);
        clock.Now = clock.Now.AddDays(1);
        await Again(model, clock);
        Assert.Equal([AppTests.Now, clock.Now], backend.Trims);
    }

    [Fact]
    public async Task Clearing_waits_for_a_reading_that_is_still_being_saved()
    {
        var (backend, clock) = (new FakeBackend(), new Clock());
        var (model, row) = await Loaded(backend, clock);
        Assert.Null(await model.ClearHistoryAsync(row));
        Assert.False(backend.History.ContainsKey("work"));
        backend.HistoryProblem = new GraftException("In use.");
        Assert.Equal("In use.", await model.ClearHistoryAsync(row));
    }

    [Fact]
    public void The_past_in_words()
    {
        var now = AppTests.Now;
        LimitReading At(double hours, double left, double resets) => new(now.AddHours(hours), "5-hour", left, now.AddHours(resets));
        LimitReading[] history = [At(-30, 1, -25), At(-7, 40, -3), At(-4, 12, -3), At(-2, 90, 2), At(-0.5, 75, 2), At(-0.2, 0, 2) with { Name = "Weekly" }];
        var settings = new Settings();
        var day = LimitPast.Of(history, "5-hour", 1, settings, now);
        Assert.Equal(4, day.Readings.Count);
        Assert.Equal([now.AddHours(-3)], day.Resets);
        Assert.Equal($"Least: 12% left, {now.AddHours(-4):t}. 1 reset.", day.Summary);
        Assert.Equal([$"{now.AddHours(-2):t} to now: least 75% left", $"{now.AddHours(-7):t} to {now.AddHours(-3):t}: least 12% left"], day.Lines);
        Assert.Contains("2 resets", LimitPast.Of(history, "5-hour", 7, settings, now).Summary);
        settings.ShowUsed = true;
        Assert.StartsWith("Most: 88% used", LimitPast.Of(history, "5-hour", 1, settings, now).Summary);
        Assert.Equal("Nothing was read in this time.", LimitPast.Of(history, "other", 1, settings, now).Summary);
        Assert.StartsWith("No history yet.", LimitPast.Of([], "5-hour", 1, settings, now).Summary);
        settings.KeepHistory = false;
        Assert.StartsWith("No history is kept.", LimitPast.Of([], "5-hour", 1, settings, now).Summary);
        // The line has a gap where the PC was off.
        Assert.Equal([1, 3, 1], LimitChart.Runs([At(-30, 1, 0), At(-7, 1, 0), At(-4, 1, 0), At(-2, 1, 0), At(2, 1, 0)]).Select(r => r.Count));
    }
}
