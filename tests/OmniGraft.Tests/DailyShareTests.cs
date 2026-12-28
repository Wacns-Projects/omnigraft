using System.Text.Json;
using System.Text.Json.Nodes;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public class DailyShareTests
{
    private static readonly TimeSpan Week = TimeSpan.FromDays(7);
    private static readonly DayOfWeek[] Weekend = [DayOfWeek.Saturday, DayOfWeek.Sunday];

    /// A time in March 2026, whose 11th is a Wednesday.
    private static DateTimeOffset At(string time) => DateTimeOffset.Parse("2026-03-" + time + "Z", System.Globalization.CultureInfo.InvariantCulture);
    private static LimitReading Was(string at, double left, string resets = "14 00:00", string name = "Weekly") => new(At(at), name, left, At(resets));
    private static DailyShare Share(string now, string? resets, double left, DayOfWeek[]? off = null, params LimitReading[] past) =>
        DailyShare.Of(new("Weekly", left, resets is null ? null : At(resets), Week), past, At(now), true, off ?? [], At(now), TimeZoneInfo.Utc)!;

    [Theory]
    // Whole days: today, Thursday and Friday.
    [InlineData("11 12:00", "14 00:00", 60, false, ShareKind.Share, 20, 20)]
    // The day of the reset counts up to it.
    [InlineData("11 12:00", "14 12:00", 70, false, ShareKind.Share, 20, 20)]
    [InlineData("11 12:00", "12 06:00", 50, false, ShareKind.Share, 40, 10)]
    // The week began at six today, so there are three quarters of today. It was full then, and the 30 are more than today's share.
    [InlineData("11 12:00", "18 06:00", 70, false, ShareKind.Share, 0, 11.2)]
    // The weekend gets nothing.
    [InlineData("11 12:00", "16 00:00", 60, true, ShareKind.Share, 20, 20)]
    [InlineData("11 12:00", "16 00:00", 60, false, ShareKind.Share, 12, 12)]
    // Today is a day off, from its first minute to its last.
    [InlineData("14 00:00", "18 00:00", 40, true, ShareKind.DayOff, 0, 20)]
    [InlineData("15 23:59", "18 00:00", 40, true, ShareKind.DayOff, 0, 20)]
    [InlineData("15 12:00", "16 06:00", 40, true, ShareKind.DayOff, 0, 40)]
    [InlineData("14 12:00", "16 00:00", 40, true, ShareKind.NoWorkingDay, 40, 0)]
    [InlineData("14 12:00", "15 12:00", 40, true, ShareKind.NoWorkingDay, 40, 0)]
    // Nothing has to be kept for later.
    [InlineData("13 12:00", "16 00:00", 40, true, ShareKind.All, 40, 0)]
    [InlineData("13 12:00", "13 18:00", 40, false, ShareKind.All, 40, 0)]
    [InlineData("13 12:00", "14 00:00", 40, false, ShareKind.All, 40, 0)]
    [InlineData("11 12:00", "14 00:00", 0, false, ShareKind.UsedUp, 0, 0)]
    [InlineData("11 12:00", null, 60, false, ShareKind.NoReset, 0, 0)]
    [InlineData("11 12:00", "11 12:00", 60, false, ShareKind.Old, 0, 0)]
    public void The_working_days_until_the_reset_share_what_is_left(string now, string? resets, double left, bool weekendOff, ShareKind kind, double today, double later)
    {
        var its = Share(now, resets, left, weekendOff ? Weekend : []);
        Assert.Equal((kind, today, later), (its.Kind, Math.Round(its.Left, 6), Math.Round(its.Later, 6)));
    }

    [Theory]
    // The clock goes forward on the 29th at two, and back on 25 October at three. Both days are one day.
    [InlineData("2026-03-28T12:00+01:00", "2026-03-31T00:00+02:00", 2)]
    [InlineData("2026-10-24T12:00+02:00", "2026-10-27T00:00+01:00", 2)]
    // On that day itself, just after its midnight.
    [InlineData("2026-03-29T00:01+01:00", "2026-03-31T00:00+02:00", 2)]
    [InlineData("2026-10-25T00:01+02:00", "2026-10-27T00:00+01:00", 2)]
    // There is no midnight on that day, or there are two.
    [InlineData("2026-03-28T12:00+01:00", "2026-03-31T00:00+02:00", 0)]
    [InlineData("2026-03-29T01:01+02:00", "2026-03-31T00:00+02:00", 0)]
    [InlineData("2026-10-24T12:00+02:00", "2026-10-27T00:00+01:00", 0)]
    [InlineData("2026-10-25T00:01+02:00", "2026-10-27T00:00+01:00", 0)]
    public void A_day_on_which_the_clock_changes_is_one_day(string now, string resets, int hour)
    {
        var zone = Changing(hour);
        var (at, end) = (DateTimeOffset.Parse(now, null), DateTimeOffset.Parse(resets, null));
        var days = (end.Date - at.Date).Days;
        // In whatever time zone the command has the time.
        foreach (var time in new[] { at, at.ToUniversalTime() })
        {
            var its = DailyShare.Of(new("Weekly", 60, end, Week), [], time, true, [], time, zone)!;
            Assert.Equal((ShareKind.Share, 60.0 / days, 60.0 / days), (its.Kind, Math.Round(its.Left, 6), Math.Round(its.Later, 6)));
        }
    }

    [Fact]
    public void What_was_used_earlier_today_comes_from_saved_readings()
    {
        // 60 were left at midnight, so 20 are for each of three days, and 8 of them are used.
        var its = Share("11 12:00", "14 00:00", 52, null, Was("10 23:00", 60), Was("11 08:00", 60), Was("11 11:00", 55));
        Assert.Equal((ShareKind.Share, 20.0, 8.0, 12.0, 20.0, null), (its.Kind, its.Today, its.Used, its.Left, its.Later, its.Since));
        // More than the share was used, so the days after it have less.
        its = Share("11 12:00", "14 00:00", 30, null, Was("10 23:00", 60), Was("11 08:00", 60));
        Assert.Equal((20.0, 30.0, 0.0, 15.0), (its.Today, its.Used, its.Left, its.Later));
        // Another limit, a time to come and somebody else's clock say nothing.
        its = Share("11 12:00", "14 00:00", 60, null, Was("10 23:00", 90, name: "Other weekly"), Was("11 08:00", 80, name: "Other weekly"), Was("11 13:00", 90));
        Assert.Equal((0.0, At("11 12:00")), (its.Used, its.Since));
        // A little more left than before is no use.
        Assert.Equal(0, Share("11 12:00", "14 00:00", 61, null, Was("10 23:00", 60), Was("11 08:00", 60)).Used);
    }

    [Fact]
    public void What_nobody_read_is_not_guessed()
    {
        // Nothing from this morning: only from now on.
        Assert.Equal((0.0, At("11 12:00")), Known(Share("11 12:00", "14 00:00", 52)));
        Assert.Equal((8.0, At("11 09:02")), Known(Share("11 12:00", "14 00:00", 52, null, Was("11 09:02", 60))));
        // 5 went between yesterday evening and this morning, and nothing says on which of the days.
        Assert.Equal((3.0, At("11 08:00")), Known(Share("11 12:00", "14 00:00", 52, null, Was("10 18:00", 60), Was("11 08:00", 55))));
        // The other way round, nothing went, though the PC was off all night.
        Assert.Equal((3.0, null), Known(Share("11 12:00", "14 00:00", 52, null, Was("10 18:00", 55.4), Was("11 08:00", 55))));

        static (double, DateTimeOffset?) Known(DailyShare its) => (its.Used, its.Since);
    }

    [Fact]
    public void Use_from_before_a_reset_is_not_of_this_week()
    {
        // It was due at six, and full then. Three quarters of today are of the new week.
        var its = Share("11 12:00", "18 06:00", 95, null, Was("11 05:00", 20, "11 06:00"), Was("11 08:00", 98, "18 06:00"));
        Assert.Equal((ShareKind.Share, 5.0, null), (its.Kind, its.Used, its.Since));
        Assert.Equal(100 * 0.75 / 7, its.Today, 6);
        // It came early, between two readings of today.
        its = Share("11 12:00", "18 06:00", 95, null, Was("11 05:00", 20), Was("11 08:00", 98, "18 06:00"));
        Assert.Equal((5.0, null), (its.Used, its.Since));
        // Or some time since yesterday evening. What was used on which day isn't known.
        its = Share("11 12:00", "17 22:00", 95, null, Was("10 20:00", 20), Was("11 08:00", 98, "17 22:00"));
        Assert.Equal((3.0, At("11 08:00")), (its.Used, its.Since));
    }

    [Fact]
    public void Old_figures_say_nothing_about_today()
    {
        var limit = new Limit("Weekly", 60, At("14 00:00"), Week);
        DailyShare? Read(string at, bool isCurrent = true, string now = "11 00:10") => DailyShare.Of(limit, [], At(at), isCurrent, [], At(now), TimeZoneInfo.Utc);
        Assert.Equal(ShareKind.Old, Read("11 00:05", isCurrent: false)!.Kind);
        Assert.Equal(ShareKind.Old, Read("10 22:00")!.Kind);
        // Nobody has asked for newer ones since the morning.
        Assert.Equal(ShareKind.Old, Read("11 00:05", now: "11 23:00")!.Kind);
        // The longest time between two refreshes.
        Assert.Equal(ShareKind.Share, Read("11 10:00", now: "11 11:02")!.Kind);
        // Nothing was read today, and much can have been used since midnight.
        Assert.Equal(new DailyShare(ShareKind.Unread), Read("10 23:58"));
    }

    [Theory]
    // What an app wrote down itself is old after a quarter of an hour, or once a newer reading was due. That is how the window has it too.
    [InlineData("{}", 14, true)]
    [InlineData("{}", 15, false)]
    [InlineData("""{"RefreshEvery":15}""", 16, true)]
    [InlineData("""{"RefreshEvery":60}""", 40, true)]
    [InlineData("""{"RefreshEvery":60}""", 62, false)]
    [InlineData("""{"RefreshEvery":0}""", 20, false)]
    [InlineData("""{"RefreshEvery":-1}""", 20, false)]
    // No choice that there is.
    [InlineData("""{"RefreshEvery":5000}""", 20, false)]
    [InlineData("""{"RefreshEvery":"60"}""", 20, false)]
    public void The_command_and_the_window_call_the_same_figures_old(string settings, int minutes, bool isCurrent)
    {
        var now = At("11 12:00");
        var every = DailyShare.RefreshEveryIn((JsonObject)JsonNode.Parse(settings)!);
        Assert.Equal(isCurrent, DailyShare.IsCurrent(new([]) { AsOf = now.AddMinutes(-minutes) }, every, now));
        Assert.True(DailyShare.IsCurrent(new([]), every, now));
    }

    [Theory]
    // Percent left at a time, with the reset if it was another one. Then the share of today, what is used of it, and since when that is known.
    // A larger plan gave some of it back, with the same reset. That is no new week.
    [InlineData("11 12:00", "14 00:00", 84, "11 09:00=20", 28, 0, "11 12:00")]
    [InlineData("11 13:00", "14 00:00", 80, "10 23:50=20, 11 00:00=20, 11 09:00=20, 11 12:00=84", 28, 4, "11 12:00")]
    [InlineData("11 12:00", "14 00:00", 80, "10 20:00=20, 11 08:00=84", 28, 4, "11 08:00")]
    // All of it, also with the same reset. What was used before isn't known.
    [InlineData("11 12:00", "14 00:00", 90, "11 05:00=20, 11 08:00=100", 33.333, 10, "11 08:00")]
    // It came early and began a new week.
    [InlineData("11 12:00", "18 06:00", 95, "11 05:00=20 until 14 00:00, 11 08:00=98", 10.714, 5, null)]
    // It was due.
    [InlineData("11 12:00", "18 06:00", 95, "11 05:00=20 until 11 06:00, 11 08:00=98", 10.714, 5, null)]
    // It was due today, though the time to the next one is shorter than the limit says it is long.
    [InlineData("11 12:00", "16 00:00", 95, "11 05:00=20 until 11 06:00, 11 08:00=98", 15.789, 5, null)]
    // Nobody used the week before, so no reading shows the reset. The new week began today.
    [InlineData("11 12:00", "18 06:00", 70, "10 20:00=100 until 11 06:00", 10.714, 30, null)]
    [InlineData("11 12:00", "18 06:00", 70, "", 10.714, 30, null)]
    // It began yesterday evening, and something was used by the first reading of today.
    [InlineData("11 12:00", "17 22:00", 95, "10 20:00=20 until 10 22:00, 11 08:00=98", 14.169, 3, "11 08:00")]
    // The clock of the PC is slow, so that the week seems to begin tomorrow. Today is no day off for that.
    [InlineData("11 23:55", "19 00:05", 100, "11 20:00=20 until 12 00:00", 12.495, 0, "11 23:55")]
    // The first reading after midnight shows that nothing went before it.
    [InlineData("11 12:00", "14 00:00", 50, "10 23:50=60, 11 00:00=60, 11 00:30=55", 20, 10, null)]
    [InlineData("11 12:00", "14 00:00", 50, "10 23:50=60, 11 00:30=55", 18.333, 5, "11 00:30")]
    // No history.
    [InlineData("11 12:00", "14 00:00", 60, "", 20, 0, "11 12:00")]
    public void What_was_left_when_today_began_is_known_or_said_not_to_be(string now, string resets, double left, string past, double today, double used, string? since)
    {
        var readings = past.Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', ' ') is [var day, var time, var had, ..] its
            ? Was($"{day} {time}", double.Parse(had, System.Globalization.CultureInfo.InvariantCulture), its.Length > 3 ? $"{its[4]} {its[5]}" : resets) : throw new FormatException(p)).ToArray();
        var share = Share(now, resets, left, null, readings);
        Assert.Equal((ShareKind.Share, today, used, since is null ? (DateTimeOffset?)null : At(since)), (share.Kind, Math.Round(share.Today, 3), Math.Round(share.Used, 3), share.Since));
        Assert.Equal(Math.Max(share.Today - share.Used, 0), share.Left, 6);
    }

    [Fact]
    public void Before_the_first_reading_of_a_day_nothing_is_said_about_it()
    {
        DailyShare Read(double left, string resets, DayOfWeek[]? off = null) =>
            DailyShare.Of(new("Weekly", left, At(resets), Week), [Was("10 23:00", 60)], At("10 23:50"), true, off ?? [], At("11 00:45"), TimeZoneInfo.Utc)!;
        Assert.Equal(new(ShareKind.Unread), Read(60, "14 00:00"));
        // These don't depend on what was used today.
        Assert.Equal(ShareKind.UsedUp, Read(0, "14 00:00").Kind);
        Assert.Equal(ShareKind.All, Read(60, "11 06:00").Kind);
        Assert.Equal(ShareKind.DayOff, Read(60, "14 00:00", [DayOfWeek.Wednesday]).Kind);
    }

    [Theory]
    // The clock went forward at two, so that day has 23 hours, and 18 of them are left at six. The other one has 25, and 18 are left at six.
    [InlineData("2026-03-29T12:00+02:00", "2026-04-05T06:00+02:00", 23)]
    [InlineData("2026-10-25T12:00+01:00", "2026-11-01T06:00+01:00", 25)]
    public void A_week_that_began_on_a_day_of_another_length_was_full_then(string now, string resets, int hours)
    {
        var (at, part) = (DateTimeOffset.Parse(now, null), 18.0 / hours);
        var its = DailyShare.Of(new("Weekly", 95, DateTimeOffset.Parse(resets, null), Week), [], at, true, [], at, Changing(2))!;
        Assert.Equal((ShareKind.Share, 5.0, null), (its.Kind, its.Used, its.Since));
        Assert.Equal(100 * part / (part + 6.25), its.Today, 6);
    }

    /// The clock goes forward on 29 March and back on 25 October.
    private static TimeZoneInfo Changing(int hour)
    {
        static TimeZoneInfo.TransitionTime On(int month, int day, int hour) => TimeZoneInfo.TransitionTime.CreateFixedDateRule(new(1, 1, 1, hour, 0, 0), month, day);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new(2026, 1, 1), new(2026, 12, 31), TimeSpan.FromHours(1), On(3, 29, hour), On(10, 25, hour + 1));
        return TimeZoneInfo.CreateCustomTimeZone("Example", TimeSpan.FromHours(1), "Example", "Example", "Example summer", [rule]);
    }

    [Fact]
    public void Only_limits_longer_than_a_day_have_a_share()
    {
        DailyShare? Of(TimeSpan? window) => DailyShare.Of(new("Example", 60, At("11 14:00"), window), [], At("11 12:00"), true, [], At("11 12:00"), TimeZoneInfo.Utc);
        Assert.Null(Of(TimeSpan.FromHours(5)));
        Assert.Null(Of(TimeSpan.FromDays(1)));
        Assert.Null(Of(null));
        Assert.NotNull(Of(TimeSpan.FromDays(30)));
    }

    [Fact]
    public void Without_days_off_it_agrees_with_the_mark_for_even_use()
    {
        // Midnight, so that the day and the moment are the same.
        foreach (var left in new[] { 10.0, 42.85, 42.86, 43, 90 })
        {
            var (limit, now) = (new Limit("Weekly", left, At("14 00:00"), Week), At("11 00:00"));
            var its = DailyShare.Of(limit, [], now, true, [], now, TimeZoneInfo.Utc)!;
            // More than a seventh for each day exactly when more is left than even use would leave.
            Assert.Equal(left > Forecast.EvenPace(limit, now), its.Today > 100 / 7.0);
        }
    }

    [Fact]
    public void The_command_takes_only_readings_of_whoever_is_signed_in()
    {
        var root = Directory.CreateTempSubdirectory("omnigraft-share").FullName;
        try
        {
            var account = new Account { Provider = Provider.ChatGpt, Name = "work", DataDir = Path.Combine(root, "work") };
            var (history, usage) = (new LimitHistory(root), new UsageReport([]) { Allowance = "one" });
            var signIn = new SignIn(true, "me@example.com");
            var mine = Figures.Mark(account, SignIn.AllowanceOf("one", signIn.Email));
            LimitReading By(string? who, double left, string? source = null, string? person = null) => new(At("11 08:00"), "Weekly", left, At("14 00:00"), source, who, person);
            history.Add(account, [By(mine, 1), By("another", 2), By(null, 3), By(mine, 4, LimitSource.App)]);
            Assert.Equal([1.0], DailyShare.PastOf(history, account, usage, signIn).Select(r => r.Left));
            // The two people of one organisation of Claude, and a reading from before 0.7.0.
            var claude = new Account { Provider = Provider.Claude, Name = "work", DataDir = Path.Combine(root, "claude") };
            history.Add(claude, [By("org", 5, LimitSource.App, Figures.Mark(claude, "me")), By("org", 6, LimitSource.App, "another"), By("org", 7, LimitSource.App)]);
            Assert.Equal([5.0, 7.0], DailyShare.PastOf(history, claude, new([]) { Source = LimitSource.App, Who = "org", ReadAs = new("me", null) }, signIn).Select(r => r.Left).Order());
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("{}", "")]
    [InlineData("""{"DaysOff":[6,0]}""", "Sunday, Saturday")]
    [InlineData("""{"DaysOff":[6,6,9,"x",null]}""", "Saturday")]
    [InlineData("""{"DaysOff":[0,1,2,3,4,5,6]}""", "")]
    [InlineData("""{"DaysOff":"x"}""", "")]
    public void Days_off_come_from_the_settings_file(string file, string expected) =>
        Assert.Equal(expected, string.Join(", ", DailyShare.DaysOffIn((JsonObject)JsonNode.Parse(file)!)));

    [Fact]
    public void The_command_says_it_in_a_column_and_in_json()
    {
        var now = DateTimeOffset.Now;
        string Said(DailyShare? its) => UsageAnswer.Today(its, now);
        Assert.Equal(["12% of 20%", "<1% of 20%", "0% of 20%", $"12% of 20% since {LimitText.When(now, now)}"], new[]
        {
            Said(new(ShareKind.Share, 20, 8, 12.9)), Said(new(ShareKind.Share, 20, 19.5, 0.5)), Said(new(ShareKind.Share, 20, 30)), Said(new(ShareKind.Share, 20, 8, 12, 5, now)),
        });
        Assert.Equal(["all that is left", "day off", "day off", "used up", "-", "-", "-", "-"],
            new[] { ShareKind.All, ShareKind.DayOff, ShareKind.NoWorkingDay, ShareKind.UsedUp, ShareKind.NoReset, ShareKind.Old, ShareKind.Unread }.Select(k => Said(new(k))).Append(Said(null)));
        Assert.Empty(UsageAnswer.AboutToday([null], Weekend));
        var about = UsageAnswer.AboutToday([null, new(ShareKind.Share, Since: now)], Weekend).ToList();
        Assert.Equal((3, "Days off: Saturday, Sunday."), (about.Count, about[^1]));
        Assert.Single(UsageAnswer.AboutToday([new(ShareKind.Share)], []));

        var json = JsonSerializer.Serialize(UsageAnswer.Of(new DailyShare(ShareKind.Share, 20.19, 8, 12.19, 5.55, now)), new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        var its = JsonNode.Parse(json)!;
        // Only limits that have a share get the field.
        var both = UsageAnswer.Of(Account.Default(Provider.Claude), new([new("5-hour", 10, now.AddHours(1), TimeSpan.FromHours(5)), new("Weekly", 60, now.AddDays(3), TimeSpan.FromDays(7))]), null, now,
            l => l.Name == "Weekly" ? new(ShareKind.UsedUp) : null);
        var limits = JsonSerializer.SerializeToNode(both, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })!["limits"]!;
        Assert.False(limits[0]!.AsObject().ContainsKey("today"));
        Assert.Equal("usedUp", (string?)limits[1]!["today"]!["kind"]);
        Assert.Equal(("share", 20.1, 8.0, 12.1, 5.5), ((string)its["kind"]!, (double)its["sharePercent"]!, (double)its["usedPercent"]!, (double)its["leftPercent"]!, (double)its["laterPercentPerDay"]!));
        // Used is rounded up, so that the limit never looks better than it is, but not for the tiny errors of the computer.
        Assert.Equal((8.8, 0.1, 1.1), (Uses(8.71), Uses(0.01), Uses(61.1 - 60)));
        double? Uses(double used) => UsageAnswer.Of(new DailyShare(ShareKind.Share, 20, used))!.UsedPercent;
        Assert.Equal(new("dayOff", null, null, null, null, 15), UsageAnswer.Of(new DailyShare(ShareKind.DayOff, Later: 15)));
        Assert.Equal(new("all", null, null, null, 40, null), UsageAnswer.Of(new DailyShare(ShareKind.All, Left: 40)));
        var limit = new Limit("Weekly", 60, now.AddDays(1), Week);
        var line = Assert.Single(UsageAnswer.Of(new Account { Provider = Provider.Claude, Name = "work", DataDir = "x" }, new([limit]), null, now, _ => new(ShareKind.UsedUp)).Limits);
        Assert.Equal("usedUp", line.Today!.Kind);
    }
}
