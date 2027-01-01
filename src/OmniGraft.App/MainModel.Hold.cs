using OmniGraft.Core;

namespace OmniGraft.App;

/// What is asked before an agent starts a helper, while little of its account's limits is left.
internal sealed partial class MainModel
{
    /// Older figures say too little about now.
    private static readonly TimeSpan HoldsFor = TimeSpan.FromHours(6);

    /// 0 for never.
    public int HoldAgentsBelow { get => Settings.HoldAgentsBelow; set => Choose(() => Settings.HoldAgentsBelow = value); }

    /// The limits below that level, by what was read last. Null when there is enough, or when it isn't known. It asks no service.
    internal string? LowOf(Account account)
    {
        if (HoldAgentsBelow is var least && least <= 0 || AllRows.FirstOrDefault(r => AppUpdate.IsSame(r.Account, account)) is not { LastSuccess: { } read } row) return null;
        if (QuotaCheck.Of(new(read, row.RawLimits) { Stopped = row.Stopped }, least, null, HoldsFor, null, now()).Result != Quota.TooLow) return null;
        var low = row.RawLimits.Where(l => !(l.Extra && l.Covers is not null) && l.Remaining < least && Figures.StillHolds(l, read, now())).Select(l => $"{Wording.LimitName(l.Name)}: {Wording.Left(l.Remaining)}").ToList();
        return Phrase.Of($"{(low.Count > 0 ? string.Join(Phrase.Comma, low) : Phrase.Of("The account can’t be used now"))}. Read {Wording.At(read, now())}.");
    }
}
