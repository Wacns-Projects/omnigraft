namespace OmniGraft.Core;

/// <summary>One project or conversation and its part of what was counted, from 0 to 1. First is its first reply, which names it.</summary>
public sealed record LimitTaker(Account Account, TokenUse First, TokenSum Sum, double Share);

/// <summary>Who took what since a limit last reset. The shares are of what was counted on this PC and never of the limit, as no service says how it weighs
/// models and cached text, or what was used elsewhere.</summary>
public sealed record LimitShares(TokenSum Whole, bool ByPrice, IReadOnlyList<LimitTaker> Projects, IReadOnlyList<LimitTaker> Chats)
{
    /// Shares of the list price, which comes nearer to what models and cached text cost than their number does. Of the tokens when a model has no known price, or a part would be left out.
    public static LimitShares Of(IEnumerable<(Account Account, TokenUse Use)> uses, PriceTable prices)
    {
        var all = uses.OrderBy(u => u.Use.At).ToList();
        var whole = TokenSum.Of(all.Select(u => u.Use), prices);
        var byPrice = whole is { Unpriced: 0, Cost: > 0 };
        double Measure(TokenSum sum) => byPrice ? sum.Cost : sum.Total;
        var most = Measure(whole);
        IReadOnlyList<LimitTaker> By<T>(Func<(Account Account, TokenUse Use), T> key) => most <= 0 ? [] : [.. all.GroupBy(key)
            .Select(g => (First: g.First(), Sum: TokenSum.Of(g.Select(u => u.Use), prices)))
            .Select(g => new LimitTaker(g.First.Account, g.First.Use, g.Sum, Measure(g.Sum) / most)).OrderByDescending(t => t.Share)];
        return new(whole, byPrice, By(u => u.Use.Project.ToLowerInvariant()), By(u => (u.Account.Provider, u.Account.DataDir, u.Account.HomeDir, u.Use.Session)));
    }
}
