using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What is in the folder now.</summary>
/// <param name="NotYet">Files that can't be opened now, such as those that the cloud program hasn't brought to this PC.</param>
internal sealed record SyncRead(bool IsThere, IReadOnlyList<SyncFile> Files, int NotYet = 0)
{
    /// The PCs whose files aren't whole, or not from OmniGraft. They are left out until they can be read. This PC's own isn't among them, as it is written anew.
    public IReadOnlyList<string> Damaged { get; init; } = [];
    /// Those whose files only a newer version can read.
    public IReadOnlyList<string> Newer { get; init; } = [];
    /// Nobody knows now what this PC's own file has.
    public bool IsOwnUnclear { get; init; }
}

internal interface ISettingsSync
{
    SyncState Load();
    void Save(SyncState state);
    /// Why the folder can't be used, or null.
    string? Refuses(string folder);
    /// Can take long, as Windows may ask the cloud program for a file first.
    SyncRead Read(string folder, string own);
    void Write(string folder, SyncFile file);
    /// Only this PC's own file.
    void Remove(string folder, SyncState state);
    /// The storage service that this folder is a copy of, or null for a folder of this PC.
    string? Named(string folder) => null;
    /// Sets up a folder at a storage service and hands back the one here that stands for it.
    string Connect(string address, string user, string password, string? region) => throw new GraftException(Phrase.Of("The demo changes nothing on this PC."));
    /// The person agreed to this folder. Hands back the one to use from now on, and forgets another service that was only typed. "" when nothing was agreed to.
    string Keep(string folder) => folder;
}

/// <summary>The note about it in OmniGraft's folder, and the files in the folder that the person chose. Each PC writes only its own file, so no two ever write the same one, and copies that a cloud program makes
/// of a file are nobody's. OmniGraft sends nothing: whatever keeps that folder the same on several PCs does.</summary>
internal sealed partial class SyncFiles(AccountStore store) : ISettingsSync
{
    public const string FolderName = "OmniGraft settings", OwnName = AccountStore.SyncNote, Format = "omnigraft-settings";
    public const int Version = 1, Longest = 1 << 19, Most = 50;

    [GeneratedRegex(@"^pc-([0-9a-f]{32})\.json\z")] private static partial Regex Name();
    [GeneratedRegex(@"^[0-9a-f]{32}\z")] private static partial Regex Id();
    [GeneratedRegex(@"^pc-([0-9a-f]{32})\.json\.[0-9a-f]{32}\.tmp\z")] private static partial Regex Unfinished();
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9]{0,63}\z")] private static partial Regex Word();

    private string OwnFile => Path.Combine(store.Root, OwnName);
    /// Whoever chooses the folder inside means the same one.
    public static string PlaceIn(string folder) => Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)).Equals(FolderName, StringComparison.OrdinalIgnoreCase) ? folder : Path.Combine(folder, FolderName);
    public static string FileIn(string folder, string id) => Path.Combine(PlaceIn(folder), $"pc-{id}.json");

    public SyncState Load()
    {
        if (!File.Exists(OwnFile)) return new();
        try
        {
            var its = StrictJson.Read(OwnFile, Longest * 4).Deserialize<SyncState>() ?? throw new JsonException();
            if (its.On && !(Id().IsMatch(its.Id ?? "") && Path.IsPathFullyQualified(its.Folder ?? "")) || its.Folder is null || its.Groups is null || its.Active is null || its.Mark is null || its.Pending is null || its.Known is null || its.Without is null || its.Command is null || its.Said is null
                || its.Entries?.Values.Any(e => e?.Value is null || e.By is null || e.Over is null || e.Before is null) != false || its.Taken?.Values.Any(t => t?.Was is null) != false) throw new JsonException();
            // An update can have changed the form of a value, which is no change of the person.
            return its with { Entries = its.Entries.ToDictionary(e => e.Key, e => e.Value with { Value = Formed(e.Key, e.Value.Value) }) };
        }
        catch (Exception e) when (StrictJson.IsDamage(e) || e is NotSupportedException or ArgumentException) { return new() { WasDamaged = true }; }
    }

    private static JsonNode Formed(string property, JsonNode value)
    {
        using var its = JsonDocument.Parse(value.ToJsonString());
        return SyncGroups.Read(property, its.RootElement) ?? value;
    }

    /// Before the settings of this PC are reset or restored at a start. That is done to this PC alone, so it neither goes to the others nor is it undone by what they have. Says what this did, or "".
    public string Stop()
    {
        var its = Load();
        if (!its.On && !its.FellBack) return "";
        if (its.On) Save(SyncMerge.Off(its) with { FellBack = true });
        return " " + Phrase.Of("Keeping settings the same on several PCs is off on this PC now, and the others keep theirs.");
    }

    public void Save(SyncState state) => Files.WriteAtomic(OwnFile, JsonSerializer.Serialize(state));

    public string? Refuses(string folder)
    {
        if (!Path.IsPathFullyQualified(folder)) return Phrase.Of("Choose a folder on this PC.");
        if (!Directory.Exists(folder)) return Phrase.Of("This folder can’t be opened now. Choose another one, or try again later.");
        var apart = Enum.GetValues<Provider>().Select(Account.Default).Concat(store.Saved()).SelectMany(a => new[] { a.DataDir, a.HomeDir }).OfType<string>().Append(store.Root);
        var real = Files.Real(folder);
        return apart.Select(TokenPlaces.Real).Any(a => Files.Same(real, a) || Files.IsInside(real, a)) ? Phrase.Of("This folder belongs to OmniGraft or to one of your accounts. Choose one that your cloud program looks after.") : null;
    }

    public SyncRead Read(string folder, string own)
    {
        if (!Directory.Exists(folder)) return new(false, []);
        var place = PlaceIn(folder);
        if (!Directory.Exists(place)) return new(true, []);
        var (files, notYet, damaged, newer, isOwnUnclear) = (new List<SyncFile>(), 0, new List<string>(), new List<string>(), false);
        FileInfo[] all;
        try { all = [.. new DirectoryInfo(place).EnumerateFiles("pc-*.json").Where(f => Name().IsMatch(f.Name)).OrderByDescending(f => f.Name == $"pc-{own}.json").ThenByDescending(f => f.LastWriteTimeUtc).Take(Most)]; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(false, []); }
        foreach (var file in all)
        {
            var id = Name().Match(file.Name).Groups[1].Value;
            try { files.Add(Parse(id, StrictJson.Read(file.FullName, Longest, waits: false))); }
            catch (NewerException) { newer.Add(id); isOwnUnclear |= id == own; }
            catch (Exception e) when (StrictJson.IsDamage(e)) { if (id != own) damaged.Add(id); }
            // One that went away meanwhile is no file any more.
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
            // OneDrive and others say so when they can't bring it now.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { notYet++; isOwnUnclear |= id == own; }
        }
        return new(true, files, notYet) { Damaged = damaged, Newer = newer, IsOwnUnclear = isOwnUnclear };
    }

    private sealed class NewerException : Exception;

    /// Anybody can have written it. One entry that is wrong is left out and costs none of the others.
    private static SyncFile Parse(string id, JsonElement its)
    {
        if (its.ValueKind != JsonValueKind.Object || new[] { "format", "version", "mark", "settings" }.Any(n => !its.TryGetProperty(n, out _))) throw new JsonException();
        if (its.GetProperty("format").GetString() != Format) throw new JsonException();
        if (its.GetProperty("version").GetInt32() is var version && version > Version) throw new NewerException();
        if (version != Version || its.GetProperty("mark").GetString() is not { } mark || !Id().IsMatch(mark)) throw new JsonException();
        var entries = new Dictionary<string, SyncEntry>();
        foreach (var one in its.GetProperty("settings").EnumerateObject())
        {
            try { if (Word().IsMatch(one.Name) && Entry(one.Name, one.Value) is { } entry) entries[one.Name] = entry; }
            catch (Exception e) when (StrictJson.IsDamage(e)) { }
        }
        return new(id, mark, entries);
    }

    /// Whether its time can be right is asked where the clock is.
    private static SyncEntry? Entry(string property, JsonElement its)
    {
        if (its.ValueKind != JsonValueKind.Object || !its.TryGetProperty("value", out var value) || SyncGroups.Read(property, value) is not { } node || !its.TryGetProperty("at", out var at) || Time(at) is not { } time) return null;
        if (!its.TryGetProperty("by", out var who) || who.ValueKind != JsonValueKind.String || who.GetString() is not { } by || !Id().IsMatch(by)) return null;
        if (!its.TryGetProperty("over", out var over) || over.ValueKind != JsonValueKind.Object) return null;
        var before = new Dictionary<string, long>();
        foreach (var one in over.EnumerateObject())
            if (before.Count < Most && Id().IsMatch(one.Name) && Time(one.Value) is { } then) before[one.Name] = then; else return null;
        return new(node, time, by) { Over = before };
        static long? Time(JsonElement its) => its.ValueKind == JsonValueKind.Number && its.TryGetInt64(out var number) && number > 0 ? number : null;
    }

    /// Only the folder inside is made. A chosen folder that is gone can be a drive that isn't connected.
    public void Write(string folder, SyncFile file)
    {
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException();
        var settings = new JsonObject(file.Entries.Select(e => KeyValuePair.Create(e.Key, (JsonNode?)new JsonObject { ["value"] = e.Value.Value.DeepClone(), ["at"] = e.Value.At, ["by"] = e.Value.By,
            ["over"] = new JsonObject(e.Value.Over.Select(o => KeyValuePair.Create(o.Key, (JsonNode?)o.Value))) })));
        var text = new JsonObject { ["format"] = Format, ["version"] = Version, ["mark"] = file.Mark, ["settings"] = settings }.ToJsonString(new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        if (Encoding.UTF8.GetByteCount(text) > Longest) throw new GraftException(Phrase.Of("The settings are too long for the file."));
        Files.WriteAtomic(FileIn(folder, file.Id), text);
        // A PC with a copy of OmniGraft's folder writes under the same name, maybe now.
        RemoveUnfinished(folder, file.Id, DateTime.UtcNow.AddDays(-1));
    }

    /// What a power cut left of this PC's file while it was written.
    private static void RemoveUnfinished(string folder, string id, DateTime before)
    {
        try
        {
            foreach (var file in new DirectoryInfo(PlaceIn(folder)).EnumerateFiles($"pc-{id}.json.*.tmp").Where(f => Unfinished().Match(f.Name) is { Success: true } its && its.Groups[1].Value == id && f.LastWriteTimeUtc < before).ToList())
                try { file.Delete(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public void Remove(string folder, SyncState state)
    {
        if (!Directory.Exists(folder)) throw new GraftException(Phrase.Of("The folder can’t be opened now, so this PC’s file is still in it. Try again when it is back."));
        var file = FileIn(folder, state.Id);
        if (File.Exists(file))
        {
            SyncFile? its = null;
            try { its = Parse(state.Id, StrictJson.Read(file, Longest)); }
            catch (Exception e) when (StrictJson.IsDamage(e) || e is NewerException) { }
            if (its is not null && its.Mark != state.Mark && its.Mark != state.Pending) throw new GraftException(Phrase.Of("Another PC uses this file too, as OmniGraft’s folder was copied there. So it stays."));
            File.Delete(file);
        }
        RemoveUnfinished(folder, state.Id, DateTime.MaxValue);
        var place = PlaceIn(folder);
        // Whatever else is in it stays, and so does a folder that the person chose itself.
        if (!Files.Same(place, folder) && Directory.Exists(place) && !Directory.EnumerateFileSystemEntries(place).Any())
            try { Directory.Delete(place); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
