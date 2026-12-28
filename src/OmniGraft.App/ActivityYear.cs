using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One day of the calendar. Level is 0 without use, and otherwise 1 to 4 compared with the other days. It is -1 for a day before the first, which only fills the week.</summary>
internal sealed record ActivityDay(DateOnly Date, TokenSum Sum, int Level)
{
    public string Price { get; init; } = "";
    public override string ToString()
    {
        var day = Date.ToDateTime(default).ToString("ddd d MMM yyyy", Wording.Dates);
        if (Sum.Replies == 0) return Phrase.Of($"{day}: nothing");
        var (tokens, price) = (Phrase.Of($"{TokensModel.TokensOf(Sum)} tokens"), Price.Length > 0 ? Price : Phrase.Of("no known price"));
        return $"{day}: {tokens}, {price}, {Phrase.Count(Sum.Replies, $"1 reply", $"{Numbers.Count(Sum.Replies):count} replies")}";
    }
}

/// <summary>The 53 weeks up to today, from the first day of a week, or the days from another one. A streak is days in a row with a reply.
/// CountedFrom is the first full day, and before it some replies may be missing.</summary>
internal sealed record ActivityYear(IReadOnlyList<ActivityDay> Days, int ActiveDays, int Current, int Longest, DateOnly? CountedFrom)
{
    private const int Weeks = 53;

    public static ActivityYear Of(IEnumerable<TokenUse> uses, DateTimeOffset whole, DateOnly today, bool byPrice, DayOfWeek weekStart, TimeZoneInfo? zone = null, PriceTable? prices = null, DateOnly? from = null)
    {
        DateTime Here(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, zone ?? TimeZoneInfo.Local).DateTime;
        DateOnly WeekOf(DateOnly day) => day.AddDays(-((day.DayOfWeek - weekStart + 7) % 7));
        var begin = from ?? WeekOf(today).AddDays(-7 * (Weeks - 1));
        var sums = uses.GroupBy(u => DateOnly.FromDateTime(Here(u.At))).Where(g => g.Key >= begin && g.Key <= today).ToDictionary(g => g.Key, g => TokenSum.Of(g, prices));
        double Measure(TokenSum sum) => byPrice ? sum.Cost : sum.Total;
        var measures = sums.Values.Select(Measure).ToList();
        // Quarters of the days with use, so that one very busy day doesn't make all others look the same.
        int Level(TokenSum sum) => Measure(sum) is > 0 and var much ? (int)Math.Ceiling(4.0 * measures.Count(m => m <= much) / measures.Count) : 1;

        var none = TokenSum.Of([]);
        var days = new List<ActivityDay>();
        int running = 0, longest = 0, current = 0;
        for (var day = WeekOf(begin); day <= today; day = day.AddDays(1))
        {
            var used = sums.TryGetValue(day, out var sum);
            days.Add(new(day, sum ?? none, used ? Level(sum!) : day < begin ? -1 : 0) { Price = TokensModel.PriceOf(sum ?? none, prices?.Choices) });
            running = used ? running + 1 : 0;
            longest = Math.Max(longest, running);
            // Today has only begun, so a day without use yet doesn't end it.
            if (used || day < today) current = running;
        }
        return new(days, sums.Count, current, longest, FullFrom(whole, begin, zone));
    }

    /// The first full day, or null when nothing is missing since the first one.
    public static DateOnly? FullFrom(DateTimeOffset whole, DateOnly first, TimeZoneInfo? zone = null)
    {
        var from = TimeZoneInfo.ConvertTime(whole, zone ?? TimeZoneInfo.Local).DateTime;
        // A day that was counted only from some hour on isn't complete.
        return from > first.ToDateTime(default) ? DateOnly.FromDateTime(from.AddDays(1).AddTicks(-1)) : null;
    }

    private static string Count(int days, bool isLeast) => isLeast ? Phrase.Count(days, $"at least 1 day", $"at least {Numbers.Count(days):count} days", "inside a sentence") : Phrase.Count(days, $"1 day", $"{Numbers.Count(days):count} days");
    private static string Alone(int days, bool isLeast) => isLeast ? Phrase.Count(days, $"At least 1 day", $"At least {Numbers.Count(days):count} days") : Count(days, false);
    private bool IsLeast => CountedFrom is not null;
    /// One that began later is known in full.
    private bool IsLeastNow => IsLeast && Days.Reverse().SkipWhile(d => d.Sum.Replies == 0).Take(Current).LastOrDefault()?.Date <= CountedFrom;
    public string Used => Count(ActiveDays, IsLeast);
    public string Streak => Current == 0 ? "" : Count(Current, IsLeastNow);
    public string LongestStreak => Count(Longest, IsLeast);
    /// The same as figures of their own, outside a sentence.
    public string UsedAlone => Alone(ActiveDays, IsLeast);
    public string StreakAlone => Current == 0 ? "" : Alone(Current, IsLeastNow);
    public string LongestAlone => Alone(Longest, IsLeast);

    public string Summary => Current > 0 ? Phrase.Of($"Used on {Used}. Streak now: {Streak}. Longest streak: {LongestStreak}.") : Phrase.Of($"Used on {Used}. No streak now. Longest streak: {LongestStreak}.");

    public string Note => CountedFrom is { } day
        ? (day <= Days[^1].Date ? Phrase.Of($"Complete since {day.ToDateTime(default).ToString("d MMMM yyyy", Wording.Dates)}.") + " " : "") + Phrase.Of("Older chats may be missing, because Claude Code deletes them after a while.") : "";
}
