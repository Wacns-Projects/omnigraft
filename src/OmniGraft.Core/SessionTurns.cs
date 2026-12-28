using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>What the lines of a record of Kimi or Grok say about its last turn and about what it asks the person, oldest first. As in the public sources of 2.11.1 and 1.0.45.</summary>
internal abstract class SessionTurns
{
    /// Null when no line said it.
    public bool? Works { get; private set; }
    public DateTimeOffset? At { get; private set; }
    /// When the last turn began, or null when that is too far back.
    public DateTimeOffset? Began { get; private set; }
    /// Its turn is over, and the next one begins by itself.
    public bool GoesOn { get; protected set; }
    /// Its turn is over, and what it began in the background goes on.
    public bool LeftSome { get; private set; }
    /// When each task began that has no end yet, by its ID.
    public Dictionary<string, DateTimeOffset?> Tasks { get; } = [];
    /// The last line that only a turn at work writes, since that turn began.
    public DateTimeOffset? Moved { get; protected set; }
    /// When the last turn ended with an error that the conversation doesn't have.
    public DateTimeOffset? Failed { get; protected set; }
    /// What it asked and has no answer to, by an ID.
    protected Dictionary<string, SessionWait> Asked { get; } = [];
    public IReadOnlyList<SessionWait> Waits => [.. Asked.Values];
    public abstract void Add(JsonElement line);

    public static SessionTurns For(Provider app) => app == Provider.Kimi ? new OfKimi() : new OfGrok();

    protected void Begin(DateTimeOffset? at) => (Works, At, Began, GoesOn, LeftSome, Moved, Failed) = (true, at, at, false, false, null, null);
    protected void End(DateTimeOffset? at, bool goesOn = false, bool leftSome = false) => (Works, At, GoesOn, LeftSome, Moved) = (false, at, goesOn, leftSome, null);

    /// It writes down what it asks and when that is over, also when nobody answered. A helper does so in its own record.
    private sealed class OfKimi : SessionTurns
    {
        public override void Add(JsonElement line)
        {
            var at = line.Field("time").Number() is > 0 and < 1e14 and var ms ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms) : (DateTimeOffset?)null;
            switch (line.Field("type").Text())
            {
                case "turn.prompt": Begin(at); break;
                case "turn.ended": End(at, line.Field("continuation").Text() == "turn", line.Field("continuation").Text() == "background"); break;
                case "task.started" when line.Field("info").Field("taskId").Text() is { } task: Tasks[task] = at; break;
                case "task.terminated" when line.Field("info").Field("taskId").Text() is { } task: Tasks.Remove(task); break;
                case "turn.cancel" when line.Field("target").Text() != "queued": End(at); break;
                // The third kind is a tool that another program runs, and asks the person nothing.
                case "interaction.request" when line.Field("id").Text() is { } id && line.Field("kind").Text() is "approval" or "question":
                    Asked[id] = new(line.Field("kind").Text() == "approval", at);
                    break;
                case "interaction.resolved" when line.Field("id").Text() is { } id: Asked.Remove(id); break;
            }
        }
    }

    private sealed class OfGrok : SessionTurns
    {
        private const string Permission = "permission";

        public override void Add(JsonElement line)
        {
            var (at, tool, type) = (line.Field("ts").Date(), line.Field("tool_name").Text(), line.Field("type").Text());
            // Others, such as those about its servers, come whenever a session is opened.
            if (type is "loop_started" or "phase_changed" or "tool_started" or "tool_completed" or "permission_requested" or "permission_resolved") Moved = at;
            switch (type)
            {
                case "turn_started":
                    Asked.Clear();
                    Begin(at);
                    break;
                case "turn_ended":
                    Asked.Clear();
                    End(at);
                    Failed = line.Field("outcome").Text() == "error" ? at : null;
                    break;
                // Written for each tool that needs one, before Grok has decided whether it asks the person. Where it allows all by itself, a hook or a rule can still make it ask.
                case "permission_requested": Asked[Permission] = new(true, at) { MayBeDecided = true }; break;
                case "permission_resolved": Asked.Remove(Permission); break;
                case "tool_started" when tool is "ask_user_question" or "exit_plan_mode": Asked[tool] = new(false, at); break;
                case "tool_completed" when tool is not null: Asked.Remove(tool); break;
                // The answers to all tools are there.
                case "loop_started": Asked.Clear(); break;
            }
        }
    }
}

/// <summary>Something that a session asked the person. MayBeDecided: the app may still decide it by itself, without the person.</summary>
internal sealed record SessionWait(bool IsPermission, DateTimeOffset? At) { public bool MayBeDecided { get; init; } }
