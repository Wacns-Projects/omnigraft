using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>What the list and the steps of conversations leave out, for the search for secrets: the records of helper agents, those of a conversation from before it was taken back, and files beside a record.</summary>
internal abstract partial class ChatReader
{
    protected static string OnlyUnlisted => Phrase.Of("Its app doesn’t list this conversation, so it can only be read here.");

    /// Each with the conversation it belongs to, or null when that one is gone. One that can't be looked at is left out: the search comes upon its file by itself, and says so if that fails too.
    public virtual IReadOnlyList<(Chat Record, Chat? Of)> Unlisted(Account home, IReadOnlyList<Chat> listed, CancellationToken cancel)
    {
        var found = new List<(Chat, Chat?)>();
        Crew.ForEachFile(listed, c => c.File, chat =>
        {
            try
            {
                var its = ChatFiles.Helpers(chat, [], cancel);
                lock (found) found.AddRange(its.Select(h => (h, (Chat?)chat)));
            }
            catch (Exception e) when (e is not OperationCanceledException) { }
        }, cancel);
        return found;
    }

    /// Where the conversations of an account are. All that is in there is searched.
    public abstract IEnumerable<SecretRoot> Roots(Account home);
    /// The folders whose files belong to a conversation or helper, unless one further in belongs to another.
    public virtual IEnumerable<string> FoldersOf(Chat chat) => [];

    /// Whether a line can be a piece of a reply, which goes on in the next one. PieceOf then gives its text as it is.
    public virtual bool IsPiece(ReadOnlySpan<byte> line) => false;
    public virtual (StepKind Kind, string Text)? PieceOf(JsonElement line) => null;

    /// The first conversation above it that is in the list. Nothing keeps a damaged record from naming itself.
    protected static Chat? Above(string id, Func<string, string?> parentOf, IReadOnlyDictionary<string, Chat> listed)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var next = id; next is not null && seen.Add(next); next = parentOf(next)) if (listed.TryGetValue(next, out var chat)) return chat;
        return null;
    }

    protected static Dictionary<string, Chat> ById(IReadOnlyList<Chat> listed) => listed.DistinctBy(c => c.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);
}

internal sealed partial class CodexChats
{
    public override IReadOnlyList<(Chat Record, Chat? Of)> Unlisted(Account home, IReadOnlyList<Chat> listed, CancellationToken cancel)
    {
        var (byId, files) = (ById(listed), listed.Select(c => Files.Full(c.File)).ToHashSet(StringComparer.OrdinalIgnoreCase));
        var heads = new List<(Record Record, Head Head)>();
        Crew.ForEachFile(Records(home).Where(r => !files.Contains(Files.Full(r.File.FullName))), r => r.File.FullName, record =>
        {
            cancel.ThrowIfCancellationRequested();
            try { if (HeadOf(record.File.FullName) is { } head) lock (heads) heads.Add((record, head)); }
            catch (Exception e) when (e is not OperationCanceledException) { }
        }, cancel);
        var parents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (record, head) in heads) if (ParentOf(head.Meta) is { } parent) parents[record.Id] = parent;
        // Without the database, the records themselves say most of it.
        try { foreach (var (parent, child) in Edges(TokenRecords.Home(home))) if (parent is not null) parents.TryAdd(child, parent); }
        catch (GraftException) { }

        var found = new List<(Chat, Chat?)>();
        foreach (var same in heads.GroupBy(h => h.Record.Id, StringComparer.OrdinalIgnoreCase))
        {
            var newest = same.MaxBy(h => h.Record.Name, StringComparer.Ordinal).Record;
            foreach (var (record, head) in same)
            {
                // Of the same conversation, from before it was taken back.
                if (byId.TryGetValue(record.Id, out var its))
                    found.Add((its with { File = record.File.FullName, Last = record.File.LastWriteTimeUtc, Size = record.File.Length, Version = record.Name, OnlyRead = OnlyAnotherVersion }, its));
                else if (IsHelper(head.Meta) || parents.ContainsKey(record.Id))
                {
                    var of = Above(record.Id, id => parents.GetValueOrDefault(id), byId);
                    found.Add((new(home, record.Id, record.File.FullName, OneLine(NameOfHelper(head.Meta) ?? ""), Plain(head.Meta.Field("cwd").Text() ?? ""), record.File.LastWriteTimeUtc)
                    {
                        Started = head.At, Size = record.File.Length, OnlyRead = OnlyWithItsChat, Helper = new(record.Id), Version = record == newest ? "" : record.Name,
                    }, of));
                }
            }
        }
        return found;
    }

    public override IEnumerable<SecretRoot> Roots(Account home) => [new(home, Path.Combine(TokenRecords.Home(home), "sessions")), new(home, Path.Combine(TokenRecords.Home(home), "archived_sessions"))];
}

internal sealed partial class AntigravityChats
{
    public override IEnumerable<SecretRoot> Roots(Account home) => Places.Select(p => new SecretRoot(home, Path.Combine(TokenRecords.Home(home), p, "brain")));
    /// The app and its command can both have one.
    public override IEnumerable<string> FoldersOf(Chat chat) => IsId(chat.Id) ? Places.Select(p => Path.Combine(TokenRecords.Home(chat.Home), p, "brain", chat.Id)) : [];

    public override IReadOnlyList<(Chat Record, Chat? Of)> Unlisted(Account home, IReadOnlyList<Chat> listed, CancellationToken cancel)
    {
        var data = TokenRecords.Home(home);
        bool MayRead(string path) => home.IsDefault || !IsLink(path);
        if (!MayRead(Path.GetDirectoryName(data)!) || !MayRead(data)) return [];
        var (byId, found) = (ById(listed), new List<(Chat, Chat?)>());
        var helpers = FromDatabases(data, MayRead).Where(l => l.IsHelper || l.Parent.Length > 0).OrderByDescending(l => l.Last ?? DateTimeOffset.MinValue).DistinctBy(l => l.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(l => l.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var its in helpers.Values.Where(l => !byId.ContainsKey(l.Id)))
        {
            cancel.ThrowIfCancellationRequested();
            // Without a record, it is counted as one that can't be read.
            var (file, _) = Find(data, its, MayRead);
            var about = new FileInfo(file);
            found.Add((new(home, its.Id, file, its.Title.Length > 0 ? its.Title : its.Preview, its.Folder, its.Last ?? about.LastWriteTimeUtc) { Size = about.Exists ? about.Length : 0, OnlyRead = OnlyWithItsChat, Helper = new("", its.Agent) },
                Above(its.Id, id => helpers.GetValueOrDefault(id)?.Parent is { Length: > 0 } parent ? parent : null, byId)));
        }
        return found;
    }
}

internal sealed partial class ClaudeChats
{
    /// The Claude app's own agents work in folders beside their records, which are no conversations.
    public override IEnumerable<SecretRoot> Roots(Account home)
    {
        const string inside = @"\.claude\projects";
        var agents = Path.Combine(home.DataDir ?? Usage.DefaultClaudeData(), "local-agent-mode-sessions");
        return [new(home, Path.Combine(TokenRecords.Home(home), "projects")), new(home, agents, f => f.Contains(inside + @"\", StringComparison.OrdinalIgnoreCase),
            f => f.Contains(inside, StringComparison.OrdinalIgnoreCase) || f.EndsWith(@"\.claude", StringComparison.OrdinalIgnoreCase) || !Path.GetRelativePath(agents, f).Split('\\').Any(p => p.StartsWith("local_", StringComparison.OrdinalIgnoreCase)))];
    }

    /// Long results, what workflows did, and notes, also those of helpers.
    public override IEnumerable<string> FoldersOf(Chat chat) => chat.Helper is null ? [Path.Combine(Path.GetDirectoryName(chat.File)!, Path.GetFileNameWithoutExtension(chat.File))] : [];
}

internal sealed partial class KimiChats
{
    /// All agents of a session have their folder in it, also those that the conversation doesn't name, and those of a session without the file that says what it is about.
    public override IReadOnlyList<(Chat Record, Chat? Of)> Unlisted(Account home, IReadOnlyList<Chat> listed, CancellationToken cancel)
    {
        var found = base.Unlisted(home, listed, cancel).ToList();
        var (byFile, files) = (listed.DistinctBy(c => c.File, StringComparer.OrdinalIgnoreCase).ToDictionary(c => c.File, StringComparer.OrdinalIgnoreCase), found.Select(n => n.Record.File).ToHashSet(StringComparer.OrdinalIgnoreCase));
        foreach (var session in ChatSessions.Folders(home))
        {
            cancel.ThrowIfCancellationRequested();
            var agents = Path.Combine(session.FullName, "agents");
            if (!Directory.Exists(agents) || Files.IsLink(agents)) continue;
            var of = byFile.GetValueOrDefault(Path.Combine(agents, "main", Record));
            foreach (var folder in ChatSessions.Below(new(agents)))
            {
                var file = new FileInfo(Path.Combine(folder.FullName, Record));
                if (!file.Exists || byFile.ContainsKey(file.FullName) || !files.Add(file.FullName)) continue;
                var isMain = folder.Name.Equals("main", StringComparison.OrdinalIgnoreCase);
                found.Add((new(home, isMain ? session.Name : $"{session.Name}/{folder.Name}", file.FullName, "", of?.Folder ?? "", file.LastWriteTimeUtc)
                    { Size = file.Length, OnlyRead = isMain ? OnlyUnlisted : OnlyWithItsChat, Helper = isMain ? null : new(folder.Name) }, of));
            }
        }
        return found;
    }

    public override IEnumerable<SecretRoot> Roots(Account home) => [new(home, Path.Combine(TokenRecords.Home(home), "sessions"))];
    public override IEnumerable<string> FoldersOf(Chat chat)
    {
        var agent = Path.GetDirectoryName(chat.File)!;
        // Never a folder that isn't the session's.
        if (Path.GetFileName(chat.File) != Record || Path.GetFileName(Path.GetDirectoryName(agent)) != "agents") return [];
        return [chat.Helper is null ? Path.GetDirectoryName(Path.GetDirectoryName(agent))! : agent];
    }
}

internal sealed partial class GrokChats
{
    /// The sessions of helper agents, also of those that another one started, and all others that aren't in the list.
    public override IReadOnlyList<(Chat Record, Chat? Of)> Unlisted(Account home, IReadOnlyList<Chat> listed, CancellationToken cancel)
    {
        var (byId, folders, parents, metas) = (ById(listed), ChatSessions.Folders(home), new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase));
        foreach (var folder in folders)
        {
            cancel.ThrowIfCancellationRequested();
            var place = Path.Combine(folder.FullName, "subagents");
            if (!Directory.Exists(place) || Files.IsLink(place)) continue;
            foreach (var its in ChatSessions.Below(new(place)))
                if (AboutOrNull(Path.Combine(its.FullName, "meta.json")) is { } meta && meta.Field("child_session_id").Text() is { } id && parents.TryAdd(id, folder.Name)) metas[id] = meta;
        }
        var found = new List<(Chat, Chat?)>();
        foreach (var folder in folders.Where(f => !byId.ContainsKey(f.Name)))
        {
            cancel.ThrowIfCancellationRequested();
            JsonElement? meta = metas.TryGetValue(folder.Name, out var its) ? its : null;
            var about = AboutOrNull(Path.Combine(folder.FullName, "summary.json"));
            var isHelper = meta is not null || about.Field("session_kind").Text()?.StartsWith("subagent", StringComparison.Ordinal) == true;
            if (ChatOf(home, folder, about, CodexChats.OneLine(meta.Field("description").Text() ?? "")) is { } chat)
                found.Add((chat with { OnlyRead = isHelper ? OnlyWithItsChat : OnlyUnlisted, Helper = isHelper ? new(folder.Name, meta.Field("subagent_type").Text() ?? "") : null }, Above(folder.Name, id => parents.GetValueOrDefault(id), byId)));
        }
        return found;

        // The record is what counts.
        static JsonElement? AboutOrNull(string file)
        {
            try { return ChatSessions.About(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
        }
    }

    public override IEnumerable<SecretRoot> Roots(Account home) => [new(home, Path.Combine(TokenRecords.Home(home), "sessions"))];
    /// The whole output of each command, plans, what was there before a shortening, and files as they were before Grok changed them.
    public override IEnumerable<string> FoldersOf(Chat chat) => Path.GetFileName(chat.File) == "updates.jsonl" ? [Path.GetDirectoryName(chat.File)!] : [];

    public override bool IsPiece(ReadOnlySpan<byte> line) => line.IndexOf("\"agent_message_chunk\""u8) >= 0 || line.IndexOf("\"agent_thought_chunk\""u8) >= 0;
    public override (StepKind Kind, string Text)? PieceOf(JsonElement line)
    {
        var update = (line.Field("params") ?? line).Field("update");
        StepKind? kind = update.Field("sessionUpdate").Text() switch { "agent_message_chunk" => StepKind.Reply, "agent_thought_chunk" => StepKind.Thinking, _ => null };
        return kind is { } its && !IsPicture(update.Field("content")) ? (its, CodexChats.Whole(update.Field("content").Field("text"))) : null;
    }
}
