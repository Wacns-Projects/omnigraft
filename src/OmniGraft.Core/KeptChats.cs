using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Copies of conversations in OmniGraft's own folder. The originals are only read. Each copy is a folder of its own with everything it needs, laid out
/// as in the tool's own, so that the same reader finds all of it, and one copy never depends on another.</summary>
public sealed class KeptChats(string root, Action<string>? recycle = null)
{
    /// Claude Code deletes when it starts, and the PC may be off for some days before that.
    internal static readonly TimeSpan Soon = TimeSpan.FromDays(10);
    private const long LeaveFree = 1L << 30;
    public static string OnlyACopy => Phrase.Of("The original of this conversation is gone, and this is the copy OmniGraft kept. A copy can be read, but not continued.");

    /// <summary>What a copy is of. Titles are often kept elsewhere by the app, Size is that of the original, and File is where the record is in the copy.</summary>
    private sealed record Entry(string Id, string Title, long Size, string File);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly Lock gate = new();

    // Short, because the paths inside can be long. An id comes from a record, and could be any text.
    internal static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToUpperInvariant())))[..16];
    internal string FolderOf(Account account) => Path.Combine(root, "kept", $"{Providers.Key(account.Provider)}-{Hash(Files.Full(TokenRecords.Home(account)))}");
    private static string IndexIn(string folder) => Path.Combine(folder, "kept.json");
    internal string FolderOf(Chat chat) => chat.IsKeptCopy ? chat.Home.HomeDir! : Path.Combine(FolderOf(chat.Home), Hash(chat.Id));

    /// Whether a copy can be made. Antigravity has all conversations in databases it goes on writing to.
    public static bool CanKeep(Chat chat) => chat.Home is { IsExport: false } && AppParts.HasChatFiles(chat.Home.Provider) && chat is { IsKeptCopy: false, Helper: null, Version: "", Deleted: null } && Files.IsInside(chat.File, TokenRecords.Home(chat.Home));

    /// Says which chats of an account have a copy, and adds those whose original is gone.
    public ChatList Merge(Account account, ChatList list, CancellationToken cancel)
    {
        var place = FolderOf(account);
        if (!Directory.Exists(place)) return list;
        lock (gate)
        {
            Repair(place);
            var copies = Directory.GetDirectories(place).Where(d => !d.EndsWith(Unfinished) && !d.EndsWith(Replaced)).Select(d => (Folder: d, About: Read(d))).ToList();
            var here = list.Chats.ToLookup(c => Hash(c.Id));
            // One whose record is lost is no copy, whatever is written beside it.
            var (current, home) = (new HashSet<string>(), TokenRecords.Home(account));
            Crew.ForEach(copies.Where(c => c.About is { } its && File.Exists(Path.Combine(c.Folder, its.File)) && here[Path.GetFileName(c.Folder)].Any(h => h.Size == its.Size)).ToList(), copy =>
            {
                if (!IsCurrent(copy.Folder, copy.About!.File, home)) return;
                lock (current) current.Add(Path.GetFileName(copy.Folder));
            }, cancel);
            var (gone, lost) = (new List<Chat>(), 0);
            Crew.ForEach(copies.Where(c => !here.Contains(Path.GetFileName(c.Folder))).ToList(), copy =>
            {
                // It can hold earlier parts too, which are chats of their own.
                var found = ListIn(account, copy.Folder, cancel).Chats.FirstOrDefault(c => Hash(c.Id) == Path.GetFileName(copy.Folder));
                lock (gone)
                    if (found is null) lost++;
                    else gone.Add(found with { IsKeptCopy = true, HasCopy = true, EndsOn = null, CopyOf = null, OnlyRead = OnlyACopy, Title = copy.About is { Title.Length: > 0 } known ? known.Title : found.Title });
            }, cancel);
            if (gone.Count > 0)
            {
                // An original that can't be read just now, or that the list leaves out, isn't gone.
                static string NameOf(string file) => Path.GetFileName(file).Replace(".zst", "", StringComparison.OrdinalIgnoreCase);
                var names = TokenRecords.Files(account).Select(f => NameOf(f.File.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                gone.RemoveAll(c => names.Contains(NameOf(c.File)));
            }
            return list with { Chats = [.. list.Chats.Select(c => current.Contains(Hash(c.Id)) ? c with { HasCopy = true } : c), .. gone], Unreadable = list.Unreadable + lost, LostCopies = lost };
        }
    }

    /// Whether all but the record itself is as it was copied. A helper can go on writing after the chat it works for.
    private static bool IsCurrent(string folder, string record, string home)
    {
        try
        {
            foreach (var copy in new DirectoryInfo(folder).EnumerateFiles("*", System.IO.SearchOption.AllDirectories))
            {
                var name = Path.GetRelativePath(folder, copy.FullName);
                if (name == Path.GetFileName(IndexIn(folder))) continue;
                var original = new FileInfo(Path.Combine(home, name));
                // What is gone or was moved can't have gone on there. Some disks keep only every other second.
                if (!name.Equals(record, StringComparison.OrdinalIgnoreCase) && original.Exists && (original.Length != copy.Length || (original.LastWriteTimeUtc - copy.LastWriteTimeUtc).Duration() > TimeSpan.FromSeconds(2))) return false;
                // Codex names a new helper in a record that is here already. Claude Code only puts its files beside the record.
                if (copy.Extension.Equals(".jsonl", StringComparison.OrdinalIgnoreCase) && Beside(original.FullName).Any(f => !File.Exists(Path.Combine(folder, Path.GetRelativePath(home, f))))) return false;
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// The helpers and long results of a record of Claude Code, in a folder of its name.
    private static IEnumerable<string> Beside(string record) => Path.ChangeExtension(record, null) is var folder && Directory.Exists(folder) && !Files.IsLink(folder)
        ? Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }) : [];

    private const string Unfinished = ".tmp", Replaced = ".old";

    /// A copy that was being replaced when OmniGraft ended is put back.
    private static void Repair(string place)
    {
        foreach (var old in Directory.GetDirectories(place, "*" + Replaced))
        {
            try
            {
                if (Directory.Exists(old[..^Replaced.Length])) Files.DeleteTree(old);
                else Directory.Move(old, old[..^Replaced.Length]);
            }
            // The next look tries again.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// The Claude app's own agents are found through the account's other folder, and have no copies.
    private static ChatList ListIn(Account account, string folder, CancellationToken cancel)
    {
        var list = ChatFiles.List(account with { HomeDir = folder, DataDir = folder }, cancel);
        return list with { Chats = [.. list.Chats.Select(c => c with { Home = account with { HomeDir = folder } })] };
    }

    /// Keeps each, and how many it was. One that fails doesn't stop the others, and is told at the end.
    public int KeepAll(IEnumerable<Chat> chats, CancellationToken cancel)
    {
        var (kept, problem) = (0, (GraftException?)null);
        foreach (var chat in chats)
        {
            try { if (Keep(chat, cancel)) kept++; }
            catch (GraftException e) { problem ??= e; }
        }
        return problem is null ? kept : throw new GraftException(kept == 0 ? problem.Message : $"{problem.Message} {Phrase.Count(kept, $"1 other copy was made.", $"{MessageNumbers.Count(kept):count} other copies were made.")}");
    }

    /// Copies the records of a chat and of its helpers. Returns false for one that can't be kept, or that nothing is left of.
    public bool Keep(Chat chat, CancellationToken cancel)
    {
        if (!CanKeep(chat)) return false;
        var (home, folder) = (TokenRecords.Home(chat.Home), FolderOf(chat));
        lock (gate)
        {
            var made = folder + Unfinished;
            try
            {
                Wsl.Require(chat.File);
                if (!File.Exists(chat.File)) return false;
                // Before it is copied, so that one that grows meanwhile counts as changed.
                var size = new FileInfo(chat.File).Length;
                var files = Belonging(chat, cancel).Where(f => Files.IsInside(f, home)).Distinct(StringComparer.OrdinalIgnoreCase).Select(f => new FileInfo(f)).Where(f => f.Exists).ToList();
                // The PC needs some room more than an old conversation does.
                if (!Files.HasRoom(root, files.Sum(f => f.Length) + LeaveFree)) throw new GraftException(Phrase.Of("There is too little room on the disk to keep a copy."));
                var place = Path.GetDirectoryName(folder)!;
                if (!Directory.Exists(place))
                {
                    Directory.CreateDirectory(place);
                    // Text shrinks a lot, and every program still reads it. Not every disk can do this.
                    Files.Compress(place);
                }
                Repair(place);
                Files.DeleteTree(made);
                foreach (var file in files)
                {
                    cancel.ThrowIfCancellationRequested();
                    Copy(file, Path.Combine(made, Path.GetRelativePath(home, file.FullName)));
                }
                File.WriteAllText(IndexIn(made), JsonSerializer.Serialize(new Entry(chat.Id, chat.Title, size, Path.GetRelativePath(home, chat.File)), Json));
                // The earlier copy stays until the new one is complete, and nothing of it is left in the new one.
                if (Directory.Exists(folder)) Directory.Move(folder, folder + Replaced);
                try { Directory.Move(made, folder); }
                finally { Repair(place); }
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { throw new GraftException($"{Phrase.Of("The copy couldn't be made.")} {e.Message}"); }
            finally { try { Files.DeleteTree(made); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
        }
    }

    /// The record with its earlier parts, its helpers, and the results that were too long for it.
    private static IEnumerable<string> Belonging(Chat chat, CancellationToken cancel)
    {
        var parts = ChatReader.For(chat.Home).Parts(chat).Select(p => p.File).Append(chat.File).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (chat.Home.Provider == Provider.Claude) return parts.Concat(parts.SelectMany(Beside));
        // Only the steps of a chat of Codex say which helpers it has, and those can have some too.
        var (all, open, seen) = (new List<string>(parts), new Queue<Chat>([chat]), new HashSet<string>(StringComparer.OrdinalIgnoreCase) { chat.Id });
        while (open.TryDequeue(out var next))
        {
            var calls = ChatFiles.Read(next, new Progress<double>(), cancel).Steps.Select(s => s.Call).Where(c => c.Length > 0).ToHashSet();
            foreach (var helper in ChatFiles.Helpers(next, calls, cancel).Where(h => seen.Add(h.Id)))
            {
                all.AddRange(ChatReader.For(helper.Home).Parts(helper).Select(p => p.File).Append(helper.File));
                open.Enqueue(helper);
            }
        }
        return all;
    }

    /// Keeps every chat that the tool may delete soon and that has no copy as it is now. How many it was.
    public int KeepOld(IReadOnlyList<Account> accounts, DateTimeOffset now, CancellationToken cancel)
    {
        var homes = accounts.Where(a => a.Provider == Provider.Claude && !TokenPlaces.IsGone(a)).DistinctBy(a => Files.Full(TokenRecords.Home(a)), StringComparer.OrdinalIgnoreCase);
        // A copy of another one is lost with nothing in it.
        return KeepAll(homes.SelectMany(a => Merge(a, ChatFiles.List(a, cancel), cancel).Chats).Where(c => c.CopyOf is null && IsEnding(c, now, Soon)), cancel);
    }

    /// Whether the tool deletes it within this time, and nothing would be left of it.
    public static bool IsEnding(Chat chat, DateTimeOffset now, TimeSpan within) => chat is { HasCopy: false, EndsOn: { } end } && end - now < within && CanKeep(chat);

    /// Puts a copy into the Recycle Bin. An original stays.
    public void Forget(Chat chat)
    {
        lock (gate)
        {
            try { if (FolderOf(chat) is var folder && Directory.Exists(folder)) Recycle(folder); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { throw new GraftException($"{Phrase.Of("The copy couldn't be deleted.")} {e.Message}"); }
        }
    }

    private void Recycle(string folder)
    {
        if (recycle is not null) recycle(folder);
        else RecycleBin.Put(folder);
    }

    /// The copy of a chat goes with it when that is deleted, and comes back with it.
    internal void HandOver(Chat chat, string to)
    {
        lock (gate) if (FolderOf(chat) is var folder && Directory.Exists(folder) && !Directory.Exists(to)) Directory.Move(folder, to);
    }

    /// False when it stays where it is. What was put back has a new time, which the copy gets too where it was one of just that file. Else it would count as an old one.
    internal bool TakeBack(Chat chat, string from, IEnumerable<(string File, long Size, DateTime Was)> back)
    {
        if (!Directory.Exists(from)) return true;
        lock (gate)
        {
            // There is a newer one, but this can have an earlier part that the other hasn't.
            if (Directory.Exists(FolderOf(chat)))
            {
                try { Recycle(from); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { return false; }
                return true;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(FolderOf(chat))!);
            Directory.Move(from, FolderOf(chat));
            foreach (var (file, size, was) in back)
                try
                {
                    var copy = new FileInfo(Path.Combine(FolderOf(chat), Path.GetRelativePath(TokenRecords.Home(chat.Home), file)));
                    if (Files.IsInside(copy.FullName, FolderOf(chat)) && copy.Exists && copy.Length == size && (copy.LastWriteTimeUtc - was).Duration() <= TimeSpan.FromSeconds(2)) copy.LastWriteTimeUtc = File.GetLastWriteTimeUtc(file);
                }
                // The copy is made once more then.
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return true;
        }
    }

    /// With the account they belong to: for good, or by what puts them into the Recycle Bin.
    public void ForgetAll(Account account, Action<string>? recycle = null)
    {
        lock (gate)
        {
            try { if (recycle is null) Files.Retry(() => { Files.DeleteTree(FolderOf(account)); return true; }); else if (Directory.Exists(FolderOf(account))) recycle(FolderOf(account)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException($"{Phrase.Of($"The account is removed, but copies of its conversations are left in {FolderOf(account)}. Delete that folder yourself.")} {e.Message}"); }
        }
    }

    /// The copy has the time of the original.
    private static void Copy(FileInfo from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        var written = from.LastWriteTimeUtc;
        using (var source = new FileStream(from.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var target = new FileStream(to, FileMode.CreateNew)) { source.CopyTo(target); target.Flush(flushToDisk: true); }
        File.SetLastWriteTimeUtc(to, written);
    }

    /// Without it, only the title is missing, and the copy is made once more.
    private static Entry? Read(string folder)
    {
        try { return JsonSerializer.Deserialize<Entry>(Files.Retry(() => File.ReadAllText(IndexIn(folder)))) is { Id: not null, Title: not null, File: not null } its ? its : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
}
