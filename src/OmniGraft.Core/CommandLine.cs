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
