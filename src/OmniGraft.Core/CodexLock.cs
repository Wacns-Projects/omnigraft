namespace OmniGraft.Core;

/// <summary>Whether a session of Codex is open. The list of agents, what they left running and the stopped sessions all ask here, so that none of them calls one open that another says is closed.</summary>
internal static class CodexLock
{
    /// Codex holds this file of a session for as long as it has it open.
    public static string Of(string home, string id) => Path.Combine(home, "thread-writer-locks", $"{id}.lock");

    /// After this long without a line, a session that nobody holds counts as closed, whichever Codex runs.
    internal static readonly TimeSpan Recent = TimeSpan.FromMinutes(5);

    /// Null when it can't be told: there is no such file, Windows doesn't say who holds it, or the last line may be of an older Codex, which holds no such file and leaves that of a newer one there.
    /// Any holder may be Codex, also when a scanner has the file open too.
    /// <param name="written">When its record was last written, or null when that isn't known.</param>
    /// <param name="runs">When each Codex that runs began, or null when that isn't known.</param>
    public static bool? IsOpen(string home, string id, DateTimeOffset? written, IEnumerable<DateTimeOffset>? runs, DateTimeOffset now, Func<string, IReadOnlyList<int>?> holdersOf)
    {
        var file = Of(home, id);
        if (!File.Exists(file) || !(now - written > Recent) && runs?.All(r => r > written) != true) return null;
        return holdersOf(file) is { } holders ? holders.Count > 0 : null;
    }
}
