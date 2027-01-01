using System.Text.Json;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>The conversations of Codex, which are also those of the ChatGPT app. Its records are internal to it and change
/// between versions, so anything unknown is passed over.</summary>
internal sealed partial class CodexChats : ChatReader
{
    // Codex changes a copy once more while it makes it.
    private static readonly TimeSpan Copying = TimeSpan.FromMinutes(10);
    // How far a title is looked for, and how many files a chat can go back through.
    private const long FarForATitle = 4 << 20;
    private const int Deepest = 20;

    /// Until something else is known, every line may hold a step.
    private bool older = true;
    /// How far in a file its kind is looked for. A title needs only the beginning.
    private long far = long.MaxValue;

    public override ChatList List(Account account, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var home = TokenRecords.Home(account);
        var threads = Records(account).GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase).ToList();
        if (threads.Count == 0) return new([]);
        // Codex's database can't be shared with Linux from here, but the records say nearly the same.
        var (rows, names, imports) = (Wsl.IsPath(home) ? [] : Rows(home), Names(home), Imports(home));
        var chats = new List<Chat>();
        var (unreadable, copies) = (0, 0);
        Crew.ForEachFile(threads, t => t.First().File.FullName, thread =>
        {
            try
            {
                var row = rows.GetValueOrDefault(thread.Key);
                // A chat that was taken back to an earlier point has a file for each time, and goes on in the one the database names.
                var record = thread.FirstOrDefault(r => r.Name.Equals(row?.File, StringComparison.OrdinalIgnoreCase)) ?? thread.MaxBy(r => r.Name, StringComparer.Ordinal)!;
                if ((row ?? FromFile(record)) is not { IsHelper: false } about) return;
                if (imports.TryGetValue(thread.Key, out var import) && about.Last <= import.At + Copying && File.Exists(Wsl.Seen(home, import.Source)))
                {
                    Interlocked.Increment(ref copies);
                    return;
                }
                var chat = new Chat(account, thread.Key, record.File.FullName, "", Plain(about.Folder), about.Last)
                {
                    Started = about.Started, Branch = about.Branch, Archived = about.Archived, Size = record.File.Length, IsUnlisted = row is null && rows.Count > 0,
                };
                var title = new[] { about.Name, names.GetValueOrDefault(thread.Key), about.Title, about.Preview }
                    .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t) && !AppText.IsFromCodex(t)) ?? FirstPrompt(chat, row is not null, cancel);
                lock (chats) chats.Add(chat with { Title = OneLine(title) });
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { } // deleted meanwhile
            catch (Exception e) when (e is not OperationCanceledException) { Interlocked.Increment(ref unreadable); }
        }, cancel);
        return new(chats.OrderByDescending(c => c.Last).ToList(), unreadable, copies);
    }

    /// <summary>A file of a chat. Name is without the ending of a packed one. A chat that was taken back has files with the same
    /// id, and Rollout is what tells them apart.</summary>
    private sealed record Record(string Id, string Rollout, string Name, FileInfo File);

    private static IEnumerable<Record> Records(Account account) => TokenRecords.Files(account).Select(f =>
        FileName().Match(f.Key) is { Success: true } ids ? new Record(ids.Groups[1].Value, ids.Groups[2].Value, f.Key, f.File)
        : new(Path.GetFileNameWithoutExtension(f.Key), "", f.Key, f.File));

    [GeneratedRegex("^rollout-.+?-([0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12})(?:_([0-9a-f-]{36}))?\\.jsonl$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FileName();

    /// <summary>What is known about a chat without reading it. File is the name of the record it goes on in.</summary>
    private sealed record About(string File, DateTimeOffset Last)
    {
        public DateTimeOffset? Started { get; init; }
        public string? Name { get; init; }
        public string? Title { get; init; }
        public string? Preview { get; init; }
        public string Folder { get; init; } = "";
        public string Branch { get; init; } = "";
        public bool Archived { get; init; }
        /// An agent that works for another chat.
        public bool IsHelper { get; init; }
    }

    /// The chats Codex has in its database, by their id. Empty when that can't be read, and the files have to do.
    private static Dictionary<string, About> Rows(string home)
    {
        var rows = new Dictionary<string, About>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var database = Sqlite.Open(Path.Combine(home, "state_5.sqlite"));
            string[] columns = ["id", "rollout_path", "updated_at_ms", "updated_at", "created_at_ms", "created_at", "name", "title", "preview",
                "cwd", "git_branch", "archived", "thread_source", "source"];
            // Newer versions add columns, so an older database lacks some.
            var asked = string.Join(", ", columns.Select(c => database.HasColumn("threads", c) ? c : "NULL"));
            foreach (var (id, about) in database.Read($"SELECT {asked} FROM threads", row =>
            {
                var path = row.Text(1) ?? "";
                return (Id: row.Text(0), About: Time(row.Number(2), row.Number(3)) is not { } last ? null : new About(Path.GetFileName(path), last)
                {
                    Started = Time(row.Number(4), row.Number(5)), Name = row.Text(6), Title = row.Text(7), Preview = row.Text(8), Folder = row.Text(9) ?? "",
                    Branch = row.Text(10) ?? "", Archived = row.Number(11) > 0, IsHelper = row.Text(12) == "subagent" || row.Text(13)?.StartsWith("{\"subagent\"") == true,
                });
            }))
                if (id is not null && about is not null) rows[id] = about;
        }
        catch (IOException) { rows.Clear(); }
        return rows;

        static DateTimeOffset? Time(long? milliseconds, long? seconds) => (milliseconds ?? seconds * 1000) is > 0 and < 253402300799000 and var time ? DateTimeOffset.FromUnixTimeMilliseconds(time) : null;
    }

    /// The names people gave their chats, which are also in a file. The last one counts.
    private static Dictionary<string, string> Names(string home)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var stream = ChatFiles.Open(Path.Combine(home, "session_index.jsonl"), out _);
            TokenRecords.EachLine(stream, line =>
            {
                if (TokenRecords.Parse(line) is not { } parsed) return;
                using (parsed) if (parsed.RootElement.Field("id").Text() is { } id && parsed.RootElement.Field("thread_name").Text() is { } name) names[id] = name;
            }, default);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return names;
    }

    /// The chats Codex copied from Claude: where the original is, and when that was.
    private static Dictionary<string, (string Source, DateTimeOffset At)> Imports(string home)
    {
        var imports = new Dictionary<string, (string, DateTimeOffset)>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in JsonFields.ReadFile(Path.Combine(home, "external_agent_session_imports.json")).Field("records").Items())
            if (record.Field("imported_thread_id").Text() is { } id && record.Field("source_path").Text() is { } source && record.Field("imported_at").Date() is { } at)
                imports[id] = (source, at);
        return imports;
    }

    /// <summary>What the first line says. A chat that continues another one names that one's id, the first ordinal that isn't part
    /// of it any more, and the place of that line in the unpacked file.</summary>
    private sealed record Head(JsonElement Meta, DateTimeOffset? At, long Ordinal)
    {
        public (string Id, long End, long Offset)? Base => Meta.Field("history_base") is { } from && from.Field("thread_id").Text() is { } id && from.Field("end_ordinal_exclusive").Number() is { } end
            ? (id, (long)end, (long)(from.Field("end_byte_offset").Number() ?? -1)) : null;
    }

    /// Null when no line is finished yet.
    private static Head? HeadOf(string file)
    {
        Head? head = null;
        var any = false;
        using var stream = ChatFiles.Open(file, out _);
        TokenRecords.EachLine(stream, (line, _) =>
        {
            any = true;
            if (TokenRecords.Parse(line) is { } parsed)
                using (parsed)
                    if (parsed.RootElement.Field("type").Text() == "session_meta" && parsed.RootElement.Field("payload") is { } meta)
                        head = new(meta.Clone(), meta.Field("timestamp").Date() ?? parsed.RootElement.Field("timestamp").Date(), (long)(parsed.RootElement.Field("ordinal").Number() ?? 0));
            return false;
        }, default);
        return head is null && any ? throw new InvalidDataException("Not a record of Codex.") : head;
    }

    /// The same as from the database, as far as the first line has it.
    private static About? FromFile(Record record) => HeadOf(record.File.FullName) is not { } head ? null : new(record.Name, record.File.LastWriteTimeUtc)
    {
        Started = head.At,
        Name = IsHelper(head.Meta) ? NameOfHelper(head.Meta) : null,
        Folder = head.Meta.Field("cwd").Text() ?? "",
        Branch = head.Meta.Field("git").Field("branch").Text() ?? "",
        Archived = record.File.FullName.Contains($"{Path.DirectorySeparatorChar}archived_sessions{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase),
        IsHelper = IsHelper(head.Meta),
    };

    internal static bool IsHelper(JsonElement meta) => meta.Field("thread_source").Text() == "subagent" || meta.Field("source").Field("subagent") is not null;

    /// The last part of the path that tells the agents of a chat apart, or else a made-up first name. Null for a chat.
    internal static string? NameOfHelper(JsonElement meta)
    {
        var from = meta.Field("source").Field("subagent").Field("thread_spawn");
        return (meta.Field("agent_path") ?? from.Field("agent_path")).Text()?.TrimEnd('/').Split('/')[^1] is { Length: > 0 } name ? name : (meta.Field("agent_nickname") ?? from.Field("agent_nickname")).Text();
    }

    /// What the person asked first, or else the first command. A chat the database knows is listed even when its file can't be read.
    private static string FirstPrompt(Chat chat, bool isKnown, CancellationToken cancel)
    {
        var (prompt, command) = ("", "");
        try
        {
            ChatFiles.EachStep(chat, null, step =>
            {
                if (step.Kind == StepKind.Prompt) prompt = step.Text;
                else if (command.Length == 0 && step.IsTyped) command = step.Text;
                return prompt.Length == 0 && step.Place.Offset < FarForATitle;
            }, null, cancel, reader: new CodexChats { far = FarForATitle });
        }
        catch (Exception e) when (isKnown && e is not OperationCanceledException) { }
        return prompt.Length > 0 ? prompt : command;
    }

    internal static string OneLine(string text)
    {
        const int longest = 200;
        // A prompt can be a whole pasted file.
        var line = string.Join(' ', text[..Math.Min(text.Length, 4000)].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length <= longest) return line;
        return line[..(char.IsHighSurrogate(line[longest - 2]) ? longest - 2 : longest - 1)] + "…";
    }

    /// Codex saves most folders in the form Windows has for long paths.
    internal static string Plain(string folder) =>
        folder.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + folder[8..] : folder.StartsWith(@"\\?\") ? folder[4..] : folder;

    /// A chat that was branched off or taken back begins in the file of the chat it came from.
    public override IReadOnlyList<ChatPart> Parts(Chat chat)
    {
        var parts = new List<ChatPart> { new(chat.File) };
        List<Record>? all = null;
        for (var head = HeadOf(chat.File); head?.Base is { } from;)
        {
            // The chat that started a helper is no part of it.
            if (head.Meta.Field("subagent_history_start_ordinal").Number() >= from.End) break;
            // Among all the files, because it can have the same id as this one.
            all ??= Records(chat.Home).ToList();
            var before = parts.Count > Deepest ? null : BaseOf(all.Where(r => r.Id.Equals(from.Id, StringComparison.OrdinalIgnoreCase) || r.Rollout.Equals(from.Id, StringComparison.OrdinalIgnoreCase))
                .Where(r => !parts.Any(p => Files.Same(p.File, r.File.FullName))), from.End, from.Offset);
            if (before is not { } found) { parts[^1] = parts[^1] with { StartsMidway = true }; break; }
            parts.Add(new(found.File, Math.Min(from.End, parts[^1].Until)));
            head = found.Head;
        }
        parts.Reverse();
        return parts;
    }

    /// The file that has the lines before the ordinal. When several do, it is the one with a line that ends just there.
    private (string File, Head Head)? BaseOf(IEnumerable<Record> files, long end, long offset)
    {
        var fit = new List<(string File, Head Head)>();
        foreach (var record in files.OrderByDescending(r => r.Name, StringComparer.Ordinal))
        {
            try { if (HeadOf(record.File.FullName) is { } head && head.Ordinal < end) fit.Add((record.File.FullName, head)); }
            catch (Exception) { } // as good as gone
        }
        if (fit.Count > 1)
            foreach (var one in fit)
                if (HasEnd(one.File)) return one;
        return fit.Count > 0 ? fit[0] : null;

        bool HasEnd(string file)
        {
            var found = false;
            try
            {
                using var stream = ChatFiles.Open(file, out _);
                var read = TokenRecords.EachLine(stream, (line, at) =>
                {
                    if (at < offset) return true;
                    if (at == offset && TokenRecords.Parse(line) is { } parsed) using (parsed) found = parsed.RootElement.Field("ordinal").Number() == end;
                    return false;
                }, Cancel);
                return found || read == offset;
            }
            catch (Exception e) when (e is not OperationCanceledException) { return false; }
        }
    }

    /// Codex saves what is shown as "items", and beside it what was sent to the model, which has the same again. A file from
    /// before the items has only the second.
    public override Func<JsonElement, IEnumerable<ChatStep>> Steps(ChatPart part)
    {
        var head = HeadOf(part.File);
        var sent = older = !HasItems(part.File, head);
        // A helper can begin with lines of the chat that started it.
        return head?.Meta.Field("subagent_history_start_ordinal").Number() is not { } own ? line => StepsOf(line, sent)
            : line => line.Field("ordinal").Number() < own ? [] : StepsOf(line, sent);
    }

    /// The helpers whose start is a step of the chat. Their first line names them.
    public override IReadOnlyList<Chat> Helpers(Chat chat, IReadOnlyCollection<string> calls, CancellationToken cancel)
    {
        var (wanted, found) = (calls.Where(c => Guid.TryParseExact(c, "D", out _)).ToHashSet(StringComparer.OrdinalIgnoreCase), new List<Chat>());
        if (wanted.Count == 0) return [];
        foreach (var record in Records(chat.Home).Where(r => wanted.Contains(r.Id)).GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.MaxBy(r => r.Name, StringComparer.Ordinal)!))
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                if (FromFile(record) is not { IsHelper: true } about) continue;
                found.Add(new(chat.Home, record.Id, record.File.FullName, OneLine(about.Name ?? ""), Plain(about.Folder), about.Last)
                { Started = about.Started, Branch = about.Branch, Size = record.File.Length, OnlyRead = OnlyWithItsChat, Helper = new(record.Id) });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
        }
        return found.OrderBy(h => h.Started ?? h.Last).ToList();
    }

    /// Its files and those of every helper agent under it, its own first: all that Codex removes with it.
    internal static IReadOnlyList<string> Belonging(Chat chat, CancellationToken cancel) => FilesOf(chat, forCopy: false, cancel);
    /// The same files, all that a copy needs.
    internal static IReadOnlyList<string> Together(Chat chat, CancellationToken cancel) => FilesOf(chat, forCopy: true, cancel);
    internal static bool Has(Account account, string id) => Records(account).Any(r => r.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<string> FilesOf(Chat chat, bool forCopy, CancellationToken cancel)
    {
        var (records, heads) = (Records(chat.Home).ToList(), new Dictionary<Record, Head>());
        Crew.ForEachFile(records, r => r.File.FullName, record =>
        {
            try { if (HeadOf(record.File.FullName) is { } head) lock (heads) heads[record] = head; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
        }, cancel);
        var under = heads.Select(h => (Parent: ParentOf(h.Value.Meta), Child: h.Key.Id)).Concat(Edges(TokenRecords.Home(chat.Home))).Where(e => e.Parent is not null).ToLookup(e => e.Parent!, e => e.Child, StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { chat.Id };
        for (var next = new Queue<string>(ids); next.TryDequeue(out var id);)
            foreach (var child in under[id]) if (ids.Add(child)) next.Enqueue(child);
        var its = records.Where(r => ids.Contains(r.Id)).OrderBy(r => !Files.Same(r.File.FullName, chat.File)).ThenBy(r => !r.Id.Equals(chat.Id, StringComparison.OrdinalIgnoreCase)).ToList();
        if (forCopy && heads.Any(h => ids.Contains(h.Key.Id) && h.Value.Base is { } start && !its.Any(r => r.Id.Equals(start.Id, StringComparison.OrdinalIgnoreCase) || r.Rollout.Equals(start.Id, StringComparison.OrdinalIgnoreCase))))
            throw new GraftException(Phrase.Of("This conversation begins in another one and couldn't be read without it, so it wasn't copied."));
        if (!forCopy && heads.Any(h => !ids.Contains(h.Key.Id) && h.Value.Base is { } from && its.Any(r => r.Id.Equals(from.Id, StringComparison.OrdinalIgnoreCase) || r.Rollout.Equals(from.Id, StringComparison.OrdinalIgnoreCase))))
            throw new GraftException(Phrase.Of("Another conversation goes on from this one and couldn't be read without it, so it wasn't deleted. Delete that one first."));
        foreach (var record in its)
        {
            // Codex can keep pictures beside a record, and would delete them with it.
            using var stream = ChatFiles.Open(record.File.FullName, out _);
            var apart = false;
            TokenRecords.EachLine(stream, (line, _) => !(apart = line.Span.IndexOf("@codex-rollout-image:"u8) >= 0), cancel);
            if (apart) throw new GraftException(forCopy ? Phrase.Of("Codex keeps pictures of this conversation in a way that OmniGraft can't copy, so it wasn't copied.") : Phrase.Of("Codex keeps pictures of this conversation in a way that OmniGraft can't restore, so it wasn't deleted. You can delete it in ChatGPT."));
        }
        return its.Select(r => Files.Full(r.File.FullName)).ToList();
    }

    private static string? ParentOf(JsonElement meta) => (meta.Field("source").Field("subagent").Field("thread_spawn").Field("parent_thread_id") ?? meta.Field("parent_thread_id")).Text();

    private static IReadOnlyList<(string? Parent, string Child)> Edges(string home)
    {
        var file = Path.Combine(home, "state_5.sqlite");
        if (!File.Exists(file)) return [];
        try
        {
            using var database = Sqlite.Open(file);
            return database.HasColumn("thread_spawn_edges", "child_thread_id") ? database.Read("SELECT parent_thread_id, child_thread_id FROM thread_spawn_edges", row => (row.Text(0), row.Text(1) ?? "")) : [];
        }
        catch (IOException) { throw new GraftException(Phrase.Of("Codex's list of conversations couldn't be read, so nothing was done. Try again in a moment.")); }
    }

    /// Newer versions of Codex note who made a conversation, and don't list it for anybody else.
    internal static void RefuseIfOfAnother(string file, Account target) { if (HeadOf(file) is { } head) RefuseIfOfAnother(head.Meta, target); }
    internal static void RefuseIfOfAnother(JsonElement meta, Account target)
    {
        var (person, account) = SignIn.WhoOfCodex(target);
        if (Differs("creator_user_id", person) || Differs("creator_account_id", account)) throw new GraftException(Phrase.Of("ChatGPT marked it as made by another ChatGPT account and wouldn't show it in this one."));
        bool Differs(string name, string? its) => its is not null && meta.Field(name).Text() is { } maker && maker != its;
    }

    /// The name a person gave it, or null.
    internal static string? NameOf(Chat chat) => Names(TokenRecords.Home(chat.Home)).GetValueOrDefault(chat.Id) is { } name && !string.IsNullOrWhiteSpace(name) ? name : null;

    internal static string? IdOf(string file) => FileName().Match(Path.GetFileName(file) is var name && name.EndsWith(".zst", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name) is { Success: true } ids ? ids.Groups[1].Value : null;

    /// The other records of the chat, from before it was taken back, and the chats that begin with a part of this one or that this one begins with.
    public override IReadOnlyList<Chat> Sharing(Chat chat, IReadOnlySet<string> lines, CancellationToken cancel)
    {
        if (chat.Helper is not null) return [];
        var (heads, chats) = (new List<(Record Record, Head Head)>(), new List<Chat>());
        Crew.ForEachFile(Records(chat.Home), r => r.File.FullName, record =>
        {
            try { if (HeadOf(record.File.FullName) is { } head && !IsHelper(head.Meta)) lock (heads) heads.Add((record, head)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
        }, cancel);
        if (heads.FirstOrDefault(h => Files.Same(h.Record.File.FullName, chat.File)) is not { Record: { } mine, Head: { } own }) return [];
        bool Names(string? id, Record record) => id is not null && (record.Id.Equals(id, StringComparison.OrdinalIgnoreCase) || record.Rollout.Equals(id, StringComparison.OrdinalIgnoreCase));
        foreach (var (record, _) in heads.Where(h => h.Record != mine && h.Record.Id.Equals(chat.Id, StringComparison.OrdinalIgnoreCase)))
            chats.Add(chat with
            {
                File = record.File.FullName, Last = record.File.LastWriteTimeUtc, Size = record.File.Length, Version = record.Name, OnlyRead = OnlyAnotherVersion,
                Title = Titled(record, chat.Title), EnglishTitle = Phrase.InEnglish(() => Titled(record, chat.EnglishTitle)),
            });
        string Titled(Record record, string title) => string.CompareOrdinal(record.Name, mine.Name) < 0 ? Phrase.Of($"Before it was taken back: {title}") : Phrase.Of($"After it was taken back: {title}");
        var related = heads.Where(h => !h.Record.Id.Equals(chat.Id, StringComparison.OrdinalIgnoreCase)
            && (Names(h.Head.Base?.Id, mine) || Names(own.Base?.Id, h.Record) || own.Base is { } from && from.Id.Equals(h.Head.Base?.Id, StringComparison.OrdinalIgnoreCase)))
            .Select(h => h.Record.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (related.Count > 0) chats.AddRange(new CodexChats().List(chat.Home, cancel).Chats.Where(c => related.Contains(c.Id)));
        return chats.OrderByDescending(c => c.Last).ToList();
    }
    private static string OnlyAnotherVersion => Phrase.Of("This is another version of the conversation, so it can’t be continued. Continue the one in the list.");

    private bool HasItems(string file, Head? head)
    {
        if (head?.Meta.Field("history_mode").Text() == "paginated") return true;
        var found = false;
        using var stream = ChatFiles.Open(file, out _);
        // Some older files have a plan as their only item, so it takes something that was said.
        TokenRecords.EachLine(stream, (line, at) => at < far && !(found = line.Span.IndexOf("\"item_completed\""u8) >= 0
            && (line.Span.IndexOf("\"UserMessage\""u8) >= 0 || line.Span.IndexOf("\"AgentMessage\""u8) >= 0)), Cancel);
        return found;
    }

    public override bool MayHoldSteps(ReadOnlySpan<byte> line) =>
        line.IndexOf("\"item_completed\""u8) >= 0 || line.IndexOf("\"input_image\""u8) >= 0 || line.IndexOf("\"turn_aborted\""u8) >= 0 || line.IndexOf("\"task_complete\""u8) >= 0 || line.IndexOf("\"thread_rolled_back\""u8) >= 0
        || older && (line.IndexOf("\"response_item\""u8) >= 0 || line.IndexOf("\"compacted\""u8) >= 0);

    public override bool MayHoldSize(ReadOnlySpan<byte> line) => line.IndexOf("\"token_count\""u8) >= 0 || line.IndexOf("\"token_usage_record\""u8) >= 0;

    public override ReplySize? SizeOf(JsonElement line, ChatPart part)
    {
        var payload = line.Field("payload");
        // Codex saves one in this form, in the older one or in both. Its counts name it, so that it is the same in each.
        if (line.Field("type").Text() == "token_usage_record") return payload.Field("usage") is { } usage ? Of(usage, null) : null;
        if (payload.Field("type").Text() != "token_count" || payload.Field("info") is not { } info || info.Field("last_token_usage") is not { } last) return null;
        var window = TokenRecords.Count(info, "model_context_window") is > 0 and var fits ? fits : (long?)null;
        if (Of(last, window) is { } its) return its;
        return TokenRecords.Count(last, "total_tokens") is > 0 and var guess ? new("", guess, 0, window, IsEstimate: true) : null;

        // What the cache read is part of the input.
        static ReplySize? Of(JsonElement counts, long? window) => (TokenRecords.Count(counts, "input_tokens"), TokenRecords.Count(counts, "output_tokens")) is var (sent, written) && sent + written > 0
            ? new($"{sent}/{written}", sent, written, window) : null;
    }

    public override byte[]? Picture(JsonElement line, int part)
    {
        var data = Pictures(line.Field("payload")).ElementAtOrDefault(part);
        var bytes = new byte[data?.Length ?? 0];
        return data is not null && Convert.TryFromBase64String(data[(data.IndexOf(',') + 1)..], bytes, out var length) ? bytes[..length] : null;
    }

    private static string TypedCommand => ChatStep.Typed;

    /// It stands in the lines above the output, in either form.
    [GeneratedRegex(@"\A(?:(?:Chunk ID|Wall time|Total output lines|Original token count)[^\n]*\n)*(?:Exit code:|Process exited with code) (-?\d+)\r?$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex ExitCode();

    /// It looks at nothing but this line, so that a step keeps its number. Pictures come first, so that theirs is the same in every file.
    private static IEnumerable<ChatStep> StepsOf(JsonElement line, bool sent)
    {
        var at = line.Field("timestamp").Date();
        var payload = line.Field("payload");
        var steps = (line.Field("type").Text(), payload.Field("type").Text()) switch
        {
            // The reply it was part of has it again.
            ("event_msg", "item_completed") when sent && payload.Field("item").Field("type").Text() == "Plan" => [],
            ("event_msg", "item_completed") => Item(payload.Field("item")),
            ("event_msg", "turn_aborted") => [New(StepKind.Note, () => Phrase.Of("Interrupted", "a step"), "")],
            ("event_msg", "thread_rolled_back") when payload.Field("num_turns").Number() is >= 1 and <= 10_000 and var turns => [New(StepKind.Note, () => Phrase.Of("Taken back", "a step"), "") with { TakesBack = (int)turns }],
            // Such as that a limit was reached.
            ("event_msg", "task_complete") when payload.Field("error") is { } error => [New(StepKind.Note, () => Phrase.Of("Error", "a step"), Whole(error.Field("message"))) with { Failed = true }],
            ("response_item", _) => Pictures(payload).Select(_ => New(StepKind.Picture, "", "") with { IsSent = payload.Field("role").Text() == "user" }).Concat(sent ? Sent(payload) : []),
            ("compacted", _) when sent => [New(StepKind.Note, () => ChatStep.Shortened, Whole(payload.Field("message")))],
            _ => [],
        };
        return steps.Select(s => s with { At = at });
    }


    private static IEnumerable<ChatStep> Item(JsonElement? item)
    {
        var call = item.Field("id").Text() ?? "";
        var failed = item.Field("status").Text() is "failed" or "declined";
        switch (item.Field("type").Text())
        {
            case "UserMessage": return Texts(item.Field("content")).Select(Said);
            case "AgentMessage": return Texts(item.Field("content")).Select(t => New(StepKind.Reply, "", t));
            case "Plan" when item.Field("text").Text() is { } plan: return [New(StepKind.Reply, "", plan)];
            // Most thoughts are saved without their text.
            case "Reasoning": return Thought(item.Field("summary_text"), item.Field("raw_content"));
            case "CommandExecution":
                var output = item.Field("aggregated_output") ?? item.Field("formatted_output") ?? item.Field("stdout");
                return Called(ProgramOf(item.Field("command")), CommandLine(item.Field("command")), Whole(output), failed || item.Field("exit_code").Number() is not (null or 0));
            case "McpToolCall":
                var result = item.Field("result");
                return Called(string.Join('.', new[] { item.Field("server").Text(), item.Field("tool").Text() }.Where(n => n is not null)), Asked(item.Field("arguments")),
                    item.Field("error") is { } error ? Whole(error.Field("message")) : string.Join("\n", Texts(result.Field("content"))),
                    failed || item.Field("error") is not null || result.Field("isError") is { ValueKind: JsonValueKind.True });
            case "CollabAgentToolCall": return [New(StepKind.Command, item.Field("tool").Text() ?? "", Whole(item.Field("prompt"))) with { Call = call, Failed = failed }];
            case "SubAgentActivity": return [New(StepKind.Note, () => Phrase.Of("Helper agent"), $"{item.Field("kind").Text()} {item.Field("agent_path").Text()}".Trim()) with { Call = item.Field("kind").Text() == "started" ? item.Field("agent_thread_id").Text() ?? "" : "" }];
            case "FileChange":
                var changes = item.Field("changes") is { ValueKind: JsonValueKind.Object } files ? files.EnumerateObject().Select(f => Changed(NameOf(f), f.Value) with { Call = call, Failed = failed, IsDone = !failed }) : [];
                return failed ? changes.Append(New(StepKind.Result, "", Whole(item.Field("stderr"))) with { Call = call, Failed = true }) : changes;
            // The picture itself is in what was sent to the model.
            case "ImageView": return [New(StepKind.Command, "view_image", Whole(item.Field("path"))) with { Call = call }];
            // Besides searches, there are ones that only wait.
            case "Extension" or "WebSearch" when Searched(item) is { Length: > 0 } search:
                return Called(item.Field("kind").Text() ?? "web.search", search, string.Join("\n\n", item.Field("results").Items()
                    .Select(r => string.Join("\n", new[] { "title", "url", "snippet" }.Select(n => Whole(r.Field(n))).Where(t => t.Length > 0)))), failed);
            case "ContextCompaction": return [New(StepKind.Note, () => ChatStep.Shortened, "")];
            default: return [];
        }

        IEnumerable<ChatStep> Called(string name, string asked, string answered, bool failed) =>
            [New(StepKind.Command, name, asked) with { Call = call }, New(StepKind.Result, "", answered) with { Call = call, Failed = failed }];
    }

    /// The same from what was sent to the model. The app adds its own text there, which nobody saw.
    private static IEnumerable<ChatStep> Sent(JsonElement? sent)
    {
        var call = sent.Field("call_id").Text() ?? "";
        switch (sent.Field("type").Text())
        {
            case "message" when sent.Field("role").Text() == "user": return Texts(sent.Field("content")).Where(t => !AppText.IsFromCodex(t)).Select(t => New(StepKind.Prompt, "", t));
            case "message" when sent.Field("role").Text() == "assistant": return Texts(sent.Field("content")).Select(t => New(StepKind.Reply, "", t));
            case "reasoning": return Thought(sent.Field("summary"), sent.Field("content"));
            case "function_call" or "custom_tool_call":
                var name = sent.Field("name").Text() ?? "";
                // Which files it changes is only in its text.
                var changes = name == "apply_patch";
                return [New(changes ? StepKind.Change : StepKind.Command, changes ? "" : name, Asked(sent.Field("arguments") ?? sent.Field("input"))) with { Call = call }];
            case "local_shell_call": return [New(StepKind.Command, ProgramOf(sent.Field("action").Field("command")), CommandLine(sent.Field("action").Field("command"))) with { Call = call }];
            case "web_search_call" when Searched(sent) is { Length: > 0 } search: return [New(StepKind.Command, "web.search", search)];
            case "function_call_output" or "custom_tool_call_output":
                var output = sent.Field("output");
                // The answer of a command can be packed together with how it ended.
                if (output.Text() is ['{', ..] packed && JsonFields.Parse(packed) is { } inside && inside.Field("output") is { ValueKind: JsonValueKind.String } text)
                    return [New(StepKind.Result, "", Whole(text)) with { Call = call, Failed = inside.Field("metadata").Field("exit_code").Number() is not (null or 0) }];
                var answer = string.Join("\n", Texts(output));
                return [New(StepKind.Result, "", answer) with { Call = call, Failed = ExitCode().Match(answer) is { Success: true } code && code.Groups[1].Value != "0" }];
            default: return [];
        }
    }

    /// Chats that were copied from Claude have notices in them that look as if the person sent them.
    private static ChatStep Said(string text) =>
        AppText.Command(text) is { } command ? New(StepKind.Note, () => TypedCommand, command)
        : !AppText.IsFromCodex(text) ? New(StepKind.Prompt, "", text)
        : New(StepKind.Note, () => text.TrimStart().StartsWith(AppText.Interrupted) ? Phrase.Of("Interrupted", "a step") : text.TrimStart().StartsWith("<task-notification") ? Phrase.Of("Background task") : Phrase.Of("Added by the app"), text);

    private static IEnumerable<ChatStep> Thought(params JsonElement?[] parts) =>
        string.Join("\n\n", parts.SelectMany(Texts)) is { Length: > 0 } text ? [New(StepKind.Thinking, "", text)] : [];

    private static ChatStep Changed(string file, JsonElement change)
    {
        var (sign, whole) = (change.Field("type").Text() == "delete" ? "-" : "+", Whole(change.Field("content")));
        // A new or deleted file is saved without marks.
        var text = change.Field("unified_diff") is { } patch ? Whole(patch) : whole.Length == 0 ? "" : sign + (whole.EndsWith('\n') ? whole[..^1] : whole).Replace("\n", "\n" + sign);
        return New(StepKind.Change, Plain(file), change.Field("move_path").Text() is { } moved ? $"{ChatStep.Moved(Plain(moved))}\n{text}" : text) with
        {
            MovedTo = change.Field("move_path").Text() is { } to ? Plain(to) : null, Deletes = change.Field("type").Text() == "delete",
        };
    }

    /// The command alone when a shell was only started for it.
    private static string CommandLine(JsonElement? command)
    {
        var words = command.Items().Select(w => Whole(w)).ToList();
        return words.Count == 3 && words[1].ToLowerInvariant() is "-command" or "-c" or "-lc" or "/c" ? words[2]
            : words.Count > 0 ? string.Join(' ', words.Select(w => w.Contains(' ') ? $"\"{w}\"" : w)) : Whole(command);
    }

    private static string ProgramOf(JsonElement? command) => Path.GetFileNameWithoutExtension(command.Items().Select(w => Whole(w)).FirstOrDefault() ?? "");

    private static string Searched(JsonElement? search)
    {
        var action = search.Field("action");
        return search.Field("query").Text() ?? action.Field("query").Text()
            ?? (action.Field("queries").Items().Select(q => Whole(q)).ToList() is { Count: > 0 } queries ? string.Join("\n", queries) : Whole(action.Field("url")));
    }

    /// What a tool was given: the command itself, then the rest by name. It can be packed in a text.
    internal static string Asked(JsonElement? input)
    {
        if (input.Text() is ['{', ..] packed && JsonFields.Parse(packed) is { } inside) input = inside;
        if (input is not { ValueKind: JsonValueKind.Object } given) return Whole(input);
        var lines = new List<string>();
        foreach (var value in given.EnumerateObject())
            if (NameOf(value) is var name && name == "command") lines.Insert(0, CommandLine(value.Value)); else lines.Add($"{name}: {Whole(value.Value)}");
        return string.Join("\n", lines);
    }

    /// Only pictures that are in the file itself. Others are named by their path, and may be gone or changed.
    private static IEnumerable<string> Pictures(JsonElement? sent) => (sent.Field("content") ?? sent.Field("output")).Items()
        .Where(p => p.Field("type").Text() == "input_image").Select(p => p.Field("image_url").Text()).OfType<string>().Where(url => url.StartsWith("data:", StringComparison.OrdinalIgnoreCase));

    /// The texts in a list of parts, or a text by itself. The names of the kinds of parts differ, but the text is always in the same place.
    private static IEnumerable<string> Texts(JsonElement? content) =>
        (content is { ValueKind: JsonValueKind.String } text ? [text] : content.Items())
            .Select(p => Whole(p.ValueKind == JsonValueKind.String ? p : p.Field("text"))).Where(t => !string.IsNullOrWhiteSpace(t));

    private static ChatStep New(StepKind kind, string name, string text) => new(kind, null, name, text, default);
    private static ChatStep New(StepKind kind, Func<string> name, string text) => New(kind, "", text).Named(name);

    /// The name can hold half a character too, and then there is no reading it.
    private static string NameOf(JsonProperty value)
    {
        try { return value.Name; }
        catch (InvalidOperationException) { return "?"; }
    }

    /// All of a value, also when it isn't a text or holds half a character.
    internal static string Whole(JsonElement? value)
    {
        if (value is not { } v || v.ValueKind == JsonValueKind.Null) return "";
        if (value.Text() is { } text) return text;
        try { return v.ValueKind == JsonValueKind.String ? v.GetRawText()[1..^1] : v.GetRawText(); }
        catch (InvalidOperationException) { return ""; } // not text at all
    }
}
