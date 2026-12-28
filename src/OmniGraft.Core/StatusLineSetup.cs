using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>What an account's settings file says about a status line.</summary>
public enum StatusLineState
{
    NoFile,
    /// The file has nothing in it.
    Blank,
    /// It has other settings, but no status line.
    None,
    Ours,
    /// OmniGraft's, but it leads to another place, such as an older one.
    Moved,
    Other,
    /// Not for OmniGraft.
    Unreadable,
}

/// <summary>A text to paste into the settings.</summary>
/// <param name="When">Who it is for, when there are two.</param>
public sealed record StatusLineText(string When, string Text)
{
    /// The same for the code, as When is in the language of the window.
    public StatusLineShell Shell { get; init; }
}

/// <summary>The shell that a text is for. Any when there is one text for all of them.</summary>
public enum StatusLineShell { Any, GitBash, PowerShell }

/// <summary>How one account of Claude Code or agy gets the status line. OmniGraft only reads the file. The person adds the lines.</summary>
public sealed record StatusLineSetup(Provider App, string File, StatusLineState State, IReadOnlyList<StatusLineText> Texts, string Example)
{
    /// A setting in the file that keeps the line from showing, or null.
    public string? Blocked { get; init; }

    /// Null for Codex, which can't run a program for its line: https://learn.chatgpt.com/docs/config-file/config-reference (tui.status_line).
    /// <param name="program">The full path of omnigraft.exe.</param>
    public static StatusLineSetup? Of(Account account, string program, TokenChoices choices, bool hasGitBash, DateTimeOffset now)
    {
        if (FileOf(account) is not { } file) return null;
        var commands = Commands(account.Provider, program, hasGitBash);
        var (state, blocked) = Look(file, account.Provider, [.. commands.Select(c => c.Text)]);
        return Of(account.Provider, file, state, program, choices, hasGitBash, now) with { Blocked = blocked };
    }

    public static StatusLineSetup Of(Provider app, string file, StatusLineState state, string program, TokenChoices choices, bool hasGitBash, DateTimeOffset now) =>
        new(app, file, state, [.. Commands(app, program, hasGitBash).Select(c => c with { Text = Lines(c.Text, state) })], StatusLine.Example(app, choices, now));

    public static string? FileOf(Account account) => account.Provider switch
    {
        Provider.Claude => Path.Combine(TokenRecords.Home(account), "settings.json"),
        Provider.Antigravity => Path.Combine(TokenRecords.Home(account), "antigravity-cli", "settings.json"),
        _ => null,
    };

    /// The commands for the shells that may run them, the likelier one first. None when there is no way to write it.
    internal static IReadOnlyList<StatusLineText> Commands(Provider app, string program, bool hasGitBash)
    {
        // Only a path of plain signs means the same to every shell.
        var isPlain = program.All(c => char.IsLetterOrDigit(c) || c is ':' or '\\' or '.' or '_' or '-');
        if (app == Provider.Antigravity) return isPlain ? [new("", program + " statusline")] : InCmd(program) is { } line ? [new("", line)] : [];
        // Claude Code uses Git Bash when there is one and otherwise PowerShell.
        var forward = program.Replace('\\', '/');
        if (isPlain) return [new("", forward + " statusline")];
        var bash = new StatusLineText(Phrase.Of("With Git for Windows installed"), $"'{forward.Replace("'", "'\\''")}' statusline") { Shell = StatusLineShell.GitBash };
        var shell = new StatusLineText(Phrase.Of("Without Git for Windows"), $"& {Core.Commands.Quoted(program)} statusline") { Shell = StatusLineShell.PowerShell };
        return hasGitBash ? [bash, shell] : [shell, bash];
    }

    /// agy hands its command to "cmd /c" as one argument. Quotes in it can get there with a backslash before them, which cmd doesn't understand,
    /// so there are none. "cd" is the one command that takes a path with spaces without them ("cd /?" says so).
    private static string? InCmd(string program)
    {
        // It can't go to a folder of the network.
        if (program.StartsWith(@"\\", StringComparison.Ordinal) || Path.GetDirectoryName(program) is not { } folder) return null;
        // A ^ makes the sign after it a plain one, and after a % keeps a name such as %OS% from being filled in. It must never stand
        // before the ^ of another sign, which would then count as part of the command, nor at the end, before the &&.
        static bool IsSpecial(char c) => c is '&' or '^' or '(' or ')';
        var plain = string.Concat(folder.Select((c, i) => IsSpecial(c) ? $"^{c}" : c == '%' && i + 1 < folder.Length && !IsSpecial(folder[i + 1]) ? "%^" : $"{c}"));
        return $@"cd /d {plain}&& .\{Path.GetFileName(program)} statusline";
    }

    /// The lines as they fit into the file.
    internal static string Lines(string command, StatusLineState state)
    {
        var quoted = JsonSerializer.Serialize(command, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        var member = $$"""
            "statusLine": {
              "type": "command",
              "command": {{quoted}}
            }
            """.ReplaceLineEndings("\n");
        return (state switch
        {
            StatusLineState.NoFile or StatusLineState.Blank => $"{{\n  {member.Replace("\n", "\n  ")}\n}}",
            StatusLineState.None => member + ",",
            _ => member,
        }).ReplaceLineEndings();
    }

    private static (StatusLineState State, string? Blocked) Look(string file, Provider app, IReadOnlyList<string> ours)
    {
        try
        {
            // An editor can leave a line break or the mark of UTF-8 in an empty one.
            if (new FileInfo(file).Length < 4096 && string.IsNullOrWhiteSpace(Files.Retry(() => System.IO.File.ReadAllText(file)))) return (StatusLineState.Blank, null);
            var all = StrictJson.Read(file, 1 << 22);
            if (all.ValueKind != JsonValueKind.Object) return (StatusLineState.Unreadable, null);
            var blocked = app == Provider.Claude && all.Field("disableAllHooks") is { ValueKind: JsonValueKind.True } ? Phrase.Of("“disableAllHooks” is true in this file. Claude Code shows no status line until you take that out.")
                : all.Field("statusLine").Field("enabled") is { ValueKind: JsonValueKind.False } && app == Provider.Antigravity ? Phrase.Of("“enabled” is false in its lines. agy doesn’t show it until you take that out.") : null;
            if (!all.TryGetProperty("statusLine", out var line)) return (all.EnumerateObject().Any() ? StatusLineState.None : StatusLineState.Blank, blocked);
            if (line.Field("command").Text() is not { } command) return (StatusLineState.Other, blocked);
            return (ours.Contains(command) ? StatusLineState.Ours
                : command.Contains("omnigraft", StringComparison.OrdinalIgnoreCase) && command.TrimEnd().EndsWith(" statusline", StringComparison.Ordinal) ? StatusLineState.Moved : StatusLineState.Other, blocked);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return (StatusLineState.NoFile, null); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException || StrictJson.IsDamage(e)) { return (StatusLineState.Unreadable, null); }
    }

    /// Whether Claude Code is likely to find Git Bash. It can be told where: https://code.claude.com/docs/en/setup
    public static bool FindGitBash()
    {
        static string? Var(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } its ? its : null;
        static string? Below(string? folder, params string[] rest) => folder is null ? null : Path.Combine([folder, .. rest]);
        var known = new[]
        {
            Var("CLAUDE_CODE_GIT_BASH_PATH"), Below(Var("ProgramW6432") ?? Var("ProgramFiles"), "Git", "bin", "bash.exe"), Below(Var("ProgramFiles(x86)"), "Git", "bin", "bash.exe"),
            Below(Var("LOCALAPPDATA"), "Programs", "Git", "bin", "bash.exe"),
        };
        // git.exe is in "cmd" beside "bin".
        var onPath = (Var("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(f => f.Trim('"')).Where(f => Path.IsPathFullyQualified(f) && Exists(Path.Combine(f, "git.exe")))
            .Select(f => Path.Combine(f, "..", "bin", "bash.exe"));
        return known.Concat(onPath).Any(Exists);
        static bool Exists(string? file) => System.IO.File.Exists(file);
    }
}
