using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class ActivityTests
{
    private static readonly DateOnly Today = new(2030, 5, 15); // A Wednesday.
    /// Two hours ahead in winter and three in summer, from 31 March to 27 October in 2030.
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Helsinki");

    private static DateTimeOffset At(DateOnly day, int hour = 12, int minute = 0)
    {
        var time = day.ToDateTime(new(hour, minute));
        return new(time, Zone.GetUtcOffset(time));
    }

    private static TokenUse Used(DateTimeOffset at, long output = 1000, string model = "claude-opus-5-6") => new(at, model, "", "a", 0, 0, 0, 0, output);

    private static ActivityYear Year(IEnumerable<TokenUse> uses, DateOnly? today = null, DateTimeOffset whole = default, bool byPrice = false, DayOfWeek start = DayOfWeek.Monday) =>
        ActivityYear.Of(uses, whole, today ?? Today, byPrice, start, Zone);

    private static ActivityYear Ago(params int[] days) => Year(days.Select(d => Used(At(Today.AddDays(-d)))));

    [Theory]
    [InlineData(new[] { 0, 1, 2 }, 3, 3)]
    [InlineData(new[] { 1, 2 }, 2, 2)] // Today has only begun.
    [InlineData(new[] { 2, 3 }, 0, 2)]
    [InlineData(new[] { 0, 2, 3, 4 }, 1, 3)]
    [InlineData(new int[0], 0, 0)]
    public void A_streak_ends_with_a_day_left_out(int[] days, int current, int longest)
    {
        var year = Ago(days);
        Assert.Equal((days.Length, current, longest), (year.ActiveDays, year.Current, year.Longest));
    }

    [Theory]
    [InlineData(DayOfWeek.Monday, 367)]
    [InlineData(DayOfWeek.Sunday, 368)]
    [InlineData(DayOfWeek.Wednesday, 365)]
    [InlineData(DayOfWeek.Thursday, 371)]
    public void It_begins_with_a_week_and_ends_today(DayOfWeek start, int days)
    {
        var first = Today.AddDays(1 - days);
        var year = Year([Used(At(first, 0)), Used(At(first.AddDays(-1), 23, 59)), Used(At(Today, 23, 59)), Used(At(Today.AddDays(1), 0))], start: start);
        Assert.Equal((days, first, start, Today), (year.Days.Count, year.Days[0].Date, year.Days[0].Date.DayOfWeek, year.Days[^1].Date));
        Assert.Equal((2, 1, 1), (year.ActiveDays, year.Days[0].Sum.Replies, year.Days[^1].Sum.Replies));
    }

    [Fact]
    public void Days_are_those_of_the_clock_here()
    {
        // Before and after midnight, a leap day, and both changes of the clock.
        Assert.Equal(2, Year([Used(At(Today.AddDays(-1), 23, 59)), Used(At(Today, 0))]).Current);
        Assert.Equal(3, Year([Used(At(new(2028, 2, 28))), Used(At(new(2028, 2, 29))), Used(At(new(2028, 3, 1)))], new(2028, 3, 1)).Current);
        foreach (var change in new DateOnly[] { new(2030, 3, 31), new(2030, 10, 27) })
        {
            var uses = new[] { Used(At(change.AddDays(-1), 23, 59)), Used(At(change, 0)), Used(At(change, 23, 59)), Used(At(change.AddDays(1), 0)) };
            var year = Year(uses, change.AddDays(1));
            Assert.Equal([1, 2, 1], year.Days.TakeLast(3).Select(d => d.Sum.Replies));
            Assert.Equal(3, year.Current);
        }
    }

    [Fact]
    public void Levels_are_quarters_of_the_days_with_use()
    {
        int[] Levels(bool byPrice, params TokenUse[] uses) => Year(uses, byPrice: byPrice).Days.Where(d => d.Sum.Replies > 0).Select(d => d.Level).ToArray();
        TokenUse Day(int ago, long output, string model = "claude-opus-5-6") => Used(At(Today.AddDays(-ago)), output, model);
        // One day far above the others doesn't make them all look the same.
        Assert.Equal([1, 1, 2, 2, 3, 3, 4, 4], Levels(false, Enumerable.Range(1, 8).Select(i => Day(8 - i, i == 8 ? 9_000_000 : i * 100)).ToArray()));
        Assert.Equal([4], Levels(false, Day(3, 10)));
        Assert.Equal([4, 4, 4], Levels(false, Day(3, 10), Day(2, 10), Day(1, 10)));
        // Without a known price a day still shows as used.
        var mixed = new[] { Day(2, 9000, "someone-else"), Day(1, 100) };
        Assert.Equal([1, 4], Levels(true, mixed));
        Assert.Equal([4, 2], Levels(false, mixed));
        Assert.Equal(0, Ago(0).Days[^2].Level);
    }

    [Fact]
    public void What_may_be_missing_is_said()
    {
        TokenUse[] uses = [Used(At(Today)), Used(At(Today.AddDays(-3))), Used(At(Today.AddDays(-4)))];
        var year = Year(uses, whole: At(Today.AddDays(-20)));
        // That day's morning may be missing.
        Assert.Equal(Today.AddDays(-19), year.CountedFrom);
        Assert.Equal("Used on at least 3 days. Streak now: 1 day. Longest streak: at least 2 days.", year.Summary);
        Assert.StartsWith("Complete since 26 ", year.Note);
        var first = year.Days[0].Date;
        year = Year(uses, whole: At(first, 0));
        Assert.Equal((null, ""), (year.CountedFrom, year.Note));
        Assert.Equal("Used on 3 days. Streak now: 1 day. Longest streak: 2 days.", year.Summary);
        Assert.Equal(first.AddDays(1), Year(uses, whole: At(first, 0, 1)).CountedFrom);
        // A streak that reaches back to where chats may be missing may be longer, whether or not today has use.
        foreach (var today in new[] { 0, 1 })
        {
            uses = Enumerable.Range(today, 5 - today).Select(d => Used(At(Today.AddDays(-d)))).ToArray();
            string Now(DateTimeOffset whole) => Year(uses, whole: whole).Summary.Split(". ")[1];
            Assert.Equal($"Streak now: at least {5 - today} days", Now(At(Today.AddDays(-4))));
            Assert.Equal($"Streak now: at least {5 - today} days", Now(At(Today.AddDays(-4), 0)));
            Assert.Equal($"Streak now: {5 - today} days", Now(At(Today.AddDays(-5), 0)));
        }
        // Claude Code can be set to keep nothing.
        Assert.StartsWith("Older chats may be missing", Year(uses, whole: At(Today)).Note);
        Assert.Equal("Used on 1 day. No streak now. Longest streak: 1 day.", Ago(2).Summary);
    }

    [Fact]
    public void A_day_says_its_figures()
    {
        string Last(params TokenUse[] uses) => Year(uses).Days[^1].ToString().Split(": ")[1];
        Assert.Equal("nothing", Last());
        Assert.Equal("1 K tokens, no known price, 1 reply", Last(Used(At(Today), model: "someone-else")));
        Assert.EndsWith("+, 2 replies", Last(Used(At(Today)), Used(At(Today), model: "someone-else")));
    }

    [Theory]
    [InlineData(5, 53)]
    [InlineData(200, 3)]
    [InlineData(380, 2)]
    [InlineData(581, 1)]
    [InlineData(2000, 1)]
    public void A_year_goes_on_below_where_it_does_not_fit(double width, int parts)
    {
        foreach (var days in new[] { 365, 371 })
        {
            var places = ActivityGrid.Places.In(width, days);
            var all = Enumerable.Range(0, days).Select(places.Of).ToList();
            Assert.Equal(parts, (places.Weeks + places.Columns - 1) / places.Columns);
            Assert.InRange(places.Side, 9, 14);
            Assert.All(all, r => Assert.True(r.Left >= 0 && r.Top > 0 && r.Right <= Math.Max(width, 9) && r.Bottom <= places.Size.Height));
            for (var i = 0; i < days; i++) Assert.DoesNotContain(all.Skip(i + 1), r => r.IntersectsWith(all[i]));
        }
        Assert.Equal(53, ActivityGrid.Places.In(double.PositiveInfinity, 371).Columns);
    }
}
