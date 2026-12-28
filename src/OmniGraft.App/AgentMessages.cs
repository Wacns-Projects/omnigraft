using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A message that was sent, with when.</summary>
internal sealed class SentMessage(AgentMessage message, DateTimeOffset at)
{
    public AgentMessage Message { get; set; } = message;
    public DateTimeOffset At { get; } = at;
    /// Since when it is neither in Codex's list nor in the record.
    public DateTimeOffset? Missing { get; set; }
    /// Codex said that it has no such message waiting.
    public bool IsTaken { get; set; }
}

/// <summary>What was written and sent to one session.</summary>
internal sealed class AgentTalk(Agent agent)
{
    /// As it was listed last.
    public Agent Agent { get; private set; } = agent;
    /// What is in the box.
    public string Draft { get; set; } = "";
    /// What went wrong with the last thing that was tried.
    public string Problem { get; set; } = "";
    /// Such as "Sending…", while that goes on.
    public string Doing { get; set; } = "";
    /// The newest last.
    public List<SentMessage> Sent { get; } = [];

    public SentMessage? Waiting => Sent.Find(m => m.Message.State == MessageState.Waiting);
    /// Sent, and it isn't known yet whether Claude Code has it, or its settings hold it back. Another one meanwhile could come twice.
    public SentMessage? Unsure => Sent.Find(m => m.Message is ClaudeMessage { State: MessageState.Unknown or MessageState.Held });
    /// Something of the person's is still here, so its session is shown even when it isn't open any more.
    public bool IsInUse => Doing.Length > 0 || Draft.Trim().Length > 0 || Waiting is not null || Unsure is not null;
    /// What became of a message, or what went wrong with it. Its session need not be the chosen one.
    public bool HasNews => Problem.Length > 0 || Sent.Count > 0;
    public bool IsOver => !IsInUse && Sent.All(m => m.Message.IsOver);

    public void Listed(Agent now)
    {
        // It can take messages again, so what went wrong before is no longer so.
        if (now.IsOnScreen && !Agent.IsOnScreen) Problem = "";
        Agent = now;
    }

    public void Add(AgentMessage message, DateTimeOffset at)
    {
        Sent.RemoveAll(m => m.Message.IsOver);
        Sent.Add(new(message, at));
    }

    /// Into the box again, before what was begun since.
    public void GiveBack(string text) => Draft = Draft.Trim().Length == 0 ? text : $"{text}\n\n{Draft}";
}

/// <summary>What was written and sent to the sessions since OmniGraft began. It belongs to the app and not to a window, so that closing one forgets
/// nothing and can't send anything twice. Never saved. Used from the UI thread only.</summary>
internal sealed class AgentMessages
{
    private readonly Dictionary<string, AgentTalk> talks = [];

    public IReadOnlyCollection<AgentTalk> All => talks.Values;
    /// One thing at a time, for all sessions.
    public bool IsBusy => talks.Values.Any(t => t.Doing.Length > 0);
    public AgentTalk? Find(string key) => talks.GetValueOrDefault(key);
    public AgentTalk Of(Agent agent) => talks.TryGetValue(agent.Key, out var talk) ? talk : talks[agent.Key] = new(agent);

    public void Listed(IReadOnlyList<Agent> agents)
    {
        foreach (var talk in talks.Values) talk.Listed(agents.FirstOrDefault(a => a.Key == talk.Agent.Key) ?? talk.Agent with { IsOnScreen = false });
    }

    /// Forgets those that are over and aren't shown any more.
    public void Shown(IReadOnlyList<Agent> agents)
    {
        foreach (var gone in talks.Where(t => t.Value.IsOver && agents.All(a => a.Key != t.Key)).Select(t => t.Key).ToList()) talks.Remove(gone);
    }
}
