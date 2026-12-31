using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OmniGraft.Core;

/// <summary>Settings and rules of a coding tool under a name, to use for another account. Values has only those that are set.</summary>
public sealed record SettingSet(string Name, string App, IReadOnlyDictionary<string, string> Values, PermissionRules Rules)
{
    public const int LongestName = 60;
}

/// <summary>Everything in setting-sets.json.</summary>
public sealed record SettingSetBook
{
    public IReadOnlyList<SettingSet> Sets { get; init; } = [];
    /// What a newer version saves here.
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; init; }

    public IReadOnlyList<SettingSet> Of(Provider app) => [.. Sets.Where(s => s.App == Providers.Key(app)).OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)];
    /// One with the same name and app gives way.
    public SettingSetBook With(SettingSet its) => Without(its) with { Sets = [.. Without(its).Sets, its] };
    public SettingSetBook Without(SettingSet its) => this with { Sets = [.. Sets.Where(s => s.App != its.App || !s.Name.Equals(its.Name, StringComparison.OrdinalIgnoreCase))] };
}

/// <summary>The saved sets, in setting-sets.json beside accounts.json.</summary>
public sealed class SettingSets(string root)
{
    public const string FileName = "setting-sets.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly Lock gate = new();
    private string Place => Path.Combine(root, FileName);

    public SettingSetBook Load() { lock (gate) return Read(); }

    public SettingSetBook Change(Func<SettingSetBook, SettingSetBook> change)
    {
        lock (gate)
        {
            var next = change(Read());
            try { Files.WriteAtomic(Place, JsonSerializer.Serialize(next, Json)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of("The saved sets couldn’t be saved.") + " " + e.Message); }
            return next;
        }
    }

    private SettingSetBook Read()
    {
        try
        {
            if (Files.ReadIfThere(Place, new UTF8Encoding(false, throwOnInvalidBytes: true)) is not { } text) return new();
            var book = JsonSerializer.Deserialize<SettingSetBook>(text, Json);
            return book is { Sets: not null } && book.Sets.All(s => s is { Name.Length: > 0, App: not null, Values: not null, Rules: { Allow: not null, Ask: not null, Deny: not null } } && s.Values.Values.All(v => v is not null)
                && s.Rules.Allow.Concat(s.Rules.Ask).Concat(s.Rules.Deny).All(r => r is not null)) ? book : throw new JsonException();
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"{Place} can’t be read, so nothing was changed. Fix it or move it aside."));
        }
    }
}
