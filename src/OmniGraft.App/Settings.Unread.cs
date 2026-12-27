using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using OmniGraft.Core;

namespace OmniGraft.App;

/// What happens with settings that couldn't be read at the start. OmniGraft runs with the original ones then, and these must never take the place of the person's own.
internal sealed partial class Settings
{
    // Where they are, and what this had at the start or at the last save. What differs from that was changed since.
    private string? unread;
    private JsonObject before = [];
    private bool wasDamaged, choseLog, knowsLog, wasHeld;
    // Nobody knows whether names may be seen on a shared screen or whether to look for updates, so names are hidden and nothing is looked for until the person chooses or OmniGraft
    // starts again. Also after a save, and never saved.
    private readonly HashSet<string> onlyForNow = [];
    // The log can ask from any thread.
    private readonly Lock gate = new();

    /// OmniGraft remembers these by itself, and from the original ones they would only be worse.
    private static readonly string[] OfItself = [nameof(WindowPlace), nameof(LastPage), nameof(Listed)];
    /// Which pages are out, and where, belongs to the person's own settings only, also when these don't have it yet.
    private static readonly string[] OfPages = [nameof(OutPages), nameof(PagePlaces)];
    /// These lists are whole in themselves. Others get what was added and lose what was removed.
    private static readonly string[] Orders = [nameof(AppOrder), nameof(PageOrder), nameof(TrayMenuOrder)];

    /// Whether the original settings count although the person has others in the file.
    internal bool AreNotOwn => unread is not null && !wasDamaged;
    /// Whether something is still to be saved because the file couldn't be read.
    internal bool HasUnsaved { get { lock (gate) return unread is not null && (choseLog || !JsonNode.DeepEquals(before, Now())); } }

    /// What counts now. Nothing is logged for as long as the settings can't be read, and that is never saved as the person's choice.
    internal LogDetail LogNow
    {
        get
        {
            if (unread is null) return LogDetail;
            lock (gate)
            {
                if (unread is { } folder && !choseLog && !knowsLog && ProblemLog.SavedDetailIn(folder) is { } saved) KnowLog(saved);
                return unread is null || choseLog || knowsLog ? LogDetail : LogDetail.Off;
            }
        }
    }

    internal void ChooseLog(LogDetail detail) { lock (gate) (LogDetail, choseLog) = (detail, true); }

    internal bool IsOnlyForNow([CallerMemberName] string name = "") { lock (gate) return onlyForNow.Contains(name); }
    /// From now on its value is the person's own, also when it is the one that it has.
    internal void Choose([CallerMemberName] string name = "") { lock (gate) onlyForNow.Remove(name); }

    // The only one that is taken over at once. The others are in use in many places.
    private void KnowLog(LogDetail saved)
    {
        (LogDetail, knowsLog) = (saved, true);
        before[nameof(LogDetail)] = Now()[nameof(LogDetail)]?.DeepClone();
    }

    internal static Settings Unread(string root, bool isDamaged)
    {
        var its = new Settings { unread = root, wasDamaged = isDamaged };
        its.onlyForNow.UnionWith([nameof(HideNames), nameof(HideEmails), nameof(CheckForUpdates), nameof(UpdatesEvery), nameof(DownloadUpdates), nameof(InstallUpdates), nameof(Offline)]);
        its.before = its.Now();
        return its;
    }

    private JsonObject Now()
    {
        var its = JsonSerializer.SerializeToNode(this, Json)!.AsObject();
        lock (gate) foreach (var name in onlyForNow) its.Remove(name);
        return its;
    }

    public void Save(string root)
    {
        lock (gate)
        {
            if (unread is not null && InFile(root) is { } own)
            {
                var all = WithChanges(own);
                Files.WriteAtomic(PathIn(root), all.ToJsonString(Json));
                KnowLog(ProblemLog.Read(all[nameof(LogDetail)] is JsonValue level && level.TryGetValue(out string? text) ? text : null, false));
                (before, wasDamaged, choseLog) = (Now(), false, false);
                return;
            }
            Files.WriteAtomic(PathIn(root), WithOffline(Now()).ToJsonString(Json));
            (unread, wasDamaged, choseLog, knowsLog) = (null, false, false, false);
        }
    }

    /// Null when there is none, or a damaged one. When it is held or denied, this throws, and it stays as it is.
    private JsonObject? InFile(string root)
    {
        // The window waits for this, so only the first time takes longer.
        var waits = !wasHeld;
        wasHeld = true;
        JsonObject? its;
        try { its = Read(root, waits); }
        catch (Exception e) when (e is JsonException or FileNotFoundException or DirectoryNotFoundException) { its = null; }
        wasHeld = false;
        return its;
    }

    private JsonObject WithChanges(JsonObject own)
    {
        var now = Now();
        var all = Merge(own, before, now, "")!.AsObject();
        foreach (var name in OfPages) all.Remove(name);
        foreach (var name in OfItself.Concat(OfPages).Where(own.ContainsKey)) all[name] = own[name]?.DeepClone();
        if (choseLog) all[nameof(LogDetail)] = now[nameof(LogDetail)]?.DeepClone();
        return all;
    }

    /// What is in the file, with what changed between the other two.
    private static JsonNode? Merge(JsonNode? file, JsonNode? was, JsonNode? now, string name)
    {
        if (JsonNode.DeepEquals(was, now)) return file?.DeepClone();
        if (file is JsonObject inFile && now is JsonObject next && was is JsonObject first)
        {
            var all = inFile.DeepClone().AsObject();
            foreach (var key in first.Select(f => f.Key).Where(k => !next.ContainsKey(k)).ToList()) all.Remove(key);
            foreach (var (key, value) in next)
                if (!first.ContainsKey(key) || !JsonNode.DeepEquals(first[key], value)) all[key] = Merge(inFile[key], first[key], value, key);
            return all;
        }
        if (file is JsonArray list && now is JsonArray nextList && was is JsonArray firstList && !Orders.Contains(name)) return Merge(list, firstList, nextList, name);
        return now?.DeepClone();
    }

    private static JsonArray Merge(JsonArray file, JsonArray was, JsonArray now, string name)
    {
        // What a line is about, as another choice for the same takes its place.
        string Id(JsonNode? line) => (name switch { nameof(Limits) => new[] { "App", "Name" }, nameof(OwnLevels) => ["Account", "Long"], _ => null }) is { } parts && line is JsonObject its
            ? string.Join('\n', parts.Select(p => its[p]?.ToJsonString())) : line?.ToJsonString() ?? "";
        var (kept, known) = (now.Select(Id).ToHashSet(), was.Select(l => l?.ToJsonString()).ToHashSet());
        var removed = was.Select(Id).Where(i => !kept.Contains(i)).ToHashSet();
        var changed = now.Where(l => !known.Contains(l?.ToJsonString())).ToList();
        var all = file.Where(l => !removed.Contains(Id(l))).ToList();
        // Only put in another order.
        if (removed.Count == 0 && changed.Count == 0) return new([.. now.Concat(all.Where(l => !kept.Contains(Id(l)))).Select(l => l?.DeepClone())]);
        foreach (var line in changed)
            if (all.FindIndex(l => Id(l) == Id(line)) is >= 0 and var at) all[at] = line;
            else all.Add(line);
        return new([.. all.Select(l => l?.DeepClone())]);
    }

    /// The file as it is, with old names brought up to date. A damaged one is a JsonException. Others may write it meanwhile, and one that is only half written
    /// or being replaced is there a moment later, so nothing is called damaged or missing at once, and never while somebody still has it open to write.
    internal static JsonObject Read(string root, bool waits)
    {
        const int tries = 5;
        for (var i = 1; ; i++)
        {
            var isLast = i == tries;
            string Text()
            {
                using var file = new FileStream(PathIn(root), FileMode.Open, FileAccess.Read, (isLast ? FileShare.Read : FileShare.ReadWrite) | FileShare.Delete);
                using var reader = new StreamReader(file);
                return reader.ReadToEnd();
            }
            try { return UpToDate(JsonNode.Parse(waits && !isLast ? Files.Retry(Text) : Text(), null, new() { AllowDuplicateProperties = false }) as JsonObject ?? throw new JsonException()); }
            catch (JsonException) when (!isLast) { Thread.Sleep(100); }
            catch (FileNotFoundException) when (i < 3) { Thread.Sleep(30); }
        }
    }

    private static JsonObject UpToDate(JsonObject saved)
    {
        // Before 0.3.1, bars turned red at the same level as the notification.
        if (saved[nameof(RedBelow)] is null && saved[nameof(AlertBelow)] is { } level) saved[nameof(RedBelow)] = level.DeepClone();
        // Before 0.7.15, there was only a log of usage checks, and only when asked for.
        if (saved[nameof(LogDetail)] is null && saved["KeepUsageLog"] is JsonValue kept && kept.TryGetValue(out bool logged) && logged) saved[nameof(LogDetail)] = nameof(LogDetail.Everything);
        return saved;
    }
}
