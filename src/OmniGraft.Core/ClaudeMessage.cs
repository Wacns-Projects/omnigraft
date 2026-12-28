using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>A message for a session of Claude Code that is open in a terminal, handed over by our program that stays with it. Claude Code doesn't answer
/// whether it takes one, so what becomes of it is read from the session's record.</summary>
public sealed record ClaudeMessage(Agent Agent, string Text, string Id) : AgentMessage(Agent, Text, Id)
{
    /// How long Claude Code may need to write down that it has the message.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    internal DateTimeOffset Sent { get; init; }
    /// It is lost, but the record doesn't say that Claude never read it.
    public bool IsUnsure { get; private init; }
    /// It is lost, because Claude Code emptied its list, such as when the person ended helper agents there.
    public bool IsDropped { get; private init; }
    public override bool IsOver => State is MessageState.Started or MessageState.Lost;

    /// It surely isn't one that a person has open in a terminal.
    public static bool IsElsewhere(Agent agent) => agent.Started is { } started && ClaudeSession.Of(TokenRecords.Home(agent.Home), agent.Process, started) is { IsInTerminal: false };

    /// Why none can be sent to that session, or null. Bypass is what our program saw when the session began, or null when none is there.
    public static string? WhyNot(Agent agent, ClaudeBypass? bypass, IEnumerable<Agent> all)
    {
        if (agent is not { Home.Provider: Provider.Claude, Process: > 0, Started: not null, Chat: not null }) return Phrase.Of("Nothing can be sent before the first message in its terminal.");
        if (bypass is null) return Phrase.Of("OmniGraft can't reach this session. Messages work in sessions that begin after you turn them on, so close it and resume it.");
        // Both write one record, and each message would show in only one of them.
        if (all.Count(a => a.Id == agent.Id && a.Home.Provider == Provider.Claude) > 1 || IsOpenTwice(agent)) return Phrase.Of("This conversation is open in two terminals. Close one of them first.");
        return ClaudeSettings.LetsIn(TokenRecords.Home(agent.Home), agent.Folder) switch
        {
            false => Phrase.Of("The settings of Claude Code let no messages in (crossSessionInbound)."),
            null when bypass != ClaudeBypass.No => Phrase.Of("This session may work without asking you for permission, or OmniGraft can't be sure, so nothing is sent to it. To allow it, set crossSessionInbound to \"accept\" in the settings of Claude Code."),
            _ => null,
        };
    }

    /// The list has one line for a conversation, whatever shows it.
    private static bool IsOpenTwice(Agent agent)
    {
        try
        {
            return Directory.EnumerateFiles(Path.Combine(TokenRecords.Home(agent.Home), "sessions"), "*.json").Count(f => JsonFields.ReadFile(f) is { } about && about.Field("sessionId").Text() == agent.Id
                && int.TryParse(Path.GetFileNameWithoutExtension(f), out var process) && AgentWatch.StartOf(process) is { } start && long.TryParse(about.Field("procStart").Text(), out var begun) && begun == start.ToFileTime()) > 1;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    /// Say hands it to our program in that session, and is false when Claude Code surely didn't take it.
    public static async Task<ClaudeMessage> SendAsync(Agent agent, string text, DateTimeOffset now, Func<Agent, SayText, Task<bool>> say)
    {
        text = Tidy(text);
        var read = new FileInfo(agent.Chat!.File).Length;
        var id = Guid.NewGuid().ToString("N");
        if (!await say(agent, new(id, agent.Id, text))) throw new GraftException(Phrase.Of("Claude Code didn't take the message."));
        return new(agent, text, id) { Read = read, Sent = now };
    }

    public override AgentMessage Look()
    {
        var isOpen = Agent is { Process: > 0, Started: { } start } && AgentWatch.StartOf(Agent.Process) == start;
        return Look(DateTimeOffset.Now, isOpen, isOpen && ClaudeSession.Of(TokenRecords.Home(Agent.Home), Agent.Process, Agent.Started!.Value) is { } its && its.Id != Agent.Id);
    }

    /// HasMoved: its terminal shows another conversation, such as after /clear, which Claude Code does only after what waits.
    internal AgentMessage Look(DateTimeOffset now, bool isOpen, bool hasMoved = false)
    {
        if (IsOver) return this;
        // Whether it is open was asked before, so a message that was read at the last moment is still found.
        var its = Follow();
        if (its?.IsOver == true || isOpen && !hasMoved) return its ?? this;
        // The record can be written, moved or deleted just now.
        if (now - Sent < Patience && (its is null || hasMoved)) return its ?? this;
        // Claude Code forgets those that still wait when it ends.
        return now - Sent < TimeSpan.FromSeconds(2) ? its ?? this : (its ?? this) with { State = MessageState.Lost, IsUnsure = its is null || hasMoved };
    }

    /// Null when the record can't be read just now.
    private ClaudeMessage? Follow()
    {
        var now = this;
        try
        {
            using var stream = ChatFiles.Open(Agent.Chat!.File, out _);
            if (!stream.CanSeek || stream.Length < Read) return null;
            stream.Seek(Read, SeekOrigin.Begin);
            var read = TokenRecords.EachLine(stream, (line, _) =>
            {
                if (line.IsEmpty || TokenRecords.Parse(line) is not { } parsed) return true;
                using (parsed) now = now.After(parsed.RootElement);
                return !now.IsOver;
            }, default);
            return now with { Read = Read + read };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
    }

    /// The person can type the same words there, so only an entry that says it came from outside counts as this one.
    private ClaudeMessage After(JsonElement entry)
    {
        static bool IsFromOutside(JsonElement? its) => its.Field("origin").Field("kind").Text() == "peer";
        switch (entry.Field("type").Text())
        {
            case "queue-operation" when entry.Field("operation").Text() == "enqueue" && State == MessageState.Unknown && Same(entry.Field("content").Text()) == Same(Text): return this with { State = MessageState.Waiting };
            case "queue-operation" when entry.Field("operation").Text() == "remove" && State == MessageState.Waiting && entry.Field("reason").Text() == "cleared_on_cancel" && Same(entry.Field("content").Text()) == Same(Text):
                return this with { State = MessageState.Lost, IsDropped = true };
            // This one doesn't say which.
            case "queue-operation" when entry.Field("operation").Text() == "remove" && State == MessageState.Waiting && entry.Field("reason").Text() == "dropped_by_hook": return this with { State = MessageState.Lost, IsUnsure = true };
            case "user" when IsFromOutside(entry) && Has(WordsOf(entry.Field("message").Field("content"))): return this with { State = MessageState.Started };
            case "attachment" when entry.Field("attachment") is var its && its.Field("type").Text() == "queued_command" && IsFromOutside(its) && Has(WordsOf(its.Field("prompt"))): return this with { State = MessageState.Started };
            case "system" when State == MessageState.Unknown && IsHeld(entry.Field("content").Text() ?? ""): return this with { State = MessageState.Held };
            default: return this;
        }
    }

    /// It comes with a sentence before and after, on lines of their own.
    private bool Has(string words) => $"\n{Same(words)}\n".Contains($"\n{Same(Text)}\n");
    /// Such as: Held peer message — from an unidentified session; preview: «Hello» — not delivered to Claude (1 held).
    private bool IsHeld(string said)
    {
        // The preview is the first line without quotes and brackets.
        static string Bare(string text) => string.Concat(text.Where(char.IsLetterOrDigit).Take(40));
        if (!said.StartsWith("Held peer message") || said.IndexOf('«') is not (>= 0 and var at)) return false;
        var end = said.LastIndexOf('»');
        var preview = Bare(said[at..(end > at ? end : said.Length)]);
        return Bare(Same(Text)).StartsWith(preview, StringComparison.Ordinal);
    }

    private static string WordsOf(JsonElement? content) => content is { ValueKind: JsonValueKind.Array } parts
        ? string.Concat(parts.EnumerateArray().Select(p => ((JsonElement?)p).Field("text").Text())) : content.Text() ?? "";

    /// Claude Code puts a backslash into tags that look like its own.
    private static string Same(string? text) => (text ?? "").ReplaceLineEndings("\n").Replace("<\\", "<").Trim();

    /// Long enough for Claude Code to have written something, if it took the message.
    public bool IsSilent(DateTimeOffset now) => State is MessageState.Unknown or MessageState.Held && now - Sent > Patience;
}
