namespace OmniGraft.Core;

/// <summary>A limit that had clearly more left again before its reset was due. At is the first reading that showed it. MayBeSaved says that the person using a saved reset would look the same,
/// and MayBePlan that another plan would.</summary>
public sealed record EarlyReset(DateTimeOffset At, DateTimeOffset Due, double LeftBefore, double LeftAfter, bool MayBeSaved, bool MayBePlan);

/// <summary>Finds resets that came before their time in what was read anyway. Better silent than wrong: another plan, another person, a saved reset that was used and an old answer of the service all look much alike.</summary>
public static class EarlyResets
{
    private static readonly TimeSpan SameReset = TimeSpan.FromHours(1);
    /// In percent.
    private const double LeastGain = 10, LeastLeft = 90, StillBack = 5;

    /// Readings are those of one limit, the oldest first. A service can send one odd answer, too high or too low, so the reading before and the one after have to agree.
    public static IReadOnlyList<EarlyReset> Of(IReadOnlyList<LimitReading> readings, Provider app)
    {
        var found = new List<EarlyReset>();
        // An amount of money that somebody can raise at any time.
        if (app == Provider.ChatGpt && readings.Any(r => r.Name == Usage.PersonalSpending)) return found;
        for (var i = 2; i + 1 < readings.Count; i++)
            if (Between(readings[i - 1], readings[i], app) is { } its && WasLow(readings[i - 2], readings[i - 1], readings[i], app) && IsOfOne(readings[i], readings[i + 1], app) && readings[i + 1].Left >= its.LeftBefore + StillBack && BeganAnew(readings[i + 1], its.Due)) found.Add(its);
        return found;
    }

    private static EarlyReset? Between(LimitReading before, LimitReading after, Provider app)
    {
        if (before.Resets is not { } due || due - after.At < SameReset || after.Left < LeastLeft || after.Left - before.Left < LeastGain || !BeganAnew(after, due) || !IsOfOne(before, after, app)) return null;
        // The person used one, or it ran out.
        if (before.Saved is > 0 and var had && !(after.Saved >= had)) return null;
        // Claude's plan is only what the sign-in on this PC says, which can be older than a new plan.
        return new(after.At, due, before.Left, after.Left, app == Provider.ChatGpt && before.Saved is null, app == Provider.Claude);
    }

    /// Whether the reading before was of the same window and had clearly less left too.
    private static bool WasLow(LimitReading prior, LimitReading before, LimitReading after, Provider app) =>
        IsOfOne(prior, before, app) && after.Left - prior.Left >= LeastGain && !(prior.Resets < before.Resets - SameReset);

    /// Whether it is another window by now, which ends later or hasn't begun. More left until the same time isn't a reset: the limit may only have become larger.
    private static bool BeganAnew(LimitReading reading, DateTimeOffset due) => reading.Resets is not { } end || end >= due + SameReset;

    /// The same person, sign-in and plan, and all of them known. Another plan brings a limit of its own, which begins unused.
    private static bool IsOfOne(LimitReading one, LimitReading other, Provider app) => one.Who is not null && (app != Provider.Claude || one.Person is not null) && one.Plan is not null
        && (one.Source, one.Who, one.Person, one.Plan) == (other.Source, other.Who, other.Person, other.Plan);
}
