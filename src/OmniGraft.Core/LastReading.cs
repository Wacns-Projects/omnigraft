using System.Text.Json;
using System.Text.Json.Serialization;

namespace OmniGraft.Core;

/// <summary>The whole last answer about an account's limits, whether the app or the omnigraft command asked for it. While it is too soon to ask again,
/// the other one can use it. It is in the checks folder, with marks in place of whoever is signed in.</summary>
public sealed record LastReading(DateTimeOffset Read, IReadOnlyList<Limit> Limits)
{
    /// As in UsageReport.
    public string? Stopped { get; init; }
    public string? Source { get; init; }
    public string? Plan { get; init; }
    public IReadOnlyList<string> Unread { get; init; } = [];
    /// The person signed in, and the part of the sign-in's hash that ReadGate keeps too.
    public string? Who { get; init; }
    public string? SignIn { get; init; }
    /// The mark of the organisation, as in UsageReport.Who. It stays the same when a sign-in is renewed.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Organisation { get; init; }

    /// Read is when the figures were true, which can be long before they were looked up.
    public static LastReading From(UsageReport report, DateTimeOffset read) => new(report.AsOf ?? read, report.Limits) { Stopped = report.Stopped, Source = report.Source, Plan = report.Plan, Unread = report.Unread };

    /// The newest that was saved, by the app or the command, of whoever is signed in now, also after the sign-in ran out or was renewed.
    /// IsSure is null when nothing is known, false when nothing tells whether it is still the same person, as with Claude Code's own sign-in.
    /// Without a reading it is false too, and then what was saved is surely of another sign-in.
    internal static (LastReading? Reading, bool? IsSure) Newest(Account account, SignIn signIn, ReadGate gate, IReadOnlyDictionary<string, Figures> shown)
    {
        var found = new List<(LastReading Reading, bool? IsTheirs)>();
        if (Of(account, gate) is { } last) found.Add((last, true));
        else if (Load(account, signIn, gate) is { } saved)
            found.Add((saved, Figures.AreOf(account, signIn, saved.Organisation ?? saved.Who)));
        if (shown.GetValueOrDefault(Figures.KeyOf(account)) is { Limits.Count: > 0 } figures && figures.Created == account.Created && figures.Read <= gate.Now && figures.Limits.All(IsUsable))
            found.Add((new(figures.Read, figures.Limits) { Plan = figures.Plan, Source = figures.Source }, Figures.AreOf(account, signIn, figures.Who)));
        // The person chose the other sign-in since.
        if (LimitSource.Known(account.ReadFrom) is { } from) found = [.. found.Select(f => f.Reading.Source is { } source && source != from ? (f.Reading, false) : f)];
        if (found.Count == 0) return (null, null);
        // Both write down the same reading a moment apart, and only the first of them has all of it.
        LastReading? NewestOf(bool? isTheirs) => found.Where(f => f.IsTheirs == isTheirs).Select(f => f.Reading)
            .Aggregate((LastReading?)null, (best, next) => best is null || next.Read - best.Read > TimeSpan.FromMinutes(2) ? next : best);
        if (NewestOf(true) is { } theirs) return (theirs, true);
        return found.Any(f => f.IsTheirs == false) ? (null, false) : (NewestOf(null), false);
    }

    private static bool IsUsable(Limit? limit) => limit is { Name: not null, Remaining: >= 0 and <= 100 };

    /// Whoever it is of.
    private static LastReading? Load(Account account, SignIn signIn, ReadGate gate)
    {
        try
        {
            var text = Files.Retry(() => File.ReadAllText(gate.AnswerOf(account, signIn.Allowance)));
            return JsonSerializer.Deserialize<LastReading>(text) is { Limits: not null, Unread: not null } saved && saved.Read <= gate.Now && saved.Limits.All(IsUsable) ? saved : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return null; }
    }

    /// Null when nothing is known about whoever is signed in there now. It can be of any age, and some of the limits may have reset since.
    public static LastReading? Of(Account account, ReadGate gate)
    {
        var signIn = Core.SignIn.Read(account);
        if (signIn.SignedIn == false || TokenPlaces.IsGone(account)) return null;
        if (Load(account, signIn, gate) is not { } saved || saved.Who != WhoIs(account, signIn)) return null;
        // Without a name on either side, they could be of two people.
        return (account.Provider == Provider.Claude ? saved.SignIn is { } used && used == Part(Usage.ClaudeLoginInUse(account)) : (signIn.Allowance ?? saved.Who) is not null) ? saved : null;
    }

    /// Without it, the next question only finds nothing.
    internal static void Save(Account account, SignIn signIn, UsageReport report, string? login, ReadGate gate)
    {
        try { Files.WriteAtomic(gate.AnswerOf(account, signIn.Allowance), JsonSerializer.Serialize(From(report, gate.Now) with { Who = WhoIs(account, signIn), SignIn = Part(login), Organisation = report.Who })); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// Entries that share an allowance share the file, which is named after it.
    private static string? WhoIs(Account account, SignIn signIn) => signIn.Allowance is null ? Figures.Mark(account, signIn.Email) : null;
    private static string? Part(string? hash) => hash?[..16];
}
