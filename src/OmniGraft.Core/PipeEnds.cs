using System.Runtime.InteropServices;

namespace OmniGraft.Core;

/// <summary>Who is at the other end of the pipes that a program has open. Only its own handles are looked at, as opening a pipe by its name would make this one a client of it.
/// A question about a handle can wait for as long as the program reads from it, so only the helper process asks (ConsoleHelper).</summary>
internal static class PipeEnds
{
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(500);

    /// The numbers of those programs, 0 for one that can't be told. Null when not every handle could be looked at.
    public static IReadOnlyList<int>? Of(int process)
    {
        IReadOnlyList<int>? found = null;
        var asks = new Thread(() => { try { found = Read(process); } catch (Exception e) when (e is not OutOfMemoryException) { } }) { IsBackground = true };
        asks.Start();
        return asks.Join(Patience) ? found : null;
    }

    private static List<int>? Read(int process)
    {
        var its = OpenProcess(0x0440, false, process); // PROCESS_QUERY_INFORMATION | PROCESS_DUP_HANDLE
        if (its == 0) return null;
        var about = Marshal.AllocHGlobal(16);
        try
        {
            // Some of the other kinds can't be copied, so what a file looks like is learned from one of ours.
            using var file = File.OpenHandle(Path.Combine(Environment.SystemDirectory, "ntdll.dll"));
            if (Handles(GetCurrentProcess()) is not { } ours || Handles(its) is not { } theirs || ours.Where(h => h.Handle == file.DangerousGetHandle()).Select(h => h.Kind).ToList() is not [var kind]) return null;
            var found = new HashSet<int>();
            foreach (var one in theirs.Where(h => h.Kind == kind))
            {
                if (!DuplicateHandle(its, one.Handle, GetCurrentProcess(), out var handle, 0, false, 2)) // DUPLICATE_SAME_ACCESS
                {
                    if (Marshal.GetLastPInvokeError() == 6) continue; // It was closed just now.
                    return null;
                }
                try
                {
                    if (NtQueryVolumeInformationFile(handle, out _, about, 8, 4) != 0) return null; // FileFsDeviceInformation
                    if (Marshal.ReadInt32(about) != 0x11) continue; // FILE_DEVICE_NAMED_PIPE
                    var pipe = new int[10];
                    var said = NtQueryInformationFile(handle, out _, pipe, 40, 24); // FilePipeLocalInformation
                    // The folder of all pipes is one of these too, and is no pipe.
                    if (said == unchecked((int)0xC000000D) || said == unchecked((int)0xC0000010)) continue; // INVALID_PARAMETER, INVALID_DEVICE_REQUEST
                    if (said != 0) return null;
                    if (pipe[8] != 3) continue; // FILE_PIPE_CONNECTED_STATE
                    found.Add((pipe[9] == 1 ? GetNamedPipeClientProcessId(handle, out var other) : GetNamedPipeServerProcessId(handle, out other)) ? other : 0);
                }
                finally { CloseHandle(handle); }
            }
            return [.. found];
        }
        finally
        {
            Marshal.FreeHGlobal(about);
            CloseHandle(its);
        }
    }

    private static List<(nint Handle, int Kind)>? Handles(nint process)
    {
        for (var size = 1 << 16; size <= 1 << 24; size *= 2)
        {
            var place = Marshal.AllocHGlobal(size);
            try
            {
                var said = NtQueryInformationProcess(process, 51, place, size, out _); // ProcessHandleInformation
                if (said == unchecked((int)0xC0000004)) continue; // It needs more room.
                if (said != 0) return null;
                // Two numbers stand first, and each line has 40 bytes.
                return [.. Enumerable.Range(0, (int)Marshal.ReadInt64(place)).Select(i => (Marshal.ReadIntPtr(place, 16 + i * 40), Marshal.ReadInt32(place, 16 + i * 40 + 28)))];
            }
            finally { Marshal.FreeHGlobal(place); }
        }
        return null;
    }

    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint rights, bool inherit, int process);
    [DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool DuplicateHandle(nint from, nint handle, nint to, out nint copy, uint rights, bool inherit, uint how);
    [DllImport("kernel32.dll")] private static extern bool GetNamedPipeClientProcessId(nint pipe, out int process);
    [DllImport("kernel32.dll")] private static extern bool GetNamedPipeServerProcessId(nint pipe, out int process);
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(nint process, int kind, nint about, int size, out int needed);
    [DllImport("ntdll.dll")] private static extern int NtQueryVolumeInformationFile(nint handle, out Status status, nint about, int size, int kind);
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationFile(nint handle, out Status status, [Out] int[] about, int size, int kind);
    private struct Status { public nint Said, Size; }
}
