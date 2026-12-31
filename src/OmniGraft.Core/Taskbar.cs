using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace OmniGraft.Core;

/// <summary>Gives each extra account's windows a taskbar button of their own. Windows stacks windows by app ID,
/// and every copy of an app has the same one until its window is given another. Pinning the button then
/// reopens that account.</summary>
// The approach follows WindowIdentity.cs in Claude Graft, (c) 2026 Aaditya Vitthal More, MIT.
public static class Taskbar
{
    private const string Ours = "OmniGraft.Account.";
    private static readonly Guid Family = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
    private const uint RelaunchCommand = 2, RelaunchIcon = 3, RelaunchName = 4, AppId = 5;

    /// Follows the folder, so that renaming an account keeps its button and pins.
    public static string IdOf(Account account) => Ours + Providers.Key(account.Provider) + "."
        + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Files.Full(account.DataDir!).ToUpperInvariant())))[..12];

    /// True when the account has a window and it was seen to. The default account is left alone.
    /// <param name="again">Also when nothing changed. While an update has the accounts' shortcuts under one ID, Windows puts their windows under one button,
    /// and it sorts them anew only when a window is given its ID once more. It then goes on showing the icon that the shortcut had meanwhile,
    /// so the window gets another ID for a moment, which makes the button anew.</param>
    public static bool Dress(Account account, int process, string launcherExe, string root, bool again = false)
    {
        if (account.IsDefault) return false;
        var windows = WindowsOf(process);
        foreach (var window in windows)
        {
            try { Dress(window, account, launcherExe, root, again); WindowNames.Look(window, account, AccountIcon.For(account, root)); }
            // It closed in between, or runs as administrator.
            catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException) { }
        }
        return windows.Count > 0;
    }

    internal static void Dress(nint window, Account account, string launcherExe, string root, bool again = false, Action? pause = null,
        Func<bool>? claudeGraftRuns = null)
    {
        var id = Read(window, AppId);
        // Another tool has already given it one. Claude Graft does so without asking whether there was one, and leaves it behind when it ends,
        // so the account's own pin would open a window that shows as Claude Graft's. While it runs it has the say, or the button would go back and forth.
        if (id is not null && !id.StartsWith(Ours, StringComparison.Ordinal)
            && !(id.StartsWith(ClaudeGraft.WindowId, StringComparison.Ordinal) && !(claudeGraftRuns ?? ClaudeGraft.IsRunning)())) return;
        var command = $"\"{launcherExe}\" {Shortcuts.ArgumentsFor(account)}";
        var icon = AccountIcon.For(account, root) ?? launcherExe;
        if (!again && id == IdOf(account) && Read(window, RelaunchCommand) == command)
        {
            // The person chose another mark for the account. Only then is one of ours another file.
            if (Read(window, RelaunchIcon) is not { } had || had == icon + ",0" || !had.StartsWith(Path.Combine(root, "icons") + @"\", StringComparison.OrdinalIgnoreCase)) return;
            again = true;
        }
        if (again && id is not null)
        {
            Write(window, (AppId, IdOf(account) + ".Moment"));
            // Windows needs a moment to notice. Should OmniGraft end here, the next look at the windows gives the right one.
            (pause ?? (() => Thread.Sleep(700)))();
        }
        // The ID comes last: the button is redrawn when it changes.
        Write(window, (RelaunchCommand, command), (RelaunchName, Shortcuts.TitleFor(account)), (RelaunchIcon, icon + ",0"), (AppId, IdOf(account)));
    }

    /// Waits for a newly opened account's window. For when the OmniGraft window, which watches for them, may not be running.
    public static void DressWhenShown(Account account, string launcherExe, string root, TimeSpan wait)
    {
        if (account.IsDefault) return;
        var waited = Stopwatch.StartNew();
        do
        {
            if (Running.Find(account) is { } id && Dress(account, id, launcherExe, root)) return;
            Thread.Sleep(500);
        } while (waited.Elapsed < wait);
    }

    internal static string? Read(nint window, uint key)
    {
        var store = Open(window);
        try
        {
            var name = new PropertyKey(Family, key);
            store.GetValue(ref name, out var value);
            try { return value.Type == 31 ? Marshal.PtrToStringUni(value.Text) : null; } // VT_LPWSTR
            finally { PropVariantClear(ref value); }
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    internal static void Write(nint window, params (uint Key, string Text)[] values)
    {
        var store = Open(window);
        try { Write(store, values); }
        finally { Marshal.ReleaseComObject(store); }
    }

    /// Gives a shortcut the ID of its account's windows, so that they share one button.
    internal static void Identify(object shortcut, Account account) => Write((IPropertyStore)shortcut, (AppId, IdOf(account)));

    private static void Write(IPropertyStore store, params (uint Key, string Text)[] values)
    {
        foreach (var (key, text) in values)
        {
            var name = new PropertyKey(Family, key);
            var value = new PropVariant { Type = 31, Text = Marshal.StringToCoTaskMemUni(text) };
            try { store.SetValue(ref name, ref value); }
            finally { PropVariantClear(ref value); }
        }
        store.Commit();
    }

    private static IPropertyStore Open(nint window)
    {
        var id = typeof(IPropertyStore).GUID;
        Marshal.ThrowExceptionForHR(SHGetPropertyStoreForWindow(window, ref id, out var store));
        return store;
    }

    /// The windows that have a taskbar button.
    private static List<nint> WindowsOf(int process)
    {
        var found = new List<nint>();
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var owner);
            if (owner == process && IsWindowVisible(window) && HasButton(window)) found.Add(window);
            return true;
        }, 0);
        return found;
    }

    private static bool HasButton(nint window) => GetWindow(window, 4) == 0 && (GetWindowLong(window, -20) & 0x80) == 0; // GW_OWNER, WS_EX_TOOLWINDOW

    /// Tells when one of the apps shows a window. Has to be called, and kept, on a thread with a message loop.
    public sealed class Watcher : IDisposable
    {
        private readonly WinEvent handler; // Held, or it would be collected while Windows still calls it.
        private readonly nint hook;

        public Watcher(Action shown)
        {
            handler = (_, _, window, item, child, _, _) =>
            {
                if (item == 0 && child == 0 && HasButton(window) && IsOneOfTheApps(window)) shown();
            };
            hook = SetWinEventHook(0x8002, 0x8002, 0, handler, 0, 0, 2); // EVENT_OBJECT_SHOW, WINEVENT_SKIPOWNPROCESS
        }

        private static bool IsOneOfTheApps(nint window)
        {
            var name = new StringBuilder(32);
            GetClassName(window, name, name.Capacity);
            if (!name.ToString().StartsWith("Chrome_WidgetWin_", StringComparison.Ordinal)) return false;
            GetWindowThreadProcessId(window, out var id);
            try
            {
                using var process = Process.GetProcessById((int)id);
                return process.ProcessName.ToLowerInvariant() is "chatgpt" or "claude" or "antigravity";
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
        }

        public void Dispose() => UnhookWinEvent(hook);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey(Guid family, uint id) { public Guid Family = family; public uint Id = id; }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public nint Text; }

    // Methods are in vtable order, so the unused ones have to stay.
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropVariant value);
        void SetValue(ref PropertyKey key, ref PropVariant value);
        void Commit();
    }

    private delegate bool WindowSeen(nint window, nint data);
    private delegate void WinEvent(nint hook, uint what, nint window, int item, int child, uint thread, uint time);

    [DllImport("shell32.dll")] private static extern int SHGetPropertyStoreForWindow(nint window, ref Guid id, out IPropertyStore store);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant value);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowSeen seen, nint data);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint which);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int size);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint first, uint last, nint module, WinEvent handler, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
}
