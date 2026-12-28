namespace OmniGraft.Core;

/// <summary>What to know about the shares of a limit.</summary>
[Flags]
public enum LimitDoubt
{
    None = 0,
    /// Some of it can be of another sign-in on this PC.
    OtherSignIn = 1,
    /// Somebody else may have been signed in for a part of the time.
    SomebodyElse = 2,
    /// The limit is for some models only, and all are counted.
    OtherModels = 4,
    /// Chats may have been deleted before they were counted.
    Missing = 8,
    /// It was used, and the app saved no counts of that.
    NoCounts = 16,
    /// Chats of an entry beside it may have used it too, and aren't counted.
    Beside = 32,
}

/// <summary>One limit of an account with everything that is known about its past. With is every entry that certainly uses it, the account's own among them, and Beside are
/// all other entries and added folders of the app, which can hold chats of this one or may have used the limit too. Limits are all of the account as last read, which was at Read.</summary>
public sealed record LimitCase(Account Account, Limit Limit, DateTimeOffset Read, IReadOnlyList<Limit> Limits, IReadOnlyList<LimitEntry> With, IReadOnlyList<LimitEntry> Beside, bool IsKept)
{
    /// Whose Claude's chats are.
    public ChatOwners Owners { get; init; } = ChatOwners.None;

    /// <summary>The one place that settles whose tokens and whose readings belong together. The window and `omnigraft limits` both ask it, and only put the answer into words.</summary>
    public LimitFacts Look(PriceTable prices, DateTimeOffset now)
    {
        var its = With.First(e => Figures.KeyOf(e.Account) == Figures.KeyOf(Account));
        // Entries of one ChatGPT account have each other's readings already.
        var read = (Account.Provider == Provider.Claude ? With : [its]).SelectMany(e => e.History.Where(r => r.At > now.AddDays(-LimitHistory.KeptDays) && e.Has(r, ReferenceEquals(e, its))).Select(r => (Reading: r, IsSure: e.Of(r) == Whose.Theirs))).OrderBy(r => r.Reading.At).ToList();
        var mine = read.Where(r => r.Reading.Name == Limit.Name).ToList();
        var readings = mine.Select(r => r.Reading).ToList();
        var unsureReadings = new HashSet<LimitReading>(mine.Where(r => !r.IsSure).Select(r => r.Reading), ReferenceEqualityComparer.Instance);

        var (isClaude, isUnread) = (Account.Provider == Provider.Claude, With.Any(e => e.IsUnread));
        // Only the app's sign-in names a person.
        var person = its.Login?.Who;
        IEnumerable<LimitUse> Uses(LimitEntry entry, bool isBeside)
        {
            var signedIn = isClaude ? null : new SignedIn(entry);
            return (entry.Count?.Uses ?? []).Select(u => new LimitUse(entry.Account, u, signedIn is null ? Owners.Of(person, u) : isBeside ? signedIn.Beside(u.At) : signedIn.At(u.At), isBeside));
        }
        // In a fixed order, so that a copied chat always belongs to the same entry.
        static IEnumerable<LimitEntry> Sorted(IEnumerable<LimitEntry> entries) => entries.OrderBy(e => e.Account.IsPlace).ThenBy(e => Figures.KeyOf(e.Account), StringComparer.OrdinalIgnoreCase);
        var once = LimitUse.Once([.. Uses(its, false), .. Sorted(With.Where(e => !ReferenceEquals(e, its))).SelectMany(e => Uses(e, false)), .. Sorted(Beside).SelectMany(e => Uses(e, true))]);
        var uses = once.Where(u => !u.IsBeside || u.Whose == Whose.Theirs).ToList();
        // When something was used that can be theirs, but isn't counted as such. Claude Code at another entry may have been signed in as this person.
        var maybe = once.Where(u => u.IsBeside && u.Whose == Whose.Unknown).Select(u => u.Use.At).ToList();

        var holds = Figures.StillHolds(Limit, Read, now);
        var since = holds ? Forecast.Started(Limit, now) : null;
        var here = uses.Where(u => u.Use.At >= since).ToList();
        var whole = With.Where(e => e.Count?.Uses.Count > 0).Select(e => e.Count!.Whole).DefaultIfEmpty().Max();
        var doubt = (!here.Any(u => u.Whose == Whose.Unknown) ? 0 : isClaude ? LimitDoubt.OtherSignIn : isUnread ? 0 : LimitDoubt.SomebodyElse)
            | (maybe.Any(at => at >= since) ? LimitDoubt.Beside : 0)
            | (Limit.Covers is { Length: > 0 } ? LimitDoubt.OtherModels : 0) | (whole > since ? LimitDoubt.Missing : 0)
            | (since is { } start && With.Any(e => e.Count?.IsUnknownSince(start.LocalDateTime) == true) ? LimitDoubt.NoCounts : 0);
        List<LimitEntry> counted = [.. With, .. Beside];
        var gap = counted.Select(e => e.Gap != NoWorth.None ? e.Gap : e.Count is null ? NoWorth.NotCounted : NoWorth.None).DefaultIfEmpty().Max();
        var why = Account.Provider is Provider.Kimi or Provider.Grok ? NoWorth.Unrecorded : Limit.Covers is { Length: > 0 } ? NoWorth.SomeModels
            : gap != NoWorth.None ? gap : isUnread ? NoWorth.Unread : !IsKept && readings.Count == 0 ? NoWorth.NoHistory
            // More of them wouldn't help.
            : readings.Count > 0 && unsureReadings.Count == readings.Count ? NoWorth.Unsure : NoWorth.None;

        var unsure = uses.Where(u => u.Whose == Whose.Unknown).Select(u => u.Use.At).Concat(maybe).Order().ToList();
        // Those of code reviews or of one model stop nothing else.
        var apart = Limits.Where(l => l.Extra).Select(l => l.Name).Append(Limit.Name).ToHashSet();
        var empty = read.Select(r => r.Reading).Where(r => !apart.Contains(r.Name) && !r.IsExtra(Account.Provider)).GroupBy(r => r.Name).SelectMany(g => Empty([.. g])).ToList();
        NoWorth InTheWay(LimitReading a, LimitReading b)
        {
            if (unsureReadings.Contains(a) || unsureReadings.Contains(b)) return NoWorth.Unsure;
            var next = unsure.BinarySearch(a.At);
            next = next < 0 ? ~next : next;
            while (next < unsure.Count && unsure[next] <= a.At) next++;
            if (next < unsure.Count && unsure[next] <= b.At) return NoWorth.Unsure;
            return empty.Any(e => e.From < b.At && e.To > a.At) ? NoWorth.PaidOtherwise : NoWorth.None;
        }
        // One percent of another plan is another amount. Readings from before the plan was kept don't say.
        var plan = readings.LastOrDefault(r => r.Plan is not null)?.Plan;
        var before = readings.LastOrDefault(r => r.Plan is not null && r.Plan != plan)?.At;
        var worth = why != NoWorth.None ? LimitWorth.None(why)
            : LimitWorth.Of(before is null ? readings : [.. readings.Where(r => r.At > before)], uses.Where(u => u.Whose != Whose.Another).Select(u => u.Use), prices,
                With.Where(e => e.Count?.Uses.Count > 0).Concat(Beside.Where(IsInUse)).Select(e => e.Count!.Whole).DefaultIfEmpty().Max(), counted.Min(e => e.Until), InTheWay);
        // Readings with another plan are left out already, so what is left to ask is whether all of them name one.
        if (worth.Change is { } change)
        {
            var isNamed = readings.All(r => r.At < change.From || r.Plan is not null);
            worth = worth with { Change = change with { IsOnePlan = isNamed, IsSamePlan = isNamed && !isClaude, IsAlone = !unsure.Any(at => at >= change.From) } };
        }
        // What an added folder has since its last count is missing.
        if (worth.Why == NoWorth.TooFew && readings.LastOrDefault()?.At is { } last && Beside.Any(e => e.IsGone && e.Until < last)) worth = worth with { Why = NoWorth.NotCounted };
        if (before is not null && worth.Why == NoWorth.TooFew) worth = worth with { Why = NoWorth.NewPlan };
        // No more will come.
        if (!IsKept && worth.Why is NoWorth.TooFew or NoWorth.NewPlan) worth = worth with { Why = NoWorth.NoHistory };
        return new(!holds, since, readings, unsureReadings.Count == 0, since is null || With.All(e => e.Count is null) ? null : LimitShares.Of(here.Where(u => u.Whose != Whose.Another).Select(u => (u.Account, u.Use)), prices),
            here.Where(u => u.Whose == Whose.Another).Sum(u => u.Use.Total), doubt, gap, worth, PastWindows.Of(readings, Limit.Window)) { EarlyResets = EarlyResets.Of(readings, Account.Provider) };
    }

    /// Whether an entry beside the limit was used since the time from which on none of its chats are missing. The folder of an old PC wasn't, and takes no windows away.
    private static bool IsInUse(LimitEntry entry) => entry.Count is { } count && count.Uses.Any(u => u.At >= count.Whole);

    /// When a limit had nothing left. It ran out at some time since the reading before.
    private static IEnumerable<(DateTimeOffset From, DateTimeOffset To)> Empty(List<LimitReading> readings)
    {
        for (var i = 0; i < readings.Count; i++)
        {
            if (readings[i].Left > 0) continue;
            var from = i > 0 && !(readings[i - 1].Resets <= readings[i].At && readings[i - 1].Resets > readings[i - 1].At) ? readings[i - 1].At : readings[i].At.AddTicks(-1);
            var to = i + 1 < readings.Count ? readings[i + 1].At : DateTimeOffset.MaxValue;
            yield return (from, readings[i].Resets is { } resets && resets > readings[i].At && resets < to ? resets : to);
        }
    }
}

/// <summary>What is known about one limit. Since is when it last reset, and null when that isn't known or it has reset since it was read. AreSure says that every reading is surely of one person.
/// Shares is null when nothing is counted, LeftOut are the tokens since the reset that are surely of somebody else, and Gap says why not everything is counted.</summary>
public sealed record LimitFacts(bool HasReset, DateTimeOffset? Since, IReadOnlyList<LimitReading> Readings, bool AreSure, LimitShares? Shares, long LeftOut, LimitDoubt Doubt, NoWorth Gap, LimitWorth Worth, PastWindows Past)
{
    public IReadOnlyList<EarlyReset> EarlyResets { get; init; } = [];
}
