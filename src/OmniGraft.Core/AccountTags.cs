using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>The tags of accounts. The first one is what was the group before 0.7, and stays in Account.Group, where older versions
/// and exported files have it. The others are in tags.json, as an older version would drop them from accounts.json with its next change.</summary>
public static class AccountTags
{
    private sealed record Entry(string App, string Folder, DateTimeOffset Created, IReadOnlyList<string> Tags);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private const string Separators = ",;\n";
    /// Whether two tags are the same doesn't depend on the language of the PC.
    public static StringComparer Same => StringComparer.OrdinalIgnoreCase;

    internal static IReadOnlyList<string> Of(string? first, string? more) =>
        [.. new[] { first ?? "" }.Concat((more ?? "").Split('\n')).Where(t => t.Length > 0).Distinct(Same)];

    /// One on each line, without the first one, or null.
    public static string? Join(string? first, IEnumerable<string> more)
    {
        var tidy = more.Select(t => AccountStore.Tidy(t, ChatNote.LongestTag)).OfType<string>().Distinct(Same)
            .Where(t => !Same.Equals(t, first)).Take(ChatNote.MostTags - 1).ToList();
        return tidy.Count == 0 ? null : string.Join('\n', tidy);
    }

    /// Tags as they are typed, with commas between them, in that order. Those of the account and other known ones stay whole, whatever is in them.
    /// The account's own come first, each once and best in their order, as “A, B” can be two of them and also one tag of another account.
    public static IReadOnlyList<string> In(string text, IReadOnlyList<string> own, IReadOnlyList<string> known, int most = ChatNote.MostTags)
    {
        var (found, left, next) = (new List<string>(), own.ToList(), 0);
        known = [.. known.OrderByDescending(t => t.Length)];
        for (var rest = text.TrimStart(); rest.Length > 0;)
        {
            var mine = left.Skip(next).Take(1).Concat(left.OrderByDescending(t => t.Length)).FirstOrDefault(Begins);
            if (mine is not null) left.RemoveAt(next = left.IndexOf(mine));
            var length = (mine ?? known.FirstOrDefault(Begins))?.Length ?? 0;
            var end = rest.IndexOfAny([.. Separators], length);
            if (length > 0) found.Add(rest[..length]);
            else if (AccountStore.Tidy((end < 0 ? rest : rest[..end]).Trim().TrimStart('#'), ChatNote.LongestTag) is { } typed) found.Add(typed);
            bool Begins(string tag) => rest.StartsWith(tag, StringComparison.OrdinalIgnoreCase) && rest[tag.Length..].TrimStart(' ') is var after && (after.Length == 0 || Separators.Contains(after[0]));
            rest = end < 0 ? "" : rest[(end + 1)..].TrimStart();
        }
        return found.Distinct(Same).Take(most).ToList();
    }

    private static string FileIn(string root) => Path.Combine(root, "tags.json");
    // With the date, or a new account in the folder of a removed one would get its tags.
    private static string KeyOf(string app, string folder, DateTimeOffset created) => $"{app}|{folder.ToUpperInvariant()}|{created.UtcTicks}";
    private static string KeyOf(Account account) => KeyOf(Providers.Key(account.Provider), account.DataDir ?? "", account.Created);

    /// By KeyOf.
    private static Dictionary<string, Entry> Read(string root)
    {
        if (Files.ReadIfThere(FileIn(root), new UTF8Encoding(false, throwOnInvalidBytes: true)) is not { } text) return [];
        return In(text);
    }

    /// Throws when it isn't what is saved here.
    internal static void Check(string text) => In(text);

    private static Dictionary<string, Entry> In(string text)
    {
        var all = JsonSerializer.Deserialize<List<Entry>>(text, Json) ?? throw new JsonException();
        if (all.Any(e => e is not { App: not null, Folder: not null, Tags: not null })) throw new JsonException();
        return all.DistinctBy(e => KeyOf(e.App, e.Folder, e.Created)).ToDictionary(e => KeyOf(e.App, e.Folder, e.Created));
    }

    /// Tags that can't be read must not hide the accounts, so then there are none.
    internal static IReadOnlyList<Account> AddTo(IReadOnlyList<Account> accounts, string root)
    {
        try { return Read(root) is { Count: > 0 } all ? accounts.Select(a => all.TryGetValue(KeyOf(a), out var its) ? a with { MoreTags = Join(null, its.Tags) } : a).ToList() : accounts; }
        catch (Exception e) when (IsUnreadable(e)) { return accounts; }
    }

    /// All tags of an account as it is saved now. Unlike AddTo, it says so when they can't be read.
    internal static IReadOnlyList<string> Of(Account account, string root)
    {
        try { return Of(account.Group, Read(root).TryGetValue(KeyOf(account), out var its) ? Join(null, its.Tags) : null); }
        catch (Exception e) when (IsUnreadable(e)) { throw new GraftException(Phrase.Of($"Tags can’t be changed now, as {FileIn(root)} can’t be read. Fix it or move it aside. Everything else here can be saved.")); }
    }

    private static bool IsUnreadable(Exception e) => e is IOException or UnauthorizedAccessException or JsonException or DecoderFallbackException;

    /// Writes only what a change made different, so that tags which couldn't be read a moment ago aren't lost by it.
    /// Hands back what puts the file back as it was, for when the list that belongs to it can't be saved.
    internal static Action? Save(IReadOnlyList<Account> before, IReadOnlyList<Account> after, string root)
    {
        var old = before.DistinctBy(KeyOf).ToDictionary(KeyOf, a => a.MoreTags);
        var changed = after.Where(a => a.MoreTags != old.GetValueOrDefault(KeyOf(a))).ToList();
        var gone = old.Where(o => o.Value is not null).Select(o => o.Key).Except(after.Select(KeyOf)).ToList();
        if (changed.Count + gone.Count == 0) return null;
        Dictionary<string, Entry> all;
        byte[]? was;
        var file = FileIn(root);
        try { (all, was) = (Read(root), File.Exists(file) ? Files.Retry(() => File.ReadAllBytes(file)) : null); }
        catch (Exception e) when (IsUnreadable(e)) { throw new GraftException(Phrase.Of($"{FileIn(root)} can't be read, so nothing was changed. Fix it or move it aside.")); }
        foreach (var key in gone) all.Remove(key);
        foreach (var account in changed)
            if (account.MoreTags is { } more) all[KeyOf(account)] = new(Providers.Key(account.Provider), account.DataDir ?? "", account.Created, more.Split('\n'));
            else all.Remove(KeyOf(account));
        Files.WriteAtomic(file, JsonSerializer.Serialize(all.Values.ToList(), Json));
        return () => { if (was is null) Files.Retry(() => { File.Delete(file); return true; }); else Files.WriteAtomic(file, was); };
    }
}
