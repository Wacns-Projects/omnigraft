using System.Diagnostics;
using System.Management;

namespace OmniGraft.Core;

/// <summary>Which accounts are open, read from the apps' own command lines.</summary>
public static class Running
{
    public sealed record Entry(int Id, string Exe, string CommandLine);

    public static List<Entry> Snapshot()
    {
        using var search = new ManagementObjectSearcher(
            "SELECT ProcessId, ExecutablePath, CommandLine FROM Win32_Process " +
            "WHERE Name='claude.exe' OR Name='ChatGPT.exe' OR Name='Antigravity.exe'");
        using var results = search.Get();
        return results.Cast<ManagementObject>()
            .Where(p => p["CommandLine"] is string && p["ExecutablePath"] is string)
            .Select(p => new Entry((int)(uint)p["ProcessId"], (string)p["ExecutablePath"], (string)p["CommandLine"]))
            .ToList();
    }

    /// The main process holding an account's profile, if it is open.
    public static int? Find(Account account, IEnumerable<Entry> processes, Apps.Desktop? app)
    {
        if (app is null) return null;
        foreach (var process in processes)
        {
            // claude.exe is also the name of the command line; only the desktop app's own file counts.
            if (!SameApp(process.Exe, app)) continue;
            var args = CommandLine.Parse(process.CommandLine);
            if (args.Any(a => a.StartsWith("--type=", StringComparison.Ordinal))) continue;
            var folder = CommandLine.Option(args, "--user-data-dir");
            if (account.IsDefault ? folder is null : folder is not null && Files.Same(folder, account.DataDir!))
                return process.Id;
        }
        return null;
    }

    // A copy still open from before a Store update runs from the old version's folder.
    private static bool SameApp(string exe, Apps.Desktop app)
    {
        if (Files.Same(exe, app.Exe)) return true;
        if (app.AppUserModelId is not { } id)
            // Squirrel keeps the running version in app-<version> beside its launcher.
            return Files.IsInside(exe, Path.GetDirectoryName(app.Exe)!)
                && Path.GetFileName(Path.GetDirectoryName(exe)!).StartsWith("app-", StringComparison.OrdinalIgnoreCase);
        var family = id[..id.IndexOf('!')];
        var split = family.LastIndexOf('_');
        return exe.Contains(@"\WindowsApps\" + family[..split] + "_", StringComparison.OrdinalIgnoreCase)
            && exe.Contains("__" + family[(split + 1)..] + @"\app\", StringComparison.OrdinalIgnoreCase)
            && Path.GetFileName(exe).Equals(Path.GetFileName(app.Exe), StringComparison.OrdinalIgnoreCase)
            && Path.GetFileName(Path.GetDirectoryName(exe)!).Equals("app", StringComparison.OrdinalIgnoreCase);
    }

    public static int? Find(Account account) => Find(account, Snapshot(), Apps.FindDesktop(account.Provider));

    /// Asks the app to close as if its window were closed. False if it is still open afterwards.
    public static bool Close(Account account, TimeSpan wait)
    {
        if (Find(account) is not { } id) return true;
        try
        {
            using var process = Process.GetProcessById(id);
            process.CloseMainWindow();
            return process.WaitForExit(wait);
        }
        catch (ArgumentException) { return true; }
    }
}
