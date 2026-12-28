using System.Text.Json;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>What only concerns Kimi Code and Grok Build. The facts are from their makers' source: github.com/MoonshotAI/kimi-code and github.com/xai-org/grok-build, seen on 27 December 2026.</summary>
public static partial class KimiGrok
{
    /// Why there is nothing to import. Said where somebody would look for it.
    public static string NoCopies => Phrase.Of("The sign-ins of Kimi and Grok that are on this PC are used where they are. OmniGraft doesn’t copy them: each can be renewed only once, so two copies would sign each other out.");

    internal static string FolderOf(Provider app, string home) => Path.Combine(home, app == Provider.Kimi ? ".kimi-code" : ".grok");

    // The command.

    /// The maker's own command, or null. Other programs are called kimi and grok too, and would take an account's folder for something else or mix the accounts.
    internal static string? FindCli(Provider app, string home, string? chosenHome, string path)
    {
        var folders = path.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(f => f.Trim('"', ' ')).Where(Path.IsPathFullyQualified).ToList();
        if (app == Provider.Kimi)
            return Path.Combine(FolderOf(app, home), "bin", "kimi.exe") is var own && File.Exists(own) ? own : folders.Select(KimiOfNpm).FirstOrDefault(f => f is not null);
        return new[] { chosenHome, FolderOf(app, home) }.OfType<string>().Where(Path.IsPathFullyQualified).Select(f => Path.Combine(f, "bin")).Concat(folders)
            .Select(f => Path.Combine(f, "grok.exe")).FirstOrDefault(f => File.Exists(f) && IsOfficial(app, f, home, chosenHome));
    }

    /// Whether a file of that name is the maker's. By its place and what is beside it, as nothing of it is started for this.
    internal static bool IsOfficial(Provider app, string file, string home, string? chosenHome)
    {
        var folder = Path.GetDirectoryName(file)!;
        // Beside the official script there can be a kimi.exe of the older command.
        if (app == Provider.Kimi)
            return Files.Same(file, Path.Combine(FolderOf(app, home), "bin", "kimi.exe")) || file.EndsWith(@"\@moonshot-ai\kimi-code\dist\main.mjs", StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(file).Equals("kimi.cmd", StringComparison.OrdinalIgnoreCase) && KimiOfNpm(folder) is not null;
        // A link of WinGet leads to the package.
        if (Files.Real(file).Contains(@"\" + Commands.WinGetId(app) + "_", StringComparison.OrdinalIgnoreCase)) return true;
        // Another project's grok also goes into .grok, but has neither of these beside it.
        return new[] { chosenHome, FolderOf(app, home) }.OfType<string>().Any(f => Path.IsPathFullyQualified(f) && Files.Same(folder, Path.Combine(f, "bin")))
            && (File.Exists(Path.Combine(folder, "agent.exe")) || File.Exists(Path.Combine(folder, "agent-host.exe")) || Directory.EnumerateFiles(folder, "grok-*.exe").Any(f => OfVersion().IsMatch(Path.GetFileName(f))));
    }

    /// npm brings no program, only what Node runs. It is beside the command of npm, and that of pnpm says where it is.
    internal static string? KimiOfNpm(string folder)
    {
        var command = new FileInfo(Path.Combine(folder, "kimi.cmd"));
        if (!command.Exists) return null;
        var script = Path.Combine(folder, "node_modules", "@moonshot-ai", "kimi-code", "dist", "main.mjs");
        if (File.Exists(script)) return script;
        try
        {
            if (command.Length > 16_384 || KimiScript().Match(File.ReadAllText(command.FullName)) is not { Success: true } its) return null;
            script = Path.GetFullPath(its.Groups[1].Value.Replace("%~dp0", folder + @"\", StringComparison.OrdinalIgnoreCase));
            return File.Exists(script) ? script : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// What starts a command that is a script of Node: the one beside npm's commands, as in npm's own script, or that on the PATH.
    internal static (string Exe, IReadOnlyList<string> Arguments) Started(string exe, IReadOnlyList<string> args)
    {
        if (!exe.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase)) return (exe, args);
        var npm = exe.IndexOf(@"\node_modules\", StringComparison.OrdinalIgnoreCase);
        var node = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Select(f => f.Trim('"', ' ')).Prepend(npm < 0 ? "" : exe[..npm])
            .Where(Path.IsPathFullyQualified).Select(f => Path.Combine(f, "node.exe")).FirstOrDefault(File.Exists);
        return node is null ? throw new GraftException(Phrase.Of("Node.js wasn't found, which the 'kimi' command from npm needs. Install Node.js, or install Kimi Code with its maker's own installer.")) : (node, [exe, .. args]);
    }

    /// Kimi has two sites, and an account belongs to one of them. The first is the usual one here.
    public static readonly IReadOnlyList<(string Region, string Site)> Sites = [("global", "kimi.ai"), ("mainland-cn", "kimi.com")];

    /// The site for which Kimi's own installer was used, or null. It notes that only in the usual folder, so in a new one Kimi would guess.
    public static string? RegionIn(string home)
    {
        try { return File.ReadAllText(Path.Combine(home, "region")).Trim() is var its && Sites.Any(s => s.Region == its) ? its : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public static string? UsualRegion => RegionIn(TokenRecords.Home(Account.Default(Provider.Kimi)));

    /// Grok shows a code to type on its page, so the sign-in also works where no browser opens by itself. Nobody is signed out first, as that could end the old sign-in for good.
    public static IReadOnlyList<string> SignInWith(Provider app, string? region = null) =>
        app == Provider.Grok ? ["login", "--device-auth"] : region is null ? ["login"] : ["login", "--region", region];

    // Variables.

    private static readonly string[] Harmless =
        ["KIMI_DISABLE_TELEMETRY", "KIMI_CODE_NO_AUTO_UPDATE", "KIMI_SHELL_PATH", "GROK_DISABLE_AUTOUPDATER", "GROK_TELEMETRY_ENABLED", "GROK_EXTRA_CA_BUNDLE", "GROK_SHELL"];

    /// Whether a variable would answer for the chosen account of this app. Whole families, because besides keys they hold addresses and headers that would send a sign-in elsewhere.
    internal static bool Overrides(Provider app, string name) => !Harmless.Contains(name, StringComparer.OrdinalIgnoreCase) && (app switch
    {
        Provider.Kimi => new[] { "KIMI_" },
        Provider.Grok => ["GROK_", "XAI_"],
        _ => [],
    }).Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    /// Those among these names that a start of this account leaves out. The apps' own accounts keep what the person set for them.
    internal static IReadOnlyList<string> LeftOut(Account account, IEnumerable<string> names) => account.IsDefault ? [] : [.. names.Where(n => Overrides(account.Provider, n)).Order(StringComparer.OrdinalIgnoreCase)];

    // Signed in or not. Nothing of a key or token leaves these methods, not even in an error.

    internal static SignIn SignInOf(Provider app, string home) => app == Provider.Kimi ? Kimi(home) : Grok(Path.Combine(home, "auth.json"));

    /// Kimi writes no name or address of the person into its files.
    private static SignIn Kimi(string home)
    {
        var folder = Path.Combine(home, "credentials");
        // With another service in its settings, the file has a mark of it in its name.
        var files = Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "kimi-code*.json").Where(f => OfKimi().IsMatch(Path.GetFileName(f))).ToList() : [];
        var isUnclear = false;
        foreach (var file in files)
        {
            if (JsonFields.ReadFile(file) is not { ValueKind: JsonValueKind.Object } saved) { isUnclear = true; continue; }
            if (IsFilled(saved, "access_token") && IsFilled(saved, "refresh_token")) return new(true, null);
        }
        return new(isUnclear || HasKey(Path.Combine(home, "config.toml")) ? null : false, null);
    }

    /// Somebody can use Kimi Code with a key of their own instead of a sign-in. Whether it is used isn't known.
    private static bool HasKey(string file) => File.Exists(file) && File.ReadLines(file).Any(l => KeyLine().IsMatch(l));

    /// One record for each service, by its address.
    private static SignIn Grok(string file)
    {
        if (!File.Exists(file)) return new(false, null);
        if (JsonFields.ReadFile(file) is not { ValueKind: JsonValueKind.Object } all) return new(null, null);
        var isKnown = true;
        foreach (var its in all.EnumerateObject().Select(p => p.Value))
        {
            if (its.ValueKind != JsonValueKind.Object || its.Field("auth_mode").Text() is not { } mode) { isKnown = false; continue; }
            // Grok passes over the older kind of sign-in and asks for a new one.
            if (mode is "web_login" or "grok") continue;
            if (mode is not ("oidc" or "external" or "api_key")) { isKnown = false; continue; }
            if (IsFilled(its, "key")) return new(true, its.Field("email").Text()?.Trim() is { Length: > 0 } email ? email : null);
        }
        return new(isKnown ? false : null, null);
    }

    /// The key of the sign-in that Grok above names, only to compare it. Null when there is none, or it isn't known what it is.
    internal static string? GrokKey(string file) => JsonFields.ReadFile(file) is { ValueKind: JsonValueKind.Object } all
        ? all.EnumerateObject().Select(p => p.Value).Where(its => its.ValueKind == JsonValueKind.Object && its.Field("auth_mode").Text() is "oidc" or "external" or "api_key" && IsFilled(its, "key")).Select(its => its.Field("key").Text()).FirstOrDefault() : null;

    private static bool IsFilled(JsonElement its, string name) => its.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !value.ValueEquals("");

    [GeneratedRegex(@"""((?:%~dp0|[A-Z]:\\)[^""%\r\n]*\\node_modules\\@moonshot-ai\\kimi-code\\dist\\main\.mjs)""", RegexOptions.IgnoreCase)] private static partial Regex KimiScript();
    [GeneratedRegex(@"^kimi-code(-env-[0-9A-Za-z]+)?\.json$", RegexOptions.IgnoreCase)] private static partial Regex OfKimi();
    [GeneratedRegex(@"^\s*""?api_key""?\s*=\s*(""[^""\s]|'[^'\s])")] private static partial Regex KeyLine();
    [GeneratedRegex(@"^grok-\d+\.\d+\.\d+.*\.exe$", RegexOptions.IgnoreCase)] private static partial Regex OfVersion();
}
