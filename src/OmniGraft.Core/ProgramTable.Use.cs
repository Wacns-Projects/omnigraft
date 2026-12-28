using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OmniGraft.Core;

/// What a program is made for, and what else could be using it.
internal sealed partial class ProgramTable
{
    /// One whose handles can't be asked about isn't asked again, as each question can leave a thread of the helper waiting.
    private readonly HashSet<ProgramId> silent = [];

    internal static bool IsForConsole(string file) => IsMadeFor(file, 3); // IMAGE_SUBSYSTEM_WINDOWS_CUI
    internal static bool IsForWindows(string file) => IsMadeFor(file, 2); // IMAGE_SUBSYSTEM_WINDOWS_GUI

    /// False also when it can't be read.
    private static bool IsMadeFor(string file, int kind)
    {
        try
        {
            using var its = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var read = new BinaryReader(its);
            if (read.ReadUInt16() != 0x5A4D) return false; // MZ
            its.Position = 0x3C;
            var at = read.ReadInt32();
            its.Position = at;
            if (read.ReadUInt32() != 0x4550) return false; // PE
            its.Position = at + 24 + 68;
            return read.ReadUInt16() == kind;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    public IReadOnlySet<int> OwnersOfWindows()
    {
        var found = new HashSet<int>();
        EnumWindows((window, _) => { GetWindowThreadProcessId(window, out var owner); found.Add(owner); return true; }, 0);
        return found;
    }

    public bool MayBeInJob(ProgramId program)
    {
        try
        {
            using var own = Process.GetCurrentProcess();
            using var its = Process.GetProcessById(program.Number);
            return its.SessionId == own.SessionId && (!IsProcessInJob(its.SafeHandle, 0, out var isIn) || isIn);
        }
        catch (Win32Exception) { return true; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; } // It has ended.
    }

    public bool MayListenThroughWindows(ProgramId program)
    {
        try
        {
            using var its = Process.GetProcessById(program.Number);
            if (its.ProcessName.StartsWith("iisexpress", StringComparison.OrdinalIgnoreCase)) return true;
            var modules = new nint[1024];
            while (true)
            {
                if (!EnumProcessModulesEx(its.SafeHandle, modules, modules.Length * nint.Size, out var needed, 3)) return true; // LIST_MODULES_ALL
                var count = needed / nint.Size;
                if (count > modules.Length) { modules = new nint[count + 64]; continue; }
                var name = new char[260];
                for (var i = 0; i < count; i++)
                    if (GetModuleBaseName(its.SafeHandle, modules[i], name, name.Length) is var length && length == 0 || new string(name, 0, length).Equals("httpapi.dll", StringComparison.OrdinalIgnoreCase)) return true;
                return count == 0;
            }
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return true; }
    }

    public IReadOnlyList<int>? HoldersOf(string file) => FileHolder.All([file]);

    public IReadOnlyList<int>? PipeEnds(ProgramId program)
    {
        if (silent.Contains(program)) return null;
        var found = (consoles ?? ConsoleHelper.Shared)?.PipeEnds(program.Number);
        if (found is null) silent.Add(program);
        return found;
    }

    [DllImport("kernel32.dll")] private static extern bool IsProcessInJob(SafeHandle process, nint job, out bool isIn);
    [DllImport("psapi.dll")] private static extern bool EnumProcessModulesEx(SafeHandle process, [Out] nint[] modules, int size, out int needed, uint which);
    [DllImport("psapi.dll", EntryPoint = "GetModuleBaseNameW", CharSet = CharSet.Unicode)] private static extern int GetModuleBaseName(SafeHandle process, nint module, [Out] char[] name, int size);
}
