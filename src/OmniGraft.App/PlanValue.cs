using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What an account's tokens of 30 days would cost through the API, beside what its plans cost in a month. Result is the comparison, or "" when there can be none.</summary>
internal sealed record PlanLine(string Name, string Result, string Detail)
{
    /// The app, for its colour.
    public Provider Provider { get; init; }
    /// How many times the plan price, rounded down like the text. Null when nothing is compared.
    public double? Times { get; init; }
    /// Where the bars of all accounts end, in times the plan price.
    public double Scale { get; init; } = 1;
    public string Spoken => Times > Scale ? Phrase.Of($"{Name}: {Result}. The bar ends at {$"{Scale * 100:0}%"}") : $"{Name}: {Result}";
    public override string ToString() => string.Join(". ", new[] { Name, Result, Detail }.Where(t => t.Length > 0));
}

internal static class PlanValue
{
    /// One account far above its plan would leave nothing to see of the others.
    internal const double Most = 3;

    /// Bars are only compared with each other on one scale. It always has the plan price on it, with room after it.
    public static IReadOnlyList<PlanLine> OnOneScale(IEnumerable<PlanLine> lines)
    {
        var all = lines.ToList();
        var scale = Math.Clamp(Math.Ceiling(all.Max(l => l.Times) * 2 ?? 0) / 2, 1.5, Most);
        return all.Select(l => l with { Scale = scale }).ToList();
    }

    /// Plans are the account's own that haven't ended. Unrecorded is when it was used and the app saved no counts of that. Null when none of them has a price.
    public static PlanLine? Of(string name, IReadOnlyList<Subscription> plans, TokenSum sum, bool mayMiss, PriceTable prices, bool unrecorded = false)
    {
        var priced = plans.Where(p => p.Price is not null).ToList();
        if (priced.Count == 0) return null;
        var choices = prices.Choices;
        // Amounts in two currencies are never added up.
        var totals = priced.GroupBy(p => p.Price!.Currency).Select(c => new Money(c.Sum(Monthly), c.Key)).ToList();
        var total = totals.Count == 1 ? totals[0] : null;
        var inDollars = total?.Currency == TokenChoices.Dollar;
        var (known, atLeast) = (!unrecorded && (sum.Total == 0 || sum.Unpriced < sum.Total), sum.Unpriced > 0 || sum.IsLow || mayMiss);
        // In the plan's own currency, so that the two amounts can be compared.
        var cost = Wording.Cost(sum.Cost, inDollars ? new() : choices);

        var (result, why, times) = ("", "", (double?)null);
        if (total is null) why = Phrase.Of("The prices are in different currencies, so they aren’t added up or compared.");
        else if (priced.Count < plans.Count) why = Phrase.Of($"{HiddenNames.Own(plans.First(p => p.Price is null).Name)} has no price, so nothing is compared.");
        else if (!inDollars && total.Currency != choices.Currency) why = Phrase.Of($"To compare them, choose {total.Currency} under More > Prices and currency.");
        else if (known && total.Amount > 0) (result, times) = Compare((inDollars ? sum.Cost : choices.Convert(sum.Cost)) / (double)total.Amount, atLeast);

        var amounts = priced.Select(p => (Name: HiddenNames.Own(p.Name), Price: Wording.Money(new(Monthly(p), p.Price!.Currency)), p.Every))
            .Select(p => p.Every == Every.Year ? Phrase.Of($"{p.Name}: {p.Price} a month, paid by the year.") : Phrase.Of($"{p.Name}: {p.Price} a month."));
        List<string> detail =
        [
            known ? atLeast ? Phrase.Of($"Estimated API price: at least {cost}.") : Phrase.Of($"Estimated API price: {cost}.")
                : Phrase.Of(unrecorded ? "It was used, but its app saved no counts of that, so nothing is compared." : "The models used have no known price."),
            .. amounts,
            total is not null && priced.Count > 1 ? Phrase.Of($"Together: {Wording.Money(total)} a month.") : "",
            why,
            known && sum.Unpriced > 0 ? Phrase.Of("Some models have no known price.") : "",
            sum.IsLow ? $"{TokensModel.TooLow}." : "",
            mayMiss ? Phrase.Of("Some chats may be missing.") : "",
        ];
        return new(name, result, string.Join(" ", detail.Where(t => t.Length > 0))) { Times = times };
    }

    private static decimal Monthly(Subscription plan) => plan.Every == Every.Year ? plan.Price!.Amount / 12 : plan.Price!.Amount;

    /// Rounded down, or "at least" could say too much.
    /// Always in percent, so that the accounts can be compared.
    private static (string Text, double? Times) Compare(double times, bool atLeast)
    {
        // A price that fits exactly can come out a hair below.
        times = Math.Round(times, 6);
        if (times < 0.01) return atLeast ? ("", null) : (Phrase.Of(times > 0 ? "Less than 1% of the plan price" : "0% of the plan price"), times);
        var percent = Math.Floor(Math.Round(times * 100, 4));
        var share = $"{Numbers.Count(percent)}%";
        return (atLeast ? Phrase.Of($"At least {share} of the plan price") : Phrase.Of($"{share} of the plan price"), percent / 100);
    }
}
