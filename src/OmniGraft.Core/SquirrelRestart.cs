using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>Whether a Claude of the .exe kind ended to update itself. Its updater, Squirrel, then waits for just that program and opens the main Claude in the new version.
/// It writes both down in a log of its own beside Claude, with the number of the program, which is the only certain sign.</summary>
public static partial class SquirrelRestart
{
    /// How long to look, as the updater writes the last line only after the program has ended.
    public static readonly TimeSpan LooksFor = TimeSpan.FromSeconds(15);
    private const int Tail = 64 * 1024;

    /// <param name="folder">Where that Claude is installed.</param>
    public static Version? To(string folder, ClaudeMain ended, DateTimeOffset at)
    {
        if (ended.SetUp is not { } ran) return null;
        try
        {
            return new DirectoryInfo(folder).EnumerateFiles("Squirrel*.log")
                // Windows gives out numbers again, so an old log says nothing about this program.
                .Where(f => f.LastWriteTimeUtc >= at.UtcDateTime - TimeSpan.FromSeconds(2))
                .Select(f => In(End(f), folder, ended.Id)).Where(v => v > ran).Max();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// What was opened after waiting for the program with this number.
    internal static Version? In(string log, string folder, int id)
    {
        if (Waits().Matches(log).LastOrDefault(m => m.Groups[1].Value == $"{id}") is not { } waits) return null;
        return Launches().Matches(log, waits.Index).Select(m => m.Groups[1].Value)
            .Where(p => Path.GetDirectoryName(Path.GetDirectoryName(p)) is { } its && its.Equals(folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)).Select(OldRun.OfSetUp).FirstOrDefault();
    }

    private static string End(FileInfo file)
    {
        using var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > Tail) stream.Seek(-Tail, SeekOrigin.End);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    // "About to wait for parent PID 1234", or "Parent PID 1234 no longer valid - ignoring" when it was quicker.
    [GeneratedRegex(@"Program: (?:About to wait for parent|Parent) PID (\d{1,10})\b")] private static partial Regex Waits();
    [GeneratedRegex(@"Program: About to launch: '([^'\r\n]+)'")] private static partial Regex Launches();
}
