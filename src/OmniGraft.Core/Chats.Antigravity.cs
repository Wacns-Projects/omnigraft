using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>The conversations of Antigravity. Its command keeps the text of each in a folder of its own, and a database lists them
/// all. The app has the same database again, with the same chats in it.</summary>
internal sealed partial class AntigravityChats : ChatReader
{
    private static readonly string[] Places = ["antigravity-cli", "antigravity"];

    // The second is the same with long texts shortened, and says so where it was.
    private static readonly string[] Transcripts = ["transcript_full.jsonl", "transcript.jsonl"];

    private sealed record Listed(string Id, string Title, string Preview, string Folder, DateTimeOffset? Last, string Place, bool IsHelper)
    {
        public string Parent { get; init; } = "";
        public string Agent { get; init; } = "";
    }

    public override ChatList List(Account account, CancellationToken cancel) =>
        List(account, account.HomeDir ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), cancel);

    internal static ChatList List(Account account, string home, CancellationToken cancel)
    {
        var data = Path.Combine(home, ".gemini");
        // Never through a link, which could lead into another account. The usual account's own folder may have been moved with one.
        bool MayRead(string path) => account.IsDefault || !IsLink(path);
        if (!MayRead(home) || !MayRead(data)) return new([]);

        var listed = new List<Listed>();
        foreach (var place in Places.Where(p => MayRead(Path.Combine(data, p))))
        {
            cancel.ThrowIfCancellationRequested();
            var database = Path.Combine(data, place, "conversation_summaries.db");
            try
            {
                if (MayRead(database)) { listed.AddRange(FromDatabase(database, place)); continue; }
            }
            catch (IOException) { } // missing, broken or of another version
            listed.AddRange(FromFolders(Path.Combine(data, place, "brain"), place, MayRead));
        }

        var chats = new List<Chat>();
        var unreadable = 0;
        // The newest first, as the other database can still have an older title or folder.
        foreach (var same in listed.OrderByDescending(l => l.Last ?? DateTimeOffset.MinValue).GroupBy(l => l.Id, StringComparer.OrdinalIgnoreCase))
        {
            cancel.ThrowIfCancellationRequested();
            if (same.Any(l => l.IsHelper)) continue;
            var newest = same.First();
            var (file, found) = Find(data, newest, MayRead);
            var (title, started, size) = (same.Select(l => l.Title).Concat(same.Select(l => l.Preview)).FirstOrDefault(t => t.Length > 0) ?? "", (DateTimeOffset?)null, 0L);
            var last = newest.Last;
            try
            {
                if (found)
                {
                    (started, var prompt) = Beginning(file, title.Length == 0, cancel);
                    if (title.Length == 0) title = OneLine(prompt);
                    size = new FileInfo(file).Length;
                }
                if (last is null && Path.Exists(file)) last = File.GetLastWriteTimeUtc(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { unreadable++; }
            chats.Add(new(account, newest.Id, file, title, same.Select(l => l.Folder).FirstOrDefault(f => f.Length > 0) ?? "", last ?? DateTimeOffset.UnixEpoch) { Started = started, Size = size });
        }
        return new(chats.OrderByDescending(c => c.Last).ToList(), unreadable);
    }

    /// Those of the conversation and of its helpers, as far as the lists name them. Nothing says which step started one.
    public override IReadOnlyList<Chat> Helpers(Chat chat, IReadOnlyCollection<string> calls, CancellationToken cancel)
    {
        var data = TokenRecords.Home(chat.Home);
        bool MayRead(string path) => chat.Home.IsDefault || !IsLink(path);
        if (!MayRead(Path.GetDirectoryName(data)!) || !MayRead(data)) return [];
        var all = FromDatabases(data, MayRead).Where(l => l.Parent.Length > 0).OrderByDescending(l => l.Last ?? DateTimeOffset.MinValue).DistinctBy(l => l.Id, StringComparer.OrdinalIgnoreCase)
            .ToLookup(l => l.Parent, StringComparer.OrdinalIgnoreCase);
        var (found, seen, left) = (new List<Chat>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase) { chat.Id }, new Queue<string>([chat.Id]));
        while (left.TryDequeue(out var parent))
            foreach (var its in all[parent].Where(l => seen.Add(l.Id)))
            {
                cancel.ThrowIfCancellationRequested();
                left.Enqueue(its.Id);
                var (file, exists) = Find(data, its, MayRead);
                if (!exists) continue;
                var about = new FileInfo(file);
                found.Add(new(chat.Home, its.Id, file, its.Title.Length > 0 ? its.Title : its.Preview, its.Folder.Length > 0 ? its.Folder : chat.Folder, its.Last ?? about.LastWriteTimeUtc)
                    { Size = about.Exists ? about.Length : 0, OnlyRead = OnlyWithItsChat, Helper = new("", its.Agent) });
            }
        return found.OrderBy(h => h.Last).ThenBy(h => h.Id, StringComparer.Ordinal).ToList();
    }

    /// The record of every chat, also of helpers, by the id of the chat. The app and its command can have the same one, which counts once.
    internal static IEnumerable<(string Id, FileInfo File)> Records(Account account)
    {
        var data = TokenRecords.Home(account);
        bool MayRead(string path) => account.IsDefault || !IsLink(path);
        if (!MayRead(Path.GetDirectoryName(data)!) || !MayRead(data)) return [];
        // The lists first, because they can name a folder that isn't looked through.
        return FromDatabases(data, MayRead).Concat(Places.Where(p => MayRead(Path.Combine(data, p))).SelectMany(p => FromFolders(Path.Combine(data, p, "brain"), p, MayRead)))
            .DistinctBy(l => l.Id, StringComparer.OrdinalIgnoreCase).Select(l => (l.Id.ToLowerInvariant(), Record: Find(data, l, MayRead)))
            .Where(r => r.Record.Found).Select(r => (r.Item1, new FileInfo(r.Record.File)));
    }

    /// The folder each chat was opened with, by its id. Without the lists, or for a chat that isn't in one yet, there is none.
    internal static Dictionary<string, string> Folders(Account account)
    {
        var data = TokenRecords.Home(account);
        bool MayRead(string path) => account.IsDefault || !IsLink(path);
        var folders = new Dictionary<string, string>();
        if (!MayRead(Path.GetDirectoryName(data)!) || !MayRead(data)) return folders;
        foreach (var chat in FromDatabases(data, MayRead).Where(l => l.Folder.Length > 0).OrderByDescending(l => l.Last ?? DateTimeOffset.MinValue)) folders.TryAdd(chat.Id.ToLowerInvariant(), chat.Folder);
        return folders;
    }

    private static List<Listed> FromDatabases(string data, Func<string, bool> mayRead)
    {
        var listed = new List<Listed>();
        foreach (var place in Places.Where(p => mayRead(Path.Combine(data, p)) && mayRead(Path.Combine(data, p, "conversation_summaries.db"))))
            try { listed.AddRange(FromDatabase(Path.Combine(data, place, "conversation_summaries.db"), place)); }
            catch (IOException) { }
        return listed;
    }

    private static List<Listed> FromDatabase(string file, string place)
    {
        const string table = "conversation_summaries";
        using var database = Sqlite.Open(file);
        // Older and newer versions may lack some of these.
        string Column(string name) => database.HasColumn(table, name) ? name : "NULL";
        var columns = new[] { "title", "preview", "workspace_uris", "last_modified_time", "app_data_dir", "nesting_depth", "parent_conversation_id", "agent_name" }.Select(Column);
        return database.Read($"SELECT conversation_id, {string.Join(", ", columns)} FROM {table}", row => new Listed(row.Text(0) ?? "", OneLine(row.Text(1) ?? ""), OneLine(row.Text(2) ?? ""),
            FolderOf(row.Text(3) ?? ""), When(row.Text(4)), PlaceOf(row.Text(5)) ?? place, row.Number(6) > 0) { Parent = row.Text(7) ?? "", Agent = OneLine(row.Text(8) ?? "") }).Where(l => l.Id.Length > 0).ToList();
    }

    private static List<Listed> FromFolders(string brain, string place, Func<string, bool> mayRead)
    {
        try
        {
            if (!Directory.Exists(brain) || !mayRead(brain)) return [];
            // Agents keep other things there too.
            return Directory.EnumerateDirectories(brain, "*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                .Select(f => Path.GetFileName(f)).Where(IsId).Select(id => new Listed(id, "", "", "", null, place, false)).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// The record of a chat, or its folder when there is none. The app's list names chats that the command keeps.
    private static (string File, bool Found) Find(string data, Listed chat, Func<string, bool> mayRead)
    {
        // The id becomes part of a path, so it has to be a plain one.
        if (!IsId(chat.Id)) return (Path.Combine(data, chat.Place), false);
        var folders = Places.Prepend(chat.Place).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(p => mayRead(Path.Combine(data, p)) && mayRead(Path.Combine(data, p, "brain")))
            .Select(p => Path.Combine(data, p, "brain", chat.Id)).ToList();
        foreach (var name in Transcripts)
            foreach (var folder in folders)
            {
                var inside = Path.Combine(folder, ".system_generated");
                var file = Path.Combine(inside, "logs", name);
                if (File.Exists(file) && !new[] { folder, inside, Path.Combine(inside, "logs"), file }.Any(IsLink)) return (file, true);
            }
        return (folders.FirstOrDefault(Directory.Exists) ?? Path.Combine(data, chat.Place, "brain", chat.Id), false);
    }

    /// When the chat began, and the first prompt if it is asked for.
    private static (DateTimeOffset? Started, string Prompt) Beginning(string file, bool withPrompt, CancellationToken cancel)
    {
        DateTimeOffset? started = null;
        var prompt = "";
        using var stream = ChatFiles.Open(file, out _);
        TokenRecords.EachLine(stream, (line, _) =>
        {
            if (line.IsEmpty || TokenRecords.Parse(line) is not { } parsed) return true;
            using (parsed)
            {
                started ??= parsed.RootElement.Field("created_at").Date();
                if (prompt.Length == 0) prompt = StepsOf(parsed.RootElement).FirstOrDefault(s => s.Step.Kind == StepKind.Prompt).Step?.Text ?? "";
            }
            return started is null || withPrompt && prompt.Length == 0;
        }, cancel);
        return (started, prompt);
    }

    private static bool IsId(string id) => Guid.TryParseExact(id, "D", out _);

    /// The folder that keeps the chat, which is one beside the database.
    private static string? PlaceOf(string? folder) =>
        folder is not null && Path.GetFileName(folder.TrimEnd('/', '\\')) is var name && name.StartsWith("antigravity", StringComparison.OrdinalIgnoreCase)
            && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ? name : null;

    private static bool IsLink(string path) => new FileInfo(path).Attributes is var attributes && (int)attributes != -1 && attributes.HasFlag(FileAttributes.ReparsePoint);

    private static DateTimeOffset? When(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var time) && time.Year > 1970 ? time : null;

    /// The first of the folders a chat was opened with, which are saved as a list of addresses.
    private static string FolderOf(string addresses) =>
        JsonFields.Parse(addresses) is { } list ? ((JsonElement?)list).Items().Select(a => PathOf(((JsonElement?)a).Text())).FirstOrDefault(p => p is not null) ?? "" : "";

    /// A folder or file on a drive of this PC. By hand, because Uri takes a # in a name for the end of the path.
    private static string? PathOf(string? address)
    {
        const string scheme = "file:///";
        if (address?.StartsWith(scheme, StringComparison.OrdinalIgnoreCase) != true) return null;
        var path = Uri.UnescapeDataString(address[scheme.Length..]).Replace('/', '\\');
        return path.Length > 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\' ? Path.TrimEndingDirectorySeparator(path) : null;
    }

    private static string OneLine(string text)
    {
        const int longest = 200;
        var line = string.Join(' ', text[..Math.Min(text.Length, 4000)].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length <= longest) return line;
        return line[..(char.IsHighSurrogate(line[longest - 2]) ? longest - 2 : longest - 1)] + "…";
    }

    /// A chat without a record has nothing to read.
    public override IReadOnlyList<ChatPart> Parts(Chat chat) => chat.File.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) ? base.Parts(chat) : [];

    public override Func<JsonElement, IEnumerable<ChatStep>> Steps(ChatPart part) => line => StepsOf(line).Select(s => s.Step);

    public override bool MayHoldSize(ReadOnlySpan<byte> line) => line.IndexOf("\"input_tokens\""u8) >= 0;

    /// Not of the request with which it shortens a chat, which is none of its replies. How much fits isn't in the record.
    public override ReplySize? SizeOf(JsonElement line, ChatPart part) =>
        line.Field("type").Text() == "PLANNER_RESPONSE" && TokenRecords.Count(line, "input_tokens") + TokenRecords.Count(line, "cache_read_tokens") is > 0 and var sent
            ? new($"{line.Field("step_index").Number()}", sent, TokenRecords.Count(line, "output_tokens")) : null;

    public override byte[]? Picture(JsonElement line, int part)
    {
        const long largest = 64 << 20;
        if (StepsOf(line).Skip(part).Select(s => s.Picture).FirstOrDefault() is not { } picture) return null;
        try
        {
            var file = Path.GetFullPath(picture);
            if (!IsPictureOfAChat(file)) return null;
            using var stream = ChatFiles.Open(file, out _);
            if (stream.Length > largest) return null;
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    /// Only what Antigravity itself puts beside a record, whatever else the record may name: brain\id\.system_generated\logs\media.
    private static bool IsPictureOfAChat(string file)
    {
        if (Path.GetExtension(file).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp")) return false;
        var parts = file.Split('\\');
        if (parts is not [.., var brain, var id, var inside, var logs, var media, _] || !IsId(id)
            || !new[] { (brain, "brain"), (inside, ".system_generated"), (logs, "logs"), (media, "media") }.All(p => p.Item1.Equals(p.Item2, StringComparison.OrdinalIgnoreCase))) return false;
        // Nor through a link in the chat's folder.
        return !Enumerable.Range(0, 5).Any(up => IsLink(string.Join('\\', parts[..^up])));
    }

    /// The steps of a line in their order, and the file of a picture. It looks at nothing but this line, so that a step keeps its number.
    private static IEnumerable<(ChatStep Step, string? Picture)> StepsOf(JsonElement line)
    {
        var at = line.Field("created_at").Date();
        var number = line.Field("step_index").Number();
        var (content, error) = (Whole(line.Field("content")), Whole(line.Field("error")));
        var failed = line.Field("status").Text() == "ERROR" || error.Length > 0;
        // Nearly always a part of the text already.
        if (error.Length > 0 && !content.Contains(error)) content = content.Length == 0 ? error : $"{content}\n{error}";
        ChatStep New(StepKind kind, string name, string text) => new(kind, at, name, text, default);

        switch (line.Field("type").Text())
        {
            case null: yield break;
            case "USER_INPUT":
                if (Asked(content) is { Length: > 0 } prompt) yield return (New(StepKind.Prompt, "", prompt), null);
                break;
            case "PLANNER_RESPONSE":
                var thought = Whole(line.Field("thinking"));
                if (!string.IsNullOrWhiteSpace(thought)) yield return (New(StepKind.Thinking, "", thought), null);
                if (!string.IsNullOrWhiteSpace(content)) yield return (New(StepKind.Reply, "", content) with { Failed = failed }, null);
                // The results have no id. They are the next steps, one for each command and in the same order.
                var next = number;
                foreach (var call in line.Field("tool_calls").Items()) yield return (Command(call) with { Call = $"{++next}" }, null);
                break;
            case "GENERIC":
                var result = WithoutTimes(content);
                var status = line.Field("status").Text();
                failed |= status is "CANCELED" or "CANCELLED" or "INTERRUPTED";
                yield return (New(StepKind.Result, "", result) with
                {
                    Call = $"{number}", Failed = failed || EndedBadly(result), GoesOn = !failed && status is not (null or "DONE"),
                    DoneAt = When(Completed().Matches(Times().Match(content).Value).LastOrDefault()?.Groups[1].Value) is { } done && !(done < at) ? done : null,
                }, null);
                break;
            case var type:
                if (!string.IsNullOrWhiteSpace(content)) yield return (New(StepKind.Note, "", content).Named(() => type == "CHECKPOINT" ? ChatStep.Shortened : Phrase.Of("Added by the app")) with { Failed = failed }, null);
                break;
        }
        foreach (var media in line.Field("media").Items())
            if (media.Field("mime_type").Text()?.StartsWith("image/") == true) yield return (New(StepKind.Picture, "", ""), PathOf(media.Field("uri").Text()));

        ChatStep Command(JsonElement call)
        {
            var (name, given) = (call.Field("name").Text() ?? "", call.Field("args"));
            // Told by what it was given, because the names of the tools change between versions.
            if (given.Field("Path").Text() is { } file && (given.Field("Replacement") ?? given.Field("Content")) is { } text)
                return New(StepKind.Change, file, string.Join("\n", new[] { Marked("- ", Whole(given.Field("Target"))), Marked("+ ", Whole(text)) }.Where(t => t.Length > 0)));
            return New(StepKind.Command, name, Given(given));
        }
    }

    /// Only what the person typed. The app puts it between tags and adds notes about the open files and the settings.
    private static string Asked(string content)
    {
        const string begin = "<USER_REQUEST>", end = "</USER_REQUEST>";
        if (content.IndexOf(begin, StringComparison.Ordinal) is not (>= 0 and var from)) return content.Trim();
        from += begin.Length;
        // The last one, as a prompt can be about these tags.
        var to = content.LastIndexOf(end, StringComparison.Ordinal);
        return (to >= from ? content[from..to] : content[from..]).Trim();
    }

    /// Each result begins with when it was made and finished, many of them twice. When the output was too long, a notice
    /// comes first, and the second time is after it.
    private static string WithoutTimes(string content) => Times().Replace(content, "$1");

    private const string Time = @"Created At: \d{4}-[^\n]*(?:\n|\z)(?:Completed At: \d{4}-[^\n]*(?:\n|\z))?", Notice = @"The tool's output was truncated[^\n]*\n\n[^\n]*\n";

    [GeneratedRegex($@"\A(?:{Time}){{0,2}}({Notice})?(?(1)(?:{Time})?)")]
    private static partial Regex Times();

    [GeneratedRegex(@"^Completed At: ([^\n]*)", RegexOptions.Multiline)]
    private static partial Regex Completed();

    /// The step itself counts as done then.
    private static bool EndedBadly(string result) => Ending().IsMatch(result);

    [GeneratedRegex($@"\A(?:{Notice})?Command exited with code (?!0\.)")]
    private static partial Regex Ending();

    /// What a tool was given: the command itself, then the rest by name.
    private static string Given(JsonElement? args)
    {
        if (args is not { ValueKind: JsonValueKind.Object } given) return Whole(args);
        var lines = new List<string>();
        foreach (var value in given.EnumerateObject())
            if (NameOf(value) is var name && name == "CommandLine") lines.Insert(0, Whole(value.Value)); else lines.Add($"{name}: {Whole(value.Value)}");
        return string.Join("\n", lines);
    }

    /// Old and new lines, marked as in a patch.
    private static string Marked(string sign, string text)
    {
        if (text.EndsWith('\n')) text = text[..^1];
        return text.Length == 0 ? "" : sign + text.Replace("\n", "\n" + sign);
    }

    /// The name can hold half a character too, and then there is no reading it.
    private static string NameOf(JsonProperty value)
    {
        try { return value.Name; }
        catch (InvalidOperationException) { return "?"; }
    }

    /// All of a value, also when it isn't a text or holds half a character.
    private static string Whole(JsonElement? value)
    {
        if (value is not { } v) return "";
        if (value.Text() is { } text) return text;
        try { return v.ValueKind == JsonValueKind.String ? v.GetRawText()[1..^1] : v.GetRawText(); }
        catch (InvalidOperationException) { return ""; } // not text at all
    }
}
