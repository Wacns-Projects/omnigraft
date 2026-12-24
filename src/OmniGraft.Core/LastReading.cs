using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>The whole last answer about an account's limits, whether the app or the omnigraft command asked for it. While it is too soon to ask again,
/// the other one can use it. It is in the checks folder, with marks in place of whoever is signed in.</summary>
public sealed record LastReading(DateTimeOffset Read, IReadOnlyList<Limit> Limits)
{
    /// As in UsageReport.
    public string? Stopped { get; init; }
    public string? Source { get; init; }
    public IReadOnlyList<string> Unread { get; init; } = [];
    /// The person signed in, and the part of the sign-in's hash that ReadGate keeps too.
    public string? Who { get; init; }
    public string? SignIn { get; init; }

    public static LastReading From(UsageReport report, DateTimeOffset read) => new(read, report.Limits) { Stopped = report.Stopped, Source = report.Source, Unread = report.Unread };

    /// Null when nothing is known about whoever is signed in there now. It can be of any age, and some of the limits may have reset since.
    public static LastReading? Of(Account account, ReadGate gate)
    {
        var signIn = Core.SignIn.Read(account);
        if (signIn.SignedIn == false || TokenPlaces.IsGone(account)) return null;
        try
        {
            var text = Files.Retry(() => File.ReadAllText(gate.AnswerOf(account, signIn.Allowance)));
            if (JsonSerializer.Deserialize<LastReading>(text) is not { Limits: not null, Unread: not null } saved || saved.Read > gate.Now
                || !saved.Limits.All(l => l is { Name: not null, Remaining: >= 0 and <= 100 }) || saved.Who != WhoIs(account, signIn)) return null;
            // Without a name on either side, they could be of two people.
            return (account.Provider == Provider.Claude ? saved.SignIn is { } used && used == Part(Usage.ClaudeLoginInUse(account)) : (signIn.Allowance ?? saved.Who) is not null) ? saved : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return null; }
    }

    /// Without it, the next question only finds nothing.
    internal static void Save(Account account, SignIn signIn, UsageReport report, string? login, ReadGate gate)
    {
        try { Files.WriteAtomic(gate.AnswerOf(account, signIn.Allowance), JsonSerializer.Serialize(From(report, gate.Now) with { Who = WhoIs(account, signIn), SignIn = Part(login) })); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// Entries that share an allowance share the file, which is named after it.
    private static string? WhoIs(Account account, SignIn signIn) => signIn.Allowance is null ? Figures.Mark(account, signIn.Email) : null;
    private static string? Part(string? hash) => hash?[..16];
}
