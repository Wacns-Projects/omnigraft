using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace OmniGraft.Core;

public static class Shortcuts
{
    public sealed record Link(string Target, string Arguments, string Icon);

    /// Creates a desktop shortcut running: launcherExe --open provider name. Returns its path.
    public static string Create(Account account, string launcherExe) =>
        Create(account, launcherExe, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            AccountIcon.For(account, AccountStore.DefaultRoot));

    internal static string ArgumentsFor(Account account) => $"--open {Providers.Key(account.Provider)} {account.Name}";
    internal static string TitleFor(Account account) => $"{Providers.Label(account.Provider)} ({account.Name})";

    private static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    private static string Pinned => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");

    /// Has the shortcuts on the desktop and the pinned buttons open the account under its new name. Never throws: one that can't be changed says when it is opened that the name is gone.
    public static void Renamed(Account was, Account now, string launcherExe)
    {
        // A copy with accounts of its own must not touch the person's.
        if (now.LimitsOnly || Environment.GetEnvironmentVariable("OMNIGRAFT_HOME") is not (null or "")) return;
        var icon = AccountIcon.For(now, AccountStore.DefaultRoot);
        Renamed(was, now, launcherExe, Desktop, icon, movesFile: true);
        // Windows finds a pinned one by the name of its file.
        Renamed(was, now, launcherExe, Pinned, icon, movesFile: false);
    }

    internal static void Renamed(Account was, Account now, string launcherExe, string folder, string? icon, bool movesFile)
    {
        if (!Path.IsPathRooted(folder) || !Directory.Exists(folder)) return;
        string[] files;
        try { files = Directory.GetFiles(folder, "*.lnk"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        foreach (var file in files)
            try
            {
                if (!Opens(file, launcherExe, ArgumentsFor(was))) continue;
                var link = (IShellLink)new ShellLink();
                ((IPersistFile)link).Load(file, 2); // 2: for reading and writing.
                link.SetArguments(ArgumentsFor(now));
                link.SetDescription(AboutOf(now));
                if (icon is not null) link.SetIconLocation(icon, 0);
                Taskbar.Identify(link, now);
                ((IPersistFile)link).Save(file, true);
                SHChangeNotify(0x2000, 0x1005, file, 0); // As in Repair.
                // One that the person called something else keeps that name.
                var (old, name) = (TitleFor(was), Path.GetFileNameWithoutExtension(file));
                if (!movesFile || !name.StartsWith(old, StringComparison.OrdinalIgnoreCase) || name.Length > old.Length && !(name[old.Length] == ' ' && int.TryParse(name[(old.Length + 1)..], out _))) continue;
                var place = Path.Combine(folder, TitleFor(now) + ".lnk");
                for (var n = 2; Path.Exists(place) && !Files.Same(place, file); n++) place = Path.Combine(folder, $"{TitleFor(now)} {n}.lnk");
                File.Move(file, place);
            }
            catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException) { }
    }

    private static string AboutOf(Account account) => Phrase.Bare(Phrase.Of($"Opens {Providers.Label(account.Provider)} as {account.Name}"));

    private static string StartMenu =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "OmniGraft accounts");

    /// Gives every extra account an entry in the Start menu, and takes away those of accounts that are gone.
    /// True when a shortcut had to be repaired.
    public static bool SyncStartMenu(IReadOnlyList<Account> accounts, string launcherExe)
    {
        string? Icon(Account account) => AccountIcon.For(account, AccountStore.DefaultRoot);
        return Sync(accounts, launcherExe, StartMenu, Icon)
            | Repair(accounts, launcherExe, Desktop, Icon)
            | Repair(accounts, launcherExe, Pinned, Icon);
    }

    /// Installing an update gives every shortcut to OmniGraft its own icon and app ID, the accounts' too.
    internal static bool Repair(IReadOnlyList<Account> accounts, string launcherExe, string folder, Func<Account, string?> icon)
    {
        var repaired = false;
        if (!Directory.Exists(folder)) return repaired;
        string[] files;
        try { files = Directory.GetFiles(folder, "*.lnk"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return repaired; }
        foreach (var file in files)
        {
            try
            {
                if (!OpensAny(file, launcherExe)
                    || accounts.FirstOrDefault(a => a is { IsDefault: false, LimitsOnly: false } && Opens(file, launcherExe, ArgumentsFor(a))) is not { } account
                    || icon(account) is not { } own || Files.Same(Read(file).Icon, own)) continue;
                var link = (IShellLink)new ShellLink();
                ((IPersistFile)link).Load(file, 2); // 2: for reading and writing.
                link.SetIconLocation(own, 0);
                Taskbar.Identify(link, account);
                ((IPersistFile)link).Save(file, true);
                repaired = true;
                SHChangeNotify(0x2000, 0x1005, file, 0); // SHCNE_UPDATEITEM, SHCNF_PATHW | SHCNF_FLUSH: the taskbar remembers the old ID.
            }
            // The shortcut still works, with a plainer icon. The others get theirs.
            catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        return repaired;
    }

    /// The updater gives every shortcut to OmniGraft its own icon and app ID. For the accounts' shortcuts that would put the windows of open accounts
    /// under one button of the taskbar until they are repaired. It can't write to one that is only for reading, so they are that while it works.
    public static void Shield(string launcherExe) => Shield(launcherExe, Places);

    /// Afterwards they are as before, so that people can rename, unpin and delete them.
    public static void Unshield(string launcherExe) => Unshield(launcherExe, Places);

    internal static void Shield(string launcherExe, IEnumerable<(string Folder, bool Below)> places) => SetOnlyRead(true, launcherExe, places);
    internal static void Unshield(string launcherExe, IEnumerable<(string Folder, bool Below)> places) => SetOnlyRead(false, launcherExe, places);

    /// Where the updater looks for shortcuts, and whether also in the folders below.
    private static IEnumerable<(string Folder, bool Below)> Places =>
        [(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), false), (Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), true),
         (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned"), true)];

    private static void SetOnlyRead(bool on, string launcherExe, IEnumerable<(string Folder, bool Below)> places)
    {
        foreach (var (folder, below) in places.Where(p => Path.IsPathRooted(p.Folder)))
        {
            string[] files;
            try { files = Directory.GetFiles(folder, "*.lnk", new EnumerationOptions { RecurseSubdirectories = below, AttributesToSkip = FileAttributes.ReparsePoint }); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var file in files)
                try
                {
                    var its = File.GetAttributes(file);
                    if (its.HasFlag(FileAttributes.ReadOnly) != on && OpensAny(file, launcherExe)) File.SetAttributes(file, on ? its | FileAttributes.ReadOnly : its & ~FileAttributes.ReadOnly);
                }
                // It is repaired after the update then.
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern void SHChangeNotify(int what, uint flags, string file, nint other);

    public static void ClearStartMenu(string launcherExe) => Sync([], launcherExe, StartMenu, _ => null);

    internal static bool Sync(IEnumerable<Account> accounts, string launcherExe, string folder, Func<Account, string?> icon)
    {
        var repaired = false;
        var wanted = accounts.Where(a => a is { IsDefault: false, LimitsOnly: false }).ToList();
        try
        {
            if (Directory.Exists(folder))
                foreach (var file in Directory.GetFiles(folder, "*.lnk"))
                    if (OpensAny(file, launcherExe) && !wanted.Any(a => Opens(file, launcherExe, ArgumentsFor(a)))) File.Delete(file);
            repaired = Repair(wanted, launcherExe, folder, icon);
            foreach (var account in wanted)
            {
                var path = Path.Combine(folder, TitleFor(account) + ".lnk");
                if (Path.Exists(path)) continue;
                Directory.CreateDirectory(folder);
                Create(account, launcherExe, folder, icon(account));
            }
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        // The accounts can still be opened from OmniGraft.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or GraftException) { }
        return repaired;
    }

    private static bool OpensAny(string path, string target)
    {
        try { return Read(path) is var link && Files.Same(link.Target, target) && link.Arguments.StartsWith("--open ", StringComparison.Ordinal); }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    /// A shortcut of the same name that opens something else is left alone, and this one gets a number.
    public static string Create(Account account, string launcherExe, string folder, string? icon = null)
    {
        account.RefuseIfOnlyRead();
        // Windows gives no Desktop inside an Antigravity account, and the current folder would be used instead.
        if (folder.Length == 0)
            throw new GraftException(Phrase.Of("Windows didn't say where your desktop is. Create the shortcut from the OmniGraft window or an ordinary terminal."));
        launcherExe = Path.GetFullPath(launcherExe);
        var arguments = ArgumentsFor(account);
        var title = TitleFor(account);
        var path = Path.Combine(folder, title + ".lnk");
        for (var n = 2; Path.Exists(path) && !Opens(path, launcherExe, arguments); n++)
            path = Path.Combine(folder, $"{title} {n}.lnk");
        try
        {
            var link = (IShellLink)new ShellLink();
            link.SetPath(launcherExe);
            link.SetArguments(arguments);
            link.SetWorkingDirectory(Path.GetDirectoryName(launcherExe)!);
            link.SetDescription(AboutOf(account));
            link.SetIconLocation(icon ?? IconFor(Apps.FindDesktop(account.Provider), launcherExe), 0);
            if (!account.IsDefault) Taskbar.Identify(link, account);
            ((IPersistFile)link).Save(path, true);
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new GraftException(Phrase.Of($"The shortcut couldn't be saved in {folder}. Check that the folder exists and that you can save files there."));
        }
        return path;
    }

    /// A Store app's folder changes with every update, so its icon would go missing.
    public static string IconFor(Apps.Desktop? app, string launcherExe) =>
        app is not null && !app.Exe.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) ? app.Exe : launcherExe;

    public static Link Read(string path)
    {
        var link = (IShellLink)new ShellLink();
        ((IPersistFile)link).Load(path, 0);
        var target = new StringBuilder(1024);
        var arguments = new StringBuilder(1024);
        var icon = new StringBuilder(1024);
        link.GetPath(target, target.Capacity, 0, 4); // 4: as stored, without looking for a moved file.
        link.GetArguments(arguments, arguments.Capacity);
        link.GetIconLocation(icon, icon.Capacity, out _);
        return new(target.ToString(), arguments.ToString(), icon.ToString());
    }

    private static bool Opens(string path, string target, string arguments)
    {
        try
        {
            var link = Read(path);
            return Files.Same(link.Target, target) && link.Arguments.Equals(arguments, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    // Methods are in vtable order, so the unused ones have to stay.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLink
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, nint findData, uint flags);
        void GetIDList(out nint list);
        void SetIDList(nint list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int size);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder folder, int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int size);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int show);
        void SetShowCmd(int show);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(nint window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
