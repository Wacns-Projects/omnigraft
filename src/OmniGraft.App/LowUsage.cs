using OmniGraft.Core;

namespace OmniGraft.App;

internal enum UsageAlert { Low, UsedUp, Back }

/// <summary>Decides when to speak up about a limit: once per account, limit and reset window
/// for each of low, used up and back again.</summary>
internal static class LowUsage
{
    // Services report the same reset a few seconds apart on each read.
    private static readonly TimeSpan SameWindow = TimeSpan.FromHours(1);
    /// Less than this could be a rounding difference between two readings.
    private const double TrulyBack = 5;

    private const string UsedUpMark = "|used up";

    public static UsageAlert? Check(Settings settings, string account, Limit limit, DateTimeOffset now)
    {
        if (settings.AlertBelow == 0) return null;
        var usedUp = account + "|" + limit.Name + UsedUpMark;
        var low = Due(settings, account, limit, now) ? UsageAlert.Low : (UsageAlert?)null;
        if (limit.Remaining <= 0)
        {
            if (Told(settings, usedUp, limit, now)) return null;
            settings.Alerted[usedUp] = limit.Resets;
            return settings.AlertWhenUsedUp ? UsageAlert.UsedUp : low;
        }
        if (limit.Remaining < TrulyBack || !settings.Alerted.Remove(usedUp)) return low;
        return settings.AlertWhenBack ? UsageAlert.Back : low;
    }

    public static bool Due(Settings settings, string account, Limit limit, DateTimeOffset now)
    {
        var key = account + "|" + limit.Name;
        if (settings.AlertBelow == 0) return false;
        if (limit.Remaining >= settings.AlertBelow)
        {
            // Without a reset time, a recovery is the only sign of a new window.
            if (settings.Alerted.TryGetValue(key, out var alerted) && alerted is null) settings.Alerted.Remove(key);
            return false;
        }
        if (Told(settings, key, limit, now)) return false;
        settings.Alerted[key] = limit.Resets;
        // A used-up limit is kept longer: that it is back may only be seen once the PC is on again.
        foreach (var old in settings.Alerted.Where(a => a.Value < now - TimeSpan.FromDays(a.Key.EndsWith(UsedUpMark) ? 30 : 1)).Select(a => a.Key).ToList())
            settings.Alerted.Remove(old);
        return true;
    }

    private static bool Told(Settings settings, string key, Limit limit, DateTimeOffset now) =>
        settings.Alerted.TryGetValue(key, out var alerted) && (alerted, limit.Resets) switch
        {
            ({ } before, { } current) => (current - before).Duration() < SameWindow,
            ({ } before, null) => before > now,
            _ => true,
        };
}
