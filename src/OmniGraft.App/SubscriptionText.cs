using System.Globalization;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One subscription in the list, with what came of its last change.</summary>
internal sealed record SubscriptionLine(Subscription Subscription, string About, string Account, string Answer)
{
    public string Name => Subscription.Name;
    public string Note => Subscription.Note ?? "";
    public string EditSpoken => $"Edit {Name}";
    public string RemoveSpoken => $"Remove {Name}";
    /// What a screen reader calls the item in the list.
    public override string ToString() => string.Join(", ", new[] { Name, About, Account, Note }.Where(t => t.Length > 0));
}

/// <summary>One renewal or end. The first of each month carries the month's name.</summary>
internal sealed record MonthLine(string Heading, string Text)
{
    public override string ToString() => Heading.Length > 0 ? $"{Heading}: {Text}" : Text;
}

/// <summary>The list of subscriptions in words. Its months are those of the Gregorian calendar, which plans go by.</summary>
internal static class SubscriptionText
{
    public static IEnumerable<SubscriptionLine> Lines(IEnumerable<Subscription> list, DateOnly today, Func<Subscription, string> account, Func<Subscription, string> answer) =>
        list.OrderBy(s => s.HasEnded(today)).ThenBy(s => s.NextFrom(today)).ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(s => new SubscriptionLine(s, About(s, today, Wording.Dates), account(s), answer(s)));

    /// The next 12 months, without those in which nothing happens.
    public static IEnumerable<MonthLine> Months(IEnumerable<Subscription> list, DateOnly today)
    {
        var dates = Wording.Dates;
        var month = "";
        foreach (var (day, one) in list.SelectMany(s => s.Days(today, today.AddMonths(12).AddDays(-1)).Select(d => (d, s))).OrderBy(d => d.d).ThenBy(d => d.s.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var (name, before) = (Wording.Capital(day.ToDateTime(default).ToString("Y", dates)), month);
            month = name;
            yield return new(name == before ? "" : name, $"{day.ToDateTime(default).ToString("M", dates)}: {one.Name} "
                + (!one.Renews ? "ends" : one.Price is { } price ? $"renews, {Wording.Money(price)}" : "renews"));
        }
    }

    public static IEnumerable<string> Totals(IReadOnlyList<Subscription> list)
    {
        foreach (var year in Subscriptions.Yearly(list))
            yield return $"Those that renew cost about {Wording.Money(year with { Amount = year.Amount / 12 })} a month, or {Wording.Money(year)} a year.";
        if (list.Count(s => s is { Renews: true, Price: null }) is > 0 and var free) yield return free == 1 ? "One has no price, so it isn’t counted." : $"{free} have no price, so they aren’t counted.";
    }

    private static string About(Subscription s, DateOnly today, DateTimeFormatInfo dates)
    {
        var next = s.NextFrom(today);
        var when = $"{(s.Renews ? "Renews" : s.HasEnded(today) ? "Ended" : "Ends")} {(next == today ? "today" : Wording.Day(next, today, dates))}";
        return s.Price is { } price ? $"{when}, {Wording.Money(price)} a {(s.Every == Every.Year ? "year" : "month")}" : when;
    }

    /// Says whose words these are, as the line above can be what the service says.
    public static string OnRow(Subscription s, DateOnly today)
    {
        var about = About(s, today, CultureInfo.CurrentCulture.DateTimeFormat);
        return $"In your own list: {s.Name}, {char.ToLowerInvariant(about[0])}{about[1..]}";
    }

    public static bool TryDay(string text, out DateOnly day) =>
        DateOnly.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day) || DateOnly.TryParse(text, Wording.Dates, out day);

    /// Without a mark for thousands, which is another country's decimal point: "20.00" must not become 2000.
    public static bool TryPrice(string text, out decimal price) =>
        decimal.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.CurrentCulture, out price)
        && price <= Subscriptions.MostExpensive;

    public static string UsualCurrency()
    {
        try { return new RegionInfo(CultureInfo.CurrentCulture.Name) is { ISOCurrencySymbol: { Length: 3 } currency } ? currency : "USD"; }
        // A language without a country.
        catch (ArgumentException) { return "USD"; }
    }
}
