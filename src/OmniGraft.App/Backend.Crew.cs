using OmniGraft.Core;

namespace OmniGraft.App;

/// The person's own agents and the tasks on the board.
internal partial interface IBackend
{
    IReadOnlyList<OwnAgent> LoadOwnAgents();
    void SaveOwnAgents(IReadOnlyList<OwnAgent> list);
    IReadOnlyList<BoardCard> LoadBoard();
    void SaveBoard(IReadOnlyList<BoardCard> list);
    /// What connected assistants gave to agents.
    IReadOnlyList<AskedWork> LoadAsked();
    void ClearAsked();
    string ReadMemory(Guid agent);
    void SaveMemory(Guid agent, string text);
    void AddMemory(Guid agent, string line);
    void RemoveMemory(Guid agent);
    /// Uses the limits of the account.
    Task<AgentAnswer> RunWorkAsync(Account account, string prompt, string folder, bool mayChange, TimeSpan most, AgentRun.With with, CancellationToken cancel);
    Task<WorkCopy.Made> MakeCopyAsync(string project, string title, CancellationToken cancel);
    Task RemoveCopyAsync(string project, string copy, CancellationToken cancel);
    Task<IReadOnlyList<string>> LeftOutOfCopyAsync(string copy, CancellationToken cancel);
}

internal sealed partial class LiveBackend
{
    private OwnAgents OwnAgentList { get; } = new(AccountStore.DefaultRoot);
    private TaskBoard BoardList { get; } = new(AccountStore.DefaultRoot);
    private AskedWorks AskedList { get; } = new(AccountStore.DefaultRoot);
    public IReadOnlyList<OwnAgent> LoadOwnAgents() => OwnAgentList.Load();
    public void SaveOwnAgents(IReadOnlyList<OwnAgent> list) => OwnAgentList.Save(list);
    public IReadOnlyList<BoardCard> LoadBoard() => BoardList.Load();
    public void SaveBoard(IReadOnlyList<BoardCard> list) => BoardList.Save(list);
    public IReadOnlyList<AskedWork> LoadAsked() => AskedList.Load();
    public void ClearAsked() => AskedList.Save([]);
    public string ReadMemory(Guid agent) => AssistantMemory.Read(AccountStore.DefaultRoot, agent);
    public void SaveMemory(Guid agent, string text) => AssistantMemory.Save(AccountStore.DefaultRoot, agent, text);
    public void AddMemory(Guid agent, string line) => AssistantMemory.Add(AccountStore.DefaultRoot, agent, line);
    public void RemoveMemory(Guid agent) => AssistantMemory.Remove(AccountStore.DefaultRoot, agent);
    public Task<AgentAnswer> RunWorkAsync(Account account, string prompt, string folder, bool mayChange, TimeSpan most, AgentRun.With with, CancellationToken cancel) =>
        AgentRun.RunAsync(account, prompt, folder, mayChange, new(AccountStore.DefaultRoot), most, cancel, with: with);
    public Task<WorkCopy.Made> MakeCopyAsync(string project, string title, CancellationToken cancel) => WorkCopy.MakeAsync(project, title, cancel);
    public Task RemoveCopyAsync(string project, string copy, CancellationToken cancel) => WorkCopy.RemoveAsync(project, copy, cancel);
    public Task<IReadOnlyList<string>> LeftOutOfCopyAsync(string copy, CancellationToken cancel) => WorkCopy.LeftOutAsync(copy, cancel);
}

/// Nothing is started or written.
internal partial class DemoBackend
{
    private IReadOnlyList<OwnAgent> ownAgents = [];
    private IReadOnlyList<BoardCard> board = [];
    private readonly Dictionary<Guid, string> memories = [];
    internal IReadOnlyList<AskedWork> Asked { get; set; } = [];
    public IReadOnlyList<OwnAgent> LoadOwnAgents() { lock (gate) return ownAgents; }
    public void SaveOwnAgents(IReadOnlyList<OwnAgent> list) { lock (gate) ownAgents = list; }
    public IReadOnlyList<BoardCard> LoadBoard() { lock (gate) return board; }
    public void SaveBoard(IReadOnlyList<BoardCard> list) { lock (gate) board = list; }
    public IReadOnlyList<AskedWork> LoadAsked() => Asked;
    public void ClearAsked() => Asked = [];
    public string ReadMemory(Guid agent) { lock (gate) return memories.GetValueOrDefault(agent) ?? ""; }
    public void SaveMemory(Guid agent, string text) { lock (gate) memories[agent] = text; }
    public void AddMemory(Guid agent, string line) => SaveMemory(agent, $"{ReadMemory(agent)}- {line}\n");
    public void RemoveMemory(Guid agent) { lock (gate) memories.Remove(agent); }
    public Task<AgentAnswer> RunWorkAsync(Account account, string prompt, string folder, bool mayChange, TimeSpan most, AgentRun.With with, CancellationToken cancel) =>
        Task.FromResult(new AgentAnswer(true, Phrase.Of("The demo asks nobody. An answer would stand here."), null, TimeSpan.FromSeconds(2)));
    public Task<WorkCopy.Made> MakeCopyAsync(string project, string title, CancellationToken cancel) => Task.FromResult(new WorkCopy.Made(project + @"-copies\task", "omnigraft/task"));
    public Task RemoveCopyAsync(string project, string copy, CancellationToken cancel) => Task.CompletedTask;
    public Task<IReadOnlyList<string>> LeftOutOfCopyAsync(string copy, CancellationToken cancel) => Task.FromResult<IReadOnlyList<string>>([]);
}
