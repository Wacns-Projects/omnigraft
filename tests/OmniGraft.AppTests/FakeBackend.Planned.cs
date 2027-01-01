using OmniGraft.App;
using OmniGraft.Core;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    public IReadOnlyList<PlannedWork> Planned { get; set; } = [];
    public IReadOnlyList<PlannedWork> LoadPlanned() => Planned;
    public void SavePlanned(IReadOnlyList<PlannedWork> list) => Planned = list;
    public List<(string Account, string Folder)> Remote { get; } = [];
    public void OpenRemote(Account account, string folder) => Remote.Add((account.Name, folder));
    public IReadOnlyList<string> Proxies { get; set; } = [];
    public Task<IReadOnlyList<string>> FindProxiesAsync(CancellationToken cancel) => Task.FromResult(Proxies);
    public PastMap Past { get; set; } = new([], 0);
    public PastMap MapPastWork(IReadOnlyList<Chat> chats, IProgress<double> progress, CancellationToken cancel) { progress.Report(1); return Past; }
    public List<PcNetwork> Connected { get; } = [];
    public IReadOnlyList<PcNetwork> Networks() => [.. Connected];
    public List<(string Account, string Prompt)> Ran { get; } = [];
    public Func<CancellationToken, Task<AgentAnswer>> PlannedAnswers { get; set; } = _ => Task.FromResult(new AgentAnswer(true, "Made-up answer", null, TimeSpan.FromSeconds(1)));
    public Task<AgentAnswer> RunPlannedAsync(Account account, PlannedWork its, CancellationToken cancel) { lock (Ran) Ran.Add((account.Name, its.Prompt)); return PlannedAnswers(cancel); }
}
