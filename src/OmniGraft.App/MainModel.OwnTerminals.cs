using OmniGraft.Core;

namespace OmniGraft.App;

/// The terminals in a window of OmniGraft.
internal sealed partial class MainModel
{
    private TerminalsModel? ownTerminals;
    public TerminalsModel OwnTerminals => ownTerminals ??= Watched(new TerminalsModel(backend, RefuseWhileErasing), t => t.Running > 0);
    /// Shows their window, and says whether this PC can. Set by the running app.
    public Func<bool> ShowTerminals { get; set; } = () => true;

    /// What is wrong is said beside the account, so the window comes only when there is something in it.
    public async Task<string?> OpenHereAsync(AccountRow row)
    {
        var problem = await OwnTerminals.OpenAsync(row.Account);
        if (problem is null && !ShowTerminals()) problem = TerminalsWindow.Missing;
        if (problem is null) row.SayOpened(() => Phrase.Of("Opened a terminal in OmniGraft.")); else row.Opened = problem;
        row.OpenedAt = now();
        return problem;
    }

    /// A session that runs in one of them.
    internal bool GoToTerminal(Agent agent)
    {
        if (ownTerminals?.TabOf(agent.Process) is not { } tab) return false;
        ownTerminals.Select(tab);
        return ShowTerminals();
    }
}
