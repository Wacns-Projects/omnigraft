using OmniGraft.Core;

namespace OmniGraft.App;

internal enum UsageAlert { Low, UsedUp, Back, TooFast, MuchLeft }

/// <summary>Decides when to speak up about a limit: once per account, limit and reset window
/// for each of low, used up, back again, used too fast and much left. Back again waits until nothing stops the account any more.</summary>
internal static class LowUsage
{
    // Services report the same reset a few seconds apart on each read.
    private static readonly TimeSpan SameWindow = TimeSpan.FromHours(1);
    /// Less than this could be a rounding difference between two readings.
    private const double TrulyBack = 5;

    private const string UsedUpMark = "|used up", TooFastMark = "|too fast", MuchLeftMark = "|much left", SavedResetMark = "|saved reset", SignInMark = "|sign-in", EarlyMark = "|early", LessMark = "|worth less", MoreMark = "|worth more", LevelMark = "|below ";
    private static readonly int[] Percentages = Levels.Choices.SelectMany(Levels.Of).Distinct().ToArray();

    public static UsageAlert? Check(Settings settings, string account, Limit limit, DateTimeOffset now, IReadOnlyList<int>? levels = null, bool isStopped = false)
    {
        levels ??= General(settings);
        if (levels.Count == 0) return null;
        var usedUp = account + "|" + limit.Name + UsedUpMark;
        var low = Due(settings, account, limit, now, levels) ? UsageAlert.Low : (UsageAlert?)null;
        if (limit.Remaining <= 0)
        {
            if (Told(settings, usedUp, limit, now)) return null;
            settings.Alerted[usedUp] = limit.Resets;
            return settings.AlertWhenUsedUp ? UsageAlert.UsedUp : low;
        }
        // While another limit still stops the account, the mark waits, and all of them are told together.
        if (!isStopped && limit.Remaining >= TrulyBack && settings.Alerted.Remove(usedUp) && settings.AlertWhenBack) return UsageAlert.Back;
        return low ?? Pace(settings, account + "|" + limit.Name, limit, now, levels);
    }

    /// Whether nothing of the limit can be used yet. That it was used up in an earlier window says nothing: the mark of one that is hidden or never told stays.
    public static bool StillStops(Settings settings, string account, Limit limit, DateTimeOffset now) =>
        limit.Remaining <= 0 || limit.Remaining < TrulyBack && Told(settings, account + "|" + limit.Name + UsedUpMark, limit, now);

    private static UsageAlert? Pace(Settings settings, string key, Limit limit, DateTimeOffset now, IReadOnlyList<int> levels)
    {
        // Below the last level, that it runs out is no news.
        if (settings.AlertWhenTooFast && Forecast.IsTooFast(limit, now) && limit.Remaining >= levels[^1] && Tell(settings, key + TooFastMark, limit, now)) return UsageAlert.TooFast;
        return settings.AlertWhenMuchLeft && Forecast.IsMuchLeft(limit, now) && Tell(settings, key + MuchLeftMark, limit, now) ? UsageAlert.MuchLeft : null;
    }

    private static readonly TimeSpan BeforeExpiry = TimeSpan.FromDays(2);

    /// Whether to say that a saved reset expires soon: once for each date.
    public static bool Expires(Settings settings, string account, SavedResets? saved, DateTimeOffset now) =>
        settings.AlertBeforeExpiry && saved is { Count: > 0, FirstExpires: { } end } && end > now && end - now <= BeforeExpiry
        && Tell(settings, account + SavedResetMark, new("", 0, end), now);

    internal static readonly TimeSpan BeforeSignInEnds = TimeSpan.FromDays(3);

    /// Whether to say that a sign-in ends soon: once for each date.
    public static bool SignInEnds(Settings settings, string account, DateTimeOffset end, DateTimeOffset now) =>
        settings.AlertBeforeSignInEnds && end > now && end - now <= BeforeSignInEnds && Tell(settings, account + SignInMark, new("", 0, end), now);

    /// Whether to say that a limit reset early: once for each window, however many entries saw it.
    public static bool ResetEarly(Settings settings, string account, string limit, EarlyReset early, DateTimeOffset now) =>
        settings.AlertWhenResetEarly && Tell(settings, $"{account}|{limit}{EarlyMark}", new("", 0, early.Due), now);

    /// Older windows than the history has can't bring the same change up again.
    private static readonly TimeSpan ChangeIsKnown = TimeSpan.FromDays(LimitHistory.KeptDays + 10);

    /// Whether to say that one percent seems to buy less or more. The day it began can move a little with each new window, and is the same change then.
    public static bool WorthChanged(Settings settings, string account, string limit, WorthChange change)
    {
        var (begin, end, until) = ($"{account}|{limit}|", change.Times < 1 ? LessMark : MoreMark, change.Since + ChangeIsKnown);
        if (!settings.AlertWhenWorthChanges || settings.Alerted.Any(a => a.Key.StartsWith(begin, StringComparison.Ordinal) && a.Key.EndsWith(end, StringComparison.Ordinal) && (a.Value - until)?.Duration() < TimeSpan.FromDays(14))) return false;
        settings.Alerted[$"{begin}{change.Since.UtcDateTime:yyyy-MM-dd}{end}"] = until;
        return true;
    }

    /// Marks it, unless that was told before.
    private static bool Tell(Settings settings, string key, Limit limit, DateTimeOffset now)
    {
        if (Told(settings, key, limit, now)) return false;
        settings.Alerted[key] = limit.Resets;
        return true;
    }

    private static int[] General(Settings settings) => settings.AlertBelow == 0 ? [] : [settings.AlertBelow];

    /// Levels are percentages, the highest first. Falling past several at once is told once.
    /// Marks every percentage above what is left, also those that aren't levels now: once told that 4% is left, nobody needs to hear that it is below 20%.
    public static bool Due(Settings settings, string account, Limit limit, DateTimeOffset now, IReadOnlyList<int>? levels = null)
    {
        levels ??= General(settings);
        string Key(int level) => account + "|" + limit.Name + LevelMark + level;
        var all = Percentages.Union(levels).ToList();
        // Without a reset time, a recovery is the only sign of a new window.
        foreach (var key in all.Where(l => limit.Remaining >= l).Select(Key))
            if (settings.Alerted.TryGetValue(key, out var alerted) && alerted is null) settings.Alerted.Remove(key);
        if (!levels.Any(l => limit.Remaining < l && !Told(settings, Key(l), limit, now))) return false;
        foreach (var level in all.Where(l => limit.Remaining < l)) Tell(settings, Key(level), limit, now);
        Clean(settings, now);
        return true;
    }

    /// Before there were several levels, a mark didn't say which one it was for. It was the one in Settings.
    public static void MoveMarks(Settings settings)
    {
        string[] others = [UsedUpMark, TooFastMark, MuchLeftMark, SavedResetMark, SignInMark, EarlyMark, LessMark, MoreMark];
        foreach (var (key, resets) in settings.Alerted.Where(a => !others.Any(a.Key.EndsWith) && !a.Key[Math.Max(a.Key.LastIndexOf('|'), 0)..].StartsWith(LevelMark, StringComparison.Ordinal)).ToList())
        {
            settings.Alerted.Remove(key);
            foreach (var level in Percentages.Where(p => settings.AlertBelow > 0 && p >= settings.AlertBelow)) settings.Alerted.TryAdd(key + LevelMark + level, resets);
        }
    }

    /// Forgets what is over, and says whether there was any. A used-up limit is kept longer: that it is back may only be seen once the PC is on again.
    public static bool Clean(Settings settings, DateTimeOffset now)
    {
        var old = settings.Alerted.Where(a => a.Value < now - TimeSpan.FromDays(a.Key.EndsWith(UsedUpMark) ? 30 : 1)).Select(a => a.Key).ToList();
        foreach (var key in old) settings.Alerted.Remove(key);
        return old.Count > 0;
    }

    private static bool Told(Settings settings, string key, Limit limit, DateTimeOffset now) =>
        settings.Alerted.TryGetValue(key, out var alerted) && (alerted, limit.Resets) switch
        {
            ({ } before, { } current) => (current - before).Duration() < SameWindow,
            ({ } before, null) => before > now,
            _ => true,
        };
}
