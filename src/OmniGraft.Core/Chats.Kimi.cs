using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>The conversations of Kimi Code, as its public source of 2.11.1 writes them: sessions/GROUP/SESSION/state.json has the title, folder and times, and
/// agents/main/wire.jsonl the conversation. Each helper agent has a folder beside "main".</summary>
internal sealed partial class KimiChats : ChatReader
{
    private const string Record = "wire.jsonl";

    [GeneratedRegex(@"\A[A-Za-z0-9_-][A-Za-z0-9._-]{0,120}\z", RegexOptions.CultureInvariant)]
    private static partial Regex AgentName();
    [GeneratedRegex(@"\Ablobref:[^;]*;([0-9a-f]{64})\z", RegexOptions.CultureInvariant)]
    private static partial Regex Blob();

    public static bool IsAgent(string name) => AgentName().IsMatch(name);

    public override ChatList List(Account account, CancellationToken cancel) => ChatSessions.List(account, folder =>
    {
        // The second is where older versions have it.
        if ((ChatSessions.About(Path.Combine(folder.FullName, "state.json")) ?? ChatSessions.About(Path.Combine(folder.FullName, "session-meta", "state.json"))) is not { } about) return null;
        var named = First(about.Field("title").Text() is var title and not "New Session" ? title : null, about.Field("customTitle").Text(), about.Field("lastPrompt").Text());
        var file = new FileInfo(Path.Combine(folder.FullName, "agents", "main", Record));
        if (!file.Exists) return named.Length == 0 ? null : throw new InvalidDataException("The record is missing.");
        // One that ran on another PC has a folder that means nothing here.
        var isHere = about.Field("environmentId").Text() is null or "local";
        var chat = new Chat(account, folder.Name, file.FullName, CodexChats.OneLine(named),
            !isHere ? "" : ChatSessions.FolderOf(First(about.Field("environmentCwd").Text(), about.Field("cwd").Text(), about.Field("workDir").Text(), about.Field("custom").Field("cwd").Text())), Time(about.Field("updatedAt")) ?? file.LastWriteTimeUtc)
        { Started = Time(about.Field("createdAt")), Archived = about.Field("archived") is { ValueKind: JsonValueKind.True }, Size = file.Length };
        if (chat.Title.Length == 0) chat = chat with { Title = ChatSessions.FirstPrompt(chat, new KimiChats(), cancel) };
        // Opened and closed again without a word.
        return chat.Title.Length == 0 && !Any(chat, cancel) ? null : chat;
    }, cancel);

    /// The first that says something. Kimi leaves some of them empty.
    private static string First(params string?[] texts) => texts.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)) ?? "";

    private static bool Any(Chat chat, CancellationToken cancel)
    {
        var any = false;
        ChatFiles.EachStep(chat, null, _ => { any = true; return false; }, null, cancel, reader: new KimiChats());
        return any;
    }

    /// Milliseconds, or a text in older versions.
    private static DateTimeOffset? Time(JsonElement? value) => value.Number() is > 0 and < 253402300799000 and var time ? DateTimeOffset.FromUnixTimeMilliseconds((long)time)
        : value is { ValueKind: JsonValueKind.String } ? value.Date() : null;

    /// Its record says which helpers it started. They are in the same session, also those that a helper started.
    public override IReadOnlyList<Chat> Helpers(Chat chat, IReadOnlyCollection<string> calls, CancellationToken cancel)
    {
        var agents = Path.GetDirectoryName(Path.GetDirectoryName(chat.File))!;
        var found = new Dictionary<string, Chat>(StringComparer.OrdinalIgnoreCase);
        using var stream = ChatFiles.Open(chat.File, out _);
        TokenRecords.EachLine(stream, line =>
        {
            if (line.Span.IndexOf("\"subagent.spawned\""u8) < 0 || TokenRecords.Parse(line) is not { } parsed) return;
            using (parsed)
            {
                var spawned = parsed.RootElement;
                if (spawned.Field("type").Text() != "subagent.spawned" || spawned.Field("subagentId").Text() is not { } id || !AgentName().IsMatch(id) || found.ContainsKey(id)) return;
                var file = new FileInfo(Path.Combine(agents, id, Record));
                if (!file.Exists || Files.IsLink(file.DirectoryName!)) return;
                var kind = spawned.Field("subagentName").Text() ?? "";
                // Every session numbers its agents from 0.
                found[id] = new(chat.Home, $"{chat.Id.Split('/')[0]}/{id}", file.FullName, CodexChats.OneLine(spawned.Field("description").Text() ?? kind), chat.Folder, file.LastWriteTimeUtc)
                { Started = Time(spawned.Field("time")), Size = file.Length, OnlyRead = OnlyWithItsChat, Helper = new(id, kind) };
            }
        }, cancel);
        return found.Values.OrderBy(h => h.Started ?? h.Last).ToList();
    }

    public override bool MayHoldSteps(ReadOnlySpan<byte> line) => line.IndexOf("\"context."u8) >= 0 || line.IndexOf("\"turn."u8) >= 0 || line.IndexOf("\"subagent.spawned\""u8) >= 0;

    /// What was said is there twice: in the conversation, whose lines begin with "context.", and as news for other programs, which are passed over.
    public override Func<JsonElement, IEnumerable<ChatStep>> Steps(ChatPart part)
    {
        var turns = new ChatTurns();
        return line =>
        {
            var at = Time(line.Field("time"));
            return StepsOf(line, turns).Select(s => turns.Add(s) with { At = at }).ToList();
        };
    }

    /// The turns only say how many were taken back. All else comes from this line alone.
    private static IEnumerable<ChatStep> StepsOf(JsonElement line, ChatTurns turns)
    {
        switch (line.Field("type").Text())
        {
            case "turn.prompt" or "turn.steer":
                if (IsOfPerson(line.Field("origin")) && line.Field("trigger").Text() != "continue") turns.Open();
                return [];
            case "context.append_message": return Message(line.Field("message"));
            case "context.append_loop_event": return Loop(line.Field("event"));
            case "context.apply_compaction":
                turns.Forget();
                var summary = line.Field("summary") ?? line.Field("contextSummary");
                return [New(StepKind.Note, () => ChatStep.Shortened, summary.Text() ?? string.Join("\n", Texts(summary.Field("content"))))];
            case "context.clear":
                turns.Forget();
                return [New(StepKind.Note, () => Phrase.Of("Cleared", "a step"), "")];
            case "context.undo": return [turns.BackTo(line.Field("count").Number() is >= 1 and var count ? turns.Places - count : -1)];
            case "turn.ended" when line.Field("reason").Text() == "cancelled": return [New(StepKind.Note, () => Phrase.Of("Interrupted", "a step"), "")];
            case "turn.ended" when line.Field("reason").Text() == "failed": return [New(StepKind.Note, () => Phrase.Of("Error", "a step"), CodexChats.Whole(line.Field("error").Field("message"))) with { Failed = true }];
            case "subagent.spawned": return [New(StepKind.Note, () => Phrase.Of("Helper agent"), (line.Field("description") ?? line.Field("subagentName")).Text() ?? "", line.Field("subagentId").Text() ?? "")];
            default: return [];
        }
    }

    /// Typed, and not added by Kimi. Records from before there was an origin have only such ones.
    private static bool IsOfPerson(JsonElement? origin) => origin.Field("kind").Text() is null or "user" || IsTypedCommand(origin);
    private static bool IsTypedCommand(JsonElement? origin) => origin.Field("kind").Text() is "skill_activation" or "plugin_command" && origin.Field("trigger").Text() == "user-slash";

    private static IEnumerable<ChatStep> Message(JsonElement? message)
    {
        var (content, call) = (message.Field("content"), message.Field("toolCallId").Text() ?? "");
        switch (message.Field("role").Text())
        {
            case "user":
                var origin = message.Field("origin");
                // What Kimi made of the command follows, and nobody saw it.
                if (IsTypedCommand(origin))
                    return Pictures(content).Select(_ => New(StepKind.Picture, "", "") with { IsSent = true }).Append(New(StepKind.Prompt, "", Framed(origin)
                        ?? (origin.Field("kind").Text() == "plugin_command" ? Command(origin, origin.Field("pluginId").Text() is { } plugin ? $"{plugin}:" : "", "command") : WithSkill(content, Command(origin, "", "skill")))));
                return origin.Field("kind").Text() switch
                {
                    // A helper gets its task as from the app.
                    null or "user" or "system_trigger" when origin.Field("name").Text() is null or "subagent" => Pictures(content).Select(_ => New(StepKind.Picture, "", "") with { IsSent = true }).Concat(Typed(content, origin).Select(t => New(StepKind.Prompt, "", t))),
                    "shell_command" => Texts(content).Select(t => origin.Field("phase").Text() == "input" ? New(StepKind.Note, () => ChatStep.Typed, Unwrapped(t))
                        : New(StepKind.Result, "", Unwrapped(t)) with { Failed = origin.Field("isError") is { ValueKind: JsonValueKind.True } }),
                    "task" => Texts(content).Select(t => New(StepKind.Note, () => Phrase.Of("Background task"), t)),
                    _ => [],
                };
            case "assistant":
                return content.Items().SelectMany(Part).Concat(message.Field("toolCalls").Items().Select(c => Tool((c.Field("name") ?? c.Field("function").Field("name")).Text(), c.Field("arguments") ?? c.Field("function").Field("arguments"), c.Field("id").Text())));
            case "tool": return Answer(content, message.Field("isError"), call);
            default: return [];
        }
    }

    private static string Command(JsonElement? its, string plugin, string kind) => $"/{plugin}{its.Field($"{kind}Name").Text()} {its.Field($"{kind}Args").Text()?.Trim()}".TrimEnd();

    /// The text of the skill comes first, and then what was sent with it.
    private static string WithSkill(JsonElement? content, string command)
    {
        var parts = (content is { ValueKind: JsonValueKind.Array } ? content.Items() : []).Where(p => p.Field("meta").Field("source").Text() != OfHook).ToList();
        var sent = string.Concat(parts.Skip(parts.FirstOrDefault().Field("type").Text() == "text" ? 1 : 0).Where(p => p.Field("type").Text() == "text").Select(p => WithoutMarks(CodexChats.Whole(p.Field("text"))))).Trim();
        return sent.StartsWith('/') ? sent : $"{command} {sent}".TrimEnd();
    }

    /// What the person saw, when an app around Kimi put something around it.
    private static string? Framed(JsonElement? origin)
    {
        var shown = origin.Field("clientMetadata").Items().Select(m => m.Field("display_text").Text()).ToList();
        return shown.Count > 0 && shown.All(t => t is not null) && string.Join("\n", shown) is var text && !string.IsNullOrWhiteSpace(text) ? text : null;
    }

    /// Only what the person typed. Kimi puts the whole text of a skill and what a hook said into the same message, and leaves both out where it shows it.
    private static IReadOnlyList<string> Typed(JsonElement? content, JsonElement? origin)
    {
        if (Framed(origin) is { } framed) return [framed];
        var skills = origin.Field("skillActivations").Items().ToList();
        if (content is not { ValueKind: JsonValueKind.Array }) return Texts(content).ToList();
        var parts = content.Items().Where(p => p.Field("type").Text() == "text").Select(p => (Text: CodexChats.Whole(p.Field("text")), From: p.Field("meta").Field("source").Text())).ToList();
        // Older versions didn't mark them. They come first.
        var unmarked = parts.Any(p => p.From == OfSkill) ? 0 : skills.Count;
        var typed = parts.Where(p => p.From is null ? unmarked-- <= 0 : p.From is not (OfSkill or OfHook)).Select(p => WithoutMarks(p.Text)).Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
        return typed.Count > 0 || skills.Count == 0 ? typed : [string.Join(" ", skills.Select(s => Command(s, "", "skill")))];
    }
    private const string OfSkill = "skill activation", OfHook = "user prompt submit hook";

    /// A file that was sent or named with "@" has a mark that Kimi made, with what is in it.
    private static string WithoutMarks(string text)
    {
        text = Smaller().Replace(text, "");
        if (SentFile().IsMatch(text)) return "";
        if (Named().Match(text) is not { Success: true } named) return text;
        var name = WebUtility.HtmlDecode(named.Groups["name"].Value);
        if (name.Length > 0) return "@" + name;
        var place = WebUtility.HtmlDecode(named.Groups["uri"].Value);
        return "@" + (Uri.UnescapeDataString(place.Split('?', '#')[0].TrimEnd('/').Split('/')[^1]) is { Length: > 0 } last ? last : place);
    }
    [GeneratedRegex("<system>Image compressed to fit model limits:.*?</system>", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Smaller();
    [GeneratedRegex(@"\A\s*<(image|video|audio|file)\b[^>]*?\bpath=""[^""]*""[^>]*>(?:</\1>)?\s*\z", RegexOptions.CultureInvariant)]
    private static partial Regex SentFile();
    [GeneratedRegex(@"\A(?:<resource uri=""(?<uri>[^""]*)"">.*</resource>|<resource_link uri=""(?<uri>[^""]*)"" name=""(?<name>[^""]*)"" />)\z", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Named();

    private static IEnumerable<ChatStep> Loop(JsonElement? what) => what.Field("type").Text() switch
    {
        "content.part" when what.Field("part") is { } part => Part(part),
        "tool.call" => [Tool(what.Field("name").Text(), what.Field("args") ?? what.Field("argsRaw"), what.Field("toolCallId").Text())],
        "tool.result" => Answer(what.Field("result").Field("output"), what.Field("result").Field("isError"), what.Field("toolCallId").Text() ?? ""),
        _ => [],
    };

    private static ChatStep Tool(string? name, JsonElement? input, string? call) => ChatSessions.Called(name ?? "", input, call ?? "");

    private static IEnumerable<ChatStep> Answer(JsonElement? output, JsonElement? isError, string call) =>
        Pictures(output).Select(_ => New(StepKind.Picture, "", "")).Append(New(StepKind.Result, "", string.Join("\n", Texts(output)), call) with { Failed = isError is { ValueKind: JsonValueKind.True } });

    private static IEnumerable<ChatStep> Part(JsonElement part) => part.Field("type").Text() switch
    {
        "text" => Texts(part).Select(t => New(StepKind.Reply, "", t)),
        // The model's maker asked for some thoughts not to be shown.
        "think" when part.Field("redacted") is not { ValueKind: JsonValueKind.True } && part.Field("hidden") is not { ValueKind: JsonValueKind.True } && part.Field("think").Text() is { } thought && !string.IsNullOrWhiteSpace(thought) => [New(StepKind.Thinking, "", thought)],
        _ => [],
    };

    /// A text by itself, a part with one, or a list of parts.
    private static IEnumerable<string> Texts(JsonElement? content) => (content switch
    {
        { ValueKind: JsonValueKind.Array } => content.Items().Where(p => p.Field("type").Text() == "text").Select(p => CodexChats.Whole(p.Field("text"))),
        { ValueKind: JsonValueKind.Object } => [CodexChats.Whole(content.Field("text"))],
        _ => [CodexChats.Whole(content)],
    }).Where(t => !string.IsNullOrWhiteSpace(t));

    /// Such as in a command typed with "!".
    private static string Unwrapped(string text) => WebUtility.HtmlDecode(Shell().Replace(text, "")).Trim();
    [GeneratedRegex("</?bash-(?:input|stdout|stderr)>", RegexOptions.CultureInvariant)]
    private static partial Regex Shell();

    /// In the line itself, or beside the record under the name of its content. Others are only named by an address, and nothing is loaded.
    private static IEnumerable<string> Pictures(JsonElement? content) => (content is { ValueKind: JsonValueKind.Array } ? content.Items() : [])
        .Where(p => p.Field("type").Text() == "image_url").Select(p => p.Field("imageUrl").Field("url").Text()).OfType<string>().Where(u => u.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || Blob().IsMatch(u));

    public override byte[]? Picture(JsonElement line, int part, string file)
    {
        var url = Pictures(line.Field("message").Field("content") ?? line.Field("event").Field("result").Field("output")).ElementAtOrDefault(part);
        if (url is null) return null;
        if (Blob().Match(url) is not { Success: true } blob) return FromText(url[(url.IndexOf(',') + 1)..]);
        var kept = new FileInfo(Path.Combine(Path.GetDirectoryName(file)!, "blobs", blob.Groups[1].Value));
        try { return kept.Exists && kept.Length <= LargestPicture && !Files.IsLink(kept.DirectoryName!) && !kept.Attributes.HasFlag(FileAttributes.ReparsePoint) ? File.ReadAllBytes(kept.FullName) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
    private const long LargestPicture = 64 << 20;

    internal static byte[]? FromText(string? data)
    {
        var bytes = new byte[data?.Length ?? 0];
        return data is not null && Convert.TryFromBase64String(data, bytes, out var length) && length > 0 ? bytes[..length] : null;
    }

    public override bool MayHoldSize(ReadOnlySpan<byte> line) => line.IndexOf("\"step.end\""u8) >= 0;

    public override ReplySize? SizeOf(JsonElement line, ChatPart part)
    {
        if (line.Field("event") is not { } what || what.Field("type").Text() != "step.end" || what.Field("usage") is not { } usage) return null;
        var sent = TokenRecords.Count(usage, "inputOther") + TokenRecords.Count(usage, "inputCacheRead") + TokenRecords.Count(usage, "inputCacheCreation");
        var written = TokenRecords.Count(usage, "output");
        return sent + written > 0 ? new(what.Field("uuid").Text() ?? $"{sent}/{written}", sent, written) : null;
    }

    private static ChatStep New(StepKind kind, string name, string text, string call = "") => ChatSessions.New(kind, name, text, call);
    private static ChatStep New(StepKind kind, Func<string> name, string text, string call = "") => ChatSessions.New(kind, name, text, call);
}
