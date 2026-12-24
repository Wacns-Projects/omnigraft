namespace OmniGraft.Core;

/// <summary>Tells whether Claude Code changed the state of a session since the last time, by the names and times of its small files. They aren't
/// opened. Windows could say so by itself, but while it watches a folder, nobody can rename or remove the account around it.</summary>
public sealed class SessionSignal
{
    private HashSet<(string File, long Written)>? known;

    /// The first time only says how things are.
    public bool HasChanged(IEnumerable<Account> accounts)
    {
        var now = new HashSet<(string, long)>();
        // Files of a Linux beside Windows take much longer to list.
        foreach (var home in accounts.Where(a => a.Provider == Provider.Claude).Select(TokenRecords.Home).Where(h => !Wsl.IsPath(h)).Distinct(StringComparer.OrdinalIgnoreCase))
            try { foreach (var file in new DirectoryInfo(Path.Combine(home, "sessions")).EnumerateFiles("*.json")) now.Add((file.FullName, file.LastWriteTimeUtc.Ticks)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        var was = Interlocked.Exchange(ref known, now);
        return was is not null && !was.SetEquals(now);
    }
}
