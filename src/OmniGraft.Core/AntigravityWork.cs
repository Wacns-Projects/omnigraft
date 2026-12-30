namespace OmniGraft.Core;

/// <summary>There is no newer answer about the limits now: asking could disturb something that runs there, or the app hasn't written one down. Nothing went wrong.</summary>
public class AtWorkException(string message) : GraftException(message);

/// <summary>Tells whether a conversation of Antigravity's command is at work or waits for an answer. Any start of that command,
/// also only for the limits, can take back what such a conversation waits for, and go on with one that was cut short.</summary>
internal static class AntigravityWork
{
    /// "Data" is the folder .gemini that the command would use. Links are followed, as the command does so too.
    public static void RefuseIfAny(string data)
    {
        var place = Path.Combine(data, "antigravity-cli");
        try
        {
            if (Listed(Path.Combine(place, "conversation_summaries.db")) || Steps(Path.Combine(place, "conversations")))
                throw new AtWorkException(Phrase.Of("Not checked now, because an Antigravity conversation is working or waiting for you and could be interrupted.")
                    + " " + Phrase.Of("If none is, go on with the one that was cut short."));
        }
        // Not only what is at work, but also what can't be told.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new AtWorkException(Phrase.Of("Not checked now, because OmniGraft can’t tell whether Antigravity is working and could be interrupted."));
        }
    }

    /// Whether the app itself is at work, whose list is beside that of the command. One that wasn't written for so long was left by an app that was cut off.
    public static bool IsGoingInApp(string data, DateTimeOffset now)
    {
        var list = Path.Combine(data, "antigravity", "conversation_summaries.db");
        try { return new[] { list, list + "-wal" }.Any(f => File.Exists(f) && now - File.GetLastWriteTimeUtc(f) < ClaudeWork.SilentFor) && Listed(list); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static bool Listed(string file)
    {
        const string table = "conversation_summaries";
        if (!File.Exists(file)) return false;
        using var list = Sqlite.Open(file);
        // Without a state, it is from a version that this can't be asked of.
        if (!list.HasColumn(table, "status")) return false;
        var more = list.HasColumn(table, "not_fully_idle") ? " OR not_fully_idle = 1" : "";
        // Also a state that isn't known yet.
        return list.Read($"SELECT 1 FROM {table} WHERE coalesce(status, '') NOT IN ('', 'CASCADE_RUN_STATUS_IDLE', 'CASCADE_RUN_STATUS_UNSPECIFIED'){more} LIMIT 1", _ => 1).Count > 0;
    }

    /// The list can be wrong after a second Antigravity was started. A conversation that is open, or was cut short, has a log beside it.
    private static bool Steps(string folder)
    {
        if (!Directory.Exists(folder)) return false;
        foreach (var log in Directory.EnumerateFiles(folder, "*.db-wal"))
        {
            var file = log[..^"-wal".Length];
            if (!File.Exists(file)) continue;
            using var chat = Sqlite.Open(file);
            // All but done, invalid, cleared, cancelled, failed and interrupted. So also one that isn't known yet.
            if (chat.Read("SELECT 1 FROM steps WHERE status NOT IN (0, 3, 4, 5, 6, 7, 12) LIMIT 1", _ => 1).Count > 0) return true;
        }
        return false;
    }
}
