using System.ComponentModel;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;

namespace OmniGraft.Core;

/// <summary>What came of asking an app to close. Hidden means it has no window left but still runs.</summary>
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
            throw new GraftException(Phrase.Of("Windows couldn't say which accounts are open. Try again, or restart the PC if it keeps happening."));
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
    public static int? Find(Account account, IEnumerable<Entry> processes, Apps.Desktop? app) => FindEntry(account, processes, app)?.Id;

    public static Entry? FindEntry(Account account, IEnumerable<Entry> processes, Apps.Desktop? app)
    {
        // Whether another tool has its folder open is no business of ours, nor is closing it.
        if (app is null || account.LimitsOnly) return null;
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
                return process;
        }
        return null;
    }

    /// Whether the app is open with a folder that none of these accounts of it has, such as that of another tool.
    public static bool HasOther(IReadOnlyList<Account> accounts, IEnumerable<Entry> processes, Apps.Desktop app) => processes.Any(p =>
        SameApp(p.Exe, app) && CommandLine.Parse(p.CommandLine) is var args && !args.Any(a => a.StartsWith("--type=", StringComparison.Ordinal)) && !RunsScript(args)
        && !accounts.Any(a => FindEntry(a, [p], app) is not null));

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

    /// Whether the program has no window on screen or in the taskbar. It may have no icon by the clock either:
    /// ChatGPT's has a fixed ID, so Windows shows it for one copy only.
    public static bool IsHidden(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return process.MainWindowHandle == 0;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return false; }
    }

    /// Ends the app for good, the way Windows does when someone signs out: it is told to save, given a moment, then stopped.
    public static void Quit(Account account)
    {
        if (Find(account) is not { } id) return;
        try
        {
            using var process = Process.GetProcessById(id);
            var work = Held(AgentWork(Tree(), id));
            try
            {
                Quit(process, TimeSpan.FromSeconds(4));
                foreach (var left in work)
                    try { left.Kill(); }
                    catch (Exception e) when (e is InvalidOperationException or Win32Exception) { } // It ended with the app.
            }
            finally { foreach (var left in work) left.Dispose(); }
        }
        catch (ArgumentException) { } // It closed in between.
    }

    internal sealed record Node(int Id, int Parent, string Name, DateTime Started);

    /// What the app's codex agent runs, and the agent itself. They can outlive the app.
    /// An editor or browser opened from the app's window is not among them.
    internal static List<int> AgentWork(IReadOnlyList<Node> all, int app)
    {
        // Windows reuses numbers, so a real child is also younger than its parent.
        IEnumerable<Node> Children(Node parent) => all.Where(n => n.Parent == parent.Id && n.Id != parent.Id && n.Started >= parent.Started);
        var found = new List<int>();
        if (all.FirstOrDefault(n => n.Id == app) is not { } main) return found;
        // The agent is started by the app itself or by one of its helpers, which have the app's name.
        List<Node> own = [main];
        for (var i = 0; i < own.Count; i++)
            own.AddRange(Children(own[i]).Where(n => n.Name.Equals(main.Name, StringComparison.OrdinalIgnoreCase) && !own.Contains(n)).ToList());
        var next = new Queue<Node>(own.SelectMany(Children).Where(n => n.Name.Equals("codex.exe", StringComparison.OrdinalIgnoreCase)));
        while (next.TryDequeue(out var node))
        {
            if (found.Contains(node.Id)) continue;
            found.Add(node.Id);
            foreach (var child in Children(node)) next.Enqueue(child);
        }
        return found;
    }

    private static List<Node> Tree()
    {
        try
        {
            using var search = new ManagementObjectSearcher("SELECT ProcessId, ParentProcessId, Name, CreationDate FROM Win32_Process");
            using var results = search.Get();
            return results.Cast<ManagementObject>().Where(p => p["CreationDate"] is string)
                .Select(p => new Node((int)(uint)p["ProcessId"], (int)(uint)p["ParentProcessId"], (string)p[nameof(Node.Name)],
                    ManagementDateTimeConverter.ToDateTime((string)p["CreationDate"]))).ToList();
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException) { return []; }
    }

    /// Holding on to a process keeps its number from being given to another one.
    private static List<Process> Held(List<int> ids)
    {
        var held = new List<Process>();
        foreach (var id in ids)
            try
            {
                var process = Process.GetProcessById(id);
                _ = process.SafeHandle;
                held.Add(process);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { }
        return held;
    }

    internal static void Quit(Process process, TimeSpan wait)
    {
        try
        {
            TellToEnd(process, evenIfRefused: true);
            if (process.WaitForExit(wait)) return;
            // Its helpers end by themselves when they lose it.
            process.Kill();
            if (process.WaitForExit(TimeSpan.FromSeconds(5))) return;
        }
        catch (InvalidOperationException) { return; } // It closed in between.
        catch (Win32Exception) { }
        throw new GraftException(Phrase.Of("Windows wouldn't let OmniGraft stop it. It may be running as administrator."));
    }

    /// What Windows says to a program that it needs closed, for an update as an example. Its windows can refuse.
    /// Hands back whether there was a window to say it to.
    internal static bool TellToEnd(Process process, bool evenIfRefused)
    {
        var windows = new List<nint>();
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var owner);
            if (owner == process.Id) windows.Add(window);
            return true;
        }, 0);
        const uint queryEnd = 0x11, end = 0x16, abortIfHung = 2;
        const nint closeApp = 1;
        var refused = false;
        foreach (var window in windows) refused |= SendMessageTimeout(window, queryEnd, 0, closeApp, abortIfHung, 1000, out var agrees) != 0 && agrees == 0;
        if (refused && !evenIfRefused) return true;
        foreach (var window in windows) SendMessageTimeout(window, end, 1, closeApp, abortIfHung, 1000, out _);
        return windows.Count > 0;
    }

    /// Asks the app to end, also one without a window, and says whether it has. It is never stopped.
    public static bool AskToEnd(Account account, TimeSpan wait)
    {
        if (Find(account) is not { } id) return true;
        try
        {
            using var process = Process.GetProcessById(id);
            return AskToEnd(id, StartOf(process), wait);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return true; } // It has ended.
        catch (Win32Exception) { return false; } // It runs as administrator.
    }

    /// Asks a program to end, and says whether it has. It is never stopped, and another one that got its number is left alone.
    public static bool AskToEnd(int id, DateTimeOffset started, TimeSpan wait)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            if (StartOf(process) != started) return true;
            TellToEnd(process, evenIfRefused: false);
            return process.WaitForExit(wait);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return true; } // It has ended.
        catch (Win32Exception) { return false; } // It runs as administrator.
    }

    internal static DateTimeOffset StartOf(Process process) => new(process.StartTime);

    /// When the program ended, once it has. Windows tells it, so nothing is asked again and again. Null when it can't be watched.
    public static async Task<DateTimeOffset?> EndOf(int id, DateTimeOffset started, CancellationToken cancel)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            if (StartOf(process) != started) return DateTimeOffset.Now;
            await process.WaitForExitAsync(cancel).ConfigureAwait(false);
            return new(process.ExitTime);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return DateTimeOffset.Now; } // Since it was seen.
        catch (Win32Exception) { return null; }
    }

    private delegate bool WindowSeen(nint window, nint data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowSeen seen, nint data);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static extern nint SendMessageTimeout(nint window, uint message, nint first, nint second, uint flags, uint wait, out nint result);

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

    public static CloseResult Close(Process process, TimeSpan wait) => Close(process, wait, TimeSpan.FromSeconds(5));
    /// Tests give a slow PC more time to end after its window is gone.
    internal static CloseResult Close(Process process, TimeSpan wait, TimeSpan hidden)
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
                else if (waited.Elapsed - (hiddenAt ??= waited.Elapsed) >= hidden) return CloseResult.Hidden;
                if (waited.Elapsed >= wait) return hiddenAt is null ? CloseResult.StillOpen : CloseResult.Hidden;
            }
        }
        catch (InvalidOperationException) { return CloseResult.Closed; } // It closed in between.
        catch (Win32Exception) { return CloseResult.StillOpen; } // It runs as administrator.
    }
}
