using System.Runtime.InteropServices;

namespace OmniGraft.Core;

public static class LockScreen
{
    /// Whether Windows is locked for this person. False when that can't be told.
    public static bool IsUp()
    {
        const int currentSession = -1, sessionInfoEx = 25, flagsAt = 16, locked = 0;
        if (!WTSQuerySessionInformation(0, currentSession, sessionInfoEx, out var info, out var size)) return false;
        try { return size >= flagsAt + 4 && Marshal.ReadInt32(info) == 1 && Marshal.ReadInt32(info, flagsAt) == locked; }
        finally { WTSFreeMemory(info); }
    }

    [DllImport("wtsapi32.dll", EntryPoint = "WTSQuerySessionInformationW")] private static extern bool WTSQuerySessionInformation(nint server, int session, int what, out nint info, out int size);
    [DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(nint info);
}
