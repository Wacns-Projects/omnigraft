namespace OmniGraft.Core;

/// <summary>What became of a message. Unknown: it was handed over, and nothing tells where it is now. Held: the settings of Claude Code keep it from Claude.
/// Lost: it stayed unknown, or the session ended before it was read.</summary>
public enum MessageState { Unknown, Waiting, Started, Answered, Failed, Stopped, TakenBack, Lost, Held }

/// <summary>A message that a person left for a session that is open.</summary>
public abstract record AgentMessage(Agent Agent, string Text, string Id)
{
    public const int Longest = 8000;

    public MessageState State { get; init; }
    /// The agent's own words when it couldn't answer.
    public string Problem { get; init; } = "";
    /// How far the record was read.
    internal long Read { get; init; }
    public abstract bool IsOver { get; }

    /// The same message as it is now.
    public abstract AgentMessage Look();

    protected static string Tidy(string text)
    {
        text = text.Trim().ReplaceLineEndings("\n");
        return text.Length is 0 or > Longest || text.Contains('\0') ? throw new GraftException(Phrase.Of($"A message can have 1 to {Longest} letters.")) : text;
    }
}
