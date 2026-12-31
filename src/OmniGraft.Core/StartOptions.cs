using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>What the person typed as options for the command of an account: the arguments they are, why they can't be used, and what to know about them.</summary>
public sealed record StartOptions(IReadOnlyList<string> Arguments, string? Problem = null, string? Warning = null)
{
    public const int Longest = 2000;

    /// These choose a conversation, which is done elsewhere in OmniGraft. With each start they would go on with the same one, or clash with the chosen one.
    private static readonly string[] Conversations =
        ["--continue", "--resume", "--session-id", "--fork-session", "--from-pr", "--teleport", "--cloud", "--remote-control", "--rc", "--conversation", "--last", "--background", "--bg"];
    // As on code.claude.com/docs/en/cli-reference and learn.chatgpt.com/docs/developer-commands, seen on 25 December 2026.
    private static readonly string[] Levels = ["--permission-mode", "--sandbox", "--ask-for-approval", "--mode", "--approve-for-me", "--full-auto"];
    private static readonly string[] Loose = ["--allowedtools", "--allowed-tools", "--permission-prompt-tool", "--approve-for-me", "--full-auto"];
    private static readonly string[] Elsewhere = ["--settings", "--setting-sources", "--profile", "--oss", "--local-provider", "--remote", "--cli-chat-proxy-base-url", "--xai-api-base-url"];

    /// The levels that OmniGraft offers. None of them lets a tool do more without asking than its name says.
    public static IReadOnlyList<(string Key, string Name, IReadOnlyList<string> Arguments)> LevelsOf(Provider app) => app switch
    {
        Provider.Claude => [("ask", Phrase.Of("Ask before changes"), ["--permission-mode", "default"]), ("plan", Phrase.Of("Only read and plan"), ["--permission-mode", "plan"])],
        Provider.ChatGpt => [("read", Phrase.Of("Only read, and ask for more"), ["--sandbox", "read-only", "--ask-for-approval", "on-request"])],
        // As on moonshotai.github.io/kimi-code/en/reference/kimi-command and in the options of grok, seen on 27 December 2026.
        Provider.Kimi => [("plan", Phrase.Of("Only read and plan"), ["--plan"])],
        Provider.Grok => [("ask", Phrase.Of("Ask before changes"), ["--permission-mode", "default"]), ("plan", Phrase.Of("Only read and plan"), ["--permission-mode", "plan"])],
        // As in antigravity.google/schemas/v1/settings.json, seen on 31 December 2026. Such settings count for one session and are saved nowhere. Both are always given: a mode alone would leave "always-proceed" of the person's own settings in force,
        // and without the empty mode, it may start in one that asks less. Whoever set "strict" there is told by the first name that reading doesn't ask.
        Provider.Antigravity => [("ask", Phrase.Of("Ask before changes, not before reading"), ["--settings", """{"agentMode":"","toolPermission":"request-review"}"""]),
            ("each", Phrase.Of("Ask before every step, also before reading"), ["--settings", """{"agentMode":"","toolPermission":"strict"}"""]), ("plan", Phrase.Of("Only read and plan"), ["--settings", """{"agentMode":"plan","toolPermission":"request-review"}"""])],
        _ => [],
    };

    /// One of a newer version isn't.
    public static bool IsKnown(Provider app, string level) => level.Length == 0 || LevelsOf(app).Any(l => l.Key == level);

    /// Never throws, as it runs while the person types.
    public static StartOptions Of(Provider app, string text, string level = "")
    {
        text = text.Trim();
        IReadOnlyList<string> chosen = [];
        if (level.Length > 0)
        {
            if (LevelsOf(app).FirstOrDefault(l => l.Key == level).Arguments is not { } its) return new([], Phrase.Of("The permission level was set by a newer version of OmniGraft. Choose another one, or update OmniGraft."));
            chosen = its;
        }
        if (text.Length == 0) return new(chosen);
        if (text.Length > Longest) return new([], Phrase.Count(Longest, $"These options are too long. At most 1 letter fits.", $"These options are too long. At most {Longest:count} letters fit."));
        if (text.Any(char.IsControl)) return new([], Phrase.Of("Write the options on one line."));
        if (HasOpenQuote(text)) return new([], Phrase.Of("A quotation mark isn’t closed."));
        // The first word would follow other rules, so one is put before it.
        var typed = CommandLine.Parse("x " + text)[1..];
        if (typed.Contains("--")) return new([], Phrase.Of("Leave out “--”. What comes after it would be a message and not an option."));
        if (!typed[0].StartsWith('-') || typed[0] == "-") return new([], Phrase.Of("Begin with an option, such as --model. A word before it would be a message or another command."));
        var all = typed.Select(w => Split(app, w)).ToList();
        if (all.FirstOrDefault(o => PicksConversation(app, o.Name)).Name is { } picks)
            return new([], Phrase.Of($"{picks} chooses a conversation. Continue one from the Conversations page instead."));
        if (level.Length > 0 && all.Any(o => Levels.Contains(Long(app, o.Name)) || app == Provider.Kimi && Long(app, o.Name) == "--plan" || app == Provider.Antigravity && Long(app, o.Name) == "--settings" || IsLoose(app, o, null)))
            return new([], Phrase.Of("These options set permissions too. Choose the first line under Permissions, or leave them out here."));
        string? warning = null;
        for (var i = 0; i < all.Count && warning is null; i++)
            if (IsLoose(app, all[i], i + 1 < typed.Length ? typed[i + 1] : null))
                warning = Phrase.Of($"Careful: {all[i].Name} can let {Apps.CliName(app)} change files and run commands without asking you, each time it starts as this account.");
        if (warning is null && all.FirstOrDefault(o => Elsewhere.Contains(Long(app, o.Name))).Name is { } other)
            warning = Phrase.Of($"{other} can change which service is used, who pays, and what is done without asking. Check what it leads to.");
        return new([.. chosen, .. typed], null, warning);
    }

    private static (string Name, string? Value) Split(Provider app, string word)
    {
        var at = word.StartsWith("--", StringComparison.Ordinal) || app == Provider.Antigravity ? word.IndexOf('=') : -1;
        return at < 0 ? (word, null) : (word[..at], word[(at + 1)..]);
    }

    /// The long name of an option in small letters. The letter of a short one can have its value right behind it.
    private static string Long(Provider app, string name) => name.StartsWith("--", StringComparison.Ordinal) ? name.ToLowerInvariant()
        // For agy one line and two mean the same, and letters are never put together.
        : app == Provider.Antigravity && name.Length > 2 && name[0] == '-' ? "-" + name.ToLowerInvariant()
        // The value of an option comes here too, as a word of its own.
        : name.Length < 2 || name[0] != '-' ? name
        : app == Provider.Kimi ? name[1] switch { 'S' or 'r' => "--resume", 'c' or 'C' => "--continue", 'y' => "--yolo", _ => name }
        : app == Provider.Grok ? name[1] switch { 'r' => "--resume", 'c' => "--continue", 's' => "--session-id", _ => name }
        : app != Provider.ChatGpt ? name : name[1] switch { 's' => "--sandbox", 'a' => "--ask-for-approval", 'c' => "--config", 'p' => "--profile", _ => name };

    private static bool PicksConversation(Provider app, string name) => Conversations.Contains(Long(app, name)) || app == Provider.Kimi && Long(app, name) == "--session"
        // Claude Code takes several letters behind one line, such as -pc.
        || app == Provider.Claude && Regex.IsMatch(name, "^-[pv]*[cr]") || app == Provider.Antigravity && name is "-c" or "-r";

    /// One that may end the questions or the sandbox. Rather once too often: it only warns.
    private static bool IsLoose(Provider app, (string Name, string? Value) option, string? next)
    {
        var name = Long(app, option.Name);
        if (Regex.IsMatch(option.Name + "=" + option.Value, "danger|yolo|bypass", RegexOptions.IgnoreCase) || Loose.Contains(name)
            || app == Provider.Kimi && name is "--yolo" or "--auto" or "--yes" or "--auto-approve" || app == Provider.Grok && name is "--always-approve" or "--allow") return true;
        var value = (option.Value ?? (option.Name.StartsWith("--", StringComparison.Ordinal) || option.Name.Length <= 2 || app == Provider.Antigravity ? next : option.Name[2..].TrimStart('=')) ?? "").ToLowerInvariant();
        return name switch
        {
            "--permission-mode" => value is not ("default" or "manual" or "plan"),
            "--mode" => value != "plan",
            "--ask-for-approval" => value is not ("on-request" or "untrusted"),
            "--sandbox" when app == Provider.Grok => value is not ("read-only" or "strict" or "workspace"),
            "--sandbox" => app == Provider.ChatGpt && value is not ("read-only" or "workspace-write") || value is "false" or "off",
            "--config" => Regex.IsMatch(value, "approv|sandbox|permission|provider|base_url|trust"),
            _ => false,
        };
    }

    /// As Windows counts them: one behind an odd number of backslashes is only a sign.
    private static bool HasOpenQuote(string text)
    {
        var (open, slashes) = (false, 0);
        foreach (var c in text)
        {
            if (c == '"' && slashes % 2 == 0) open = !open;
            slashes = c == '\\' ? slashes + 1 : 0;
        }
        return open;
    }
}
