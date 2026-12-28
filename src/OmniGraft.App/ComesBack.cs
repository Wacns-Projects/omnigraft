using System.Diagnostics;
using System.IO;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A note in the folder for temporary files, for while an update is installed that brings OmniGraft back without a window. Whoever opens OmniGraft meanwhile is ended by the updater,
/// so their wish for a window goes into the note, and the new version finds it.</summary>
internal sealed class ComesBack(string file)
{
    private const string Wanted = "window";

    /// Each folder of accounts has a copy of OmniGraft of its own running.
    public static ComesBack Of(string root) => new(Path.Combine(Path.GetTempPath(), Program.InstanceName(root)[@"Local\".Length..] + ".comes-back"));

    /// Before OmniGraft ends for the update.
    public void Expect() => Write("");

    /// For a start by hand. True when the update is still being installed, and will come back with a window now. Without an updater the note is an old one.
    public bool Ask(Func<bool> updaterRuns) => File.Exists(file) && updaterRuns() && Write(Wanted);

    /// For a window that was opened after all, before OmniGraft ended.
    public void Want() { if (File.Exists(file)) Write(Wanted); }

    /// For any other start. True when somebody wanted the window meanwhile.
    public bool Take()
    {
        try
        {
            if (!File.Exists(file)) return false;
            var isWanted = File.ReadAllText(file) == Wanted;
            File.Delete(file);
            return isWanted;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private bool Write(string text)
    {
        try { File.WriteAllText(file, text); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// Whether the updater of this installation runs, which stands beside the folder of the program.
    public static bool UpdaterRuns()
    {
        var its = Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)) ?? "", "Update.exe");
        var runs = false;
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(its)))
            using (process) runs |= ProcessFile.Of(process) is { Length: > 0 } where && Files.Same(where, its);
        return runs;
    }
}
