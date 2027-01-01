using System.Text.Json.Serialization;

namespace OmniGraft.Core;

[JsonConverter(typeof(JsonStringEnumConverter<CardState>))]
public enum CardState { ToDo, Working, ToReview, Done }

/// <summary>A task on the board: what to do, who does it and how far it is. With a copy of its own, the agent works in a folder that Git made for it, on a branch of its own.</summary>
public sealed record BoardCard(Guid Id, string Title, string Text, AccountLink Account, string Folder)
{
    public const int LongestTitle = 120, MostCards = 500;
    public CardState State { get; init; }
    /// One of the person's own agents, whose role counts then.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Guid? Agent { get; init; }
    public bool MayChange { get; init; }
    public int Minutes { get; init; } = 30;
    public bool WantsCopy { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Copy { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Branch { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DateTimeOffset? Begun { get; init; }
    public PlannedEnd Ended { get; init; }
    public string Said { get; init; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Session { get; init; }

    [JsonIgnore] public string WorksIn => Copy ?? Folder;
    public BoardCard Begin(DateTimeOffset now) => this with { State = CardState.Working, Begun = now, Ended = PlannedEnd.None, Said = "", Session = null };
    public BoardCard Done(AgentAnswer answer) => this with { State = CardState.ToReview, Ended = answer.Done ? PlannedEnd.Done : PlannedEnd.Failed, Said = OwnAgent.Short(answer.Text, PlannedWork.LongestSaid), Session = answer.Session };
    public BoardCard Failed(string why) => this with { State = CardState.ToReview, Ended = PlannedEnd.Failed, Said = why };
    /// It was at work when OmniGraft ended.
    public BoardCard CutOff() => State == CardState.Working ? this with { State = CardState.ToReview, Ended = PlannedEnd.None } : this;
}

/// <summary>The tasks on the board, in board.json.</summary>
public sealed class TaskBoard(string root) : WorkList<BoardCard>(root, FileName)
{
    public const string FileName = "board.json";
    protected override Guid IdOf(BoardCard its) => its.Id;
    protected override bool IsUsable(BoardCard? c) => c is { Title: not null, Text.Length: > 0, Account.Key: not null, Folder: not null, Said: not null, Minutes: >= 1 and <= PlannedWork.MostMinutes } && c.Id != Guid.Empty && Enum.IsDefined(c.State) && Enum.IsDefined(c.Ended);
}

/// <summary>What one agent gave to another through OmniGraft, in asked.json, so that the person can look back.</summary>
public sealed record AskedWork(Guid Id, DateTimeOffset At, AccountLink Account, string Agent, string Folder, string Asked, bool MayChange, PlannedEnd Ended, string Said, int Seconds);

public sealed class AskedWorks(string root) : WorkList<AskedWork>(root, FileName)
{
    public const string FileName = "asked.json";
    public const int Most = 100;
    protected override Guid IdOf(AskedWork its) => its.Id;
    protected override bool IsUsable(AskedWork? a) => a is { Account.Key: not null, Agent: not null, Folder: not null, Asked: not null, Said: not null } && a.Id != Guid.Empty && Enum.IsDefined(a.Ended);

    /// Nothing else depends on it, so a list that can't be read or written doesn't stop the work.
    public void Note(AskedWork its)
    {
        try { Save([its, .. Load().Where(a => a.Id != its.Id).Take(Most - 1)]); }
        catch (GraftException) { }
    }
}
