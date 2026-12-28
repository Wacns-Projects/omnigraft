using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>Tells what the app put into a conversation from what the person typed. The records often don't say.</summary>
internal static partial class AppText
{
    internal const string Interrupted = "[Request interrupted";
    /// What the Claude app says when it goes on by itself.
    private const string GoesOn = "The usage limit that stopped your last turn has reset.";

    // Not every tag: a person can begin with one too, and pasted text comes in <pasted_content>.
    private static readonly string[] Tags =
    [
        "command-name", "command-message", "command-args", "local-command-stdout", "local-command-stderr", "local-command-caveat",
        "system-reminder", "task-notification", "ci-monitor-event", "scheduled-task", "bash-input", "bash-stdout", "bash-stderr",
        "preview-annotation-context", "ide_opened_file", "ide_selection", "user-prompt-submit-hook", "wake",
    ];
    // What Codex itself sends along.
    private static readonly string[] CodexTags =
        [.. Tags, "environment_context", "user_instructions", "recommended_plugins", "skill", "turn_aborted", "subagent_notification", "user_shell_command", "INSTRUCTIONS"];

    public static bool IsFromApp(string text) => Begins(text, Tags) || text.AsSpan().TrimStart().StartsWith(GoesOn);
    /// The app wrote these too, but Claude begins to work on them.
    public static bool Asks(string text) => Begins(text, ["wake"]) || text.AsSpan().TrimStart().StartsWith(GoesOn);

    /// What the person wrote of a text that the app may have written or put more around, or null.
    public static string? Asked(string text) => Woken(text) is { } woken ? woken.Asked : IsFromApp(text) ? null : text;

    /// In a project of the Claude app, a message comes with the ones around it and what else the app tells: <wake …><project …><message trigger="true" from="human" …>text</message>…</wake>.
    /// The two are what the person wrote and all the rest. Null when the text isn't such a one, or nobody wrote anything in it.
    public static (string Asked, string Around)? Woken(string text)
    {
        if (!Begins(text, ["wake"])) return null;
        var (asked, rest, at) = (new List<string>(), new System.Text.StringBuilder(), 0);
        foreach (Match message in Message().Matches(text))
        {
            var (head, body) = (message.Groups["head"].Value, message.Groups["body"]);
            if (!Trigger().IsMatch(head) || !Human().IsMatch(head) || string.IsNullOrWhiteSpace(body.Value)) continue;
            asked.Add(body.Value.Trim());
            rest.Append(text, at, body.Index - at);
            at = body.Index + body.Length;
        }
        return asked.Count == 0 ? null : (string.Join("\n\n", asked), rest.Append(text, at, text.Length - at).ToString());
    }

    // A value in quotes can hold a > too. Without an end, the text was cut.
    [GeneratedRegex("""<message(?<head>(?:\s+[\w-]+="[^"]*")*)\s*>(?<body>.*?)(?:</message>|\z)""", RegexOptions.Singleline)] private static partial Regex Message();
    [GeneratedRegex(""""^(?:\s+[\w-]+="[^"]*")*?\s+trigger="true"(?=\s|$)"""")] private static partial Regex Trigger();
    [GeneratedRegex(""""^(?:\s+[\w-]+="[^"]*")*?\s+from="human"(?=\s|$)"""")] private static partial Regex Human();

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
