namespace OmniGraft.Core;

/// <summary>Why it isn't said what one percent of a limit is worth.</summary>
public enum NoWorth
{
    None,
    /// Too few windows with enough use were read from near their start on.
    TooFew,
    /// It often fell while nothing was counted here.
    Elsewhere,
    /// The windows differ too much from each other.
    TooMixed,
    /// The limit is for some models only, and which replies count isn't certain.
    SomeModels,
    /// The app doesn't save the counts of everything.
    Unrecorded,
    /// No history of limits is kept.
    NoHistory,
    /// It can't be told of whom enough of the readings or tokens are.
    Unsure,
    /// Another limit of the account was often used up, so that something else paid.
    PaidOtherwise,
    /// The plan changed, and there are too few windows since then.
    NewPlan,
    /// The history of limits couldn't be read.
    Unread,
    /// Counting is off.
    CountingOff,
    /// The records of an account that uses this limit weren't counted or couldn't be read.
    NotCounted,
    /// They are being counted now.
    Counting,
}

/// <summary>What one percent of a limit was worth: the middle of the windows it was measured in, and between which values most of them lie. Tokens and dollars are of one percent.
/// The cost is null when a model has no known price.</summary>
public sealed record Worth(double Tokens, double LeastTokens, double MostTokens, double? Cost, double? LeastCost, double? MostCost, int Windows, DateTimeOffset From);

/// <summary>One percent buys Times as much since then as before, compared by list price. Since is the first window of the new kind.
/// Was and Now are the dollars of one percent in the middle of the windows Before and After it that were compared, the first of which began at From.</summary>
public sealed record WorthChange(DateTimeOffset Since, double Times, double Was, double Now, int Before, int After, DateTimeOffset From)
{
    /// Whether every reading names the plan, and all of them the same.
    public bool IsOnePlan { get; init; }
    /// Whether that is certain. Otherwise it can have been another plan, as the sign-in of Claude can name an old one.
    public bool IsSamePlan { get; init; }
    /// Whether nothing on this PC can have used the limit since From without being counted. Use elsewhere never shows.
    public bool IsAlone { get; init; }
}

/// <summary>Estimates what one percent of a limit is worth, from past readings and the tokens counted on this PC. Better silent than wrong: a service doesn't say how it weighs models
/// and cached text or what was used elsewhere, so everything that can't be measured cleanly is left out.</summary>
public sealed record LimitWorth(Worth? Worth, NoWorth Why, int Windows, int Elsewhere, WorthChange? Change)
{
    /// Fewer say nothing about how much they differ.
    public const int Needed = 5;
    /// In percent. Readings are whole percents, so the rounding stays below a tenth.
    public const double LeastUsed = 10;
    /// Older windows only matter for a change.
    private const int MostWindows = 30;
    /// Nothing was read for so long that anything can have happened.
    internal static readonly TimeSpan Gap = TimeSpan.FromHours(3);
    /// A service can take a moment to count a reply.
    private static readonly TimeSpan Late = TimeSpan.FromMinutes(10);

    private sealed record Sample(DateTimeOffset From, double Tokens, double? Cost, Dictionary<(string, bool, int), double> Mix);

    public static LimitWorth None(NoWorth why) => new(null, why, 0, 0, null);

    /// <param name="readings">Those of one limit and one person, the oldest first.</param>
    /// <param name="uses">What every entry that shares the limit used, without what is surely of somebody else.</param>
    /// <param name="whole">Before this, some of it may be missing.</param>
    /// <param name="until">After this, some of it may not be counted yet.</param>
    /// <param name="inTheWay">Why the time between two readings can't be measured, or None. See LimitCase.</param>
    public static LimitWorth Of(IReadOnlyList<LimitReading> readings, IEnumerable<TokenUse> uses, PriceTable prices, DateTimeOffset whole, DateTimeOffset until, Func<LimitReading, LimitReading, NoWorth>? inTheWay = null)
    {
        var used = uses.OrderBy(u => u.At).ToList();
        var times = used.Select(u => u.At).ToList();
        // The first one after a time.
        int After(DateTimeOffset at) { var i = times.BinarySearch(at); if (i < 0) return ~i; while (i < times.Count && times[i] == at) i++; return i; }
        var known = readings.Where(r => r.At <= until).ToList();
        var (samples, elsewhere, lost) = (new List<Sample>(), new List<DateTimeOffset>(), new List<NoWorth>());
        foreach (var span in LimitHistory.Spans(known))
        {
            var its = known.Where(r => r.At >= span.From && r.At <= span.To).ToList();
            if (whole > span.From) continue;
            var (fell, quiet, isElsewhere, parts, without, unsureTo) = (0.0, 0.0, false, new List<TokenUse>(), new Dictionary<NoWorth, double>(), DateTimeOffset.MinValue);
            for (var i = 1; i < its.Count; i++)
            {
                var (a, b) = (its[i - 1], its[i]);
                var down = a.Left - b.Left;
                var (first, end) = (After(a.At), After(b.At));
                var why = inTheWay?.Invoke(a, b) ?? NoWorth.None;
                // What was used then can be of this limit, so it needn't have been elsewhere.
                if (why == NoWorth.Unsure) unsureTo = b.At;
                quiet = end > After(a.At - Late) || unsureTo > a.At - Late ? 0 : quiet + down;
                // One percent can be rounding, two can't.
                isElsewhere |= quiet >= 2;
                // Once nothing is left, what is used on is paid for in another way.
                if (b.At - a.At > Gap || a.Left <= 0 || b.Left <= 0) continue;
                if (why != NoWorth.None) { without[why] = without.GetValueOrDefault(why) + down; continue; }
                fell += down;
                parts.AddRange(used.GetRange(first, end - first));
            }
            if (isElsewhere) { elsewhere.Add(span.From); continue; }
            // It would have been enough.
            if (fell < LeastUsed && fell + without.Values.Sum() >= LeastUsed) lost.Add(without.MaxBy(w => w.Value).Key);
            if (fell < LeastUsed || parts.Count == 0 || parts.Any(p => p.IsLow)) continue;
            var sum = TokenSum.Of(parts, prices);
            samples.Add(new(span.From, sum.Total / fell, sum.Unpriced == 0 ? sum.Cost / fell : null, sum.Unpriced == 0 ? MixOf(parts, prices) : []));
        }
        if (elsewhere.Count > 0 && elsewhere.Count * 2 >= samples.Count) return new(null, NoWorth.Elsewhere, samples.Count, elsewhere.Count, null);
        var change = ChangeIn(samples, elsewhere);
        var now = samples.Where(s => change is null || s.From >= change.Since).TakeLast(MostWindows).ToList();
        if (now.Count < Needed)
            return new(null, now.Count + lost.Count < Needed ? NoWorth.TooFew : lost.Count(l => l == NoWorth.PaidOtherwise) * 2 > lost.Count ? NoWorth.PaidOtherwise : NoWorth.Unsure, now.Count, elsewhere.Count, null);
        var tokens = now.Select(s => s.Tokens).Order().ToList();
        if (Spread(tokens) > 4) return new(null, NoWorth.TooMixed, now.Count, elsewhere.Count, null);
        var cost = now.All(s => s.Cost > 0) ? now.Select(s => s.Cost!.Value).Order().ToList() : null;
        return new(new(At(tokens, 0.5), At(tokens, 0.1), At(tokens, 0.9), cost is null ? null : At(cost, 0.5), cost is null ? null : At(cost, 0.1), cost is null ? null : At(cost, 0.9), now.Count, now[0].From),
            NoWorth.None, now.Count, elsewhere.Count, change);
    }

    /// The point from which on every window lies on one side of all those before it. Only when chance hardly does that, both sides are alike in models and kinds of tokens,
    /// each is even in itself, and use elsewhere didn't begin or end with it. Compared by list price, so that a cheaper model isn't taken for more room.
    private static WorthChange? ChangeIn(List<Sample> samples, List<DateTimeOffset> elsewhere)
    {
        if (samples.Any(s => s.Cost is not > 0)) return null;
        WorthChange? found = null;
        var points = samples.Count - 2 * Needed + 1;
        for (var at = Needed; at <= samples.Count - Needed; at++)
        {
            var (before, after) = (samples.Take(at).TakeLast(12).ToList(), samples.Skip(at).ToList());
            var (was, now) = (before.Select(s => s.Cost!.Value).Order().ToList(), after.Select(s => s.Cost!.Value).Order().ToList());
            if (!(was[^1] < now[0] || now[^1] < was[0])) continue;
            // How often chance alone would part them like this, at any of the points looked at.
            if (2 / Ways(was.Count + now.Count, Math.Min(was.Count, now.Count)) * points > 0.01) continue;
            var times = At(now, 0.5) / At(was, 0.5);
            if (times is > 1 / 1.3 and < 1.3 || Spread(was) > 1.6 || Spread(now) > 1.6 || Apart(before, after) > 0.15) continue;
            // It moved there by and by, or half of one side is still as the other. A change of the service comes at once, and slow ones are how use elsewhere grows.
            if ((Drift(before) + Drift(after)) * Math.Sign(Math.Log(times)) > Math.Abs(Math.Log(times)) / 3) continue;
            // One odd day isn't a rule, and after a long break too much can be different.
            if (Days(before) < 4 || Days(after) < 4 || after[0].From - before[^1].From > TimeSpan.FromDays(14)) continue;
            // Use elsewhere that began or ended there would look the same.
            var (first, end) = times < 1 ? (before[^1].From, DateTimeOffset.MaxValue) : (before[0].From, after[0].From);
            if (elsewhere.Any(e => e > first && e < end)) continue;
            if (found is null || Math.Abs(Math.Log(times)) > Math.Abs(Math.Log(found.Times))) found = new(after[0].From, times, At(was, 0.5), At(now, 0.5), was.Count, now.Count, before[0].From);
        }
        return found;
    }

    private static int Days(List<Sample> samples) => samples.Select(s => s.From.UtcDateTime.Date).Distinct().Count();
    /// How far the later half lies from the earlier one, as a logarithm.
    private static double Drift(List<Sample> samples)
    {
        double Middle(IEnumerable<Sample> its) => At(its.Select(s => s.Cost!.Value).Order().ToList(), 0.5);
        return Math.Log(Middle(samples.TakeLast(samples.Count / 2)) / Middle(samples.Take(samples.Count / 2)));
    }

    private static double Spread(List<double> sorted) => At(sorted, 0.9) / At(sorted, 0.1);

    /// How many ways there are to choose so many of all.
    private static double Ways(int all, int chosen) => Enumerable.Range(1, chosen).Aggregate(1.0, (ways, i) => ways * (all - chosen + i) / i);

    private static double At(List<double> sorted, double part)
    {
        var place = part * (sorted.Count - 1);
        var low = (int)place;
        return sorted[low] + (sorted[Math.Min(low + 1, sorted.Count - 1)] - sorted[low]) * (place - low);
    }

    /// What the price is made of: by model, and by text read from the cache, written answers and the rest.
    private static Dictionary<(string, bool, int), double> MixOf(List<TokenUse> uses, PriceTable prices)
    {
        var mix = new Dictionary<(string, bool, int), double>();
        foreach (var use in uses)
        {
            var all = Prices.Cost(use, prices)!.Value;
            var (read, written) = (all - Prices.Cost(use with { CacheRead = 0 }, prices)!.Value, all - Prices.Cost(use with { Output = 0 }, prices)!.Value);
            foreach (var (kind, cost) in new[] { (0, read), (1, written), (2, all - read - written) })
                mix[(use.Model, use.Fast, kind)] = mix.GetValueOrDefault((use.Model, use.Fast, kind)) + cost;
        }
        return mix;
    }

    /// The part of the price that would have to move for one mix to become the other, from 0 to 1.
    private static double Apart(List<Sample> one, List<Sample> other)
    {
        static Dictionary<(string, bool, int), double> Sum(List<Sample> samples)
        {
            var all = samples.SelectMany(s => s.Mix).GroupBy(m => m.Key).ToDictionary(g => g.Key, g => g.Sum(m => m.Value));
            var whole = all.Values.Sum();
            return all.ToDictionary(m => m.Key, m => m.Value / whole);
        }
        var (a, b) = (Sum(one), Sum(other));
        return a.Keys.Union(b.Keys).Sum(k => Math.Abs(a.GetValueOrDefault(k) - b.GetValueOrDefault(k))) / 2;
    }
}
