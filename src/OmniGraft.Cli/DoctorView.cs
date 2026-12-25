using OmniGraft.Core;

/// <summary>What `omnigraft doctor` writes. The apps come first, as it is asked for when something is broken: a folder of OmniGraft that can't be used must not hide them.</summary>
internal static class DoctorView
{
    /// Hands back whether the list of accounts is fine.
    public static bool Write(TextWriter to, Func<IReadOnlyList<AppCheck>> apps, Func<AccountStore> store, Func<string?> launcher, Func<OwnBrowser.Browser?>? browserOf = null)
    {
        var its = apps();
        foreach (var line in Table.Lines(["APP", "DESKTOP APP", "COMMAND"], its.Select(a => new[]
        {
            Providers.Label(a.App), Installed(a.Desktop, a.DesktopVersion) + (a.Waiting is { } waits ? $" ({waits} downloaded)" : ""), $"{Apps.CliName(a.App)}: {Installed(a.Command, a.CommandVersion)}",
        }))) to.WriteLine(line);
        to.WriteLine();
        var found = Checkup.Of(store(), its, browserOf);
        to.WriteLine($"OmniGraft folder:  {found.Folder}{(found.HasFolder ? "" : " (made when you add the first account)")}");
        to.WriteLine($"Shortcuts:         {(launcher() is { } place ? "open " + place : "not available, OmniGraft.exe was not found")}");
        to.WriteLine($"Browser for 'web': {(found.Browser is { } browser ? $"{browser.Name}, {browser.Exe}" : "not found, needs Microsoft Edge or Google Chrome")}");
        to.WriteLine($"Accounts file:     {(found.AccountsProblem is { } problem ? $"problem. {problem}" : $"fine, {found.Added} added")}");
        return found.AccountsProblem is null;
    }

    private static string Installed(string? exe, string? version) => exe is null ? "not found" : version is null ? "found" : "found, " + version;
}
