namespace OmniGraft.Core;

/// <summary>Where a limit is heading, from one reading: how much is used against how much of its window has passed.</summary>
public static class Forecast
{
    // Earlier than this, a single question makes any pace look alarming.
    private const double TooEarly = 0.05;

    /// When the limit runs out if use goes on as it has. Null when it lasts until the reset, or it is too early to say.
    public static DateTimeOffset? RunsOut(Limit limit, DateTimeOffset now)
    {
        if (Passed(limit, now) is not { } passed || passed < TooEarly) return null;
        var used = 100 - limit.Remaining;
        if (used <= 0 || limit.Remaining <= 0) return null;
        var end = now + limit.Window!.Value * passed * (limit.Remaining / used);
        return end < limit.Resets ? end : null;
    }

    /// Whether what is left will do until the reset if use goes on as it has. Not when it is too early to say, or nothing is used or left.
    public static bool Lasts(Limit limit, DateTimeOffset now) =>
        Passed(limit, now) >= TooEarly && limit.Remaining is > 0 and < 100 && RunsOut(limit, now) is null;

    /// Whether it is worth a warning that the limit runs out before its reset: not for the first questions in a window, and not when it nearly lasts.
    public static bool IsTooFast(Limit limit, DateTimeOffset now) =>
        limit.Remaining <= 80 && Passed(limit, now) >= 0.1 && limit.Resets - RunsOut(limit, now) >= limit.Window / 10;

    /// Whether at least half is left shortly before the reset: a day for a week, less for a shorter window. A 5-hour limit always resets soon, so that says nothing.
    public static bool IsMuchLeft(Limit limit, DateTimeOffset now) =>
        limit is { Extra: false, Remaining: >= 50, Window: { } window } && window >= TimeSpan.FromDays(1) && Started(limit, now) is not null
        && limit.Resets - now <= (window / 7 < TimeSpan.FromDays(1) ? window / 7 : TimeSpan.FromDays(1));

    /// The percentage that would be left if the limit were used evenly up to its reset.
    public static double? EvenPace(Limit limit, DateTimeOffset now) => (1 - Passed(limit, now)) * 100;

    /// When the window that is running now began, which is when the limit last reset. Null when that isn't known.
    public static DateTimeOffset? Started(Limit limit, DateTimeOffset now) =>
        limit is { Resets: { } resets, Window: { Ticks: > 0 } window } && resets > now && resets - now <= window ? resets - window : null;

    /// The part of the window that has gone by, from 0 to 1.
    private static double? Passed(Limit limit, DateTimeOffset now) => (now - Started(limit, now)) / limit.Window;
}
