using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>What became of a message. Unknown: it was handed over, and is neither in Codex's list nor in the record now. Lost: it stayed so.</summary>
public enum MessageState { Unknown, Waiting, Started, Answered, Failed, Stopped, TakenBack, Lost }

/// <summary>A message for a session of Codex that is open in a terminal, left with Codex's own "codex queue". Codex takes it as the next prompt when
/// its turn is over. What becomes of it is read from Codex's list of waiting ones and from the session's record, so nothing more is asked of Codex.</summary>
public sealed partial record CodexMessage(Agent Agent, string Text, string Id)
{
    public const int Longest = 8000;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    public MessageState State { get; init; }
    /// Codex's own words when it couldn't answer.
    public string Problem { get; init; } = "";
    /// How far the record was read.
    internal long Read { get; init; }
    /// The last turn that began with a waiting message, and whether that was this one.
    internal string? Turn { get; init; }
    internal bool IsMine { get; init; }
    public bool IsOver => State is MessageState.Answered or MessageState.Failed or MessageState.Stopped or MessageState.TakenBack or MessageState.Lost;

    /// Why none can be left for that session, or null. Only the one on screen gets any: Codex would also start on a message for a conversation
    /// that was left with /new, or on a server without a window, where nobody sees what it does.
    public static string? WhyNot(Agent agent) => agent switch
    {
        { Home.Provider: not Provider.ChatGpt } or { IsOnScreen: false } or { Chat: null } => "It isn't known whether this session is open in a terminal.",
        // Codex would start on the message, and the choice below the plan would stay and mean something else. A "no" to the plan isn't in the record.
        { HasPlan: true } => "Codex ended with a plan. Write something there first, and then messages can be sent again.",
        _ => null,
    };

    /// The same terminal has other conversations open, such as after /new. Then it may show one of those, and Codex would work on this one unseen.
    /// Helpers count too, because nothing tells them apart. It is so as well when it can't be told.
    public static bool MayBeUnseen(Agent agent)
    {
        try
        {
            var its = AgentWatch.LockOf(agent.Home, agent.Id);
            return FileHolder.All(Directory.GetFiles(Path.GetDirectoryName(its)!, "*.lock").Where(f => !Files.Same(f, its)).ToArray())?.Contains(agent.Server > 0 ? agent.Server : agent.Terminal) != false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    public static async Task<CodexMessage> SendAsync(Agent agent, string text)
    {
        if (WhyNot(agent) is { } why) throw new GraftException(why);
        text = text.Trim().ReplaceLineEndings("\n");
        if (text.Length is 0 or > Longest || text.Contains('\0')) throw new GraftException($"A message can have 1 to {Longest} letters.");
        var read = new FileInfo(agent.Chat!.File).Length;
        // The very program that has the session open, because another version could change the list for its own needs.
        var exe = ProgramOf(agent.Terminal) ?? throw new GraftException("Codex has closed this session.");
        if (!agent.Home.IsDefault) CodexSandbox.LockLogin(agent.Home.HomeDir!);
        // With "=", so that a text that begins with a dash is still a text.
        var (code, said, error) = await Usage.RunCodexAsync(agent.Home, exe, ["queue", "--thread", agent.Id, $"--message={text}"], Patience,
            "Codex didn't confirm the message in time. Look in its terminal whether it came before you send it again.");
        if (code != 0) throw new GraftException(error.Contains("unrecognized subcommand", StringComparison.OrdinalIgnoreCase) ? "This version of Codex takes no messages. Update it, and open the session again."
            : error.Contains("is archived", StringComparison.OrdinalIgnoreCase) ? "This conversation is in Codex's archive." : "Codex didn't take the message.");
        var id = Confirmed().Match(said) is { Success: true } match ? match.Groups[1].Value : "";
        // Another version can say it in other words, and then it can't be followed.
        return new(agent, text, id) { State = id.Length > 0 ? MessageState.Waiting : MessageState.Unknown, Read = read };
    }

    [GeneratedRegex("Queued message ([0-9a-fA-F-]{36}) ")] private static partial Regex Confirmed();

    private static string? ProgramOf(int process)
    {
        try
        {
            using var its = Process.GetProcessById(process);
            return its.MainModule?.FileName is { } file && Path.GetFileName(file).Equals("codex.exe", StringComparison.OrdinalIgnoreCase) ? file : null;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return null; }
    }

    /// The same message as it is now.
    public CodexMessage Look()
    {
        if (IsOver || Id.Length == 0) return this;
        var isWaiting = IsWaiting();
        // Read after that, so that one that was just taken is found here.
        if (isWaiting is true) return this with { State = MessageState.Waiting };
        // A record that can't be read says nothing, least of all that Codex didn't start.
        if (Follow() is not { } now) return this;
        // Codex can be busy for a while between taking one and writing down which it was.
        return now is { State: MessageState.Waiting, Turn: null } && isWaiting is false ? now with { State = MessageState.Unknown } : now;
    }

    /// Null when the list can't be read just now, or is somewhere else, which says nothing.
    private bool? IsWaiting()
    {
        var file = Path.Combine(TokenRecords.Home(Agent.Home), "queue_1.sqlite");
        try
        {
            using var list = Sqlite.Open(file);
            return list.Read("SELECT 1 FROM queued_items WHERE id = ?1", _ => true, Id).Count > 0;
        }
        catch (IOException) { return null; }
    }

    /// Null when the record can't be read just now.
    private CodexMessage? Follow()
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

    private CodexMessage After(System.Text.Json.JsonElement entry)
    {
        if (entry.Field("type").Text() != "event_msg") return this;
        var what = entry.Field("payload");
        var turn = what.Field("turn_id").Text();
        switch (what.Field("type").Text())
        {
            case "task_started" when what.Field("turn_attribution").Field("turn_trigger").Text() == "queue": return this with { Turn = turn, IsMine = false };
            case "item_completed" when turn is not null && turn == Turn && what.Field("item") is var item && item.Field("type").Text() == "UserMessage":
                // It can have others from this list before it.
                var said = item.Field("content") is { ValueKind: System.Text.Json.JsonValueKind.Array } parts ? string.Concat(parts.EnumerateArray().Select(p => ((System.Text.Json.JsonElement?)p).Field("text").Text())) : "";
                return said.ReplaceLineEndings("\n").Trim() == Text ? this with { IsMine = true, State = MessageState.Started } : this;
            case "task_complete" when IsMine && turn == Turn:
                return what.Field("error") is { ValueKind: System.Text.Json.JsonValueKind.Object } error ? this with { State = MessageState.Failed, Problem = ClaudeChats.OneLine(error.Field("message").Text() ?? "") } : this with { State = MessageState.Answered };
            case "turn_aborted" when IsMine && (turn ?? Turn) == Turn: return this with { State = MessageState.Stopped };
            case "task_complete" or "turn_aborted" when (turn ?? Turn) == Turn: return this with { Turn = null };
            default: return this;
        }
    }

    /// False when Codex had begun already.
    public Task<bool> TakeBackAsync()
    {
        // Once it is closed, no other version is at the list.
        var exe = ProgramOf(Agent.Terminal) ?? Apps.FindCli(Provider.ChatGpt) ?? throw Apps.Missing(Provider.ChatGpt);
        return Usage.WithCodexAsync(more => Usage.CodexStart(Agent.Home, exe, more), Patience, "Codex didn't give the message back.",
            async ask => (await ask("thread/queue/delete", new { threadId = Agent.Id, queuedSubmissionId = Id })).GetProperty("deleted").GetBoolean(), Agent.Home, tries: true);
    }
}
