namespace OmniGraft.Core;

/// <summary>Short is a limit of a few hours, which begins again only when the account is next used. Long is one with a day of its own, such as a weekly one.</summary>
public enum ResetKind { Short, Long, Renewal, End }

/// <summary>A reset or renewal that is known to come. Name is that of the limit or the plan. A renewal has a day and no time.</summary>
public sealed record ComingReset(ResetKind Kind, string Name, DateOnly Day, DateTimeOffset? At = null)
{
    /// Of a limit: what was left, and when that was read.
    public double? Left { get; init; }
    public DateTimeOffset? Read { get; init; }
    /// Which plan it is of, with a renewal.
    public Guid? Plan { get; init; }
    public bool IsLimit => At is not null;
    /// To sort by, and for its place on a time line.
    public DateTimeOffset Moment => At ?? new DateTimeOffset(Day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local));
}

/// <summary>What is known to come. Only the next reset of a limit is ever known: the one after it depends on when the account is used, or on the service.</summary>
public static class ComingResets
{
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    /// None for a limit without a time, or one that has reset since it was read.
    public static IReadOnlyList<ComingReset> Of(IEnumerable<Limit> limits, DateTimeOffset read, DateTimeOffset now) =>
        [.. limits.Where(l => l.Resets > now).Select(l => new ComingReset(l.Window < Day ? ResetKind.Short : ResetKind.Long, l.Name, DateOnly.FromDateTime(l.Resets!.Value.LocalDateTime), l.Resets) { Left = l.Remaining, Read = read })
            .OrderBy(r => r.At)];

    /// The days a plan renews from today to another day, or the day it ends.
    public static IEnumerable<ComingReset> Of(Subscription plan, DateOnly today, DateOnly to) =>
        plan.Days(today, to).Select(d => Of(plan, d));

    /// The next day of a plan, however far away. Null when it has ended.
    public static ComingReset? Next(Subscription plan, DateOnly today) => plan.HasEnded(today) ? null : Of(plan, plan.NextFrom(today));

    private static ComingReset Of(Subscription plan, DateOnly day) => new(plan.Renews ? ResetKind.Renewal : ResetKind.End, plan.Name, day) { Plan = plan.Id };
}

/// <summary>Why no reset of an account is known, for the window and the command alike.</summary>
public static class NoReset
{
    /// Limits are all that are known of the account, also those that aren't shown. WereOver is for a reading of which some were left out, because they have reset since.
    public static string Why(Account account, SignIn? signIn, DateTimeOffset? read, IReadOnlyList<Limit> limits, DateTimeOffset now, bool wereOver = false, bool isAnothers = false)
    {
        var isNoted = AppParts.LimitsAreHere(account.Provider);
        return !AppParts.HasLimits(account.Provider) ? Phrase.Of("Limits can't be read yet")
            : account.Paused ? Phrase.Of("Usage checks are off")
            : signIn?.SignedIn == false ? Phrase.Of("Not signed in")
            // As in Usage.Grok.
            : isNoted && signIn is { SignedIn: true, Email: null } ? Phrase.Of("No limit is shown for a sign-in without an email address")
            : isAnothers ? Phrase.Of("The last reading is of another sign-in")
            : read is not { } at ? wereOver ? Phrase.Of("Reset since the last reading") : Phrase.Of("Not read yet")
            : limits.Any(l => l.Resets > now) ? Phrase.Of("Limits with a known reset are hidden")
            : wereOver || limits.Any(l => !Figures.StillHolds(l, at, now)) ? Phrase.Of("Reset since the last reading")
            : limits.Count == 0 ? Phrase.Of("No limits known")
            : Phrase.Of("No time given, as before the first use");
    }

    /// With these two, a new reading can say more. Whether Grok was used since the last look isn't known, so nothing is said of that.
    public const string NotRead = "Not read yet", Over = "Reset since the last reading";
}

/// <summary>What was saved about the resets of an account. Problem says why none is known.</summary>
public sealed record AccountResets(Account Account, IReadOnlyList<ComingReset> Coming, DateTimeOffset? Read = null, string? Problem = null)
{
    /// Whether nothing tells that the same person is still signed in.
    public bool MayBeAnothers { get; init; }
    /// An account before it in the list, which has the same limits.
    public Account? SameAs { get; init; }

    /// From the last readings of the app and the command. Asks no service and writes nothing.
    public static IReadOnlyList<AccountResets> Look(string root, IReadOnlyList<Account> accounts, DateTimeOffset now)
    {
        var (gate, shown, seen) = (new ReadGate(root, () => now), new LastFigures(root).Load(), new Dictionary<string, Account>());
        return [.. accounts.Select(Of)];

        AccountResets Of(Account account)
        {
            if (!AppParts.HasLimits(account.Provider) || account.Paused) return None(null);
            var signIn = SignIn.Read(account) with { Organisation = Usage.OrganisationMark(account) };
            if (signIn.SignedIn == false) return None(signIn);
            if (signIn.Allowance is { } allowance && !seen.TryAdd(allowance, account)) return new(account, []) { SameAs = seen[allowance] };
            var (last, isSure) = LastReading.Newest(account, signIn, gate, shown);
            // The window has left out what has reset since that reading, and keeps whose it was.
            var saved = shown.GetValueOrDefault(Figures.KeyOf(account)) is { } its && its.Created == account.Created ? its : null;
            var isAnothers = saved is not null && Figures.AreLeftOut(account, signIn, saved.Who, saved.ReadAs, saved.Source);
            var wereOver = !isAnothers && saved?.OverOf is { } over && over == (last?.Read ?? over);
            if (last is null) return new(account, [], null, Why(signIn, wereOver: wereOver, isAnothers: isAnothers || isSure == false));
            var coming = ComingResets.Of(last.Limits, last.Read, now);
            return new(account, coming, last.Read, coming.Count > 0 ? null : Why(signIn, last, wereOver)) { MayBeAnothers = isSure == false };

            AccountResets None(SignIn? signIn) => new(account, [], null, Why(signIn));
            string Why(SignIn? signIn, LastReading? its = null, bool wereOver = false, bool isAnothers = false) => NoReset.Why(account, signIn, its?.Read, its?.Limits ?? [], now, wereOver, isAnothers) + ".";
        }
    }
}
