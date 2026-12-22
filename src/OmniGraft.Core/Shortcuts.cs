using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace OmniGraft.Core;

public static class Shortcuts
{
    public sealed record Link(string Target, string Arguments, string Icon);

    /// Creates a desktop shortcut running: launcherExe --open provider name. Returns its path.
    public static string Create(Account account, string launcherExe) =>
        Create(account, launcherExe, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));

    /// A shortcut of the same name that opens something else is left alone, and this one gets a number.
    public static string Create(Account account, string launcherExe, string folder)
    {
        // Windows gives no Desktop inside an Antigravity account, and the current folder would be used instead.
        if (folder.Length == 0)
            throw new GraftException("Windows didn't say where your desktop is. Create the shortcut from the OmniGraft window or an ordinary terminal.");
        launcherExe = Path.GetFullPath(launcherExe);
        var label = Providers.Label(account.Provider);
        var arguments = $"--open {Providers.Key(account.Provider)} {account.Name}";
        var title = $"{label} ({account.Name})";
        var path = Path.Combine(folder, title + ".lnk");
        for (var n = 2; Path.Exists(path) && !Opens(path, launcherExe, arguments); n++)
            path = Path.Combine(folder, $"{title} {n}.lnk");
        try
        {
            var link = (IShellLink)new ShellLink();
            link.SetPath(launcherExe);
            link.SetArguments(arguments);
            link.SetWorkingDirectory(Path.GetDirectoryName(launcherExe)!);
            link.SetDescription($"Opens {label} as {account.Name}");
            link.SetIconLocation(IconFor(Apps.FindDesktop(account.Provider), launcherExe), 0);
            ((IPersistFile)link).Save(path, true);
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new GraftException($"The shortcut couldn't be saved in {folder}. Check that the folder exists and that you can save files there.");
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
