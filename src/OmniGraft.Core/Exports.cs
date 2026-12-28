using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>Conversations from the file claude.ai or chatgpt.com sends to those who ask for their data. The file is one long line, or a ZIP with it, so each conversation is
/// written to a record of its own in OmniGraft's folder, one message to a line. The file itself is only read.</summary>
public sealed partial class Exports(string root, Action<string>? recycle = null)
{
    private const long LeaveFree = 1L << 30, Largest = 512L << 20;
    private static string NoChats => Phrase.Of("No conversations of claude.ai or ChatGPT were found in this file. Choose the ZIP they sent, or the conversations.json in it.");
    private static string Damaged => Phrase.Of("This file is damaged or wasn't downloaded completely, so nothing of it was opened. Download it again.");
    private readonly Lock gate = new();
    private string Place => Path.Combine(root, "exports");
    private const string Unfinished = ".tmp", Index = "export.json", Chats = "chats";

    private sealed record About(string Name, DateTimeOffset Opened, Provider App = Provider.Claude);

    /// The first line of a record. The app has no part of it.
    internal sealed record Head(string Id, string Title, DateTimeOffset? Started, DateTimeOffset Last);

    /// Each as an account, for the list of conversations alone.
    public IReadOnlyList<Account> All()
    {
        if (!Directory.Exists(Place)) return [];
        var found = new List<(About About, string Folder)>();
        foreach (var folder in Directory.EnumerateDirectories(Place).Where(f => !f.EndsWith(Unfinished)))
            try { if (JsonSerializer.Deserialize<About>(File.ReadAllText(Path.Combine(folder, Index))) is { Name.Length: > 0 } about) found.Add((about, folder)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return found.OrderBy(f => f.About.Opened).Select(f => Of(f.About.App, f.About.Name, f.Folder)).ToList();
    }
    private static Account Of(Provider app, string name, string folder) => new() { Provider = app, Name = name, DataDir = folder, HomeDir = folder, IsExport = true };

    /// Several files can be parts of one export. Says how many conversations there are, and how many couldn't be read.
    public (Account Export, int Count, int Unread) Open(IReadOnlyList<string> files, CancellationToken cancel)
    {
        lock (gate)
        {
            var folder = Path.Combine(Place, Guid.NewGuid().ToString("N")[..12]);
            var made = folder + Unfinished;
            var last = new Dictionary<string, DateTimeOffset>();
            // Left behind when the PC stopped in the middle.
            foreach (var old in Files.Abandoned(Place, Unfinished)) try { Files.DeleteTree(old); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            try
            {
                Directory.CreateDirectory(Path.Combine(made, Chats));
                Files.Compress(made);
                Files.Compress(Path.Combine(made, Chats));
                var (app, unread) = ((Provider?)null, 0);
                foreach (var file in files)
                    EachChat(file, (chat, its) =>
                    {
                        if ((app ??= its) != its) throw new GraftException(Phrase.Of("These are exports of two services. Open those of claude.ai and of ChatGPT one after the other."));
                        try
                        {
                            var (one, current) = its == Provider.ChatGpt ? FromChatGpt(chat) : (chat, null);
                            Save(one, current, Path.Combine(made, Chats), last);
                        }
                        // One of them is no reason to lose the others.
                        catch (Exception e) when (e is InvalidOperationException or JsonException) { unread++; }
                    }, cancel);
                if (last.Count == 0) throw new GraftException(NoChats);
                var name = NameOf(app!.Value, files.Max(File.GetLastWriteTime));
                File.WriteAllText(Path.Combine(made, Index), JsonSerializer.Serialize(new About(name, DateTimeOffset.Now, app!.Value)));
                Directory.Move(made, folder);
                return (Of(app!.Value, name, folder), last.Count, unread);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException or InvalidOperationException)
            {
                throw new GraftException(e is JsonException or InvalidDataException or NotSupportedException or InvalidOperationException ? last.Count > 0 ? Damaged : NoChats : Phrase.Of("The export couldn't be opened.") + " " + e.Message);
            }
            finally { try { Files.DeleteTree(made); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
        }
    }

    /// Puts OmniGraft's records of it into the Recycle Bin. The file it was opened from stays.
    public void Close(Account export)
    {
        lock (gate)
        {
            if (!export.IsExport || !Files.IsInside(export.HomeDir!, Place)) throw new GraftException(Phrase.Of("This is no export."));
            try { if (Directory.Exists(export.HomeDir)) if (recycle is not null) recycle(export.HomeDir); else RecycleBin.Put(export.HomeDir); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { throw new GraftException(Phrase.Of("The export couldn't be removed.") + " " + e.Message); }
        }
    }

    private string NameOf(Provider app, DateTime written)
    {
        var first = $"{ExportedChats.Site(app)} export of {written:yyyy-MM-dd}";
        var (name, used) = (first, All().Select(a => a.Name).ToHashSet());
        for (var i = 2; used.Contains(name); i++) name = $"{first} ({i})";
        return name;
    }

    /// Only these are opened. Others hold addresses and sign-ins.
    [GeneratedRegex(@"^conversations(-\d+)?\.json$", RegexOptions.IgnoreCase)] private static partial Regex Wanted();

    private static void EachChat(string file, Action<JsonElement, Provider> use, CancellationToken cancel)
    {
        using var raw = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (raw.ReadByte() == 'P' && raw.ReadByte() == 'K')
        {
            raw.Position = 0;
            using var zip = new ZipArchive(raw, ZipArchiveMode.Read);
            foreach (var entry in zip.Entries.Where(e => Wanted().IsMatch(e.Name) && !e.FullName.StartsWith("__MACOSX")).OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
                using (var stream = entry.Open()) EachIn(stream, use, cancel);
            return;
        }
        raw.Position = 0;
        try { EachIn(raw, use, cancel); }
        catch (JsonException)
        {
            raw.Position = 0;
            var begin = new byte[4096];
            var text = Encoding.UTF8.GetString(begin, 0, raw.ReadAtLeast(begin, begin.Length, throwOnEndOfStream: false));
            throw text.Contains("\"data_files\"") ? new GraftException(Phrase.Of("This file only lists the downloads. Open its links while you are signed in to claude.ai, then choose the ZIP whose name begins with “conversations”.")) : new InvalidDataException();
        }
    }

    private static void EachIn(Stream stream, Action<JsonElement, Provider> use, CancellationToken cancel)
    {
        using var limited = new Limited(stream);
        // One at a time, because a file can have gigabytes.
        var all = JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(limited, new JsonSerializerOptions { DefaultBufferSize = 1 << 16, MaxDepth = 256 }, cancel).GetAsyncEnumerator(cancel);
        try
        {
            while (all.MoveNextAsync().AsTask().GetAwaiter().GetResult())
            {
                limited.Left = Largest;
                if (all.Current.Field("mapping") is { ValueKind: JsonValueKind.Object }) use(all.Current, Provider.ChatGpt);
                else if (all.Current.Field("chat_messages") is { ValueKind: JsonValueKind.Array }) use(all.Current, Provider.Claude);
            }
        }
        finally { all.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
    }

    /// <summary>Ends a file that was made to fill the memory with one endless conversation.</summary>
    private sealed class Limited(Stream inner) : Stream
    {
        public long Left { get; set; } = Largest;
        private int Count(int read) => (Left -= read) < 0 ? throw new GraftException(Phrase.Of("A conversation in this file is too large to open.")) : read;
        public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default) => Count(await inner.ReadAsync(buffer, cancel).ConfigureAwait(false));
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static void Save(JsonElement chat, string? current, string folder, Dictionary<string, DateTimeOffset> saved)
    {
        var messages = InOrder(chat.Field("chat_messages").Items().ToList(), current);
        if (messages.Count == 0) return;
        var name = chat.Field("uuid").Text() ?? chat.GetRawText();
        // It becomes the name of a file, and could be any text.
        var id = (Guid.TryParse(name, out var its) ? its : new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(name)).AsSpan(0, 16))).ToString();
        var last = chat.Field("updated_at").Date() ?? messages.Max(m => m.Message.Field("created_at").Date()) ?? DateTimeOffset.UnixEpoch;
        // Two files can have the same conversation, and the later one has more of it.
        if (saved.TryGetValue(id, out var before) && before >= last) return;
        var title = chat.Field("name").Text() is { } named && !string.IsNullOrWhiteSpace(named) ? named
            : messages.SelectMany(m => ExportedChats.StepsOf(m.Message)).FirstOrDefault(s => s.Kind == StepKind.Prompt)?.Text ?? "";
        if (!Files.HasRoom(folder, LeaveFree)) throw new GraftException(Phrase.Of("There is too little room on the disk to open this export."));
        using var file = new FileStream(Path.Combine(folder, id + ".jsonl"), FileMode.Create);
        // Without line breaks, because each has a line of its own.
        using var writer = new Utf8JsonWriter(file, new() { MaxDepth = 256, SkipValidation = true });
        Line(() => JsonSerializer.Serialize(writer, new Head(id, ClaudeChats.OneLine(title), chat.Field("created_at").Date(), last)));
        foreach (var (message, after, again) in messages)
            Line(() =>
            {
                writer.WriteStartObject();
                writer.WriteString("after", after);
                writer.WriteBoolean("again", again);
                writer.WritePropertyName("message");
                // As it is in the file, because half a character can't be written anew. A line break in it is never part of a text.
                writer.WriteRawValue(message.GetRawText().Replace('\n', ' ').Replace('\r', ' '), skipInputValidation: true);
                writer.WriteEndObject();
            });
        saved[id] = last;

        void Line(Action write)
        {
            write();
            writer.Flush();
            file.WriteByte((byte)'\n');
            writer.Reset();
        }
    }

    /// Messages with what each was sent after. One that was edited or asked again has the same place as the one before it. The version that was used last
    /// comes last, each with all that followed it. Again says that another one stood in its place.
    internal static List<(JsonElement Message, string After, bool Again)> InOrder(IReadOnlyList<JsonElement> messages, string? current = null)
    {
        var ids = new Dictionary<string, int>();
        for (var i = 0; i < messages.Count; i++) if (messages[i].Field("uuid").Text() is { } id) ids.TryAdd(id, i);
        // Older exports name no place, and then they stand in order.
        if (!messages.Any(m => m.Field("parent_message_uuid") is not null)) return messages.Select(m => (m, "", false)).ToList();
        int ParentOf(int i) => messages[i].Field("parent_message_uuid").Text() is { } parent && ids.TryGetValue(parent, out var at) && at != i ? at : -1;
        var parents = Enumerable.Range(0, messages.Count).Select(ParentOf).ToArray();
        var newest = messages.Select(m => m.Field("created_at").Date() ?? DateTimeOffset.MinValue).ToArray();
        // The version on screen, where the export says which.
        if (current is not null && ids.TryGetValue(current, out var shown)) newest[shown] = DateTimeOffset.MaxValue;
        // How lately each branch was used. The latest goes first, so that each is passed once.
        var passed = new bool[messages.Count];
        foreach (var i in Enumerable.Range(0, messages.Count).OrderByDescending(i => newest[i]).ToList())
            for (var (at, time) = (i, newest[i]); at >= 0 && !passed[at]; at = parents[at]) (newest[at], passed[at]) = (time, true);
        var children = Enumerable.Range(0, messages.Count).ToLookup(i => parents[i]);
        var (found, seen) = (new List<(JsonElement, string, bool)>(), new bool[messages.Count]);
        Walk(-1);
        // Some that name each other hang from nothing, and none is lost.
        for (var i = 0; i < messages.Count; i++) if (!seen[i]) { Add(i, false); Walk(i); }
        return found;

        void Walk(int from)
        {
            var open = new Stack<(int At, bool Again)>();
            Push(from);
            while (open.TryPop(out var next))
            {
                if (seen[next.At]) continue;
                Add(next.At, next.Again);
                Push(next.At);
            }
            void Push(int of)
            {
                var its = children[of].OrderBy(i => newest[i]).ToList();
                for (var i = its.Count - 1; i >= 0; i--) open.Push((its[i], i > 0));
            }
        }
        void Add(int i, bool again) { seen[i] = true; found.Add((messages[i], messages[i].Field("parent_message_uuid").Text() ?? "", again)); }
    }

    internal static IEnumerable<FileInfo> Records(Account export) => new DirectoryInfo(Path.Combine(export.HomeDir!, Chats)) is { Exists: true } folder ? folder.EnumerateFiles("*.jsonl") : [];
}

/// <summary>Reads the records that Exports wrote.</summary>
internal sealed class ExportedChats : ChatReader
{
    /// The one file is read through its list.
    public override IEnumerable<SecretRoot> Roots(Account home) => [];

    internal static string OnlyInTheExport => Phrase.Of("This conversation is from an export, so it can be read here, but not continued.");

    internal static string Site(Provider app) => app == Provider.ChatGpt ? "chatgpt.com" : "claude.ai";

    public override ChatList List(Account account, CancellationToken cancel)
    {
        var (chats, unreadable) = (new List<Chat>(), 0);
        Crew.ForEachFile(Exports.Records(account), f => f.FullName, f =>
        {
            try
            {
                Exports.Head? head = null;
                using var stream = ChatFiles.Open(f.FullName, out _);
                TokenRecords.EachLine(stream, (line, _) => { head = JsonSerializer.Deserialize<Exports.Head>(line.Span); return false; }, cancel);
                if (head is not { Id: not null, Title: not null }) throw new InvalidDataException();
                lock (chats) chats.Add(new(account, head.Id, f.FullName, head.Title, Site(account.Provider), head.Last) { Started = head.Started, Size = f.Length, OnlyRead = OnlyInTheExport });
            }
            catch (Exception e) when (e is not OperationCanceledException) { Interlocked.Increment(ref unreadable); }
        }, cancel);
        return new(chats.OrderByDescending(c => c.Last).ToList(), unreadable);
    }

    public override Func<JsonElement, IEnumerable<ChatStep>> Steps(ChatPart part) => line =>
    {
        if (line.Field("message") is not { } message) return [];
        var steps = StepsOf(message).ToList();
        if (line.Field("after").Text() is { Length: > 0 } after && steps.FindIndex(s => s.Kind == StepKind.Prompt) is >= 0 and var prompt) steps[prompt] = steps[prompt] with { After = after };
        // The person asked for another one, and both are here.
        else if (line.Field("again") is { ValueKind: JsonValueKind.True }) steps.Insert(0, New(StepKind.Note, message, () => Phrase.Of("Another answer to the same prompt"), ""));
        return steps;
    };

    internal static IEnumerable<ChatStep> StepsOf(JsonElement message)
    {
        var said = message.Field("sender").Text() == "human" ? StepKind.Prompt : StepKind.Reply;
        var hasText = false;
        foreach (var part in message.Field("content").Items())
        {
            var (type, text) = (part.Field("type").Text() ?? "", ClaudeChats.Whole(part.Field("text")));
            switch (type)
            {
                case "text" or "voice_note":
                    if (string.IsNullOrWhiteSpace(text)) break;
                    hasText = true;
                    yield return New(said, message, "", text);
                    break;
                case "thinking":
                    if (ClaudeChats.Whole(part.Field("thinking")) is var thought && !string.IsNullOrWhiteSpace(thought)) yield return New(StepKind.Thinking, message, "", thought);
                    break;
                case "tool_use": yield return New(StepKind.Command, message, part.Field("name").Text() ?? "", ClaudeChats.Asked(part.Field("input"))) with { Call = part.Field("id").Text() ?? "" }; break;
                case "tool_result":
                    yield return New(StepKind.Result, message, "", string.Join("\n", ClaudeChats.Blocks(part.Field("content")).Select(ClaudeChats.TextOf).Where(t => t.Length > 0)))
                        with { Call = part.Field("tool_use_id").Text() ?? "", Failed = part.Field("is_error") is { ValueKind: JsonValueKind.True } };
                    break;
                case "token_budget": break;
                case "injected_prompt_block": yield return New(StepKind.Note, message, () => Phrase.Of("Added by the app"), text); break;
                // The format changes, and what isn't known is at least named.
                default: yield return New(StepKind.Note, message, () => Named((part.Field("file_name") ?? part.Field("title")).Text() ?? type), text); break;
            }
        }
        // Old messages have no parts.
        if (!hasText && ClaudeChats.Whole(message.Field("text")) is var whole && !string.IsNullOrWhiteSpace(whole)) yield return New(said, message, "", whole);
        foreach (var added in message.Field("attachments").Items()) yield return New(StepKind.Note, message, () => added.Field("file_name").Text() ?? Phrase.Of("Attachment"), ClaudeChats.Whole(added.Field("extracted_content")));
        foreach (var file in message.Field("files").Items()) yield return New(StepKind.Note, message, () => file.Field("file_name").Text() is { } named ? Phrase.Of($"Not in the export: {named}") : Phrase.Of("Not in the export: a file"), "");
    }

    /// The records of Exports have these in English.
    private static string Named(string title) => title switch
    {
        Exports.HiddenPicture => Phrase.Of("A picture, which OmniGraft doesn’t show"), Exports.Unnamed => Phrase.Of("Something without a name"),
        _ when title.StartsWith(Exports.FileMark, StringComparison.Ordinal) => Phrase.Of($"File: {title[Exports.FileMark.Length..]}"), _ => title,
    };

    private static ChatStep New(StepKind kind, JsonElement message, string name, string text) => new(kind, message.Field("created_at").Date(), name, text, default);
    private static ChatStep New(StepKind kind, JsonElement message, Func<string> name, string text) => New(kind, message, "", text).Named(name);
}
