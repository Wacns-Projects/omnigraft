namespace OmniGraft.Core;

/// <summary>Whose tokens or readings something is: surely of the person whose limit is looked at, surely of somebody else, or it can't be told.</summary>
public enum Whose { Unknown, Theirs, Another }

/// <summary>An entry that uses a limit, with what was read and counted there, whoever was signed in. Who and Person are the marks that a reading of whoever is signed in now has.
/// Source is the sign-in its limits are read with, and Logins are its two sign-ins, both only for Claude.</summary>
public sealed record LimitEntry(Account Account, string? Source, string? Who, string? Person, ClaudeLogins? Logins, IReadOnlyList<LimitReading> History)
{
    /// Null while there is none.
    public TokenCount? Count { get; init; }
    /// Why the count is missing or not whole.
    public NoWorth Gap { get; init; }
    /// What was used after this may not be counted yet.
    public DateTimeOffset Until { get; init; } = DateTimeOffset.MaxValue;
    /// Whether the history is there and couldn't be read.
    public bool IsUnread { get; init; }

    /// Whether whoever is signed in there now is the person that Who stands for. Only for an entry beside the limit.
    public Whose Now { get; init; }
    /// Who stands for an email address alone, which doesn't say that the allowance is the same.
    public bool IsByEmail { get; init; }
    /// Whether the folder can't be found now, so that only what was counted before is known.
    public bool IsGone { get; init; }

    /// The same entry beside a limit that it doesn't surely use. Allowance and email are of the person whose limit it is, and signIn is the one here now. Not for Claude, whose chats are looked up in its lists.
    public LimitEntry NextTo(string? allowance, string? email, SignIn? signIn)
    {
        var (whose, now) = allowance is not null ? (allowance, signIn?.Allowance) : (email, signIn?.Email);
        return this with
        {
            Who = Figures.Mark(Account, whose), Person = null, IsByEmail = allowance is null,
            Now = Figures.IsKey(Account, signIn) ? Whose.Another : whose is null || now is null ? Whose.Unknown : string.Equals(whose, now, StringComparison.OrdinalIgnoreCase) ? Whose.Theirs : Whose.Another,
        };
    }

    /// Its folder can't be found now, such as on a drive that isn't connected. What an account used since the last count is missing. An added folder is counted until then, and has no end when it wasn't in use any more.
    public LimitEntry Lost() => this with
    {
        IsGone = true,
        Gap = Gap == NoWorth.None && (!Account.IsPlace || Count?.Counted is null) ? NoWorth.NotCounted : Gap,
        Until = Count is { Counted: { } counted } its && its.Uses.Count > 0 && its.Uses.Max(u => u.At) > counted.AddDays(-7) ? counted : DateTimeOffset.MaxValue,
    };

    /// The Claude sign-in that the limits are read with, or would be. Null when that can't be told.
    public ClaudeLogin? Login => Logins is null ? null : Logins.Of(new LimitUser(Account, null, null, Source).SourceOf(Logins));

    private bool IsNamed(string? who, string? person) => who is not null && (Account.Provider != Provider.Claude || person is not null);

    /// Whose a reading at this entry is. Two people of one Claude organisation differ only in Person, and Claude Code's sign-in names nobody.
    public Whose Of(LimitReading reading) =>
        Who is not null && reading.Who is not null && reading.Who != Who || Person is not null && reading.Person is not null && reading.Person != Person ? Whose.Another
        : IsNamed(Who, Person) && IsNamed(reading.Who, reading.Person) ? Whose.Theirs : Whose.Unknown;

    /// Whether a reading belongs to the figures that the entry shows now. At the entry itself it does so too when it doesn't say whose it is, which is not certain then.
    public bool Has(LimitReading reading, bool isItself) =>
        reading.Source == Source && reading.Who == Who && Of(reading) is var whose && (whose == Whose.Theirs || isItself && whose == Whose.Unknown);
}

/// <summary>Who was signed in at an entry at each time, by the readings that say so. Close to a reading, or between two of one person that lie close together, it was that person. Between those of two,
/// before the first, and where nothing was read for long, it can't be told. Not for Claude, whose records are looked up chat by chat.</summary>
internal sealed class SignedIn
{
    private readonly List<(DateTimeOffset At, Whose Whose)> known;
    private readonly Whose now, here;
    private readonly bool isByEmail, isNew;

    public SignedIn(LimitEntry entry)
    {
        known = [.. entry.History.Select(r => (r.At, Whose: entry.Of(r))).Where(r => r.Whose != Whose.Unknown).OrderBy(r => r.At)];
        // The marks of now are those of the last reading, so they say nothing without one.
        now = known.Count > 0 && known[^1].Whose == Whose.Theirs && entry.Now != Whose.Another ? Whose.Theirs : Whose.Unknown;
        (here, isByEmail) = (entry.Now, entry.IsByEmail);
        isNew = entry.History.Count == 0 && !entry.IsUnread;
    }

    /// The first reading that isn't before this.
    private int After(DateTimeOffset at)
    {
        var (low, high) = (0, known.Count);
        while (low < high) { var middle = (low + high) / 2; if (known[middle].At < at) low = middle + 1; else high = middle; }
        return low;
    }

    /// The same for an entry beside the limit. When somebody else was there before and after, it isn't taken for theirs, however long nothing was read. Or two people with an entry each would never have an estimate.
    /// The same goes for an entry without any reading, such as one with an API key, which has no limits to read.
    public Whose Beside(DateTimeOffset at)
    {
        if (isNew && here == Whose.Another) return Whose.Another;
        var next = After(at);
        if (next > 0 && known[next - 1].Whose == Whose.Another && (next < known.Count ? known[next].Whose : here) == Whose.Another) return Whose.Another;
        return At(at) is var whose && whose == Whose.Theirs && isByEmail ? Whose.Unknown : whose;
    }

    public Whose At(DateTimeOffset at)
    {
        var low = After(at);
        if (low == 0) return Whose.Unknown;
        var (before, isLast) = (known[low - 1], low == known.Count);
        // Long enough for somebody else to have been there and gone again.
        if ((isLast ? at : known[low].At) - before.At > LimitWorth.Gap) return Whose.Unknown;
        return before.Whose == (isLast ? now : known[low].Whose) ? before.Whose : Whose.Unknown;
    }
}
