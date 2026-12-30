using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Which version of an app for Windows is open, installed or waiting to be installed. It asks nobody but this PC.</summary>
public static class OpenApp
{
    /// Null when it has ended meanwhile.
    public static AppMain? MainOf(Provider app, Running.Entry entry)
    {
        if (app == Provider.Claude) return ClaudeApp.MainOf(entry);
        if (app is not (Provider.ChatGpt or Provider.Antigravity)) return null;
        try
        {
            using var process = Process.GetProcessById(entry.Id);
            return new(entry.Id, Running.StartOf(process), Parsed(Apps.VersionOf(entry.Exe)));
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return null; }
    }

    /// Null when it can't be read, and for Antigravity also while its installer is at work: it takes the program away first, and an account
    /// that opened before it ends would be in its way.
    public static Version? Installed(Provider app) => app == Provider.Claude ? ClaudeApp.Versions()?.Installed
        : app == Provider.Antigravity && IsInstalling() || Apps.FindDesktop(app) is not { } its ? null : Parsed(Apps.VersionOf(its.Exe));

    /// A newer version that the app or the Store has downloaded, and that is installed once somebody clicks for it. Null when there is none.
    public static Version? Waiting(Provider app)
    {
        if (Apps.FindDesktop(app) is not { } its) return null;
        if (app == Provider.Antigravity) return Parsed(Apps.VersionOf(its.Exe)) is { } installed && Downloaded(Pending) is { } next && next > installed ? next : null;
        return its.AppUserModelId is { } id && Apps.PackageOf(its.Exe) is { } package ? ClaudeApp.Waiting(package, id[..id.IndexOf('!')]) : null;
    }

    /// The app writes the name of the installer into a file beside it once it is whole.
    internal static Version? Downloaded(string folder)
    {
        return FileIn(folder) is { } name && Path.Combine(folder, name) is var file && File.Exists(file) ? Parsed(Apps.VersionOf(file)) : null;
    }

    private static string? FileIn(string folder)
    {
        try { return JsonFields.ReadFile(Path.Combine(folder, "update-info.json")) is { ValueKind: JsonValueKind.Object } about && about.Field("fileName").Text() is { Length: > 0 } name && Path.GetFileName(name) == name ? name : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// Whether one of these sessions is at work and ends with ChatGPT. The app runs a Codex of its own that has its sessions open. One in a terminal goes on without the app.
    public static bool HasWorkInChatGpt(IEnumerable<Agent> sessions) => HasWork(sessions, process => HookCall.Above(process, "ChatGPT") is not null);
    internal static bool HasWork(IEnumerable<Agent> sessions, Func<int, bool> isUnderApp) =>
        sessions.Any(s => s.State is AgentState.Working or AgentState.Waiting && (s.Terminal == 0 || isUnderApp(s.Terminal)));

    /// By the list of conversations that its app keeps. False also when that can't be read.
    public static bool IsAntigravityAtWork(Account account) => AntigravityWork.IsGoingInApp(Path.Combine(account.HomeDir ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini"), DateTimeOffset.Now);

    /// The numbers of all programs of that name, also of helpers. Much quicker than asking what each of them is.
    public static IReadOnlyList<int> Processes(Provider app) => app == Provider.Claude ? ClaudeApp.Processes() : Of(app == Provider.ChatGpt ? "ChatGPT" : "Antigravity");

    private static IReadOnlyList<int> Of(string name)
    {
        var found = Process.GetProcessesByName(name);
        try { return found.Select(p => p.Id).Order().ToList(); }
        finally { foreach (var process in found) process.Dispose(); }
    }

    /// Its installer runs as the file that was downloaded, which so far has one name for each kind of processor.
    private static bool IsInstalling() => new[] { "Antigravity-x64", "Antigravity-arm64", Path.GetFileNameWithoutExtension(FileIn(Pending) ?? "") }.Distinct().Any(name => name.Length > 0 && Of(name).Count > 0);
    private static string Pending => Path.Combine(Apps.Local, "antigravity-updater", "pending");

    /// Always with four numbers, as 2.43.1 is less than 2.43.1.0 for .NET, and the installer and the program can write it differently.
    internal static Version? Parsed(string? version) => Version.TryParse(version, out var its) ? new(its.Major, its.Minor, Math.Max(its.Build, 0), Math.Max(its.Revision, 0)) : null;
}
