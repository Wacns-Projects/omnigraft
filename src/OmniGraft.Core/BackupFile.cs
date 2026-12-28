using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OmniGraft.Core;

/// <summary>An account in a backup: what the person made of it, and what its folder was called. Never a sign-in, and never a path.</summary>
public sealed record BackupAccount
{
    public required Provider App { get; init; }
    /// The one of AccountFile, or "default" for the app's own account.
    public required string Id { get; init; }
    public required string Name { get; init; }
    /// Under profiles, when OmniGraft made it. One word, so that a file can't lead anywhere else.
    public string? Folder { get; init; }
    public DateTimeOffset Created { get; init; }
    /// Its folder belongs to another tool.
    public bool IsElsewhere { get; init; }
    public bool IsFromFile { get; init; }
    public bool? NameFromEmail { get; init; }
    public string? Group { get; init; }
    public string? MoreTags { get; init; }
    public string? Note { get; init; }
    public string? Initials { get; init; }
    public string? Colour { get; init; }
    public bool Paused { get; init; }
    public string? ReadFrom { get; init; }
    public bool IsDefault => Id == Account.DefaultName;
}

/// <summary>The choices in Settings and the list of accounts at one time. Accounts is null when the list couldn't be read then.</summary>
public sealed record Backup(DateTimeOffset Made, JsonObject Settings, IReadOnlyList<BackupAccount>? Accounts);

/// <summary>A backup as a file. It is read as if it came from anyone: every part is checked, and what isn't known is passed over.</summary>
public static class BackupFile
{
    public const string Ending = ".omnigraft-backup";
    private const string Format = "omnigraft-backup";
    private const int Version = 1, MostAccounts = 200;
    public const int Longest = 1 << 20;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static void Save(string file, Backup backup)
    {
        var bytes = Bytes(backup);
        try { Files.WriteAtomic(Files.Full(file), bytes, isChecked: true); }
        catch (InvalidDataException) { throw new GraftException(Phrase.Of("The backup couldn’t be read back as it was written, so none was saved. Choose another folder.")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { throw new GraftException(Phrase.Of("The backup couldn’t be saved there. Choose another folder or name.")); }
    }

    private static byte[] Bytes(Backup backup)
    {
        var bytes = Encoding.UTF8.GetBytes(ToJson(backup).ToJsonString(Json));
        if (bytes.Length > Longest || backup.Accounts?.Count > MostAccounts) throw new GraftException(Phrase.Of("There is too much for one backup, so none was made."));
        Check(() => Of(StrictJson.Parse(bytes)), backup);
        return bytes;
    }

    /// As ToJson, for a file of ours. Whatever couldn't be read again would be found out only when it is needed.
    public static JsonObject ToOwnJson(Backup backup)
    {
        var saved = ToJson(backup);
        Check(() => Of(saved, isOwn: true), backup);
        return saved;
    }

    private static void Check(Func<Backup> read, Backup backup)
    {
        try { if (read().Accounts?.Count == backup.Accounts?.Count) return; }
        catch (Exception e) when (e is GraftException || StrictJson.IsDamage(e)) { }
        throw new GraftException(Phrase.Of("The backup couldn’t be made in a way that it can be read again, so none was saved."));
    }

    public static Backup Read(string file)
    {
        try { return Of(StrictJson.Read(Files.Full(file), Longest)); }
        catch (Exception e) when (StrictJson.IsDamage(e)) { throw new GraftException(Phrase.Of("This isn’t a backup from OmniGraft, or it is damaged. Nothing was changed.")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { throw new GraftException(Phrase.Of("The backup couldn’t be opened. Nothing was changed.")); }
    }

    /// One that is inside another file of ours. It is checked just the same.
    /// <param name="isOwn">Whether it was made here for an undo, and so has every character as it was.</param>
    public static Backup Of(JsonObject saved, bool isOwn = false)
    {
        try { return Of(StrictJson.Parse(Encoding.UTF8.GetBytes(saved.ToJsonString())), isOwn); }
        catch (Exception e) when (StrictJson.IsDamage(e)) { throw new GraftException(Phrase.Of("The backup is damaged. Nothing was changed.")); }
    }

    /// Whether a new backup would say nothing new.
    public static bool HaveSame(Backup a, Backup b) => JsonNode.DeepEquals(ToJson(a with { Made = default }), ToJson(b with { Made = default }));

    public static JsonObject ToJson(Backup backup)
    {
        var all = new JsonObject { ["format"] = Format, ["version"] = Version, ["made"] = Time(backup.Made), ["settings"] = backup.Settings.DeepClone() };
        if (backup.Accounts is { } accounts) all["accounts"] = new JsonArray([.. accounts.Select(a => (JsonNode)ToJson(a))]);
        return all;
    }

    private static JsonObject ToJson(BackupAccount account)
    {
        // The same as in a file with accounts.
        var entry = AccountFile.Entry(new()
        {
            Provider = account.App, Name = account.Name, Group = account.Group, MoreTags = account.MoreTags, Note = account.Note,
            Initials = account.Initials, Colour = account.Colour, NameFromEmail = account.NameFromEmail, ReadFrom = account.ReadFrom,
        });
        entry["id"] = account.Id;
        if (account.IsDefault) return Add(entry, "paused", account.Paused);
        entry["created"] = Time(account.Created);
        if (account.Folder is not null) entry["folder"] = account.Folder;
        return Add(Add(Add(entry, "paused", account.Paused), "elsewhere", account.IsElsewhere), "fromFile", account.IsFromFile);
        static JsonObject Add(JsonObject entry, string name, bool value) { if (value) entry[name] = true; return entry; }
    }

    private static string Time(DateTimeOffset time) => time.ToString("O", CultureInfo.InvariantCulture);
    private static DateTimeOffset TimeIn(JsonElement? value) =>
        DateTimeOffset.TryParseExact(value.Text(), "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : throw new FormatException();

    internal static Backup Of(JsonElement root, bool isOwn = false)
    {
        if (root.Field("format").Text() != Format || root.Field("version") is not { ValueKind: JsonValueKind.Number } number || !number.TryGetInt32(out var version) || version < 1) throw new FormatException();
        if (version > Version) throw new GraftException(Phrase.Of("This backup was made by a newer OmniGraft. Update OmniGraft first, then restore it. Nothing was changed."));
        if (root.Field("settings") is not { ValueKind: JsonValueKind.Object } settings) throw new FormatException();
        List<BackupAccount>? accounts = null;
        if (root.Field("accounts") is { } list)
        {
            if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > MostAccounts) throw new FormatException();
            accounts = [];
            foreach (var entry in list.EnumerateArray())
                // An app that only a newer version knows costs only its own accounts.
                if (Enum.GetValues<Provider>().Cast<Provider?>().FirstOrDefault(p => Providers.Key(p!.Value) == entry.Field("app").Text()) is { } app) accounts.Add(One(entry, app, accounts, isOwn));
        }
        return new(TimeIn(root.Field("made")), JsonObject.Create(settings)!, accounts);
    }

    private static BackupAccount One(JsonElement entry, Provider app, List<BackupAccount> before, bool isOwn)
    {
        var (id, name, folder) = (entry.Field("id").Text(), entry.Field("name").Text(), entry.Field("folder").Text());
        var isDefault = id == Account.DefaultName;
        if (id is null || !isDefault && !AccountFile.IsId(id) || name is null || !isDefault && !AccountStore.IsName(name) || folder is not null && !AccountStore.IsFolderName(folder)) throw new FormatException();
        if (before.Any(a => a.App == app && (a.Id == id || a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))) throw new FormatException();
        string Plain(string? text) => isOwn ? text ?? "" : AccountFile.Plain(text ?? "");
        string? Tidy(string field, int longest) => AccountStore.Tidy(Plain(entry.Field(field).Text()), longest);
        bool Is(string field) => entry.Field(field) is { ValueKind: JsonValueKind.True };
        var group = Tidy("group", ChatNote.LongestTag);
        return new()
        {
            App = app, Id = id, Name = isDefault ? Account.DefaultName : name, Folder = isDefault ? null : folder, Created = isDefault ? default : TimeIn(entry.Field("created")),
            IsElsewhere = Is("elsewhere"), IsFromFile = Is("fromFile"), Paused = Is("paused"),
            NameFromEmail = entry.Field("nameFromEmail") switch { { ValueKind: JsonValueKind.True } => true, { ValueKind: JsonValueKind.False } => false, _ => null },
            Group = group, MoreTags = AccountTags.Join(group, entry.Field("tags").Items().Select(t => Plain(((JsonElement?)t).Text()))), Note = Tidy("note", AccountStore.LongestNote),
            Initials = AccountMarks.Initials(entry.Field("initials").Text()), Colour = AccountMarks.Colour(entry.Field("colour").Text()),
            ReadFrom = app == Provider.Claude ? LimitSource.Known(entry.Field("readFrom").Text()) : null,
        };
    }
}
