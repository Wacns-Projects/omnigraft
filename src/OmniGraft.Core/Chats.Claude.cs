using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>The conversations of Claude Code. Its records are internal to it and change between versions, so anything unknown is passed over.</summary>
internal sealed class ClaudeChats : ChatReader
{
    internal const string OnlyInTheApp = "An agent of the Claude app made this conversation, so it can only be continued there.";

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
        var chats = new List<Chat>();
        var unreadable = 0;
        Crew.ForEach(files, f =>
        {
            try
            {
                if (Read(account, f.File, f.Key.StartsWith("agents:"), listed) is { } chat) lock (chats) chats.Add(chat);
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { } // deleted meanwhile
            catch (Exception) { Interlocked.Increment(ref unreadable); }
        }, cancel);
        // A chat that was copied by hand to another project has the same id there.
        return new(chats.GroupBy(c => c.Key).Select(g => g.MaxBy(c => c.Last)!).OrderByDescending(c => c.Last).ToList(), unreadable);
    }

    /// Helper agents are in deeper folders, and files that were set aside have more in their name than the id.
    private static bool IsChat(FileInfo file) => Guid.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), "D", out _)
        && file.Directory?.Parent?.Name.Equals("projects", StringComparison.OrdinalIgnoreCase) == true;

    /// What the Claude app of this account knows about its chats, by their id. It keeps the titles it shows by itself.
    internal static Dictionary<string, (string? Title, bool Archived)> InApp(Account account)
    {
        var found = new Dictionary<string, (string?, bool)>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        try
        {
            foreach (var name in new[] { "claude-code-sessions", "local-agent-mode-sessions" })
            {
                var folder = Path.Combine(account.DataDir ?? Usage.DefaultClaudeData(), name);
                if (!Directory.Exists(folder)) continue;
                foreach (var file in Directory.EnumerateFiles(folder, "local_*.json", options))
                    if (JsonFields.ReadFile(file) is { } entry && entry.Field("cliSessionId").Text() is { } id)
                        found[id] = (entry.Field("title").Text(), entry.Field("isArchived") is { ValueKind: JsonValueKind.True });
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // the records have titles too
        return found;
    }

    /// Null for a file without a conversation in it, such as one that was only just made.
    private static Chat? Read(Account account, FileInfo file, bool agent, Dictionary<string, (string? Title, bool Archived)> listed)
    {
        using var stream = ChatFiles.Open(file.FullName, out _);
        var id = Path.GetFileNameWithoutExtension(file.Name);
        var known = listed.GetValueOrDefault(id);
        var length = stream.Length;
        var ends = new Ends(file.Directory!.Name);
        foreach (var size in new[] { Usual, Most })
        {
            ends = new(file.Directory!.Name);
            var whole = length <= 2 * size;
            ends.Add(Bytes(stream, 0, whole ? length : size), true);
            // The first prompt is only looked for further on when there is no other title.
            var begun = ends.FirstPrompt.Length > 0;
            if (!whole) ends.Add(Bytes(stream, length - size, size), false);
            if (whole || ends.Last is not null && ends.Matching.Length > 0 && (begun || known.Title is not null || ends.HasTitle)) break;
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
            return length == 0 || Bytes(stream, 0, 1) is [(byte)'{'] ? null : throw new InvalidDataException();
        return new(account, id, file.FullName, OneLine(known.Title is { } title && !string.IsNullOrWhiteSpace(title) ? title : ends.Title), ends.Folder, ends.Last ?? file.LastWriteTimeUtc)
        {
            Started = ends.Started,
            Branch = ends.Branch,
            Archived = known.Archived,
            Size = length,
            OnlyRead = agent ? OnlyInTheApp : null,
        };
    }

    private static byte[] Bytes(Stream stream, long from, long count)
    {
        var bytes = new byte[count];
        stream.Seek(from, SeekOrigin.Begin);
        var got = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        return got == bytes.Length ? bytes : bytes[..got];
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
        private string custom = "", ai = "", lastPrompt = "", command = "", relocated = "", first = "";

        public DateTimeOffset? Started { get; private set; }
        /// Null when the end holds no message, because one from the beginning can be much older.
        public DateTimeOffset? Last { get; private set; }
        public bool HasMessage { get; private set; }
        public string Branch { get; private set; } = "";
        public string FirstPrompt { get; private set; } = "";
        /// The folder the chat is kept under. A chat can go through several, and only this one is sure to find it again.
        public string Matching { get; private set; } = "";
        public string Folder => new[] { Matching, relocated, first }.FirstOrDefault(f => f.Length > 0) ?? "";
        public string Title => new[] { custom, ai, lastPrompt, FirstPrompt, command }.FirstOrDefault(t => t.Length > 0) ?? "";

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
            if (Matching.Length == 0 && IsKeptIn(folder, directory)) Matching = folder;
            switch (line.Field("type").Text())
            {
                case "custom-title": custom = Tidy(line.Field("customTitle").Text()); return;
                case "ai-title": ai = Tidy(line.Field("aiTitle").Text()); return;
                case "last-prompt" when line.Field("lastPrompt").Text() is { } prompt && !AppText.IsFromApp(prompt): lastPrompt = Tidy(prompt); return;
                case "relocated":
                    relocated = line.Field("relocatedCwd").Text() ?? relocated;
                    if (Matching.Length == 0 && IsKeptIn(relocated, directory)) Matching = relocated;
                    return;
                case "user" or "assistant" when !IsTrue(line, "isSidechain"):
                    HasMessage = true;
                    if (line.Field("timestamp").Date() is { } at) (Started, Last) = (Started ?? at, at);
                    // Claude Code writes HEAD when there is no branch.
                    if (line.Field("gitBranch").Text() is { } branch) Branch = branch == "HEAD" ? "" : branch;
                    break;
                case "attachment": break;
                default: return;
            }
            if (FirstPrompt.Length > 0) return;
            foreach (var (step, _) in StepsOf(line))
            {
                if (step.Kind == StepKind.Prompt) { FirstPrompt = Tidy(step.Text); return; }
                if (command.Length == 0 && step is { Kind: StepKind.Note, Name: TypedCommand }) command = Tidy(step.Text);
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
        var seen = new HashSet<string>();
        return line => line.Field("uuid").Text() is { } id && !seen.Add(id) ? [] : StepsOf(line).Select(s => s.Step);
    }

    public override byte[]? Picture(JsonElement line, int part) =>
        StepsOf(line).Skip(part).Select(s => s.Image).FirstOrDefault() is { ValueKind: JsonValueKind.Object } source
            && source.Field("data") is { ValueKind: JsonValueKind.String } data && data.TryGetBytesFromBase64(out var bytes) ? bytes : null;

    private const string TypedCommand = "Command";

    /// The steps of a line in their order, and where the data of a picture is. It looks at nothing but this line, so that a step keeps its number.
    private static IEnumerable<(ChatStep Step, JsonElement? Image)> StepsOf(JsonElement line)
    {
        if (IsTrue(line, "isSidechain")) return [];
        var at = line.Field("timestamp").Date();
        var message = line.Field("message");
        try
        {
            switch (line.Field("type").Text())
            {
                case "user": return Said(line, message.Field("content"), at, line.Field("origin") is null).ToList();
                case "assistant": return Answered(message, at).ToList();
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
                    if (summary) yield return (New(StepKind.Note, at, "Shortened here", text), null);
                    else if (AppText.Command(text) is { } command) yield return (New(StepKind.Note, at, TypedCommand, command), null);
                    else if (byPerson && !AppText.IsFromApp(text)) yield return (New(StepKind.Prompt, at, "", text), null);
                    else yield return (New(StepKind.Note, at, NameOf(text, sender), text), null);
                    break;
                default:
                    foreach (var step in Other(part, at)) yield return step;
                    break;
            }
        }
    }

    private static string NameOf(string text, string? sender) =>
        text.TrimStart().StartsWith(AppText.Interrupted) ? "Interrupted"
        : sender switch { "task-notification" => "Background task", "peer" => "Message from another agent", _ => "Added by the app" };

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
                    if (!string.IsNullOrWhiteSpace(text)) yield return (byApp ? New(StepKind.Note, at, "Added by the app", text) : New(StepKind.Reply, at, "", text), null);
                    break;
                // Most thoughts are saved without their text.
                case "thinking":
                    var thought = Whole(part.Field("thinking"));
                    if (!string.IsNullOrWhiteSpace(thought)) yield return (New(StepKind.Thinking, at, "", thought), null);
                    break;
                case "tool_use" or "server_tool_use" or "mcp_tool_use":
                    var (name, input, call) = (part.Field("name").Text() ?? "", part.Field("input"), part.Field("id").Text() ?? "");
                    var step = name is "Edit" or "MultiEdit" or "Write" or "NotebookEdit"
                        ? New(StepKind.Change, at, (input.Field("file_path") ?? input.Field("notebook_path")).Text() ?? name, Changed(input))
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
            yield return (New(StepKind.Note, at, part.Field("title").Text() ?? "Document", source.Field("type").Text() == "text" ? Whole(source.Field("data")) : ""), null);
        }
    }

    private static string TextOf(JsonElement part) =>
        part.ValueKind == JsonValueKind.String ? Whole(part)
        : part.Field("text") is { } text ? Whole(text)
        : string.Join("\n", new[] { "tool_name", "title", "url", "error_code" }.Select(n => part.Field("type").Text() == "document" ? "" : Whole(part.Field(n))).Where(t => t.Length > 0));

    /// What a tool was given: the command itself, then the rest by name.
    private static string Asked(JsonElement? input)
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

    /// The content of a message is a text or a list of parts.
    private static IEnumerable<JsonElement> Blocks(JsonElement? content) => content is { ValueKind: JsonValueKind.String } text ? [text] : content.Items();

    private static bool IsTrue(JsonElement parent, string name) => parent.Field(name) is { ValueKind: JsonValueKind.True };

    /// All of a value, also when it isn't a text or holds half a character.
    private static string Whole(JsonElement? value)
    {
        if (value is not { } v || v.ValueKind == JsonValueKind.Null) return "";
        if (value.Text() is { } text) return text;
        try { return v.ValueKind == JsonValueKind.String ? v.GetRawText()[1..^1] : v.GetRawText(); }
        catch (InvalidOperationException) { return ""; } // not text at all
    }
}

/// <summary>Tells what the app put into a conversation from what the person typed. The records often don't say.</summary>
internal static class AppText
{
    internal const string Interrupted = "[Request interrupted";

    // Not every tag: a person can begin with one too, and pasted text comes in <pasted_content>.
    private static readonly string[] Tags =
    [
        "command-name", "command-message", "command-args", "local-command-stdout", "local-command-stderr", "local-command-caveat",
        "system-reminder", "task-notification", "ci-monitor-event", "scheduled-task", "bash-input", "bash-stdout", "bash-stderr",
        "preview-annotation-context", "ide_opened_file", "ide_selection", "user-prompt-submit-hook",
    ];

    public static bool IsFromApp(string text)
    {
        var start = text.AsSpan().TrimStart();
        if (start.StartsWith(Interrupted)) return true;
        if (start.IsEmpty || start[0] != '<') return false;
        start = start[1..];
        foreach (var tag in Tags)
            if (start.StartsWith(tag) && start.Length > tag.Length && (start[tag.Length] is '>' or '/' || char.IsWhiteSpace(start[tag.Length]))) return true;
        return false;
    }

    /// The command as it was typed, such as "/review 12", or null when the text isn't one.
    public static string? Command(string text)
    {
        var start = text.AsSpan().TrimStart();
        if (!start.StartsWith("<command-name>") && !start.StartsWith("<command-message>")) return null;
        return Inside("command-name") is { Length: > 0 } name ? $"{name} {Inside("command-args")}".TrimEnd() : null;

        string? Inside(string tag)
        {
            var from = text.IndexOf($"<{tag}>", StringComparison.Ordinal);
            if (from < 0) return null;
            from += tag.Length + 2;
            var end = text.IndexOf($"</{tag}>", from, StringComparison.Ordinal);
            return end < 0 ? null : text[from..end].Trim();
        }
    }
}
