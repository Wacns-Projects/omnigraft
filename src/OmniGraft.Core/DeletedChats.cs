using System.Security.Cryptography;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>A deleted conversation. Place is the folder that has its files. IsWhole is false when OmniGraft or the PC stopped in the middle, so that some files may be back or still there.
/// Older is a folder when the conversation is back and only earlier versions of some of its files are left here, and "" otherwise.</summary>
public sealed record Deletion(string Place, DateTimeOffset At, bool IsWhole, string Older = "");

/// <summary>Deletes conversations of Claude Code, Codex, Kimi Code and Grok Build in a way that can be taken back. Everything that belongs to one is copied to OmniGraft's folder and compared before
/// anything is removed, and what happens is written down first, so that a power cut in between loses nothing.</summary>
public sealed class DeletedChats(string root, KeptChats kept, Action<string>? recycle = null, Func<Account, bool>? isOpen = null, ICodexThreads? codex = null, Func<Provider, string, IReadOnlyList<string>, string?>? whyNotClosed = null)
{
    private readonly Func<Provider, string, IReadOnlyList<string>, string?> whyNotClosed = whyNotClosed ?? new OpenSessions().WhyNotClosed;
    private readonly ICodexThreads codex = codex ?? new CodexThreads();
    private const long LeaveFree = 1L << 30;
    private const string Unfinished = ".tmp", Index = "deletion.json", KeptCopy = "kept", Older = "older", Begun = "omnigraft-";
    /// In these of Claude Code's folders, a conversation has a folder with its ID.
    private static readonly string[] Beside = ["file-history", "session-env", "uploads", "tasks", "image-cache", "dev-mods", "todos"];

    private enum State { Removing, Deleted, Restoring, Older }
    /// <summary>A file that was there. Name is what it is called here. IsEntry is one of the Claude app's list.</summary>
    private sealed record Item(string From, string Name, long Size, string Hash, DateTime Written, bool IsReadOnly = false, bool IsEntry = false);
    private sealed record Journal(string Id, string Title, string Project, DateTimeOffset Last, string Account, string Home, DateTimeOffset At, State State, IReadOnlyList<Item> Files, IReadOnlyList<string> Folders, Provider App = Provider.Claude, string? Name = null);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
    private readonly Lock gate = new();
    private string All => Path.Combine(root, "deleted");

    /// Antigravity's are in databases it goes on writing to. In a folder that the person made themselves, nothing is changed.
    public static bool CanDelete(Chat chat) => chat is { OnlyRead: null, Helper: null, Version: "", IsKeptCopy: false, Deleted: null, Home: { IsPlace: false, LimitsOnly: false, IsExport: false, IsPersonsFolder: false } }
        && AppParts.CanDeleteChats(chat.Home.Provider) && ChatResume.IsIdOf(chat.Home.Provider, chat.Id) && !Wsl.IsPath(chat.File) && (!SessionFiles.Are(chat.Home.Provider) || SessionFiles.FolderOf(chat) is not null) && Folders(chat.Home.Provider).Any(f => Files.IsInside(chat.File, Path.Combine(TokenRecords.Home(chat.Home), f)));
    private static string[] Folders(Provider app) => app switch { Provider.Claude => ["projects"], Provider.ChatGpt => ["sessions", "archived_sessions"], _ => ["sessions"] };

    /// What the person should know before some are deleted.
    public IReadOnlyList<string> Notes(IReadOnlyList<Chat> chats, CancellationToken cancel)
    {
        var notes = new List<string>();
        var ids = chats.Select(c => c.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (chats.Any(c => c.Home.Provider == Provider.Claude && new ClaudeChats { Cancel = cancel }.GoesOnIn(c).Any(id => !ids.Contains(id))))
            notes.Add(chats.Count == 1 ? Phrase.Of("Another conversation goes on from this one, and would lose its beginning.") : Phrase.Of("Another conversation goes on from one of these, and would lose its beginning."));
        return notes;
    }

    /// Deletes each, and how many it was. One that fails doesn't stop the others, and is told at the end.
    public int DeleteAll(IReadOnlyList<Chat> chats, IReadOnlyList<Account> accounts, CancellationToken cancel) => Each(chats, chat => Delete(chat, accounts, cancel), OthersDeleted);
    public int RestoreAll(IReadOnlyList<Chat> chats, CancellationToken cancel) => Each(chats, chat => Restore(chat, cancel), count => Phrase.Count(count, $"1 other was restored.", $"{MessageNumbers.Count(count):count} others were restored."));

    public int CompleteAll(IReadOnlyList<Chat> chats, IReadOnlyList<Account> accounts) => Each(chats, chat => Complete(chat, accounts), OthersDeleted);
    private static string OthersDeleted(int count) => Phrase.Count(count, $"1 other was deleted.", $"{MessageNumbers.Count(count):count} others were deleted.");

    /// For Backend, whose kept copies are only ever deleted.
    public static int Each(IReadOnlyList<Chat> chats, Action<Chat> act, string done) => done == "deleted" ? Each(chats, act, OthersDeleted) : throw new ArgumentException(done, nameof(done));

    /// One that fails doesn't stop the others.
    /// <param name="others">Says how many it was all the same.</param>
    public static int Each(IReadOnlyList<Chat> chats, Action<Chat> act, Func<int, string> others)
    {
        var (count, problem) = (0, (GraftException?)null);
        foreach (var chat in chats)
            try { act(chat); count++; }
            catch (GraftException e) { problem ??= new GraftException(chats.Count == 1 || chat.Title.Length == 0 ? e.Message : $"“{chat.Title}”: {e.Message}"); }
        return problem is null ? count : throw new GraftException(count == 0 ? problem.Message : $"{problem.Message} {others(count)}");
    }

    public void Delete(Chat chat, IReadOnlyList<Account> accounts, CancellationToken cancel)
    {
        if (!CanDelete(chat)) throw new GraftException(Phrase.Of("OmniGraft can't delete this conversation."));
        lock (gate)
        {
            var place = Path.Combine(All, Guid.NewGuid().ToString("N")[..12]);
            var made = place + Unfinished;
            try
            {
                if (!File.Exists(chat.File)) throw new GraftException(Phrase.Of("This conversation isn't there any more."));
                var (isCodex, isSession) = (chat.Home.Provider == Provider.ChatGpt, SessionFiles.Are(chat.Home.Provider));
                if (isCodex) { if (IsRunning(chat.Home)) throw CodexIsOpen(chat); }
                else if (!isSession) RefuseIfOpen(chat, accounts);
                var claudes = isCodex || isSession ? [] : accounts.Where(a => a is { Provider: Provider.Claude, IsPlace: false, LimitsOnly: false, IsExport: false }).ToList();
                var (files, folders) = isCodex ? ([.. CodexChats.Belonging(chat, cancel)], []) : isSession ? SessionFiles.Belonging(chat) : Belonging(chat);
                if (isSession) RefuseUnlessClosed(chat.Home.Provider, Files.Full(TokenRecords.Home(chat.Home)), folders);
                if (isCodex)
                {
                    if (files.Any(f => HasLink(Path.GetDirectoryName(f)!, Files.Full(TokenRecords.Home(chat.Home))) || File.GetAttributes(f).HasFlag(FileAttributes.ReparsePoint))) throw Linked();
                    RefuseIfWritten(files);
                }
                // An account with a record of its own keeps it in its list. With such a one, others may mean that record.
                var others = claudes.Where(a => HasOther(chat, TokenRecords.Home(a))).ToList();
                var entries = claudes.Where(a => !others.Contains(a) && (others.Count == 0 || Files.Same(TokenRecords.Home(a), TokenRecords.Home(chat.Home)))).SelectMany(a => ClaudeChats.Entries(a).Where(e => e.Id.Equals(chat.Id, StringComparison.OrdinalIgnoreCase)).Select(e => (Account: a, e.File))).ToList();
                RefuseIfListed(entries.Select(e => e.Account));
                var all = files.Select(f => (File: f, IsEntry: false)).Concat(entries.Select(e => (e.File, true))).ToList();
                if (!Files.HasRoom(root, all.Sum(f => new FileInfo(f.File).Length) + LeaveFree)) throw new GraftException(Phrase.Of("There is too little room on the disk to keep what is deleted."));
                Directory.CreateDirectory(made);
                Files.Compress(made);
                var items = new List<Item>();
                foreach (var (file, isEntry) in all)
                {
                    cancel.ThrowIfCancellationRequested();
                    items.Add(Take(file, Path.Combine(made, $"{items.Count}"), isEntry));
                }
                var journal = new Journal(chat.Id, chat.Title, chat.Folder, chat.Last, chat.Home.Name, Files.Full(TokenRecords.Home(chat.Home)), DateTimeOffset.Now, State.Removing, items, folders, chat.Home.Provider, isCodex ? CodexChats.NameOf(chat) : null);
                Write(made, journal);
                cancel.ThrowIfCancellationRequested();
                if (isSession) RefuseIfChanged(journal);
                else if (!isCodex) { RefuseIfOpen(chat, accounts); RefuseIfListed(entries.Select(e => e.Account)); }
                else
                {
                    RefuseIfWritten(files);
                    if (!items.All(IsSame)) throw new GraftException(Phrase.Of("This conversation changed while it was being deleted, so nothing was removed. Try again when it isn't in use."));
                }
                Directory.Move(made, place);
                // Written once more, so that the disk has the new name of the folder before anything is removed from another disk.
                Write(place, journal);
                var gone = new List<Item>();
                try
                {
                    if (isCodex) codex.Delete(chat.Home, chat.Id);
                    // Codex may leave a record from before the conversation was taken back.
                    Remove(journal, place, gone, goesOn: isCodex, isSession ? () => RefuseIfChanged(journal) : null);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or GraftException)
                {
                    // All of it is where it was, so this copy is one too many.
                    if (!(isCodex ? items : gone).All(IsSame)) throw Interrupted(e);
                    Directory.Move(place, made);
                    throw;
                }
                try { Finish(journal, place, chat); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Interrupted(e); }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new GraftException(Files.IsInUse(e) ? Phrase.Of("Another program uses this conversation now, so it wasn't deleted.") : Phrase.Of($"The conversation couldn't be deleted. {e.Message}"));
            }
            finally { Drop(made); }
        }
    }

    private static GraftException Interrupted(Exception e) => new(Phrase.Of($"Deleting this conversation was interrupted. Show > Deleted has it, and you can restore it or finish deleting it there. {e.Message}"));

    /// Goes on with one that was interrupted.
    public void Complete(Chat chat, IReadOnlyList<Account> accounts)
    {
        lock (gate)
        {
            var (place, journal) = Of(chat);
            RefuseIfBack(journal);
            try
            {
                if (journal.State != State.Deleted)
                {
                    ClearUp(journal);
                    if (journal.Files.Any(f => !IsSame(f) && HasGrown(f))) throw new GraftException(Phrase.Of("This conversation was continued since. Restore it instead, which keeps what is new and brings back the rest."));
                    if (journal.App == Provider.Claude)
                    {
                        if (File.Exists(journal.Files[0].From)) RefuseIfOpen(chat, accounts);
                        RefuseIfListed(accounts.Where(a => a is { Provider: Provider.Claude, IsPlace: false, LimitsOnly: false, IsExport: false }
                            && journal.Files.Any(f => f.IsEntry && File.Exists(f.From) && Files.IsInside(f.From, a.DataDir ?? Usage.DefaultClaudeData()))));
                    }
                    if (SessionFiles.Are(journal.App) && journal.Files.Any(f => File.Exists(f.From))) RefuseUnlessClosed(journal.App, journal.Home, journal.Folders);
                    if (journal.App == Provider.ChatGpt && File.Exists(journal.Files[0].From))
                    {
                        if (IsRunning(chat.Home)) throw CodexIsOpen(chat);
                        codex.Delete(chat.Home, journal.Id);
                    }
                    Remove(journal, place, [], goesOn: true, SessionFiles.Are(journal.App) && journal.Files.Any(f => File.Exists(f.From)) ? () => RefuseUnlessClosed(journal.App, journal.Home, journal.Folders) : null);
                }
                Finish(journal, place, chat);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"The conversation couldn't be deleted. {e.Message}")); }
        }
    }

    private void Finish(Journal journal, string place, Chat chat)
    {
        Write(place, journal with { State = State.Deleted });
        // It would come back in the list in place of the original. It can also hold an earlier part that is gone.
        try { kept.HandOver(chat, Path.Combine(place, KeptCopy)); }
        // The conversation is deleted all the same, and the list says that this is only a copy.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public void Restore(Chat chat, CancellationToken cancel)
    {
        lock (gate)
        {
            var (place, journal) = Of(chat);
            RefuseIfBack(journal);
            try
            {
                if (!Directory.Exists(journal.Home)) throw new GraftException(Phrase.Of("The folder of this account is gone, so the conversation can't be put back."));
                if (SessionFiles.Are(journal.App))
                {
                    if (journal.Files.Any(f => File.Exists(f.From))) RefuseUnlessClosed(journal.App, journal.Home, journal.Folders);
                    if (SessionFiles.AreElsewhere(chat.Home, journal.Folders)) throw new GraftException(Phrase.Of("Another folder of this account has a conversation with this ID now, so it can't be put back."));
                }
                // The app may have been removed since, and the conversation is whole without its entry.
                var wanted = journal.Files.Where(f => !f.IsEntry || Directory.Exists(Path.GetDirectoryName(f.From)) && !File.Exists(f.From)).ToList();
                ClearUp(journal);
                // One that was continued since has all that was in it, and more.
                bool HasAll(Item f) => IsSame(f) || HasGrown(f);
                // Claude Code writes some files beside the record anew when it goes on, and those are newer then.
                var goesOn = journal.App != Provider.ChatGpt && HasAll(RecordOf(journal));
                bool MayDiffer(Item f) => goesOn && f != RecordOf(journal);
                bool IsThere(Item f) => HasAll(f) || MayDiffer(f) && File.Exists(f.From);
                var missing = wanted.Where(f => !IsThere(f)).ToList();
                if (journal.App == Provider.Claude && !File.Exists(journal.Files[0].From)) ChatResume.RefuseIfRunFrom(journal.Home, journal.Id);
                if (missing.Any(f => Path.Exists(f.From))) throw new GraftException(Phrase.Of("A conversation with this ID is there again and has other content, so OmniGraft doesn't write over it."));
                if (journal.Folders.Concat(missing.Select(f => Path.GetDirectoryName(f.From)!)).Distinct().Any(f => HasLink(f, journal.Home) && Files.IsInside(f, journal.Home))) throw new GraftException(Phrase.Of("A folder of this conversation is a link to another place now, so it can't be put back."));
                if (!Files.HasRoom(journal.Home, missing.Sum(f => f.Size) + LeaveFree)) throw new GraftException(Phrase.Of("There is too little room on the disk to put it back."));
                cancel.ThrowIfCancellationRequested();
                Write(place, journal with { State = State.Restoring });
                foreach (var folder in journal.Folders) Directory.CreateDirectory(folder);
                // The record comes last, because the tool finds the rest through it.
                foreach (var item in missing.AsEnumerable().Reverse()) Put(item, place, item.IsEntry || journal.App is Provider.ChatGpt or Provider.Kimi ? item.Written : DateTime.UtcNow);
                var isNamed = true;
                if (journal.App == Provider.ChatGpt)
                    try { codex.TakeBack(chat.Home, journal.Files.Select(f => CodexChats.IdOf(f.From)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList(), journal.Name); }
                    // Codex finds the files by itself when it starts, but not the name.
                    catch (GraftException) { isNamed = journal.Name is null; }
                TakeShared(journal, place);
                var isKept = kept.TakeBack(chat with { Deleted = null }, Path.Combine(place, KeptCopy), missing.Where(f => !f.IsEntry).Select(f => (f.From, f.Size, f.Written)));
                // Each was compared when it was put back.
                var changed = journal.Files.Where(f => !HasAll(f)).ToList();
                if (changed.Any(f => wanted.Contains(f) && !(MayDiffer(f) && File.Exists(f.From)))) throw new IOException(Phrase.Of("Some of its files changed meanwhile."));
                // What is there now is newer, and what was deleted is nowhere else.
                var older = changed.Where(f => File.Exists(f.From)).ToList();
                if (isKept && older.Count == 0) Drop(place);
                else
                {
                    foreach (var item in older) KeepOlder(item, journal, place);
                    // Without the notes it isn't listed any more, and with these it can only be deleted for good.
                    if (older.Count > 0) Write(place, journal with { State = State.Older, Files = older });
                    else File.Delete(Path.Combine(place, Index));
                    foreach (var item in journal.Files) File.Delete(Path.Combine(place, item.Name));
                    throw new GraftException(Phrase.Of("The conversation is back.") + (older.Count == 0 ? "" : " " + Phrase.Count(older.Count, $"One of its files was written anew since and stayed as now. What was deleted of it is in {Path.Combine(place, Older)}.",
                            $"{MessageNumbers.Count(older.Count):count} of its files were written anew since and stayed as now. What was deleted of them is in {Path.Combine(place, Older)}.") + " " + Phrase.Of("Show > Deleted has it too, until you delete it for good."))
                        + (isKept ? "" : " " + Phrase.Of($"An older copy that OmniGraft had kept can't go into the Recycle Bin and stays in {Path.Combine(place, KeptCopy)}."))
                        + (isNamed ? "" : " " + Phrase.Of($"Codex didn't take its name “{journal.Name}”.")));
                }
                if (!isNamed) throw new GraftException(Phrase.Of($"The conversation is back, but Codex didn't take its name “{journal.Name}”."));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"The conversation couldn't be put back completely. OmniGraft still has all of it. {e.Message}")); }
        }
    }

    private static void RefuseIfBack(Journal journal)
    {
        if (journal.State == State.Older) throw new GraftException(Phrase.Of("This conversation is back already. Only earlier versions of its files are here."));
    }

    /// Under its own name, as nothing else says then what it is.
    private static void KeepOlder(Item item, Journal journal, string place)
    {
        var (from, to) = (Path.Combine(place, item.Name), Path.Combine(place, Older, item.IsEntry ? $"{item.Name} {Path.GetFileName(item.From)}" : Path.GetRelativePath(journal.Home, item.From)));
        // Moved already when this was interrupted.
        if (!File.Exists(from) && File.Exists(to)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Move(from, to, overwrite: true);
    }

    /// Two records with one ID share some folders, and those went with the one that was deleted last.
    private void TakeShared(Journal journal, string place)
    {
        if (journal.App != Provider.Claude) return;
        var shared = Beside.Select(name => Path.Combine(journal.Home, name, journal.Id)).ToList();
        foreach (var (from, other) in Journals().Where(j => !Files.Same(j.Place, place) && j.Journal.State == State.Deleted && j.Journal.App == journal.App && j.Journal.Id.Equals(journal.Id, StringComparison.OrdinalIgnoreCase) && Files.Same(j.Journal.Home, journal.Home)).ToList())
            foreach (var item in other.Files.Where(f => f.Name.Length > 0 && f.Name.All(char.IsAsciiDigit) && !Path.Exists(f.From) && shared.Any(s => Files.IsInside(f.From, s) && !HasLink(Path.GetDirectoryName(f.From)!, journal.Home))))
                Put(item, from, DateTime.UtcNow);
    }

    /// Puts what is left of them into the Recycle Bin.
    public int Forget(IReadOnlyList<Chat> chats)
    {
        lock (gate)
            return Each(chats, chat =>
            {
                var (place, journal) = Of(chat);
                if (journal.State is not (State.Deleted or State.Older)) throw new GraftException(Phrase.Of("This deletion was interrupted. Restore the conversation or finish deleting it first."));
                ClearUp(journal);
                Recycle(place);
            }, count => Phrase.Count(count, $"1 other was moved to the Recycle Bin.", $"{MessageNumbers.Count(count):count} others were moved to the Recycle Bin."));
    }

    /// With the account they belong to.
    /// With the copies that were kept of others. The account is gone by then, so that one of these must not stop the other.
    /// <param name="toBin">Whether the kept copies go into the Recycle Bin as well, as the files of the account did.</param>
    public void ForgetAll(Account account, bool toBin = false)
    {
        var (left, problem) = (false, "");
        try { kept.ForgetAll(account, toBin ? recycle ?? RecycleBin.Put : null); }
        catch (GraftException e) { problem = e.Message + " "; }
        lock (gate)
            foreach (var (place, _) in Journals().Where(j => Files.Same(j.Journal.Home, TokenRecords.Home(account))).ToList())
                try { Recycle(place); }
                catch (GraftException) { left = true; }
        if (!left && problem.Length > 0) throw new GraftException(problem.TrimEnd());
        if (left) throw new GraftException(problem + Phrase.Of($"The account is removed, but the Recycle Bin can't take all conversations you deleted before. They are left in {All}. Delete them there yourself."));
    }

    private void Recycle(string place)
    {
        try { (recycle ?? RecycleBin.Put)(place); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(e.Message); }
    }

    /// The newest first. One whose account is gone from OmniGraft is still here.
    public IReadOnlyList<Chat> List(IReadOnlyList<Account> accounts)
    {
        var homes = accounts.Where(a => a is { Provider: not Provider.Antigravity, IsPlace: false, LimitsOnly: false, IsExport: false }).ToList();
        Tidy();
        return Journals().Select(j => new Chat(homes.FirstOrDefault(a => a.Provider == j.Journal.App && Files.Same(TokenRecords.Home(a), j.Journal.Home)) ?? new Account { Provider = j.Journal.App, Name = j.Journal.Account, DataDir = j.Journal.Home, HomeDir = j.Journal.Home },
            j.Journal.Id, RecordOf(j.Journal).From, j.Journal.Title, j.Journal.Project, j.Journal.Last)
        { Size = j.Journal.State == State.Older ? j.Journal.Files.Sum(f => f.Size) : RecordOf(j.Journal).Size, Deleted = new(j.Place, j.Journal.At, j.Journal.State is State.Deleted or State.Older, j.Journal.State == State.Older ? Path.Combine(j.Place, Older) : "") }).OrderByDescending(c => c.Deleted!.At).ToList();
    }

    /// With the others, the record is what the app finds a conversation by.
    private static Item RecordOf(Journal journal) => SessionFiles.Are(journal.App) ? journal.Files.FirstOrDefault(f => SessionFiles.IsRecord(journal.App, f.From)) ?? journal.Files[0] : journal.Files[0];

    private IEnumerable<(string Place, Journal Journal)> Journals()
    {
        if (!Directory.Exists(All)) yield break;
        foreach (var place in Directory.EnumerateDirectories(All))
            // One that has no whole name is still the only copy when something was removed already, as after a power cut.
            if (Read(place) is { } journal && (!place.EndsWith(Unfinished) || IsNeeded(journal))) yield return (place, journal);
    }

    private static bool IsNeeded(Journal journal) => journal.Files.Any(f => !File.Exists(f.From));

    /// What was left behind when OmniGraft or the PC stopped in the middle.
    private void Tidy()
    {
        // Another one is at work here.
        if (!gate.TryEnter()) return;
        try
        {
            foreach (var made in Files.Abandoned(All, Unfinished)) if (Read(made) is not { } journal || !IsNeeded(journal)) Drop(made);
            if (Directory.Exists(All))
                foreach (var packed in Directory.EnumerateFiles(All, "*.zip").Where(f => Directory.Exists(f[..^4]))) File.Delete(packed);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        finally { gate.Exit(); }
    }

    private static Journal? Read(string place)
    {
        try { return JsonSerializer.Deserialize<Journal>(Files.Retry(() => File.ReadAllText(Path.Combine(place, Index))), Json) is { Id: not null, Title: not null, Project: not null, Account: not null, Home: not null, Folders: not null, Home.Length: > 0, Files.Count: > 0 } its
            && Path.IsPathFullyQualified(its.Home) && its.Folders.All(f => f is not null) && its.Files.All(f => f is { From: not null, Name: not null, Hash: not null }) ? its : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private static void Write(string place, Journal journal) => Files.WriteAtomic(Path.Combine(place, Index), JsonSerializer.Serialize(journal, Json));

    private (string Place, Journal Journal) Of(Chat chat)
    {
        if (chat.Deleted?.Place is not { } place || !Files.IsInside(place, All) || Read(place) is not { } journal) throw new GraftException(Phrase.Of("This deleted conversation isn't there any more."));
        // It is only text in a file, and says where to write and what to delete.
        foreach (var item in journal.Files)
            if (item.Name.Length == 0 || !item.Name.All(char.IsAsciiDigit) || !(Files.IsInside(item.From, journal.Home) || item.IsEntry && IsInTheList(item.From)))
                throw new GraftException(Phrase.Of("OmniGraft's notes about this deletion are damaged."));
        if (journal.Folders.Any(f => !Files.IsInside(f, journal.Home))) throw new GraftException(Phrase.Of("OmniGraft's notes about this deletion are damaged."));
        return (place, journal);
    }

    private static bool IsInTheList(string file) => Path.GetFileName(file) is var name && name.StartsWith("local_", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
        && Path.GetFullPath(file).Split(Path.DirectorySeparatorChar).Any(ClaudeChats.Lists.Contains);

    /// The record first. Only names with exactly this ID, never what several conversations share, such as the project's memory.
    internal static (List<string> Files, List<string> Folders) Belonging(Chat chat, bool forCopy = false)
    {
        var home = Files.Full(TokenRecords.Home(chat.Home));
        var project = Path.GetDirectoryName(Files.Full(chat.File))!;
        var (files, folders) = (new List<string> { Files.Full(chat.File) }, new List<string>());
        if (HasLink(project, home)) throw Linked();
        files.AddRange(Directory.EnumerateFiles(project, chat.Id + ".*").Where(f => Path.GetFileName(f).StartsWith(chat.Id + ".", StringComparison.OrdinalIgnoreCase) && !Files.Same(f, chat.File)));
        Add(Path.Combine(project, chat.Id));
        // One that was copied to another project by hand uses the same ones.
        if (forCopy || !HasOther(chat, home)) foreach (var name in Beside) Add(Path.Combine(home, name, chat.Id));
        foreach (var file in files) if (File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint)) throw Linked();
        return (files, folders);

        void Add(string folder)
        {
            if (!Directory.Exists(folder)) return;
            if (HasLink(folder, home)) throw Linked();
            folders.Add(folder);
            files.AddRange(Directory.EnumerateFiles(folder));
            foreach (var inside in Directory.EnumerateDirectories(folder)) Add(inside);
        }
    }

    /// All that a copy of a conversation of Claude needs, its record first. When Claude Code shortened it, it can begin in the record of another ID.
    internal static IReadOnlyList<string> Together(Chat chat)
    {
        var parts = ChatReader.For(chat.Home).Parts(chat);
        return Belonging(chat, forCopy: true).Files.Concat(parts.Select(p => Files.Full(p.File)).Where(f => !Files.Same(f, chat.File))
            .SelectMany(f => Belonging(chat with { Id = Path.GetFileNameWithoutExtension(f), File = f }, forCopy: true).Files)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    internal static GraftException Linked() => new(Phrase.Of("A folder of this conversation is a link to another place, so OmniGraft leaves it alone."));

    /// Whether the folder, or one between it and the home, leads elsewhere.
    internal static bool HasLink(string folder, string home)
    {
        for (var at = folder; at is not null && Files.IsInside(at, home) && !Files.Same(at, home); at = Path.GetDirectoryName(at))
            if (Directory.Exists(at) && Files.IsLink(at)) return true;
        return false;
    }

    /// Whether this home has another record with the ID.
    private static bool HasOther(Chat chat, string home) => HasOther(chat.Id, chat.File, home);
    internal static bool HasOther(string id, string file, string home) => Path.Combine(home, "projects") is var projects && Directory.Exists(projects)
        && Directory.EnumerateDirectories(projects).Select(p => Path.Combine(p, id + ".jsonl")).Any(f => File.Exists(f) && !Files.Same(f, file) && !Files.Same(Files.Real(f), Files.Real(file)));

    private void RefuseIfListed(IEnumerable<Account> owners)
    {
        foreach (var owner in owners.Distinct())
            if (IsRunning(owner)) throw new GraftException(Phrase.Of($"The Claude app of “{(owner.IsDefault ? Phrase.Of("Default", "an account") : owner.Name)}” lists this conversation and is open. Close it first."));
    }

    private bool IsRunning(Account account)
    {
        try { return isOpen?.Invoke(account) ?? Running.Find(account) is not null; }
        // Windows doesn't always say, and here only a clear no will do.
        catch (GraftException) { return true; }
    }

    private void RefuseUnlessClosed(Provider app, string home, IReadOnlyList<string> folders) => RefuseUnlessClosed(whyNotClosed, app, home, folders);

    /// Another program that has it open would write to files that are gone, or miss what was put back.
    internal static void RefuseUnlessClosed(Func<Provider, string, IReadOnlyList<string>, string?> whyNotClosed, Provider app, string home, IReadOnlyList<string> folders)
    {
        if ((SessionFiles.IdsOf(home, folders) is { Count: > 0 } ids ? whyNotClosed(app, home, ids) : Phrase.Of($"Close {Providers.Label(app)} everywhere first.")) is { } why)
            throw new GraftException($"{Phrase.Of($"OmniGraft can't be sure that this conversation is closed in {Providers.Label(app)}, so nothing was done.")} {why}");
    }

    private void RefuseIfChanged(Journal journal)
    {
        RefuseUnlessClosed(journal.App, journal.Home, journal.Folders);
        if (!journal.Folders.SelectMany(f => Directory.EnumerateFileSystemEntries(f)).ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(journal.Files.Select(f => f.From).Concat(journal.Folders.Except(SessionFiles.SessionsOf(journal.Home, journal.Folders)))))
            throw new GraftException(Phrase.Of("This conversation changed while it was being deleted, so nothing was removed. Try again when it isn't in use."));
    }

    private static GraftException CodexIsOpen(Chat chat) => new(Phrase.Of($"ChatGPT is open for “{(chat.Home.IsDefault ? Phrase.Of("Default", "an account") : chat.Home.Name)}”. Close it first."));

    internal static void RefuseIfInUse(Chat chat, IEnumerable<string> files, IReadOnlyList<Account>? accounts = null) { if (chat.Home.Provider == Provider.ChatGpt) RefuseIfWritten(files); else RefuseIfOpen(chat, accounts); }

    /// Codex holds the record of an open conversation for writing.
    private static void RefuseIfWritten(IEnumerable<string> files)
    {
        foreach (var file in files)
            try { using var alone = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete); }
            catch (IOException e) when (Files.IsInUse(e)) { throw new GraftException(Phrase.Of("This conversation is open in Codex. Close it there first.")); }
    }

    private static void RefuseIfOpen(Chat chat, IEnumerable<Account>? accounts = null)
    {
        if (ChatResume.IsOpenInClaude(chat, accounts) is not { } open) throw new GraftException(Phrase.Of($"OmniGraft can't tell whether this conversation is open in Claude Code as “{ChatResume.WhereUnclear(chat, accounts)}”, so nothing was done. Try again some minutes after it was last used."));
        if (open) throw new GraftException(Phrase.Of("This conversation is open in Claude Code. Close it there first."));
    }

    private static Item Take(string from, string to, bool isEntry)
    {
        var info = new FileInfo(from);
        var (written, isReadOnly) = (info.LastWriteTimeUtc, info.IsReadOnly);
        var (size, hash) = Copy(from, to);
        // Read once more, because this may soon be the only one.
        if (HashOf(to) != hash) throw new IOException(Phrase.Of("The copy differs from the file."));
        return new(from, Path.GetFileName(to), size, hash, written, isReadOnly, isEntry);
    }

    private static (long Size, string Hash) Copy(string from, string to)
    {
        using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var target = new FileStream(to, FileMode.CreateNew);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var (part, size) = (new byte[1 << 17], 0L);
        for (int read; (read = source.Read(part)) > 0; size += read)
        {
            hash.AppendData(part, 0, read);
            target.Write(part, 0, read);
        }
        target.Flush(flushToDisk: true);
        return (size, Convert.ToHexString(hash.GetHashAndReset()));
    }

    internal static string HashOf(string file) { using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); return Convert.ToHexString(SHA256.HashData(stream)); }

    private static bool IsSame(Item item)
    {
        try { return new FileInfo(item.From) is { Exists: true } file && file.Length == item.Size && HashOf(item.From) == item.Hash; }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return false; }
    }

    /// Whether the file goes on after all that was deleted.
    private static bool HasGrown(Item item)
    {
        try
        {
            using var stream = new FileStream(item.From, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            // An app writes its entry anew, and an empty file is the beginning of any.
            if (item.IsEntry || item.Size == 0 || stream.Length <= item.Size) return false;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var part = new byte[1 << 17];
            for (var left = item.Size; left > 0;)
            {
                var read = stream.Read(part, 0, (int)Math.Min(left, part.Length));
                if (read == 0) return false;
                hash.AppendData(part, 0, read);
                left -= read;
            }
            return Convert.ToHexString(hash.GetHashAndReset()) == item.Hash;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return false; }
    }

    /// Files that were only begun when the PC stopped.
    private static void ClearUp(Journal journal)
    {
        foreach (var folder in journal.Files.Select(f => Path.GetDirectoryName(f.From)!).Distinct(StringComparer.OrdinalIgnoreCase).Where(f => Directory.Exists(f) && !HasLink(f, journal.Home)))
            foreach (var file in Directory.EnumerateFiles(folder, Begun + "????????" + Unfinished))
                try { File.SetAttributes(file, FileAttributes.Normal); File.Delete(file); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// Everything is held open so that nobody can write to it, compared, and only then removed. What can't be removed brings the rest back.
    private static void Remove(Journal journal, string place, List<Item> gone, bool goesOn, Action? check = null)
    {
        var held = new List<(Item Item, FileStream Stream)>();
        try
        {
            foreach (var item in journal.Files)
            {
                if (goesOn && !File.Exists(item.From)) continue;
                var stream = Files.Retry(() => new FileStream(item.From, FileMode.Open, FileAccess.Read, FileShare.Delete));
                held.Add((item, stream));
                if (stream.Length != item.Size || Convert.ToHexString(SHA256.HashData(stream)) != item.Hash) throw new GraftException(Phrase.Of("This conversation changed while it was being deleted, so nothing was removed. Try again when it isn't in use."));
            }
            // Before the first one goes, all of them have to be here.
            foreach (var item in journal.Files) if (HashOf(Path.Combine(place, item.Name)) != item.Hash) throw new GraftException(Phrase.Of("OmniGraft's copy of this conversation is damaged, so nothing was removed."));
            check?.Invoke();
            // The record goes last. Without the rest it could still be read, and the rest would be lost without it.
            foreach (var (item, stream) in held.AsEnumerable().Reverse())
            {
                if (item.IsReadOnly) File.SetAttributes(item.From, FileAttributes.Normal);
                File.Delete(item.From);
                stream.Dispose();
                gone.Add(item);
            }
        }
        catch when (gone.Count > 0)
        {
            foreach (var (_, stream) in held) stream.Dispose();
            foreach (var item in gone) if (!File.Exists(item.From)) Put(item, place, item.Written);
            throw;
        }
        finally { foreach (var (_, stream) in held) stream.Dispose(); }
        // The inner ones first. One with something new in it stays.
        foreach (var folder in journal.Folders.OrderByDescending(f => f.Length))
            try { Directory.Delete(folder); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// The hash of what was copied, or null when the same file is there already. Another one there is never written over. Check comes before it gets its name, with that hash.
    internal static string? CopyWhole(string from, string to, DateTime written, Action<string>? check)
    {
        if (Path.Exists(to)) return File.Exists(to) && new FileInfo(to).Length == new FileInfo(from).Length && HashOf(to) == HashOf(from) ? null : throw new GraftException(Phrase.Of("That account has other files of a conversation with this ID, so nothing was copied."));
        var made = Path.Combine(Path.GetDirectoryName(to)!, Begun + Guid.NewGuid().ToString("N")[..8] + Unfinished);
        try
        {
            var hash = Copy(from, made).Hash;
            if (HashOf(made) != hash) throw new IOException(Phrase.Of("The copy differs from the file."));
            File.SetLastWriteTimeUtc(made, written);
            check?.Invoke(hash);
            File.Move(made, to);
            return hash;
        }
        finally { if (File.Exists(made)) File.Delete(made); }
    }

    /// Never over another file. It has its name only when it is whole.
    private static void Put(Item item, string place, DateTime written)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(item.From)!);
        // Short, because the file's own name can be as long as Windows allows.
        var made = Path.Combine(Path.GetDirectoryName(item.From)!, Begun + Guid.NewGuid().ToString("N")[..8] + Unfinished);
        try
        {
            if (Copy(Path.Combine(place, item.Name), made).Hash != item.Hash) throw new IOException(Phrase.Of("OmniGraft's copy of a file is damaged."));
            File.SetLastWriteTimeUtc(made, written);
            if (item.IsReadOnly) File.SetAttributes(made, FileAttributes.ReadOnly);
            File.Move(made, item.From);
        }
        finally { if (File.Exists(made)) { File.SetAttributes(made, FileAttributes.Normal); File.Delete(made); } }
    }

    /// Without its notes, nothing takes what may be left of it for a deleted conversation.
    private static void Drop(string place)
    {
        try
        {
            if (Directory.Exists(place) && !place.EndsWith(Unfinished)) { Directory.Move(place, place + Unfinished); place += Unfinished; }
            File.Delete(Path.Combine(place, Index));
            Files.DeleteTree(place);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
