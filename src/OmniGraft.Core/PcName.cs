using System.Runtime.InteropServices;

namespace OmniGraft.Core;

/// <summary>Whether a name that an app wrote down is that of this PC. Asked of Windows, as nothing here may use what can also reach the network.</summary>
internal static class PcName
{
    private const int DnsHostname = 1;

    /// Windows cuts the older kind of name after 15 letters.
    public static bool IsThis(string name) => name.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase) || name.Equals(Whole(), StringComparison.OrdinalIgnoreCase);

    internal static string? Whole()
    {
        var text = new char[256];
        var length = text.Length;
        return GetComputerNameExW(DnsHostname, text, ref length) ? new(text, 0, length) : null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetComputerNameExW(int kind, [Out] char[] text, ref int length);
}
