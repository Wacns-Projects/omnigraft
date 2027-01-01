namespace OmniGraft.Core;

/// <summary>The hours that a person wants to work with the assistants at most, in a day and in a week. Null for none.</summary>
public sealed record OwnHours(double? Day, double? Week)
{
    public static bool FitsDay(double hours) => hours is > 0 and <= 24;
    public static bool FitsWeek(double hours) => hours is > 0 and <= 168;
    internal bool IsUsable => (Day is null || FitsDay(Day.Value)) && (Week is null || FitsWeek(Week.Value));
}

/// <summary>How long the assistants were used, from the times of their replies. Nothing else on the PC is looked at.</summary>
public static class HoursUsed
{
    /// Replies further apart than this have a pause between them.
    public static readonly TimeSpan Pause = TimeSpan.FromMinutes(15);

    /// From the first reply of each stretch to its last. Accounts used at the same time count once. Times are in any order.
    public static TimeSpan Of(IEnumerable<DateTimeOffset> replies, DateTimeOffset from, DateTimeOffset to)
    {
        var (sum, before) = (TimeSpan.Zero, (DateTimeOffset?)null);
        foreach (var at in replies.Where(r => r >= from && r < to).Order())
        {
            if (before is { } last && at - last <= Pause) sum += at - last;
            before = at;
        }
        return sum;
    }

    /// Today, and the week so far that begins on the given day, in the PC's own time.
    public static (TimeSpan Day, TimeSpan Week) Of(IEnumerable<DateTimeOffset> replies, DateTime time, DayOfWeek first)
    {
        DateTimeOffset At(DateTime day) => new(DateTime.SpecifyKind(day, DateTimeKind.Local));
        var (today, week) = (time.Date, FirstOfWeek(time, first));
        var all = replies.Where(r => r >= At(week)).ToList();
        return (Of(all, At(today), At(today.AddDays(1))), Of(all, At(week), At(week.AddDays(7))));
    }

    public static DateTime FirstOfWeek(DateTime time, DayOfWeek first) => time.Date.AddDays(-(((int)time.DayOfWeek - (int)first + 7) % 7));
}
