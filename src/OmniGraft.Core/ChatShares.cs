using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OmniGraft.Core;

/// <summary>What one look over the shared conversations did. Waiting are those that couldn't be brought in step now, with why the first one couldn't.</summary>
public sealed record ShareResult(int Copied, int GoneOn, int Split, int Waiting, string? Why)
{
    public static readonly ShareResult None = new(0, 0, 0, 0, null);
    public bool IsNothing => this is { Copied: 0, GoneOn: 0, Split: 0, Waiting: 0 };
    public static ShareResult operator +(ShareResult a, ShareResult b) => new(a.Copied + b.Copied, a.GoneOn + b.GoneOn, a.Split + b.Split, a.Waiting + b.Waiting, a.Why ?? b.Why);

    public override string ToString()
    {
        if (IsNothing) return Phrase.Of("All of them are in step.");
        var parts = new List<string>();
        if (Copied > 0) parts.Add(Phrase.Count(Copied, $"1 conversation was copied.", $"{MessageNumbers.Count(Copied):count} conversations were copied."));
        if (GoneOn > 0) parts.Add(Phrase.Count(GoneOn, $"1 got what was added to it.", $"{MessageNumbers.Count(GoneOn):count} got what was added to them."));
        if (Split > 0) parts.Add(Phrase.Count(Split, $"1 went on in two accounts and is two conversations now.", $"{MessageNumbers.Count(Split):count} went on in two accounts and are two conversations each now."));
        if (Waiting > 0) parts.Add(Phrase.Count(Waiting, $"1 has to wait.", $"{MessageNumbers.Count(Waiting):count} have to wait.") + (Why is null ? "" : " " + Why));
        return string.Join(" ", parts);
    }
}

/// <summary>Accounts of one app that show the same conversations of this PC. Each keeps files of its own, and OmniGraft brings them in step while nobody uses them. So no account
/// depends on another one's folder, and one can go back to its own. To a record something is only ever added. A deletion isn't passed on.</summary>
public sealed class ChatShares
{
    public const string FileName = "shared-chats.json";

    /// What a conversation was like when it was last in step. Brought is one that came through sharing.
    private sealed record Mark(long Size, long At, bool Brought);
    /// Home is "" for the app's own account. Look tells whether anything changed since.
    private sealed record Member(string Home, Dictionary<string, Mark> Chats, Dictionary<string, Mark> Listed) { public string? Look { get; set; } }
    private sealed record Share(Provider App, List<Member> Members);

    private static readonly Lock gate = new();
    /// How long an opening or a removal waits for a look that is under way.
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(2);
    private readonly string file;
    private readonly ICodexThreads codex;
    private readonly ChatCopies copies;
    private readonly DeletedChats deleted;
    private readonly Func<Account, bool> isOpen;

    public ChatShares(string root) : this(root, null, null, null) { }
    internal ChatShares(string root, ICodexThreads? codex, Func<Account, bool>? isOpen, Func<Provider, string, IReadOnlyList<string>, string?>? whyNotClosed)
    {
        file = Path.Combine(root, FileName);
        this.codex = codex ?? new CodexThreads();
        copies = new(this.codex, whyNotClosed);
        deleted = new(root, new KeptChats(root), isOpen: isOpen, codex: this.codex, whyNotClosed: whyNotClosed);
        // Windows doesn't always say. Then nothing of the app is written.
        this.isOpen = isOpen ?? (a => { try { return Running.Find(a) is not null; } catch (GraftException) { return true; } });
    }

    public static bool CanShare(Account account) => AppParts.CanCopyChats(account.Provider) && account is { IsPlace: false, LimitsOnly: false, IsExport: false, IsPersonsFolder: false };

    private static string KeyOf(Account account) => account.IsDefault ? "" : Files.Full(TokenRecords.Home(account));
    private static bool Is(Member member, Account account) => KeyOf(account).Equals(member.Home, StringComparison.OrdinalIgnoreCase);

    /// The accounts that show the same conversations as this one, without itself.
    public IReadOnlyList<Account> With(Account account, IReadOnlyList<Account> accounts)
    {
        if (!CanShare(account) || !File.Exists(file)) return [];
        try { return Load().FirstOrDefault(s => s.App == account.Provider && s.Members.Any(m => Is(m, account))) is { } its ? [.. Those(its, accounts).Where(a => a != account)] : []; }
        catch (GraftException) { return []; }
    }

    /// The app's own account first, as the records in its folder keep their IDs and only get longer.
    private static List<Account> Those(Share share, IReadOnlyList<Account> accounts) => [.. accounts.Where(a => a.Provider == share.App && CanShare(a) && share.Members.Any(m => Is(m, a))).OrderBy(a => !a.IsDefault)];

    /// From now on these show the same. One that shared with others before brings those along.
    public ShareResult Begin(IReadOnlyList<Account> together, IReadOnlyList<Account> accounts, CancellationToken cancel)
    {
        if (together.Count < 2 || together.Any(a => !CanShare(a)) || together.Select(a => a.Provider).Distinct().Count() > 1) throw new GraftException(Phrase.Of("These accounts can’t share conversations."));
        if (together.Any(a => !Directory.Exists(TokenRecords.Home(a)))) throw new GraftException(Phrase.Of("That account has no folder yet. Open its app once first."));
        if (together.GroupBy(a => Files.Real(TokenRecords.Home(a)), StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) throw new GraftException(Phrase.Of("Two of these accounts use the same folder, so they show the same conversations already."));
        lock (gate)
        {
            var all = Load();
            var had = all.Where(s => s.App == together[0].Provider && s.Members.Any(m => together.Any(a => Is(m, a)))).ToList();
            var members = had.SelectMany(s => s.Members).ToList();
            members.AddRange(together.Where(a => !members.Any(m => Is(m, a))).Select(a => new Member(KeyOf(a), [], [])));
            foreach (var member in members) member.Look = null;
            all.RemoveAll(had.Contains);
            all.Add(new(together[0].Provider, members));
            Save(all);
        }
        return Bring(together[0], accounts, cancel);
    }

    /// Whether this one shares, and something changed since the last time. Only looks at names, sizes and times.
    public bool IsDue(Account account, IReadOnlyList<Account> accounts) => With(account, accounts) is { Count: > 0 } others && Load().First(s => s.App == account.Provider && s.Members.Any(m => Is(m, account))) is var its
        && others.Append(account).Any(a => its.Members.First(m => Is(m, a)).Look != LookOf(a));

    private static string LookOf(Account account)
    {
        var all = new StringBuilder();
        foreach (var (key, info) in TokenRecords.Files(account).OrderBy(f => f.Key, StringComparer.Ordinal)) all.Append(key).Append('|').Append(info.Length).Append('|').Append(info.LastWriteTimeUtc.Ticks).Append('\n');
        foreach (var info in EntriesOf(account).OrderBy(f => f.FullName, StringComparer.Ordinal)) all.Append(info.FullName).Append('|').Append(info.Length).Append('|').Append(info.LastWriteTimeUtc.Ticks).Append('\n');
        return TokenRecords.Hash(all.ToString()).ToString("x16");
    }

    /// Before an account opens. A long one goes on the next time, and nothing of it keeps the account closed.
    internal static void BeforeOpening(AccountStore store, Account account)
    {
        if (!CanShare(account) || !File.Exists(Path.Combine(store.Root, FileName))) return;
        try
        {
            using var longest = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var (shares, accounts) = (new ChatShares(store.Root), store.All());
            if (!shares.IsDue(account, accounts) || !gate.TryEnter(Longest)) return;
            // Another look may be at it for minutes, and the account shouldn't wait for that.
            try { shares.BringNow(account, accounts, longest.Token); }
            finally { gate.Exit(); }
        }
        catch (Exception e) when (e is GraftException or OperationCanceledException or IOException or UnauthorizedAccessException) { }
    }

    /// Brings all that share with this one in step.
    public ShareResult Bring(Account account, IReadOnlyList<Account> accounts, CancellationToken cancel)
    {
        lock (gate) return BringNow(account, accounts, cancel);
    }

    private ShareResult BringNow(Account account, IReadOnlyList<Account> accounts, CancellationToken cancel)
    {
        {
            var all = Load();
            if (all.FirstOrDefault(s => s.App == account.Provider && s.Members.Any(m => Is(m, account))) is not { } share) return ShareResult.None;
            var its = Those(share, accounts).Where(a => Directory.Exists(TokenRecords.Home(a))).Select(a => (Account: a, Member: share.Members.First(m => Is(m, a)))).ToList();
            if (its.Count < 2) return ShareResult.None;
            var result = ShareResult.None;
            try
            {
                result += Records(its, accounts, cancel);
                // The new conversation of a split is only in two accounts so far, and the others get it too.
                if (result.Split > 0) result += Records(its, accounts, cancel);
                if (share.App == Provider.Claude) result += Lists(its, cancel);
                if (share.App == Provider.ChatGpt) ProjectOrder.Share([.. its.Select(m => m.Account)], isOpen);
                // One that waits is looked at again the next time.
                foreach (var (one, member) in its) member.Look = result.Waiting == 0 ? LookOf(one) : null;
            }
            // What was done is known, also when it was stopped.
            finally { Save(all); }
            return result;
        }
    }

    private ShareResult Records(List<(Account Account, Member Member)> its, IReadOnlyList<Account> accounts, CancellationToken cancel)
    {
        var chats = its.Select(m => ChatFiles.List(m.Account, cancel).Chats.Where(ChatCopies.CanCopy).GroupBy(c => c.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase)).ToList();
        var result = ShareResult.None;
        var isKimi = its[0].Account.Provider == Provider.Kimi;
        // The IDs that others have of it: a copy of Kimi has one of its own, which is always the same.
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in chats.SelectMany(c => c.Values).OrderByDescending(c => c.Last).Select(c => c.Id).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
        {
            cancel.ThrowIfCancellationRequested();
            if (!done.Add(id)) continue;
            if (isKimi) { result += Kimi(id, its, chats, done, cancel); continue; }
            Try(() =>
            {
                var holders = Enumerable.Range(0, its.Count).Where(i => chats[i].ContainsKey(id)).ToList();
                // Those in which it went on, so that it isn't only a copy there any more.
                var on = new HashSet<int>();
                bool Changed(int i) => its[i].Member.Chats.TryGetValue(id, out var mark) && (mark.Size != chats[i][id].Size || mark.At != WrittenAt(chats[i][id]));
                var changed = holders.Where(Changed).ToHashSet();
                var isAsItWas = holders.All(i => its[i].Member.Chats.TryGetValue(id, out var mark) && mark.Size == chats[i][id].Size && mark.At == WrittenAt(chats[i][id]));
                if (!isAsItWas && holders.Count > 1)
                {
                    var first = chats[holders[0]][id];
                    var grown = 0;
                    foreach (var i in holders.Skip(1))
                    {
                        var other = chats[i][id];
                        var (here, there) = (Lines(first.File, cancel), Lines(other.File, cancel));
                        var (toFirst, toOther) = (Missing(there, here), Missing(here, there));
                        if (toFirst.Any(l => l.IsMessage) && changed.Contains(i)) on.Add(i);
                        if (toOther.Any(l => l.IsMessage) && changed.Contains(holders[0])) on.Add(holders[0]);
                        if (toFirst.Any(l => l.IsMessage) && toOther.Any(l => l.IsMessage)) { SplitOff(first, other, its[i].Account, accounts, cancel); result += new ShareResult(0, 0, 1, 0, null); }
                        else if (toFirst.Any(l => l.IsMessage)) { GoOn(other, first, toFirst, accounts, cancel); grown = 1; }
                        else if (toOther.Any(l => l.IsMessage)) { GoOn(first, other, toOther, accounts, cancel); grown = 1; }
                    }
                    // What the first one got from a later account is for those before that one too.
                    foreach (var i in holders.Skip(1))
                        if (Missing(Lines(first.File, cancel), Lines(chats[i][id].File, cancel)) is var rest && rest.Any(l => l.IsMessage)) { GoOn(first, chats[i][id], rest, accounts, cancel); grown = 1; }
                    result += new ShareResult(0, grown, 0, 0, null);
                }
                foreach (var i in Enumerable.Range(0, its.Count).Except(holders))
                {
                    // It was there, so somebody deleted it.
                    if (its[i].Member.Chats.ContainsKey(id)) continue;
                    copies.Copy(chats[holders[0]][id], its[i].Account, cancel, accounts);
                    result += new ShareResult(1, 0, 0, 0, null);
                    var from = chats[holders[0]][id];
                    var to = Beside(from, from.File, its[i].Account);
                    Noted(its[i].Member.Chats, id, to, isBrought: true);
                }
                foreach (var i in holders)
                {
                    Noted(its[i].Member.Chats, id, chats[i][id].File, isBrought: false);
                    if (on.Contains(i)) its[i].Member.Chats[id] = its[i].Member.Chats[id] with { Brought = false };
                }
            });
        }
        return result;

        void Try(Action act)
        {
            try { act(); }
            catch (GraftException e) { result += new ShareResult(0, 0, 0, 1, e.Message); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { result += new ShareResult(0, 0, 0, 1, Files.IsInUse(e) ? Phrase.Of("Another program uses it now.") : e.Message); }
        }
    }

    private static long WrittenAt(Chat chat) => File.GetLastWriteTimeUtc(chat.File).Ticks;

    private static void Noted(Dictionary<string, Mark> marks, string id, string file, bool isBrought)
    {
        var info = new FileInfo(file);
        if (info.Exists) marks[id] = new(info.Length, info.LastWriteTimeUtc.Ticks, isBrought || marks.TryGetValue(id, out var was) && was.Brought);
    }

    private static string Beside(Chat chat, string file, Account target) => Path.Combine(Files.Full(TokenRecords.Home(target)), Path.GetRelativePath(Files.Full(TokenRecords.Home(chat.Home)), file));

    private readonly record struct Line(ulong Hash, byte[] Text, bool IsMessage);

    private static List<Line> Lines(string file, CancellationToken cancel)
    {
        var lines = new List<Line>();
        using var stream = ChatFiles.Open(file, out _);
        TokenRecords.EachLine(stream, (line, _) =>
        {
            if (line.IsEmpty) throw new GraftException(Phrase.Of("A line of it is too long to compare."));
            lines.Add(new(TokenRecords.Hash(line.Span), line.ToArray(), IsMessage(line)));
            return true;
        }, cancel);
        return lines;
    }

    /// Whether it says something. A tool also notes that a conversation was opened, and in that two may differ.
    private static bool IsMessage(ReadOnlyMemory<byte> line)
    {
        using var parsed = TokenRecords.Parse(line);
        return parsed?.RootElement.Field("type").Text() is "user" or "assistant" or "response_item" or "event_msg" or "compacted";
    }

    /// What is in the one and not in the other.
    private static List<Line> Missing(List<Line> from, List<Line> to)
    {
        var there = to.Select(l => l.Hash).ToHashSet();
        return [.. from.Where(l => !there.Contains(l.Hash))];
    }

    /// Adds to a conversation what was said in the other account since. Nothing that is there is changed.
    private void GoOn(Chat from, Chat to, List<Line> lines, IReadOnlyList<Account> accounts, CancellationToken cancel)
    {
        var isCodex = from.Home.Provider == Provider.ChatGpt;
        var files = isCodex ? CodexChats.Together(from, cancel) : DeletedChats.Together(from);
        DeletedChats.RefuseIfInUse(from, files, accounts);
        DeletedChats.RefuseIfInUse(to, isCodex ? CodexChats.Together(to, cancel) : [to.File], accounts);
        // The helpers and what belongs to it come first, as the record leads to them.
        foreach (var file in files.Where(f => !Files.Same(f, from.File)))
        {
            var place = Beside(from, file, to.Home);
            if (DeletedChats.HasLink(Path.GetDirectoryName(place)!, Files.Full(TokenRecords.Home(to.Home)))) throw DeletedChats.Linked();
            if (!File.Exists(place)) { Directory.CreateDirectory(Path.GetDirectoryName(place)!); DeletedChats.CopyWhole(file, place, File.GetLastWriteTimeUtc(file), null); }
            else if (file.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) && Missing(Lines(file, cancel), Lines(place, cancel)) is { Count: > 0 } more) Add(place, more);
        }
        Add(to.File, lines);
        if (isCodex) codex.TakeBack(to.Home, [to.Id], null);
    }

    private static void Add(string file, List<Line> lines)
    {
        if (!file.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)) throw new GraftException(Phrase.Of("Codex has packed this conversation. Open it once in that account."));
        if (!Files.HasRoom(file, lines.Sum(l => l.Text.LongLength) + (1L << 30))) throw new GraftException(Phrase.Of("There is too little room on the disk to copy it."));
        using var stream = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        var length = stream.Length;
        var isEnded = length == 0;
        if (!isEnded) { stream.Seek(-1, SeekOrigin.End); isEnded = stream.ReadByte() == '\n'; }
        try
        {
            stream.Seek(0, SeekOrigin.End);
            if (!isEnded) stream.WriteByte((byte)'\n');
            foreach (var line in lines) { stream.Write(line.Text); stream.WriteByte((byte)'\n'); }
            stream.Flush(true);
        }
        // Half a line would spoil the next one.
        catch (IOException) { stream.SetLength(length); throw; }
    }

    /// Both went on. What was said in the second account becomes a conversation of its own in both, and the first one's takes its old place there.
    private void SplitOff(Chat first, Chat second, Account other, IReadOnlyList<Account> accounts, CancellationToken cancel)
    {
        if (second.Home.IsDefault) throw new GraftException(Phrase.Of("OmniGraft doesn’t rewrite what is in the app’s own folder."));
        var isCodex = first.Home.Provider == Provider.ChatGpt;
        var home = Files.Full(TokenRecords.Home(second.Home));
        var files = isCodex ? [.. CodexChats.Together(second, cancel)] : DeletedChats.Belonging(second, forCopy: true).Files.Prepend(Files.Full(second.File)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        DeletedChats.RefuseIfInUse(first, isCodex ? CodexChats.Together(first, cancel) : [first.File], accounts);
        DeletedChats.RefuseIfInUse(second, files, accounts);
        if (files.Append(first.File).Any(f => f.EndsWith(".zst", StringComparison.OrdinalIgnoreCase))) throw new GraftException(Phrase.Of("Codex has packed this conversation. Open it once in that account."));
        if (files.Any(f => DeletedChats.HasLink(Path.GetDirectoryName(f)!, home))) throw DeletedChats.Linked();
        if (!Files.HasRoom(home, 2 * files.Sum(f => new FileInfo(f).Length) + (1L << 30))) throw new GraftException(Phrase.Of("There is too little room on the disk to copy it."));
        // An ID is always as long as another one, so it can be exchanged wherever it stands, also in the names of files and folders. Helpers of Codex have one each.
        var ids = (isCodex ? files.Select(CodexChats.IdOf).OfType<string>() : [second.Id]).Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(i => i, _ => Guid.NewGuid().ToString("D"), StringComparer.OrdinalIgnoreCase);
        string New(string text) { foreach (var (was, now) in ids) text = text.Replace(was, now, StringComparison.OrdinalIgnoreCase); return text; }
        var made = new List<string>();
        var title = second.Title.Length == 0 ? "" : Phrase.Of($"{second.Title} (from {(other.IsDefault ? Phrase.Of("Default", "an account") : other.Name)})");
        try
        {
            // The record goes last, because the tool finds the rest through it.
            foreach (var file in files.OrderBy(f => Files.Same(f, second.File)))
            {
                cancel.ThrowIfCancellationRequested();
                var place = Path.Combine(home, New(Path.GetRelativePath(home, file)));
                if (Files.Same(place, file)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(place)!);
                var isRecord = Files.Same(file, second.File);
                if (file.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase))
                {
                    var text = New(File.ReadAllText(file));
                    if (isRecord && !isCodex && title.Length > 0) text = text.TrimEnd('\n') + "\n" + JsonSerializer.Serialize(new Dictionary<string, string> { ["type"] = "custom-title", ["customTitle"] = title, ["sessionId"] = ids[second.Id] }) + "\n";
                    Files.WriteAtomic(place, Encoding.UTF8.GetBytes(text), replace: false);
                }
                else DeletedChats.CopyWhole(file, place, File.GetLastWriteTimeUtc(file), null);
                made.Add(place);
            }
            var half = second with { Id = ids[second.Id], File = Path.Combine(home, New(Path.GetRelativePath(home, second.File))) };
            if (isCodex) codex.TakeBack(second.Home, [.. ids.Values], title.Length > 0 ? title : null);
            copies.Copy(half, first.Home, cancel, accounts);
        }
        catch
        {
            // All of these were made just now, and the conversation is still there as it was.
            foreach (var place in made) try { File.Delete(place); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
        // All that was said there is in the new one by now.
        Files.WriteAtomic(second.File, File.ReadAllBytes(first.File));
        if (isCodex) codex.TakeBack(second.Home, [second.Id], null);
    }

    /// Kimi writes the ID into many files, so a copy is a conversation of its own. As long as nobody goes on in it, it is made anew when the first one goes on.
    private ShareResult Kimi(string id, List<(Account Account, Member Member)> its, List<Dictionary<string, Chat>> chats, HashSet<string> done, CancellationToken cancel)
    {
        var result = ShareResult.None;
        // Of two that belong together, the one that isn't the copy is asked about.
        var copy = KimiCopy.IdFor(id);
        if (chats.Any(c => c.Keys.Any(k => KimiCopy.IdFor(k).Equals(id, StringComparison.OrdinalIgnoreCase)))) return result;
        done.Add(copy);
        var holder = chats.FindIndex(c => c.ContainsKey(id));
        var chat = chats[holder][id];
        var isAsItWas = its[holder].Member.Chats.TryGetValue(id, out var known) && known.Size == chat.Size && known.At == WrittenAt(chat);
        var isInStep = true;
        for (var i = 0; i < its.Count; i++)
        {
            if (i == holder || chats[i].ContainsKey(id)) continue;
            var (account, marks) = (its[i].Account, its[i].Member.Chats);
            try
            {
                var isNew = !chats[i].TryGetValue(copy, out var old);
                if (isNew ? marks.Keys.Any(k => KimiCopy.IsSame(k, id)) : isAsItWas || !marks.TryGetValue(copy, out var mark) || mark.Size != old!.Size || mark.At != WrittenAt(old)) continue;
                if (!isNew) deleted.Delete(old!, [.. its.Select(m => m.Account)], cancel);
                copies.Copy(chat, account, cancel);
                if (ChatFiles.List(account, cancel).Chats.FirstOrDefault(c => c.Id.Equals(copy, StringComparison.OrdinalIgnoreCase)) is { } its2) Noted(marks, copy, its2.File, isBrought: true);
                result += isNew ? new ShareResult(1, 0, 0, 0, null) : new ShareResult(0, 1, 0, 0, null);
            }
            catch (GraftException e) { isInStep = false; result += new ShareResult(0, 0, 0, 1, e.Message); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { isInStep = false; result += new ShareResult(0, 0, 0, 1, e.Message); }
        }
        if (isInStep) Noted(its[holder].Member.Chats, id, chat.File, isBrought: false);
        return result;
    }

    /// The entries of a Claude app's Code tab. Those of its agents belong to a machine of their own, and stay.
    private static IEnumerable<FileInfo> EntriesOf(Account account)
    {
        if (account.Provider != Provider.Claude) return [];
        var folder = new DirectoryInfo(Path.Combine(account.DataDir ?? Usage.DefaultClaudeData(), ClaudeChats.Lists[0]));
        return !folder.Exists || Files.IsLink(folder.FullName) ? [] : folder.EnumerateFiles("local_*.json", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint });
    }

    /// The windows of the Claude app look for the conversations themselves in one place, and each has a list of its own. So the list is what they share.
    private ShareResult Lists(List<(Account Account, Member Member)> its, CancellationToken cancel)
    {
        var result = ShareResult.None;
        var lists = its.Select(m => (m.Account, m.Member, Files: EntriesOf(m.Account).GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.MaxBy(f => f.LastWriteTimeUtc)!, StringComparer.OrdinalIgnoreCase)))
            // The app makes the folder for its sign-in itself. Without one there is nowhere to put them.
            .Where(l => l.Files.Count > 0).ToList();
        if (lists.Count < 2) return result;
        foreach (var name in lists.SelectMany(l => l.Files.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                var there = lists.Where(l => l.Files.ContainsKey(name)).Select(l => (l.Account, l.Member, File: l.Files[name], Entry: Read(l.Files[name]))).Where(l => l.Entry is not null).ToList();
                if (there.Count == 0) continue;
                bool IsNew((Account Account, Member Member, FileInfo File, JsonObject? Entry) one) => !one.Member.Listed.TryGetValue(name, out var mark) || mark.Size != one.File.Length || mark.At != one.File.LastWriteTimeUtc.Ticks;
                var changed = there.Where(IsNew).ToList();
                var absent = lists.Where(l => !l.Files.ContainsKey(name) && !l.Member.Listed.ContainsKey(name)).ToList();
                if (changed.Count == 0 && absent.Count == 0) continue;
                var newest = (changed.Count > 0 ? changed : there).MaxBy(c => At(c.Entry!));
                // One that worked in a folder of its own app isn't of use in another one.
                if (newest.Entry!["cwd"]?.ToString() is { Length: > 0 } cwd && lists.Any(l => l.Account.DataDir is { } data && Files.IsInside(cwd, data))) continue;
                var split = changed.Where(c => c.Member != newest.Member && c.Member.Listed.ContainsKey(name) && newest.Member.Listed.ContainsKey(name) && !Same(c.Entry!["cliSessionId"], newest.Entry["cliSessionId"])).ToList();
                var targets = there.Where(t => t.Member != newest.Member && !Same(t.Entry, newest.Entry)).Select(t => (t.Account, t.Member, Place: t.File.FullName))
                    .Concat(absent.Select(l => (l.Account, l.Member, Place: Path.Combine(l.Files.Values.MaxBy(f => f.LastWriteTimeUtc)!.DirectoryName!, name)))).ToList();
                // The app writes the entries it holds over ours.
                if ((split.Count > 0 ? lists.Select(l => l.Account) : targets.Select(t => t.Account)).FirstOrDefault(isOpen) is { } open)
                    throw new GraftException(Phrase.Of($"The Claude app of “{(open.IsDefault ? Phrase.Of("Default", "an account") : open.Name)}” is open. Close it first."));
                foreach (var half in split)
                {
                    var id = "local_" + Guid.NewGuid().ToString("D");
                    var entry = half.Entry!.DeepClone().AsObject();
                    entry["sessionId"] = id;
                    if (entry["title"] is JsonValue title) entry["title"] = Phrase.Of($"{title.ToString()} (from {(half.Account.IsDefault ? Phrase.Of("Default", "an account") : half.Account.Name)})");
                    foreach (var list in lists) Put(list.Member, Path.Combine(list.Files.Values.MaxBy(f => f.LastWriteTimeUtc)!.DirectoryName!, id + ".json"), entry, isBrought: list.Member != half.Member);
                    result += new ShareResult(0, 0, 1, 0, null);
                }
                foreach (var (_, member, place) in targets) Put(member, place, newest.Entry, isBrought: !File.Exists(place));
                // It was used here since, so it isn't only a copy any more.
                if (IsNew(newest) && newest.Member.Listed.TryGetValue(name, out var its1) && there.All(t => t.Member == newest.Member || At(t.Entry!) < At(newest.Entry))) newest.Member.Listed[name] = its1 with { Brought = false };
                foreach (var one in there.Where(t => !targets.Any(g => g.Member == t.Member))) Noted(one.Member.Listed, name, one.File.FullName, isBrought: false);
                if (targets.Count > 0) result += absent.Count > 0 ? new ShareResult(1, 0, 0, 0, null) : new ShareResult(0, 1, 0, 0, null);
            }
            catch (GraftException e) { result += new ShareResult(0, 0, 0, 1, e.Message); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { result += new ShareResult(0, 0, 0, 1, e.Message); }
        }
        return result;

        static double At(JsonObject entry) => entry["lastActivityAt"] is JsonValue at && at.TryGetValue(out double when) ? when : 0;
        static bool Same(JsonNode? a, JsonNode? b) => JsonNode.DeepEquals(a, b);
        static void Put(Member member, string place, JsonObject entry, bool isBrought) { Files.WriteAtomic(place, entry.ToJsonString()); Noted(member.Listed, Path.GetFileName(place), place, isBrought); }
        static JsonObject? Read(FileInfo info)
        {
            try { return JsonNode.Parse(File.ReadAllBytes(info.FullName)) as JsonObject; }
            catch (JsonException) { return null; }
        }
    }

    /// The account goes its own way. What came to it through sharing goes back to Deleted, from where it can be restored, unless it went on there or no other one has it any more.
    public int End(Account account, IReadOnlyList<Account> accounts, bool keep, CancellationToken cancel)
    {
        lock (gate)
        {
            var all = Load();
            if (all.FirstOrDefault(s => s.App == account.Provider && s.Members.Any(m => Is(m, account))) is not { } share) return 0;
            var member = share.Members.First(m => Is(m, account));
            var others = Those(share, accounts).Where(a => a != account).ToList();
            var count = 0;
            if (!keep)
            {
                if (member.Listed.Any(l => l.Value.Brought) && isOpen(account)) throw new GraftException(Phrase.Of($"The Claude app of “{(account.IsDefault ? Phrase.Of("Default", "an account") : account.Name)}” is open. Close it first."));
                var had = others.Select(o => ChatFiles.List(o, cancel).Chats).ToList();
                var its = ChatFiles.List(account, cancel).Chats.Where(c => member.Chats.TryGetValue(c.Id, out var mark) && mark.Brought && mark.Size == c.Size && mark.At == WrittenAt(c)
                    && had.Any(h => h.Any(o => o.Id.Equals(c.Id, StringComparison.OrdinalIgnoreCase) || account.Provider == Provider.Kimi && KimiCopy.IsSame(o.Id, c.Id)))).ToList();
                // The entries first, as an entry without its conversation is worse than the other way round.
                var listed = others.SelectMany(EntriesOf).Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in EntriesOf(account).ToList())
                    if (member.Listed.TryGetValue(entry.Name, out var mark) && mark.Brought && mark.Size == entry.Length && mark.At == entry.LastWriteTimeUtc.Ticks && listed.Contains(entry.Name)) { entry.Delete(); member.Listed.Remove(entry.Name); }
                try { count = its.Count == 0 ? 0 : deleted.DeleteAll(its, accounts, cancel); }
                catch (GraftException) { foreach (var gone in its.Where(c => !File.Exists(c.File))) member.Chats[gone.Id] = member.Chats[gone.Id] with { Brought = false }; Save(all); throw; }
            }
            share.Members.Remove(member);
            if (share.Members.Count < 2) all.Remove(share);
            Save(all);
            return count;
        }
    }

    /// It left the list. A new one in the same folder shares nothing until the person says so.
    internal void Forget(Account account)
    {
        if (!CanShare(account) || !File.Exists(file)) return;
        // The one who waits holds the list of the accounts, so a long look goes first and this is done after it.
        if (!gate.TryEnter(Longest)) { _ = Task.Run(() => { lock (gate) ForgetNow(account); }); return; }
        try { ForgetNow(account); }
        finally { gate.Exit(); }
    }

    private void ForgetNow(Account account)
    {
        {
            try
            {
                var all = Load();
                if (all.FirstOrDefault(s => s.App == account.Provider && s.Members.Any(m => Is(m, account))) is not { } share) return;
                share.Members.RemoveAll(m => Is(m, account));
                if (share.Members.Count < 2) all.Remove(share);
                Save(all);
            }
            catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { }
        }
    }

    private List<Share> Load()
    {
        try
        {
            if (Files.ReadIfThere(file) is not { } text) return [];
            var all = JsonSerializer.Deserialize<List<Share?>>(text) ?? [];
            return [.. all.OfType<Share>().Where(s => s.Members is not null && s.Members.All(m => m is { Home: not null, Chats: not null, Listed: not null }))];
        }
        // Without it, a deleted conversation would come back, so it isn't begun anew.
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { throw new GraftException($"{Phrase.Of("OmniGraft couldn’t read which accounts share conversations.")} {e.Message}"); }
    }

    private void Save(List<Share> all)
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(file)!); Files.WriteAtomic(file, JsonSerializer.Serialize(all)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException($"{Phrase.Of("OmniGraft couldn’t note down which accounts share conversations.")} {e.Message}"); }
    }
}
