using System.ComponentModel;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;

namespace OmniGraft.Core;

/// <summary>Finds the window a command runs in: its terminal, or the app that started it.</summary>
public static class SessionWindow
{
    /// Whether it was found and brought forward. Only works for a program that is in front itself.
    public static bool Show(Agent agent, bool guesses = true)
    {
        if (Find(agent, guesses) is not { } window) return false;
        if (IsIconic(window)) ShowWindow(window, 9); // SW_RESTORE
        return SetForegroundWindow(window);
    }

    /// The window in front, and whether the person is there: something was typed or clicked not long ago.
    /// 0 for our own windows and the taskbar, which only come in front of what the person is at.
    public static (nint Window, bool IsUsed) Front()
    {
        var used = UnusedFor() <= TimeSpan.FromMinutes(2);
        var front = GetForegroundWindow();
        GetWindowThreadProcessId(front, out var owner);
        return (front != 0 && owner != (uint)Environment.ProcessId && !TaskbarWindows.Contains(ClassOf(front)) ? GetAncestor(front, 3) : 0, used);
    }

    /// How long nobody has typed, clicked or moved the mouse. Zero when Windows doesn't say.
    public static TimeSpan UnusedFor()
    {
        var input = new LastInput { Size = 8 };
        return GetLastInputInfo(ref input) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - input.Time)) : TimeSpan.Zero;
    }

    private static readonly string[] TaskbarWindows = ["Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland"];
    private static string ClassOf(nint window)
    {
        var name = new char[128];
        return new(name, 0, GetClassName(window, name, name.Length));
    }
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, char[] name, int size);

    /// Which window a session of Codex is in can change when one of these does.
    public static IReadOnlyList<int> CodexProcesses()
    {
        var ids = new List<int>();
        foreach (var process in Process.GetProcessesByName("codex")) using (process) ids.Add(process.Id);
        return ids.Order().ToList();
    }

    /// Codex doesn't record its process. When it isn't known otherwise and all that run are in one window, it is that one, unless only a sure answer will do.
    public static nint? Find(Agent agent, bool guesses = true)
    {
        var parents = Parents();
        return Find(agent, guesses, id => Of(id, parents), CodexProcesses);
    }

    internal static nint? Find(Agent agent, bool guesses, Func<int, nint?> windowOf, Func<IReadOnlyList<int>> codex)
    {
        if (agent.Process > 0) return windowOf(agent.Process);
        if (agent.Terminal > 0 && windowOf(agent.Terminal) is { } its) return its;
        return guesses && agent.Home.Provider == Provider.ChatGpt && codex().Select(windowOf).Distinct().ToList() is [{ } only] ? only : null;
    }

    /// A terminal hosts consoles of programs it didn't start, and can have several windows, so the console is asked first.
    private static nint? Of(int process, Dictionary<int, (int Parent, string Name, DateTime Start)> all) => OfConsole(process) ?? OfParents(process, all);

    private static readonly Lock Console = new();
    private delegate bool ConsoleEvent(uint what);
    private static readonly ConsoleEvent Stays = what => what < 2; // CTRL_C_EVENT, CTRL_BREAK_EVENT
    [DllImport("kernel32.dll")] private static extern bool SetConsoleCtrlHandler(ConsoleEvent handler, bool add);
    private static nint? OfConsole(int process)
    {
        // Safer than to join the console ourselves, which would end us if it were closed just then.
        if (ConsoleHelper.Shared is { } helper) return helper.Ask(process) is { Window: not 0 and var found } && IsShown(found) ? found : null;
        lock (Console)
        {
            // One of our own, such as in a command, would have to be given up for it.
            if (GetConsoleWindow() != 0) return null;
            // Ctrl+C there, just now, would end us too.
            SetConsoleCtrlHandler(Stays, true);
            if (!AttachConsole(process)) { SetConsoleCtrlHandler(Stays, false); return null; }
            try { return GetAncestor(GetConsoleWindow(), 3) is var root && root != 0 && IsShown(root) ? root : null; } // GA_ROOTOWNER
            finally { FreeConsole(); SetConsoleCtrlHandler(Stays, false); }
        }
    }

    private static nint? OfParents(int process, Dictionary<int, (int Parent, string Name, DateTime Start)> all)
    {
        var windows = new Dictionary<int, nint>();
        EnumWindows((window, _) =>
        {
            // The front one comes first.
            if (IsShown(window)) { GetWindowThreadProcessId(window, out var owner); windows.TryAdd((int)owner, window); }
            return true;
        }, 0);
        return Above(process, all, windows.ContainsKey) is { } found ? windows[found] : null;
    }

    /// The process itself or the nearest one above it that has a window. Windows' own desktop starts everything, so its windows say nothing.
    internal static int? Above(int process, IReadOnlyDictionary<int, (int Parent, string Name, DateTime Start)> all, Func<int, bool> hasWindow)
    {
        for (var steps = 0; steps < 30 && all.TryGetValue(process, out var its) && !its.Name.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase); steps++)
        {
            if (hasWindow(process)) return process;
            // The number of a parent that ended can belong to a newer program.
            if (!all.TryGetValue(its.Parent, out var above) || above.Start > its.Start || its.Parent == process) return null;
            process = its.Parent;
        }
        return null;
    }

    private static Dictionary<int, (int Parent, string Name, DateTime Start)> Parents()
    {
        try
        {
            using var search = new ManagementObjectSearcher("SELECT ProcessId, ParentProcessId, Name, CreationDate FROM Win32_Process");
            using var results = search.Get();
            return results.Cast<ManagementObject>().Where(p => p["CreationDate"] is string)
                .ToDictionary(p => (int)(uint)p["ProcessId"], p => ((int)(uint)p["ParentProcessId"], (string)p["Name"], ManagementDateTimeConverter.ToDateTime((string)p["CreationDate"])));
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException) { return []; }
    }

    private static bool IsShown(nint window) => IsWindowVisible(window) && GetWindow(window, 4) == 0 && (GetWindowLong(window, -20) & 0x80) == 0; // GW_OWNER, WS_EX_TOOLWINDOW

    private struct LastInput { public uint Size, Time; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput last);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    private delegate bool WindowSeen(nint window, nint data);
    [DllImport("kernel32.dll")] private static extern bool AttachConsole(int process);
    [DllImport("kernel32.dll")] private static extern bool FreeConsole();
    [DllImport("kernel32.dll")] private static extern nint GetConsoleWindow();
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint which);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowSeen seen, nint data);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int how);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint which);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
}
