namespace OmniGraft.Core;

/// <summary>What is installed of one app: the desktop app and the command. The paths are the PC's own.</summary>
public sealed record AppCheck(Provider App, string? Desktop, string? DesktopVersion, Version? Waiting, string? Command, string? CommandVersion);

/// <summary>What `omnigraft doctor` finds on this PC. It holds paths with the person's user name, so it is for this PC only. What can be shared is ProblemReport.</summary>
public sealed record Checkup(IReadOnlyList<AppCheck> Apps, string Folder, bool HasFolder, OwnBrowser.Browser? Browser, int Added, string? AccountsProblem)
{
    /// Needs nothing of OmniGraft's own.
    public static IReadOnlyList<AppCheck> AppsNow() =>
    [
        .. Enum.GetValues<Provider>().Select(p =>
        {
            var (desktop, command) = (Core.Apps.FindDesktop(p)?.Exe, Core.Apps.FindCli(p));
            return new AppCheck(p, desktop, VersionOf(desktop), p == Provider.Claude ? ClaudeApp.Versions()?.Waiting : null, command, VersionOf(command));
        }),
    ];

    public static Checkup Of(AccountStore store, IReadOnlyList<AppCheck>? apps = null, Func<OwnBrowser.Browser?>? browser = null)
    {
        var (added, problem) = (0, (string?)null);
        try { added = store.Saved().Count; }
        catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { problem = e.Message; }
        return new(apps ?? AppsNow(), store.Root, Directory.Exists(store.Root), (browser ?? (() => OwnBrowser.Installed().FirstOrDefault()))(), added, problem);
    }

    private static string? VersionOf(string? exe) => exe is null ? null : Core.Apps.VersionOf(exe);
}
