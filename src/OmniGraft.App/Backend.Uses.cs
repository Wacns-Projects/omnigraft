using OmniGraft.Core;

namespace OmniGraft.App;

/// What sessions and apps need of this PC.
internal sealed partial class LiveBackend
{
    private readonly UseWatch ofSessions = new(), ofApps = new();

    /// They are shown whatever becomes of this.
    private IReadOnlyList<Agent> Uses(IReadOnlyList<Agent> found)
    {
        try { return ofSessions.With(found); }
        catch (Exception e) when (e is not OutOfMemoryException) { return found; }
    }

    private IReadOnlyDictionary<int, ProgramUse> UsesOf(IReadOnlyList<int> programs)
    {
        if (programs.Count == 0) return new Dictionary<int, ProgramUse>();
        try { lock (ofApps) return ofApps.Of(programs); }
        catch (Exception e) when (e is not OutOfMemoryException) { return new Dictionary<int, ProgramUse>(); }
    }
}
