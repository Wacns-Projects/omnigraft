using System.Runtime.InteropServices;

namespace OmniGraft.Core;

/// <summary>Asks Windows which program has a file open, through the Restart Manager that installers use. The file itself isn't opened, nothing
/// is ended, and it takes about a quarter of a second.</summary>
internal static class FileHolder
{
    /// The number of the process, or 0 when there is none, or more than one. Null when it can't be told now.
    public static int? Of(string file)
    {
        if (!File.Exists(file)) return 0;
        if (RmStartSession(out var session, 0, new char[33]) != 0) return null;
        try
        {
            if (RmRegisterResources(session, 1, [file], 0, 0, 0, null) != 0) return null;
            var found = new Holder[2];
            var count = (uint)found.Length;
            return RmGetList(session, out _, ref count, found, out _) switch { 0 => count == 1 ? found[0].Process : 0, 234 => 0, _ => null }; // ERROR_MORE_DATA
        }
        finally { _ = RmEndSession(session); }
    }

    // The parts of 4 bytes keep the time where Windows puts it.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    private struct Holder
    {
        public int Process;
        public long Started;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string App;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Service;
        public int Kind;
        public uint Status, Session;
        public int CanRestart;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] private static extern int RmStartSession(out uint session, int flags, [Out] char[] key);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] private static extern int RmRegisterResources(uint session, uint files, string[] names, uint programs, nint processes, uint services, string[]? serviceNames);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] private static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] Holder[] found, out uint reasons);
    [DllImport("rstrtmgr.dll")] private static extern int RmEndSession(uint session);
}
