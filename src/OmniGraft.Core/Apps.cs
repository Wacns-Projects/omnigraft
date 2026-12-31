using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Xml.Linq;

namespace OmniGraft.Core;

/// <summary>Where each vendor's programs are. Looked up on every launch, because
/// a Store update moves the folder.</summary>
public static class Apps
{
    public sealed record Desktop(string Exe, string? AppUserModelId);

    internal static readonly string[] ClaudeFamilies = ["Claude_pzs8sxrjxfjjc", "AnthropicPBC.Claude_fnn82j28hfe8t"];
    internal static readonly string[] ChatGptFamilies = ["OpenAI.Codex_2p2nqsd0c76g0"];

    // Windows works these folders out from USERPROFILE, which is an account's own folder
    // when OmniGraft is started from inside an Antigravity account.
    internal static string Local => Environment.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } local
        ? local : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static string Roaming => Environment.GetEnvironmentVariable("APPDATA") is { Length: > 0 } roaming
        ? roaming : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static Desktop? FindDesktop(Provider provider) => provider switch
    {
        Provider.Claude or Provider.Antigravity when ChosenPrograms.AppOf(provider) is { } chosen => new(chosen, null),
        Provider.Claude => Existing(Path.Combine(Local, "AnthropicClaude", "claude.exe")) ?? Packaged(ClaudeFamilies),
        Provider.ChatGpt => Packaged(ChatGptFamilies),
        Provider.Antigravity => Existing(Path.Combine(Local, "Programs", "antigravity", "Antigravity.exe")),
        _ => null,
    };

    public static Desktop RequireDesktop(Provider provider) => FindDesktop(provider)
        ?? throw new GraftException(AppParts.HasDesktop(provider) ? Phrase.Of($"{Providers.Label(provider)} for Windows isn't installed.") : Phrase.Of($"Accounts of {Providers.Label(provider)} open in a terminal, not in an app."));

    /// Whether the account that an app has by itself can be used here: its app, or for one that has only a command, that command or a sign-in of it.
    public static bool IsHere(Provider provider) => AppParts.HasDesktop(provider) ? FindDesktop(provider) is not null
        : FindCli(provider) is not null || SignIn.Read(Account.Default(provider)).SignedIn == true;

    /// Whether a list in the terminal names it. Kimi and Grok are only for who has them. The other apps' own accounts have always been there.
    public static bool IsListed(Account account) => !account.IsDefault || AppParts.HasDesktop(account.Provider) || IsHere(account.Provider);

    public static string CliName(Provider provider) => provider switch
    {
        Provider.Claude => "claude",
        Provider.ChatGpt => "codex",
        Provider.Antigravity => "agy",
        Provider.Kimi => "kimi",
        _ => "grok",
    };

    /// The program that CliName starts.
    public static string ProgramName(Provider provider) => provider switch
    {
        Provider.Claude => "Claude Code",
        Provider.ChatGpt => "Codex",
        Provider.Antigravity => "Antigravity CLI",
        Provider.Kimi => "Kimi Code",
        _ => "Grok Build",
    };

    /// Where the maker's own installer puts the command.
    internal static string OwnPlace(Provider provider) => provider switch
    {
        Provider.Claude => Path.Combine(Home, ".local", "bin", "claude.exe"),
        Provider.ChatGpt => Path.Combine(Local, "Programs", "OpenAI", "Codex", "bin", "codex.exe"),
        Provider.Antigravity => Path.Combine(Local, "agy", "bin", "agy.exe"),
        _ => Path.Combine(KimiGrok.FolderOf(provider, Home), "bin", CliName(provider) + ".exe"),
    };

    public static string? FindCli(Provider provider) => FindCli(provider, appInstalled: true);

    /// Without its app, a command that only the app brought isn't an installed one: that copy was left behind and never updates.
    internal static string? FindCli(Provider provider, bool appInstalled)
    {
        if (ChosenPrograms.CommandOf(provider) is { } chosen) return chosen;
        if (provider is Provider.Kimi or Provider.Grok) return KimiGrok.FindCli(provider, Home, ChosenGrokHome, Environment.GetEnvironmentVariable("PATH") ?? "");
        var exe = CliName(provider) + ".exe";
        var known = OwnPlace(provider);
        if (File.Exists(known)) return known;
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(folder => folder.Trim('"', ' '))
            // A relative entry would run whatever is in the current folder.
            .Where(Path.IsPathFullyQualified).Select(folder =>
                Path.Combine(folder, exe) is var file && File.Exists(file) ? file : provider switch { Provider.ChatGpt => CodexOfNpm(folder, RuntimeInformation.OSArchitecture), Provider.Claude => ClaudeOfNpm(folder), _ => null })
            .FirstOrDefault(found => found is not null) ?? (provider == Provider.ChatGpt && appInstalled ? CodexOfTheApp(exe) : null);
    }

    /// Whether a file with the name of a command is that command. Only of Kimi and Grok are others known that have the same name.
    internal static bool IsOfficial(Provider provider, string file) => provider is not (Provider.Kimi or Provider.Grok) || KimiGrok.IsOfficial(provider, file, Home, ChosenGrokHome);
    private static string? ChosenGrokHome => Launcher.ChosenHome("GROK_HOME");

    /// The app's own goes first here: the app saved the sign-in, and an installed command can be too old for it.
    public static string? FindCodexForLimits() => FindCodexForLimits(FindDesktop(Provider.ChatGpt) is not null);

    /// Copies left behind by an app that was removed never update, so they don't go first.
    internal static string? FindCodexForLimits(bool appInstalled) => (appInstalled ? CodexOfTheApp("codex.exe") : null) ?? FindCli(Provider.ChatGpt);

    internal static string? ClaudeOfNpm(string folder) => File.Exists(Path.Combine(folder, "claude.cmd"))
        && Path.Combine(folder, "node_modules", "@anthropic-ai", "claude-code", "bin", "claude.exe") is var exe && File.Exists(exe) ? exe : null;

    /// npm puts a script on the PATH that starts the program in a package for this kind of processor.
    // The places follow CodexClient.swift in Codex Account Switcher, (c) 2026 liuzhao1225, MIT.
    internal static string? CodexOfNpm(string folder, Architecture windows)
    {
        if (!File.Exists(Path.Combine(folder, "codex.cmd"))) return null;
        // It is the kind that Node was made for, and Windows on ARM also runs a Node for x64.
        var kinds = new[] { (Cpu: "arm64", Machine: "aarch64"), (Cpu: "x64", Machine: "x86_64") }.Skip(windows == Architecture.Arm64 ? 0 : 1);
        var modules = Path.Combine(folder, "node_modules");
        return (from kind in kinds
                from packages in new[] { Path.Combine(modules, "@openai", "codex", "node_modules"), modules }
                from last in new[] { "bin", "codex" }
                select Path.Combine(packages, "@openai", "codex-win32-" + kind.Cpu, "vendor", kind.Machine + "-pc-windows-msvc", last, "codex.exe")).FirstOrDefault(File.Exists);
    }

    /// The ChatGPT app brings a codex of its own and copies it to a folder with another name for each version.
    private static string? CodexOfTheApp(string exe)
    {
        try
        {
            if (new DirectoryInfo(Path.Combine(Local, "OpenAI", "Codex", "bin")) is { Exists: true } copies
                && copies.EnumerateDirectories().Select(folder => new FileInfo(Path.Combine(folder.FullName, exe)))
                    .Where(file => file.Exists).MaxBy(file => file.LastWriteTimeUtc) is { } newest) return newest.FullName;
        }
        // The app may be replacing them.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return FindDesktop(Provider.ChatGpt) is { } app && Path.Combine(Path.GetDirectoryName(app.Exe)!, "resources", exe) is var inside
            && File.Exists(inside) ? inside : null;
    }

    public static string Cli(Provider provider) => FindCli(provider) ?? throw Missing(provider);

    internal static GraftException Missing(Provider provider) =>
        new GraftException((AppParts.HasDesktop(provider) ? Phrase.Of($"The '{CliName(provider)}' command isn't installed.")
            : Phrase.Of($"The command of {ProgramName(provider)}, '{CliName(provider)}', wasn't found.")
                + (WindowsApp.Find(provider) is null ? "" : " " + Phrase.Of($"The {Providers.Label(provider)} app for Windows is another program."))) + " " + provider switch
        {
            Provider.Claude => Phrase.Of("Get Claude Code at claude.com/claude-code."),
            Provider.ChatGpt => Phrase.Of("It comes with the ChatGPT app. Install or update the app."),
            Provider.Antigravity => Phrase.Of("It doesn't come with the Antigravity app. Get Antigravity CLI at antigravity.google/download."),
            Provider.Kimi => Phrase.Of("Get Kimi Code at moonshotai.github.io/kimi-code. The older kimi-cli has the same name and can't keep accounts apart."),
            _ => Phrase.Of("Get Grok Build at docs.x.ai/build/overview. Other programs called grok aren't used."),
        });

    private static Desktop? Existing(string exe) => File.Exists(exe) ? new(exe, null) : null;

    private static Desktop? Packaged(string[] families)
    {
        foreach (var family in families)
        foreach (var name in NewestFirst(PackageNames(family)))
            if (PackageFolder(name) is { } folder && InFolder(folder, family) is { } app) return app;
        return null;
    }

    /// The app of a package whose files can be seen.
    internal static Desktop? InFolder(string folder, string family)
    {
        try
        {
            return FromManifest(folder, File.ReadAllText(Path.Combine(folder, "AppxManifest.xml")), family) is { } app && File.Exists(app.Exe) ? app : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException) { return null; }
    }

    /// What a program says of its version, which can be more than numbers. Null when it says nothing.
    public static string? VersionOf(string exe)
    {
        // A packaged program can carry Chromium's version instead.
        if (PackageOf(exe)?.Split('_') is [_, var packaged, ..]) return packaged;
        try { return FileVersionInfo.GetVersionInfo(exe).ProductVersion?.Trim() is { Length: > 0 } version ? version : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// The full name of the package a program is in: Name_version_processor_resource_publisher.
    internal static string? PackageOf(string exe)
    {
        var parts = exe.Split('\\');
        var store = Array.FindIndex(parts, p => p.Equals("WindowsApps", StringComparison.OrdinalIgnoreCase));
        // The links to packaged programs are in a folder of that name too.
        return store >= 0 && store + 1 < parts.Length && parts[store + 1] is var name && name.Split('_').Length == 5 ? name : null;
    }

    internal static Version? PackageVersion(string name) =>
        name.Split('_') is [_, var text, ..] && Version.TryParse(text, out var version)
            // Without this, 19.5 would come before 19.5.0.0.
            ? new(version.Major, version.Minor, Math.Max(version.Build, 0), Math.Max(version.Revision, 0)) : null;

    internal static IEnumerable<string> NewestFirst(IEnumerable<string> names) => names.OrderByDescending(PackageVersion);

    public static Desktop? FromManifest(string folder, string manifest, string family)
    {
        var app = XDocument.Parse(manifest).Descendants().FirstOrDefault(e => e.Name.LocalName == "Application");
        return app?.Attribute("Id")?.Value is { Length: > 0 } id && app.Attribute("Executable")?.Value is { Length: > 0 } exe
            ? new(Path.GetFullPath(Path.Combine(folder, exe)), family + "!" + id) : null;
    }

    // Package lookup and activation follow PackagedClaude.cs in Claude Graft,
    // (c) 2026 Aaditya Vitthal More, MIT.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackagesByPackageFamily(string family, ref uint count, nint[]? names, ref uint length, char[]? buffer);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackagePathByFullName(string name, ref uint length, char[]? path);
    private const int InsufficientBuffer = 122;

    /// The packages that are installed for this person.
    private static IEnumerable<string> PackageNames(string family)
    {
        uint count = 0, length = 0;
        if (GetPackagesByPackageFamily(family, ref count, null, ref length, null) != InsufficientBuffer) yield break;
        var names = new nint[count];
        var buffer = new char[length];
        if (GetPackagesByPackageFamily(family, ref count, names, ref length, buffer) != 0) yield break;
        foreach (var name in new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries).Take((int)count)) yield return name;
    }

    private static string? PackageFolder(string name)
    {
        uint size = 0;
        if (GetPackagePathByFullName(name, ref size, null) != InsufficientBuffer) return null;
        var path = new char[size];
        return GetPackagePathByFullName(name, ref size, path) == 0 ? new(path, 0, (int)size - 1) : null;
    }

    public static void Activate(string appUserModelId, string arguments)
    {
        var manager = (IApplicationActivationManager)new ApplicationActivationManager();
        var result = manager.ActivateApplication(appUserModelId, arguments, 2, out _);
        if (result < 0) throw new GraftException(Phrase.Of($"Windows couldn't open the app (0x{result:X8})."));
    }

    [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
    private class ApplicationActivationManager;

    [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationActivationManager
    {
        [PreserveSig] int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string id,
            [MarshalAs(UnmanagedType.LPWStr)] string arguments, int options, out uint processId);
    }
}
