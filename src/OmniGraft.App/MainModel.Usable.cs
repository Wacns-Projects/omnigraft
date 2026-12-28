using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Whether what came back can be used right now, and what is in the way if not. Only Usable is told and offers Open.</summary>
/// NotLooked is the one state that is waited for: after a start, nobody has looked yet who is signed in.
internal enum Usability { Usable, NotLooked, Gone, ChecksOff, SignedOut, SomebodyElse, Unpaid, Refused, Unknown, Stopped, UsedUp }

/// Told once when an account can be used again, and not for each of its limits.
internal sealed partial class MainModel
{
    /// What the notification raised now says came back, or null when it is about something else.
    public CameBack? AlertBack { get; private set; }
    /// The account that it offers to open, or null.
    public AccountLink? AlertOpens => AlertBack is { } back && OpenableAt(back) is not null ? back.Whose : null;

    /// The account in the list, when it can be opened from here. One that is hidden with its app isn't offered.
    public AccountRow? ListedAt(AccountLink link) => Rows.FirstOrDefault(r => LinkTo(r) == link && r.CanOpen && r.Installed);

    /// The same, when what came back can still be used. A single model never stopped the account, so its return offers nothing to open.
    public AccountRow? OpenableAt(CameBack back) => !back.IsExtra && UsabilityOf(back) == Usability.Usable ? ListedAt(back.Whose) : null;

    /// The one rule for every notification that something can be used again: when it is raised, when it was held back, and for its button.
    public Usability UsabilityOf(CameBack back)
    {
        if (!Loaded) return Usability.NotLooked;
        if (AllRows.FirstOrDefault(r => LinkTo(r) == back.Whose) is not { } row) return Usability.Gone;
        if (row.Account.Paused) return Usability.ChecksOff;
        if (row.SignIn is not { } signIn) return Usability.NotLooked;
        if (signIn.SignedIn == false) return Usability.SignedOut;
        if (!IsSamePerson(row, signIn, back.Of)) return Usability.SomebodyElse;
        // Its own reading can be newer than the one that the list shows, which is only chosen afterwards.
        var from = row.LastSuccess >= row.Newest.LastSuccess ? row : row.Newest;
        if (row.IsUnpaid || from.IsUnpaid) return Usability.Unpaid;
        if (row.Refused is not null || from.Refused is not null) return Usability.Refused;
        if (from.LastSuccess is not { } read) return Usability.Unknown;
        if (from.Stopped is not null) return Usability.Stopped;
        // A limit that has reset since says nothing about now. A service can be late with the time of the next reset.
        var at = now();
        var its = from.RawLimits.Where(l => Figures.StillHolds(l, read, at) || l.Resets <= read && !IsOld(at - read))
            .Where(l => back.IsExtra ? l.Extra && back.Limits.Contains(l.Name) : !l.Extra && (l.Covers is null || l.Covers == back.Group)).ToList();
        return its.Count == 0 ? Usability.Unknown : its.All(l => l.Remaining > 0) ? Usability.Usable : Usability.UsedUp;
    }

    /// Whether nothing tells that somebody else is signed in than when it was read. One that was named and isn't any more is somebody else, and the other way round.
    /// Read with the other sign-in of Claude, it has to be certain that both are of one person.
    private static bool IsSamePerson(AccountRow row, SignIn signIn, ReadOf then) =>
        row.Source != then.Source ? then.ReadAs is { } was && row.ReadAs is { } its && its.IsSame(was)
        : !Figures.AreAnothers(row.Account, signIn, then.Who, then.ReadAs, then.Source)
        && (then.Source is not null || (then.Who is null) == (Figures.WhoIs(row.Account, signIn) is null));

    /// Null when it has to wait.
    private bool? IsStillTrue(HeldNotice held) => held.Back is not { } back ? true : UsabilityOf(back) switch { Usability.Usable => true, Usability.NotLooked => null, _ => false };

    /// Whether what this limit is for is still stopped, by itself or by another limit, also one that the person doesn't show.
    /// Antigravity has limits for groups of models, and one group doesn't hold up another. Account is what the marks of its limits begin with, and read when the figures were true.
    private bool IsStillStopped(AccountRow row, string account, Limit limit, DateTimeOffset read) =>
        row.Stopped is not null || row.RawLimits.Any(l => !l.Extra && (l.Covers is null || l.Covers == limit.Covers) && LowUsage.StillStops(Settings, account, l, read));

    /// What came back at once: each group of models by itself, as one can be used up again without the other. Single models go with the first, and alone they have none.
    private static List<List<(Limit Limit, string Label)>> ByGroup(IReadOnlyList<(Limit Limit, string Label)> back)
    {
        var groups = back.Where(b => !b.Limit.Extra).GroupBy(b => b.Limit.Covers).Select(g => g.ToList()).ToList();
        if (groups.Count > 0) groups[0].AddRange(back.Where(b => b.Limit.Extra));
        return groups;
    }

    private static CameBack BackOf(AccountRow listed, IEnumerable<Limit> limits)
    {
        var all = limits.ToList();
        return new(LinkTo(listed), [.. all.Select(l => l.Name)], all[0].Covers, all[0].Extra, new(listed.Who, listed.ReadAs, listed.Source));
    }

    /// All of one group that came back at once, in one notification.
    private HeldNotice UsableAgain(AccountRow row, AccountRow listed, IReadOnlyList<(Limit Limit, string Label)> back)
    {
        var its = string.Concat(back.Select(l => $" {Wording.Capital(l.Label)} limit, {Wording.Left(l.Limit.Remaining).ToLowerInvariant()}."));
        var without = string.Concat(OwnChosen(row).Where(l => l.Limit.Remaining <= 0).Select(l => $" The {Inside(l.Label)} limit is still used up."));
        // With another group of models, the account could be used all along.
        var what = back[0].Limit.Covers is null ? "account can be used again" : "limit is back";
        return new(now(), $"{Providers.Label(row.Account.Provider)} {what}", $"{listed.RealName}:{its}{without}", [], App: row.Account.Provider, Name: listed.RealName, Key: Key(listed.Account))
            { Back = BackOf(listed, back.Select(l => l.Limit)) };
    }
}
