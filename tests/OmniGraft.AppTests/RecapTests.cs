using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class RecapTests
{
    /// Two hours ahead in winter and three in summer.
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Helsinki");
    private static readonly RecapPeriod May = new("May", "May", new(2030, 5, 1), new(2030, 5, 31));
    private static readonly RecapPeriod Year = new("2030 in review", "2030 in review", new(2030, 1, 1), new(2030, 12, 31), IsYear: true);
    private static readonly RecapPeriod All = new("All", "All time", null, new(2030, 12, 31));

    private static DateTimeOffset At(int month, int day, int hour = 12, int year = 2030)
    {
        var time = new DateTime(year, month, day, hour, 0, 0);
        return new(time, Zone.GetUtcOffset(time));
    }

    private static TokenUse Used(DateTimeOffset at, long output = 1000, string model = "claude-opus-5-6", long input = 0, long read = 0) => new(at, model, "", "a", input, read, 0, 0, output);

    private static Recap? Of(RecapPeriod period, IEnumerable<TokenUse> uses, DateTimeOffset whole = default) =>
        Recap.Of(uses, period, whole, new(new()), DayOfWeek.Sunday, zone: Zone);

    /// So many days in a row from the first of January.
    private static IEnumerable<TokenUse> InARow(int days) => Enumerable.Range(0, days).Select(d => Used(At(1, 1).AddDays(d)));

    [Fact]
    public void The_figures_of_a_period_come_from_its_own_replies()
    {
        var recap = Of(May, [Used(At(4, 30), 99_000), Used(At(5, 1)), Used(At(5, 2), 3000), Used(At(5, 2, 13), 4000), Used(At(5, 9), 2000, "gpt-6-sol"), Used(At(6, 1), 99_000)])!;
        var card = recap.Card(price: true, models: true, badges: true);
        Assert.Equal(["Tokens: 10 K", "Estimated API price: $0.18", "Replies: 4", "Reused from cache: -", "Active days: 3 (of 31)", "Longest streak: 2 days", $"Busiest day: {new DateTime(2030, 5, 2).ToString("d MMM yyyy", Wording.Dates)} (7 K tokens)"],
            card.Figures.Select(f => f.ToString()));
        Assert.Equal("Models: claude-opus-5-6 80%, gpt-6-sol 20%", card.Models);
        Assert.Equal((31, 1, 0), (card.Bars.Count, card.Bars[1].Height, card.Days.Count));
        Assert.Equal("The price is an estimate for the API, not what the plan costs.", card.Note);
        Assert.False(card.HasBadges);

        var less = recap.Card(price: false, models: false, badges: true);
        Assert.DoesNotContain("$", less.Text);
        Assert.DoesNotContain("price", less.Text);
        Assert.DoesNotContain("opus", less.Text);
        // In one day there are no days to compare.
        var day = Of(new("", "Today", new(2030, 5, 2), new(2030, 5, 2)), [Used(At(5, 2))])!.Card(false, true, true);
        Assert.Equal((3, 24), (day.Figures.Count, day.Bars.Count));
        Assert.Null(Of(May, [Used(At(6, 1))]));
    }

    [Fact]
    public void A_year_begins_and_ends_at_midnight_here()
    {
        // 22:00 in London on 31 December is already the new year in Helsinki.
        var begins = new DateTimeOffset(2029, 12, 31, 22, 0, 0, TimeSpan.Zero);
        var recap = Of(Year, [Used(begins.AddMinutes(-1), 100), Used(begins, 10), Used(begins.AddYears(1).AddMinutes(-1), 1), Used(begins.AddYears(1), 100)])!;
        Assert.Equal((11, 2, 1), (recap.Sum.Total, recap.Activity.ActiveDays, recap.Activity.Longest));
        var days = recap.Card(false, false, false).Days;
        // The first of January is a Tuesday. The two days before it only fill the week.
        Assert.Equal((new DateOnly(2029, 12, 30), 367, -1, -1, 4), (days[0].Date, days.Count, days[0].Level, days[1].Level, days[2].Level));
        Assert.Equal(new DateOnly(2030, 12, 31), days[^1].Date);
        // A leap year that ends with the first day of a week needs 54 of them.
        var leap = Of(new("", "", new(2028, 1, 1), new(2028, 12, 31), IsYear: true), [Used(At(1, 1, year: 2028)), Used(At(12, 31, year: 2028))])!;
        Assert.Equal((2, 2L, 1000L), (leap.Activity.ActiveDays, leap.Sum.Replies, leap.Activity.Days.First(d => d.Date == new DateOnly(2028, 1, 1)).Sum.Total));
    }

    [Fact]
    public void All_time_is_longer_than_the_calendar_of_a_year()
    {
        var recap = Of(All, [Used(At(3, 1, year: 2028)), Used(At(3, 2, year: 2028)), Used(At(6, 1))])!;
        Assert.Equal((new DateOnly(2028, 3, 1), 3, 2), (recap.First, recap.Activity.ActiveDays, recap.Activity.Longest));
        Assert.Equal((34, 3000L), (recap.Bars.Count, recap.Sum.Total));
    }

    [Fact]
    public void What_may_be_missing_is_said_only_when_it_may_be()
    {
        string Note(RecapPeriod period, DateTimeOffset whole) => Of(period, [Used(At(5, 9))], whole)!.Card(false, true, true).Note;
        Assert.Equal("", Note(May, default));
        Assert.Equal("", Note(May, At(5, 1, 0)));
        Assert.StartsWith($"Complete since {TokensModel.Date(new(2030, 5, 2))}. Older chats may be missing", Note(May, At(5, 1, 1)));
        Assert.StartsWith("Older chats may be missing", Note(May, At(7, 1)));
        // Before the first reply that is left there may have been others.
        Assert.StartsWith($"Complete since {TokensModel.Date(new(2030, 4, 2))}. ", Note(All, At(4, 1)));
        Assert.Equal("", Note(All, default));
    }

    [Theory]
    [InlineData(999_999, "")] // Shown as 1 M.
    [InlineData(1_000_000, "1 million tokens")]
    [InlineData(9_999_999, "1 million tokens")]
    [InlineData(10_000_000, "10 million tokens")]
    [InlineData(99_999_999, "10 million tokens")]
    [InlineData(100_000_000, "100 million tokens")]
    [InlineData(999_999_999, "100 million tokens")]
    [InlineData(1_000_000_000, "1 billion tokens")]
    public void A_badge_for_tokens_needs_all_of_them(long tokens, string badge) =>
        Assert.Equal(badge, string.Join(", ", Of(Year, [Used(At(5, 1), tokens)])!.Badges));

    [Theory]
    [InlineData(6, "")]
    [InlineData(7, "7 days in a row")]
    [InlineData(29, "7 days in a row")]
    [InlineData(30, "30 days in a row")]
    [InlineData(99, "30 days in a row")]
    [InlineData(100, "100 days in a row, 100 active days")]
    public void A_badge_for_days_needs_all_of_them(int days, string badges) =>
        Assert.Equal(badges, string.Join(", ", Of(Year, InARow(days))!.Badges));

    [Theory]
    [InlineData(99, "")]
    [InlineData(100, "100 active days")]
    public void Active_days_need_not_be_in_a_row(int days, string badge) =>
        Assert.Equal(badge, string.Join(", ", Of(Year, Enumerable.Range(0, days).Select(d => Used(At(1, 1).AddDays(2 * d))))!.Badges));

    [Theory]
    [InlineData(899, "")]
    [InlineData(900, "90% reused from cache")]
    [InlineData(901, "90% reused from cache")]
    public void The_badge_for_the_cache_needs_nine_tenths(long read, string badge) =>
        Assert.Equal(badge, string.Join(", ", Of(Year, [Used(At(5, 1), input: 1000 - read, read: read)])!.Badges));

    [Fact]
    public void A_model_counts_once_for_its_badge_whatever_its_version()
    {
        string Badges(params string[] models) => string.Join(", ", Of(Year, models.Select(m => Used(At(5, 1), model: m)))!.Badges);
        string[] four = ["claude-opus-5-6", "claude-opus-5-6-20300101", "claude-opus-5-6[1m]", "", "gpt-6-sol", "gpt-5.5", "gpt-5.4"];
        Assert.Equal("", Badges(four));
        Assert.Equal("5 or more models", Badges([.. four, "gpt-5.2"]));
    }

    [Fact]
    public void Only_models_of_the_list_are_named()
    {
        var card = Of(Year, [Used(At(5, 1), 600, "arn:aws:bedrock:us-east-1:123456789012:profile/secret"), Used(At(5, 1), 396), Used(At(5, 1), 4, "gpt-5.5")])!.Card(true, true, true);
        Assert.Equal("Models: claude-opus-5-6 39%, gpt-5.5 <1%, others 60%", card.Models);
        Assert.Contains("It leaves out 600 tokens whose model has no known price.", card.Note);
        Assert.Contains("+", card.Figures[1].Value);
        Assert.DoesNotContain("secret", card.Text);
        Assert.Equal("", Of(Year, [Used(At(5, 1), model: @"C:\models\secret")])!.Card(true, true, true).Models);
    }
}
