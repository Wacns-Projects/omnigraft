using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace OmniGraft.Core;

/// <summary>Says where a link leads without going there, as Windows would go on to another computer without a word.</summary>
internal static partial class PathLinks
{
    private const uint Mounted = 0xA0000003, Symbolic = 0xA000000C;
    /// Whatever has this bit stands for another place. Files in the cloud and small ones of Windows are marked too, but lead nowhere.
    private const uint LeadsAway = 0x20000000;

    [GeneratedRegex(@"^\\\?\?\\Volume\{[0-9a-f-]{36}\}\\?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Drive();

    /// <summary>"" when Windows stays on this path, and null for a link that can't be read or isn't understood, which nobody may go through. IsAllowed is for a path on another
    /// computer or in a Linux: that one follows its own junctions, and any other link there would be followed from here.</summary>
    public static string? Target(string path, bool isAllowed)
    {
        var data = new byte[16 << 10];
        // Without any right to read it, and as it is. What Windows shows of a link can say something else than where it leads, so that isn't used.
        using var handle = CreateFile(path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path, 0, 7, 0, 3, 0x02200000, 0);
        if (handle.IsInvalid || !DeviceIoControl(handle, 0x000900A8, 0, 0, data, data.Length, out var length, 0) || length < 8) return null;
        var tag = BitConverter.ToUInt32(data);
        if ((tag & LeadsAway) == 0) return "";
        if (isAllowed) return tag == Mounted ? "" : null;
        var names = tag switch { Mounted => 16, Symbolic => 20, _ => 0 };
        if (names == 0 || length < names) return null;
        var (from, size) = (names + BitConverter.ToUInt16(data, 8), BitConverter.ToUInt16(data, 10));
        if (from + size > length) return null;
        var text = Encoding.Unicode.GetString(data, from, size);
        // A drive that is a folder of another one. It is on this PC.
        if (tag == Mounted && Drive().IsMatch(text)) return "";
        if (tag == Symbolic && (data[16] & 1) != 0) return text.Length > 0 && text[0] is not ('\\' or '/') && !TokenPlaces.HasDrive(text) ? text : null;
        return Known(text);
    }

    /// <summary>The folder or computer that a drive such as "X:" was made of, null when that isn't understood, and "" for any other drive.</summary>
    public static string? OfDrive(string drive)
    {
        var text = new char[short.MaxValue];
        if (QueryDosDevice(drive, text, text.Length) == 0) return "";
        var its = new string(text, 0, Array.IndexOf(text, '\0'));
        return its.StartsWith(@"\??\", StringComparison.Ordinal) ? Known(its) : "";
    }

    /// From the form that Windows has inside.
    private static string? Known(string text) =>
        !text.StartsWith(@"\??\", StringComparison.Ordinal) ? null
        : TokenPlaces.HasDrive(text[4..]) ? text[4..]
        : text.StartsWith(@"\??\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + text[8..] : null;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [DllImport("kernel32.dll")]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, nint input, int inputLength, byte[] output, int outputLength, out int length, nint overlapped);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int QueryDosDevice(string drive, [Out] char[] text, int length);
}
