using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>What put a copy of a maker's command on this PC.</summary>
public enum CommandSource { Maker, Npm, WinGet, App, Unknown }

/// <summary>One copy of a command. Windows uses the first one on the PATH.</summary>
public sealed record CommandCopy(Provider App, string File, CommandSource Source)
{
    public bool IsOnPath { get; init; }
    /// What a new terminal runs when only the name is typed.
    public bool WindowsUses { get; init; }
    public bool OmniGraftUses { get; init; }
    public string? Version { get; init; }

    private string Name => Apps.CliName(App);

    /// For PowerShell, or null when only the person can know how it was installed.
    public string? UpdateLine => Source switch
    {
        // The page of Codex gives the installer for this. 'codex update' does the same, but versions before 0.128 would take the word for a question to the model.
        CommandSource.Maker => App == Provider.ChatGpt ? Commands.InstallLine(App) : (WindowsUses ? Name : $"& \"{File}\"") + Commands.UpdateWord(App),
        CommandSource.Npm => $"npm install -g {NpmFolder} {NewestOfNpm}",
        CommandSource.WinGet => $"winget upgrade {Commands.WinGetId(App)}",
        _ => null,
    };

    // npm would otherwise take the copy in its usual folder, which can be another one.
    private string NpmFolder => "--prefix " + Commands.Quoted(Path.GetDirectoryName(File)!);
    private string NewestOfNpm => Commands.NpmPackage(App) + (App is Provider.Claude or Provider.Kimi ? "@latest" : "");

    /// The same for cmd.exe. A path never comes into this text, or a sign in it could begin another command.
    internal string? UpdateForCmd => Source switch
    {
        CommandSource.Maker when App != Provider.ChatGpt => $"\"%{Commands.FileVariable}%\"" + Commands.UpdateWord(App),
        CommandSource.Npm => "npm install -g " + NewestOfNpm,
        _ => UpdateLine,
    };

    /// For PowerShell, or null when the maker names no way.
    public string? RemoveLine => (Source, App) switch
    {
        (CommandSource.Maker, Provider.Claude) => "Remove-Item -Path \"$env:USERPROFILE\\.local\\bin\\claude.exe\" -Force\r\nRemove-Item -Path \"$env:USERPROFILE\\.local\\share\\claude\" -Recurse -Force",
        // From what Google's installer says when agy is there already.
        (CommandSource.Maker, Provider.Antigravity) => "Remove-Item \"$env:LOCALAPPDATA\\agy\\bin\\agy.exe\" -Force",
        // As on the page of Kimi Code. Grok's names no way.
        (CommandSource.Maker, Provider.Kimi) => "Remove-Item \"$env:USERPROFILE\\.kimi-code\\bin\\kimi.exe\" -Force",
        (CommandSource.Npm, _) => $"npm uninstall -g {NpmFolder} {Commands.NpmPackage(App)}",
        (CommandSource.WinGet, _) => "winget uninstall " + Commands.WinGetId(App),
        _ => null,
    };
}

/// <summary>Finds every copy of the commands of the makers, and knows the makers' own lines to install and update them.
/// Nothing is asked on the internet here. Which versions are out is in CommandNews.</summary>
public static class Commands
{
    internal const string FileVariable = "OMNIGRAFT_COMMAND";

    // As on code.claude.com/docs/en/setup, learn.chatgpt.com/docs/codex/cli and github.com/google-antigravity/antigravity-cli, seen on 24 December 2026.
    public static string InstallLine(Provider app) => app switch
    {
        Provider.Claude => "irm https://claude.ai/install.ps1 | iex",
        Provider.ChatGpt => "powershell -ExecutionPolicy ByPass -c \"irm https://chatgpt.com/codex/install.ps1 | iex\"",
        Provider.Antigravity => "irm https://antigravity.google/cli/install.ps1 | iex",
        // As in the documentation in their own repositories, seen on 27 December 2026.
        Provider.Kimi => "irm https://code.kimi.ai/kimi-code/install.ps1 | iex",
        _ => "irm https://x.ai/cli/install.ps1 | iex",
    };

    internal static string UpdateWord(Provider app) => app == Provider.Kimi ? " upgrade" : " update";

    public static string Page(Provider app) => app switch
    {
        Provider.Claude => "https://code.claude.com/docs/en/setup",
        Provider.ChatGpt => "https://learn.chatgpt.com/docs/codex/cli",
        Provider.Antigravity => "https://antigravity.google/docs/cli/overview",
        Provider.Kimi => "https://moonshotai.github.io/kimi-code/en/guides/getting-started",
        _ => "https://docs.x.ai/build/overview",
    };

    public static string Maker(Provider app) => app switch { Provider.Claude => "Anthropic", Provider.ChatGpt => "OpenAI", Provider.Antigravity => "Google", Provider.Kimi => "Moonshot AI", _ => "xAI" };

    /// Google has none.
    internal static string? NpmPackage(Provider app) => app switch { Provider.Claude => "@anthropic-ai/claude-code", Provider.ChatGpt => "@openai/codex", Provider.Kimi => "@moonshot-ai/kimi-code", Provider.Grok => "@xai-official/grok", _ => null };
    // Anthropic and xAI name their own. The others are what the public list of WinGet calls them. For Kimi no name is proven.
    internal static string? WinGetId(Provider app) => app switch { Provider.Claude => "Anthropic.ClaudeCode", Provider.ChatGpt => "OpenAI.Codex", Provider.Antigravity => "Google.AntigravityCLI", Provider.Grok => "xAI.GrokBuild", _ => null };

    /// The PATH that a terminal opened now would get. Ours is as old as this program, and an installer may have changed it since.
    public static string SavedPath() => string.Join(';', new[] { EnvironmentVariableTarget.Machine, EnvironmentVariableTarget.User }
        .Select(t => Environment.GetEnvironmentVariable("PATH", t)).Where(p => !string.IsNullOrEmpty(p)));

    /// Every copy, the one that Windows uses first. Programs that don't say their version in a file are asked for it, which takes a moment.
    public static IReadOnlyList<CommandCopy> Find(Provider app, string path)
    {
        var name = Apps.CliName(app);
        var endings = (Environment.GetEnvironmentVariable("PATHEXT") is { Length: > 0 } set ? set : ".COM;.EXE;.BAT;.CMD").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // npm puts several files for one command into a folder, so only the one that Windows would take counts.
        string? In(string folder) => endings.Select(e => Path.Combine(folder, name + e.ToLowerInvariant())).FirstOrDefault(File.Exists);

        var found = new List<CommandCopy>();
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? file, bool isOnPath)
        {
            // Two folders can lead to the same file.
            if (file is null || !Apps.IsOfficial(app, file) || !known.Add(Files.Real(file))) return;
            found.Add(new(app, file, SourceOf(app, file)) { IsOnPath = isOnPath, WindowsUses = isOnPath && found.Count == 0 });
        }

        foreach (var folder in path.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(f => Environment.ExpandEnvironmentVariables(f.Trim('"', ' '))).Where(Path.IsPathFullyQualified)) Add(In(folder), true);
        foreach (var folder in new[] { Path.GetDirectoryName(Apps.OwnPlace(app))!, Path.Combine(Apps.Roaming, "npm"), Path.Combine(Apps.Local, @"Microsoft\WinGet\Links"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"WinGet\Links") }) Add(In(folder), false);

        // OmniGraft starts the program itself and not the script of npm.
        var ours = Apps.FindCli(app);
        bool IsOurs(CommandCopy copy) => ours is not null && (Files.Same(Files.Real(ours), Files.Real(copy.File)) || copy.Source == CommandSource.Npm && Files.IsInside(ours, Path.GetDirectoryName(copy.File)!)
            || app == Provider.Kimi && KimiGrok.KimiOfNpm(Path.GetDirectoryName(copy.File)!) is { } script && Files.Same(ours, script));
        if (ours is not null && !found.Any(IsOurs)) Add(ours, false);
        return found.Select(c => c with { OmniGraftUses = IsOurs(c), Version = VersionOf(c) }).ToList();
    }

    private static CommandSource SourceOf(Provider app, string file)
    {
        bool Within(string part) => file.Contains(part, StringComparison.OrdinalIgnoreCase);
        if (Files.Same(file, Apps.OwnPlace(app))) return CommandSource.Maker;
        // First, because Node can come from WinGet, and then npm's commands are in a folder of WinGet.
        if (PackageFile(app, file) is { } package && File.Exists(package)) return CommandSource.Npm;
        if (Within(@"\WinGet\Links\") || Within(@"\WinGet\Packages\")) return CommandSource.WinGet;
        if (Within(@"\WindowsApps\") || app == Provider.ChatGpt && Files.IsInside(file, Path.Combine(Apps.Local, @"OpenAI\Codex\bin"))) return CommandSource.App;
        return CommandSource.Unknown;
    }

    private static string? PackageFile(Provider app, string file) =>
        NpmPackage(app) is { } package ? Path.Combine(Path.GetDirectoryName(file)!, "node_modules", package.Replace('/', '\\'), "package.json") : null;

    private static string? VersionOf(CommandCopy copy)
    {
        try
        {
            if (copy.Source == CommandSource.Npm)
            {
                using var package = JsonDocument.Parse(File.ReadAllText(PackageFile(copy.App, copy.File)!));
                return package.RootElement.TryGetProperty("version", out var said) && said.ValueKind == JsonValueKind.String ? Number(said.GetString()) : null;
            }
            var real = Files.Real(copy.File);
            // A helper that only starts another program has a version of its own.
            if (copy.Source != CommandSource.Unknown && Number(FileVersionInfo.GetVersionInfo(real).ProductVersion) is { } written) return written;
            // Codex's installer names the folder after the version.
            if (copy is { App: Provider.ChatGpt, Source: CommandSource.Maker } && Regex.Match(real, @"\\releases\\(\d+\.\d+\.\d+[^\\]*?)-(x86_64|aarch64)-", RegexOptions.IgnoreCase) is { Success: true } named) return named.Groups[1].Value;
            // Kimi's page says that even asking for the version can delete the copy that an update left, so neither of the two is started for it.
            return copy.App is not (Provider.Kimi or Provider.Grok) && IsConsoleProgram(real) ? Ask(copy) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or Win32Exception) { return null; }
    }

    /// Windows writes a fourth number that no maker uses, and only zeros when nobody gave one.
    private static string? Number(string? text) => Regex.Match(text ?? "", @"\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?") is { Success: true, Value: not "0.0.0" } number ? number.Value : null;

    private static string? Ask(CommandCopy copy)
    {
        var start = Launcher.StartInfo(Launcher.CliPlan(Account.Default(copy.App), copy.File, ["--version"]));
        (start.CreateNoWindow, start.RedirectStandardOutput, start.RedirectStandardError, start.RedirectStandardInput) = (true, true, true, true);
        // Both makers document these. Only looking must not begin an update.
        start.Environment["DISABLE_AUTOUPDATER"] = "1";
        start.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"] = "true";
        using var process = Process.Start(start);
        if (process is null) return null;
        process.StandardInput.Close();
        var said = process.StandardOutput.ReadToEndAsync();
        _ = process.StandardError.ReadToEndAsync();
        if (process.WaitForExit(10_000) && said.Wait(1000)) return process.ExitCode == 0 ? Number(said.Result) : null;
        try { process.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or Win32Exception or AggregateException) { }
        return null;
    }

    /// A terminal that runs the copy's update and stays open until a key is pressed. Only started after the person agreed.
    public static ProcessStartInfo Updating(CommandCopy copy, string path) => Updating(copy, path, new ProgramTable());

    internal static ProcessStartInfo Updating(CommandCopy copy, string path, IProgramTable programs)
    {
        var line = copy.UpdateForCmd ?? throw new GraftException(Phrase.Of("OmniGraft doesn’t know how this copy was installed."));
        if (CommandInUse.Why(copy, programs) is { } why) throw new GraftException(why);
        var start = InTerminal(copy.App, line, path);
        start.Environment[FileVariable] = copy.File;
        // npm would otherwise update, or add, the copy in its usual folder.
        if (copy.Source == CommandSource.Npm) start.Environment["npm_config_prefix"] = Path.GetDirectoryName(copy.File);
        return start;
    }

    /// The maker's line as it is run and shown, whatever terminal it comes from. Two of the makers write it for PowerShell only.
    public static string InstallRuns(Provider app) => InstallLine(app) is var line && line.StartsWith("powershell ", StringComparison.Ordinal) ? line : $"powershell -ExecutionPolicy ByPass -c \"{line}\"";

    /// A terminal that runs the maker's own installer, and stays open until a key is pressed. Only started after the person agreed.
    public static ProcessStartInfo Installing(Provider app, string path) => InTerminal(app, InstallRuns(app), path);

    /// The .exe version of Claude for Windows. Stays open only when something went wrong.
    public static ProcessStartInfo UpdatingClaude(string path) => InTerminal(Provider.Claude, "winget upgrade --id Anthropic.Claude --exact --source winget", path, onlyAfterProblem: true);

    private static ProcessStartInfo InTerminal(Provider app, string line, string path, bool onlyAfterProblem = false)
    {
        // The account that is used without OmniGraft, whatever this was started from.
        var start = Launcher.StartInfo(Launcher.CliPlan(Account.Default(app), Path.Combine(Environment.SystemDirectory, "cmd.exe"), []));
        start.Arguments = $"/d /s /c \"{line} {(onlyAfterProblem ? "|| (echo. & pause)" : "& echo. & pause")}\"";
        start.Environment["PATH"] = path;
        // Or cmd would take a program of that name in the current folder.
        start.Environment["NoDefaultCurrentDirectoryInExePath"] = "1";
        return start;
    }

    /// For PowerShell, which takes the curly ones for quotes too.
    public static string Quoted(string text) => $"'{string.Concat(text.Select(c => c is '\'' or '‘' or '’' or '‚' or '‛' ? $"{c}{c}" : $"{c}"))}'";

    public static bool IsConsoleProgram(string exe)
    {
        try
        {
            using var reader = new BinaryReader(new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            // Scripts are asked about too, and any text could stand at these places.
            if (reader.ReadUInt16() != 0x5A4D) return false;
            reader.BaseStream.Position = 0x3C;
            // Signature and file header are 24 bytes; the subsystem is 68 into the optional header.
            reader.BaseStream.Position = reader.ReadUInt32() + 24L + 68;
            return reader.ReadUInt16() == 3;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
