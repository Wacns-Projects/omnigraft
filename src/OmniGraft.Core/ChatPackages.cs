using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>A file of a packed conversation. Place is where it belongs in the folder of an account, with slashes, and Entry its name in the package.</summary>
public sealed record PackedFile(string Place, string Entry, long Size, string Hash);
/// <summary>A conversation in a package. Its record is the first file. Name is what a person called it in ChatGPT.</summary>
public sealed record PackedChat(Provider App, string Id, string Title, string Folder, DateTimeOffset Last, string? Name, IReadOnlyList<PackedFile> Files);

/// <summary>Takes conversations of Claude and ChatGPT to another PC in one file. Whoever made such a file may have changed it, so nothing in it is taken for a path
/// or a permission: the places have to look exactly as the tools name them, and what the agent was allowed to do is taken out.</summary>
public sealed partial class ChatPackages(ICodexThreads? codex = null)
{
    public const string Ending = ".omnigraft-chats";
    private const string Index = "manifest.json", Unfinished = ".tmp", Begun = "omnigraft-";
    private const int Format = 1, MostChats = 5_000, MostFiles = 50_000, MostShrunk = 200;
    private const long LeaveFree = 1L << 30, LargestFile = 1L << 30, LargestIndex = 32L << 20;
    private readonly ICodexThreads codex = codex ?? new CodexThreads();

    private sealed record Manifest(int Format, IReadOnlyList<PackedChat> Chats);

    /// What else a session of Kimi or Grok would bring to another PC, such as rights that were given, isn't known surely enough.
    public static bool CanPack(Chat chat) => !SessionFiles.Are(chat.Home.Provider) && DeletedChats.CanDelete(chat);

    /// Writes them to the file, over one that is there, and says how many it was. One that is in several accounts is taken from where it was used last.
    public static int Save(IReadOnlyList<Chat> chats, string file, CancellationToken cancel)
    {
        var made = file + Unfinished;
        try
        {
            var (packed, places) = (new List<PackedChat>(), new Dictionary<string, (string From, PackedFile Item)>(StringComparer.OrdinalIgnoreCase));
            var its = chats.GroupBy(c => (c.Home.Provider, c.Id.ToUpperInvariant())).Select(g => g.MaxBy(c => c.Last)!).ToList();
            if (its.Count > MostChats) throw new GraftException(Phrase.Count(MostChats, $"A file can have up to 1 conversation. Choose fewer.", $"A file can have up to {MessageNumbers.Count(MostChats):count} conversations. Choose fewer."));
            using (var zip = new ZipArchive(new FileStream(made, FileMode.Create), ZipArchiveMode.Create))
            {
                var count = 0;
                foreach (var chat in its)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (!CanPack(chat)) throw new GraftException(Phrase.Of("OmniGraft can't pack this conversation."));
                    if (!File.Exists(chat.File)) throw new GraftException(Phrase.Of($"“{chat.Title}” isn't there any more."));
                    var (app, items, files) = (chat.Home.Provider, new List<PackedFile>(), Of(chat, () => PlacesOf(chat, cancel).ToList()));
                    var positions = app == Provider.ChatGpt ? Of(chat, () => Positions.Of(files.Select(f => (f.Place, new Func<Stream>(() => ChatFiles.Open(f.From, out _)))).ToList(), cancel)) : null;
                    foreach (var (from, place) in files)
                    {
                        // Two conversations can begin with the same earlier one.
                        if (places.TryGetValue($"{app}/{place}", out var before))
                        {
                            if (!Files.Same(before.From, from)) throw new GraftException(Phrase.Of($"“{chat.Title}” shares a file with a conversation of another account. Save them one after the other."));
                            items.Add(before.Item);
                            continue;
                        }
                        if (++count > MostFiles) throw new GraftException(Phrase.Of("These conversations have too many files for one package. Choose fewer."));
                        using var stream = zip.CreateEntry($"{count}").Open();
                        using var source = ChatFiles.Open(from, out _);
                        using var target = new Counted(stream, LargestFile);
                        Of(chat, () =>
                        {
                            if (IsRecord(place)) ChatCleaner.For(app).Clean(source, target, positions, cancel); else source.CopyTo(target);
                            return true;
                        });
                        items.Add(new(place, $"{count}", target.Size, target.Hash()));
                        places[$"{app}/{place}"] = (from, items[^1]);
                    }
                    packed.Add(new(app, chat.Id, chat.Title, chat.Folder, chat.Last, app == Provider.ChatGpt ? CodexChats.NameOf(chat) : null, items));
                }
                using var index = zip.CreateEntry(Index).Open();
                JsonSerializer.Serialize(index, new Manifest(Format, packed));
            }
            // Better to know here than on the other PC.
            try { Look(made); }
            catch (GraftException) { throw new GraftException(Phrase.Of("The file couldn't be made in a way that OmniGraft can open again, so nothing was saved. Try fewer conversations.")); }
            File.Move(made, file, overwrite: true);
            return packed.Count;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"The file couldn't be written. {e.Message}")); }
        finally { TryDelete(made); }

        // With several, the person has to know which one to leave out.
        T Of<T>(Chat chat, Func<T> make)
        {
            try { return make(); }
            catch (GraftException e) when (chats.Count > 1) { throw new GraftException($"“{chat.Title}”: {e.Message}"); }
        }
    }

    /// The files of a conversation that another PC can use, its record first.
    private static IEnumerable<(string From, string Place)> PlacesOf(Chat chat, CancellationToken cancel)
    {
        if (chat.Home.Provider == Provider.ChatGpt)
        {
            foreach (var file in CodexChats.Together(chat, cancel)) yield return (file, PlaceOf(Path.GetFileName(file)));
            yield break;
        }
        var project = Path.GetDirectoryName(Files.Full(chat.File))!;
        foreach (var file in DeletedChats.Together(chat).Where(f => Files.IsInside(f, project)))
            if ($"projects/{Path.GetFileName(project)}/{Path.GetRelativePath(project, file).Replace('\\', '/')}" is var place && IsPlace(Provider.Claude, place)) yield return (file, place);
            else if (Files.Same(file, chat.File)) throw new GraftException(Phrase.Of("The folder of this conversation has a name that OmniGraft can't pack."));
    }

    /// Codex sorts its records by the day in their name. One from the archive is no longer archived on the other PC.
    private static string PlaceOf(string name)
    {
        if (name.EndsWith(".zst", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return Rollout().Match(name) is { Success: true } its ? $"sessions/{its.Groups[1].Value}/{its.Groups[2].Value}/{its.Groups[3].Value}/{name}" : throw new GraftException(Phrase.Of("This conversation has a file with a name that OmniGraft doesn't know."));
    }

    [GeneratedRegex(@"\Arollout-(\d{4})-(\d\d)-(\d\d)T\d\d-\d\d-\d\d-([0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12})(?:_[0-9a-f-]{36})?\.jsonl\z", RegexOptions.CultureInvariant)]
    private static partial Regex Rollout();
    [GeneratedRegex(@"\Aprojects/[A-Za-z0-9-]{1,255}/[0-9A-Fa-f-]{36}(?:\.jsonl|/(?:subagents|tool-results)(?:/[A-Za-z0-9_-][A-Za-z0-9._-]{0,120}){0,4}/[A-Za-z0-9_-][A-Za-z0-9._-]{0,120}\.(?:jsonl|json|txt|md))\z", RegexOptions.CultureInvariant)]
    private static partial Regex ClaudePlace();
    /// Windows takes these for devices, whatever comes after a dot.
    [GeneratedRegex(@"(?:^|/)(?:con|prn|aux|nul|com\d|lpt\d)(?:\.[^/]*)?(?:/|$)|\.(?:/|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Forbidden();

    private static bool IsPlace(Provider app, string place) => !Forbidden().IsMatch(place)
        && (app == Provider.Claude ? ClaudePlace().IsMatch(place)
            : app == Provider.ChatGpt && place[(place.LastIndexOf('/') + 1)..] is var name && Rollout().IsMatch(name) && place == PlaceOf(name));
    private static bool IsRecord(string place) => place.EndsWith(".jsonl", StringComparison.Ordinal);

    /// What a package has, after everything in its list was checked.
    public static IReadOnlyList<PackedChat> Look(string file)
    {
        try
        {
            using var zip = ZipFile.OpenRead(file);
            return Look(zip, new FileInfo(file).Length);
        }
        catch (Exception e) when (e is InvalidDataException or JsonException or NotSupportedException) { throw new GraftException(Phrase.Of("This isn't a file with conversations from OmniGraft, or it is damaged.")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"The file couldn't be opened. {e.Message}")); }
    }

    private static IReadOnlyList<PackedChat> Look(ZipArchive zip, long packed)
    {
        if (zip.GetEntry(Index) is not { } index || zip.Entries.Count > MostFiles + 1) throw new InvalidDataException();
        using var list = new MemoryStream();
        using (var stream = index.Open()) CopyUpTo(stream, list, LargestIndex);
        list.Position = 0;
        var manifest = JsonSerializer.Deserialize<Manifest>(list) ?? throw new InvalidDataException();
        if (manifest.Format > Format) throw new GraftException(Phrase.Of("This file was made by a newer OmniGraft. Update OmniGraft on this PC first."));
        if (manifest.Format != Format || manifest.Chats is not { Count: > 0 and <= MostChats } chats) throw new InvalidDataException();
        var (places, entries, ids) = (new Dictionary<string, PackedFile>(StringComparer.OrdinalIgnoreCase), new HashSet<string>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        foreach (var chat in chats)
        {
            if (chat is not { Id: { } id, Title: not null, Folder: not null, Files: { Count: > 0 } files } || !ChatResume.IsId(id) || !ids.Add($"{chat.App}/{id}")) throw new InvalidDataException();
            foreach (var item in files)
                if (item is not { Place: { } place, Entry: not null, Hash: not null, Size: >= 0 and <= LargestFile } || !IsPlace(chat.App, place)
                    // Conversations can share a file, but no two files are the same bytes of the package.
                    || (places.TryGetValue($"{chat.App}/{place}", out var before) ? before != item : !entries.Add(item.Entry))) throw new InvalidDataException();
                else places[$"{chat.App}/{place}"] = item;
            // The first is the record, and all of a Claude conversation is in one project. What it began with can have an ID of its own.
            var record = files[0].Place;
            if (!(chat.App == Provider.Claude ? record.EndsWith($"/{id}.jsonl", StringComparison.OrdinalIgnoreCase) && record.Count(c => c == '/') == 2 : id.Equals(CodexChats.IdOf(record), StringComparison.OrdinalIgnoreCase))
                || chat.App == Provider.Claude && files.Any(f => !f.Place.StartsWith(record[..(record.LastIndexOf('/') + 1)], StringComparison.Ordinal)) || files.DistinctBy(f => f.Place).Count() != files.Count) throw new InvalidDataException();
        }
        // Records shrink to a tenth or so. One made to fill the disk shrinks far more.
        if (places.Values.Sum(f => f.Size) > (packed + (1L << 20)) * MostShrunk) throw new InvalidDataException();
        return chats;
    }

    /// Adds those of the account's app, and says how many it was and how many were there already.
    public (int Added, int Known) Add(string file, Account target, CancellationToken cancel)
    {
        if (target is not { IsPlace: false, LimitsOnly: false, IsExport: false } || !AppParts.HasChatFiles(target.Provider)) throw new GraftException(Phrase.Of("Conversations can't be added to this account."));
        var home = Files.Full(TokenRecords.Home(target));
        if (!Directory.Exists(home)) throw new GraftException(Phrase.Of("That account has no folder yet. Open its app once first."));
        try
        {
            using var zip = ZipFile.OpenRead(file);
            var its = Look(zip, new FileInfo(file).Length).Where(c => c.App == target.Provider).ToList();
            var (added, known, problem) = (0, 0, (GraftException?)null);
            bool Has(string id) => target.Provider == Provider.Claude ? ClaudeChats.Has(target, id) : CodexChats.Has(target, id);
            // Another one of these can bring the one it began in along.
            var before = its.Where(c => Has(c.Id)).Select(c => c.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var chat in its)
                try
                {
                    if (Has(chat.Id)) { if (before.Contains(chat.Id)) known++; else added++; continue; }
                    if (target.Provider == Provider.Claude) ChatResume.RefuseIfRunFrom(home, chat.Files.Where(f => !File.Exists(Path.Combine(home, f.Place))).Select(f => f.Place));
                    Add(zip, chat, target, home, cancel);
                    added++;
                    if (target.Provider == Provider.ChatGpt) List(chat, target);
                }
                catch (GraftException e) { problem ??= new($"“{chat.Title}”: {e.Message}"); }
                catch (Exception e) when (e is InvalidDataException or NotSupportedException) { problem ??= new(Phrase.Of($"“{chat.Title}” is damaged in this file, so it wasn't added.")); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problem ??= new(Phrase.Of($"“{chat.Title}” couldn't be added. {e.Message}")); }
            return problem is null ? (added, known) : throw new GraftException(added == 0 ? problem.Message : $"{problem.Message} {Phrase.Count(added, $"1 conversation was added.", $"{MessageNumbers.Count(added):count} conversations were added.")}");
        }
        catch (Exception e) when (e is InvalidDataException or JsonException or NotSupportedException) { throw new GraftException(Phrase.Of("This isn't a file with conversations from OmniGraft, or it is damaged.")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"The conversations couldn't be added. {e.Message}")); }
    }

    private void List(PackedChat chat, Account target)
    {
        try { codex.TakeBack(target, chat.Files.Select(f => CodexChats.IdOf(f.Place)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList(), chat.Name is { Length: > 0 and < 500 } name ? name : null); }
        catch (GraftException e) { throw new GraftException(Phrase.Of($"The conversation is added, but Codex didn't put it in its list. {e.Message}")); }
    }

    private static void Add(ZipArchive zip, PackedChat chat, Account target, string home, CancellationToken cancel)
    {
        if (!Files.HasRoom(home, chat.Files.Sum(f => f.Size) + LeaveFree)) throw new GraftException(Phrase.Of("There is too little room on the disk to add it."));
        var (made, moved, isWhole) = (new List<(string From, string To)>(), new List<string>(), false);
        // Every record is read from the package as often as needed, and never more of it than its size says.
        Checked Open(PackedFile item) => new((zip.GetEntry(item.Entry) ?? throw new InvalidDataException()).Open(), item.Size);
        try
        {
            var positions = chat.App == Provider.ChatGpt ? Positions.Of(chat.Files.Select(f => (f.Place, new Func<Stream>(() => Open(f)))).ToList(), cancel) : null;
            foreach (var item in chat.Files)
            {
                cancel.ThrowIfCancellationRequested();
                var to = Path.GetFullPath(Path.Combine(home, item.Place.Replace('/', '\\')));
                var folder = Path.GetDirectoryName(to)!;
                if (!Files.IsInside(to, home) || DeletedChats.HasLink(folder, home)) throw new GraftException(Phrase.Of("A folder in this account is a link to another place, so OmniGraft doesn't write there."));
                Directory.CreateDirectory(folder);
                var part = Path.Combine(folder, Begun + Guid.NewGuid().ToString("N")[..8] + Unfinished);
                made.Add((part, to));
                string hash;
                using (var file = new FileStream(part, FileMode.CreateNew))
                using (var source = Open(item))
                // It was cleaned when it was packed, so it doesn't grow now.
                using (var counted = new Counted(file, item.Size + (1L << 20)))
                {
                    if (!IsRecord(item.Place)) source.CopyTo(counted);
                    else if (ChatCleaner.For(chat.App).Clean(source, counted, positions, cancel) is var first && chat.App == Provider.ChatGpt)
                    {
                        if (first is not { } meta || !string.Equals(meta.Field("id").Text(), CodexChats.IdOf(item.Place), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
                        CodexChats.RefuseIfOfAnother(meta, target);
                    }
                    source.Finish(item.Hash);
                    file.Flush(flushToDisk: true);
                    hash = counted.Hash();
                }
                if (Path.Exists(to))
                {
                    // What it began with came with another conversation.
                    if (item == chat.Files[0] || !File.Exists(to) || DeletedChats.HashOf(to) != hash) throw new GraftException(Phrase.Of("That account has other files of a conversation with this ID."));
                    made.RemoveAt(made.Count - 1);
                    TryDelete(part);
                    continue;
                }
                // Claude Code deletes old ones by the time of the file, and Codex sorts by it.
                File.SetLastWriteTimeUtc(part, chat.App == Provider.ChatGpt && chat.Last.UtcDateTime is { Year: > 2020 } last && last < DateTime.UtcNow ? last : DateTime.UtcNow);
            }
            // The record goes last, because the tool finds the rest through it.
            foreach (var (from, to) in made.AsEnumerable().Reverse()) { File.Move(from, to); moved.Add(to); }
            isWhole = true;
        }
        finally
        {
            foreach (var (from, _) in made) TryDelete(from);
            if (!isWhole) foreach (var to in moved) TryDelete(to);
        }
    }

    private static void CopyUpTo(Stream from, Stream to, long most)
    {
        var part = new byte[1 << 16];
        for (int read; (read = from.Read(part)) > 0; to.Write(part, 0, read)) if ((most -= read) < 0) throw new InvalidDataException();
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// Notes the size and the hash of what is written through it.
    private sealed class Counted(Stream inner, long most) : Through(inner)
    {
        private readonly IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        public long Size { get; private set; }
        public override bool CanWrite => true;
        public override void Write(ReadOnlySpan<byte> part)
        {
            if ((Size += part.Length) > most) throw new GraftException(Phrase.Of("A file of this conversation is too large to pack."));
            hash.AppendData(part);
            Inner.Write(part);
        }
        public override void Write(byte[] part, int start, int count) => Write(part.AsSpan(start, count));
        public string Hash() => Convert.ToHexString(hash.GetHashAndReset());
        protected override void Dispose(bool disposing) { hash.Dispose(); base.Dispose(disposing); }
    }

    /// Reads no more than there should be, whatever the package says of itself, and compares the hash at the end.
    private sealed class Checked(Stream inner, long size) : Through(inner)
    {
        private readonly IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private long left = size;
        public override bool CanRead => true;
        public override int Read(Span<byte> part)
        {
            var read = Inner.Read(part);
            if ((left -= read) < 0) throw new InvalidDataException();
            hash.AppendData(part[..read]);
            return read;
        }
        public override int Read(byte[] part, int start, int count) => Read(part.AsSpan(start, count));
        public void Finish(string expected)
        {
            CopyTo(Null);
            if (left != 0 || !Convert.ToHexString(hash.GetHashAndReset()).Equals(expected, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
        }
        protected override void Dispose(bool disposing) { hash.Dispose(); Inner.Dispose(); base.Dispose(disposing); }
    }

    internal abstract class Through(Stream inner) : Stream
    {
        protected Stream Inner { get; } = inner;
        public override bool CanRead => false;
        public override bool CanWrite => false;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => Inner.Flush();
        public override int Read(byte[] part, int start, int count) => throw new NotSupportedException();
        public override void Write(byte[] part, int start, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
