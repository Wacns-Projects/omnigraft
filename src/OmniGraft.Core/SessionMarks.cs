using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>The program that has a session open. Noted is when it wrote that down.</summary>
internal sealed record SessionHolder(string Session, int Process, DateTimeOffset Start, DateTimeOffset Noted, string Folder = "", string Client = "");

/// <summary>Whether a session of Kimi or Grok is open, from what the apps write down themselves, as in their public sources of 2.11.1 and 1.0.45. The list of agents and the stopped sessions both ask here,
/// so that neither calls one open that the other says is closed. The list shows only what is certainly open, and the stopped ones are only those that are certainly closed.</summary>
internal static class SessionMarks
{
    private const string NoLocks = "KIMI_CODE_SESSION_LOCK";
    private static readonly TimeSpan Recent = TimeSpan.FromMinutes(5);

    private static string LocksOf(string home) => Path.Combine(home, "locks", "sessions");
    internal static string LockOf(string home, string id) => Path.Combine(LocksOf(home), id + ".lock");
    internal static string ListOf(string home) => Path.Combine(home, "active_sessions.json");

    /// All that certainly are open.
    /// <param name="read">Reads one of the files, or null when it can't be read.</param>
    public static IReadOnlyList<SessionHolder> Open(Account account, Func<string, JsonElement?> read, Func<int, DateTimeOffset?> startOf)
    {
        var home = TokenRecords.Home(account);
        // Never through a link, which could lead into another account. The usual account's own folder may have been moved with one.
        if (!account.IsDefault && Files.IsLink(home)) return [];
        if (account.Provider == Provider.Grok) return File.Exists(ListOf(home)) ? [.. read(ListOf(home)).Items().Select(e => Holder(e, startOf)).OfType<SessionHolder>()] : [];
        var locks = new DirectoryInfo(LocksOf(home));
        if (!locks.Exists || !account.IsDefault && Files.IsLink(locks.FullName)) return [];
        return [.. locks.EnumerateFiles("*.lock", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Select(f => read(f.FullName) is { } mark && Holder(mark, startOf) is { } its ? its with { Session = Path.GetFileNameWithoutExtension(f.Name) } : null).OfType<SessionHolder>()];
    }

    /// Null when it can't be told.
    /// <param name="written">When its record was last written.</param>
    /// <param name="runsOf">When each program of the app that runs began.</param>
    public static bool? IsOpen(Account account, string id, DateTimeOffset written, Func<IEnumerable<DateTimeOffset>> runsOf, DateTimeOffset now, Func<string, string?> variable, Func<int, DateTimeOffset?> startOf)
    {
        var (home, isOld) = (TokenRecords.Home(account), now - written > Recent);
        if (account.Provider == Provider.Grok)
        {
            // Only sessions with a screen are in this list, and the next start takes out those that ended.
            var mine = JsonFields.ReadFile(ListOf(home)).Items().Where(e => id.Equals(e.Field("session_id").Text(), StringComparison.OrdinalIgnoreCase)).ToList();
            if (mine.Any(e => Holder(e, startOf) is not null)) return true;
            if (!mine.All(e => HasEnded(e, startOf))) return null;
            // Whoever opens a session first notes that its lost turn was interrupted, so one that began after the last line doesn't have it.
            return runsOf().All(r => r > written) || mine.Count > 0 && isOld ? false : null;
        }
        var held = LockOf(home, id);
        var mark = File.Exists(held) ? JsonFields.ReadFile(held) : null;
        if (mark is { } holder && Holder(holder, startOf) is not null) return true;
        // Older versions make no such file, and it can be turned off, also for one terminal alone. Then any Kimi may have it open.
        if (!File.Exists(held) || variable(NoLocks) is { Length: > 0 }) return runsOf().Any() ? null : false;
        if (!isOld && runsOf().Any(r => r <= written)) return null;
        return mark is { } old && HasEnded(old, startOf) ? false : null;
    }

    /// Null when it doesn't certainly run: its number can be another program's by now, or one of another PC.
    private static SessionHolder? Holder(JsonElement mark, Func<int, DateTimeOffset?> startOf) =>
        IsFromHere(mark) && NumberOf(mark) is > 0 and var id && NotedOf(mark) is { } noted && startOf(id) is { } start && start <= noted + TimeSpan.FromSeconds(5)
            ? new(mark.Field("session_id").Text() ?? "", id, start, noted, mark.Field("cwd").Text() ?? "", mark.Field("clientDisplayName").Text() is "Kimi Code Web" ? "web" : mark.Field("clientIdentity").Text() ?? "") : null;

    /// Without a time, any program with its number may be it.
    private static bool HasEnded(JsonElement mark, Func<int, DateTimeOffset?> startOf) =>
        IsFromHere(mark) && NumberOf(mark) is > 0 and var id && (startOf(id) is not { } start || start > NotedOf(mark) + TimeSpan.FromSeconds(5));

    private static int NumberOf(JsonElement mark) => mark.Field("pid").Number() is > 0 and < int.MaxValue and var pid ? (int)pid : 0;
    private static DateTimeOffset? NotedOf(JsonElement mark) => mark.Field("startedAt").Number() is > 0 and < 1e14 and var ms ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms) : mark.Field("opened_at").Date();
    private static bool IsFromHere(JsonElement mark) => mark.Field("hostname").Text() is not { } pc || PcName.IsThis(pc);
}
