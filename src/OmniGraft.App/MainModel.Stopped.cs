using OmniGraft.Core;

namespace OmniGraft.App;

/// For the sessions that stopped at a limit.
internal sealed partial class MainModel
{
    private StoppedModel Stopped() => new(backend, () => Counted, now) { RoomOf = RoomOf, Resumed = resumed };

    /// From the figures that are here already. "" when they don't say, such as when they are older than the stop.
    internal string RoomOf(StoppedSession its)
    {
        if (AllRows.FirstOrDefault(r => r.Account.Provider == its.Chat.Home.Provider && r.Account.DataDir == its.Chat.Home.DataDir)?.Newest is not { ReadAt: { } read, Stopped: null } row) return "";
        var at = now();
        var full = row.RawLimits.Where(l => l is { Extra: false, Covers: null, Remaining: <= 0 }).ToList();
        if (full.Any(l => l.Resets is null)) return Phrase.Of("still at its limit");
        if (full.Select(l => l.Resets!.Value).Where(r => r > at).DefaultIfEmpty().Max() is var until && until != default) return Phrase.Of($"room again {Wording.In(until, at)}");
        // One for a single model or kind of work can be what stopped it. The record doesn't say which one it was.
        if (row.RawLimits.FirstOrDefault(l => (l.Extra || l.Covers is not null) && l.Remaining <= 0 && !(l.Resets <= at)) is { } other)
            return other.Resets is { } back ? Phrase.Of($"its limit “{Wording.LimitName(other.Name)}” is used up, room again {Wording.In(back, at)}") : Phrase.Of($"its limit “{Wording.LimitName(other.Name)}” is used up");
        return full.Count > 0 || read > its.At && !row.IsUnpaid && row.Refused is null && row.RawLimits.Any(l => l is { Extra: false, Covers: null, Remaining: > 0 }) ? Phrase.Of("there is room again") : "";
    }
}
