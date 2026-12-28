using System.Security.Cryptography;
using System.Text;

namespace OmniGraft.Core;

/// <summary>A secret in one conversation: what kind it is and where it is first, but never the secret itself. Mark is the same wherever the same secret is, and can't be
/// turned back into it. Title is that of the conversation as far as it is surely harmless, or "".</summary>
public sealed record SecretHit(SecretKind Kind, string Shown, string Mark, Chat Chat, string Title, StepKind Step, StepPlace Place, DateTimeOffset At, int Times)
{
    /// The conversation whose helper agent has it. Chat is then the helper.
    public Chat? Of { get; init; }
    /// What it is in when the conversation doesn't show it, such as an attached file. Place is then the nearest step before it.
    public string Aside { get; init; } = "";
    /// In a file that belongs to no conversation. Chat then only says where that is.
    public bool IsLoose { get; init; }
    /// Whether the app lists the conversation, or the one whose helper agent has it.
    public bool IsListed { get; init; } = true;
    public bool IsOfHelper => Chat.Helper is not null || Aside == SecretRecord.OfHelper;
    /// Aside for the window, at the beginning of a line or behind something else.
    public string SaysAside(bool isFirst) => Aside switch
    {
        SecretRecord.OfHelper => Phrase.Of(isFirst ? "Helper agent" : "helper agent", "where it was found"),
        SecretRecord.Loose => Phrase.Of(isFirst ? "File beside the conversations" : "file beside the conversations", "where it was found"),
        SecretRecord.Attached => Phrase.Of(isFirst ? "Attached file" : "attached file", "where it was found"),
        SecretRecord.LongOutput => Phrase.Of(isFirst ? "Long output" : "long output", "where it was found"),
        SecretRecord.Damaged => Phrase.Of(isFirst ? "Damaged part" : "damaged part", "where it was found"),
        SecretRecord.NotShown => Phrase.Of(isFirst ? "Saved with the conversation, but not shown" : "saved with the conversation, but not shown", "where it was found"),
        _ => Aside,
    };
    /// The folder of the conversation, or "" when its name isn't surely harmless.
    public string Folder { get; init; } = "";
}

/// <summary>Looks for keys and passwords in the text of conversations, on this PC alone. It tries none of them out, sends nothing and keeps nothing.</summary>
public static class SecretSearch
{
    /// <summary>Hands over what a conversation has once it was read with its helper agents, its earlier versions and all that have the same title, on several threads. Before that,
    /// nobody knows what has to be hidden in the title. Homes are the accounts whose folders are searched, also when they list no conversation. Returns all that wasn't read, so that
    /// finding nothing is only said of what was.</summary>
    public static SecretGaps Find(IReadOnlyList<Account> homes, IReadOnlyList<Chat> chats, SecretMarks marks, Action<IReadOnlyList<SecretHit>> found, IProgress<double> progress, CancellationToken cancel)
    {
        var missing = new SecretMissing();
        var records = RecordsOf(homes, chats, marks, missing, cancel);
        var groups = records.GroupBy(r => r.Main.Title.Length > 0 ? r.Main.Title : r.Main.Key).Select(g => new Group(g.ToList())).ToList();
        var (gate, whole, done, told) = (new object(), records.Sum(r => Weight(r.Chat)), 0.0, 0.0);
        try
        {
            Crew.ForEachFile(groups.SelectMany(g => g.Records.Select(r => (Group: g, Record: r))).OrderByDescending(i => i.Record.Chat.Last), i => i.Record.Chat.File, item =>
            {
                var (record, part) = (item.Record, 0.0);
                record.Read(Tell, cancel);
                cancel.ThrowIfCancellationRequested();
                if (Interlocked.Decrement(ref item.Group.Left) == 0 && Told(item.Group.Records, isAll: true) is { Count: > 0 } all) found(all);
                Tell(1);

                void Tell(double now)
                {
                    lock (gate)
                    {
                        done += (now - part) * Weight(record.Chat);
                        part = now;
                        if (Math.Min(1, done / whole) is var sum && sum - told >= 0.005) progress.Report(told = sum);
                    }
                }
            }, cancel);
        }
        // What was found until then stays, but nobody knows what else would have to be hidden in the titles.
        catch (OperationCanceledException)
        {
            foreach (var group in groups.Where(g => g.Left > 0)) if (Told(group.Records, isAll: false) is { Count: > 0 } some) found(some);
            throw;
        }
        progress.Report(1);
        return missing.Gaps;

        static double Weight(Chat chat) => Math.Max(1, chat.Size);
    }

    /// How many the list of an account couldn't read and the search doesn't come upon by itself: those in an opened export, and copies.
    public static int LostIn(Account account, ChatList list) => account.IsExport ? list.Unreadable : list.LostCopies;

    /// The same for steps that were read already.
    public static IReadOnlyList<SecretHit> In(Chat chat, IEnumerable<ChatStep> steps, SecretMarks marks)
    {
        var record = new SecretRecord(chat, chat, marks, new()) { IsListed = true };
        foreach (var step in steps) record.Add(step);
        return Told([record], isAll: true);
    }

    private sealed class Group(List<SecretRecord> records)
    {
        public List<SecretRecord> Records => records;
        public int Left = records.Count;
    }

    /// All conversations with what belongs to them, and then every other file that is in the same folders.
    private static List<SecretRecord> RecordsOf(IReadOnlyList<Account> accounts, IReadOnlyList<Chat> chats, SecretMarks marks, SecretMissing missing, CancellationToken cancel)
    {
        var records = new Dictionary<string, SecretRecord>();
        foreach (var chat in chats) records.TryAdd(chat.Key, new(chat, chat, marks, missing) { IsListed = true });
        static (Provider, string) KeyOf(Account home) => (home.Provider, Files.Full(TokenRecords.Home(home)).ToUpperInvariant());
        var (byHome, homes) = (chats.ToLookup(c => KeyOf(c.Home)), new List<Account>());
        // Two accounts can share one folder and not the other.
        foreach (var home in accounts.Concat(chats.Select(c => c.Home)).Where(h => !h.IsExport).DistinctBy(h => (KeyOf(h), h.DataDir?.ToUpperInvariant())))
            try
            {
                Wsl.Require(TokenRecords.Home(home));
                homes.Add(home);
                foreach (var (record, of) in ChatReader.For(home).Unlisted(home, byHome[KeyOf(home)].ToList(), cancel)) records.TryAdd(record.Key, new(record, of ?? record, marks, missing) { IsListed = of is not null });
            }
            catch (Exception e) when (e is not OperationCanceledException) { missing.Unread(TokenRecords.Home(home)); }

        var (read, owners) = (new HashSet<string>(StringComparer.OrdinalIgnoreCase), new Dictionary<string, SecretRecord>(StringComparer.OrdinalIgnoreCase));
        foreach (var record in records.Values)
        {
            read.Add(Files.Full(record.Chat.File));
            if (!record.Chat.Home.IsExport) foreach (var folder in ChatReader.For(record.Chat.Home).FoldersOf(record.Chat)) owners.TryAdd(Files.Full(folder), record);
        }
        var roots = homes.SelectMany(h => ChatReader.For(h).Roots(h)).DistinctBy(r => Files.Full(r.Folder), StringComparer.OrdinalIgnoreCase).ToList();
        var searched = roots.Where(r => r.LinkAbove() is null && Directory.Exists(r.Folder)).Select(r => Files.Real(r.Folder)).ToList();
        var all = records.Values.ToList();
        foreach (var root in roots)
            foreach (var file in root.Each(searched, missing, cancel).Where(f => read.Add(f.FullName)))
            {
                var (folder, owner) = (file.DirectoryName, (SecretRecord?)null);
                while (folder is not null && folder.Length > Files.Full(root.Folder).Length && !owners.TryGetValue(folder, out owner)) folder = Path.GetDirectoryName(folder);
                if (owner is null)
                    all.Add(owner = new(Loose(root.Home, file), Loose(root.Home, file), marks, missing) { IsLoose = true });
                owner.Beside.Add((file, SecretRecord.IsOutput(Path.GetRelativePath(root.Folder, file.FullName))));
            }
        return all;

        static Chat Loose(Account home, FileInfo file) => new(home, file.FullName, file.FullName, "", file.DirectoryName!, file.LastWriteTimeUtc) { Size = file.Length };
    }

    /// The finds of these records with clean titles. What a conversation shows itself isn't told again of an earlier version, or of where it is saved a second time.
    private static List<SecretHit> Told(IReadOnlyList<SecretRecord> records, bool isAll)
    {
        var (values, told) = (records.SelectMany(r => r.Values).ToHashSet(), new List<SecretHit>());
        foreach (var talk in records.GroupBy(r => r.Main.Key))
        {
            var main = talk.First().Main;
            var (title, folder) = (isAll ? SecretTitles.Clean(main.Title, values) : "", isAll && SecretTitles.IsPlainPath(main.Folder, values) ? main.Folder : "");
            var known = new HashSet<string>();
            foreach (var record in talk.OrderBy(r => r.Main != r.Chat).ThenBy(r => r.Chat.Helper is not null))
                foreach (var hit in record.Hits.Values)
                    if (known.Add(hit.Mark) || record.Chat.Helper is not null && hit.Aside.Length == 0)
                        told.Add(hit with { IsListed = record.IsListed, IsLoose = record.IsLoose, Title = title, Folder = folder, Of = record.Main != record.Chat && record.Chat.Helper is not null ? main : null });
        }
        return told;
    }
}

/// <summary>Turns a secret into a mark with a key that only this Windows user can read, so that nobody can guess a short password from a mark.</summary>
public sealed class SecretMarks
{
    private readonly byte[] key;
    /// Those the person called harmless.
    public IReadOnlySet<string> Harmless { get; }

    internal SecretMarks(byte[] key, IReadOnlySet<string> harmless) => (this.key, Harmless) = (key, harmless);
    /// For one search, when nothing is saved.
    public static SecretMarks New() => new(RandomNumberGenerator.GetBytes(32), new HashSet<string>());

    /// The same, with one more or less that is harmless.
    public SecretMarks With(string mark, bool harmless) => new(key, Harmless.Where(m => m != mark).Concat(harmless ? [mark] : []).ToHashSet());

    internal byte[] Key => key;
    internal string Of(string secret) => Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(secret)).AsSpan(0, 16));
}
