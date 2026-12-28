using System.Buffers;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>A file that a conversation wrote or changed, as its record has it. Written is when it last did, if the record says. IsClear means that Path is a whole path without anything odd.</summary>
public sealed record MadeFile(string Path, DateTimeOffset? Written, bool IsClear = true)
{
    public string Name => Path[(Path.LastIndexOfAny(['\\', '/']) + 1)..] is { Length: > 0 } name ? name : Path;
    public string Folder => Path.LastIndexOfAny(['\\', '/']) is > 0 and var end ? Path[..end] : "";

    /// Whether it opens straight from the list. Only kinds that Windows hands to a viewer or editor and never runs itself. What that program does with it, such as with a PDF or an Office file, is up to that program.
    public bool OpensDirectly => IsClear && MadeFiles.OpensDirectly(Path);
}

/// <summary>What became of it. There is one whose time of writing isn't known.</summary>
public enum MadeState { Same, Changed, There, Gone, NoDrive, Network, LinuxOff, Closed, Unclear }

/// <summary>Computer names the one it is on, or the drive that leads there, for Network. Real is where it is without links. Of one that is gone or closed it is only the part of the path that is known.</summary>
public sealed record MadeLook(MadeState State, string Computer = "", string Real = "");

/// <summary>Finds the files of a conversation and looks at them. A record can name anything, so a path is judged by its text before Windows gets to see it.</summary>
public static partial class MadeFiles
{
    private static readonly HashSet<string> Openable = new(
        [".txt", ".md", ".markdown", ".log", ".csv", ".tsv", ".json", ".yaml", ".yml", ".toml", ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".pdf", ".docx", ".xlsx", ".pptx"], StringComparer.OrdinalIgnoreCase);
    private static readonly SearchValues<char> Forbidden = SearchValues.Create("<>:\"|?*");
    /// Nobody sees these. The first two belong to some languages and emoji, so they may be in the name of a file, but not of a computer that the person is asked about.
    private static readonly SearchValues<char> Unseen = SearchValues.Create("\u200C\u200D\u2800\u3164\u115F\u1160\uFFA0");
    /// A program can go on with a file for a moment after it has answered.
    private static readonly TimeSpan Slack = TimeSpan.FromSeconds(5);

    internal static bool OpensDirectly(string path) => Openable.Contains(Path.GetExtension(path));

    /// Names that Windows takes for a device, whatever follows the first dot.
    [GeneratedRegex(@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(COM|LPT)[0-9¹²³]) *(\.|\z)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Device();
    /// Explorer opens something else for a folder with such an end.
    [GeneratedRegex(@"\.\{[^\\]*\}\z")] private static partial Regex Special();
    [GeneratedRegex(@"^\*\*\* (Add File|Update File|Delete File|Move to): ([^\r\n]+)", RegexOptions.CultureInvariant | RegexOptions.Multiline)] private static partial Regex Patched();
    [GeneratedRegex(@"^(Success\.|Done!?\s*$)", RegexOptions.CultureInvariant | RegexOptions.Multiline)] private static partial Regex PatchDone();

    private sealed record Write(string Path, string? MovedTo, bool Deletes);

    /// <summary>Collects them while a conversation is read. A change counts once its record says that it was done.</summary>
    internal sealed class Collector(Chat chat)
    {
        private readonly Dictionary<string, (List<Write> Writes, DateTimeOffset? At, bool IsPatch)> asked = [];
        private readonly Dictionary<string, (MadeFile File, int Number)> made = [];
        private readonly string? linux = Wsl.Split(TokenRecords.Home(chat.Home))?.Name;
        private int number;

        /// The last one first.
        public IReadOnlyList<MadeFile> Result => [.. made.Values.OrderByDescending(m => m.Number).Select(m => m.File)];

        public void Add(ChatStep step)
        {
            if (step.Kind == StepKind.Change && !step.Failed)
            {
                var isPatch = step.Name.Length == 0;
                var writes = isPatch ? InPatch(step.Text) : [new(step.Name, step.MovedTo, step.Deletes)];
                if (step.IsDone) Take(writes, step.At);
                else if (step.Call.Length == 0) return;
                else if (asked.TryGetValue(step.Call, out var before)) before.Writes.AddRange(writes);
                else asked[step.Call] = (writes, step.At, isPatch);
            }
            // Older records of Codex don't mark a patch that didn't fit.
            else if (step.Kind == StepKind.Result && !step.GoesOn && asked.Remove(step.Call, out var its) && !step.Failed && (!its.IsPatch || step.IsDone || PatchDone().IsMatch(step.Text)))
                Take(its.Writes, step.DoneAt ?? step.At ?? its.At);
        }

        private void Take(List<Write> writes, DateTimeOffset? at)
        {
            foreach (var write in writes)
            {
                var file = Of(write.Path, chat.Folder, linux, at);
                if (write.Deletes || write.MovedTo is not null) made.Remove(KeyOf(file));
                if (write.Deletes) continue;
                if (write.MovedTo is { } moved) file = Of(moved, chat.Folder, linux, at);
                made[KeyOf(file)] = (file, number++);
            }
        }

        /// Linux tells a large letter from a small one.
        private static string KeyOf(MadeFile file) => Wsl.IsPath(file.Path) ? file.Path : file.Path.ToUpperInvariant();
    }

    private static List<Write> InPatch(string text)
    {
        var found = new List<Write>();
        foreach (Match line in Patched().Matches(text))
        {
            var path = line.Groups[2].Value.Trim();
            if (line.Groups[1].Value != "Move to") found.Add(new(path, null, line.Groups[1].Value == "Delete File"));
            else if (found.Count > 0) found[^1] = found[^1] with { MovedTo = path };
        }
        return found;
    }

    /// The path as Windows knows it. Nothing is looked for, and nothing odd is put right: it stays as the record has it, and isn't clear.
    internal static MadeFile Of(string path, string folder, string? linux, DateTimeOffset? written)
    {
        return Whole(path) is { } clear ? new(clear, written) : new(AccountFile.Plain(path), written, IsClear: false);

        string? Whole(string its)
        {
            if (AccountFile.Plain(its) != its || its.Length is 0 or > 30_000) return null;
            var isAsItIs = its.StartsWith(@"\\?\", StringComparison.Ordinal);
            its = Files.Plain(its);
            // Windows knows more than drives and computers in that form, such as its devices.
            if (isAsItIs && !TokenPlaces.HasDrive(its) && !its.StartsWith(@"\\", StringComparison.Ordinal)) return null;
            its = InLinux(its, linux);
            its = its.Replace('/', '\\');
            if (!TokenPlaces.HasDrive(its) && !its.StartsWith(@"\\", StringComparison.Ordinal))
            {
                if (its.StartsWith('\\') || its.Split('\\')[0] == "~" || folder.Length == 0) return null;
                var from = Files.Plain(InLinux(folder, linux)).Replace('/', '\\');
                if (!TokenPlaces.HasDrive(from) && !from.StartsWith(@"\\", StringComparison.Ordinal)) return null;
                its = from.TrimEnd('\\') + '\\' + its;
            }
            var isShare = its.StartsWith(@"\\", StringComparison.Ordinal);
            var parts = new List<string>();
            // The drive, or the computer and what it shares, can't be left with "..".
            var root = isShare ? 2 : 1;
            foreach (var part in its[(isShare ? 2 : 0)..].Split('\\'))
            {
                if (part.Length == 0 && parts.Count > 0 || part == "." && parts.Count >= root) continue;
                if (part == ".." && parts.Count >= root)
                {
                    if (parts.Count == root) return null;
                    parts.RemoveAt(parts.Count - 1);
                }
                else if (!isShare && parts.Count == 0) parts.Add(part.ToUpperInvariant());
                else if (IsOdd(part) || isShare && parts.Count < root && part.AsSpan().IndexOfAny(Unseen) >= 0) return null;
                else parts.Add(part);
            }
            if (parts.Count <= root) return null;
            var whole = (isShare ? @"\\" : "") + string.Join('\\', parts);
            return Wsl.Stored(whole) ?? whole;
        }
    }

    /// Linux sees the drives of Windows below /mnt, whichever Linux it is.
    private static string InLinux(string path, string? linux) =>
        path.Length > 6 && path.StartsWith("/mnt/", StringComparison.Ordinal) && char.IsAsciiLetter(path[5]) && path[6] == '/' ? $@"{char.ToUpperInvariant(path[5])}:{path[6..]}"
        : linux is not null && path.StartsWith('/') ? $@"\\wsl$\{linux}{path}" : path;

    private static bool IsOdd(string part) =>
        part.Length is 0 or > 255 || part[^1] is '.' or ' ' || part.AsSpan().IndexOfAny(Forbidden) >= 0 || Device().IsMatch(part) || Special().IsMatch(part);

    /// What became of it. Another computer is asked only when the person allowed that one, by the name that this gave before. This can take a while.
    public static MadeLook Look(MadeFile file, IReadOnlySet<string> allowed) => Look(file, allowed, OnNetwork);

    /// Tests say which drives lead to another computer.
    internal static MadeLook Look(MadeFile file, IReadOnlySet<string> allowed, Func<string, bool> isAway)
    {
        if (!file.IsClear) return new(MadeState.Unclear);
        var (path, known) = (file.Path, "");
        try
        {
            if (Followed(ref path, ref known, allowed, isAway) is { } stops) return stops;
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                // Exists says no as well when Windows doesn't let us look, which this tells.
                _ = File.GetAttributes(path);
                return new(MadeState.Gone, Real: path);
            }
            var changed = info.LastWriteTimeUtc;
            return new(file.Written is not { } at ? MadeState.There : changed > at.UtcDateTime + Slack ? MadeState.Changed : MadeState.Same, Real: path);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return new(MadeState.Gone, Real: known); }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException) { return new(MadeState.Closed, Real: known); }
        catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException) { return new(MadeState.NoDrive); }
    }

    /// Whether its own program may open it now. What opens is where the links lead, so that has to be such a kind as well.
    public static bool MayOpen(MadeFile file, MadeLook look) => file.OpensDirectly && look.State is MadeState.Same or MadeState.Changed or MadeState.There && OpensDirectly(look.Real);

    /// One that Windows can't tell the kind of counts as another computer.
    private static bool OnNetwork(string drive) => new DriveInfo(drive).DriveType is DriveType.Network or DriveType.Unknown;

    /// Goes from the drive to the file and follows each link by its text, so that nothing is asked of a computer that wasn't allowed. Known is how far that went well.
    private static MadeLook? Followed(ref string path, ref string known, IReadOnlySet<string> allowed, Func<string, bool> isAway)
    {
        for (var links = 0; links <= 40; links++)
        {
            var parts = path.Split('\\');
            var (isLinux, isShare) = (false, path.StartsWith(@"\\", StringComparison.Ordinal));
            string? next = null;
            if (Wsl.Split(path) is var (linux, _))
            {
                if (!Wsl.Runs(linux)) return new(MadeState.LinuxOff);
                isLinux = true;
            }
            else if (isShare)
            {
                if (!allowed.Contains($@"\\{parts[2]}")) return new(MadeState.Network, $@"\\{parts[2]}");
            }
            else if (PathLinks.OfDrive(parts[0]) is not "" and var its)
            {
                if (its is null) return new(MadeState.Unclear);
                next = Joined(its, parts[1..], "");
            }
            else if (isAway(parts[0][..1]))
            {
                if (!allowed.Contains(parts[0])) return new(MadeState.Network, parts[0]);
                isShare = true;
            }
            else if (!Directory.Exists(parts[0] + '\\')) return new(MadeState.NoDrive);
            // The drive, or what a computer shares.
            var root = path[0] == '\\' ? 4 : 1;
            if (next is null) known = string.Join('\\', parts[..root]) + '\\';
            for (var i = root + 1; i <= parts.Length && next is null; i++)
            {
                var here = string.Join('\\', parts[..i]);
                if (File.GetAttributes(here).HasFlag(FileAttributes.ReparsePoint))
                {
                    if (PathLinks.Target(here, isAllowed: isLinux || isShare) is not { } target) return new(MadeState.Unclear);
                    if (target.Length > 0) { next = Joined(target, parts[i..], string.Join('\\', parts[..(i - 1)]) + '\\'); break; }
                }
                known = here;
            }
            if (next is null) return null;
            if (next.Length == 0) return new(MadeState.Unclear);
            path = next;
        }
        return new(MadeState.Unclear);

        // With the rest of the path, as a link can lead to a whole drive or to all that a computer shares. "" when that isn't clear.
        static string Joined(string target, string[] rest, string from) => Of(string.Join('\\', [target.TrimEnd('\\'), .. rest]), from, null, null) is { IsClear: true } led ? led.Path : "";
    }
}
