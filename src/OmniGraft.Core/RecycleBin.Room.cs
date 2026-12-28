using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace OmniGraft.Core;

/// <summary>What the Recycle Bin of one drive holds now, and how much it may hold before Windows deletes the oldest things in it for good.</summary>
internal sealed record BinState(string Drive, long Most, long Used, IReadOnlySet<string> Items)
{
    public long Room => Math.Max(0, Most - Used);
}

internal static partial class RecycleBin
{
    /// Of the drive on which a file or folder really is. Throws when Windows doesn't say all of it.
    internal static BinState StateFor(string path)
    {
        var place = new char[32768];
        if (!GetVolumePathName(Files.Real(path), place, place.Length)) throw new IOException(Phrase.Of("Windows doesn’t say on which drive it is."));
        var drive = Text(place);
        var name = new char[64];
        if (!GetVolumeNameForVolumeMountPoint(drive, name, name.Length) || Text(name) is not { Length: > 12 } volume) throw new IOException(Phrase.Of($"Windows doesn’t say which drive {Short(drive)} is."));
        var info = new Info { Size = Marshal.SizeOf<Info>() };
        if (SHQueryRecycleBin(drive, ref info) != 0) throw new IOException(Phrase.Of($"Windows doesn’t say what is in the Recycle Bin of {Short(drive)}."));
        return new(Short(drive), MostOf(volume[(volume.IndexOf('{'))..volume.IndexOf('}')] + "}", drive), info.Bytes, ItemsOn(drive));
    }

    private static long MostOf(string volume, string drive)
    {
        using var key = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\{volume}");
        if (key?.GetValue("MaxCapacity") is not int megabytes)
            throw new IOException(Phrase.Of($"Windows doesn’t say how much the Recycle Bin of {Short(drive)} may hold. Right-click it on the desktop, choose Properties, set a size for this drive and press OK. Then try again."));
        var most = (long)(uint)megabytes << 20;
        // Whoever looks after the PC can set a share of the drive, which goes before it.
        foreach (var from in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var rules = from.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer");
            if (rules?.GetValue("RecycleBinSize") is int share and >= 0 and <= 100) most = Math.Min(most, new DriveInfo(drive).TotalSize / 100 * share);
        }
        return most;
    }

    /// By the names they have in there, each of which is given only once. One that was put back or deleted has lost its other half.
    private static HashSet<string> ItemsOn(string drive)
    {
        using var me = WindowsIdentity.GetCurrent();
        var folder = Path.Combine(drive, "$Recycle.Bin", me.User!.Value);
        return !Directory.Exists(folder) ? [] : Directory.EnumerateFiles(folder, "$I*", new EnumerationOptions { AttributesToSkip = 0 }).Select(f => Path.GetFileName(f)[2..])
            .Where(n => Path.Exists(Path.Combine(folder, "$R" + n))).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static string Text(char[] text) => new(text, 0, Math.Max(0, Array.IndexOf(text, '\0')));
    private static string Short(string drive) => Path.TrimEndingDirectorySeparator(drive) is { Length: > 0 } its ? its.TrimEnd('\\') : drive;

    [StructLayout(LayoutKind.Sequential)] private struct Info { public int Size; public long Bytes, Count; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHQueryRecycleBinW")] private static extern int SHQueryRecycleBin(string drive, ref Info info);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetVolumePathNameW", SetLastError = true)] private static extern bool GetVolumePathName(string path, [Out] char[] drive, int length);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetVolumeNameForVolumeMountPointW", SetLastError = true)] private static extern bool GetVolumeNameForVolumeMountPoint(string drive, [Out] char[] name, int length);
}
