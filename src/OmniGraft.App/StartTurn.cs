using System.Diagnostics;

namespace OmniGraft.App;

/// <summary>Only one OmniGraft runs at a time. One that is started meanwhile has the first one show its window, or takes its place when that one is just ending.</summary>
internal static class StartTurn
{
    /// Ending can wait for a question of Claude Code or Codex to be handed back.
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(8);

    /// True when the turn is this one's, which then has to give it back.
    public static bool TryTake(Mutex only, TimeSpan wait)
    {
        try { return only.WaitOne(wait); }
        // The one before ended without giving it back.
        catch (AbandonedMutexException) { return true; }
    }

    /// Asks the first one for its window. True when that one ended instead, so that it is this one's turn.
    /// One that neither answers nor ends, such as an older version, still has the turn.
    public static bool AskOrTake(Mutex only, EventWaitHandle shown, EventWaitHandle answered, TimeSpan wait)
    {
        answered.Reset();
        shown.Set();
        try { return WaitHandle.WaitAny([only, answered], wait) == 0; }
        catch (AbandonedMutexException) { return true; }
    }

    /// The same for something to hand over, which is tried until one of both works. Null when neither did.
    public static bool? HandOverOrTake(Mutex only, Func<bool> handOver, TimeSpan wait)
    {
        var waited = Stopwatch.StartNew();
        do
        {
            if (handOver()) return false;
            if (TryTake(only, TimeSpan.Zero)) return true;
        }
        while (waited.Elapsed < wait);
        return null;
    }
}
