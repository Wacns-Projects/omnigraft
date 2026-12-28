using System.Text.Json;
using System.Text.Json.Nodes;

namespace OmniGraft.Core;

/// <summary>The person's choices in settings.json. The app writes them, and the omnigraft command only while no window runs.</summary>
public static class SettingsFile
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string PathIn(string root) => Path.Combine(root, "settings.json");

    /// The file as it is, with old names brought up to date. A damaged one is a JsonException. Others may write it meanwhile, and one that is only half written
    /// or being replaced is there a moment later, so nothing is called damaged or missing at once, and never while somebody still has it open to write.
    public static JsonObject Read(string root, bool waits)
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

    public static JsonObject UpToDate(JsonObject saved)
    {
        // Before 0.3.1, bars turned red at the same level as the notification.
        if (saved["RedBelow"] is null && saved["AlertBelow"] is { } level) saved["RedBelow"] = level.DeepClone();
        // Before 0.7.15, there was only a log of usage checks, and only when asked for.
        if (saved["LogDetail"] is null && saved["KeepUsageLog"] is JsonValue kept && kept.TryGetValue(out bool logged) && logged) saved["LogDetail"] = nameof(LogDetail.Everything);
        return saved;
    }

    /// For the command: nothing saved yet is an empty object. A file that can't be read or is damaged is a GraftException.
    public static JsonObject Look(string root)
    {
        try { return Read(root, waits: true); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return []; }
        catch (JsonException) { throw new GraftException(Phrase.Of("The settings file is damaged, so it was left alone. Open OmniGraft: under Settings, Backup and reset, you can go back to a backup.")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of("Another program holds the settings file, or it may not be read. Try again in a moment.")); }
    }

    /// When the choices are kept the same on several PCs, the time of a change counts, and the window can't tell it any more when it starts. In this file, so that both are saved or neither.
    private static void Note(string root, JsonObject before, JsonObject own)
    {
        if (!File.Exists(Path.Combine(root, "sync.json"))) return;
        var made = own[MadeByCommand] as JsonObject ?? [];
        foreach (var name in own.Where(o => o.Key != MadeByCommand && !JsonNode.DeepEquals(o.Value, before[o.Key])).Select(o => o.Key).ToList()) made[name] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (made.Count > 0 && made.Parent is null) own[MadeByCommand] = made;
    }
    private const string MadeByCommand = "MadeByCommand";

    /// Changes one choice in the file and nothing else in it. Only for whoever has the turn of the app, as RunningApp gives it, so that no window saves at the same time.
    /// <param name="version">Of this program. Somebody without any settings yet is new, and hears of no changes in it.</param>
    public static void Change(string root, Setting setting, SettingValue value, string version)
    {
        if (EraseWork.IsUnderWay(root)) throw new GraftException(Phrase.Of("OmniGraft is erasing its data, so nothing was changed. If it isn't, open OmniGraft once and try again."));
        var own = Look(root);
        if (setting.Refusal(own, value) is { } why) throw new GraftException(why);
        // A new file would hide a loss: the window looks for a missing one at its start, and offers the last backup. Accounts alone say nothing, as they can be added without the window.
        if (!File.Exists(PathIn(root)) && Erase.HasBackups(root)) throw new GraftException(Phrase.Of("There are backups, but no settings file, so nothing was changed. Open OmniGraft first: if the file was lost, it says so, and you can go back to a backup."));
        // As the app has it at its first start, which it couldn't tell any more once there is a file.
        if (!File.Exists(PathIn(root))) (own["NewsSeen"], own["ShowsGuide"]) = (version, Erase.IsUnused(root));
        var before = own.DeepClone().AsObject();
        setting.Along?.Invoke(own, value);
        own[setting.Property] = value.Node;
        Note(root, before, own);
        try { Files.WriteAtomic(PathIn(root), own.ToJsonString(Json)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of("The settings couldn't be saved, so nothing was changed. Another program may hold the file. Try again in a moment.")); }
    }
}
