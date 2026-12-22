namespace OmniGraft.Core;

/// <summary>Counts each account's tokens and remembers them, so that only what is new has to be read. The counts of
/// a chat stay after the app deletes it. They are kept in the tokens folder: times, models, folder names and numbers.</summary>
public sealed class TokenLog(string root)
{
    // Another number makes everything be counted again.
    private const int Version = 1;
    private static readonly byte[] Mark = "OGTK"u8.ToArray();

    private sealed record Entry(long Size, long Changed, bool Packed, long Offset, string Project, List<TokenRecords.Found> Uses);

    /// Antigravity keeps no counts that can be read.
    public static bool Supports(Provider provider) => TokenRecords.Supports(provider);

    private string PathOf(Account account) => Path.Combine(root, "tokens",
        $"{Providers.Key(account.Provider)}-{(account.IsDefault ? Account.DefaultName : TokenRecords.Hash(Files.Full(account.HomeDir!).ToLowerInvariant()).ToString("x16"))}.bin");

    /// What was counted before, without looking for more.
    public IReadOnlyList<TokenUse> Saved(Account account) => Distinct(Load(PathOf(account)));

    /// Counts what is new and returns everything. Progress goes from 0 to 1.
    public IReadOnlyList<TokenUse> Update(Account account, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        if (!Supports(account.Provider)) return [];
        var path = PathOf(account);
        var known = Load(path);
        var changed = TokenRecords.Files(account)
            .Select(f => (f.Key, f.File, Packed: f.File.Name.EndsWith(".zst"), Size: SizeOf(f.File)))
            .Where(f => f.Size is not null && !(known.GetValueOrDefault(f.Key) is { } old && old.Size == f.Size && old.Changed == f.File.LastWriteTimeUtc.Ticks && old.Packed == f.Packed))
            .ToList();
        if (changed.Count > 0)
        {
            var (all, done, saved) = (Math.Max(1, changed.Sum(f => f.Size!.Value)), 0L, System.Diagnostics.Stopwatch.StartNew());
            // Not every core: this runs beside the person's work.
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 4, 1, 4), CancellationToken = cancel };
            try
            {
                Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(changed, System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering), options, f =>
                {
                    Entry? old;
                    lock (known) old = known.GetValueOrDefault(f.Key);
                    var entry = Read(account.Provider, f.Key, f.File, f.Packed, f.Size!.Value, old, cancel);
                    lock (known)
                    {
                        if (entry is not null) known[f.Key] = entry;
                        done += f.Size.Value;
                        progress?.Report((double)done / all);
                        // The first count can take a while, and closing the window must not lose it.
                        if (saved.Elapsed > TimeSpan.FromSeconds(20)) { Save(path, known); saved.Restart(); }
                    }
                });
            }
            finally { lock (known) Save(path, known); }
        }
        return Distinct(known);
    }

    /// Drops what was counted, so that the next Update counts again. Chats the app has deleted are then gone from the totals.
    public void Forget(Account account)
    {
        try { Files.Retry(() => { File.Delete(PathOf(account)); return true; }); }
        catch (DirectoryNotFoundException) { }
    }

    private static long? SizeOf(FileInfo file)
    {
        try { return file.Length; }
        catch (IOException) { return null; }
    }

    private static Entry? Read(Provider provider, string key, FileInfo file, bool packed, long size, Entry? old, CancellationToken cancel)
    {
        try
        {
            var changed = file.LastWriteTimeUtc.Ticks;
            using var raw = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            using var stream = packed ? new ZstdSharp.DecompressionStream(raw) : (Stream)raw;
            // Claude only adds to a file, and each line there stands by itself.
            var from = provider == Provider.Claude && old is not null && size >= old.Offset ? old.Offset : 0;
            var got = TokenRecords.Read(provider, key, stream, from, from > 0 ? old!.Project : "", cancel);
            return new(size, changed, packed, got.Offset, got.Project, from > 0 ? [.. old!.Uses, .. got.Uses] : got.Uses);
        }
        // What was counted of it before still holds.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ZstdSharp.ZstdException) { return null; }
    }

    /// A reply counts once, wherever and however often it was saved. A later copy can have the fuller count.
    private static List<TokenUse> Distinct(Dictionary<string, Entry> known)
    {
        var uses = new Dictionary<ulong, TokenUse>();
        // In a fixed order, so that a reply found in two chats always belongs to the same one.
        foreach (var (_, entry) in known.OrderBy(k => k.Key, StringComparer.Ordinal))
            foreach (var (id, use) in entry.Uses)
                if (!uses.TryGetValue(id, out var other)) uses[id] = use;
                else if (use.Total > other.Total) uses[id] = use with { Session = other.Session, Project = other.Project };
        return uses.Values.OrderBy(u => u.At).ToList();
    }

    private static Dictionary<string, Entry> Load(string path)
    {
        try
        {
            var bytes = Files.Retry(() => File.ReadAllBytes(path));
            using var reader = new BinaryReader(new MemoryStream(bytes));
            if (!reader.ReadBytes(Mark.Length).AsSpan().SequenceEqual(Mark) || reader.ReadInt32() != Version) return [];
            var words = new string[reader.ReadInt32()];
            for (var i = 0; i < words.Length; i++) words[i] = reader.ReadString();
            var known = new Dictionary<string, Entry>();
            for (var files = reader.ReadInt32(); files > 0; files--)
            {
                var (key, size, changed, packed, offset, project) = (reader.ReadString(), reader.ReadInt64(), reader.ReadInt64(), reader.ReadBoolean(), reader.ReadInt64(), words[reader.ReadInt32()]);
                var session = TokenRecords.Session(key);
                var uses = new List<TokenRecords.Found>();
                for (var left = reader.ReadInt32(); left > 0; left--)
                    uses.Add(new(reader.ReadUInt64(), new(new(reader.ReadInt64(), TimeSpan.Zero), words[reader.ReadInt32()], project, session,
                        reader.Read7BitEncodedInt64(), reader.Read7BitEncodedInt64(), reader.Read7BitEncodedInt64(), reader.Read7BitEncodedInt64(),
                        reader.Read7BitEncodedInt64(), reader.ReadBoolean())));
                known[key] = new(size, changed, packed, offset, project, uses);
            }
            return known;
        }
        // Missing or damaged: it is counted again.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or IndexOutOfRangeException or ArgumentException or OverflowException or FormatException) { return []; }
    }

    private static void Save(string path, Dictionary<string, Entry> known)
    {
        var words = new Dictionary<string, int>();
        int Word(string word) => words.TryGetValue(word, out var at) ? at : words[word] = words.Count;
        var body = new MemoryStream();
        using (var writer = new BinaryWriter(body, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(known.Count);
            foreach (var (key, e) in known)
            {
                writer.Write(key); writer.Write(e.Size); writer.Write(e.Changed); writer.Write(e.Packed); writer.Write(e.Offset);
                writer.Write(Word(e.Project)); writer.Write(e.Uses.Count);
                foreach (var (id, u) in e.Uses)
                {
                    writer.Write(id); writer.Write(u.At.UtcTicks); writer.Write(Word(u.Model));
                    foreach (var count in new[] { u.Input, u.CacheRead, u.CacheWrite, u.CacheWriteLong, u.Output }) writer.Write7BitEncodedInt64(count);
                    writer.Write(u.Fast);
                }
            }
        }
        var file = new MemoryStream();
        using (var writer = new BinaryWriter(file, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Mark); writer.Write(Version); writer.Write(words.Count);
            foreach (var word in words.Keys) writer.Write(word);
        }
        body.WriteTo(file);
        Files.WriteAtomic(path, file.GetBuffer().AsSpan(0, (int)file.Length));
    }
}
