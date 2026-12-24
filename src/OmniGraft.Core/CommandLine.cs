using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OmniGraft.Core;

public static class CommandLine
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CommandLineToArgvW(string line, out int count);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);

    public static string[] Parse(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return [];
        var argv = CommandLineToArgvW(line, out var count);
        if (argv == 0) return [];
        try { return Enumerable.Range(0, count).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * nint.Size))!).ToArray(); }
        finally { LocalFree(argv); }
    }

    /// What a program was started with, or null when that can't be read. It can hold what a person typed, so it is never kept.
    internal static string[]? Of(int process)
    {
        try
        {
            using var its = Process.GetProcessById(process);
            // Says first how much it needs.
            _ = NtQueryInformationProcess(its.SafeHandle, 60, 0, 0, out var size);
            if (size is <= 0 or > 1 << 20) return null;
            var place = Marshal.AllocHGlobal(size);
            try
            {
                if (NtQueryInformationProcess(its.SafeHandle, 60, place, size, out _) != 0) return null;
                var text = Marshal.PtrToStructure<Counted>(place);
                return Parse(Marshal.PtrToStringUni(text.Letters, text.Bytes / 2)) is { Length: > 0 } parts ? parts : null;
            }
            finally { Marshal.FreeHGlobal(place); }
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return null; }
    }

    /// Started by Claude or Codex and not by a person, and it ends when HookListen.EndAll asks for it.
    public static bool EndsWhenAsked(int process) => Of(process) is [_, "hook", ..] or [_, "mcp"];

    [StructLayout(LayoutKind.Sequential)] private struct Counted { public ushort Bytes, Room; public nint Letters; }
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(SafeHandle process, int what, nint about, int size, out int written);

    public static string? Option(string[] args, string name)
    {
        string? value = null;
        for (var i = 1; i < args.Length; i++)
        {
            // The last one counts, as in Chromium.
            if (args[i].StartsWith(name + "=", StringComparison.OrdinalIgnoreCase)) value = args[i][(name.Length + 1)..];
            else if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) value = args[++i];
        }
        return value;
    }
}
