using System.Runtime.ExceptionServices;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>An account's replies. Before Whole some may be missing, because the app had deleted chats that were never counted.</summary>
public sealed record TokenCount(IReadOnlyList<TokenUse> Uses, DateTimeOffset Whole)
{
    /// Until when everything is in it, or null when it was never counted. It can be up to a day too early when nothing new was found.
    public DateTimeOffset? Counted { get; init; }
}

/// <summary>Counts each account's tokens and remembers them, so that only what is new has to be read. The counts of
/// a chat stay after the app deletes it. They are kept in the tokens folder: times, models, folder names and numbers.
/// With the store, nothing is written for an account that is in no list any more, whoever removed it.</summary>
public sealed class TokenLog(string root, Func<DateTimeOffset>? now = null, AccountStore? store = null)
{
    // Another number makes everything be counted again.
    private const int Version = 1;
    private static readonly byte[] Mark = "OGTK"u8.ToArray();

    private sealed record Entry(long Size, long Changed, bool Packed, long Offset, ulong Tail, string Project, List<TokenRecords.Found> Uses);

    private sealed class Index
    {
        public Dictionary<string, Entry> Files { get; } = [];
        public DateTimeOffset Whole { get; set; } = DateTimeOffset.MinValue;
        /// When it was last brought up to date, or null when it never was.
        public DateTimeOffset? Counted { get; set; }
    }

    /// Two counts at once would undo each other, and one under way would write back what was just forgotten. This holds only for those who share this log.
    private readonly SemaphoreSlim turn = new(1);
    private readonly Func<DateTimeOffset> now = now ?? (() => DateTimeOffset.UtcNow);

    /// Cancelled when the counts are erased, or the person would wait for a count that is of no use any more.
    private CancellationTokenSource erased = new();

    public const string IsOff = "Counting is off, and no counts are kept. Turn it on in OmniGraft, under Usage and cost.";

    private string PathOf(Account account) => Path.Combine(root, "tokens",
        $"{Providers.Key(account.Provider)}-{TokenRecords.Hash(Files.Full(TokenRecords.Home(account)).ToLowerInvariant()):x16}.bin");

    /// Whether anything was counted.
    internal bool Has(Account account) => File.Exists(PathOf(account));

    /// Whether the app kept any records for the account on this PC.
    public static bool HasChats(Account account)
    {
        // Older versions of Grok saved no counts, and their conversations are shown all the same.
        try { return account.Provider is Provider.Kimi or Provider.Grok ? ChatSessions.Folders(account).Count > 0 : TokenRecords.Files(account).Any(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// What was counted before, without looking for more.
    public TokenCount Saved(Account account) => Result(Load(PathOf(account)));

    /// The same for somebody who may change nothing. A damaged file stays where it is, and null says that it, or one in use, can't be read.
    public TokenCount? Look(Account account)
    {
        try { return Result(Load(PathOf(account), putAside: false)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { return null; }
    }

    /// Counts what is new and returns everything. Progress goes from 0 to 1. Waits for another count to end.
    public TokenCount Update(Account account, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        turn.Wait(cancel);
        try
        {
            // The turn is given even after a cancel, when both come together.
            cancel.ThrowIfCancellationRequested();
            // Before asking whether it is off, or an erasing that begins in between would be missed.
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel, Volatile.Read(ref erased).Token);
            // Here, because it may have been turned off while this waited.
            if (TokenChoices.Load(root).Off) throw new GraftException(IsOff);
            if (TokenPlaces.IsGone(account)) return Saved(account);
            try { return Count(account, progress, stop.Token); }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new GraftException(IsOff); }
        }
        finally { turn.Release(); }
    }

    private TokenCount Count(Account account, IProgress<double>? progress, CancellationToken cancel)
    {
        var path = PathOf(account);
        // With tens of megabytes of counts and thousands of chats, each of these takes a while.
        var listing = Task.Run(() => List(account));
        var folders = account.Provider == Provider.Antigravity ? Task.Run(() => AntigravityChats.Folders(account)) : null;
        var index = Load(path);
        var files = listing.GetAwaiter().GetResult();
        var known = index.Files;
        var projects = folders?.GetAwaiter().GetResult() ?? [];
        var started = now();
        // Whatever the app deleted since the last count, or before the first one, was missed.
        var kept = TokenRecords.KeptFor(account) is { } days ? started.AddDays(-days) : DateTimeOffset.MinValue;
        if (index.Counted is not { } last || last < kept) index.Whole = kept;
        // The list of folders can be busy, or name a chat only later.
        var unnamed = known.Where(k => k.Value.Project.Length == 0 && projects.ContainsKey(k.Key)).Select(k => k.Key).ToList();
        foreach (var key in unnamed)
        {
            var project = TokenRecords.ProjectOf(projects[key]);
            known[key] = known[key] with { Project = project, Uses = known[key].Uses.Select(u => u with { Use = u.Use with { Project = project } }).ToList() };
        }
        var changed = files.Where(f => f.Size is not null && !(known.GetValueOrDefault(f.Key) is { } old && old.Size == f.Size && old.Changed == f.File.LastWriteTimeUtc.Ticks && old.Packed == f.Packed))
            // The longest first, or one of them could be left to a single core at the end.
            .OrderByDescending(f => f.Size).ToList();
        if (changed.Count > 0)
        {
            var (all, done, saved) = (Math.Max(1, changed.Sum(f => f.Size!.Value)), 0L, System.Diagnostics.Stopwatch.StartNew());
            try
            {
                Crew.ForEachFile(changed, f => f.File.FullName, f =>
                {
                    Entry? old;
                    lock (known) old = known.GetValueOrDefault(f.Key);
                    var entry = Read(account.Provider, f.Key, f.File, f.Packed, f.Size!.Value, old, projects.GetValueOrDefault(f.Key), cancel);
                    lock (known)
                    {
                        if (entry is not null) known[f.Key] = entry;
                        done += f.Size.Value;
                        progress?.Report((double)done / all);
                        // The first count can take a while, and closing the window must not lose it.
                        if (saved.Elapsed > TimeSpan.FromSeconds(20)) { SaveFor(account, path, index); saved.Restart(); }
                    }
                }, cancel);
                index.Counted = started;
            }
            finally { lock (known) SaveFor(account, path, index); }
        }
        // Finding nothing new, or nothing at all, is a count too, but not worth a write each time.
        else if (unnamed.Count > 0 || index.Counted is not { } saved || started - saved > TimeSpan.FromDays(1))
        {
            index.Counted = started;
            SaveFor(account, path, index);
        }
        return Result(index);
    }

    /// Unless the account's files were deleted meanwhile: a new one of that name would begin with these counts.
    private void SaveFor(Account account, string path, Index index)
    {
        // One inside Linux may have stopped, and what was read of it still counts.
        if (!account.IsDefault && !Wsl.IsPath(account.HomeDir) && !Directory.Exists(account.HomeDir)) return;
        if (store is null) Save(path, index);
        else store.WhileCounted(account, () => Save(path, index));
        // Another OmniGraft, such as the command, may be counting while the person erases. Asked after the write: before it, the erasing could come in between.
        try { if (TokenChoices.Load(root).Off) Delete(path); }
        catch (GraftException) { }
    }

    /// Drops what was counted, so that the next Update counts again. Chats the app has deleted are then gone from the totals.
    public void Forget(Account account)
    {
        turn.Wait();
        try
        {
            foreach (var path in new[] { PathOf(account), PathOf(account) + Damaged }) Delete(path);
        }
        finally { turn.Release(); }
    }

    /// Stops counting and deletes every count, also those of accounts that are gone. The chats themselves are never touched.
    public void EraseAll()
    {
        // First, or a failure below would let everything be counted again.
        TokenChoices.Change(root, now => now with { Off = true });
        Interlocked.Exchange(ref erased, new()).Cancel();
        DeleteAll();
    }

    /// Deletes what an erasing left that was interrupted or couldn't delete a file. Does nothing while counting is on.
    public void FinishErasing()
    {
        if (TokenChoices.Load(root).Off) DeleteAll();
    }

    private void DeleteAll()
    {
        turn.Wait();
        try
        {
            var folder = Path.Combine(root, "tokens");
            // With those put aside as damaged, and what an interrupted write left.
            var left = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.bin*").Count(path =>
            {
                try { Delete(path); return false; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
            }) : 0;
            if (left > 0) throw new GraftException($"Counting is off, but {(left == 1 ? "1 file" : $"{left} files")} couldn't be erased. Try again.");
        }
        finally { turn.Release(); }
    }

    private static void Delete(string path)
    {
        try { Files.Retry(() => { File.Delete(path); return true; }); }
        catch (DirectoryNotFoundException) { }
    }

    private static List<(string Key, FileInfo File, bool Packed, long? Size)> List(Account account)
    {
        var places = TokenRecords.Places(account).Select(p => Task.Run(p.ToList)).ToList();
        var files = places.SelectMany(p => p.GetAwaiter().GetResult()).ToList();
        var most = Wsl.IsPath(account.HomeDir) ? Crew.MostInLinux : Math.Clamp(Environment.ProcessorCount, 1, 512);
        try { return files.AsParallel().WithDegreeOfParallelism(most).Select(f => (f.Key, f.File, Packed: f.File.Name.EndsWith(".zst"), Size: SizeOf(f.File))).ToList(); }
        // Callers know the one that is inside.
        catch (AggregateException e) { ExceptionDispatchInfo.Throw(e.InnerExceptions[0]); throw; }
    }

    private static long? SizeOf(FileInfo file)
    {
        // Windows doesn't keep the size in a folder's listing up to date while an app has the file open.
        try { file.Refresh(); return file.Length; }
        catch (IOException) { return null; }
    }

    private static Entry? Read(Provider provider, string key, FileInfo file, bool packed, long size, Entry? old, string? folder, CancellationToken cancel)
    {
        try
        {
            var changed = file.LastWriteTimeUtc.Ticks;
            if (provider == Provider.Kimi) folder = KimiTokens.FolderOf(file);
            // A helper of Grok, which is counted with the session that started it.
            else if (provider == Provider.Grok && (folder = GrokTokens.FolderOf(file)) is null) return new(size, changed, packed, 0, 0, "", []);
            using var raw = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            using var stream = packed ? new ZstdSharp.DecompressionStream(raw) : (Stream)raw;
            // Claude and Kimi only add to a file, and each line there stands by itself.
            // It can also take the end back, and what follows is then not where it was.
            var onlyGrows = provider is Provider.Claude or Provider.Kimi;
            var from = onlyGrows && old is not null && size >= old.Offset && Tail(stream, old.Offset) == old.Tail ? old.Offset : 0;
            var got = TokenRecords.Read(provider, key, stream, from, folder is not null ? TokenRecords.ProjectOf(folder) : from > 0 || provider is Provider.Antigravity or Provider.Kimi ? old?.Project ?? "" : "", cancel);
            return new(size, changed, packed, got.Offset, onlyGrows ? Tail(stream, got.Offset) : 0, got.Project,
                // The folder can be named later than the first replies.
                from == 0 ? got.Uses : [.. got.Project == old!.Project ? old.Uses : old.Uses.Select(u => u with { Use = u.Use with { Project = got.Project } }), .. got.Uses]);
        }
        // What was counted of it before still holds.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ZstdSharp.ZstdException) { return null; }
    }

    /// Stands for the last bytes before a place in a file.
    private static ulong Tail(Stream stream, long offset)
    {
        var bytes = new byte[Math.Min(offset, 256)];
        stream.Seek(offset - bytes.Length, SeekOrigin.Begin);
        return TokenRecords.Hash(bytes.AsSpan(0, stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false)));
    }

    private static TokenCount Result(Index index) => new(Distinct(index.Files), index.Whole) { Counted = index.Counted };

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

    private const string Damaged = ".damaged";

    private static Index Load(string path, bool putAside = true)
    {
        byte[] bytes;
        // Any other failure goes up: starting afresh would lose the counts of chats that are gone.
        try { bytes = Files.Retry(() => File.ReadAllBytes(path)); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return new(); }
        try
        {
            using var reader = new BinaryReader(new MemoryStream(bytes));
            if (!reader.ReadBytes(Mark.Length).AsSpan().SequenceEqual(Mark) || reader.ReadInt32() != Version) throw new FormatException();
            var index = new Index { Whole = new(reader.ReadInt64(), TimeSpan.Zero) };
            if (reader.ReadInt64() is > 0 and var counted) index.Counted = new(counted, TimeSpan.Zero);
            var count = reader.ReadInt32();
            if (count > bytes.Length) throw new FormatException();
            var words = new string[count];
            for (var i = 0; i < words.Length; i++) words[i] = reader.ReadString();
            for (var files = reader.ReadInt32(); files > 0; files--)
            {
                var (key, size, changed, packed, offset, tail, project) = (reader.ReadString(), reader.ReadInt64(), reader.ReadInt64(), reader.ReadBoolean(), reader.ReadInt64(), reader.ReadUInt64(), words[reader.ReadInt32()]);
                var session = TokenRecords.Session(key);
                var uses = new List<TokenRecords.Found>();
                for (var left = reader.ReadInt32(); left > 0; left--)
                {
                    var (id, use) = (reader.ReadUInt64(), new TokenUse(new(reader.ReadInt64(), TimeSpan.Zero), words[reader.ReadInt32()], project, session,
                        reader.Read7BitEncodedInt64(), reader.Read7BitEncodedInt64(), reader.Read7BitEncodedInt64(), reader.Read7BitEncodedInt64(), reader.Read7BitEncodedInt64()));
                    var marks = reader.ReadByte();
                    uses.Add(new(id, use with { Fast = (marks & 1) != 0, IsLow = (marks & 2) != 0 }));
                }
                index.Files[key] = new(size, changed, packed, offset, tail, project, uses);
            }
            return index;
        }
        // Damaged, or from a newer version: it is counted again, and the old one is put aside.
        catch (Exception e) when (e is IOException or IndexOutOfRangeException or ArgumentException or OverflowException or FormatException)
        {
            if (!putAside) throw new FormatException();
            File.Move(path, path + Damaged, overwrite: true);
            return new();
        }
    }

    private static void Save(string path, Index index)
    {
        var words = new Dictionary<string, int>();
        int Word(string word) => words.TryGetValue(word, out var at) ? at : words[word] = words.Count;
        var body = new MemoryStream();
        using (var writer = new BinaryWriter(body, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(index.Files.Count);
            foreach (var (key, e) in index.Files)
            {
                writer.Write(key); writer.Write(e.Size); writer.Write(e.Changed); writer.Write(e.Packed); writer.Write(e.Offset); writer.Write(e.Tail);
                writer.Write(Word(e.Project)); writer.Write(e.Uses.Count);
                foreach (var (id, u) in e.Uses)
                {
                    writer.Write(id); writer.Write(u.At.UtcTicks); writer.Write(Word(u.Model));
                    foreach (var count in new[] { u.Input, u.CacheRead, u.CacheWrite, u.CacheWriteLong, u.Output }) writer.Write7BitEncodedInt64(count);
                    // Two marks in the byte that was one, so that the counts of before stay good.
                    writer.Write((byte)((u.Fast ? 1 : 0) | (u.IsLow ? 2 : 0)));
                }
            }
        }
        var file = new MemoryStream();
        using (var writer = new BinaryWriter(file, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Mark); writer.Write(Version); writer.Write(index.Whole.UtcTicks); writer.Write(index.Counted?.UtcTicks ?? 0); writer.Write(words.Count);
            foreach (var word in words.Keys) writer.Write(word);
        }
        body.WriteTo(file);
        Files.WriteAtomic(path, file.GetBuffer().AsSpan(0, (int)file.Length));
    }
}
