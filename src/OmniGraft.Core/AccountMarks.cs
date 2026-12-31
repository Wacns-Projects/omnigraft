using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OmniGraft.Core;

/// <summary>The initials, the colour and the picture that the person chose for an account. They are in marks.json, as an older version would drop them from accounts.json
/// with its next change. That version leaves this file alone.</summary>
public static class AccountMarks
{
    private sealed record Entry(string App, string Folder, DateTimeOffset Created, string? Initials, string? Colour)
    {
        /// The name of the file, without its folder.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Picture { get; init; }
        /// What a newer version saves here.
        [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; init; }
    }
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// Words and not numbers, so that one more in a newer version changes none of those saved.
    public static IReadOnlyList<string> Colours { get; } = [Ochre, Green, Teal, Blue, Violet, Pink];
    /// As they are saved. What a person reads is AccountMark's.
    public const string Ochre = nameof(Ochre), Green = nameof(Green), Teal = nameof(Teal), Blue = nameof(Blue), Violet = nameof(Violet), Pink = nameof(Pink);
    public static string? Colour(string? name) => Colours.FirstOrDefault(c => c.Equals(name, StringComparison.OrdinalIgnoreCase));

    private const int MostSigns = 2;
    /// A sign can have any number of accents. This is enough for a family of four as one emoji.
    private const int LongestSign = 32;

    /// The first two signs as a person sees them, so that no emoji or accent is cut in half. Null when nothing can be shown.
    public static string? Initials(string? text)
    {
        var signs = StringInfo.GetTextElementEnumerator(string.Concat(AccountFile.Plain(text ?? "").Where(c => !char.IsWhiteSpace(c))));
        var (its, count) = ("", 0);
        while (count < MostSigns && signs.MoveNext())
        {
            var sign = signs.GetTextElement();
            // An accent or a joiner alone can't be seen.
            if (sign.Length > LongestSign || sign.EnumerateRunes().All(r => r == Rune.ReplacementChar || Rune.GetUnicodeCategory(r) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.Format)) continue;
            (its, count) = (its + sign, count + 1);
        }
        return count == 0 ? null : its;
    }

    private static string FileIn(string root) => Path.Combine(root, "marks.json");
    // With the date, or a new account in the folder of a removed one would get its mark.
    private static string KeyOf(string app, string folder, DateTimeOffset created) => $"{app}|{folder.ToUpperInvariant()}|{created.UtcTicks}";
    private static string KeyOf(Account account) => KeyOf(Providers.Key(account.Provider), account.DataDir ?? "", account.Created);

    private static Dictionary<string, Entry> Read(string root)
    {
        if (!File.Exists(FileIn(root))) return [];
        var text = Files.Retry(() => File.ReadAllText(FileIn(root), new UTF8Encoding(false, throwOnInvalidBytes: true)));
        return In(text);
    }

    /// Throws when it isn't what is saved here.
    internal static void Check(string text) => In(text);

    private static Dictionary<string, Entry> In(string text)
    {
        var all = JsonSerializer.Deserialize<List<Entry>>(text, Json) ?? throw new JsonException();
        if (all.Any(e => e is not { App: not null, Folder: not null })) throw new JsonException();
        return all.DistinctBy(e => KeyOf(e.App, e.Folder, e.Created)).ToDictionary(e => KeyOf(e.App, e.Folder, e.Created));
    }

    private static bool IsUnreadable(Exception e) => e is IOException or UnauthorizedAccessException or JsonException or DecoderFallbackException;

    /// Marks that can't be read must not hide the accounts, so then there are none.
    internal static IReadOnlyList<Account> AddTo(IReadOnlyList<Account> accounts, string root)
    {
        try { return Read(root) is { Count: > 0 } all ? accounts.Select(a => all.TryGetValue(KeyOf(a), out var its) ? a with { Initials = Initials(its.Initials), Colour = Colour(its.Colour), Picture = AccountPictures.PathOf(root, its.Picture) } : a).ToList() : accounts; }
        catch (Exception e) when (IsUnreadable(e)) { return accounts; }
    }

    /// Writes only what a change made different, so that marks which couldn't be read a moment ago aren't lost by it.
    /// Hands back what puts the file back as it was, for when the list that belongs to it can't be saved.
    internal static Action? Save(IReadOnlyList<Account> before, IReadOnlyList<Account> after, string root)
    {
        var old = before.DistinctBy(KeyOf).ToDictionary(KeyOf);
        static bool IsMarked(Account? a) => a is not null && (a.Initials ?? a.Colour ?? a.Picture) is not null;
        var changed = after.Where(a => old.GetValueOrDefault(KeyOf(a)) is var was && (a.Initials, a.Colour, a.Picture) != (was?.Initials, was?.Colour, was?.Picture)).ToList();
        var gone = old.Where(o => IsMarked(o.Value)).Select(o => o.Key).Except(after.Select(KeyOf)).ToList();
        if (changed.Count + gone.Count == 0) return null;
        Dictionary<string, Entry> all;
        byte[]? bytes;
        var file = FileIn(root);
        try { (all, bytes) = (Read(root), File.Exists(file) ? Files.Retry(() => File.ReadAllBytes(file)) : null); }
        catch (Exception e) when (IsUnreadable(e)) { throw new GraftException(Phrase.Of($"{file} can't be read. It holds initials and colours, so fix it or move it aside.")); }
        foreach (var key in gone) all.Remove(key);
        foreach (var account in changed)
        {
            var (key, was) = (KeyOf(account), old.GetValueOrDefault(KeyOf(account)));
            var entry = all.GetValueOrDefault(key) ?? new(Providers.Key(account.Provider), account.DataDir ?? "", account.Created, null, null);
            // Only what differs, as a newer version can have saved a colour that isn't known here.
            if (account.Initials != was?.Initials) entry = entry with { Initials = account.Initials };
            if (account.Colour != was?.Colour) entry = entry with { Colour = account.Colour };
            if (account.Picture != was?.Picture) entry = entry with { Picture = Path.GetFileName(account.Picture) };
            if (entry is { Initials: null, Colour: null, Picture: null, More: null or { Count: 0 } }) all.Remove(key);
            else all[key] = entry;
        }
        Files.WriteAtomic(file, JsonSerializer.Serialize(all.Values.ToList(), Json));
        return () => { if (bytes is null) Files.Retry(() => { File.Delete(file); return true; }); else Files.WriteAtomic(file, bytes); };
    }
}
