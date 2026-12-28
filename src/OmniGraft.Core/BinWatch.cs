namespace OmniGraft.Core;

/// <summary>Something that was in the Recycle Bin isn't there any more. What was just put there went all the same.</summary>
public sealed class BinLostException(string drive) : GraftException(Phrase.Of($"Something that was in the Recycle Bin of {drive} is gone from it, so OmniGraft stopped. You or another program may have emptied it, or Windows made room."));

/// <summary>Sees to it that nothing leaves the Recycle Bin because of us. In a full one Windows deletes the oldest things for good, and only a while after the new ones came,
/// so there has to be room before each of them. Never empties or enlarges it.</summary>
internal sealed class BinWatch(Func<string, BinState> state, IReadOnlyDictionary<string, IReadOnlyList<string>>? before = null)
{
    private readonly Dictionary<string, HashSet<string>> seen = (before ?? new Dictionary<string, IReadOnlyList<string>>()).ToDictionary(b => b.Key, b => b.Value.ToHashSet(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);

    /// What has to be in each drive's bin still, for a start that goes on.
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Seen => seen.ToDictionary(s => s.Key, s => (IReadOnlyList<string>)[.. s.Value]);

    /// Why all of these together have no room, or null. Nothing is changed.
    public string? WhyNoRoom(IEnumerable<(string Path, long Bytes)> all) => NoRoom(all)?.Invoke();

    /// The same, to be written anew when numbers are shown another way.
    public Func<string>? NoRoom(IEnumerable<(string Path, long Bytes)> all)
    {
        try
        {
            foreach (var drive in all.Select(a => (State: state(a.Path), a.Bytes)).GroupBy(a => a.State.Drive, StringComparer.OrdinalIgnoreCase))
            {
                var (its, needed) = (drive.First().State, Needed(drive.Sum(d => d.Bytes)));
                if (needed <= its.Room) continue;
                return () => Phrase.Of($"The Recycle Bin of {its.Drive} has room for {Size(its.Room)} more, and this needs {Size(needed)}. Windows would delete the oldest things in it for good.") + " "
                    + (needed <= its.Most ? Phrase.Of($"Make room for {Size(needed - its.Room)} more: open the bin and delete what you don’t need any more, or give it more room in its Properties.") : Phrase.Of($"Give it at least {Size(needed + its.Used)} in its Properties, or remove large accounts one by one."));
            }
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return () => $"{Phrase.Of("OmniGraft can’t tell whether there is room in the Recycle Bin.")} {e.Message}"; }
    }

    /// Right before one of them goes.
    public void Before(string path, long bytes)
    {
        LookAt(path, mustHaveCome: false);
        if (WhyNoRoom([(path, bytes)]) is { } why) throw new GraftException(why);
    }

    /// Right after it went. Path is where it was.
    public void After(string path) => LookAt(path, mustHaveCome: true);

    private void LookAt(string path, bool mustHaveCome)
    {
        BinState now;
        // The folder is gone by now, but not the one that it was in.
        try { now = state(mustHaveCome ? Path.GetDirectoryName(path)! : path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { throw new GraftException($"{Phrase.Of("OmniGraft can’t look into the Recycle Bin now, so it stopped.")} {e.Message}"); }
        var was = seen.GetValueOrDefault(now.Drive);
        if (was is not null && (!was.IsSubsetOf(now.Items) || mustHaveCome && now.Items.Count == was.Count)) throw new BinLostException(now.Drive);
        seen[now.Drive] = now.Items.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// Windows doesn't say how it counts, so a little more than the files have.
    internal static long Needed(long bytes) => bytes + bytes / 20 + (16 << 20);

    /// Without what links lead to. Each file takes whole parts of the drive.
    internal static long SizeOf(string path)
    {
        const long part = 4096;
        static long Whole(long bytes) => (bytes / part + 1) * part;
        if (!Directory.Exists(path)) return File.Exists(path) ? Whole(new FileInfo(path).Length) : 0;
        return part + new DirectoryInfo(path).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false })
            .Sum(i => i is FileInfo file ? Whole(file.Length) : part);
    }

    internal static string Size(long bytes) => bytes < 1L << 30 ? Phrase.Of($"{Math.Ceiling(bytes / (double)(1 << 20)):0} MB") : Phrase.Of($"{MessageNumbers.Tenths(Math.Ceiling(bytes / (double)(1L << 30) * 10) / 10)} GB");
}
