using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>A price the person typed, in US dollars for a million tokens.</summary>
public sealed record OwnPrice(double Input, double CacheRead, double CacheWrite, double CacheWriteLong, double Output)
{
    /// Every price is below this, so that a slip of the finger doesn't make a cost of billions.
    public const double Limit = 100_000;
    public static bool Fits(double price) => price is >= 0 and < Limit;
    internal bool IsUsable => Fits(Input) && Fits(CacheRead) && Fits(CacheWrite) && Fits(CacheWriteLong) && Fits(Output);
}

/// <summary>What the person chose about tokens, in tokens.json beside accounts.json. The window and the command both use it.
/// Models are named as Prices.Name writes them.</summary>
public sealed record TokenChoices
{
    // A price that is left out must not become 0.
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, IgnoreReadOnlyProperties = true, RespectRequiredConstructorParameters = true };

    public IReadOnlyDictionary<string, OwnPrice> Prices { get; init; } = new Dictionary<string, OwnPrice>();
    /// Models that cost the same as another one.
    public IReadOnlyDictionary<string, string> SameAs { get; init; } = new Dictionary<string, string>();

    /// The three letters of the currency that costs are shown in. Prices, and what is written for other programs, stay in US dollars.
    public string Currency { get; init; } = Dollar;
    /// What 1 US dollar is in that currency, as the person typed it. Nothing looks it up.
    public double Rate { get; init; } = 1;
    public DateOnly? RateSet { get; init; }

    /// What the estimated cost of a calendar month should stay below, or null. In the currency costs were shown in when it was typed.
    public Money? Budget { get; init; }
    /// Whether to say so when that is reached. Only then, and with a budget, are chats counted without being asked.
    public bool TellBudget { get; init; } = true;
    /// Hours that the person set for a day and a week, or null. OmniGraft says when they are used up and stops nothing.
    public OwnHours? Hours { get; init; }
    /// The person erased the counts, and nothing is counted until they turn it on again.
    public bool Off { get; init; }
    /// Folders to count beside those of the accounts.
    public IReadOnlyList<TokenPlace> Places { get; init; } = [];
    public const decimal BudgetLimit = 1_000_000_000_000;
    public static bool FitsBudget(decimal amount) => amount is > 0 and < BudgetLimit;

    public const string Dollar = "USD";
    public const double RateLimit = 10_000_000;
    public static bool IsCurrency(string text) => text.Length == 3 && text.All(char.IsAsciiLetterUpper);
    public static bool FitsRate(double rate) => rate is > 0 and < RateLimit;
    public bool IsInDollars => Currency == Dollar;
    /// A cost in the chosen currency.
    public double Convert(double dollars) => IsInDollars ? dollars : dollars * Rate;

    /// The number of models whose price the person changed.
    public int Changes => Prices.Keys.Union(SameAs.Keys).Count();

    private static string PathIn(string root) => Path.Combine(root, "tokens.json");

    public static TokenChoices Load(string root)
    {
        try
        {
            var text = Files.ReadIfThere(PathIn(root), new UTF8Encoding(false, throwOnInvalidBytes: true)) ?? throw new FileNotFoundException();
            var saved = JsonSerializer.Deserialize<TokenChoices>(text, Json);
            if (saved is not { Prices: not null, SameAs: not null, Places: not null } || saved.Prices.Values.Any(p => p is not { IsUsable: true }) || saved.SameAs.Values.Any(n => n is null)
                || !saved.Places.All(TokenPlaces.IsUsable) || saved.Currency is null || !IsCurrency(saved.Currency) || !FitsRate(saved.Rate)
                || saved.Budget is { } budget && (budget.Currency is null || !IsCurrency(budget.Currency) || !FitsBudget(budget.Amount)) || saved.Hours is { IsUsable: false }) throw new JsonException();
            // It can be edited by hand.
            return saved with
            {
                Prices = saved.Prices.ToDictionary(p => Core.Prices.Name(p.Key), p => p.Value),
                SameAs = saved.SameAs.ToDictionary(s => Core.Prices.Name(s.Key), s => Core.Prices.Name(s.Value)),
            };
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return new(); }
        catch (Exception e) when (e is JsonException or NotSupportedException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"{PathIn(root)} can't be read. It holds the prices, currency, budget and folders you chose and whether tokens are counted, so fix it or move it aside."));
        }
    }

    /// Changes what is in the file now, which may have been edited by hand since it was last read. Refuses to replace a file that can't be read.
    public static TokenChoices Change(string root, Func<TokenChoices, TokenChoices> change)
    {
        var changed = change(Load(root));
        Files.WriteAtomic(PathIn(root), JsonSerializer.Serialize(changed, Json));
        return changed;
    }
}
