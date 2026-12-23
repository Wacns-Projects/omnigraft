using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What an account's tokens of 30 days would cost through the API, beside what its plans cost in a month. Result is the comparison, or "" when there can be none.</summary>
internal sealed record PlanLine(string Name, string Result, string Detail)
{
    public override string ToString() => string.Join(". ", new[] { Name, Result, Detail }.Where(t => t.Length > 0));
}

internal static class PlanValue
{
    /// Plans are the account's own that haven't ended. Null when none of them has a price.
    public static PlanLine? Of(string name, IReadOnlyList<Subscription> plans, TokenSum sum, bool mayMiss, PriceTable prices)
    {
        var priced = plans.Where(p => p.Price is not null).ToList();
        if (priced.Count == 0) return null;
        var choices = prices.Choices;
        // Amounts in two currencies are never added up.
        var totals = priced.GroupBy(p => p.Price!.Currency).Select(c => new Money(c.Sum(Monthly), c.Key)).ToList();
        var total = totals.Count == 1 ? totals[0] : null;
        var inDollars = total?.Currency == TokenChoices.Dollar;
        var (known, atLeast) = (sum.Total == 0 || sum.Unpriced < sum.Total, sum.Unpriced > 0 || mayMiss);
        // In the plan's own currency, so that the two amounts can be compared.
        var cost = Wording.Cost(sum.Cost, inDollars ? new() : choices);

        var (result, why) = ("", "");
        if (total is null) why = "The prices are in different currencies, so they aren’t added up or compared.";
        else if (priced.Count < plans.Count) why = $"{plans.First(p => p.Price is null).Name} has no price, so nothing is compared.";
        else if (!inDollars && total.Currency != choices.Currency) why = $"To compare them, choose {total.Currency} under More > Prices and currency.";
        else if (known && total.Amount > 0) result = Compare((inDollars ? sum.Cost : choices.Convert(sum.Cost)) / (double)total.Amount, atLeast);

        var amounts = priced.Select(p => $"{p.Name}: {Wording.Money(new(Monthly(p), p.Price!.Currency))} a month{(p.Every == Every.Year ? ", paid by the year" : "")}.");
        List<string> detail =
        [
            known ? $"Estimated API price: {(atLeast ? "at least " : "")}{cost}." : "The models used have no known price.",
            .. amounts,
            total is not null && priced.Count > 1 ? $"Together: {Wording.Money(total)} a month." : "",
            why,
            known && sum.Unpriced > 0 ? "Some models have no known price." : "",
            mayMiss ? "Some chats may be missing." : "",
        ];
        return new(name, result, string.Join(" ", detail.Where(t => t.Length > 0)));
    }

    private static decimal Monthly(Subscription plan) => plan.Every == Every.Year ? plan.Price!.Amount / 12 : plan.Price!.Amount;

    /// Rounded down, or "at least" could say too much.
    private static string Compare(double times, bool atLeast)
    {
        // A price that fits exactly can come out a hair below.
        times = Math.Round(times, 6);
        if (times < 0.01) return atLeast ? "" : times > 0 ? "Less than 1% of the plan price" : "0% of the plan price";
        return (atLeast ? "At least " : "") + (times >= 2 ? $"{Math.Floor(Math.Round(times * 10, 4)) / 10:#,0.#} times" : $"{Math.Floor(Math.Round(times * 100, 4)):0}% of") + " the plan price";
    }
}
