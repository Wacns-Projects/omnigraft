using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OmniGraft.Core;

/// <summary>Where a program that runs was started from.</summary>
public static class ProcessFile
{
    /// Null when it has ended, and "" when Windows doesn't say, which can be so for one that runs as administrator. Whoever asks because a file is in use has to take that one for running.
    public static string? Of(Process process)
    {
        // Goes on naming the place it was started from, also after its file was moved.
        // While a program is still starting, its first part can be that of Windows, which is there before its own.
        try { if (process.MainModule?.FileName is { } file && !Path.GetFileName(file).Equals("ntdll.dll", StringComparison.OrdinalIgnoreCase)) return file; }
        catch (InvalidOperationException) { return null; }
        catch (Win32Exception) { }
        // Needs fewer rights. It names the place where the file is now.
        const uint queryLimited = 0x1000;
        const int noSuchProcess = 87;
        var handle = OpenProcess(queryLimited, false, process.Id);
        if (handle == 0) return Marshal.GetLastPInvokeError() == noSuchProcess ? null : "";
        try
        {
            var text = new char[32768];
            var length = text.Length;
            return QueryFullProcessImageName(handle, 0, text, ref length) ? new(text, 0, length) : null;
        }
        finally { CloseHandle(handle); }
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint OpenProcess(uint rights, bool inherit, int process);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")] private static extern bool QueryFullProcessImageName(nint process, int kind, [Out] char[] text, ref int length);
}
