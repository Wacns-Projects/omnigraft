using OmniGraft.Core;

namespace OmniGraft.App;

internal partial class DemoBackend
{
    /// One percent of ChatGPT's limits buys less since three weeks, and all of its models have a price.
    public bool HasCut { get; init; }

    /// For ChatGPT, the made-up past follows the made-up tokens, so that the closer look at a limit has something to find. It ends with the reading given.
    private IEnumerable<LimitReading> Following(LimitReading now)
    {
        var uses = CountTokens(Account.Default(Provider.ChatGpt), new Progress<double>(), default).Uses.Where(u => u.At > now.At.AddDays(-60)).ToList();
        var (window, step) = (now.Name == "5-hour" ? TimeSpan.FromHours(5) : TimeSpan.FromDays(7), TimeSpan.FromMinutes(30));
        var windows = new List<(DateTimeOffset Start, List<TokenUse> Uses)>();
        for (var start = now.Resets!.Value - window; start > now.At.AddDays(-60); start -= window) windows.Add((start, uses.Where(u => u.At > start && u.At <= start + window && u.At <= now.At).ToList()));
        if (windows.Count == 0) yield break;
        // The fullest window but one is used up, and all are measured alike but the last, which has to end where the limit is now.
        long Measure(TokenUse use) => HasCut ? (long)(Prices.Cost(use)!.Value * 1e6 * (use.At > now.At.AddDays(-21) ? 1.7 : 1)) : use.Total;
        var most = windows.Select(w => w.Uses.Sum(Measure)).OrderDescending().ElementAt(Math.Min(1, windows.Count - 1));
        foreach (var (start, its) in windows)
        {
            var isNow = start + window > now.At;
            var (used, all, at) = (0L, Math.Max(1, isNow ? its.Sum(Measure) : most), start);
            var next = 0;
            for (; at < (isNow ? now.At : start + window); at += step)
            {
                while (next < its.Count && its[next].At <= at) used += Measure(its[next++]);
                yield return now with { At = at, Resets = start + window, Left = Math.Max(isNow ? now.Left : 0, Math.Floor(100 - (isNow ? 100 - now.Left : 100.0) * used / all)) };
            }
        }
    }
}
