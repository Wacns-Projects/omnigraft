using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>Made-up weeks of use whose truth is known: how much one percent buys, what was used elsewhere and when something changed.</summary>
public sealed class LimitWorthTests
{
    private static readonly DateTimeOffset First = new(2030, 3, 4, 8, 0, 0, TimeSpan.Zero);
    private static readonly PriceTable Prices = new(new());
    private static readonly TimeSpan Window = TimeSpan.FromHours(5);

    /// <summary>What happens in one window. Worth is the dollars of one percent, and Elsewhere the part of all use that isn't on this PC.</summary>
    private sealed record Day(double Worth = 0.5, double Elsewhere = 0, string Model = "claude-opus-5-6", double Weight = 1, double Percent = 45, double CachePart = 1);

    private sealed record Made(List<LimitReading> Readings, List<TokenUse> Uses)
    {
        public DateTimeOffset End => Readings[^1].At;
        public LimitWorth Look(DateTimeOffset? whole = null, DateTimeOffset? until = null, Func<LimitReading, LimitReading, NoWorth>? inTheWay = null) => LimitWorth.Of(Readings, Uses, Prices, whole ?? DateTimeOffset.MinValue, until ?? DateTimeOffset.MaxValue, inTheWay);
    }

    /// A window a day, read every 5 minutes and saved as OmniGraft does: when the whole percent changes, or once an hour. The service differs from the list price by up to a tenth in each window.
    private static Made Make(int seed, int days, Func<int, Day> plan)
    {
        var (random, made) = (new Random(seed), new Made([], []));
        for (var day = 0; day < days; day++)
        {
            var (its, start, used) = (plan(day), First.AddDays(day).AddMinutes(random.Next(120)), 0.0);
            var (worth, aim) = (its.Worth * (0.9 + 0.2 * random.NextDouble()), its.Percent * (0.7 + 0.6 * random.NextDouble()));
            LimitReading? saved = null;
            for (var minute = 0; minute < 300; minute += 5)
            {
                var at = start.AddMinutes(minute);
                if (saved is null || Math.Floor(100 - used) != saved.Left || at - saved.At >= TimeSpan.FromHours(1))
                    made.Readings.Add(saved = new(at, "5-hour", Math.Max(0, Math.Floor(100 - used)), start + Window, "app", "A"));
                if (minute >= 280 || random.Next(3) == 0) continue;
                // Elsewhere or here, one after the other.
                var part = aim / 37 * 2 * random.NextDouble();
                if (random.NextDouble() < its.Elsewhere) { used += part; continue; }
                var use = new TokenUse(at.AddMinutes(2), its.Model, @"C:\work\shop", $"s{day}", 2_000, (long)(80_000 * its.CachePart * (0.8 + 0.4 * random.NextDouble())), 3_000, 0, 1_500);
                // As many of these replies as the part costs.
                var cost = OmniGraft.Core.Prices.Cost(use, Prices)!.Value;
                var times = part * worth / its.Weight / cost;
                made.Uses.Add(use with { Input = (long)(use.Input * times), CacheRead = (long)(use.CacheRead * times), CacheWrite = (long)(use.CacheWrite * times), Output = (long)(use.Output * times) });
                used += part;
            }
        }
        return made;
    }

    private static int Count(int seeds, int days, Func<int, Day> plan, Func<LimitWorth, bool> fits) => Enumerable.Range(1, seeds).Count(seed => fits(Make(seed, days, plan).Look()));

    [Fact]
    public void Steady_use_gives_what_one_percent_buys_with_its_range_and_how_many_windows_it_rests_on()
    {
        var look = Make(1, 20, _ => new()).Look();
        var worth = look.Worth!;
        Assert.Equal((NoWorth.None, 20, 20, 0, First.Date), (look.Why, look.Windows, worth.Windows, look.Elsewhere, worth.From.Date));
        Assert.InRange(worth.Cost!.Value, 0.46, 0.54);
        Assert.InRange(worth.LeastCost!.Value, 0.42, worth.Cost.Value);
        Assert.InRange(worth.MostCost!.Value, worth.Cost.Value, 0.6);
        Assert.InRange(worth.Tokens, worth.LeastTokens, worth.MostTokens);
        Assert.Null(look.Change);
    }

    [Fact]
    public void Steady_use_is_never_taken_for_a_change() => Assert.Equal(0, Count(300, 60, _ => new(), l => l.Change is not null));

    [Fact]
    public void A_cut_and_a_rise_are_seen_with_their_day_and_the_estimate_begins_there()
    {
        foreach (var (then, least, most) in new[] { (0.3, 0.52, 0.68), (0.8, 1.45, 1.75) })
        {
            var look = Make(3, 40, day => new(day < 25 ? 0.5 : then)).Look();
            Assert.InRange(look.Change!.Times, least, most);
            Assert.Equal(First.AddDays(25).Date, look.Change.Since.Date);
            Assert.Equal((15, look.Change.Since), (look.Worth!.Windows, look.Worth.From));
            Assert.InRange(look.Worth.Cost!.Value, then * 0.9, then * 1.1);
            Assert.True(Count(100, 40, day => new(day < 25 ? 0.5 : then), l => l.Change is not null) >= 90);
        }
    }

    [Fact]
    public void A_small_step_or_one_of_a_few_days_is_not_called_a_change()
    {
        Assert.Equal(0, Count(100, 40, day => new(day < 25 ? 0.5 : 0.43), l => l.Change is not null));
        Assert.Equal(0, Count(100, 40, day => new(day < 37 ? 0.5 : 0.3), l => l.Change is not null));
        // It went back again.
        Assert.Equal(0, Count(100, 40, day => new(day is >= 15 and < 25 ? 0.3 : 0.5), l => l.Change is { Times: < 1 }));
    }

    [Fact]
    public void What_moves_slowly_is_not_called_a_change()
    {
        Assert.Equal(0, Count(300, 40, day => new(0.5 * (1 - day / 80.0)), l => l.Change is not null));
        Assert.Equal(0, Count(300, 20, day => new(0.5 * (1 - day / 40.0)), l => l.Change is not null));
        Assert.Equal(0, Count(300, 40, day => new(0.5 * (1 + day / 40.0)), l => l.Change is not null));
        // Ever more is used elsewhere, in between what is used here.
        Assert.Equal(0, Count(300, 40, day => new(Elsewhere: day / 100.0), l => l.Change is not null));
    }

    [Fact]
    public void Another_model_or_another_kind_of_work_is_not_a_change_of_the_service()
    {
        // The service weighs the second model half as much again as its list price says.
        Assert.Equal(0, Count(100, 40, day => new(Model: day < 20 ? "claude-opus-5-6" : "claude-sonnet-5-6", Weight: day < 20 ? 1 : 1.6), l => l.Change is not null));
        // Far less text from the cache, which the service may count for nothing.
        Assert.Equal(0, Count(100, 40, day => new(CachePart: day < 20 ? 1 : 0.05, Weight: day < 20 ? 1 : 0.6), l => l.Change is not null));
        // Models that take turns all the time.
        Assert.Equal(0, Count(100, 60, day => new(Model: day % 3 == 0 ? "claude-sonnet-5-6" : "claude-opus-5-6", Weight: day % 3 == 0 ? 1.6 : 1), l => l.Change is not null));
    }

    [Fact]
    public void Use_elsewhere_gives_no_change_and_much_of_it_no_estimate()
    {
        // It begins one day, on some days more and on some less.
        Assert.Equal(0, Count(200, 50, day => new(Elsewhere: day < 25 ? 0 : day * 7 % 10 / 12.0), l => l.Change is not null));
        // It ends one day.
        Assert.Equal(0, Count(200, 50, day => new(Elsewhere: day < 25 ? 0.4 : 0), l => l.Change is not null));
        var look = Make(5, 30, _ => new(Elsewhere: 0.5)).Look();
        Assert.Equal((null, NoWorth.Elsewhere), (look.Worth, look.Why));
        // All of it elsewhere.
        Assert.Equal(NoWorth.Elsewhere, Make(5, 30, _ => new(Elsewhere: 1)).Look().Why);
        // Once or twice leaves only those windows out.
        look = Make(5, 30, day => new(Elsewhere: day is 7 or 12 ? 0.6 : 0)).Look();
        Assert.Equal((28, 2), (look.Worth!.Windows, look.Elsewhere));
    }

    [Fact]
    public void Too_few_windows_or_too_little_use_say_nothing()
    {
        Assert.Equal((null, NoWorth.TooFew, 4), Make(1, 4, _ => new()).Look() is var few ? (few.Worth, few.Why, few.Windows) : default);
        Assert.NotNull(Make(1, 5, _ => new()).Look().Worth);
        // A few percent are mostly rounding.
        Assert.Equal((null, NoWorth.TooFew, 0), Make(1, 30, _ => new(Percent: 6)).Look() is var little ? (little.Worth, little.Why, little.Windows) : default);
        Assert.Equal(NoWorth.TooFew, LimitWorth.Of([], [], Prices, default, default).Why);
        // Windows that have nothing in common.
        Assert.Equal(NoWorth.TooMixed, Make(1, 30, day => new(day % 2 == 0 ? 0.2 : 2)).Look().Why);
    }

    [Fact]
    public void Gaps_leave_out_what_happened_in_them_and_no_more()
    {
        // Nothing was read between the first and the last part of each window, while use went on.
        var whole = Make(4, 30, _ => new(Percent: 70));
        var gaps = whole with { Readings = whole.Readings.Where(r => (r.At - (r.Resets!.Value - Window)).TotalMinutes is < 90 or > 275).ToList() };
        Assert.InRange(gaps.Look().Worth!.Cost!.Value, 0.42, 0.58);
        Assert.Null(gaps.Look().Change);
        // Two weeks and more without a reading, and another worth after it: too much can be different.
        var apart = Make(4, 50, day => new(day < 25 ? 0.5 : 0.3));
        apart = apart with { Readings = apart.Readings.Where(r => (r.At - First).TotalDays is < 18 or > 34).ToList() };
        Assert.Null(apart.Look().Change);
    }

    [Fact]
    public void What_was_not_counted_or_cannot_be_measured_is_left_out()
    {
        var made = Make(6, 20, _ => new());
        Assert.Equal(10, made.Look(whole: First.AddDays(10)).Worth!.Windows);
        Assert.Equal(12, made.Look(until: First.AddDays(12)).Worth!.Windows);
        // Of the third window nothing can be measured, and then of all but four.
        Assert.Equal(19, made.Look(inTheWay: (a, _) => a.At.Date == First.AddDays(2).Date ? NoWorth.Unsure : NoWorth.None).Worth!.Windows);
        foreach (var why in new[] { NoWorth.Unsure, NoWorth.PaidOtherwise })
            Assert.Equal((null, why, 4), made.Look(inTheWay: (a, _) => a.At >= First.AddDays(4) ? why : NoWorth.None) is var none ? (none.Worth, none.Why, none.Windows) : default);
        // An hour of each window tells the same as all of it.
        Assert.InRange(made.Look(inTheWay: (a, _) => a.At.Hour is 11 ? NoWorth.PaidOtherwise : NoWorth.None).Worth!.Cost!.Value, 0.42, 0.58);
        // The app itself says that a count is too low.
        var low = made with { Uses = made.Uses.Select(u => u.At.Date == First.AddDays(4).Date ? u with { IsLow = true } : u).ToList() };
        Assert.Equal(19, low.Look().Worth!.Windows);
        // Without a price there are only the tokens, and no change can be told.
        var unknown = Make(6, 40, day => new(day < 25 ? 0.5 : 0.3));
        unknown = unknown with { Uses = unknown.Uses.Select(u => u with { Model = "made-up" }).ToList() };
        Assert.Equal((null, null, true), (unknown.Look().Worth!.Cost, unknown.Look().Change, unknown.Look().Worth!.Tokens > 0));
    }

    [Fact]
    public void Use_that_is_paid_for_after_the_limit_is_gone_does_not_count()
    {
        var made = Make(7, 20, _ => new(Percent: 60));
        // A tenth hour of work in each window after nothing was left.
        var more = made.Readings.GroupBy(r => r.Resets).SelectMany(g => new[] { g.Last() with { At = g.Key!.Value.AddMinutes(-6), Left = 0 }, g.Last() with { At = g.Key!.Value.AddMinutes(-2), Left = 0 } }).ToList();
        var paid = more.Where((_, i) => i % 2 == 0).Select(r => made.Uses[0] with { At = r.At.AddMinutes(2), CacheRead = 900_000_000 });
        var look = new Made([.. made.Readings.Concat(more).OrderBy(r => r.At)], [.. made.Uses.Concat(paid)]).Look();
        Assert.InRange(look.Worth!.Cost!.Value, 0.44, 0.56);
    }
}
