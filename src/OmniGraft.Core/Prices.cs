using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>US dollars for a million tokens. Above LongFrom sent tokens, a whole request costs LongSent and LongOutput times as much.</summary>
public sealed record Price(double Input, double CacheRead, double CacheWrite, double CacheWriteLong, double Output,
    long LongFrom = long.MaxValue, double LongSent = 1, double LongOutput = 1, bool HasFast = false);

/// <summary>What tokens would cost through each company's API, at its list prices. A subscription isn't billed like this.</summary>
public static partial class Prices
{
    /// When the lists below were read:
    /// platform.claude.com/docs/en/about-claude/pricing, developers.openai.com/api/docs/pricing,
    /// platform.kimi.ai/docs/pricing/chat and docs.grok.com/docs/models.
    public static readonly DateOnly Checked = new(2026, 12, 27);

    private static readonly Dictionary<string, Price> List = new()
    {
        ["claude-fable-5-2"] = Claude(8, 0.20, 40, fast: true),
        ["claude-mythos-5-2"] = Claude(8, 0.20, 40, fast: true),
        ["claude-fable-5-1"] = Claude(10, 0.25, 50),
        ["claude-mythos-5-1"] = Claude(10, 0.25, 50),
        ["claude-fable-5"] = Claude(10, 1, 50),
        ["claude-mythos-5"] = Claude(10, 1, 50),
        ["claude-opus-5-6"] = Claude(4, 0.20, 20, fast: true),
        ["claude-opus-5-5"] = Claude(4, 0.20, 20, fast: true),
        ["claude-opus-5"] = Claude(5, 0.50, 25, fast: true),
        ["claude-opus-4-8"] = Claude(5, 0.50, 25),
        ["claude-opus-4-7"] = Claude(5, 0.50, 25),
        ["claude-opus-4-6"] = Claude(5, 0.50, 25),
        ["claude-opus-4-5"] = Claude(5, 0.50, 25),
        ["claude-opus-4-1"] = Claude(15, 1.50, 75),
        ["claude-opus-4"] = Claude(15, 1.50, 75),
        ["claude-sonnet-5-6"] = Claude(2, 0.10, 10),
        ["claude-sonnet-5-5"] = Claude(2, 0.10, 10),
        ["claude-sonnet-5"] = Claude(2, 0.20, 10),
        ["claude-sonnet-4-6"] = Claude(3, 0.30, 15),
        ["claude-sonnet-4-5"] = Claude(3, 0.30, 15),
        ["claude-sonnet-4"] = Claude(3, 0.30, 15),
        ["claude-haiku-5-5"] = Claude(0.10, 0.01, 0.50) with { LongFrom = 100_000, LongSent = 5, LongOutput = 5 },
        ["claude-haiku-4-5"] = Claude(1, 0.10, 5),

        ["gpt-6.3-astra"] = Gpt(8, 0.40, 40, 10),
        ["gpt-6.2-astra"] = Gpt(8, 0.40, 40, 10),
        ["gpt-6-astra"] = Gpt(10, 1, 50, 12.50),
        ["gpt-6.2-sol"] = Gpt(2, 0.10, 10, 2.50),
        ["gpt-6.1-sol"] = Gpt(2, 0.10, 10, 2.50),
        ["gpt-6-sol"] = Gpt(2, 0.20, 10, 2.50),
        ["gpt-6.1-terra"] = Gpt(1, 0.05, 5, 1.25),
        ["gpt-6-luna"] = Gpt(0.10, 0.01, 0.50, 0.125),
        ["gpt-5.6-sol"] = Gpt(5, 0.50, 30, 6.25),
        ["gpt-5.6-terra"] = Gpt(2, 0.20, 12, 2.50),
        ["gpt-5.6-luna"] = Gpt(0.20, 0.02, 1.20, 0.25),
        ["gpt-5.5"] = Gpt(5, 0.50, 30),
        ["gpt-5.4"] = Gpt(2.50, 0.25, 15),
        ["gpt-5.4-mini"] = Flat(0.75, 0.075, 4.50),
        ["gpt-5.4-nano"] = Flat(0.20, 0.02, 1.25),
        ["gpt-5.3-codex"] = Flat(1.75, 0.175, 14),
        ["gpt-5.2"] = Flat(1.75, 0.175, 14),
        ["gpt-5.1"] = Flat(1.25, 0.125, 10),

        ["kimi-k3.2-flash"] = Kimi(0.30, 0.006, 1.20),
        ["kimi-k3.1-pro"] = Kimi(2, 0.20, 10),
        ["kimi-k3.1-pro-highspeed"] = Kimi(4, 0.20, 20),
        ["kimi-k3"] = Kimi(3, 0.30, 15),
        ["kimi-k2.7-code"] = Flat(0.95, 0.19, 4),
        ["kimi-k2.7-code-highspeed"] = Flat(1.90, 0.38, 8),
        ["kimi-k2.6"] = Flat(0.95, 0.16, 4),
        // The same models as Kimi Code names them. Its other names stand for a model that changes, or are in no list.
        ["kimi-code/k3.2-flash"] = Kimi(0.30, 0.006, 1.20),
        ["kimi-code/k3.1-pro"] = Kimi(2, 0.20, 10),
        ["kimi-code/k3.1-pro-highspeed"] = Kimi(4, 0.20, 20),
        ["kimi-code/k3"] = Kimi(3, 0.30, 15),

        ["grok-4.7"] = Grok(2, 0.50, 6),
        ["grok-4.6"] = Grok(2, 0.50, 6),
        ["grok-4.5"] = Grok(2, 0.30, 6),
        ["grok-4.3"] = Grok(1.25, 0.20, 2.50),
        ["grok-4.20-multi-agent-0309"] = Grok(1.25, 0.20, 2.50),
        ["grok-4.20-0309-reasoning"] = Grok(1.25, 0.20, 2.50),
        ["grok-4.20-0309-non-reasoning"] = Grok(1.25, 0.20, 2.50),
    };

    // Writing to the cache costs 1.25 times the input for five minutes and twice the input for an hour.
    private static Price Claude(double input, double read, double output, bool fast = false) => new(input, read, input * 1.25, input * 2, output, HasFast: fast);

    // Without a price of its own, writing to the cache is ordinary input.
    private static Price Gpt(double input, double read, double output, double? write = null) =>
        new(input, read, write ?? input, write ?? input, output, 272_000, 2, 1.5);

    // Writing for five minutes is ordinary input, and for an hour twice as much.
    private static Price Kimi(double input, double read, double output) => new(input, read, input, input * 2, output);

    // From 200,000 sent tokens on, the whole request costs twice as much.
    private static Price Grok(double input, double read, double output) => Flat(input, read, output) with { LongFrom = 199_999, LongSent = 2, LongOutput = 2 };

    private static Price Flat(double input, double read, double output) => new(input, read, input, input, output);

    /// The models of the list.
    public static IEnumerable<string> Names => List.Keys;

    /// A model as the list writes it.
    public static string Name(string model) => Ending().Replace(model.ToLowerInvariant(), "");

    /// Null for a model the list doesn't have. A similar name is no reason to guess.
    public static Price? For(string model, PriceTable? own = null) => (own ?? PriceTable.Listed).For(model);

    internal static Price? Listed(string name) => List.GetValueOrDefault(name);

    // The date of a version, and the mark of a longer context, which cost nothing extra.
    [GeneratedRegex(@"(-\d{8})?(\[1m\])?$")]
    private static partial Regex Ending();

    /// Null when the model has no known price.
    public static double? Cost(TokenUse use, PriceTable? own = null)
    {
        if (For(use.Model, own) is not { } price) return null;
        var isLong = use.Prompt > price.LongFrom;
        var sent = use.Input * price.Input + use.CacheRead * price.CacheRead + use.CacheWrite * price.CacheWrite + use.CacheWriteLong * price.CacheWriteLong;
        return (sent * (isLong ? price.LongSent : 1) + use.Output * price.Output * (isLong ? price.LongOutput : 1))
            * (use.Fast && price.HasFast ? 2 : 1) / 1_000_000;
    }

    /// What the cache saved on this reply, against sending the same text as ordinary input. Less than 0 when writing cost more than reading saved.
    public static double? Saved(TokenUse use, PriceTable? own = null) =>
        Cost(use, own) is { } cost ? Cost(use with { Input = use.Prompt, CacheRead = 0, CacheWrite = 0, CacheWriteLong = 0 }, own) - cost : null;
}

/// <summary>The price list with the person's changes. A change makes a new table, so that one sum never mixes two.</summary>
public sealed class PriceTable(TokenChoices choices)
{
    /// Without any changes.
    internal static readonly PriceTable Listed = new(new());
    public TokenChoices Choices => choices;

    // Asked for every reply, and there can be hundreds of thousands.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Price?> known = new();

    public Price? For(string model) => known.GetOrAdd(model, m =>
    {
        var name = Prices.Name(m);
        // One step only, so that two names can't point at each other. A name that isn't there means no price, and not the one it had.
        return Own(name) ?? (choices.SameAs.TryGetValue(name, out var other) ? Own(other) ?? Prices.Listed(other) : Prices.Listed(name));
    });

    // The rules for long prompts and fast mode stay those of the list.
    private Price? Own(string name) => choices.Prices.GetValueOrDefault(name) is not { } own ? null
        : (Prices.Listed(name) ?? new(0, 0, 0, 0, 0)) with { Input = own.Input, CacheRead = own.CacheRead, CacheWrite = own.CacheWrite, CacheWriteLong = own.CacheWriteLong, Output = own.Output };
}
