using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OmniGraft.Core;

[JsonConverter(typeof(JsonStringEnumConverter<Every>))]
public enum Every { Month, Year }

/// <summary>The account a subscription is for. Key is as in limits.json. The same folder can be added again as another
/// account, which only Created tells.</summary>
public sealed record AccountLink(string Key, DateTimeOffset Created);

/// <summary>A plan the person typed in. Next is a day it renews, or the day it ends when it doesn't renew.</summary>
public sealed record Subscription(Guid Id, string Name, Money? Price, Every Every, DateOnly Next, bool Renews = true)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public AccountLink? Account { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Note { get; init; }

    /// The days it renews from one day to another, both included, or the day it ends.
    public IEnumerable<DateOnly> Days(DateOnly from, DateOnly to)
    {
        var step = Every == Every.Year ? 12 : 1;
        // Always counted from the first day, or the 31st would stay on the 28th after a February.
        for (var n = Renews && Next < from ? ((from.Year - Next.Year) * 12 + from.Month - Next.Month) / step : 0; ; n++)
        {
            var day = Next.AddMonths(n * step);
            if (day > to) yield break;
            if (day >= from) yield return day;
            if (!Renews) yield break;
        }
    }

    /// The next day it renews, which can be today. One that doesn't renew stays on the day it ends.
    public DateOnly NextFrom(DateOnly today) => Renews ? Days(today, DateOnly.MaxValue).First() : Next;
    public bool HasEnded(DateOnly today) => !Renews && Next < today;
}

/// <summary>The person's own list of subscriptions, in subscriptions.json beside accounts.json. Nothing in it comes from a service.</summary>
public sealed class Subscriptions(string root)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly Lock gate = new();
    private string Place => Path.Combine(root, "subscriptions.json");

    /// Nobody can make this list again but the person, so one that can't be read is an error and not an empty list.
    public IReadOnlyList<Subscription> Load()
    {
        try
        {
            lock (gate)
            {
                var text = Files.Retry(() => File.ReadAllText(Place, new UTF8Encoding(false, throwOnInvalidBytes: true)));
                var list = JsonSerializer.Deserialize<List<Subscription>>(text, Json);
                return list is not null && list.All(IsUsable) && list.DistinctBy(s => s.Id).Count() == list.Count ? list : throw new JsonException();
            }
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return []; }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"{Place} can't be read, so nothing was changed. Fix it or move it aside."));
        }
    }

    private static bool IsUsable(Subscription? s) =>
        s is { Name.Length: > 0, Next.Year: >= 1900 } && s.Id != Guid.Empty && Enum.IsDefined(s.Every) && s.Account is null or { Key: not null }
        && s.Price is null or { Amount: >= 0 and <= MostExpensive, Currency.Length: 3 };

    public const decimal MostExpensive = 1_000_000;

    public void Save(IReadOnlyList<Subscription> list)
    {
        lock (gate)
        {
            // Never written over one that can't be read.
            Load();
            try { Files.WriteAtomic(Place, JsonSerializer.Serialize(list, Json)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of("The list of subscriptions couldn't be saved.") + " " + e.Message); }
        }
    }

    /// What those that go on cost in a year, for each currency.
    public static IReadOnlyList<Money> Yearly(IEnumerable<Subscription> list) =>
        list.Where(s => s is { Renews: true, Price: not null }).GroupBy(s => s.Price!.Currency)
            .Select(c => new Money(c.Sum(s => s.Price!.Amount * (s.Every == Every.Month ? 12 : 1)), c.Key)).OrderBy(m => m.Currency, StringComparer.Ordinal).ToList();
}
