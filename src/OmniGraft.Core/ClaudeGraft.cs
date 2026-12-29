using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>Finds the profiles Claude Graft made, so they can be used where they are.</summary>
public static class ClaudeGraft
{
    public sealed record Profile(string Name, string DataDir)
    {
        public bool FromEmail => SentNames.TellsEmail(Name);
    }

    /// What the ID starts with that it gives to a profile's windows.
    internal const string WindowId = "ClaudeGraft.Profile.";

    internal static bool IsRunning()
    {
        var found = Process.GetProcessesByName("ClaudeGraft");
        foreach (var process in found) process.Dispose();
        return found.Length > 0;
    }

    private sealed record Entry(string? Name, string? Folder);

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public static IReadOnlyList<Profile> Find() => Find(Apps.Roaming, Apps.Local);

    /// Profiles that have been opened at least once. A listed folder that is
    /// missing, or that isn't safe to use, is left out.
    public static IReadOnlyList<Profile> Find(string roaming, string local)
    {
        var file = Path.Combine(roaming, "ClaudeGraft", "shortcuts.json");
        List<Entry?> entries;
        try
        {
            entries = JsonSerializer.Deserialize<List<Entry?>>(File.ReadAllText(file), Json) ?? throw new JsonException();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return []; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"Claude Graft's list, {file}, can't be read. Open Claude Graft to check it, then try again."));
        }

        // Where profiles live follows ClaudeInstallation.cs in Claude Graft, (c) 2026 Aaditya Vitthal More, MIT.
        string[] places = [roaming, Path.Combine(local, "Claude-Data"),
            .. Apps.ClaudeFamilies.Select(f => Path.Combine(local, "Packages", f, "LocalCache", "Roaming"))];
        var found = new List<Profile>();
        foreach (var entry in entries)
        {
            if (entry?.Folder is not { } folder || !IsProfileFolder(folder)) continue;
            var data = places.Select(p => Path.Combine(p, folder)).FirstOrDefault(p => File.Exists(Path.Combine(p, "Local State")));
            if (data is not null) found.Add(new(string.IsNullOrWhiteSpace(entry.Name) ? folder : entry.Name.Trim(), data));
        }
        return found;
    }

    private static bool IsProfileFolder(string folder) =>
        !string.IsNullOrWhiteSpace(folder)
        && folder.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        // Windows drops trailing dots and spaces, so "Claude." is Claude's own folder and ".. " is the parent.
        && folder[^1] is not ('.' or ' ')
        && !folder.Equals("Claude", StringComparison.OrdinalIgnoreCase)
        // In Claude-Data, Claude's own profile is named after its package.
        && !Apps.ClaudeFamilies.Contains(folder, StringComparer.OrdinalIgnoreCase);

    /// Turns a Claude Graft name into one OmniGraft accepts: "Claude Work" becomes "claude-work".
    public static string AccountName(string name, IEnumerable<string> taken)
    {
        var plain = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9_]+", "-").Trim('-');
        if (plain.Length == 0) plain = "claude";
        if (Regex.IsMatch(plain, "^(default|con|prn|aux|nul|(com|lpt)[0-9])$")) plain = "claude-" + plain;
        if (plain.Length > 36) plain = plain[..36].TrimEnd('-'); // Room for a number.
        var used = new HashSet<string>(taken, StringComparer.OrdinalIgnoreCase);
        var result = plain;
        for (var n = 2; used.Contains(result); n++) result = $"{plain}-{n}";
        return result;
    }
}
