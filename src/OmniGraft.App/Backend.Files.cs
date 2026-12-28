using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using OmniGraft.Core;

namespace OmniGraft.App;

/// The files that a conversation made. Allowed are the other computers that the person agreed to.
internal partial interface IBackend
{
    MadeLook LookAtMade(MadeFile file, IReadOnlySet<string> allowed);
    /// In the program that the person has for this kind of file.
    void OpenMade(MadeFile file, IReadOnlySet<string> allowed);
    /// In Explorer, or the nearest folder that is left of its path.
    void ShowMade(MadeFile file, IReadOnlySet<string> allowed);
}

internal sealed partial class LiveBackend
{
    public MadeLook LookAtMade(MadeFile file, IReadOnlySet<string> allowed) => MadeFiles.Look(file, allowed);

    public void OpenMade(MadeFile file, IReadOnlySet<string> allowed)
    {
        // Looked at again, as a link can have come in between.
        var look = MadeFiles.Look(file, allowed);
        if (!MadeFiles.MayOpen(file, look)) throw new GraftException(Phrase.Of("OmniGraft doesn’t open this file. Show it in its folder instead."));
        using var process = Process.Start(new ProcessStartInfo(look.Real) { UseShellExecute = true });
    }

    public void ShowMade(MadeFile file, IReadOnlySet<string> allowed)
    {
        var look = MadeFiles.Look(file, allowed);
        if (look.State is MadeState.Network or MadeState.Unclear or MadeState.LinuxOff or MadeState.NoDrive) throw new GraftException(Phrase.Of("OmniGraft can’t show this file now."));
        // Only as far as the look went. Behind that could be a link.
        var path = look.Real;
        while (!File.Exists(path) && !Directory.Exists(path))
            path = Path.GetDirectoryName(path) ?? throw new GraftException(Phrase.Of("Nothing is left of the folder this file was in."));
        MarkInExplorer(path);
    }

    /// Windows gets the path itself. A command line for Explorer could be read as something else.
    private static void MarkInExplorer(string path)
    {
        var code = 0;
        var thread = new Thread(() =>
        {
            var item = ILCreateFromPathW(path);
            code = item == 0 ? -1 : SHOpenFolderAndSelectItems(item, 0, 0, 0);
            if (item != 0) ILFree(item);
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (code < 0) throw new GraftException(Phrase.Of("Explorer couldn’t show this file."));
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern nint ILCreateFromPathW(string path);
    [DllImport("shell32.dll")] private static extern void ILFree(nint item);
    /// Without items, it opens the folder that the first one is in and selects it there.
    [DllImport("shell32.dll")] private static extern int SHOpenFolderAndSelectItems(nint folder, uint count, nint items, uint flags);
}
