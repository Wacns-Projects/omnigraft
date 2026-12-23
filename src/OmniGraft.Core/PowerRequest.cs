using System.ComponentModel;
using System.Runtime.InteropServices;

namespace OmniGraft.Core;

/// <summary>Keeps Windows from going to sleep by itself for as long as this isn't disposed. The screen can still turn off. Windows ends it with
/// the program, and lists it with its reason in "powercfg /requests".</summary>
public sealed class PowerRequest : IDisposable
{
    private const int System = 1; // PowerRequestSystemRequired
    private readonly nint request;

    public PowerRequest(string reason)
    {
        var why = new Reason { Flags = 1, Text = reason }; // POWER_REQUEST_CONTEXT_SIMPLE_STRING
        request = PowerCreateRequest(ref why);
        if (request is 0 or -1) throw new Win32Exception();
        if (PowerSetRequest(request, System)) return;
        var problem = new Win32Exception();
        CloseHandle(request);
        throw problem;
    }

    public void Dispose() => CloseHandle(request);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Reason
    {
        public uint Version, Flags;
        [MarshalAs(UnmanagedType.LPWStr)] public string Text;
        // Room for the other form of it.
        private readonly nint more, last;
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint PowerCreateRequest(ref Reason why);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool PowerSetRequest(nint request, int kind);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
}
