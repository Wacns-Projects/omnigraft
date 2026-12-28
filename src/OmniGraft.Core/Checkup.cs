namespace OmniGraft.Core;

/// <summary>What is installed of one app: the desktop app and the command. The paths are the PC's own.</summary>
public sealed record AppCheck(Provider App, string? Desktop, string? DesktopVersion, Version? Waiting, string? Command, string? CommandVersion)
{
    /// The maker's app for Windows is here, which OmniGraft can't open as an account yet. Only for an app that it knows by its command.
    public bool HasOther { get; init; }
}

/// <summary>What `omnigraft doctor` finds on this PC. It holds paths with the person's user name, so it is for this PC only. What can be shared is ProblemReport.</summary>
public sealed record Checkup(IReadOnlyList<AppCheck> Apps, string Folder, bool HasFolder, OwnBrowser.Browser? Browser, int Added, string? AccountsProblem)
{
    /// Needs nothing of OmniGraft's own.
    public static IReadOnlyList<AppCheck> AppsNow() =>
        Enum.GetValues<Provider>().Select(AppNow).ToList();

    public static AppCheck AppNow(Provider app)
    {
        var desktop = Core.Apps.FindDesktop(app)?.Exe;
        var command = Core.Apps.FindCli(app, desktop is not null);
        return new(app, desktop, VersionOf(desktop), app == Provider.Claude ? ClaudeApp.Versions()?.Waiting : null, command, VersionOf(command)) { HasOther = WindowsApp.Find(app) is not null };
    }

    public static Checkup Of(AccountStore store, IReadOnlyList<AppCheck>? apps = null, Func<OwnBrowser.Browser?>? browser = null)
    {
        var (added, problem) = (0, (string?)null);
        try { added = store.Saved().Count; }
        catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { problem = e.Message; }
        return new(apps ?? AppsNow(), store.Root, Directory.Exists(store.Root), (browser ?? (() => OwnBrowser.Installed().FirstOrDefault()))(), added, problem);
    }

    private static string? VersionOf(string? exe) => exe is null ? null : Core.Apps.VersionOf(exe);
}
