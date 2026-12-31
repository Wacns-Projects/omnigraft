using System.Globalization;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One subscription in the list, with what came of its last change.</summary>
internal sealed record SubscriptionLine(Subscription Subscription, string About, string Account, string Answer)
{
    public string Name => HiddenNames.Own(Subscription.Name);
    public string Note => HiddenNames.Hides ? "" : Subscription.Note ?? "";
    /// The app of its account. Null when it has none in the list.
    public Provider? App { get; init; }
    /// For the colour of its square.
    public Provider Provider => App ?? default;
    public bool HasApp => App is not null;
    /// On its square: the account's, or the plan's own.
    public string Letter { get; init; } = "";
    public string? Colour { get; init; }
    public string? Picture { get; init; }
    /// Over the first one of each app.
    public string Heading { get; init; } = "";
    public bool IsFirst => Heading.Length > 0;
    public bool IsLast { get; init; }
    public string Price => Subscription.Price is { } price ? Wording.Money(price) : Phrase.Of("No price");
    public string Per => Subscription.Price is null ? "" : Phrase.Of(Subscription.Every == Every.Year ? "a year" : "a month");
    /// The date and how far away it is, on two lines.
    public string When { get; init; } = "";
    public string Soon { get; init; } = "";
    public string EditSpoken => Phrase.Of($"Edit {Name}");
    public string RemoveSpoken => Phrase.Of($"Remove {Name}");
    /// What a screen reader calls the item in the list.
    public override string ToString() => string.Join(Phrase.Comma, new[] { Name, About, Account, Note }.Where(t => t.Length > 0));
}

/// <summary>What the plans of one currency cost.</summary>
internal sealed record CostFigure(string Month, string Year);

/// <summary>What is paid in one month in one currency. Height is in pixels.</summary>
internal sealed record MonthBar(double Height, double Room, string Top);

/// <summary>One renewal or end of the chosen month.</summary>
internal sealed record PaymentLine(string Day, string Name, string Price)
{
    public override string ToString() => $"{Day}: {Name}{(Price.Length > 0 ? Phrase.Comma + Price : "")}";
}

/// <summary>One month of the year ahead.</summary>
internal sealed record MonthColumn(DateOnly Month, string Name, string Short, string Sums, IReadOnlyList<MonthBar> Bars, IReadOnlyList<PaymentLine> Payments, bool IsMarked)
{
    private const int Most = 8;
    /// Under the mouse. The whole month is below the columns once it is chosen.
    public string Tip => string.Join("\n", new[] { ToPay }.Concat(Payments.Take(Most).Select(p => p.ToString()))
        .Concat(Payments.Count > Most ? [Phrase.Count(Payments.Count - Most, $"and 1 more", $"and {Numbers.Count(Payments.Count - Most):count} more")] : []));
    private string ToPay => Sums.Length > 0 ? $"{Name}: {Sums}" : Phrase.Of($"{Name}: nothing to pay");
    /// What a screen reader calls it.
    public override string ToString() => Payments.Count > 0 ? ToPay + Phrase.Comma + Phrase.Count(Payments.Count, $"1 date", $"{Numbers.Count(Payments.Count):count} dates") : ToPay;
}

/// <summary>The list of subscriptions in words. Its months are those of the Gregorian calendar, which plans go by.</summary>
internal static class SubscriptionText
{
    public static IEnumerable<SubscriptionLine> Lines(IEnumerable<Subscription> list, DateOnly today, Func<Subscription, string> account, Func<Subscription, string> answer) =>
        list.OrderBy(s => s.HasEnded(today)).ThenBy(s => s.NextFrom(today)).ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(s => new SubscriptionLine(s, About(s, today, Wording.Dates), account(s), answer(s)));

    /// By app, in the person's own order. Those of no account come last.
    public static IReadOnlyList<SubscriptionLine> Grouped(IEnumerable<Subscription> list, DateOnly today, IReadOnlyList<Provider> order, Func<Subscription, string> account, Func<Subscription, (Provider? App, string Letter)> app, Func<Subscription, string> answer, Func<Subscription, string?>? colour = null, Func<Subscription, string?>? picture = null)
    {
        var lines = new List<SubscriptionLine>();
        foreach (var group in Lines(list, today, account, answer).GroupBy(l => app(l.Subscription).App).OrderBy(g => g.Key is { } its ? order.TakeWhile(p => p != its).Count() : int.MaxValue))
        {
            var its = group.ToList();
            lines.AddRange(its.Select((line, i) => line with
            {
                App = group.Key, Letter = app(line.Subscription).Letter, Colour = colour?.Invoke(line.Subscription), Picture = picture?.Invoke(line.Subscription), IsLast = i == its.Count - 1, When = When(line.Subscription, today, Wording.Dates), Soon = Away(line.Subscription.NextFrom(today), today),
                Heading = i > 0 ? "" : group.Key is { } known ? Providers.Label(known) : Phrase.Of("No account"),
            }));
        }
        // Alone, it says nothing.
        return lines is [{ App: null, Heading: var none } only, ..] ? [only with { Heading = Phrase.Of("Plans") }, .. lines.Skip(1)] : lines;
    }

    public static string Count(int count, string thing) => $"{count} {thing}{(count == 1 ? "" : "s")}";

    /// Empty for a day that is over, and for today, which the date says itself.
    private static string Away(DateOnly day, DateOnly today) => (day.DayNumber - today.DayNumber) switch { <= 0 => "", 1 => Phrase.Of("tomorrow"), var days => Phrase.Count(days, $"in 1 day", $"in {Wording.Plain(days):count} days") };

    /// One for each currency, as they can't be added up.
    public static IReadOnlyList<CostFigure> Costs(IEnumerable<Subscription> list) =>
        Subscriptions.Yearly(list).Select(y => new CostFigure(Wording.Money(y with { Amount = y.Amount / 12 }), Phrase.Of($"{Wording.Money(y)} a year"))).ToList();

    /// What the figure leaves out.
    public static string CostNote(IReadOnlyList<Subscription> list)
    {
        var free = list.Count(s => s is { Renews: true, Price: null });
        return list.All(s => !s.Renews) ? Phrase.Of("No plan renews by itself.") : free == list.Count(s => s.Renews) ? Phrase.Of("No plan that renews has a price.") : Phrase.Of("On average, for those that renew.")
            + (free == 0 ? "" : " " + Phrase.Count(free, $"One has no price, so it isn’t counted.", $"{Numbers.Count(free):count} have no price, so they aren’t counted."));
    }

    /// The day of the next payment, and for what.
    public static (string Day, string For) Next(IReadOnlyList<Subscription> list, DateOnly today)
    {
        var renewing = list.Where(s => s.Renews).OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (renewing.Count == 0) return (Phrase.Of("None", "a payment"), Phrase.Of("No plan renews by itself."));
        var day = renewing.Min(s => s.NextFrom(today));
        var its = renewing.Where(s => s.NextFrom(today) == day).ToList();
        var names = string.Join("\n", its.Take(2).Select(s => s.Price is { } price ? $"{HiddenNames.Own(s.Name)}, {Wording.Money(price)}" : HiddenNames.Own(s.Name))) + (its.Count > 2 ? "\n" + Phrase.Count(its.Count - 2, $"and 1 more", $"and {Numbers.Count(its.Count - 2):count} more") : "");
        return (day == today ? Phrase.Of("Today") : Wording.Capital(Wording.Day(day, today, Wording.Dates)), (day.DayNumber - today.DayNumber) switch
        {
            <= 0 => names, 1 => Phrase.Of($"Tomorrow: {names}"), var days => Phrase.Count(days, $"In 1 day: {names}", $"In {Wording.Plain(days):count} days: {names}"),
        });
    }

    public static string Kinds(IReadOnlyList<Subscription> list, DateOnly today)
    {
        var (renew, ended) = (list.Count(s => s.Renews), list.Count(s => s.HasEnded(today)));
        var ends = list.Count - renew - ended;
        return string.Join(Phrase.Comma, new[]
        {
            renew == 0 ? "" : Phrase.Count(renew, $"1 renews", $"{Numbers.Count(renew):count} renew"), ends == 0 ? "" : Phrase.Count(ends, $"1 ends", $"{Numbers.Count(ends):count} end"), ended == 0 ? "" : Phrase.Count(ended, $"1 has ended", $"{Numbers.Count(ended):count} have ended"),
        }.Where(k => k.Length > 0));
    }

    /// The next 12 months as columns. They begin and end within a month, so there are 13 when something happens in the last days.
    /// Every currency has columns of its own, from zero to its highest month.
    public static IReadOnlyList<MonthColumn> Columns(IReadOnlyList<Subscription> list, DateOnly today, int across)
    {
        var (dates, last) = (Wording.Dates, today.AddMonths(12).AddDays(-1));
        var days = list.SelectMany(s => s.Days(today, last).Select(d => (Day: d, One: s))).OrderBy(d => d.Day).ThenBy(d => d.One.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToLookup(d => new DateOnly(d.Day.Year, d.Day.Month, 1));
        if (days.Count == 0) return [];
        var first = new DateOnly(today.Year, today.Month, 1);
        var months = Enumerable.Range(0, 13).Select(first.AddMonths).Where((m, i) => i < 12 || days.Contains(m)).ToList();
        List<Money> Sums(DateOnly month) => days[month].Where(d => d.One is { Renews: true, Price: not null }).GroupBy(d => d.One.Price!.Currency!)
            .Select(c => new Money(c.Sum(d => d.One.Price!.Amount), c.Key)).OrderBy(m => m.Currency, StringComparer.Ordinal).ToList();
        var paid = months.ToDictionary(m => m, Sums);
        var currencies = paid.Values.SelectMany(s => s).GroupBy(m => m.Currency!).OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => c.MaxBy(m => m.Amount)!).ToList();
        var room = currencies.Count > 1 ? 56.0 : 96;
        return months.Select((month, i) =>
        {
            var name = Wording.Capital(month.ToDateTime(default).ToString("Y", dates));
            // The part of a month that isn't in the 12.
            var part = i == 0 && today.Day > 1 ? Phrase.Of($"{name}, from today") : i == 12 ? Phrase.Of($"{name}, until {last.ToDateTime(default).ToString("M", dates)}") : name;
            return new MonthColumn(month, part, month.ToDateTime(default).ToString("MMM", dates), TokensModel.And(paid[month].Select(m => Wording.Money(m))),
                currencies.Select(top => new MonthBar(Height(paid[month].Find(m => m.Currency == top.Currency)?.Amount ?? 0, top.Amount), room, i % across == 0 ? Phrase.Of($"Highest: {Wording.Money(top)}") : "")).ToList(),
                days[month].Select(d => new PaymentLine(d.Day.ToDateTime(default).ToString("M", dates), d.One.Renews ? HiddenNames.Own(d.One.Name) : Phrase.Of($"{HiddenNames.Own(d.One.Name)} ends"),
                    !d.One.Renews ? "" : d.One.Price is { } price ? Wording.Money(price) : Phrase.Of("No price"))).ToList(),
                days[month].Any(d => d.One is { Renews: false } or { Price: null }));
        }).ToList();

        // A small amount beside a large one is still there to see.
        double Height(decimal amount, decimal top) => amount == 0 ? 0 : Math.Max(3, (double)(amount / top) * room);
    }

    private static string When(Subscription s, DateOnly today, DateTimeFormatInfo dates)
    {
        if (s.NextFrom(today) is var next && next == today) return Phrase.Of(s.Renews ? "Renews today" : s.HasEnded(today) ? "Ended today" : "Ends today");
        var day = Wording.Day(next, today, dates);
        return s.Renews ? Phrase.Of($"Renews {day}") : s.HasEnded(today) ? Phrase.Of($"Ended {day}") : Phrase.Of($"Ends {day}");
    }

    /// The same after a name.
    private static string WhenWithin(Subscription s, DateOnly today, DateTimeFormatInfo dates)
    {
        if (s.NextFrom(today) is var next && next == today) return Phrase.Of(s.Renews ? "renews today" : s.HasEnded(today) ? "ended today" : "ends today", "after the name of a plan");
        var day = Wording.Day(next, today, dates);
        return s.Renews ? Phrase.Of($"renews {day}", "after the name of a plan") : s.HasEnded(today) ? Phrase.Of($"ended {day}", "after the name of a plan") : Phrase.Of($"ends {day}", "after the name of a plan");
    }

    private static string About(Subscription s, DateOnly today, DateTimeFormatInfo dates) => WithPrice(s, When(s, today, dates));
    private static string WithPrice(Subscription s, string when) => s.Price is not { } price ? when
        : s.Every == Every.Year ? Phrase.Of($"{when}, {Wording.Money(price)} a year") : Phrase.Of($"{when}, {Wording.Money(price)} a month");

    /// Says whose words these are, as the line above can be what the service says.
    public static string OnRow(Subscription s, DateOnly today) =>
        Phrase.Of($"In your own list: {HiddenNames.Own(s.Name)}, {WithPrice(s, WhenWithin(s, today, CultureInfo.CurrentCulture.DateTimeFormat))}");

    public static bool TryDay(string text, out DateOnly day) =>
        DateOnly.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day) || DateOnly.TryParse(text, Wording.Dates, out day);

    /// Another country's decimal point must not make 2000 of "20.00".
    public static bool TryPrice(string text, out decimal price)
    {
        price = Numbers.Read(text).Exact ?? -1;
        return price >= 0 && price <= Subscriptions.MostExpensive;
    }

    public static string UsualCurrency()
    {
        try { return new RegionInfo(CultureInfo.CurrentCulture.Name) is { ISOCurrencySymbol: { Length: 3 } currency } ? currency : "USD"; }
        // A language without a country.
        catch (ArgumentException) { return "USD"; }
    }
}
