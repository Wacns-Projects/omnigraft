using System.Buffers;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>The conversations of Claude Code. Its records are internal to it and change between versions, so anything unknown is passed over.</summary>
internal sealed partial class ClaudeChats : ChatReader
{
    internal static string OnlyInTheApp => Phrase.Of("An agent of the Claude app made this conversation, so it can only be continued there.");

    // The newest title and the last message were nearly always within the first of these from the end.
    private const int Usual = 256 << 10, Most = 1 << 20;

    public override ChatList List(Account account, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var files = new List<(string Key, FileInfo File)>();
        Dictionary<string, (string? Title, bool Archived)> listed = [];
        // Going through the folders takes longer than reading the ends of the chats, so it is done side by side.
        Crew.ForEach([.. TokenRecords.Places(account).Select(place => (Action)(() =>
        {
            var here = place.Where(f => IsChat(f.File)).ToList();
            lock (files) files.AddRange(here);
        })), () => listed = InApp(account)], look => look(), cancel);
        var (chats, kept, keptByApp) = (new List<Chat>(), TokenRecords.KeptFor(account), TokenRecords.KeptFor(account, ofApp: true));
        var unreadable = 0;
        Crew.ForEachFile(files, f => f.File.FullName, f =>
        {
            try
            {
                if (Read(account, f.File, f.Key.StartsWith("agents:"), listed) is var (chat, ofApp))
                    lock (chats) chats.Add((ofApp ? keptByApp : kept) is { } days && chat.OnlyRead is null ? chat with { EndsOn = new DateTimeOffset(f.File.LastWriteTimeUtc).AddDays(days) } : chat);
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { } // deleted meanwhile
            catch (Exception) { Interlocked.Increment(ref unreadable); }
        }, cancel);
        // A chat that was copied by hand to another project has the same id there.
        var all = chats.GroupBy(c => c.Key).Select(g => g.MaxBy(c => c.Last)!).OrderByDescending(c => c.Last).Select(c => listed.Count > 0 && !listed.ContainsKey(c.Id) ? c with { MissesInClaude = true } : c).ToList();
        return new(MarkCopies(all, cancel), unreadable);
    }

    /// The names of the messages in a record, as long as it stays the same. Only those that begin alike are read.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long Length, HashSet<string> Messages)> messages = new(StringComparer.OrdinalIgnoreCase);

    /// A conversation that was split off, or resumed without a word, holds nothing that the other one doesn't have.
    private static List<Chat> MarkCopies(List<Chat> chats, CancellationToken cancel)
    {
        var alike = chats.Where(c => c.Begin.Length > 0).GroupBy(c => c.Begin).Where(g => g.Count() > 1).ToList();
        if (alike.Count == 0) return chats;
        Crew.ForEachFile(alike.SelectMany(g => g).Where(c => !messages.TryGetValue(c.File, out var known) || known.Length != c.Size), c => c.File, chat =>
        {
            try
            {
                using var stream = ChatFiles.Open(chat.File, out _);
                var its = new HashSet<string>();
                var isWhole = true;
                // One with a message that has no name, or that can't be read or isn't finished, is never called a copy.
                var end = TokenRecords.EachLine(stream, (line, _) =>
                {
                    if (line.IsEmpty) isWhole = false;
                    else if (Holds(line.Span))
                    {
                        using var parsed = TokenRecords.Parse(line);
                        if (parsed is null) isWhole = false;
                        else if (IsTrue(parsed.RootElement, "isSidechain")) return true;
                        else if (parsed.RootElement.Field("uuid").Text() is { Length: > 0 } id) its.Add(id);
                        else isWhole = false;
                    }
                    return isWhole;
                }, cancel);
                isWhole &= end >= stream.Length;
                messages[chat.File] = (chat.Size, isWhole ? its : []);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }, cancel);
        var copies = new Dictionary<string, string>();
        foreach (var group in alike)
        {
            var its = group.Where(c => messages.TryGetValue(c.File, out var known) && known.Length == c.Size && known.Messages.Count > 0)
                .Select(c => (Chat: c, messages[c.File].Messages)).OrderByDescending(c => c.Messages.Count).ThenByDescending(c => c.Chat.Last).ThenBy(c => c.Chat.Id, StringComparer.Ordinal).ToList();
            for (var i = 1; i < its.Count; i++)
                if (its.Take(i).FirstOrDefault(o => !copies.ContainsKey(o.Chat.Key) && its[i].Messages.IsSubsetOf(o.Messages)) is { Chat: { } whole }) copies[its[i].Chat.Key] = whole.Id;
        }
        return chats.Select(c => copies.TryGetValue(c.Key, out var of) ? c with { CopyOf = of } : c).ToList();
    }

    /// Helper agents are in deeper folders, and files that were set aside have more in their name than the id.
    private static bool IsChat(FileInfo file) => Guid.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), "D", out _)
        && file.Directory?.Parent?.Name.Equals("projects", StringComparison.OrdinalIgnoreCase) == true;

    /// What the Claude app of this account knows about its chats, by their id. It keeps the titles it shows by itself.
    internal static Dictionary<string, (string? Title, bool Archived)> InApp(Account account)
    {
        var found = new Dictionary<string, (string?, bool)>(StringComparer.OrdinalIgnoreCase);
        try { foreach (var (_, id, entry) in Entries(account)) found[id] = (entry.Field("title").Text() is { } title ? AppText.Asked(title) : null, entry.Field("isArchived") is { ValueKind: JsonValueKind.True }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // the records have titles too
        return found;
    }

    /// Whether that is how a record names the Claude app or its agents.
    internal static bool IsApp(string entrypoint) => entrypoint is "claude-desktop" or "claude-desktop-3p" or "local-agent" or "local_agent";

    /// The folders where the app has it.
    internal static readonly string[] Lists = ["claude-code-sessions", "local-agent-mode-sessions"];

    /// The files of that list, each with the id of its chat.
    internal static bool Has(Account account, string id) => Path.Combine(TokenRecords.Home(account), "projects") is var projects && Directory.Exists(projects) && Directory.EnumerateDirectories(projects).Any(p => File.Exists(Path.Combine(p, id + ".jsonl")));

    internal static IEnumerable<(string File, string Id, JsonElement Entry)> Entries(Account account)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var name in Lists)
        {
            var folder = Path.Combine(account.DataDir ?? Usage.DefaultClaudeData(), name);
            if (!Directory.Exists(folder)) continue;
            foreach (var file in Directory.EnumerateFiles(folder, "local_*.json", options))
                if (JsonFields.ReadFile(file) is { } entry && entry.Field("cliSessionId").Text() is { } id) yield return (file, id, entry);
        }
    }

    /// The ids of the chats in the project that begin where this one was shortened, so that they need its record.
    internal IReadOnlyList<string> GoesOnIn(Chat chat)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        return new DirectoryInfo(Path.GetDirectoryName(chat.File)!).EnumerateFiles("*.jsonl", options).Where(f => IsChat(f) && !Files.Same(f.FullName, chat.File)).ToList()
            .Where(f => Beginning(f.FullName) is { IsShortening: true } begin && Before(begin, f.FullName, new(StringComparer.OrdinalIgnoreCase) { f.FullName }) is { } before && Files.Same(before.File, chat.File))
            .Select(f => Path.GetFileNameWithoutExtension(f.Name)).ToList();
    }

    /// The record of a conversation, the same one that the list shows when several folders have it. Its messages say which goes on longest, because
    /// the time of a file also changes when it is copied. Null when there is none.
    internal static string? FileOf(Account account, string id)
    {
        var projects = Path.Combine(TokenRecords.Home(account), "projects");
        var files = Directory.Exists(projects) ? Directory.EnumerateDirectories(projects).Select(p => new FileInfo(Path.Combine(p, id + ".jsonl"))).Where(f => f.Exists).ToList() : [];
        return files.Count < 2 ? files.FirstOrDefault()?.FullName : files.OrderByDescending(f => LastOf(f) ?? DateTimeOffset.MinValue).ThenByDescending(f => f.LastWriteTimeUtc).First().FullName;

        DateTimeOffset? LastOf(FileInfo file)
        {
            try { return Read(account, file, false, [])?.Chat.Last; }
            // The list leaves it out too.
            catch (Exception) { return null; }
        }
    }

    /// Null for a file without a conversation in it, such as one that was only just made.
    private static (Chat Chat, bool OfApp)? Read(Account account, FileInfo file, bool agent, Dictionary<string, (string? Title, bool Archived)> listed)
    {
        using var stream = ChatFiles.Open(file.FullName, out _);
        var id = Path.GetFileNameWithoutExtension(file.Name);
        var known = listed.GetValueOrDefault(id);
        var length = stream.Length;
        var (ends, begin) = (new Ends(file.Directory!.Name), "");
        foreach (var size in new[] { Usual, Most })
        {
            ends = new(file.Directory!.Name);
            var whole = length <= 2 * size;
            Take(0, whole ? length : size, true);
            // The first prompt is only looked for further on when there is no other title.
            var begun = ends.FirstPrompt.Length > 0;
            begin = ends.FirstMessage;
            if (!whole) Take(length - size, size, false);
            if (whole || ends.Last is not null && ends.Matching.Length > 0 && (begun || known.Title is not null || ends.HasTitle)) break;
        }
        void Take(long from, long count, bool isStart)
        {
            // Shared, because a list looks at hundreds of files.
            var bytes = ArrayPool<byte>.Shared.Rent((int)count);
            try
            {
                stream.Seek(from, SeekOrigin.Begin);
                ends.Add(bytes.AsMemory(0, stream.ReadAtLeast(bytes.AsSpan(0, (int)count), (int)count, throwOnEndOfStream: false)), isStart);
            }
            finally { ArrayPool<byte>.Shared.Return(bytes); }
        }

        // One message can be bigger than both ends, such as one with a picture. This is rare, so then all of it is read.
        if (!ends.HasMessage && length > 2 * Most)
        {
            ends = new(file.Directory!.Name);
            stream.Seek(0, SeekOrigin.Begin);
            TokenRecords.EachLine(stream, ends.AddLine, default);
        }
        // Hooks and titles alone are no conversation, but in a big file a message may be too long for any reader.
        if (!ends.HasMessage && ends.FirstPrompt.Length == 0 && (length <= 2 * Most || ends.Folder.Length == 0 && ends.Title.Length == 0))
        {
            stream.Seek(0, SeekOrigin.Begin);
            return stream.ReadByte() is '{' or -1 ? null : throw new InvalidDataException();
        }
        // A chat that the Claude app let go of is treated like any other.
        var ofApp = ends.IsOfApp && !File.Exists(Path.ChangeExtension(file.FullName, ".desktop-released.json"));
        return (new(account, id, file.FullName, OneLine(known.Title is { } title && !string.IsNullOrWhiteSpace(title) ? title : ends.Title), ends.Folder, ends.Last ?? file.LastWriteTimeUtc)
        {
            Started = ends.Started,
            Branch = ends.Branch,
            Archived = known.Archived,
            Begin = begin,
            Size = length,
            OnlyRead = agent ? OnlyInTheApp : null,
        }, ofApp);
    }

    internal static string OneLine(string text)
    {
        const int longest = 200;
        // A prompt can be a whole pasted file.
        var line = string.Join(' ', text[..Math.Min(text.Length, 4000)].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length <= longest) return line;
        return line[..(char.IsHighSurrogate(line[longest - 2]) ? longest - 2 : longest - 1)] + "…";
    }

    /// <summary>What the beginning and the end of a record say about the chat.</summary>
    private sealed class Ends(string directory)
    {
        private string custom = "", ai = "", lastPrompt = "", command = "", relocated = "", first = "", firstApp = "", lastApp = "";

        public DateTimeOffset? Started { get; private set; }
        /// Null when the end holds no message, because one from the beginning can be much older.
        public DateTimeOffset? Last { get; private set; }
        public bool HasMessage { get; private set; }
        /// The name of the first one that was added.
        public string FirstMessage { get; private set; } = "";
        public string Branch { get; private set; } = "";
        public string FirstPrompt { get; private set; } = "";
        /// The folder the chat is kept under. A chat can go through several, and only this one is sure to find it again.
        public string Matching { get; private set; } = "";
        public string Folder => new[] { Matching, relocated, first }.FirstOrDefault(f => f.Length > 0) ?? "";
        public string Title => new[] { custom, ai, lastPrompt, FirstPrompt, command }.FirstOrDefault(t => t.Length > 0) ?? "";

        /// Claude Code asks what began the chat and what went on with it last.
        public bool IsOfApp => new[] { firstApp, lastApp }.Any(IsApp);

        /// Apart from a prompt, which may be any one from the end.
        public bool HasTitle => custom.Length + ai.Length + lastPrompt.Length > 0;

        /// Only finished lines: the app may still be writing the last one, and a part from the middle begins within one.
        public void Add(ReadOnlyMemory<byte> bytes, bool fromStart)
        {
            if (!fromStart) (Last, bytes) = (null, bytes[(bytes.Span.IndexOf((byte)'\n') + 1)..]);
            while (bytes.Span.IndexOf((byte)'\n') is >= 0 and var end)
            {
                AddLine(bytes[..end]);
                bytes = bytes[(end + 1)..];
            }
        }

        public void AddLine(ReadOnlyMemory<byte> line)
        {
            if (IsOfUse(line.Span) && TokenRecords.Parse(line) is { } parsed) using (parsed) Add(parsed.RootElement);
        }

        private bool IsOfUse(ReadOnlySpan<byte> line)
        {
            if (Holds(line) || Matching.Length == 0 && line.IndexOf("\"cwd\""u8) >= 0) return true;
            var start = line[..Math.Min(line.Length, 120)];
            return start.IndexOf("\"custom-title\""u8) >= 0 || start.IndexOf("\"ai-title\""u8) >= 0 || start.IndexOf("\"last-prompt\""u8) >= 0 || start.IndexOf("\"relocated\""u8) >= 0;
        }

        private void Add(JsonElement line)
        {
            var folder = line.Field("cwd").Text() ?? "";
            if (first.Length == 0) first = folder;
            if (line.Field("entrypoint").Text() is { Length: > 0 } app) (firstApp, lastApp) = (firstApp.Length == 0 ? app : firstApp, app);
            if (Matching.Length == 0 && IsKeptIn(folder, directory)) Matching = folder;
            switch (line.Field("type").Text())
            {
                case "custom-title": custom = Tidy(line.Field("customTitle").Text()); return;
                case "ai-title": ai = Tidy(AppText.Asked(line.Field("aiTitle").Text() ?? "")); return;
                case "last-prompt" when line.Field("lastPrompt").Text() is { } last && AppText.Asked(last) is { } prompt: lastPrompt = Tidy(prompt); return;
                case "relocated":
                    relocated = line.Field("relocatedCwd").Text() ?? relocated;
                    if (Matching.Length == 0 && IsKeptIn(relocated, directory)) Matching = relocated;
                    return;
                case "user" or "assistant" when !IsTrue(line, "isSidechain"):
                    if (!HasMessage) FirstMessage = line.Field("uuid").Text() ?? "";
                    HasMessage = true;
                    if (line.Field("timestamp").Date() is { } at) (Started, Last) = (Started ?? at, at);
                    // Claude Code writes HEAD when there is no branch.
                    if (line.Field("gitBranch").Text() is { } branch) Branch = branch == "HEAD" ? "" : branch;
                    break;
                case "attachment": break;
                default: return;
            }
            if (FirstPrompt.Length > 0) return;
            foreach (var (step, _) in StepsOf(line, false))
            {
                if (step.Kind == StepKind.Prompt) { FirstPrompt = Tidy(step.Text); return; }
                if (command.Length == 0 && step.IsTyped) command = Tidy(step.Text);
            }
        }

        private static string Tidy(string? text) => OneLine(text ?? "");
    }

    /// Claude Code names the directory of a project after its folder, with a dash for all but plain letters and digits. A long name is cut and gets more behind it.
    internal static bool IsKeptIn(string folder, string directory)
    {
        const int longest = 200;
        if (folder.Length == 0) return false;
        var name = string.Concat(folder.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-'));
        return name.Length <= longest ? name.Equals(directory, StringComparison.OrdinalIgnoreCase)
            : directory.StartsWith(name[..longest], StringComparison.OrdinalIgnoreCase);
    }

    public override bool MayHoldSteps(ReadOnlySpan<byte> line) => Holds(line);

    /// Bookkeeping begins with its type, and some of it repeats whole messages. In a message the type can come late.
    private static bool Holds(ReadOnlySpan<byte> line)
    {
        var begin = "{\"type\":\""u8;
        if (line.StartsWith(begin) && line[begin.Length..] is var type
            && !type.StartsWith("user\""u8) && !type.StartsWith("assistant\""u8) && !type.StartsWith("attachment\""u8)) return false;
        return line.IndexOf("\"user\""u8) >= 0 || line.IndexOf("\"assistant\""u8) >= 0 || line.IndexOf("\"queued_command\""u8) >= 0;
    }

    public override Func<JsonElement, IEnumerable<ChatStep>> Steps(ChatPart part)
    {
        var helper = IsHelper(part.File);
        return line =>
        {
            if (line.Field("uuid").Text() is { } id && (part.Skip?.Contains(id) == true || !seen.Add(id))) return [];
            var steps = StepsOf(line, helper).Select(s => s.Step).ToList();
            // Pictures can come before the text they were sent with.
            var first = steps.FindIndex(s => s.Kind != StepKind.Picture);
            if (first >= 0 && (steps[first].Kind == StepKind.Prompt || steps[first].IsTyped) && line.Field("type").Text() == "user" && line.Field("parentUuid").Text() is { } after)
                steps[first] = steps[first] with { After = after };
            return steps;
        };
    }

    /// Of all parts of a chat, so that no line comes twice.
    private readonly HashSet<string> seen = [];
    public override IReadOnlySet<string> LineIds => seen;

    /// When Claude Code shortens a chat it can go on in a new file, which begins with the line that says so. The one before has that line too.
    public override IReadOnlyList<ChatPart> Parts(Chat chat)
    {
        const int most = 20;
        seen.Clear();
        var parts = new List<ChatPart> { new(chat.File) };
        if (!Joins || IsHelper(chat.File)) return parts;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { chat.File };
        while (Beginning(parts[0].File) is { IsShortening: true } begin)
        {
            if (parts.Count == most || Before(begin, parts[0].File, used) is not { } before) { parts[0] = parts[0] with { StartsMidway = true }; break; }
            used.Add(before.File);
            parts.Insert(0, new(before.File, End: before.Offset, Skip: begin.Lines));
        }
        return parts;
    }

    private sealed record Start(string Id, bool IsShortening, DateTimeOffset? At, IReadOnlySet<string> Lines);

    /// The first line that has a name, and the names of those after it, among which are the few lines that were copied from the file before.
    private Start? Beginning(string file)
    {
        const int near = 100;
        (string Id, bool IsShortening, DateTimeOffset? At)? first = null;
        var lines = new HashSet<string>();
        Stream stream;
        // Reading it says so again, and a link only asks where it was.
        try { stream = ChatFiles.Open(file, out FileStream _); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        using var open = stream;
        TokenRecords.EachLine(stream, (line, offset) =>
        {
            if (line.IsEmpty || line.Span.IndexOf("\"uuid\""u8) < 0 || TokenRecords.Parse(line) is not { } parsed) return offset < Most;
            using (parsed)
            {
                if (parsed.RootElement.Field("uuid").Text() is not { } id) return offset < Most;
                first ??= (id, parsed.RootElement.Field("subtype").Text() == "compact_boundary", parsed.RootElement.Field("timestamp").Date());
                lines.Add(id);
            }
            return first.Value.IsShortening && lines.Count < near;
        }, Cancel);
        return first is { } begin ? new(begin.Id, begin.IsShortening, begin.At, lines) : null;
    }

    /// The file in the same project that holds the line further on, and where.
    private (string File, long Offset)? Before(Start begin, string file, HashSet<string> used)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        var name = System.Text.Encoding.UTF8.GetBytes($"\"{begin.Id}\"");
        foreach (var other in new DirectoryInfo(Path.GetDirectoryName(file)!).EnumerateFiles("*.jsonl", options).Where(f => IsChat(f) && !used.Contains(f.FullName) && !(f.LastWriteTimeUtc < begin.At?.UtcDateTime.AddMinutes(-1)))
            .OrderBy(f => f.LastWriteTimeUtc).ToList())
        {
            long? found = null;
            var named = false;
            try
            {
                using var stream = ChatFiles.Open(other.FullName, out _);
                TokenRecords.EachLine(stream, (line, offset) =>
                {
                    if (!line.IsEmpty && line.Span.IndexOf(name) >= 0 && TokenRecords.Parse(line) is { } parsed)
                        using (parsed) if (parsed.RootElement.Field("uuid").Text() == begin.Id) { found = offset; return false; }
                    named |= line.Span.IndexOf("\"uuid\""u8) >= 0;
                    return true;
                }, Cancel);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            // One that begins with the same line is another one that went on from there.
            if (found is { } at && named) return (other.FullName, at);
        }
        return null;
    }

    public override IReadOnlyList<Chat> Sharing(Chat chat, IReadOnlySet<string> lines, CancellationToken cancel)
    {
        if (lines.Count == 0 || IsHelper(chat.File)) return [];
        var same = new List<(string Key, FileInfo File)>();
        Crew.ForEachFile(TokenRecords.Files(chat.Home).Where(f => IsChat(f.File) && !Files.Same(f.File.FullName, chat.File)), f => f.File.FullName, f =>
        {
            try { if (FirstMessage(f.File.FullName, cancel) is { } id && lines.Contains(id)) lock (same) same.Add(f); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }, cancel);
        if (same.Count == 0) return [];
        var (listed, chats) = (InApp(chat.Home), new List<Chat>());
        foreach (var f in same)
            try { if (Read(chat.Home, f.File, f.Key.StartsWith("agents:"), listed) is var (other, _)) chats.Add(other); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
        return chats.OrderByDescending(c => c.Last).ToList();
    }

    /// The name of the first message, if it is near the beginning.
    private static string? FirstMessage(string file, CancellationToken cancel)
    {
        string? found = null;
        using var stream = ChatFiles.Open(file, out _);
        TokenRecords.EachLine(stream, (line, offset) =>
        {
            if (!line.IsEmpty && Holds(line.Span) && TokenRecords.Parse(line) is { } parsed)
                using (parsed) if (parsed.RootElement.Field("type").Text() is "user" or "assistant" && !IsTrue(parsed.RootElement, "isSidechain")) found = parsed.RootElement.Field("uuid").Text();
            return found is null && offset < 2 * Most;
        }, cancel);
        return found;
    }

    /// Beside a chat is a folder with its id, and in that one the helpers: the ones it started by themselves, and those of each workflow together.
    private const string Helping = "subagents", HelperName = "agent-", OfWorkflow = "wf_";

    private static bool IsHelper(string file) => Path.GetFileName(file).StartsWith(HelperName, StringComparison.OrdinalIgnoreCase)
        && file.Contains($"{Path.DirectorySeparatorChar}{Helping}{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);

    public override IReadOnlyList<Chat> Helpers(Chat chat, IReadOnlyCollection<string> calls, CancellationToken cancel)
    {
        // Those of an earlier part are beside that one, which can also have some of its own that this chat knows nothing of.
        var found = new List<Chat>();
        Cancel = cancel;
        // Looking for the earlier parts can take reading many files.
        if (calls.Count > 0) foreach (var part in Parts(chat).SkipLast(1)) found.AddRange(HelpersOf(chat with { File = part.File }, cancel).Where(h => calls.Contains(h.Helper!.Call)));
        found.AddRange(HelpersOf(chat, cancel));
        return found.OrderBy(h => h.Last).ThenBy(h => h.File, StringComparer.Ordinal).ToList();
    }

    private static List<Chat> HelpersOf(Chat chat, CancellationToken cancel)
    {
        // All of a conversation are together, also those a helper started.
        var folder = IsHelper(chat.File) ? chat.File[..chat.File.LastIndexOf($"{Path.DirectorySeparatorChar}{Helping}{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)]
            : Path.Combine(Path.GetDirectoryName(chat.File)!, Path.GetFileNameWithoutExtension(chat.File));
        var inside = Path.Combine(folder, Helping);
        if (!Directory.Exists(inside) || Files.IsLink(folder) || Files.IsLink(inside)) return [];
        var (self, workflows, found) = (IsHelper(chat.File) ? IdOf(chat.File) : null, new Dictionary<string, string>(), new List<Chat>());
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in new DirectoryInfo(inside).EnumerateFiles(HelperName + "*.jsonl", options))
        {
            cancel.ThrowIfCancellationRequested();
            var about = About(Path.ChangeExtension(file.FullName, ".meta.json"));
            if (self is not null && about.Field("parentAgentId").Text() != self) continue;
            var run = file.Directory!.Name.StartsWith(OfWorkflow) ? file.Directory.Name : "";
            if (run.Length > 0 && !workflows.ContainsKey(run))
                workflows[run] = (Files.IsLink(Path.Combine(folder, "workflows")) ? null : About(Path.Combine(folder, "workflows", run + ".json"))).Field("workflowName").Text() is { Length: > 0 } name ? OneLine(name) : Phrase.Of("Without a name");
            found.Add(new(chat.Home, $"{Path.GetFileName(folder)}/{Path.GetFileNameWithoutExtension(file.Name)}", file.FullName, OneLine(about.Field("description").Text() ?? ""), chat.Folder, file.LastWriteTimeUtc)
            {
                Size = file.Length, OnlyRead = OnlyWithItsChat,
                Helper = new(run.Length > 0 ? run : about.Field("toolUseId").Text() ?? "", about.Field("agentType").Text() is { } kind and not "workflow-subagent" ? OneLine(kind) : "", run.Length > 0 ? workflows[run] : ""),
            });
        }
        return found;

        // Never through a link, as with the folders.
        static JsonElement? About(string file) => new FileInfo(file) is { Exists: true } info && !info.Attributes.HasFlag(FileAttributes.ReparsePoint) ? JsonFields.ReadFile(file) : null;
        static string IdOf(string file) => Path.GetFileNameWithoutExtension(file)[HelperName.Length..];
    }

    public override bool MayHoldSize(ReadOnlySpan<byte> line) => line.IndexOf("\"usage\""u8) >= 0 && line.IndexOf("\"assistant\""u8) >= 0;

    public override ReplySize? SizeOf(JsonElement line, ChatPart part)
    {
        var message = line.Field("message");
        if (line.Field("type").Text() != "assistant" || IsTrue(line, "isSidechain") && !IsHelper(part.File)
            || message.Field("usage") is not { } usage || message.Field("model").Text() is not { } model || model.StartsWith('<')) return null;
        // When it asked several times for one reply, the counts beside them are the sum of all.
        var last = usage.Field("iterations").Items().Select(i => (JsonElement?)i).LastOrDefault(i => i.Field("type").Text() == "message") ?? usage;
        var sent = TokenRecords.Count(last, "input_tokens") + TokenRecords.Count(last, "cache_read_input_tokens") + TokenRecords.Count(last, "cache_creation_input_tokens");
        return sent == 0 ? null : new(message.Field("id").Text() ?? line.Field("uuid").Text() ?? "", sent, TokenRecords.Count(last, "output_tokens"), WindowOf(model));
    }

    /// How much fits in Claude Code by default. The record doesn't say it, nor that a person made it smaller. From code.claude.com/docs/en/model-config and
    /// platform.claude.com/docs/en/models/overview, read on 23 December 2026. Opus 4.6 and Sonnet 4.6 come in two sizes that look the same here.
    internal static long? WindowOf(string model) => WithoutDate().Replace(model, "") switch
    {
        "claude-fable-5" or "claude-fable-5-1" or "claude-fable-5-2" or "claude-mythos-5" or "claude-mythos-5-1" or "claude-mythos-5-2"
            or "claude-opus-4-7" or "claude-opus-4-8" or "claude-opus-5" or "claude-opus-5-5" or "claude-opus-5-6"
            or "claude-sonnet-5" or "claude-sonnet-5-5" or "claude-sonnet-5-6" or "claude-haiku-5-5" => 1_000_000,
        "claude-opus-4" or "claude-opus-4-1" or "claude-opus-4-5" or "claude-sonnet-4" or "claude-sonnet-4-5" or "claude-haiku-4-5" => 200_000,
        _ => null,
    };

    [System.Text.RegularExpressions.GeneratedRegex(@"-20\d{6}\z")]
    private static partial System.Text.RegularExpressions.Regex WithoutDate();

    public override byte[]? Picture(JsonElement line, int part) =>
        // Only asked for a step that is shown.
        StepsOf(line, true).Skip(part).Select(s => s.Image).FirstOrDefault() is { ValueKind: JsonValueKind.Object } source
            && source.Field("data") is { ValueKind: JsonValueKind.String } data && data.TryGetBytesFromBase64(out var bytes) ? bytes : null;

    private static string TypedCommand => ChatStep.Typed;

    /// The steps of a line in their order, and where the data of a picture is. It looks at nothing but this line, so that a step keeps its number.
    private static IEnumerable<(ChatStep Step, JsonElement? Image)> StepsOf(JsonElement line, bool helper)
    {
        // Older versions kept the work of helpers in the chat itself.
        if (!helper && IsTrue(line, "isSidechain")) return [];
        var at = line.Field("timestamp").Date();
        var message = line.Field("message");
        try
        {
            switch (line.Field("type").Text())
            {
                case "user": return Said(line, message.Field("content"), at, line.Field("origin") is null).ToList();
                case "assistant":
                    var failed = IsTrue(line, "isApiErrorMessage");
                    return Answered(message, at).Select(a => failed && a.Item1.Kind == StepKind.Note ? (a.Item1 with { Failed = true }, a.Item2) : a).ToList();
                // Sent while Claude was at work. Most of these are notices of background tasks.
                case "attachment" when line.Field("attachment") is { } sent && sent.Field("type").Text() == "queued_command": return Said(sent, sent.Field("prompt"), at, false).ToList();
                default: return [];
            }
        }
        catch (InvalidOperationException) { return []; } // a name in it holds half a character, and the other lines are still good
    }

    /// What was sent to Claude, by the person or by the app. A line or an attachment says by itself who sent it.
    private static IEnumerable<(ChatStep, JsonElement?)> Said(JsonElement from, JsonElement? content, DateTimeOffset? at, bool byPerson)
    {
        var sender = from.Field("origin").Field("kind").Text();
        byPerson = (byPerson || sender == "human") && !IsTrue(from, "isMeta");
        var summary = IsTrue(from, "isCompactSummary");
        foreach (var part in Blocks(content))
        {
            switch (part.ValueKind == JsonValueKind.String ? "text" : part.Field("type").Text())
            {
                case "text":
                    var text = Whole(part.ValueKind == JsonValueKind.String ? part : part.Field("text"));
                    if (string.IsNullOrWhiteSpace(text)) break;
                    if (summary) yield return (New(StepKind.Note, at, () => ChatStep.Shortened, text), null);
                    else if (AppText.Command(text) is { } command) yield return (New(StepKind.Note, at, () => TypedCommand, command), null);
                    else if (byPerson && AppText.Woken(text) is { } woken)
                    {
                        yield return (New(StepKind.Prompt, at, "", woken.Asked), null);
                        yield return (New(StepKind.Note, at, () => NameOf(text, sender), woken.Around), null);
                    }
                    else if (byPerson && !AppText.IsFromApp(text)) yield return (New(StepKind.Prompt, at, "", text), null);
                    else yield return (New(StepKind.Note, at, () => NameOf(text, sender), text), null);
                    break;
                default:
                    foreach (var step in Other(part, at)) yield return step;
                    break;
            }
        }
    }

    private static string NameOf(string text, string? sender) =>
        text.TrimStart().StartsWith(AppText.Interrupted) ? Phrase.Of("Interrupted", "a step")
        : sender switch { "task-notification" => Phrase.Of("Background task"), "peer" or "coordinator" => Phrase.Of("Message from another agent"), _ => Phrase.Of("Added by the app") };

    private static IEnumerable<(ChatStep, JsonElement?)> Answered(JsonElement? message, DateTimeOffset? at)
    {
        // Such as that a limit was reached. No model wrote it.
        var byApp = message.Field("model").Text() == "<synthetic>";
        foreach (var part in Blocks(message.Field("content")))
        {
            switch (part.ValueKind == JsonValueKind.String ? "text" : part.Field("type").Text())
            {
                case "text":
                    var text = Whole(part.ValueKind == JsonValueKind.String ? part : part.Field("text"));
                    if (!string.IsNullOrWhiteSpace(text)) yield return (byApp ? New(StepKind.Note, at, () => Phrase.Of("Added by the app"), text) : New(StepKind.Reply, at, "", text), null);
                    break;
                // Most thoughts are saved without their text.
                case "thinking":
                    var thought = Whole(part.Field("thinking"));
                    if (!string.IsNullOrWhiteSpace(thought)) yield return (New(StepKind.Thinking, at, "", thought), null);
                    break;
                case "tool_use" or "server_tool_use" or "mcp_tool_use":
                    var (name, input, call) = (part.Field("name").Text() ?? "", part.Field("input"), part.Field("id").Text() ?? "");
                    var step = name is "Edit" or "MultiEdit" or "Write" or "NotebookEdit"
                        ? New(StepKind.Change, at, (input.Field("file_path") ?? input.Field("notebook_path")).Text() ?? "", Changed(input))
                        : New(StepKind.Command, at, name, Asked(input));
                    yield return (step with { Call = call }, null);
                    break;
                default:
                    foreach (var other in Other(part, at)) yield return other;
                    break;
            }
        }
    }

    /// Results, pictures and documents. A picture in a result is a step of its own.
    private static IEnumerable<(ChatStep, JsonElement?)> Other(JsonElement part, DateTimeOffset? at)
    {
        if (part.Field("tool_use_id").Text() is { } call)
        {
            var content = part.Field("content");
            // An answer from Anthropic's own tools can be one object.
            var inside = content is { ValueKind: JsonValueKind.Object } one ? [one] : Blocks(content).ToList();
            var text = string.Join("\n", inside.Select(TextOf).Where(t => t.Length > 0));
            var failed = IsTrue(part, "is_error") || inside.Any(i => i.Field("error_code") is not null);
            yield return (New(StepKind.Result, at, "", text) with { Call = call, Failed = failed }, null);
            foreach (var step in inside.Where(i => i.Field("type").Text() is "image" or "document").SelectMany(i => Other(i, at))) yield return step;
        }
        else if (part.Field("type").Text() == "image") yield return (New(StepKind.Picture, at, "", ""), part.Field("source"));
        else if (part.Field("type").Text() == "document")
        {
            var source = part.Field("source");
            yield return (New(StepKind.Note, at, () => part.Field("title").Text() ?? Phrase.Of("Document", "a step"), source.Field("type").Text() == "text" ? Whole(source.Field("data")) : ""), null);
        }
    }

    internal static string TextOf(JsonElement part) =>
        part.ValueKind == JsonValueKind.String ? Whole(part)
        : part.Field("text") is { } text ? Whole(text)
        : string.Join("\n", new[] { "tool_name", "title", "url", "error_code" }.Select(n => part.Field("type").Text() == "document" ? "" : Whole(part.Field(n))).Where(t => t.Length > 0));

    /// What a tool was given: the command itself, then the rest by name.
    internal static string Asked(JsonElement? input)
    {
        if (input is not { ValueKind: JsonValueKind.Object } given) return Whole(input);
        var lines = new List<string>();
        foreach (var value in given.EnumerateObject())
            if (value.NameEquals("command")) lines.Insert(0, Whole(value.Value)); else lines.Add($"{value.Name}: {Whole(value.Value)}");
        return string.Join("\n", lines);
    }

    /// The old lines and the new ones, marked as in a patch.
    private static string Changed(JsonElement? input)
    {
        var lines = new List<string>();
        foreach (var edit in input.Field("edits") is { ValueKind: JsonValueKind.Array } edits ? edits.EnumerateArray().Select(e => (JsonElement?)e) : [input])
        {
            Mark("- ", edit.Field("old_string"));
            Mark("+ ", edit.Field("new_string") ?? edit.Field("content") ?? edit.Field("new_source"));
        }
        return string.Join("\n", lines);

        void Mark(string sign, JsonElement? value)
        {
            var text = Whole(value);
            if (text.EndsWith('\n')) text = text[..^1];
            if (text.Length > 0) lines.Add(sign + text.Replace("\n", "\n" + sign));
        }
    }

    private static ChatStep New(StepKind kind, DateTimeOffset? at, string name, string text) => new(kind, at, name, text, default);
    private static ChatStep New(StepKind kind, DateTimeOffset? at, Func<string> name, string text) => New(kind, at, "", text).Named(name);

    /// The content of a message is a text or a list of parts.
    internal static IEnumerable<JsonElement> Blocks(JsonElement? content) => content is { ValueKind: JsonValueKind.String } text ? [text] : content.Items();

    private static bool IsTrue(JsonElement parent, string name) => parent.Field(name) is { ValueKind: JsonValueKind.True };

    /// All of a value, also when it isn't a text or holds half a character.
    internal static string Whole(JsonElement? value)
    {
        if (value is not { } v || v.ValueKind == JsonValueKind.Null) return "";
        if (value.Text() is { } text) return text;
        try { return v.ValueKind == JsonValueKind.String ? v.GetRawText()[1..^1] : v.GetRawText(); }
        catch (InvalidOperationException) { return ""; } // not text at all
    }
}
