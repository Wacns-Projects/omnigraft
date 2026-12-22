using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Decides when to warn that a limit is nearly used up: once per
/// account, limit and reset window.</summary>
internal static class LowUsage
{
    // Services report the same reset a few seconds apart on each read.
    private static readonly TimeSpan SameWindow = TimeSpan.FromHours(1);

    public static bool Due(Settings settings, string account, Limit limit, DateTimeOffset now)
    {
        var key = account + "|" + limit.Name;
        var known = settings.Alerted.TryGetValue(key, out var alerted);
        if (settings.AlertBelow == 0) return false;
        if (limit.Remaining >= settings.AlertBelow)
        {
            // Without a reset time, a recovery is the only sign of a new window.
            if (known && alerted is null) settings.Alerted.Remove(key);
            return false;
        }
        var same = known && (alerted, limit.Resets) switch
        {
            ({ } before, { } current) => (current - before).Duration() < SameWindow,
            ({ } before, null) => before > now,
            _ => true,
        };
        if (same) return false;
        settings.Alerted[key] = limit.Resets;
        foreach (var old in settings.Alerted.Where(a => a.Value < now - TimeSpan.FromDays(1)).Select(a => a.Key).ToList())
            settings.Alerted.Remove(old);
        return true;
    }
}
