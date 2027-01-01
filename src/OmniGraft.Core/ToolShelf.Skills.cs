using System.Text;

namespace OmniGraft.Core;

/// <summary>What a newer version does to a file. Kept: the person changed it as well, so theirs stays.</summary>
public enum SkillChangeKind { New, Changed, Gone, Kept }

public sealed record SkillChange(string Name, SkillChangeKind Kind, bool MayRun, byte[]? Was, byte[]? Now)
{
    /// Line for line, with + and - before what comes and goes. Null when it isn't a text.
    public string? Lines => SkillContent.TextOf(Was ?? []) is { } was && SkillContent.TextOf(Now ?? []) is { } now ? LineChanges.Of(was, now) : null;
}

/// <summary>A newer version of a skill, with what it would change here.</summary>
public sealed record SkillUpdate(SkillOrigin Next, IReadOnlyList<SkillChange> Changes);

/// Skills from the internet: added as they were at one commit, and brought to a newer one only when the person has seen what changes.
public sealed partial class ToolShelf
{
    /// Null where nobody notes it.
    public SkillOrigins? Origins { get; init; }

    private IReadOnlyList<Tool> WithOrigins(IReadOnlyList<Tool> tools, List<string> unread)
    {
        if (Origins is null || tools.All(t => t.Kind != ToolKind.Skill)) return tools;
        try { return Origins.Load() is { Count: > 0 } all ? [.. tools.Select(t => t.Kind == ToolKind.Skill && all.TryGetValue(Files.Full(t.Path), out var its) ? t with { From = its.Label } : t)] : tools; }
        catch (GraftException) { unread.Add(SkillOrigins.FileName); return tools; }
    }

    public string AddSkill(Account to, FoundSkill its, IReadOnlyList<SkillContent> files)
    {
        if (!CanAdd(to, ToolKind.Skill)) throw new GraftException(Phrase.Of("OmniGraft changes this only in accounts that you added."));
        RefuseBorrowed(to, ToolKind.Skill);
        if (its.WhyNot is { } why) throw new GraftException(why);
        if (!SkillSource.IsSafe(its.Name) || files.Any(f => !SkillSource.IsSafe(f.File.Name)) || !files.Select(f => f.File).SequenceEqual(its.Files)) throw new GraftException(Phrase.Of("There is no SKILL.md in this folder, so it isn’t a skill."));
        var target = Path.Combine(SkillFolder(to), its.Name);
        if (Path.Exists(target)) throw new GraftException(Has(its.Name));
        // One that can't be read would leave a skill of which nobody knows where it is from.
        _ = Origins?.Load();
        Whole(target, next => { foreach (var file in files) Write(next, file.File.Name, file.Bytes); });
        Origins?.Put(new(target, its.From.Owner, its.From.Name, its.Folder, its.From.Ref, its.From.Commit, its.Files.ToDictionary(f => f.Name, f => f.Sha)));
        return its.Name;
    }

    /// The newer version, or null when it has none. Asks GitHub, and changes nothing here but the note of the commit when all files are the same there.
    public async Task<SkillUpdate?> LookForNewerAsync(Account account, Tool tool, CancellationToken cancel = default, HttpClient? web = null)
    {
        var its = NewestOf(account, tool);
        if (await SkillSource.CommitAsync(its.Owner, its.Repository, its.Ref, cancel, web) is not { } commit) throw new GraftException(Phrase.Of($"{its.Label} isn’t on GitHub any more, or not in public."));
        if (commit == its.Commit) return null;
        var there = (await SkillSource.ListAsync(new(its.Owner, its.Repository, its.Ref, commit), its.Folder, cancel, web)).Skills.FirstOrDefault(s => s.Folder == its.Folder) ?? throw new GraftException(Phrase.Of($"{its.Label} doesn’t have this skill in the same folder any more."));
        if (there.WhyNot is { } why) throw new GraftException(why);
        var next = its with { Commit = commit, Files = there.Files.ToDictionary(f => f.Name, f => f.Sha) };
        // As Windows does: a file whose name only changed its capitals is the same one here.
        var was = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, sha) in its.Files) was[name] = sha;
        var changed = there.Files.Where(f => was.GetValueOrDefault(f.Name) != f.Sha).ToList();
        var gone = was.Keys.Except(there.Files.Select(f => f.Name), StringComparer.OrdinalIgnoreCase).ToList();
        if (changed.Count == 0 && gone.Count == 0) { Origins!.Put(next); return null; }
        var changes = new List<SkillChange>();
        foreach (var (file, bytes, mayRun) in (await SkillSource.DownloadAsync(there, changed, cancel, web)).Select(c => (c.File, c.Bytes, c.MayRun)))
        {
            var mine = Mine(tool, file.Name);
            var code = mine is null ? null : SkillSource.CodeOf(mine);
            // It is the same already.
            if (code == file.Sha) continue;
            changes.Add(new(file.Name, code != was.GetValueOrDefault(file.Name) ? SkillChangeKind.Kept : mine is null ? SkillChangeKind.New : SkillChangeKind.Changed, mayRun, mine, bytes));
        }
        foreach (var name in gone)
            if (Mine(tool, name) is { } mine) changes.Add(new(name, SkillSource.CodeOf(mine) == was[name] ? SkillChangeKind.Gone : SkillChangeKind.Kept, SkillSource.MayRun(name), mine, null));
        if (changes.Count == 0) { Origins!.Put(next); return null; }
        return new(next, [.. changes.OrderBy(c => c.Name != "SKILL.md").ThenBy(c => c.Name, StringComparer.Ordinal)]);
    }

    /// What the person changed, added or took away stays so. The version before goes to the Recycle Bin.
    public void UpdateSkill(Account account, Tool tool, SkillUpdate update)
    {
        var its = NewestOf(account, tool);
        RefuseUnlessFree(account, tool);
        if (!Files.IsInside(Files.Real(Path.GetDirectoryName(tool.Path)!), Files.Real(account.HomeDir ?? HomeOf(account))) || Files.IsLink(tool.Path))
            throw new GraftException(Phrase.Of("Its folder is a link to one outside this account, so nothing was changed."));
        if (update.Changes.Any(c => !SkillSource.IsSafe(c.Name)) || its.At != update.Next.At) throw new GraftException(NotAsKnown);
        // What was shown has to be what is there.
        if (update.Changes.Any(c => !(Mine(tool, c.Name) ?? []).AsSpan().SequenceEqual(c.Was ?? []))) throw new GraftException(Phrase.Of("The skill was changed meanwhile, so nothing was updated. Look for the newer version again."));
        var next = tool.Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            SetupShare.CopyFolder(tool.Path, next, whole: true);
            // First, as a file can take the place of a folder, and a folder that of a file.
            foreach (var change in update.Changes.Where(c => c.Kind == SkillChangeKind.Gone)) TakeOut(next, change.Name);
            foreach (var change in update.Changes.Where(c => c.Kind is not (SkillChangeKind.Gone or SkillChangeKind.Kept)))
            {
                if (IsTaken(next, change.Name)) throw new GraftException(Phrase.Of($"Something of yours stands where the newer version needs “{change.Name}”, so nothing was updated."));
                Write(next, change.Name, change.Now!);
            }
            Recycle(tool.Path);
            PutIn(next, tool.Path);
        }
        finally { if (Directory.Exists(next)) Files.DeleteTree(next); }
        Origins!.Put(update.Next);
    }

    /// A program that looks through new files, such as a virus scanner, can keep a folder from being moved, but not from being copied.
    private static void PutIn(string next, string target)
    {
        try { Files.Move(next, target); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { SetupShare.CopyFolder(next, target, whole: true); }
            catch (Exception also) when (also is IOException or UnauthorizedAccessException or GraftException)
            {
                throw new GraftException(Phrase.Of("The newer version couldn’t be put in its place. The version before is in the Recycle Bin.") + " " + also.Message);
            }
        }
    }

    public static bool CanUpdate(Account account, Tool tool) => tool is { Kind: ToolKind.Skill, From.Length: > 0, IsShared: false } && CanChange(account);

    private SkillOrigin NewestOf(Account account, Tool tool)
    {
        if (tool.Kind != ToolKind.Skill || !CanChange(account)) throw new GraftException(Phrase.Of("OmniGraft changes this only in accounts that you added."));
        if (!Directory.Exists(tool.Path)) throw new GraftException(Phrase.Of("It isn’t there any more."));
        return Origins?.Of(tool.Path) ?? throw new GraftException(Phrase.Of("OmniGraft doesn’t know where this skill came from."));
    }

    private static string At(string folder, string name) => Path.Combine(folder, name.Replace('/', '\\'));
    private static byte[]? Mine(Tool tool, string name) => At(tool.Path, name) is var file && File.Exists(file) ? File.ReadAllBytes(file) : null;
    private static void Write(string folder, string name, byte[] bytes)
    {
        var file = At(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, bytes);
    }

    /// With the folders that are empty then.
    private static void TakeOut(string folder, string name)
    {
        var file = At(folder, name);
        File.Delete(file);
        for (var at = Path.GetDirectoryName(file)!; at.Length > folder.Length && Directory.Exists(at) && !Directory.EnumerateFileSystemEntries(at).Any(); at = Path.GetDirectoryName(at)!) Directory.Delete(at);
    }

    /// By a folder, or by a file where it needs a folder.
    private static bool IsTaken(string folder, string name)
    {
        var file = At(folder, name);
        if (Directory.Exists(file)) return true;
        for (var at = Path.GetDirectoryName(file)!; at.Length > folder.Length; at = Path.GetDirectoryName(at)!) if (File.Exists(at)) return true;
        return false;
    }

    /// Made beside its place, and there only once it is whole.
    private static void Whole(string target, Action<string> make)
    {
        var next = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { Directory.CreateDirectory(next); make(next); Files.Move(next, target); }
        finally { if (Directory.Exists(next)) Files.DeleteTree(next); }
    }
}

/// <summary>What is another line in a newer text.</summary>
public static class LineChanges
{
    private const int Most = 1_500;

    public static string Of(string was, string now)
    {
        if (was == now) return "";
        var (a, b) = (Lines(was), Lines(now));
        var (start, end) = (0, 0);
        while (start < a.Length && start < b.Length && a[start] == b[start]) start++;
        while (end < a.Length - start && end < b.Length - start && a[^(end + 1)] == b[^(end + 1)]) end++;
        var (x, y) = (a[start..^end], b[start..^end]);
        var all = new List<(char Sign, string Line)>(a[..start].Select(l => (' ', l)));
        // So many can't be compared quickly, and nobody reads them one by one.
        if (x.Length > Most || y.Length > Most) { all.AddRange(x.Select(l => ('-', l))); all.AddRange(y.Select(l => ('+', l))); }
        else
        {
            var same = new int[x.Length + 1, y.Length + 1];
            for (var i = x.Length - 1; i >= 0; i--) for (var j = y.Length - 1; j >= 0; j--) same[i, j] = x[i] == y[j] ? same[i + 1, j + 1] + 1 : Math.Max(same[i + 1, j], same[i, j + 1]);
            var (m, n) = (0, 0);
            while (m < x.Length || n < y.Length)
                if (m < x.Length && n < y.Length && x[m] == y[n]) { all.Add((' ', x[m])); m++; n++; }
                else if (n == y.Length || m < x.Length && same[m + 1, n] >= same[m, n + 1]) all.Add(('-', x[m++]));
                else all.Add(('+', y[n++]));
        }
        all.AddRange(a[(a.Length - end)..].Select(l => (' ', l)));
        // Three lines around each change are enough to find it.
        var near = new bool[all.Count];
        for (var i = 0; i < all.Count; i++) if (all[i].Sign != ' ') for (var j = Math.Max(0, i - 3); j <= Math.Min(all.Count - 1, i + 3); j++) near[j] = true;
        var text = new StringBuilder();
        for (var i = 0; i < all.Count; i++)
            if (near[i]) text.Append(all[i].Sign).Append(' ').Append(all[i].Line).Append('\n');
            else if (i == 0 || near[i - 1]) text.Append("…\n");
        return text.ToString().TrimEnd('\n');
        static string[] Lines(string text) => text.Length == 0 ? [] : text.TrimEnd('\n').Split('\n');
    }
}
