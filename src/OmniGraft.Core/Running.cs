using System.ComponentModel;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;

namespace OmniGraft.Core;

/// <summary>What came of asking an app to close. Hidden means it has no window left but still runs, by the clock.</summary>
public enum CloseResult { Closed, Hidden, StillOpen }

/// <summary>Which accounts are open, read from the apps' own command lines.</summary>
public static class Running
{
    public sealed record Entry(int Id, string Exe, string CommandLine);

    public static List<Entry> Snapshot() => Snapshot(Query, AnyOpen);

    // Failing rather than answering "nothing is open" follows WindowsProcessQuery.cs in Claude Graft,
    // (c) 2026 Aaditya Vitthal More, MIT. An account could otherwise be removed while in use.
    public static List<Entry> Snapshot(Func<List<Entry>> query, Func<bool> anyOpen)
    {
        try { return query(); }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException)
        {
            if (!anyOpen()) return [];
            throw new GraftException("Windows couldn't say which accounts are open. Try again, or restart the PC if it keeps happening.");
        }
    }

    private static bool AnyOpen()
    {
        var found = new[] { "claude", "ChatGPT", "Antigravity" }.SelectMany(Process.GetProcessesByName).ToList();
        foreach (var process in found) process.Dispose();
        return found.Count > 0;
    }

    private static List<Entry> Query()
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
            if (account.IsDefault && RunsScript(args)) continue;
            var folder = CommandLine.Option(args, "--user-data-dir");
            if (account.IsDefault ? folder is null : folder is not null
                && Path.IsPathFullyQualified(folder) && Files.Same(folder, account.DataDir!))
                return process.Id;
        }
        return null;
    }

    // Antigravity and ChatGPT also run scripts for their agents with their own program, as Node.
    // Only names that are surely scripts count, because an app can be started with a document to open.
    private static bool RunsScript(string[] args) =>
        args.Skip(1).FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) is { } first
            ? first is "-" or "-e" or "-p" or "-pe" or "-r" or "-c"
                || Path.GetExtension(first).ToLowerInvariant() is ".js" or ".mjs" or ".cjs" or ".ts" or ".mts" or ".cts"
            : args.Any(a => a.StartsWith("--eval=", StringComparison.Ordinal) || a.StartsWith("--print=", StringComparison.Ordinal));

    // A copy still open from before a Store update runs from the old version's folder.
    private static bool SameApp(string exe, Apps.Desktop app)
    {
        if (Files.Same(exe, app.Exe)) return true;
        if (app.AppUserModelId is not { } id)
            // Squirrel keeps the running version in app-<version> beside its launcher.
            return Path.GetDirectoryName(exe) is { } version && Path.GetDirectoryName(version) is { } parent
                && Files.Same(parent, Path.GetDirectoryName(app.Exe)!)
                && Path.GetFileName(version).StartsWith("app-", StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(exe).Equals(Path.GetFileName(app.Exe), StringComparison.OrdinalIgnoreCase);
        var family = id[..id.IndexOf('!')];
        var split = family.LastIndexOf('_');
        return InPackage(exe) is var (package, program) && InPackage(app.Exe) is var (_, current)
            && program.Equals(current, StringComparison.OrdinalIgnoreCase)
            && package.StartsWith(family[..split] + "_", StringComparison.OrdinalIgnoreCase)
            && package.EndsWith("__" + family[(split + 1)..], StringComparison.OrdinalIgnoreCase);
    }

    /// The package folder's name, and the program's place inside it.
    private static (string Package, string Program)? InPackage(string exe)
    {
        const string store = @"\WindowsApps\";
        var start = exe.IndexOf(store, StringComparison.OrdinalIgnoreCase);
        if (start < 0) return null;
        var parts = exe[(start + store.Length)..].Split('\\', 2);
        return parts.Length == 2 ? (parts[0], parts[1]) : null;
    }

    public static int? Find(Account account) => Find(account, Snapshot(), Apps.FindDesktop(account.Provider));

    /// Whether the program has no window on screen or in the taskbar, only its icon by the clock.
    public static bool IsHidden(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return process.MainWindowHandle == 0;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return false; }
    }

    /// Asks the app to close as if its window were closed.
    public static CloseResult Close(Account account, TimeSpan wait)
    {
        if (Find(account) is not { } id) return CloseResult.Closed;
        try
        {
            using var process = Process.GetProcessById(id);
            return Close(process, wait);
        }
        catch (ArgumentException) { return CloseResult.Closed; }
    }

    public static CloseResult Close(Process process, TimeSpan wait)
    {
        try
        {
            if (process.HasExited) return CloseResult.Closed;
            // Without a window there is nothing to ask, so waiting would not help.
            if (process.MainWindowHandle == 0) return CloseResult.Hidden;
            process.CloseMainWindow();
            var waited = Stopwatch.StartNew();
            TimeSpan? hiddenAt = null;
            while (true)
            {
                if (process.WaitForExit(200)) return CloseResult.Closed;
                process.Refresh();
                if (process.MainWindowHandle != 0) hiddenAt = null;
                // An app that is quitting also hides its window first, then takes a moment to save.
                else if (waited.Elapsed - (hiddenAt ??= waited.Elapsed) >= TimeSpan.FromSeconds(5)) return CloseResult.Hidden;
                if (waited.Elapsed >= wait) return hiddenAt is null ? CloseResult.StillOpen : CloseResult.Hidden;
            }
        }
        catch (InvalidOperationException) { return CloseResult.Closed; } // It closed in between.
        catch (Win32Exception) { return CloseResult.StillOpen; } // It runs as administrator.
    }
}
