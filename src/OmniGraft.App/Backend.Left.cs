using OmniGraft.Core;

namespace OmniGraft.App;

/// What agents left running.
internal partial interface IBackend
{
    /// As noted at the looks at the sessions. This takes none by itself.
    IReadOnlyList<LeftProgram> LeftPrograms(IReadOnlyList<Account> accounts);
    /// Only after the person agreed.
    LeftResult StopLeft(LeftProgram chosen, IReadOnlyList<Account> accounts);
}

internal sealed partial class LiveBackend
{
    private LeftWatch Left => field ??= new(store.Root, saves: true);

    /// Who works below whom can only be seen while it runs, so every look at the sessions notes it.
    private IReadOnlyList<Agent> Noted(IReadOnlyList<Agent> found)
    {
        // The sessions are shown whatever becomes of this.
        try { Left.Note(found); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        return found;
    }

    public IReadOnlyList<LeftProgram> LeftPrograms(IReadOnlyList<Account> accounts) { lock (agents) return Left.Look(accounts); }
    public LeftResult StopLeft(LeftProgram chosen, IReadOnlyList<Account> accounts) { lock (agents) return Left.Stop(chosen, agents.Look(accounts, default)); }
}
