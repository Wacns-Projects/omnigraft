using System.Globalization;

namespace OmniGraft.Core;

/// <summary>Short words about limits for a terminal, in plain letters that every one of them can show.</summary>
public static class LimitText
{
    /// Rounded down, so a limit never looks better than it is.
    public static string Left(Limit limit) => $"{Math.Floor(limit.Remaining):0}%";

    /// The time alone for today, and the day with it for another one.
    public static string When(DateTimeOffset at, DateTimeOffset now)
    {
        var (day, today) = (at.ToLocalTime(), now.ToLocalTime().Date);
        return day.ToString(day.Date == today ? "HH:mm" : (day.Date - today).Duration() < TimeSpan.FromDays(7) ? "ddd HH:mm" : "d MMM HH:mm", CultureInfo.InvariantCulture);
    }

    /// For figures that an app wrote down itself. Null for those of just now.
    public static string? AsOf(UsageReport report, DateTimeOffset now) => report.AsOf is { } noted
        ? $"these figures are from {When(noted, now)}, when they were last written down on this PC. They get newer when the app is used." : null;

    /// Where the limit was heading when it was read. Null when it was too early to say, or that time has passed.
    public static string? Pace(Limit limit, DateTimeOffset read, DateTimeOffset now) => limit.Remaining <= 0 ? "used up"
        : Forecast.RunsOut(limit, read) is { } end ? end > now ? $"out by {When(end, now)}" : null : Forecast.Lasts(limit, read) ? "lasts" : null;
}
