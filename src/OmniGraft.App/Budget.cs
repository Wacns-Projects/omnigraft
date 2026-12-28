using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>How far this month's estimated cost has come towards the budget. Share is a percentage for the bar, 100 at most.</summary>
internal sealed record BudgetState(string Amounts, double Share, bool Reached)
{
    /// The amounts apart, for a figure with a note below it.
    public string Spent { get; init; } = "";
    public string Note { get; init; } = "";
    public string NoteForAll => Phrase.Of($"{Note}, all accounts together");
}

/// <summary>The person's budget for a calendar month, for all accounts, models and projects together.</summary>
internal static class Budget
{
    private static DateTime First(DateTime time) => new(time.Year, time.Month, 1);

    /// This month's replies of one account, and whether some may be missing.
    public static (List<TokenUse> Uses, bool MayMiss) Month(TokenCount count, DateTime time)
    {
        var (first, end) = (First(time), First(time).AddMonths(1));
        return (count.Uses.Where(u => u.At.LocalDateTime is var at && at >= first && at < end).ToList(), count.Uses.Count > 0 && count.Whole.LocalDateTime > first);
    }

    /// The month so far of all of them together.
    public static BudgetState? Of(IReadOnlyList<TokenCount> counts, bool mayMiss, DateTime time, PriceTable prices)
    {
        var months = counts.Select(c => Month(c, time)).ToList();
        return Of(TokenSum.Of(TokenCopies.Once(months.Select(m => m.Uses)), prices), mayMiss || months.Any(m => m.MayMiss), prices.Choices);
    }

    /// Null without a budget, or when there is no rate to compare it at.
    public static BudgetState? Of(TokenSum sum, bool mayMiss, TokenChoices choices)
    {
        if (choices.Budget is not { } budget || !Compares(choices)) return null;
        var inDollars = budget.Currency == TokenChoices.Dollar;
        // An amount that fits exactly can come out a hair below.
        var (spent, all) = (Math.Round(inDollars ? sum.Cost : choices.Convert(sum.Cost), 6), (double)budget.Amount);
        var (atLeast, cost) = (mayMiss || sum.Unpriced > 0 || sum.IsLow, Wording.Cost(sum.Cost, inDollars ? new() : choices));
        var share = $"{Math.Floor(spent / all * 100):0}%";
        return new(atLeast ? Phrase.Of($"at least {cost} of {Written(budget)}", "spent of a budget") : Phrase.Of($"{cost} of {Written(budget)}", "spent of a budget"), Math.Min(100, spent / all * 100), spent >= all)
        {
            Spent = cost + (atLeast ? "+" : ""),
            // Rounded down, or it would say 100% before the budget is reached.
            Note = spent >= all ? Phrase.Of($"The budget of {Written(budget)} is reached") : atLeast ? Phrase.Of($"At least {share} of {Written(budget)}", "spent of a budget") : Phrase.Of($"{share} of {Written(budget)}", "spent of a budget"),
        };
    }

    public static bool Compares(TokenChoices choices) => choices.Budget is { } budget && (budget.Currency == TokenChoices.Dollar || budget.Currency == choices.Currency);

    /// As costs are written, so that the two amounts look alike.
    public static string Written(Money budget) => Wording.Cost((double)budget.Amount, new() { Currency = budget.Currency! });

    /// Stands for one warning: once a month, and once more for another amount.
    public static string Mark(Money budget, DateTime time) => FormattableString.Invariant($"{time:yyyy-MM}|{budget.Amount:0.##} {budget.Currency}");
}
