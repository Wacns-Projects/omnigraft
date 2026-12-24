using System.Runtime.InteropServices;

namespace OmniGraft.Core;

/// <summary>Asks Windows which program has a file open, through the Restart Manager that installers use. Nothing is ended, and it takes about
/// a quarter of a second.</summary>
internal static class FileHolder
{
    /// It opens the file in this program for a moment, so another look at the same time would find this program too.
    private static readonly Lock One = new();

    /// The number of the process, or 0 when there is none, or more than one. Null when it can't be told now.
    public static int? Of(string file) => !File.Exists(file) ? 0 : All([file]) is not { } all ? null : all.Count == 1 ? all[0] : 0;

    /// Those that have any of the files open. Many files take no longer than one.
    public static IReadOnlyList<int>? All(string[] files)
    {
        if (files.Length == 0) return [];
        lock (One) return Look(files);
    }

    private static IReadOnlyList<int>? Look(string[] files)
    {
        if (RmStartSession(out var session, 0, new char[33]) != 0) return null;
        try
        {
            if (RmRegisterResources(session, (uint)files.Length, files, 0, 0, 0, null) != 0) return null;
            for (var room = 8; room <= 1024; room *= 4)
            {
                var found = new Holder[room];
                var count = (uint)room;
                switch (RmGetList(session, out _, ref count, found, out _))
                {
                    case 0: return found.Take((int)count).Select(f => f.Process).ToList();
                    case 234: continue; // ERROR_MORE_DATA
                    default: return null;
                }
            }
            return null;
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
