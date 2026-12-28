namespace OmniGraft.Core;

/// <summary>One earlier window of a limit. Used is in percent. IsAtLeast says that nothing was read shortly before the reset, so more may have been used.</summary>
public sealed record PastWindow(DateTimeOffset From, DateTimeOffset Reset, double Used, bool IsAtLeast)
{
    public bool IsUsedUp => Used >= 100;
}

/// <summary>How full the earlier windows of a limit were, the oldest first. Early is how many ended before their time and are left out, as they had less time to fill.</summary>
public sealed record PastWindows(IReadOnlyList<PastWindow> Windows, int Early)
{
    public int UsedUp => Windows.Count(w => w.IsUsedUp);
    public double Fullest => Windows.Max(w => w.Used);
    /// So much or more was used in at least half of them. That also holds when some are only known as at least so much.
    public double Half => Windows.OrderByDescending(w => w.Used).ElementAt((Windows.Count - 1) / 2).Used;

    /// Readings are those of one limit, the oldest first. The window that is running now isn't in it.
    public static PastWindows Of(IReadOnlyList<LimitReading> readings, TimeSpan? window)
    {
        // A limit that doesn't change is saved once an hour. In a short window, more can happen between two looks.
        var near = window <= TimeSpan.FromDays(1) ? TimeSpan.FromMinutes(75) : TimeSpan.FromHours(3);
        var (windows, early) = (new List<PastWindow>(), 0);
        foreach (var span in LimitHistory.Spans(readings))
        {
            if (span.Reset is not { } reset) continue;
            var last = readings.Last(r => r.At <= span.To);
            if (last.Resets - reset > TimeSpan.FromHours(1)) { early++; continue; }
            var used = 100 - span.Least;
            windows.Add(new(span.From, reset, used, used < 100 && reset - span.To > near));
        }
        return new(windows, early);
    }
}
