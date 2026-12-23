namespace OmniGraft.Core;

/// <summary>Tells what the app put into a conversation from what the person typed. The records often don't say.</summary>
internal static class AppText
{
    internal const string Interrupted = "[Request interrupted";

    // Not every tag: a person can begin with one too, and pasted text comes in <pasted_content>.
    private static readonly string[] Tags =
    [
        "command-name", "command-message", "command-args", "local-command-stdout", "local-command-stderr", "local-command-caveat",
        "system-reminder", "task-notification", "ci-monitor-event", "scheduled-task", "bash-input", "bash-stdout", "bash-stderr",
        "preview-annotation-context", "ide_opened_file", "ide_selection", "user-prompt-submit-hook",
    ];
    // What Codex itself sends along.
    private static readonly string[] CodexTags =
        [.. Tags, "environment_context", "user_instructions", "recommended_plugins", "skill", "turn_aborted", "subagent_notification", "user_shell_command", "INSTRUCTIONS"];

    public static bool IsFromApp(string text) => Begins(text, Tags);
    public static bool IsFromCodex(string text) => text.AsSpan().TrimStart().StartsWith("# AGENTS.md instructions") || Begins(text, CodexTags);

    private static bool Begins(string text, string[] tags)
    {
        var start = text.AsSpan().TrimStart();
        if (start.StartsWith(Interrupted)) return true;
        if (start.IsEmpty || start[0] != '<') return false;
        start = start[1..];
        foreach (var tag in tags)
            if (start.StartsWith(tag) && start.Length > tag.Length && (start[tag.Length] is '>' or '/' || char.IsWhiteSpace(start[tag.Length]))) return true;
        return false;
    }

    /// The command as it was typed, such as "/review 12", or null when the text isn't one.
    public static string? Command(string text)
    {
        var start = text.AsSpan().TrimStart();
        if (!start.StartsWith("<command-name>") && !start.StartsWith("<command-message>")) return null;
        return Inside("command-name") is { Length: > 0 } name ? $"{name} {Inside("command-args")}".TrimEnd() : null;

        string? Inside(string tag)
        {
            var from = text.IndexOf($"<{tag}>", StringComparison.Ordinal);
            if (from < 0) return null;
            from += tag.Length + 2;
            var end = text.IndexOf($"</{tag}>", from, StringComparison.Ordinal);
            return end < 0 ? null : text[from..end].Trim();
        }
    }
}
