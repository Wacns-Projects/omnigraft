using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>When Windows signs out or shuts down, an account that is just going into the Recycle Bin is finished first, as far as Windows allows.</summary>
internal static class SignOut
{
    /// Windows shows the reason to the person, who can go on without waiting. The next start then puts right what was cut off.
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(20);

    public static void Wait(Window window, BackupModel backup)
    {
        var handle = backup.IsMoving ? new WindowInteropHelper(window).Handle : 0;
        if (handle != 0) ShutdownBlockReasonCreate(handle, Phrase.Of("OmniGraft is putting an account into the Recycle Bin."));
        backup.Finish(Longest);
        if (handle != 0) ShutdownBlockReasonDestroy(handle);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool ShutdownBlockReasonCreate(nint window, string why);
    [DllImport("user32.dll")] private static extern bool ShutdownBlockReasonDestroy(nint window);
}
