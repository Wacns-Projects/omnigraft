using System.Diagnostics;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>What a session in a terminal is started with: omnigraft.exe under a second name, outside the folder that an update replaces. So the update can come while the session goes on.
/// Each version has a file of its own that is never moved, because a program that runs reads the rest of itself from the place it was started from.</summary>
public static partial class SessionProgram
{
    internal const string FolderName = "session-programs";

    [GeneratedRegex(@"^[0-9a-f]+-[0-9a-f]+\z")] internal static partial Regex Named();

    /// Whether these words begin a session that stays in the terminal.
    public static bool Starts(IReadOnlyList<string> args) => args.Count > 0 && args[0].ToLowerInvariant() is "run" or "with" or "resume" or "login" or "linux" or "ask" or "temp" or ToolHelp.Command;

    /// The second name, made when it isn't there. The program itself where there can be none, as on another drive: an update then waits for the session.
    /// <param name="root">OmniGraft's own folder.</param>
    /// <param name="program">The full path of omnigraft.exe.</param>
    public static string For(string root, string program)
    {
        try
        {
            if (ShortCommands.IdOf(program) is not { Length: > 0 } id || ShortCommands.NeedsOthers(program)) return program;
            var file = Path.Combine(root, FolderName, id, ShortCommands.Itself + ".exe");
            if (ShortCommands.IdOf(file) == id) return file;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            // Another terminal can have made it just now.
            return ShortCommands.CreateHardLink(file, program, 0) || ShortCommands.IdOf(file) == id ? file : program;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return program; }
    }

    /// Deletes those of earlier versions that nothing runs from any more.
    /// <param name="program">The one that is installed, whose second name stays. Null when it goes, too.</param>
    internal static void Sweep(string root, string? program)
    {
        var place = Path.Combine(root, FolderName);
        if (!Directory.Exists(place)) return;
        var keep = program is null ? null : ShortCommands.IdOf(program);
        // Without the program, nothing says which one is the newest.
        if (program is not null && keep is not { Length: > 0 }) return;
        var old = new DirectoryInfo(place).GetDirectories().Where(d => d.Name != keep && Named().IsMatch(d.Name) && !d.Attributes.HasFlag(FileAttributes.ReparsePoint)).ToList();
        if (old.Count > 0 && InUse() is { } used)
            foreach (var folder in old.Where(d => !used.Any(u => Files.Same(u, Files.Real(d.FullName)))))
                try
                {
                    File.Delete(Path.Combine(folder.FullName, ShortCommands.Itself + ".exe"));
                    folder.Delete();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        try { if (!Directory.EnumerateFileSystemEntries(place).Any()) Directory.Delete(place); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// The folders that an omnigraft runs from. Null when Windows doesn't say it of one, as that could be any.
    private static List<string>? InUse()
    {
        List<string> all = [];
        var isTold = true;
        foreach (var process in Process.GetProcessesByName(ShortCommands.Itself))
            using (process)
            {
                if (ProcessFile.Of(process) is not { } file) continue;
                if (file.Length == 0) isTold = false; else all.Add(Files.Real(Path.GetDirectoryName(file)!));
            }
        return isTold ? all : null;
    }
}
