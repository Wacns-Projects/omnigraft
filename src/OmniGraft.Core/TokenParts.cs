namespace OmniGraft.Core;

/// <summary>What the cost of replies can be added up by, beside account, model, project and chat.</summary>
public enum TokenPart { Helper, Branch, Pull, Tool }

/// <summary>What one of them used. Name is null for replies whose record doesn't say it, and "" for those without one. Project is only for a branch, as many projects have a “main”.</summary>
public sealed record PartSum(string? Name, string Project, TokenSum Sum);

/// <summary>How fast replies came, from those whose record says it. Seconds is the middle one, with the wait before it began. PerSecond is the same of the tokens a second in longer replies.</summary>
public sealed record ReplySpeed(int Replies, double Seconds, double? PerSecond);

/// <summary>One model beside the others.</summary>
public sealed record ModelSum(string Model, TokenSum Sum, ReplySpeed? Speed);

/// <summary>Adds up what the records say about replies beside their counts. Nothing is guessed: what a record doesn't say stands in a line of its own.</summary>
public static class TokenParts
{
    /// Fewer replies than this say nothing about a model's speed.
    public const int FewestTimed = 20;
    /// A short reply is mostly the wait before it.
    public const int FewestTokens = 100;

    public static IReadOnlyList<PartSum> By(TokenPart part, IEnumerable<TokenUse> uses, PriceTable? prices = null)
    {
        var sums = new Dictionary<(string? Name, string Project), TokenSum>();
        void Add(string? name, string project, TokenSum sum) => sums[(name, project)] = sums.TryGetValue((name, project), out var before) ? before + sum : sum;
        foreach (var use in uses)
        {
            var sum = TokenSum.Of([use], prices);
            switch (part)
            {
                case TokenPart.Helper: Add(use.Details?.Helper, "", sum); break;
                case TokenPart.Branch: Add(use.Details?.Branch, use.Details?.Branch is { Length: > 0 } ? use.Project : "", sum); break;
                case TokenPart.Pull: Add(use.Pull ?? "", "", sum); break;
                default:
                    // One that called several is shared equally, so that the list adds up to the whole.
                    if (use.Details?.Tools is not { } tools) { Add(null, "", sum); break; }
                    var all = tools.Split('\n');
                    for (var i = 0; i < all.Length; i++) Add(ToolName(all[i]), "", Share(sum, all.Length, i));
                    break;
            }
        }
        return [.. sums.Select(s => new PartSum(s.Key.Name, s.Key.Project, s.Value)).OrderByDescending(s => s.Sum.Cost).ThenByDescending(s => s.Sum.Total)];
    }

    /// All tools of a connected server are one line, or a browser alone would fill the list.
    private static string ToolName(string tool) => tool.StartsWith("mcp__", StringComparison.Ordinal) && tool.Split("__") is [_, { Length: > 0 } server, ..] ? server : tool;

    private static TokenSum Share(TokenSum sum, int parts, int at)
    {
        long Of(long count) => count / parts + (at < count % parts ? 1 : 0);
        return parts == 1 ? sum : new(Of(sum.Input), Of(sum.CacheRead), Of(sum.CacheWrite), Of(sum.Output), sum.Cost / parts, sum.Saved / parts, Of(sum.Unpriced), 1) { IsLow = sum.IsLow };
    }

    public static IReadOnlyList<ModelSum> Models(IEnumerable<TokenUse> uses, PriceTable? prices = null) =>
        [.. uses.GroupBy(u => u.Model).Select(g => new ModelSum(g.Key, TokenSum.Of(g, prices), SpeedOf(g))).OrderByDescending(m => m.Sum.Cost).ThenByDescending(m => m.Sum.Total)];

    /// Null where too few of them say how long they took.
    public static ReplySpeed? SpeedOf(IEnumerable<TokenUse> uses)
    {
        var timed = uses.Where(u => u.Details?.Took is > 0).ToList();
        if (timed.Count < FewestTimed) return null;
        var longer = timed.Where(u => u.Output >= FewestTokens).Select(u => u.Output * 1000.0 / u.Details!.Took!.Value).ToList();
        // The middle one, as a PC that slept or a slow hour would pull an average along.
        return new(timed.Count, Middle(timed.Select(u => u.Details!.Took!.Value / 1000.0)), longer.Count < FewestTimed ? null : Middle(longer));
    }

    private static double Middle(IEnumerable<double> all)
    {
        var sorted = all.Order().ToList();
        return (sorted[(sorted.Count - 1) / 2] + sorted[sorted.Count / 2]) / 2;
    }
}

public enum TipKind { Fast, HelperModel, CacheAgain, LongChats, Model }

/// <summary>Something that cost more than it had to, worked out from counts and list prices alone.</summary>
/// <param name="Cost">What these replies cost, in US dollars.</param>
/// <param name="Less">How much less they would have cost, in US dollars. Null where that can't be said.</param>
/// <param name="Share">The part of all cost that these replies are, from 0 to 1.</param>
/// <param name="Model">The model that it is about, or "".</param>
/// <param name="Other">The model whose price it is compared with, or "".</param>
/// <param name="Most">The account with most of it.</param>
public sealed record SavingTip(TipKind Kind, double Cost, double? Less, double Share, int Replies, string Model, string Other, Account Most);

/// <summary>Finds what could cost less. It asks no model and judges no answer: whether a cheaper model is good enough is for the person.</summary>
public static class SavingTips
{
    /// What is less than this part of all cost isn't worth a word.
    private const double Least = 0.05;
    /// A conversation of this length is sent again with each reply.
    public const long LongPrompt = 200_000;

    /// The next model below it of the same maker.
    private static string? Below(string model) => Prices.Name(model) switch
    {
        var m when m.StartsWith("claude-opus-", StringComparison.Ordinal) || m.StartsWith("claude-fable-", StringComparison.Ordinal) || m.StartsWith("claude-mythos-", StringComparison.Ordinal) => "claude-sonnet-5-6",
        var m when m.StartsWith("claude-sonnet-", StringComparison.Ordinal) => "claude-haiku-5-5",
        var m when m.StartsWith("gpt-", StringComparison.Ordinal) && m.EndsWith("-astra", StringComparison.Ordinal) => "gpt-6.2-sol",
        var m when m.StartsWith("gpt-", StringComparison.Ordinal) && m.EndsWith("-sol", StringComparison.Ordinal) => "gpt-6.1-terra",
        _ => null,
    };

    /// The largest saving first.
    public static IReadOnlyList<SavingTip> Of(IReadOnlyList<(Account Account, TokenUse Use)> uses, PriceTable? prices = null)
    {
        double CostOf(TokenUse use) => Prices.Cost(use, prices) ?? 0;
        var whole = uses.Sum(u => CostOf(u.Use));
        if (whole <= 0) return [];
        var tips = new List<SavingTip>();
        void Add(TipKind kind, IReadOnlyList<(Account Account, TokenUse Use)> those, Func<TokenUse, double>? less, string model = "", string other = "")
        {
            var cost = those.Sum(u => CostOf(u.Use));
            var saves = less is null ? (double?)null : those.Sum(u => less(u.Use));
            if (cost > 0 && (saves ?? cost) >= whole * Least) tips.Add(new(kind, cost, saves, cost / whole, those.Count, model, other, those.GroupBy(u => u.Account).MaxBy(g => g.Sum(u => CostOf(u.Use)))!.Key));
        }
        // At the prices of another model, for the same tokens.
        double LessAt(TokenUse use, string other) => Prices.Cost(use with { Model = other, Fast = false }, prices) is { } cost ? CostOf(use with { Fast = false }) - cost : 0;
        (string Model, string Other, List<(Account Account, TokenUse Use)> Uses)? Dearest(IEnumerable<(Account Account, TokenUse Use)> of) =>
            of.GroupBy(u => Prices.Name(u.Use.Model)).Where(g => Below(g.Key) is not null).MaxBy(g => g.Sum(u => CostOf(u.Use))) is { } most ? (most.Key, Below(most.Key)!, most.ToList()) : null;

        Add(TipKind.Fast, [.. uses.Where(u => u.Use.Fast)], u => CostOf(u) - CostOf(u with { Fast = false }));
        if (Dearest(uses.Where(u => u.Use.Details?.Helper is { Length: > 0 })) is { } helpers) Add(TipKind.HelperModel, helpers.Uses, u => LessAt(u, helpers.Other), helpers.Model, helpers.Other);
        if (Dearest(uses.Where(u => u.Use.Details?.Helper is not { Length: > 0 })) is { } main) Add(TipKind.Model, main.Uses, u => LessAt(u, main.Other), main.Model, main.Other);
        var again = Again(uses);
        Add(TipKind.CacheAgain, [.. again.Keys.Select(a => again[a].From)], u => CostOf(u) - CostOf(Kept(u, again[u].Tokens)));
        Add(TipKind.LongChats, [.. uses.Where(u => u.Use.Prompt > LongPrompt)], null);
        return [.. tips.OrderByDescending(t => t.Less is null ? 0 : 1).ThenByDescending(t => t.Less ?? t.Cost)];
    }

    /// The same reply, had the cache still held that many of the tokens.
    private static TokenUse Kept(TokenUse use, long tokens)
    {
        var longer = Math.Min(tokens, use.CacheWriteLong);
        return use with { CacheRead = use.CacheRead + tokens, CacheWriteLong = use.CacheWriteLong - longer, CacheWrite = use.CacheWrite - (tokens - longer) };
    }

    /// Replies that wrote to the cache again what the one before them in the same conversation had there, as it was gone after a pause. Only of Claude, which says what was written.
    private static Dictionary<TokenUse, ((Account Account, TokenUse Use) From, long Tokens)> Again(IReadOnlyList<(Account Account, TokenUse Use)> uses)
    {
        var found = new Dictionary<TokenUse, ((Account, TokenUse), long)>(ReferenceEqualityComparer.Instance);
        foreach (var chat in uses.Where(u => u.Account.Provider == Provider.Claude && u.Use.Details?.Helper == "").GroupBy(u => (u.Use.Session, u.Use.Model)))
        {
            TokenUse? before = null;
            foreach (var its in chat.OrderBy(u => u.Use.At))
            {
                var use = its.Use;
                if (before is not null && use.At - before.At > TimeSpan.FromMinutes(5) && use.CacheRead < before.Prompt / 2
                    && Math.Min(before.Prompt - use.CacheRead, use.CacheWrite + use.CacheWriteLong) is > 10_000 and var tokens) found[use] = (its, tokens);
                before = use;
            }
        }
        return found;
    }
}
