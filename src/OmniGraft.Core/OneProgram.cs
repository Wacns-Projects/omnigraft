using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OmniGraft.Core;

/// Keeps a command from starting other programs, for as long as it runs.
internal static class OneProgram
{
    /// Windows itself refuses the next program: the command then gets an error, as if the program couldn't be started.
    internal static bool Keep(Process process)
    {
        var job = CreateJobObject(0, 0);
        if (job == 0) return false;
        try
        {
            // The one is the command itself.
            var limits = new Limits { Flags = ActiveProcessLimit, ActiveProcesses = 1 };
            return SetInformationJobObject(job, BasicLimits, ref limits, Marshal.SizeOf<Limits>()) && AssignProcessToJobObject(job, process.Handle);
        }
        catch (InvalidOperationException) { return false; }
        // The rule holds without this handle until the command ends.
        finally { CloseHandle(job); }
    }

    /// A small program of a package manager that only starts the real command, which would then be refused.
    internal static bool IsStarter(string exe) =>
        File.Exists(Path.ChangeExtension(exe, ".shim")) || exe.Contains(@"\chocolatey\bin\", StringComparison.OrdinalIgnoreCase);

    private const int BasicLimits = 2;
    private const uint ActiveProcessLimit = 8;

    [StructLayout(LayoutKind.Sequential)]
    private struct Limits
    {
        public long TimePerProcess, TimePerJob;
        public uint Flags;
        public nuint SmallestWorkingSet, LargestWorkingSet;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint Priority, Scheduling;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW")] private static extern nint CreateJobObject(nint security, nint name);
    [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(nint job, int kind, ref Limits limits, int size);
    [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(nint job, nint process);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
}
