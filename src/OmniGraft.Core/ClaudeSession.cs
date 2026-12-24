namespace OmniGraft.Core;

/// <summary>What the small file of an open Claude Code session says of it now. Stamp changes when it begins or stops to wait, or waits for
/// something of another kind, but not between two permissions asked for at once.
/// IsOfApp: it runs in the Claude app, whose accounts can share one folder. IsInTerminal: a person has it open there, and it isn't part of a script or started in the background.</summary>
public readonly record struct ClaudeSession(string Id, bool Waits, double Stamp, bool IsOfApp, bool IsInTerminal)
{
    /// Null when there is no such session. The number of a program that ended can belong to a newer one, so its start is compared.
    public static ClaudeSession? Of(string home, int process, DateTimeOffset started) =>
        JsonFields.ReadFile(Path.Combine(home, "sessions", $"{process}.json")) is { } about && about.Field("pid").Number() == process && about.Field("sessionId").Text() is { } id
        && long.TryParse(about.Field("procStart").Text(), out var begun) && begun == started.ToFileTime()
            ? new(id, about.Field("status").Text() == "waiting", about.Field("statusUpdatedAt").Number() ?? 0, about.Field("entrypoint").Text() == "claude-desktop", about.Field("entrypoint").Text() == "cli" && about.Field("kind").Text() is null or "interactive") : null;

    /// Claude Code may just be writing the file, so one look that finds nothing says little.
    public static async Task<ClaudeSession?> FindAsync(string home, int process, DateTimeOffset started, CancellationToken cancel = default)
    {
        for (var tries = 0; ; tries++)
        {
            if (Of(home, process, started) is { } found) return found;
            if (tries == 10) return null;
            await Task.Delay(150, cancel);
        }
    }
}
