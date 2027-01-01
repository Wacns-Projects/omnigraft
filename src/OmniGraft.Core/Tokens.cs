using System.Buffers;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>The tokens of one reply. Input leaves out what the cache read and wrote. Model is "" when the
/// record doesn't name it, and Project is the folder the chat was started in. IsLow says that the app itself marked
/// its count as one that may be too low.</summary>
public sealed record TokenUse(DateTimeOffset At, string Model, string Project, string Session,
    long Input, long CacheRead, long CacheWrite, long CacheWriteLong, long Output, bool Fast = false, bool IsLow = false)
{
    /// Only for Claude, as Also.
    public UseOrigin Origin { get; init; }
    /// The mark of the reply itself, which every copy of it has. 0 when there is none.
    public ulong Id { get; init; }
    /// The other chats in which the same reply stands, one a line.
    public string? Also { get; init; }
    /// What else its record says. Null when that wasn't read, as with counts of before 0.10 whose record is gone.
    public UseDetails? Details { get; init; }
    /// The pull request that its conversation names, such as shop#12. Null without one.
    public string? Pull { get; init; }
    /// Everything that was sent, which some prices depend on.
    public long Prompt => Input + CacheRead + CacheWrite + CacheWriteLong;
    public long Total => Prompt + Output;
}

/// <summary>What a record says about a reply beside its counts. Each part is null where the record doesn't say it.</summary>
/// <param name="Helper">The kind of helper agent that wrote it, Nameless for one without a name, "" for the conversation itself.</param>
/// <param name="Branch">"" for none.</param>
/// <param name="Tools">The tools it called, one a line, "" for none.</param>
/// <param name="Took">Milliseconds from what was sent last to the end of the reply, with the wait before it began.</param>
public sealed record UseDetails(string? Helper, string? Branch, string? Tools, int? Took)
{
    public const string Nameless = "*";

    /// A reply can be saved in parts, and only some of them say everything.
    internal static UseDetails? Join(UseDetails? one, UseDetails? other)
    {
        if (one is null || other is null || ReferenceEquals(one, other) || one == other) return one ?? other;
        var tools = one.Tools is null || other.Tools is null ? one.Tools ?? other.Tools : string.Join('\n', one.Tools.Split('\n').Union(other.Tools.Split('\n')).Where(t => t.Length > 0));
        return new(one.Helper ?? other.Helper, one.Branch ?? other.Branch, tools, one.Took is { } a && other.Took is { } b ? Math.Max(a, b) : one.Took ?? other.Took);
    }
}

/// <summary>Finds token counts in the chat records Claude Code, Codex, Antigravity, Kimi Code and Grok Build keep on this PC. Nothing else in them is kept.</summary>
internal static class TokenRecords
{
    // Longer than any reply; a line like this holds a pasted file.
    private const int LongestLine = 256 << 20;

    internal readonly record struct Found(ulong Id, TokenUse Use);

    /// <summary>What reading a file gave. Offset is where the first unread line begins.</summary>
    internal sealed record Reading(List<Found> Uses, long Offset, string Project)
    {
        /// The pull requests that the record names, and when.
        public List<(long At, string Pull)> Links { get; init; } = [];
    }

    /// The folder the account's tool keeps its records in.
    internal static string Home(Account account) => account.Provider == Provider.Antigravity
        // Never the whole home folder, which has those of the others in it.
        ? Path.Combine(account.HomeDir ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini")
        : account.HomeDir ?? account.Provider switch
        {
            Provider.ChatGpt => Launcher.DefaultCodexHome,
            Provider.Claude => Usage.DefaultClaudeHome,
            _ => Launcher.ChosenHome(AppParts.HomeVariable(account.Provider)!) ?? KimiGrok.FolderOf(account.Provider, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
        };

    /// After how many days without use the tool deletes a chat, or null when it never does. Some type a huge number to keep them all.
    /// Those of the Claude app are kept for good, unless a setting of their own says otherwise.
    internal static int? KeptFor(Account account, bool ofApp = false)
    {
        if (account.Provider != Provider.Claude) return null;
        int? usual = ofApp ? null : 30;
        try
        {
            using var settings = JsonDocument.Parse(OmniGraft.Core.Files.Retry(() => File.ReadAllText(Path.Combine(Home(account), "settings.json"))));
            var days = settings.RootElement.Field(ofApp ? "desktopSessionCleanupPeriodDays" : "cleanupPeriodDays").Number();
            return ofApp && days == 0 ? null : days is >= 0 ? days <= 36_500 ? (int)days : null : usual;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return usual; }
    }

    /// The records of an account. Key names a file wherever it is moved to, compressed or not.
    public static IEnumerable<(string Key, FileInfo File)> Files(Account account) => Places(account).SelectMany(p => p);

    /// The same for each place they are in, which can be searched at the same time. Nothing is read before a list is gone through.
    internal static IEnumerable<IEnumerable<(string Key, FileInfo File)>> Places(Account account)
    {
        if (!AppParts.HasTokens(account.Provider)) return [];
        // Never through a link, which could lead into another account. The usual account's own folder may have been moved with one.
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        if (account.Provider is Provider.Kimi or Provider.Grok)
        {
            var (isKimi, sessions) = (account.Provider == Provider.Kimi, Path.Combine(Home(account), "sessions"));
            // Only where the app puts them: beside them are files that a conversation worked with.
            options.MaxRecursionDepth = isKimi ? KimiTokens.Depth : GrokTokens.Depth;
            return [In(sessions, isKimi ? "wire.jsonl" : "usage.json")
                .Select(f => (Parts: Path.GetRelativePath(sessions, f.FullName).Split(Path.DirectorySeparatorChar), File: f))
                .Select(f => (Key: isKimi ? KimiTokens.KeyOf(f.Parts) : GrokTokens.KeyOf(f.Parts), f.File))
                .Where(f => f.Key is not null)
                // While a session is being moved, both are there.
                .GroupBy(f => f.Key!, f => f.File).Select(g => (g.Key, g.MaxBy(f => f.Length)!))];
        }
        IEnumerable<FileInfo> In(string folder, string pattern) =>
            Directory.Exists(folder) && (account.IsDefault || !OmniGraft.Core.Files.IsLink(folder) && !OmniGraft.Core.Files.IsLink(Home(account))) ? new DirectoryInfo(folder).EnumerateFiles(pattern, options) : [];

        if (account.Provider == Provider.ChatGpt)
        {
            return [new[] { "sessions", "archived_sessions" }.SelectMany(f => In(Path.Combine(Home(account), f), "*.jsonl*"))
                .Where(f => f.Name.EndsWith(".jsonl") || f.Name.EndsWith(".jsonl.zst"))
                // While one is being compressed, both are there.
                .GroupBy(f => f.Name.Replace(".zst", "")).Select(g => (g.Key, g.MinBy(f => f.Name.Length)!))];
        }
        if (account.Provider == Provider.Antigravity) return [AntigravityChats.Records(account)];
        var projects = Path.Combine(Home(account), "projects");
        // The Claude app's own agents. Beside each is an audit file with the same replies again.
        var agents = Path.Combine(account.DataDir ?? Usage.DefaultClaudeData(), "local-agent-mode-sessions");
        var inside = $"{Path.DirectorySeparatorChar}.claude{Path.DirectorySeparatorChar}projects{Path.DirectorySeparatorChar}";
        return [In(projects, "*.jsonl").Select(f => (Path.GetRelativePath(projects, f.FullName), f)),
            In(agents, "*.jsonl").Where(f => f.FullName.Contains(inside)).Select(f => ("agents:" + Path.GetRelativePath(agents, f.FullName), f))];
    }

    /// A chat's own id, which its subagents share.
    internal static string Session(string key)
    {
        var parts = key.Split('\\', '/');
        if (parts is [_, "agents", _, "wire.jsonl"] or [_, "usage.json"]) return parts[0];
        var agents = Array.IndexOf(parts, "subagents");
        return agents > 0 ? parts[agents - 1] : Path.GetFileNameWithoutExtension(parts[^1]);
    }

    /// Whether a record is one of a helper agent, as far as its name says that.
    internal static string? HelperIn(Provider app, string key)
    {
        var parts = key.Split('\\', '/');
        return app switch
        {
            Provider.Claude => Array.IndexOf(parts, "subagents") > 0 ? UseDetails.Nameless : "",
            Provider.Kimi => parts is [_, "agents", not "main", _] ? UseDetails.Nameless : "",
            _ => null,
        };
    }

    /// The time in a line, without making anything of the rest, which can be a whole file.
    private static DateTimeOffset? TimeOf(ReadOnlySpan<byte> line)
    {
        var reader = new Utf8JsonReader(line, new JsonReaderOptions { MaxDepth = 256 });
        try
        {
            if (!reader.Read()) return null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var isTime = reader.ValueTextEquals("timestamp"u8);
                if (!reader.Read()) return null;
                if (isTime) return reader.TokenType == JsonTokenType.String && reader.TryGetDateTimeOffset(out var at) ? at : null;
                reader.Skip();
            }
        }
        catch (JsonException) { }
        return null;
    }

    /// Longer than an hour is a PC that slept, and no reply.
    private static int? Took(DateTimeOffset? asked, DateTimeOffset ended) => asked is { } from && (ended - from).TotalMilliseconds is > 0 and <= 3_600_000 and var took ? (int)took : null;

    /// What is told of a reply while its parts are read.
    private sealed record Making(DateTimeOffset? Asked, string? Helper, string? Branch)
    {
        public DateTimeOffset Ended { get; set; }
        public List<string> Tools { get; } = [];
        public UseDetails Made() => new(Helper, Branch, string.Join('\n', Tools.Distinct()), Took(Asked, Ended));
    }

    /// Agents work in copies of a project, which belong to it.
    internal static string ProjectOf(string folder)
    {
        folder = folder.Replace('/', '\\').TrimEnd('\\');
        var copy = folder.IndexOf(@"\.claude\worktrees\", StringComparison.OrdinalIgnoreCase);
        return copy > 0 ? folder[..copy] : folder;
    }

    public static Reading Read(Provider provider, string key, Stream stream, long from, string project, CancellationToken cancel) =>
        provider switch
        {
            Provider.Claude => ReadClaude(key, stream, from, project, cancel),
            Provider.ChatGpt => ReadCodex(key, stream, cancel),
            Provider.Antigravity => ReadAntigravity(key, stream, project, cancel),
            Provider.Kimi => KimiTokens.Read(key, stream, from, project, cancel),
            Provider.Grok => GrokTokens.Read(key, stream, project, cancel),
            _ => new([], from, project),
        };

    /// Also the request with which it shortens a chat. The folder isn't in the record, so it has to be given.
    private static Reading ReadAntigravity(string key, Stream stream, string project, CancellationToken cancel)
    {
        var found = new List<Found>();
        var read = EachLine(stream, line =>
        {
            if (line.Span.IndexOf("\"input_tokens\""u8) < 0 || Parse(line) is not { } parsed) return;
            using (parsed)
            {
                JsonElement? entry = parsed.RootElement;
                if (entry.Field("created_at").Date() is not { } at || entry.Field("step_index").Number() is not { } step) return;
                // Many replies don't name their model, and one that does says nothing about those before it.
                var use = new TokenUse(at, entry.Field("model").Text() ?? "", project, key, Count(entry, "input_tokens"), Count(entry, "cache_read_tokens"), 0, 0, Count(entry, "output_tokens"));
                if (use.Total > 0) found.Add(new(Hash($"{key}/{step}/{at.ToUnixTimeMilliseconds()}"), use));
            }
        }, cancel);
        return new(found, read, project);
    }

    private static Reading ReadClaude(string key, Stream stream, long from, string project, CancellationToken cancel)
    {
        var found = new List<Found>();
        var session = Session(key);
        var links = new List<(long, string)>();
        // When the person, or a tool, last answered.
        DateTimeOffset? asked = null;
        var making = new Dictionary<ulong, Making>();
        var inHelper = HelperIn(Provider.Claude, key)!;
        stream.Seek(from, SeekOrigin.Begin);
        var read = EachLine(stream, line =>
        {
            if (project.Length == 0 && line.Span.IndexOf("\"cwd\""u8) >= 0 && Parse(line) is { } any)
                using (any) project = ProjectOf(any.RootElement.Field("cwd").Text() ?? "");
            var isLink = line.Length < 4096 && line.Span.IndexOf("\"pr-link\""u8) >= 0;
            if (!isLink && (line.Span.IndexOf("\"usage\""u8) < 0 || line.Span.IndexOf("\"assistant\""u8) < 0))
            {
                if (line.Span.IndexOf("\"type\":\"user\""u8) >= 0) asked = TimeOf(line.Span) ?? asked;
                return;
            }
            if (Parse(line) is not { } parsed) return;
            using (parsed)
            {
                var entry = parsed.RootElement;
                var message = entry.Field("message");
                if (isLink && entry.Field("type").Text() == "pr-link" && entry.Field("timestamp").Date() is { } linked && PullOf(entry) is { } pull) links.Add((linked.UtcTicks, pull));
                // Its text can have those words in it.
                if (entry.Field("type").Text() == "user") asked = entry.Field("timestamp").Date() ?? asked;
                if (entry.Field("type").Text() != "assistant" || entry.Field("timestamp").Date() is not { } at
                    || message.Field("usage") is not { } usage || message.Field("model").Text() is not { } model || model.StartsWith('<')) return;
                // Each part of a reply is saved with the counts of the whole reply, and a resumed chat repeats old ones.
                var origin = entry.Field("entrypoint").Text() is { Length: > 0 } made ? ClaudeChats.IsApp(made) ? UseOrigin.App : UseOrigin.Other : UseOrigin.Unsaid;
                var id = $"{message.Field("id").Text() ?? entry.Field("uuid").Text()}/{entry.Field("requestId").Text()}";
                var mark = Hash(id);
                if (!making.TryGetValue(mark, out var its))
                    making[mark] = its = new(asked, entry.Field("attributionAgent").Text() is { Length: > 0 } agent && (inHelper.Length > 0 || IsTrue(entry, "isSidechain")) ? agent
                        : IsTrue(entry, "isSidechain") ? UseDetails.Nameless : inHelper, entry.Field("gitBranch").Text() is { } branch ? branch == "HEAD" ? "" : branch : null);
                its.Ended = at;
                foreach (var part in message.Field("content").Items())
                    if (part.Field("type").Text() is "tool_use" or "server_tool_use" && part.Field("name").Text() is { Length: > 0 } tool) its.Tools.Add(tool);
                Add(id, model, usage);
                // Another model that was asked for advice is not in those counts.
                var number = 0;
                foreach (var part in usage.Field("iterations").Items())
                    if (part.Field("type").Text() == "advisor_message") Add($"{id}/{number++}", part.Field("model").Text() ?? "", part);

                void Add(string name, string by, JsonElement counts)
                {
                    var written = Count(counts, "cache_creation_input_tokens");
                    var forAnHour = Math.Min(written, Count(counts.Field("cache_creation"), "ephemeral_1h_input_tokens"));
                    var use = new TokenUse(at, by, "", session, Count(counts, "input_tokens"), Count(counts, "cache_read_input_tokens"),
                        written - forAnHour, forAnHour, Count(counts, "output_tokens"), usage.Field("speed").Text() == "fast") { Origin = origin };
                    if (use.Total > 0) found.Add(new(Hash(name), use));
                }
            }
        }, cancel);
        var made = making.ToDictionary(m => m.Key, m => m.Value.Made());
        // Advice inside a reply has no time and no tools of its own.
        return new(found.Select(f => f with { Use = f.Use with { Project = project, Details = made.GetValueOrDefault(f.Id) ?? new(inHelper, null, null, null) } }).ToList(), from + read, project) { Links = links };
    }

    private static bool IsTrue(JsonElement? entry, string name) => entry.Field(name) is { ValueKind: JsonValueKind.True };

    /// Such as shop#12, without who owns it.
    private static string? PullOf(JsonElement? entry) => entry.Field("prNumber").Number() is > 0 and < 1e9 and var number && entry.Field("prRepository").Text() is { Length: > 0 } from
        ? $"{from.TrimEnd('/').Split('/')[^1]}#{(long)number}" : null;

    private static Reading ReadCodex(string key, Stream stream, CancellationToken cancel)
    {
        var found = new List<Found>();
        var (model, project) = ("", "");
        (long Input, long Read, long Write, long Output)? before = null;
        // A helper can begin with lines of the chat that started it, which are counted there.
        var (named, own) = (false, 0.0);
        // Who writes it stands once at the beginning, as does the branch.
        string? helper = null, branch = null;
        DateTimeOffset? asked = null;
        var tools = new List<string>();
        var read = EachLine(stream, line =>
        {
            var text = line.Span;
            // What was sent before a reply: the person's words or what a tool gave.
            if (text.IndexOf("_call_output\""u8) >= 0 || text.IndexOf("\"user_message\""u8) >= 0) { asked = TimeOf(text) ?? asked; return; }
            if (text.IndexOf("\"function_call\""u8) >= 0 || text.IndexOf("\"custom_tool_call\""u8) >= 0 || text.IndexOf("\"web_search_call\""u8) >= 0)
            {
                if (Parse(line) is not { } call) return;
                using (call)
                {
                    JsonElement? its = call.RootElement;
                    if (its.Field("type").Text() == "response_item" && !(its.Field("ordinal").Number() < own) && its.Field("payload").Field("type").Text() is "function_call" or "custom_tool_call" or "web_search_call")
                        tools.Add(its.Field("payload").Field("name").Text() is { Length: > 0 } name ? name : "web_search");
                }
                return;
            }
            if (text.IndexOf("\"token_count\""u8) < 0 && text.IndexOf("\"token_usage_record\""u8) < 0 && text.IndexOf("\"session_meta\""u8) < 0
                && text.IndexOf("\"turn_context\""u8) < 0 && text.IndexOf("\"thread_settings_applied\""u8) < 0) return;
            if (Parse(line) is not { } parsed) return;
            using (parsed)
            {
                var entry = parsed.RootElement;
                var payload = entry.Field("payload");
                var copied = entry.Field("ordinal").Number() < own;
                switch (entry.Field("type").Text())
                {
                    case "session_meta":
                        if (own == 0) own = payload.Field("subagent_history_start_ordinal").Number() ?? 0;
                        if (helper is null && payload is { } meta)
                        {
                            helper = CodexChats.IsHelper(meta) ? CodexChats.NameOfHelper(meta) is { Length: > 0 } name ? name : UseDetails.Nameless : "";
                            if (meta.Field("git") is { ValueKind: JsonValueKind.Object } git) branch = git.Field("branch").Text() ?? "";
                        }
                        if (project.Length == 0) project = ProjectOf(payload.Field("cwd").Text() ?? "");
                        return;
                    case not "event_msg" when copied: return;
                    case "turn_context":
                        model = payload.Field("model").Text() ?? model;
                        asked = entry.Field("timestamp").Date() ?? asked;
                        return;
                    // Newer versions save each reply by itself, also those the running total leaves out.
                    case "token_usage_record" when payload.Field("usage") is { } usage && payload.Field("response_id").Text() is { } reply:
                        model = payload.Field("model").Text() ?? model;
                        named = true;
                        if (entry.Field("timestamp").Date() is { } time) Add(reply, time, Counts(usage), Took(asked, time));
                        return;
                    case "event_msg" when payload.Field("type").Text() == "thread_settings_applied":
                        if (copied) return;
                        model = payload.Field("thread_settings").Field("model").Text() ?? model;
                        return;
                    case "event_msg" when payload.Field("type").Text() == "token_count": break;
                    default: return;
                }
                var info = payload.Field("info");
                if (entry.Field("timestamp").Date() is not { } at || info.Field("total_token_usage") is not { } sum) return;
                var total = Counts(sum);
                // Only a guess at the chat's size, with nothing used.
                if (total.Input + total.Output == 0) return;
                // The running total is the one to trust: the last reply is reported more than once. A chat that
                // continues another begins with that one's total, so there the last reply counts.
                var use = before is { } b && total.Input >= b.Input && total.Output >= b.Output && total.Read >= b.Read && total.Write >= b.Write
                    ? (Input: total.Input - b.Input, Read: total.Read - b.Read, Write: total.Write - b.Write, Output: total.Output - b.Output)
                    : info.Field("last_token_usage") is { } last ? Counts(last) : total;
                before = total;
                if (copied || use.Input + use.Output == 0) return;
                // Already counted, one by one.
                if (named) { named = false; return; }
                // These come after the tools of the reply have run, so nothing says how long it took.
                Add($"{entry.Field("timestamp").Text()}/{total.Input}/{total.Output}", at, use, null);
            }
        }, cancel);
        return new(found.Select(f => f with { Use = f.Use with { Project = project } }).ToList(), read, project);

        void Add(string id, DateTimeOffset at, (long Input, long Read, long Write, long Output) use, int? took)
        {
            var details = new UseDetails(helper, branch, string.Join('\n', tools.Distinct()), took);
            tools.Clear();
            asked = null;
            // Codex counts the cache as part of the input.
            if (use.Input + use.Output > 0)
                found.Add(new(Hash(id), new(at, model, "", Session(key), Math.Max(0, use.Input - use.Read - use.Write), use.Read, use.Write, 0, use.Output) { Details = details }));
        }

        static (long Input, long Read, long Write, long Output) Counts(JsonElement e) =>
            (Count(e, "input_tokens"), Count(e, "cached_input_tokens"), Count(e, "cache_write_input_tokens"), Count(e, "output_tokens"));
    }

    internal static long Count(JsonElement? parent, string name) => parent.Field(name).Number() is >= 0 and < 1e12 and var n ? (long)n : 0;

    internal static JsonDocument? Parse(ReadOnlyMemory<byte> line)
    {
        try { return JsonDocument.Parse(line, new() { MaxDepth = 256 }); }
        catch (JsonException) { return null; }
    }

    /// The same on every run, unlike GetHashCode.
    internal static ulong Hash(string text) => Hash(System.Text.Encoding.UTF8.GetBytes(text));
    internal static ulong Hash(ReadOnlySpan<byte> bytes) => BitConverter.ToUInt64(System.Security.Cryptography.SHA256.HashData(bytes));

    /// Hands over each finished line, and returns where the last of them ended. The app may still be writing the next.
    internal static long EachLine(Stream stream, Action<ReadOnlyMemory<byte>> use, CancellationToken cancel) =>
        EachLine(stream, (line, _) => { if (!line.IsEmpty) use(line); return true; }, cancel);

    /// The same with the place where each line begins, counted from where the stream was. A line that is too long comes without its text. False stops.
    internal static long EachLine(Stream stream, Func<ReadOnlyMemory<byte>, long, bool> use, CancellationToken cancel, int longest = LongestLine)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(1 << 20);
        try
        {
            var (held, seen, done, skipping, began) = (0, 0, 0L, false, 0L);
            while (true)
            {
                cancel.ThrowIfCancellationRequested();
                if (held == buffer.Length)
                {
                    if (held >= longest) { if (!skipping) began = done; done += held; (held, seen, skipping) = (0, 0, true); }
                    else
                    {
                        var larger = ArrayPool<byte>.Shared.Rent(buffer.Length * 2);
                        buffer.AsSpan(0, held).CopyTo(larger);
                        ArrayPool<byte>.Shared.Return(buffer);
                        buffer = larger;
                    }
                }
                var got = stream.Read(buffer, held, buffer.Length - held);
                if (got == 0) return done;
                held += got;
                var start = 0;
                while (buffer.AsSpan(seen, held - seen).IndexOf((byte)'\n') is >= 0 and var at)
                {
                    var end = seen + at;
                    var goesOn = skipping ? use(default, began) : end == start || use(buffer.AsMemory(start, end - start), done);
                    skipping = false;
                    done += end + 1 - start;
                    if (!goesOn) return done;
                    seen = start = end + 1;
                }
                buffer.AsSpan(start, held - start).CopyTo(buffer);
                held -= start;
                seen = held;
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }
}
