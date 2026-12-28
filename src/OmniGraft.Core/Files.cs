using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace OmniGraft.Core;

public static class Files
{
    /// Only what Windows says about the error. The message of a program that didn't start also names its file or address and the folder it was started in.
    public static string Reason(Win32Exception e) => e.NativeErrorCode switch
    {
        193 or 216 => Phrase.Of("The file is damaged or isn’t a program for this PC."),
        // Some texts of Windows have a place for a name, which nobody fills in here.
        var code => new Win32Exception(code).Message is var text && Regex.IsMatch(text, @"%\d") ? Phrase.Of($"Error {code}.") : text,
    };

    public static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    public static bool Same(string a, string b)
    {
        try { return Full(a).Equals(Full(b), StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException) { return false; }
    }

    public static bool IsInside(string path, string root)
    {
        root = Full(root);
        if (!Path.EndsInDirectorySeparator(root)) root += Path.DirectorySeparatorChar;
        path = Full(path);
        return path.Length > root.Length && path.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    /// A junction or symbolic link, whether or not its target still exists.
    public static bool IsLink(string path)
    {
        var info = new DirectoryInfo(path);
        return info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint);
    }

    /// The path without links, short names or made-up drives in it. The same as Full when the folder can't be found.
    public static string Real(string path)
    {
        path = Full(path);
        // Without any right to read it. Folders open only with FILE_FLAG_BACKUP_SEMANTICS.
        using var handle = CreateFile(path, 0, 7, 0, 3, 0x02000000, 0);
        return handle.IsInvalid ? path : RealOf(handle) ?? path;
    }

    private static string? RealOf(SafeFileHandle handle)
    {
        var text = new char[short.MaxValue];
        return GetFinalPathNameByHandle(handle, text, text.Length, 0) is var length && (length <= 0 || length >= text.Length) ? null : Full(Plain(new string(text, 0, length)));
    }

    /// Without what Windows puts before a path to take it as it is.
    internal static string Plain(string path) => path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + path[8..] : path.StartsWith(@"\\?\") ? path[4..] : path;

    /// So that Windows takes a very long one too.
    private static string AsItIs(string path) => Plain(path) is var plain && plain.StartsWith(@"\\") ? @"\\?\UNC\" + plain[2..] : @"\\?\" + plain;

    /// What tells an open file from every other, or null when the drive doesn't say.
    internal static (long, long)? IdOf(SafeFileHandle file)
    {
        // FileIdInfo: the volume, then 16 bytes of the file.
        var data = new byte[24];
        return GetFileInformationByHandleEx(file, 18, data, data.Length) ? (BitConverter.ToInt64(data, 8), BitConverter.ToInt64(data, 16)) : null;
    }

    /// What tells the files in a folder apart by name, as one file can have several names. Read for the whole folder at once, since opening each file takes far longer. Empty when Windows doesn't say.
    internal static Dictionary<string, (uint Volume, long File)> IdsIn(string folder)
    {
        var ids = new Dictionary<string, (uint, long)>();
        using var handle = CreateFile(AsItIs(folder), 1, 7, 0, 3, 0x02000000, 0);
        if (handle.IsInvalid || !GetVolumeInformationByHandle(handle, 0, 0, out var volume, 0, 0, 0, 0)) return ids;
        var data = new byte[65536];
        // FileIdBothDirectoryInfo, which goes on where it ended.
        while (GetFileInformationByHandleEx(handle, 10, data, data.Length))
            for (var at = 0; ;)
            {
                var id = BitConverter.ToInt64(data, at + 96);
                // Some drives have none.
                if (id is not (0 or -1)) ids[System.Text.Encoding.Unicode.GetString(data, at + 104, BitConverter.ToInt32(data, at + 60))] = (volume, id);
                if (BitConverter.ToInt32(data, at) is not (> 0 and var next)) break;
                at += next;
            }
        return ids;
    }

    /// Keeps a folder from being moved or replaced while what is in it is listed and removed. Null when this path leads elsewhere by now, such as through a link.
    internal static SafeFileHandle? Hold(string folder, string real)
    {
        // To list it, while others may read and write in it. A link is opened as what it leads to, which has another path.
        var handle = CreateFile(AsItIs(folder), 1, 3, 0, 3, 0x02000000, 0);
        if (handle.IsInvalid)
            throw Marshal.GetLastPInvokeError() is var code && code is 2 or 3 ? new DirectoryNotFoundException() : new IOException(new Win32Exception(code).Message);
        if (RealOf(handle) is { } its && Same(its, real)) return handle;
        handle.Dispose();
        return null;
    }

    /// Windows won't replace a file while someone reads it, or open it while it is replaced.
    public static T Retry<T>(Func<T> action)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return action(); }
            catch (Exception e) when (attempt < 100 && (e is UnauthorizedAccessException || IsInUse(e))) { Thread.Sleep(20); }
        }
    }

    /// Gives a folder or a file another name. Windows says that access is denied while a program has something open in a folder, which can be over in a moment.
    internal static void Move(string from, string to)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { Directory.Move(from, to); return; }
            catch (Exception e) when (attempt < 100 && (e is UnauthorizedAccessException || IsInUse(e) || e is IOException && (e.HResult & 0xFFFF) == 5)) { Thread.Sleep(20); }
        }
    }

    private static readonly ConcurrentDictionary<string, bool> Seen = new(StringComparer.OrdinalIgnoreCase);

    /// Told before each wait for a file that is away, for the tests of one place only.
    internal static readonly AsyncLocal<Action<string>?> Awaited = new();

    /// The text of a file that WriteAtomic replaces, or null without one. For a moment Windows can say that a file isn't there while it is
    /// replaced, so one that was there before counts as gone only when it stays away for half a second.
    public static string? ReadIfThere(string path, Encoding? encoding = null) => ReadIfThere(path, encoding, FileShare.Read | FileShare.Delete);

    /// Whoever reads lets the file be replaced meanwhile and goes on reading the old one.
    internal static FileStream OpenToRead(string path, FileShare share = FileShare.Read | FileShare.Delete) => new(path, FileMode.Open, FileAccess.Read, share);

    internal static string? ReadIfThere(string path, Encoding? encoding, FileShare share)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var text = Retry(() =>
                {
                    using var reader = new StreamReader(OpenToRead(path, share), encoding ?? Encoding.UTF8);
                    return reader.ReadToEnd();
                });
                Seen[path] = true;
                return text;
            }
            catch (FileNotFoundException) when (attempt < 25 && Seen.ContainsKey(path)) { Awaited.Value?.Invoke(path); Thread.Sleep(20); }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                Seen.TryRemove(path, out _);
                return null;
            }
        }
    }

    /// Whether somebody has it open in a way that it can't be moved or deleted. Only asks for the right to, for up to two seconds.
    internal static bool IsHeld(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var handle = CreateFile(AsItIs(path), 0x10000, 7, 0, 3, 0x02200000, 0); // DELETE, shared with all, and a link itself
            if (!handle.IsInvalid || Marshal.GetLastPInvokeError() is not (32 or 33)) return false;
            if (attempt == 100) return true;
            Thread.Sleep(20);
        }
    }

    // ERROR_SHARING_VIOLATION and ERROR_LOCK_VIOLATION.
    internal static bool IsInUse(Exception e) => e is IOException && (e.HResult & 0xFFFF) is 32 or 33;

    /// Readers see the old file or the new one, never half of it.
    public static void WriteAtomic(string path, string text) => WriteAtomic(path, Encoding.UTF8.GetBytes(text));

    /// With isPrivate, other users of the PC can't read it, whatever the folder lets them.
    /// With isChecked, what is there stays when the new file can't be read back as it was written.
    public static void WriteAtomic(string path, ReadOnlySpan<byte> bytes, bool replace = true, bool isPrivate = false, bool isChecked = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            // Not CreateNew: seen on Windows 11 build 26300 to fail with "already exists" in a folder reached through a junction.
            using (var file = new FileStream(temp, FileMode.Create))
            {
                // Before anything is in it.
                if (isPrivate) OnlyForMe(temp);
                file.Write(bytes);
                // On the disk before the rename, or a power cut could leave an empty file.
                file.Flush(flushToDisk: true);
            }
            if (isChecked && !bytes.SequenceEqual(Retry(() => File.ReadAllBytes(temp)))) throw new InvalidDataException();
            Retry(() => { if (!replace || !TakePlace(temp, path)) File.Move(temp, path, replace); return true; });
        }
        finally { File.Delete(temp); }
    }

    /// Puts a file in the place of another at once, also while that one is being read. File.Move waits for a moment in which nobody reads it, and with several readers
    /// that could take seconds. False when Windows or the drive can't, or a program has it open and doesn't allow it.
    private static bool TakePlace(string from, string to)
    {
        using var handle = CreateFile(AsItIs(Full(from)), 0x10000, 7, 0, 3, 0x00200000, 0); // DELETE, and a link itself
        if (handle.IsInvalid) return false;
        var name = Encoding.Unicode.GetBytes(AsItIs(Full(to)));
        // FILE_RENAME_INFO: the flags, no folder that the name begins at, its length and the name, with an end.
        var info = new byte[20 + name.Length + 2];
        BitConverter.TryWriteBytes(info, 0x1 | 0x2); // REPLACE_IF_EXISTS, POSIX_SEMANTICS
        BitConverter.TryWriteBytes(info.AsSpan(16), name.Length);
        name.CopyTo(info, 20);
        return SetFileInformationByHandle(handle, 22, info, info.Length); // FileRenameInfoEx
    }

    private static void OnlyForMe(string file)
    {
        using var me = WindowsIdentity.GetCurrent();
        var access = new FileSecurity();
        access.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var who in new[] { me.User!, new(WellKnownSidType.LocalSystemSid, null), new(WellKnownSidType.BuiltinAdministratorsSid, null) })
            access.AddAccessRule(new(who, FileSystemRights.FullControl, AccessControlType.Allow));
        new FileInfo(file).SetAccessControl(access);
    }

    /// Has Windows store what is written into a folder from now on in less space. Not every disk can, and then nothing changes.
    public static void Compress(string folder)
    {
        using var handle = CreateFile(folder, 0xC0000000, 7, 0, 3, 0x02000000, 0);
        // FSCTL_SET_COMPRESSION with COMPRESSION_FORMAT_DEFAULT.
        if (!handle.IsInvalid) DeviceIoControl(handle, 0x0009C040, [1, 0], 2, 0, 0, out _, 0);
    }

    /// Folders that nothing has been put into for a day, so that no one is still at work on them.
    internal static IReadOnlyList<string> Abandoned(string place, string ending) => !Directory.Exists(place) ? [] :
        Directory.EnumerateDirectories(place, "*" + ending).Where(f => DateTime.UtcNow - Directory.GetLastWriteTimeUtc(f) > TimeSpan.FromDays(1)).ToList();

    /// Whether the disk of a folder, which can be on another PC, still has this much room. Yes when Windows doesn't say.
    public static bool HasRoom(string folder, long needed)
    {
        for (var at = Path.GetFullPath(folder); at is not null; at = Path.GetDirectoryName(at))
            if (GetDiskFreeSpaceEx(Path.EndsInDirectorySeparator(at) ? at : at + Path.DirectorySeparatorChar, out var free, 0, 0)) return free >= (ulong)Math.Max(0, needed);
        return true;
    }
    [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceEx(string folder, out ulong free, nint total, nint allFree);

    /// Deletes a folder, dropping links inside it without touching their targets.
    public static void DeleteTree(string path)
    {
        var info = new DirectoryInfo(path);
        if (!info.Exists) return;
        if (!info.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            if (info.Attributes.HasFlag(FileAttributes.ReadOnly)) info.Attributes &= ~FileAttributes.ReadOnly;
            foreach (var child in info.GetDirectories()) DeleteTree(child.FullName);
            foreach (var file in info.GetFiles())
            {
                if (file.IsReadOnly) file.IsReadOnly = false;
                file.Delete();
            }
        }
        Directory.Delete(path);
    }

    // Adapted from Junction.cs in Claude Graft, (c) 2026 Aaditya Vitthal More, MIT.
    // Symbolic links need administrator rights; junctions do not.
    public static void CreateJunction(string link, string target)
    {
        target = Path.GetFullPath(target);
        if (target.StartsWith(@"\\")) throw new IOException(Phrase.Of("A junction needs a local target."));
        if (Path.Exists(link)) throw new IOException(Phrase.Of($"{link} already exists."));
        // Made under another name and then renamed, so that two openings of an account
        // at once can't undo each other's link, and a crash can't leave an empty folder in its place.
        var temp = link + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Directory.CreateDirectory(temp);
        try
        {
            var substitute = Encoding.Unicode.GetBytes(@"\??\" + target);
            var display = Encoding.Unicode.GetBytes(target);
            var data = new byte[20 + substitute.Length + display.Length];
            BitConverter.GetBytes(0xA0000003u).CopyTo(data, 0);
            BitConverter.GetBytes((ushort)(data.Length - 8)).CopyTo(data, 4);
            BitConverter.GetBytes((ushort)substitute.Length).CopyTo(data, 10);
            BitConverter.GetBytes((ushort)(substitute.Length + 2)).CopyTo(data, 12);
            BitConverter.GetBytes((ushort)display.Length).CopyTo(data, 14);
            substitute.CopyTo(data, 16);
            display.CopyTo(data, 18 + substitute.Length);
            using (var handle = CreateFile(temp, 0x40000000, 0, 0, 3, 0x02200000, 0))
                if (handle.IsInvalid || !DeviceIoControl(handle, 0x000900A4, data, data.Length, 0, 0, out _, 0))
                    throw new IOException(Phrase.Of($"Could not link {link}."), new Win32Exception(Marshal.GetLastWin32Error()));
            Directory.Move(temp, link);
        }
        catch { Directory.Delete(temp); throw; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security,
        uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int kind, [Out] byte[] data, int size);

    [DllImport("kernel32.dll")]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int kind, byte[] data, int size);

    [DllImport("kernel32.dll", EntryPoint = "GetVolumeInformationByHandleW")]
    private static extern bool GetVolumeInformationByHandle(SafeFileHandle handle, nint name, int nameSize, out uint serial, nint longest, nint flags, nint system, int systemSize);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetFinalPathNameByHandle(SafeFileHandle handle, [Out] char[] path, int length, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] input, int inputLength,
        nint output, int outputLength, out int returned, nint overlapped);
}
