using OmniGraft.Core;

/// <summary>What `omnigraft doctor` writes. The apps come first, as it is asked for when something is broken: a folder of OmniGraft that can't be used must not hide them.</summary>
internal static class DoctorView
{
    /// The output is often shown to others, so it has no names of accounts, and no folder of the person, unless names is chosen.
    /// Hands back whether nothing needs the person: the list of accounts is fine, and so is what the health check found.
    public static bool Write(TextWriter to, Func<IReadOnlyList<AppCheck>> apps, Func<AccountStore> store, Func<string?> launcher, Func<OwnBrowser.Browser?>? browserOf = null, Func<IReadOnlyList<AppCheck>, HealthResult>? health = null, bool names = false, InternetChoice? choice = null)
    {
        string Place(string text) => names ? text : ProfilePaths.Hide(text, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        var its = apps();
        foreach (var line in Table.Lines(["APP", "DESKTOP APP", "COMMAND"], its.Select(a => new[]
        {
            Providers.Label(a.App), !AppParts.HasDesktop(a.App) ? a.HasOther ? "found, not used" : "-" : Installed(a.Desktop, a.DesktopVersion) + (a.Waiting is { } waits ? $" ({waits} downloaded)" : ""), $"{Apps.CliName(a.App)}: {Installed(a.Command, a.CommandVersion)}",
        }))) to.WriteLine(line);
        to.WriteLine();
        var found = Checkup.Of(store(), its, browserOf);
        to.WriteLine($"OmniGraft folder:  {Place(found.Folder)}{(found.HasFolder ? "" : " (made when you add the first account)")}");
        to.WriteLine($"Shortcuts:         {(launcher() is { } place ? "open " + Place(place) : "not available, OmniGraft.exe was not found")}");
        to.WriteLine($"Browser for 'web': {(found.Browser is { } browser ? $"{browser.Name}, {Place(browser.Exe)}" : "not found, needs Microsoft Edge or Google Chrome")}");
        to.WriteLine($"Accounts file:     {(found.AccountsProblem is { } problem ? $"problem. {Place(problem)}" : $"fine, {found.Added} added")}");
        if (health is null) return found.AccountsProblem is null;
        // What is above is there at once. The internet can take a while.
        to.WriteLine();
        to.WriteLine("Checking for problems...");
        to.WriteLine(HealthCheck.AsksWith(choice ?? new()));
        to.Flush();
        var result = health(its);
        Write(to, result, names);
        return found.AccountsProblem is null && result.Of(HealthLevel.NeedsYou).Count == 0;
    }

    /// The same findings, groups and words as in Settings > Help and about.
    internal static void Write(TextWriter to, HealthResult result, bool names)
    {
        foreach (var level in Enum.GetValues<HealthLevel>())
        {
            if (result.Of(level) is not { Count: > 0 } its) continue;
            to.WriteLine();
            to.WriteLine(HealthCheck.HeadingOf(level));
            foreach (var one in its)
            {
                to.WriteLine("  " + one.Title);
                if (level == HealthLevel.Fine) continue;
                if (one.Meaning.Length > 0) to.WriteLine("    " + one.Meaning);
                foreach (var account in one.Accounts) to.WriteLine($"    Account: {(names && !account.IsDefault ? $"{Providers.Label(account.Provider)}, {account.Name}" : LogEntry.Called(account))}");
                if (one.File is { } file) to.WriteLine("    File: " + (names ? file : Path.GetFileName(file)));
                if (one.Step is { } step) to.WriteLine("    Next: " + step.Tell);
            }
        }
        if (names || !result.Findings.Any(f => f.Level != HealthLevel.Fine && (f.Accounts.Any(a => !a.IsDefault) || f.File is not null))) return;
        to.WriteLine();
        to.WriteLine("'omnigraft doctor --names' shows the names of the accounts and where the files are.");
    }

    private static string Installed(string? exe, string? version) => exe is null ? "not found" : version is null ? "found" : "found, " + version;
}
