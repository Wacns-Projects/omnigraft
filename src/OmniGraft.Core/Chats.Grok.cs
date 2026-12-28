using System.Text.Json;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>The conversations of Grok Build, as its public source of 1.0.45 writes them: sessions/FOLDER/ID/summary.json has the title, folder and times, and updates.jsonl
/// the conversation. A helper agent has a session of its own, which subagents/ID/meta.json in the first one names.</summary>
internal sealed partial class GrokChats : ChatReader
{
    [GeneratedRegex(@"<(fork|resume)-context>.*?</\1-context>\s*", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Context();

    public override ChatList List(Account account, CancellationToken cancel) => ChatSessions.List(account, folder =>
    {
        if (ChatSessions.About(Path.Combine(folder.FullName, "summary.json")) is not { } about) return null;
        // Those of helper agents, and those that Grok hides itself.
        if (about.Field("hidden") is { ValueKind: var hidden and (JsonValueKind.True or JsonValueKind.False) } ? hidden == JsonValueKind.True : about.Field("session_kind").Text()?.StartsWith("subagent", StringComparison.Ordinal) == true) return null;
        var isEmpty = about.Field("num_messages").Number() is null or 0;
        var given = about.Field("generated_title").Text() is { } its && !string.IsNullOrWhiteSpace(its) ? its : null;
        // Except for a name that somebody chose, it can hold what Grok put around the first prompt.
        var title = CodexChats.OneLine(given is not null && about.Field("title_is_manual") is { ValueKind: JsonValueKind.True } ? given : TitleFrom(given ?? about.Field("session_summary").Text() ?? ""));
        // Opened and closed again without a word. Grok doesn't list these either.
        if (isEmpty && title.Length == 0 && about.Field("parent_session_id") is null && about.Field("forked_at") is null) return null;
        if (ChatOf(account, folder, about, title) is not { } chat) return isEmpty ? null : throw new InvalidDataException("The record is missing.");
        return title.Length > 0 ? chat : chat with { Title = ChatSessions.FirstPrompt(chat, new GrokChats(), cancel) };
    }, cancel);

    private static Chat? ChatOf(Account home, DirectoryInfo folder, JsonElement? about, string title) => new FileInfo(Path.Combine(folder.FullName, "updates.jsonl")) is not { Exists: true } file ? null
        : new(home, folder.Name, file.FullName, title, ChatSessions.FolderOf(about.Field("info").Field("cwd").Text() ?? ""), (about.Field("last_active_at") ?? about.Field("updated_at")).Date() ?? file.LastWriteTimeUtc)
        { Started = about.Field("created_at").Date(), Branch = about.Field("head_branch").Text() ?? "", Size = file.Length };

    public override IReadOnlyList<Chat> Helpers(Chat chat, IReadOnlyCollection<string> calls, CancellationToken cancel)
    {
        var named = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        var place = new DirectoryInfo(Path.Combine(Path.GetDirectoryName(chat.File)!, "subagents"));
        if (!place.Exists || Files.IsLink(place.FullName)) return [];
        foreach (var folder in ChatSessions.Below(place))
        {
            cancel.ThrowIfCancellationRequested();
            try { if (ChatSessions.About(Path.Combine(folder.FullName, "meta.json")) is { } meta && meta.Field("child_session_id").Text() is { } id && ChatResume.IsId(id)) named.TryAdd(id, meta); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
        }
        if (named.Count == 0) return [];
        var found = new List<Chat>();
        // It can have worked in another folder than the one that started it.
        foreach (var folder in ChatSessions.Folders(chat.Home).Where(f => named.ContainsKey(f.Name)).DistinctBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            var meta = named[folder.Name];
            JsonElement? about = null;
            try { about = ChatSessions.About(Path.Combine(folder.FullName, "summary.json")); }
            // Its record is what counts.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
            if (ChatOf(chat.Home, folder, about, CodexChats.OneLine(meta.Field("description").Text() ?? "")) is { } helper)
                found.Add(helper with { Started = meta.Field("started_at").Date() ?? helper.Started, OnlyRead = OnlyWithItsChat, Helper = new(folder.Name, meta.Field("subagent_type").Text() ?? "") });
        }
        return found.OrderBy(h => h.Started ?? h.Last).ToList();
    }

    /// Grok keeps the counts beside the conversation, since version 1.0.14.
    public override IEnumerable<string> CountsOf(Chat helper) => [Path.Combine(Path.GetDirectoryName(helper.File)!, "usage.json")];
    /// One that begins as a copy of another session has the turns of that one too, from before it was started.
    public override bool IsOwn(Chat helper, TokenUse use) => helper.Started is not { } started || use.At >= started;

    // A run of chunks from the person is one prompt, and it ends with a line of any other kind.
    private bool isInRun, hasNumbers;
    private double? run;

    // The text of a skill comes right after the command that was typed. A search passes over lines, but asks about each one here.
    private bool isSkillNext, isSkill;

    public override bool MayHoldSteps(ReadOnlySpan<byte> line)
    {
        var isOfUser = line.IndexOf("\"user_message_chunk\""u8) >= 0;
        isSkill = isOfUser && isSkillNext;
        isSkillNext = isOfUser && !isSkill && (line.IndexOf("<command-name>"u8) >= 0 || line.IndexOf("\\u003ccommand-name"u8) >= 0 || line.IndexOf("\\u003Ccommand-name"u8) >= 0);
        if (line.IndexOf("_chunk\""u8) >= 0 || line.IndexOf("\"tool_call"u8) >= 0 || line.IndexOf("\"rewind_marker\""u8) >= 0 || line.IndexOf("\"auto_compact_completed\""u8) >= 0 || line.IndexOf("\"subagent_spawned\""u8) >= 0) return true;
        isInRun = false;
        return false;
    }

    public override Func<JsonElement, IEnumerable<ChatStep>> Steps(ChatPart part)
    {
        var turns = new ChatTurns();
        (isInRun, hasNumbers, run, isSkillNext, isSkill) = (false, false, null, false, false);
        return line =>
        {
            // Older versions wrote what is in "params" alone.
            var its = line.Field("params") ?? line;
            var at = its.Field("_meta").Field("agentTimestampMs").Number() is > 0 and < 253402300799000 and var ms ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms) : line.Field("timestamp").Date();
            if (its.Field("update") is not { } update) { isInRun = false; return []; }
            var isOfUser = update.Field("sessionUpdate").Text() == "user_message_chunk";
            if (!isOfUser) isSkillNext = false;
            var isOfPerson = isOfUser && update.Field("_meta").Field("hostTurn") is not { ValueKind: JsonValueKind.True };
            if (!isOfPerson) isInRun = false;
            else if (Begins(update.Field("_meta").Field("promptIndex").Number())) turns.Open();
            return StepsOf(update, isOfPerson && !(isSkill && !IsPicture(update.Field("content"))) && !IsOfApp(its, update), turns).Select(s => turns.Add(s) with { At = at }).ToList();
        };
    }

    /// Whether Grok can go back to this chunk, as it counts them: once they have numbers, only those with one.
    private bool Begins(double? number)
    {
        hasNumbers |= number is not null;
        var isNew = !isInRun || hasNumbers && number != run;
        (isInRun, run) = (true, isNew ? number : run);
        return isNew && (!hasNumbers || number is not null);
    }

    /// What wakes Grok by itself, by how the name of such a prompt begins.
    private static readonly string[] Wakers = ["task-completed-", "subagent-completed-", "parent-agent-message-", "workflow-completed-", "notifications-", "goal-summary-", "goal-classifier-nudge-", "scheduler-fired-", "plan-resume-"];

    /// Grok writes its own messages in the same place as those of the person.
    private static bool IsOfApp(JsonElement its, JsonElement update)
    {
        var (about, content) = (update.Field("_meta"), update.Field("content"));
        if (about.Field("hideFromScrollback") is { ValueKind: JsonValueKind.True } || content.Field("_meta").Field("displayAsCron") is { ValueKind: JsonValueKind.True }) return true;
        // The person can type while Grok works by itself, and then it has the name of that prompt too.
        if (about.Field("interjection") is not { ValueKind: JsonValueKind.True } && its.Field("_meta").Field("promptId").Text() is { } prompt && Wakers.Any(w => prompt.StartsWith(w, StringComparison.Ordinal))) return true;
        // Older versions didn't mark them.
        return content.Field("_meta").Field("displayText") is null && IsTextOfApp(CodexChats.Whole(content.Field("text")).Trim());
    }
    private static bool IsTextOfApp(string text) => text == "---" || text.StartsWith("<system-reminder>", StringComparison.Ordinal) || text.StartsWith("<monitor-event", StringComparison.Ordinal) || Events().IsMatch(text);

    /// Without anything typed in it, the first prompt is the title.
    private static string TitleFrom(string saved) => Reminder().Replace(saved, "").Trim() is var text && IsTextOfApp(text) ? "" : Typed(text);
    [GeneratedRegex("<system-reminder>.*?(?:</system-reminder>|\\z)", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Reminder();
    [GeneratedRegex(@"\A[0-9][^\n]* monitor events from [^\n]* \(use ", RegexOptions.CultureInvariant)]
    private static partial Regex Events();

    /// As the person saw it. Grok can add to what was typed, and then keeps that too.
    private static IReadOnlyList<string> Typed(JsonElement? content)
    {
        var about = content.Field("_meta");
        // Several that waited are sent as one.
        if (about.Field("combinedDisplayTexts").Items().Select(t => ((JsonElement?)t).Text() ?? "").Where(t => t.Length > 0).ToList() is { Count: > 1 } several) return several;
        if (about.Field("displayText").Text() is { } shown) return [Context().Replace(shown, "")];
        return [Typed(Context().Replace(CodexChats.Whole(content.Field("text")), ""))];
    }

    private static string Typed(string text)
    {
        if (Between(text, "<command-name>", "</command-name>") is { Length: > 0 } name)
            return $"{(Between(text, "<command-message>", "</command-message>") is { Length: > 0 } typed ? typed : "/" + name)} {(Between(text, "<command-args>", "</command-args>") ?? Between(text + "</command-args>", "<command-args>", "</command-args>"))?.Trim()}".TrimEnd();
        if (Skill().Match(text) is not { Success: true } skill) return text;
        const string input = "## Input\n";
        return $"{skill.Groups[1].Value} {(text.IndexOf(input, StringComparison.Ordinal) is >= 0 and var at ? text[(at + input.Length)..].Trim() : "")}".TrimEnd();
    }
    [GeneratedRegex(@"\A# (/\S+) -- ", RegexOptions.CultureInvariant)]
    private static partial Regex Skill();

    private static string? Between(string text, string open, string close) => text.IndexOf(open, StringComparison.Ordinal) is >= 0 and var at && text.IndexOf(close, at, StringComparison.Ordinal) is >= 0 and var end ? text[(at + open.Length)..end] : null;

    /// The turns only say how many were taken back. All else comes from this line alone.
    private static IEnumerable<ChatStep> StepsOf(JsonElement update, bool isOfPerson, ChatTurns turns)
    {
        var (content, call) = (update.Field("content"), update.Field("toolCallId").Text() ?? "");
        switch (update.Field("sessionUpdate").Text())
        {
            case "user_message_chunk":
                if (IsPicture(content)) return [New(StepKind.Picture, "", "") with { IsSent = isOfPerson }];
                var isCommand = content.Field("_meta").Field("bash_command") is not null;
                return Typed(content).SelectMany(t => Said(isOfPerson && !isCommand ? StepKind.Prompt : StepKind.Note, () => !isOfPerson ? Phrase.Of("Added by the app") : isCommand ? ChatStep.Typed : "", t));
            case "agent_message_chunk": return IsPicture(content) ? [New(StepKind.Picture, "", "")] : Said(StepKind.Reply, () => "", CodexChats.Whole(content.Field("text")));
            case "agent_thought_chunk": return Said(StepKind.Thinking, () => "", CodexChats.Whole(content.Field("text")));
            case "tool_call":
                var input = update.Field("rawInput");
                // What Grok's own servers do has nothing but a name for it.
                var called = ChatSessions.Called(update.Field("title").Text() ?? "", input.Field("backend") is null ? input : null, call);
                return IsOver(update) ? [called, Result()] : [called];
            // Before that it only tells the same again, and what came in so far.
            case "tool_call_update" when IsOver(update): return [Result()];
            case "rewind_marker": return [turns.BackTo(update.Field("target_prompt_index").Number() ?? -1)];
            case "auto_compact_completed": return [New(StepKind.Note, () => ChatStep.Shortened, "")];
            case "subagent_spawned": return [New(StepKind.Note, () => Phrase.Of("Helper agent"), (update.Field("description") ?? update.Field("subagent_type")).Text() ?? "", update.Field("child_session_id").Text() ?? "")];
            default: return [];
        }

        ChatStep Result()
        {
            var texts = content.Items().Select(c => CodexChats.Whole(c.Field("content").Field("text"))).Where(t => t.Length > 0).ToList();
            return New(StepKind.Result, "", texts.Count > 0 ? string.Join("\n", texts) : CodexChats.Asked(update.Field("rawOutput")), call) with { Failed = update.Field("status").Text() == "failed", IsDone = update.Field("status").Text() == "completed" };
        }
    }

    private static bool IsOver(JsonElement update) => update.Field("status").Text() is "completed" or "failed";
    private static IEnumerable<ChatStep> Said(StepKind kind, Func<string> name, string text) => string.IsNullOrWhiteSpace(text) ? [] : [New(kind, name, text)];
    private static bool IsPicture(JsonElement? content) => content.Field("type").Text() == "image" && content.Field("data").Text() is not null;

    public override byte[]? Picture(JsonElement line, int part, string file) => KimiChats.FromText((line.Field("params") ?? line).Field("update").Field("content").Field("data").Text());

    public override bool MayHoldSize(ReadOnlySpan<byte> line) => line.IndexOf("\"agent_message_chunk\""u8) >= 0 && line.IndexOf("\"totalTokens\""u8) >= 0 || line.IndexOf("\"auto_compact_completed\""u8) >= 0;

    /// Grok says only how full it is.
    public override ReplySize? SizeOf(JsonElement line, ChatPart part)
    {
        var its = line.Field("params") ?? line;
        var isShortened = its.Field("update").Field("sessionUpdate").Text() == "auto_compact_completed";
        var size = isShortened ? its.Field("update").Field("tokens_after").Number() : its.Field("_meta").Field("totalTokens").Number();
        return size is > 0 and < 1e12 and var tokens ? new("", (long)tokens, 0, IsEstimate: true)
        { IsShortened = isShortened, Before = isShortened && its.Field("update").Field("tokens_before").Number() is > 0 and < 1e12 and var before ? (long)before : null } : null;
    }

    private static ChatStep New(StepKind kind, string name, string text, string call = "") => ChatSessions.New(kind, name, text, call);
    private static ChatStep New(StepKind kind, Func<string> name, string text, string call = "") => ChatSessions.New(kind, name, text, call);
}
