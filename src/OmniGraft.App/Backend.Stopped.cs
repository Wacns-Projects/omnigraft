using OmniGraft.Core;

namespace OmniGraft.App;

/// Sessions that stopped in the middle of their work.
internal partial interface IBackend
{
    IReadOnlyList<StoppedSession> StoppedSessions(IReadOnlyList<Account> accounts, CancellationToken cancel);
    /// Opens each in a terminal, and says for each why not, or "".
    IReadOnlyList<string> ContinueStopped(IReadOnlyList<StoppedSession> chosen, IReadOnlyList<Account> accounts);
    void HideStopped(StoppedSession its);
}

internal sealed partial class LiveBackend
{
    private readonly Lock stopping = new();
    private StoppedWatch Stopped => field ??= new(store.Root);

    public IReadOnlyList<StoppedSession> StoppedSessions(IReadOnlyList<Account> accounts, CancellationToken cancel) => Reading.In(cancel, cancel => { lock (stopping) return Stopped.Look(accounts, cancel); });
    public IReadOnlyList<string> ContinueStopped(IReadOnlyList<StoppedSession> chosen, IReadOnlyList<Account> accounts) { lock (stopping) return Stopped.Continue(chosen, accounts, chat => Opener.Resume(chat)); }
    public void HideStopped(StoppedSession its) { lock (stopping) Stopped.Hide(its); }
}
