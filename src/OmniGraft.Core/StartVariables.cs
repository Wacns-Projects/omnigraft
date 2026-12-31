using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>A variable for the command of an account. Without its value where that isn't needed, as it can be a secret.</summary>
public sealed record StartVariable(string Name, string? Value)
{
    // Not even by accident in a message or a log.
    public override string ToString() => Name;
}

/// <summary>Which variables a person can give the command of an account.</summary>
public static class StartVariables
{
    public const int Most = 30, LongestValue = 4000;

    /// Settings of Claude Code that say nothing about the account, although their names begin like those that do. From code.claude.com/docs/en/env-vars, seen on 25 December 2026.
    private static readonly string[] Harmless =
        ["ANTHROPIC_MODEL", "CLAUDE_CODE_EFFORT_LEVEL", "CLAUDE_CODE_MAX_OUTPUT_TOKENS", "CLAUDE_CODE_SUBAGENT_MODEL", "CLAUDE_CODE_DISABLE_TERMINAL_TITLE", "CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC"];
    private static readonly string[] Places = ["USERPROFILE", "HOME", "HOMEDRIVE", "HOMEPATH", "APPDATA", "LOCALAPPDATA"];
    private static readonly string[] OfWindows = ["PATH", "PATHEXT", "COMSPEC", "SYSTEMROOT", "WINDIR", "SYSTEMDRIVE"];

    /// Why a variable can't be used, or null. Without an app, only by what counts for all of them. Asked when it is typed, and again at each start, as the file can be edited by hand.
    public static string? Problem(string name, Provider? app = null)
    {
        if (!Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_]{0,99}\z")) return Phrase.Of("A name has only the letters A to Z, digits and _, and doesn’t begin with a digit.");
        if (Harmless.Contains(name, StringComparer.OrdinalIgnoreCase)) return null;
        if (Places.Contains(name, StringComparer.OrdinalIgnoreCase)) return Phrase.Of($"{name} says where the account’s files are, so OmniGraft sets it itself.");
        if (OfWindows.Contains(name, StringComparer.OrdinalIgnoreCase)) return Phrase.Of($"{name} belongs to Windows and can’t be changed here.");
        if (app is { } its && KimiGrok.Overrides(its, name) || Launcher.Overrides(name) || name.StartsWith("OMNIGRAFT_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("GOOGLE_", StringComparison.OrdinalIgnoreCase)
            || Regex.IsMatch(name, "ANTHROPIC_|OPENAI_|GEMINI_", RegexOptions.IgnoreCase))
            return Phrase.Of($"{name} can’t be set here, because names like this can change whose account is used and who pays.");
        return null;
    }

    /// The keys and tokens that an account can use instead of a sign-in, as its command reads them. Only for accounts that were added, as the usual one belongs to every program.
    public static IReadOnlyList<(string Name, string Label)> KeysOf(Account account) => account is { IsDefault: true } or { LimitsOnly: true } ? [] : account.Provider switch
    {
        Provider.Claude => [("CLAUDE_CODE_OAUTH_TOKEN", Phrase.Of("Token from “claude setup-token”")), ("ANTHROPIC_API_KEY", Phrase.Of("API key of the Claude Console"))],
        Provider.ChatGpt => [("CODEX_ACCESS_TOKEN", Phrase.Of("Access token for Codex"))],
        Provider.Grok => [("XAI_API_KEY", Phrase.Of("API key of xAI"))],
        _ => [],
    };
    public static bool IsKey(string name, Account account) => KeysOf(account).Any(k => k.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    public static string? Problem(string name, Account account) => IsKey(name, account) ? null : Problem(name, account.Provider);

    public static string? ProblemOfValue(string value) => value.Length == 0 ? Phrase.Of("Type a value.")
        : value.Length > LongestValue ? Phrase.Count(LongestValue, $"This value is too long. At most 1 letter fits.", $"This value is too long. At most {LongestValue:count} letters fit.") : value.Contains('\0') ? Phrase.Of("This value has a sign that can’t be used.")
        : HasLineBreak(value) ? Phrase.Of("A value with line breaks can’t be used here, so nothing was added. Give it on one line.") : null;

    /// Where a box of one line would cut a pasted text without a word.
    public static bool HasLineBreak(string value) => value.AsSpan().IndexOfAny("\n\r\v\f\u0085\u2028\u2029") >= 0;
}
