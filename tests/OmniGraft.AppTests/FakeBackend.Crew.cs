using OmniGraft.App;
using OmniGraft.Core;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    public IReadOnlyList<OwnAgent> OwnAgents { get; set; } = [];
    public IReadOnlyList<BoardCard> Board { get; set; } = [];
    public IReadOnlyList<OmniGraft.Core.AskedWork> AskedWork { get; set; } = [];
    public Dictionary<Guid, string> Memories { get; } = [];
    public bool BoardIsDamaged { get; set; }
    public Func<string, CancellationToken, Task<AgentAnswer>> Works { get; set; } = (_, _) => Task.FromResult(new AgentAnswer(true, "Made-up answer", "made-up", TimeSpan.FromSeconds(3)));
    public List<(string Account, string Prompt, string Folder, bool MayChange, AgentRun.With With)> Worked { get; } = [];
    public IReadOnlyList<OwnAgent> LoadOwnAgents() => OwnAgents;
    public void SaveOwnAgents(IReadOnlyList<OwnAgent> list) => OwnAgents = list;
    public IReadOnlyList<BoardCard> LoadBoard() => BoardIsDamaged ? throw new GraftException("Made-up damage") : Board;
    public void SaveBoard(IReadOnlyList<BoardCard> list) => Board = list;
    public IReadOnlyList<OmniGraft.Core.AskedWork> LoadAsked() => AskedWork;
    public void ClearAsked() => AskedWork = [];
    public string ReadMemory(Guid agent) => Memories.GetValueOrDefault(agent) ?? "";
    public void SaveMemory(Guid agent, string text) => Memories[agent] = text;
    public void AddMemory(Guid agent, string line) => Memories[agent] = $"{ReadMemory(agent)}- {line}\n";
    public void RemoveMemory(Guid agent) => Memories.Remove(agent);
    public Task<AgentAnswer> RunWorkAsync(Account account, string prompt, string folder, bool mayChange, TimeSpan most, AgentRun.With with, CancellationToken cancel) { lock (Worked) Worked.Add((account.Name, prompt, folder, mayChange, with)); return Works(prompt, cancel); }
    public Task<WorkCopy.Made> MakeCopyAsync(string project, string title, CancellationToken cancel) => Task.FromResult(new WorkCopy.Made(project + "-copy", "omnigraft/made-up"));
    public IReadOnlyList<string> LeftOut { get; set; } = [];
    public Task<IReadOnlyList<string>> LeftOutOfCopyAsync(string copy, CancellationToken cancel) => Task.FromResult(LeftOut);
    public Task RemoveCopyAsync(string project, string copy, CancellationToken cancel) => Task.CompletedTask;
}
