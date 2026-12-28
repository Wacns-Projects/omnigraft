using System.IO;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// What stands on the time line of resets and renewals, and in its calendar file.
public sealed class ResetsTests
{
    public ResetsTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static readonly DateTimeOffset Now = AppTests.Now; // a Tuesday, 10:00
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now.DateTime);
    private readonly FakeBackend backend = new();
    private readonly Clock clock = new();

    private async Task<MainModel> Loaded(bool read = true)
    {
        backend.Limits["work"] = [new("5-hour", 40, Now.AddHours(3), TimeSpan.FromHours(5)), new("Weekly", 0, Now.AddDays(3), TimeSpan.FromDays(7)), new("Other", 80, null)];
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        if (read) await model.RefreshAsync(asked: true);
        return model;
    }

    private static Subscription Plan(string name, int days, AccountLink? whose = null, bool renews = true) => new(Guid.NewGuid(), name, null, Every.Month, Today.AddDays(days), renews) { Account = whose };

    [Fact]
    public async Task An_account_shows_only_what_is_known_the_soonest_first()
    {
        var model = await Loaded();
        var row = Assert.Single(model.ResetRows());
        Assert.Equal((true, Provider.Claude), (row.HasApp, row.App));
        Assert.Equal([ResetKind.Short, ResetKind.Long], row.All.Select(m => m.What.Kind));
        Assert.StartsWith("5-hour limit resets ", row.Next);
        Assert.StartsWith("Weekly limit used up until ", row.All[1].Brief);
        Assert.Contains("None left", row.All[1].Words);
        Assert.All(row.All, m => Assert.False(m.IsOld));
    }

    [Fact]
    public async Task An_account_that_was_not_read_gets_no_date_but_a_reason()
    {
        var model = await Loaded(read: false);
        Assert.Empty(model.ResetRows());
        Assert.Contains(model.WithoutReset(), l => l.StartsWith("Not read yet: ") && l.Contains("work"));
    }

    [Fact]
    public async Task A_reading_from_before_says_how_old_it_is_and_a_reset_that_is_over_goes()
    {
        var model = await Loaded();
        clock.Now = Now.AddHours(2);
        var marks = Assert.Single(model.ResetRows()).All;
        Assert.Equal((2, true), (marks.Count, marks.All(m => m.IsOld && m.Words.Contains(" As of ") && m.Left.Contains("as of "))));
        clock.Now = Now.AddHours(4);
        Assert.Equal(ResetKind.Long, Assert.Single(Assert.Single(model.ResetRows()).All).What.Kind);
        clock.Now = Now.AddDays(4);
        Assert.Empty(model.ResetRows());
        Assert.Contains(model.WithoutReset(), l => l.StartsWith("Reset since the last reading: "));
        // The same once the old figures are gone from the list, and when it starts again.
        model.ShowUsage();
        Assert.Empty(model.Rows.Single(r => r.Name == "work").RawLimits);
        Assert.Contains(model.WithoutReset(), l => l.StartsWith("Reset since the last reading: ") && l.Contains("work"));
        await model.Saved;
        var again = new MainModel(backend, () => clock.Now);
        await again.LoadAsync();
        Assert.Contains(again.WithoutReset(), l => l.StartsWith("Reset since the last reading: ") && l.Contains("work"));
        // And once more, after a run that could read nothing.
        backend.UsageProblem = new GraftException("Made-up problem.");
        await again.RefreshAsync(asked: true);
        await again.Saved;
        clock.Now += TimeSpan.FromDays(1);
        var third = new MainModel(backend, () => clock.Now);
        await third.LoadAsync();
        Assert.Contains(third.WithoutReset(), l => l.StartsWith("Reset since the last reading: ") && l.Contains("work"));
    }

    [Fact]
    public async Task An_account_whose_dates_are_all_of_hidden_limits_says_that()
    {
        backend.LoadSettings().Limits = [new(Provider.Claude, "5-hour", Hidden: true), new(Provider.Claude, "Weekly", Hidden: true)];
        var model = await Loaded();
        Assert.Empty(model.ResetRows());
        Assert.Contains(model.WithoutReset(), l => l.StartsWith("Limits with a known reset are hidden: ") && l.Contains("work"));
        Assert.DoesNotContain(model.WithoutReset(), l => l.StartsWith("Reset since"));
    }

    [Fact]
    public async Task A_plan_stands_with_its_account_and_one_for_none_by_itself()
    {
        var model = await Loaded();
        var work = model.Rows.Single(r => r.Name == "work");
        backend.Subscriptions = [Plan("Max", 5, MainModel.LinkTo(work)), Plan("Music", 9, renews: false), Plan("Over", -2, renews: false)];
        await model.Subscriptions.LoadAsync();
        var rows = model.ResetRows();
        Assert.Equal(2, rows.Count);
        Assert.Equal([ResetKind.Short, ResetKind.Long, ResetKind.Renewal], rows[0].All.Select(m => m.What.Kind));
        Assert.Equal(("Music", false, "Ends"), (rows[1].Name, rows[1].HasApp, rows[1].All[0].Title));
        // The list has the whole-day ones first in their day.
        var days = ResetCalendar.Days(ResetCalendar.In(rows, Now, 30), Now);
        Assert.Equal(["Today", 4], new object[] { days[0].Name, days.Count });
        Assert.Equal("All day", days[^1].Lines[0].Time);
        Assert.Single(ResetCalendar.In(rows, Now, 1).SelectMany(r => r.Marks));
    }

    [Fact]
    public async Task The_file_has_the_same_marks_after_a_restart_and_another_reading()
    {
        var model = await Loaded();
        backend.Subscriptions = [Plan("Max", 5)];
        await model.Subscriptions.LoadAsync();
        var first = model.CalendarEntries();
        // Two limits, and every month of a year.
        Assert.Equal((2, 12), (first.Count(e => e.At is not null), first.Count(e => e.At is null)));
        Assert.Equal(first.Count, first.Select(e => e.Id).Distinct().Count());
        Assert.Contains(first, e => e.Title.EndsWith("work: 5-hour limit resets"));
        Assert.DoesNotContain(first, e => e.Text.Contains("tomorrow"));
        clock.Now = Now.AddMinutes(30);
        backend.Limits["work"] = [new("5-hour", 20, Now.AddHours(4), TimeSpan.FromHours(5))];
        var again = new MainModel(backend, () => clock.Now);
        await again.LoadAsync();
        await again.RefreshAsync(asked: true);
        var moved = again.CalendarEntries().First(e => e.At is not null);
        Assert.Equal(first.First(e => e.At is not null).Id, moved.Id);
        Assert.Equal(Now.AddHours(4), moved.At);
        Assert.All(first, e => Assert.DoesNotContain("work", e.Id));
    }

    [Fact]
    public async Task Saving_says_what_came_of_it()
    {
        var model = await Loaded();
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var file = Path.Combine(folder, "a.ics");
            Assert.Equal("Saved with 2 dates.", await model.SaveCalendarAsync(file));
            var bytes = File.ReadAllBytes(file);
            Assert.Equal((byte)'B', bytes[0]); // no mark before the text
            Assert.StartsWith("The file couldn’t be saved.", await model.SaveCalendarAsync(Path.Combine(folder, "none", "a.ics")));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Signs_keep_their_place_and_those_that_would_cover_each_other_go_below()
    {
        var to = Now.AddDays(1);
        var places = ResetTrack.Places([Now, Now.AddMinutes(10), Now.AddHours(12), to], Now, to, 216);
        Assert.Equal([0, 1, 0, 0], places.Select(p => p.Line));
        Assert.Equal((8, 108, 208), (places[0].X, places[2].X, places[3].X));
    }

    [Fact]
    public void A_day_begins_at_midnight_on_either_side_of_summer_time()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Helsinki");
        DateTimeOffset At(int month, int day, int hour, int offset) => new(2030, month, day, hour, 0, 0, TimeSpan.FromHours(offset));
        // The night to 31 March is an hour shorter, and that to 27 October an hour longer.
        Assert.Equal([At(3, 31, 0, 2), At(4, 1, 0, 3)], ResetCalendar.Ticks(At(3, 30, 10, 2), At(4, 1, 11, 3), zone).Select(t => t.At));
        Assert.Equal([At(10, 27, 0, 3), At(10, 28, 0, 2)], ResetCalendar.Ticks(At(10, 26, 10, 3), At(10, 28, 11, 2), zone).Select(t => t.At));
    }

    [Theory]
    [InlineData(1, 4)]
    [InlineData(7, 7)]
    public void The_lines_of_time_stand_at_whole_hours_and_days(int days, int count)
    {
        var ticks = ResetCalendar.Ticks(Now, Now.AddDays(days)).ToList();
        Assert.Equal(count, ticks.Count);
        Assert.All(ticks, t => Assert.Equal(0, Wording.Here(t.At, Now).Hour % (days == 1 ? 6 : 24)));
        Assert.InRange(ResetCalendar.Ticks(Now, Now.AddDays(30)).Count(), 4, 5);
    }
}
