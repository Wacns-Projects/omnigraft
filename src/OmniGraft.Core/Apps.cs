using System.Runtime.InteropServices;
using System.Xml.Linq;

namespace OmniGraft.Core;

/// <summary>Where each vendor's programs are. Looked up on every launch, because
/// a Store update moves the folder.</summary>
public static class Apps
{
    public sealed record Desktop(string Exe, string? AppUserModelId);

    internal static readonly string[] ClaudeFamilies = ["Claude_pzs8sxrjxfjjc", "AnthropicPBC.Claude_fnn82j28hfe8t"];
    private static readonly string[] ChatGptFamilies = ["OpenAI.Codex_2p2nqsd0c76g0"];

    // Windows works these folders out from USERPROFILE, which is an account's own folder
    // when OmniGraft is started from inside an Antigravity account.
    internal static string Local => Environment.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } local
        ? local : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static string Roaming => Environment.GetEnvironmentVariable("APPDATA") is { Length: > 0 } roaming
        ? roaming : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static Desktop? FindDesktop(Provider provider) => provider switch
    {
        Provider.Claude => Existing(Path.Combine(Local, "AnthropicClaude", "claude.exe")) ?? Packaged(ClaudeFamilies),
        Provider.ChatGpt => Packaged(ChatGptFamilies),
        _ => Existing(Path.Combine(Local, "Programs", "antigravity", "Antigravity.exe")),
    };

    public static Desktop RequireDesktop(Provider provider) => FindDesktop(provider)
        ?? throw new GraftException($"{Providers.Label(provider)} for Windows isn't installed.");

    public static string CliName(Provider provider) => provider switch
    {
        Provider.Claude => "claude",
        Provider.ChatGpt => "codex",
        _ => "agy",
    };

    public static string? FindCli(Provider provider)
    {
        var exe = CliName(provider) + ".exe";
        var known = provider switch
        {
            Provider.Claude => Path.Combine(Home, ".local", "bin", exe),
            Provider.ChatGpt => Path.Combine(Local, "Programs", "OpenAI", "Codex", "bin", exe),
            _ => Path.Combine(Local, "agy", "bin", exe),
        };
        if (File.Exists(known)) return known;
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(folder => folder.Trim('"', ' '))
            // A relative entry would run whatever is in the current folder.
            .Where(Path.IsPathFullyQualified).Select(folder =>
                Path.Combine(folder, exe) is var file && File.Exists(file) ? file : provider == Provider.ChatGpt ? CodexOfNpm(folder) : null)
            .FirstOrDefault(found => found is not null) ?? (provider == Provider.ChatGpt ? CodexOfTheApp(exe) : null);
    }

    /// The app's own goes first here: the app saved the sign-in, and an installed command can be too old for it.
    public static string? FindCodexForLimits() => FindCodexForLimits(FindDesktop(Provider.ChatGpt) is not null);

    /// Copies left behind by an app that was removed never update, so they don't go first.
    internal static string? FindCodexForLimits(bool appInstalled) => (appInstalled ? CodexOfTheApp("codex.exe") : null) ?? FindCli(Provider.ChatGpt);

    /// npm puts a script on the PATH that starts the program in a package for this kind of processor.
    // The places follow CodexClient.swift in Codex Account Switcher, (c) 2026 liuzhao1225, MIT.
    private static string? CodexOfNpm(string folder)
    {
        if (!File.Exists(Path.Combine(folder, "codex.cmd"))) return null;
        var (cpu, machine) = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? ("arm64", "aarch64") : ("x64", "x86_64");
        var modules = Path.Combine(folder, "node_modules");
        return (from packages in new[] { Path.Combine(modules, "@openai", "codex", "node_modules"), modules }
                from last in new[] { "bin", "codex" }
                select Path.Combine(packages, "@openai", "codex-win32-" + cpu, "vendor", machine + "-pc-windows-msvc", last, "codex.exe")).FirstOrDefault(File.Exists);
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
        new GraftException($"The '{CliName(provider)}' command isn't installed. " + provider switch
        {
            Provider.Claude => "Get Claude Code at claude.com/claude-code.",
            Provider.ChatGpt => "It comes with the ChatGPT app. Install or update the app.",
            _ => "It doesn't come with the Antigravity app. Get Antigravity CLI at antigravity.google/download.",
        });

    private static Desktop? Existing(string exe) => File.Exists(exe) ? new(exe, null) : null;

    private static Desktop? Packaged(string[] families)
    {
        foreach (var family in families)
        foreach (var folder in PackageFolders(family))
        {
            try
            {
                if (FromManifest(folder, File.ReadAllText(Path.Combine(folder, "AppxManifest.xml")), family) is { } app
                    && File.Exists(app.Exe)) return app;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException) { }
        }
        return null;
    }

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

    private static IEnumerable<string> PackageFolders(string family)
    {
        uint count = 0, length = 0;
        const int insufficientBuffer = 122;
        if (GetPackagesByPackageFamily(family, ref count, null, ref length, null) != insufficientBuffer) yield break;
        var names = new nint[count];
        var buffer = new char[length];
        if (GetPackagesByPackageFamily(family, ref count, names, ref length, buffer) != 0) yield break;
        foreach (var name in new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries).Take((int)count))
        {
            uint size = 0;
            if (GetPackagePathByFullName(name, ref size, null) != insufficientBuffer) continue;
            var path = new char[size];
            if (GetPackagePathByFullName(name, ref size, path) == 0) yield return new string(path, 0, (int)size - 1);
        }
    }

    public static void Activate(string appUserModelId, string arguments)
    {
        var manager = (IApplicationActivationManager)new ApplicationActivationManager();
        var result = manager.ActivateApplication(appUserModelId, arguments, 2, out _);
        if (result < 0) throw new GraftException($"Windows couldn't open the app (0x{result:X8}).");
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
