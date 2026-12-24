namespace OmniGraft.Core;

/// <summary>What the small file of an open Claude Code session says of it now. Stamp changes with every question it asks and every answer it gets.</summary>
public readonly record struct ClaudeSession(string Id, bool Waits, double Stamp)
{
    /// Null when there is no such session. The number of a program that ended can belong to a newer one, so its start is compared.
    public static ClaudeSession? Of(string home, int process, DateTimeOffset started) =>
        JsonFields.ReadFile(Path.Combine(home, "sessions", $"{process}.json")) is { } about && about.Field("pid").Number() == process && about.Field("sessionId").Text() is { } id
        && long.TryParse(about.Field("procStart").Text(), out var begun) && begun == started.ToFileTime()
            ? new(id, about.Field("status").Text() == "waiting", about.Field("statusUpdatedAt").Number() ?? 0) : null;
}
