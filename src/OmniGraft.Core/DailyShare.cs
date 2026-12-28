using System.Text.Json.Nodes;

namespace OmniGraft.Core;

/// <summary>What can be said about today's share of a limit.</summary>
public enum ShareKind
{
    /// The working days until the reset share what was left when today began.
    Share,
    /// No other working day comes before the reset, so all that is left is for today.
    All,
    /// Nothing is meant for today. Later has what each working day after it can use.
    DayOff,
    /// Today is a day off, and no working day comes before the reset.
    NoWorkingDay,
    UsedUp,
    /// The service doesn't say when the limit resets.
    NoReset,
    /// The figures are too old to say anything about today.
    Old,
    /// Nothing was read today yet, so nobody knows what was used of it.
    Unread,
}

/// <summary>How much of a weekly or monthly limit can be used today so that it lasts until the reset. All amounts are percent of the whole limit.
/// The part of a day before the reset counts as that part of a day, and a day begins at midnight here, also when the clock changes.</summary>
/// <param name="Today">For all of today, with what is used already.</param>
/// <param name="Left">What is still left of that.</param>
/// <param name="Later">For each whole working day after today, if no more than that is used today.</param>
/// <param name="Since">The first reading that counts, when what was used today before it isn't known. Null when all of today is known.</param>
public sealed record DailyShare(ShareKind Kind, double Today = 0, double Used = 0, double Left = 0, double Later = 0, DateTimeOffset? Since = null)
{
    /// An older reading says nothing about today, also while nothing newer was asked for, as with a refresh only by hand. The longest time between two refreshes is an hour.
    private static readonly TimeSpan StillTells = TimeSpan.FromMinutes(65);
    /// How old figures can be in any case before they count as old.
    private static readonly TimeSpan GetsOld = TimeSpan.FromMinutes(15);

    /// Null for a limit that isn't longer than a day, or doesn't say how long it is.
    /// <param name="past">Saved readings of the same person, of this and other limits, in order.</param>
    /// <param name="isCurrent">Whether the reading still counts as one of now.</param>
    public static DailyShare? Of(Limit limit, IEnumerable<LimitReading> past, DateTimeOffset read, bool isCurrent, IReadOnlyCollection<DayOfWeek> daysOff, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        if (limit.Window is not { } window || window <= TimeSpan.FromDays(1)) return null;
        zone ??= TimeZoneInfo.Local;
        if (limit.Resets <= now) return new(ShareKind.Old);
        if (limit.Remaining <= 0) return new(ShareKind.UsedUp);
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        var midnight = StartOf(today, zone);
        if (!isCurrent || now - read > StillTells) return new(ShareKind.Old);
        if (limit.Resets is not { } resets) return new(ShareKind.NoReset);

        var start = StartOfToday(limit, past, read, midnight);
        double Part(DateTime day)
        {
            if (daysOff.Contains(day.DayOfWeek)) return 0;
            var (begin, end) = (StartOf(day, zone), StartOf(day.AddDays(1), zone));
            var (first, last) = (day == today && start.From > begin ? start.From : begin, resets < end ? resets : end);
            return last > first ? (last - first) / (end - begin) : 0;
        }
        var (forToday, later) = (Part(today), 0.0);
        for (var day = today.AddDays(1); StartOf(day, zone) < resets; day = day.AddDays(1)) later += Part(day);

        if (later <= 0) return new(forToday > 0 ? ShareKind.All : ShareKind.NoWorkingDay, Left: limit.Remaining);
        // Less than a day is no reason to give it more than there is.
        double Each(double left) => left / Math.Max(later, 1);
        if (forToday <= 0) return new(ShareKind.DayOff, Later: Each(limit.Remaining));
        // The rest is about what was used today.
        if (start.Left is not { } atFirst) return new(ShareKind.Unread);
        var share = atFirst * forToday / (forToday + later);
        var used = Math.Max(atFirst - limit.Remaining, 0);
        var stillLeft = Math.Clamp(share - used, 0, limit.Remaining);
        return new(ShareKind.Share, share, used, stillLeft, Each(limit.Remaining - stillLeft), start.Since);
    }

    /// <summary>How today began for one limit. There are three answers: all of today is known (Since is null), it is known since a reading (Since), or nothing is (Left is null).</summary>
    /// <param name="From">Midnight, or when the limit began today.</param>
    private readonly record struct Start(DateTimeOffset From, double? Left, DateTimeOffset? Since);

    private static Start StartOfToday(Limit limit, IEnumerable<LimitReading> past, DateTimeOffset read, DateTimeOffset midnight)
    {
        if (read < midnight) return new(midnight, null, null);
        // A limit is full when it begins. A beginning after the reading, as with a clock that is slow, tells nothing.
        if (Forecast.Started(limit, read) is { } began && began >= midnight) return new(began, 100, null);
        var all = past.Where(r => r.Name == limit.Name && r.At < read).Append(new(read, limit.Name, limit.Remaining, limit.Resets)).ToList();
        var spans = LimitHistory.Spans(all);
        // So it is after a reset at the time the service gave. If more is left at any other time, it can be a part, as with a larger plan, so only the reading after it counts.
        if (spans.Count > 1 && spans[^2].Reset is { } reset && reset >= midnight && reset < spans[^1].From) return new(reset, 100, null);
        var its = all.Where(r => r.At >= spans[^1].From).ToList();
        // There is one, at least the last.
        var first = its.First(r => r.At >= midnight);
        // What went between the last reading of yesterday and the first of today could be of either day.
        var isWhole = its.LastOrDefault(r => r.At < midnight) is { } before && Math.Floor(before.Left) == Math.Floor(first.Left);
        return new(midnight, first.Left, isWhole ? null : first.At);
    }

    /// The first moment of a day. In some countries the clock changes at midnight, so that a day begins at one, or has midnight twice.
    private static DateTimeOffset StartOf(DateTime day, TimeZoneInfo zone)
    {
        while (zone.IsInvalidTime(day)) day = day.AddMinutes(15);
        return new(day, zone.IsAmbiguousTime(day) ? zone.GetAmbiguousTimeOffsets(day).Max() : zone.GetUtcOffset(day));
    }

    /// Whether figures of this age count as old: not before a newer reading was due. RefreshEvery is in minutes, as in the settings, and 0 or less when no clock refreshes them.
    public static bool IsOld(TimeSpan age, int refreshEvery) => age >= GetsOld && age >= TimeSpan.FromMinutes(refreshEvery + 2);

    /// For the command: whether figures that an app wrote down itself are new enough. An answer of a service always is.
    public static bool IsCurrent(UsageReport usage, int refreshEvery, DateTimeOffset now) => usage.AsOf is not { } noted || !IsOld(now - noted, refreshEvery);

    /// How often usage is refreshed, for the command, which goes by the same choices as the app.
    public static int RefreshEveryIn(JsonObject settings) => settings["RefreshEvery"] is JsonValue value && value.TryGetValue(out int every) && every is 5 or 15 or 30 or 60 or 0 or -1 ? every : 10;

    /// For the command: the saved readings of whoever this answer is about, read with the same sign-in. The app compares them in the same way (MainModel.HistoryAsync).
    public static IReadOnlyList<LimitReading> PastOf(LimitHistory history, Account account, UsageReport usage, SignIn signIn)
    {
        var who = Figures.Mark(account, SignIn.AllowanceOf(usage.Allowance, signIn.Email)) ?? (usage.Source is null ? Figures.WhoIs(account, signIn) : usage.Who);
        var person = Figures.Mark(account, usage.ReadAs?.Who);
        return [.. history.Load(account).Where(r => r.Source == usage.Source && r.Who == who && (r.Person is null || person is null || r.Person == person))];
    }

    /// The days off in the settings file, for the command. None at first, so that every day counts.
    public static IReadOnlyList<DayOfWeek> DaysOffIn(JsonObject settings) => settings["DaysOff"] is JsonArray days
        ? Checked(days.OfType<JsonValue>().Select(d => d.TryGetValue(out int day) ? (DayOfWeek)day : (DayOfWeek)(-1))) : [];

    /// Without what is no day. If no day were left to work on, none would be off.
    private static List<DayOfWeek> Checked(IEnumerable<DayOfWeek>? daysOff) => daysOff?.Where(Enum.IsDefined).Distinct().Order().ToList() is { Count: < 7 } days ? days : [];
}
