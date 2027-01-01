using OmniGraft.Core;

namespace OmniGraft.App;

/// Prompts that go to an account at a time the person chose.
internal partial interface IBackend
{
    IReadOnlyList<PlannedWork> LoadPlanned();
    void SavePlanned(IReadOnlyList<PlannedWork> list);
    /// Uses the limits of the account.
    Task<AgentAnswer> RunPlannedAsync(Account account, PlannedWork its, CancellationToken cancel);
    /// The app's own remote control for one folder, in a terminal.
    void OpenRemote(Account account, string folder);
    /// The http proxies that answer on this PC.
    Task<IReadOnlyList<string>> FindProxiesAsync(CancellationToken cancel);
    /// The networks this PC is connected to now.
    IReadOnlyList<PcNetwork> Networks();
}

internal sealed partial class LiveBackend
{
    public void OpenRemote(Account account, string folder) => Opener.OpenRemote(account, folder);
    public Task<IReadOnlyList<string>> FindProxiesAsync(CancellationToken cancel) => Task.Run(() => LocalProxy.FindAsync(cancel), cancel);
    public IReadOnlyList<PcNetwork> Networks() => AccountNetwork.Now();
    private PlannedWorks PlannedList { get; } = new(AccountStore.DefaultRoot);
    public IReadOnlyList<PlannedWork> LoadPlanned() => PlannedList.Load();
    public void SavePlanned(IReadOnlyList<PlannedWork> list) => PlannedList.Save(list);
    public Task<AgentAnswer> RunPlannedAsync(Account account, PlannedWork its, CancellationToken cancel) =>
        AgentRun.RunAsync(account, its.Prompt, its.Folder, its.MayChange, new(AccountStore.DefaultRoot), TimeSpan.FromMinutes(its.Minutes), cancel);
}

/// Nothing is started.
internal partial class DemoBackend
{
    public void OpenRemote(Account account, string folder) => OpenTerminal(account, folder);
    public Task<IReadOnlyList<string>> FindProxiesAsync(CancellationToken cancel) => Task.FromResult<IReadOnlyList<string>>(["http://127.0.0.1:7890"]);
    public IReadOnlyList<PcNetwork> Networks() => [new("network|7b1c3f0e-55d2-4c0e-9d5e-3f2a8f0b1c11|Office", "Office", false), new("vpn|Company VPN", "Company VPN", true)];
    private IReadOnlyList<PlannedWork> planned = [];
    public IReadOnlyList<PlannedWork> LoadPlanned() { lock (gate) return planned; }
    public void SavePlanned(IReadOnlyList<PlannedWork> list) { lock (gate) planned = list; }
    public Task<AgentAnswer> RunPlannedAsync(Account account, PlannedWork its, CancellationToken cancel) =>
        Task.FromResult(new AgentAnswer(true, Phrase.Of("The demo asks nobody. An answer would stand here."), null, TimeSpan.FromSeconds(2)));
}
