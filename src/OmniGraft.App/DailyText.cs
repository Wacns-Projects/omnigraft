using System.Globalization;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Today's share of a limit in words. What isn't known is said, as a missing line would look like a share of nothing.</summary>
internal static class DailyText
{
    public static string Of(DailyShare its, Limit limit, Settings settings, DateTimeOffset now) => its.Kind switch
    {
        ShareKind.Share => $"{Share(its, now)}{Off(settings)}",
        ShareKind.All when Wording.Here(limit.Resets!.Value, now).Date == now.Date => Phrase.Of("All that is left, as the limit resets today."),
        ShareKind.All => $"{Phrase.Of("All that is left, as no other working day comes before the reset.")}{Off(settings)}",
        ShareKind.DayOff => $"{Phrase.Of($"A day off. Each whole working day until the reset can use {Percent(its.Later)}.")}{Off(settings)}",
        ShareKind.NoWorkingDay => $"{Phrase.Of("A day off, and no working day comes before the reset.")}{Off(settings)}",
        ShareKind.UsedUp => Phrase.Of("Nothing is left until the reset."),
        ShareKind.NoReset => limit.Remaining >= 100 ? Phrase.Of("Not known yet, as the limit starts when it is used.") : Phrase.Of("Not known, as the service doesn’t say when the limit resets."),
        ShareKind.Unread => Phrase.Of("Not known yet, as nothing was read today."),
        _ => Phrase.Of("Not known, as the figures are old."),
    };

    private static string Share(DailyShare its, DateTimeOffset now)
    {
        var first = its.Left > 0 ? Phrase.Of($"{Percent(its.Left)} of the limit can still be used today, so that it lasts until the reset.")
            : Phrase.Of($"Today’s share is used. Each whole working day after today can use {Percent(its.Later)}.");
        return $"{first} {Used(its, now)}";
    }

    private static string Used(DailyShare its, DateTimeOffset now)
    {
        var (share, used) = (Percent(its.Today), its.Used < 1 ? "<1%" : Wording.Figure(Math.Round(100 - its.Used, 6), true));
        if (its.Since is not { } since) return its.Used > 0 ? Phrase.Of($"The share is {share}, and {used} was used today.") : Phrase.Of($"The share is {share}, and nothing was used today.");
        var time = ClockTime.Text(Wording.Here(since, now));
        return its.Used > 0 ? Phrase.Of($"The share is {share}, and {used} was used since {time}. What was used before that isn’t known.") : Phrase.Of($"What was used today before {time} isn’t known.");
    }

    private static string Off(Settings settings) => settings.DaysOff.Count == 0 ? "" : " " + Phrase.Of($"Days off: {Names(settings.DaysOff)}.");

    /// In the order of the week here.
    public static string Names(IEnumerable<DayOfWeek> days) => string.Join(Phrase.Comma, days.OrderBy(d => ((int)d - (int)Dates.FirstDayOfWeek + 7) % 7).Select(Dates.GetDayName));
    private static DateTimeFormatInfo Dates => CultureInfo.CurrentCulture.DateTimeFormat;

    private static string Percent(double amount) => Wording.Figure(amount, false);
}
