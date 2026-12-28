namespace OmniGraft.Core;

/// <summary>What a search for secrets came upon and didn't read. Unread are files and folders, and Links those that lead elsewhere, which are never followed.</summary>
public readonly record struct SecretGaps(int Unread, int Links = 0)
{
    public bool IsNone => Unread + Links == 0;
    public static SecretGaps operator +(SecretGaps gaps, int unread) => gaps with { Unread = gaps.Unread + unread };
}

/// <summary>The one place where all that is counted. Each path counts once, however often somebody fails at it.</summary>
internal sealed class SecretMissing
{
    private readonly HashSet<string> unread = new(StringComparer.OrdinalIgnoreCase), links = new(StringComparer.OrdinalIgnoreCase);

    public void Unread(string path) { lock (unread) unread.Add(path); }
    public void Link(string path) { lock (unread) links.Add(path); }
    public SecretGaps Gaps { get { lock (unread) return new(unread.Count, links.Count); } }
}

/// <summary>A folder in which an app keeps conversations. Files says which of its files are theirs, and Folders the same for a link or a folder that can't be opened. Null is for all.</summary>
internal sealed record SecretRoot(Account Home, string Folder, Func<string, bool>? Files = null, Func<string, bool>? Folders = null)
{
    /// Every file in it. Whatever can't be listed or leads elsewhere is counted. A folder that is gone meanwhile takes only its own files along.
    public IEnumerable<FileInfo> Each(IReadOnlyList<string> searched, SecretMissing missing, CancellationToken cancel)
    {
        if (LinkAbove() is { } link) { Leave(link, Folder); yield break; }
        var left = new Stack<string>();
        if (Directory.Exists(Folder)) left.Push(Folder);
        while (left.TryPop(out var folder))
        {
            cancel.ThrowIfCancellationRequested();
            List<FileSystemInfo> inside;
            try { inside = [.. new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0 })]; }
            catch (DirectoryNotFoundException)
            {
                // Gone meanwhile, or moved to where nothing is now. Only the usual account's own folder can still be a link here.
                if (Core.Files.IsLink(folder)) missing.Link(folder);
                continue;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (Folders?.Invoke(folder) != false) missing.Unread(folder);
                continue;
            }
            foreach (var one in inside)
            {
                var isFile = one is FileInfo;
                if (one.Attributes.HasFlag(FileAttributes.ReparsePoint)) { if ((isFile ? Files : Folders)?.Invoke(one.FullName) != false) Leave(one.FullName, one.FullName); }
                else if (!isFile) left.Push(one.FullName);
                else if (Files?.Invoke(one.FullName) != false) yield return (FileInfo)one;
            }
        }

        // What it leads to may be searched where it is. One that leads nowhere has only its own path, and so has something that is no link and can't be read either.
        void Leave(string path, string its)
        {
            var real = Core.Files.Real(its);
            var leads = !Core.Files.Same(real, its) && !Core.Files.Same(real, Path.Combine(Core.Files.Real(Path.GetDirectoryName(its)!), Path.GetFileName(its)));
            if (leads && searched.Any(s => Core.Files.Same(s, real) || Core.Files.IsInside(real, s))) return;
            if (leads || new FileInfo(path).LinkTarget is not null) missing.Link(path); else missing.Unread(path);
        }
    }

    /// It could lead into another account. The usual account's own folder may have been moved with one.
    public string? LinkAbove()
    {
        if (Home.IsDefault) return null;
        for (var folder = Folder; folder is not null; folder = Path.GetDirectoryName(folder))
        {
            if (Core.Files.IsLink(folder)) return folder;
            if (new[] { Home.HomeDir, Home.DataDir }.Any(its => its is not null && Core.Files.Same(its, folder))) return null;
        }
        return null;
    }
}

/// <summary>The text of a file that can be anything.</summary>
internal static class SecretFiles
{
    private static readonly byte[] Zstandard = [0x28, 0xB5, 0x2F, 0xFD];
    /// How pictures, sound, films, PDFs and archives begin.
    private static readonly byte[][] Packed =
    [
        [0x89, .. "PNG"u8], [0xFF, 0xD8, 0xFF], [.. "GIF87a"u8], [.. "GIF89a"u8], [.. "%PDF-"u8], [.. "II*\0"u8], [.. "MM\0*"u8], [0, 0, 1, 0], [.. "OggS\0"u8], [.. "ID3\x03"u8], [.. "ID3\x04"u8], [.. "fLaC\0"u8], [0x1A, 0x45, 0xDF, 0xA3],
        [.. "PK\x03\x04"u8], [.. "PK\x05\x06"u8], [0x1F, 0x8B, 8], [.. "7z"u8, 0xBC, 0xAF, 0x27, 0x1C], [0xFD, .. "7zXZ\0"u8], [.. "BZh91AY&SY"u8], [.. "Rar!\x1A\a"u8],
    ];

    private static bool IsPacked(ReadOnlySpan<byte> start)
    {
        foreach (var its in Packed) if (start.StartsWith(its)) return true;
        // The size stands before or behind the first word.
        return start.Length >= 12 && (start[4..].StartsWith("ftyp"u8) && start[0] == 0
            || start.StartsWith("RIFF"u8) && (start[8..].StartsWith("WEBP"u8) || start[8..].StartsWith("WAVE"u8) || start[8..].StartsWith("AVI "u8)));
    }

    /// Null for a picture or an archive. IsWhole is false when the file is longer than what is read.
    public static (Memory<byte> Text, bool IsWhole)? Read(string file, int longest)
    {
        // As it is, whatever its name says about packing. How long it is only the open file knows for sure, as Windows writes that into its folder late.
        using var opened = ChatFiles.Open(file, out var raw);
        var start = new byte[16];
        var had = raw.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
        if (IsPacked(start.AsSpan(0, had))) return null;
        raw.Seek(0, SeekOrigin.Begin);
        if (!start.AsSpan().StartsWith(Zstandard))
        {
            var bytes = new byte[Math.Min(raw.Length, longest)];
            return (Plain(bytes.AsMemory(0, raw.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false))), raw.Length <= longest);
        }
        using var unpacked = new ZstdSharp.DecompressionStream(raw, leaveOpen: true);
        var (text, part) = (new MemoryStream(), new byte[1 << 16]);
        while (text.Length <= longest && unpacked.Read(part) is > 0 and var more) text.Write(part, 0, more);
        return (Plain(text.GetBuffer().AsMemory(0, (int)Math.Min(text.Length, longest))), text.Length <= longest);
    }

    /// Text in two bytes for each letter loses the empty ones, also where only a part of the file is written so, as by wsl.exe. Any other empty byte ends a line, as between the names of files.
    internal static Memory<byte> Plain(Memory<byte> bytes)
    {
        var all = bytes.Span;
        var length = 0;
        if (all.IndexOf((byte)0) < 0) return bytes;
        var made = new byte[all.Length];
        for (var i = 0; i < all.Length; i++)
            if (all[i] != 0) made[length++] = all[i];
            else if (!(i >= 2 && all[i - 2] == 0 && all[i - 1] != 0 || i + 2 < all.Length && all[i + 2] == 0 && all[i + 1] != 0)) made[length++] = (byte)'\n';
        return made.AsMemory(0, length);
    }
}
