using System.Diagnostics;
using System.Runtime.InteropServices;
using OmniGraft.Core;

namespace OmniGraft.App;

/// Whose window is in front.
internal partial interface IBackend
{
    /// The account that the window of an app belongs to, or null for any other window. Asked about every second.
    Account? AccountOf(nint window, IReadOnlyList<Account> accounts);
}

internal sealed partial class LiveBackend
{
    private static readonly string[] AppNames = ["claude", "ChatGPT", "Antigravity"];
    private (nint Window, uint Process, string Accounts)? askedOf;
    private Account? answered;

    /// An app has one main process for each account, and its windows belong to that one. What was started with which folder is only asked for a window of those apps, and once for each.
    public Account? AccountOf(nint window, IReadOnlyList<Account> accounts)
    {
        GetWindowThreadProcessId(window, out var process);
        if (process == 0) return null;
        var asked = (window, process, string.Join('\n', accounts.Select(Figures.KeyOf)));
        if (askedOf == asked) return answered;
        var its = IsOfAnApp(process) ? Find(process, accounts) : null;
        (askedOf, answered) = (asked, its);
        return its;
    }

    private static bool IsOfAnApp(uint process)
    {
        try { using var its = Process.GetProcessById((int)process); return AppNames.Contains(its.ProcessName, StringComparer.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
    }

    private static Account? Find(uint process, IReadOnlyList<Account> accounts)
    {
        var all = Running.Snapshot();
        return accounts.Where(a => !a.LimitsOnly).FirstOrDefault(a => Running.Find(a, all, Apps.FindDesktop(a.Provider)) == (int)process);
    }

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
}

internal partial class DemoBackend
{
    public Account? AccountOf(nint window, IReadOnlyList<Account> accounts) => null;
}
