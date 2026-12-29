using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Which entries of an app use up one allowance. Only what is certain counts: entries that can't be told apart or matched stay apart.</summary>
internal static class SameAccount
{
    /// The entry itself and all that share its allowance, in the order given. Two can be joined by a third one.
    public static List<AccountRow> Of(AccountRow row, IReadOnlyList<AccountRow> rows) => SharedLimits.Of(row, rows, User);

    private static LimitUser User(AccountRow row) => new(row.Account, row.SignIn, row.Allowance, row.Source, row.RawLimits.Count > 0, row.ReadAs);

    /// One allowance counts once, however many entries use it.
    public static IEnumerable<AccountRow> Once(IEnumerable<AccountRow> some, IReadOnlyList<AccountRow> all) => some.DistinctBy(r => Of(r, all)[0]);

    /// False for figures from before somebody else signed in. For Claude, Login sees to that.
    public static bool OwnsFigures(AccountRow row) => row.Shares is null || row.SignIn is { } signIn && row.Who == Figures.WhoIs(row.Account, signIn);

    private static ClaudeLogin? Login(AccountRow row) => User(row).Login();
    private static string? SourceOf(AccountRow row, ClaudeLogins both) => User(row).SourceOf(both);

    /// Whether one of the others may use the same account without anything saying so. Only asked about Claude.
    public static bool MayBeAnothers(AccountRow row, IEnumerable<AccountRow> others, IReadOnlyList<AccountRow> all)
    {
        if (!IsKnown(row)) return false;
        var same = Of(row, all);
        return others.Any(o => IsKnown(o) && !same.Contains(o) && !same.Any(s => Of(o, all).Any(r => Login(s) is { } one && Login(r) is { } other && one.IsAnother(other))));

        static bool IsKnown(AccountRow r) => !r.Account.Paused && r.SignIn?.Claude is { } both && (both.App ?? both.Command) is not null;
    }

    /// What stands with the limits, and what only the details say. Same are the entries as Of gives them, and shown is the one that lists their limits.
    public static (string Shared, string Uses) Texts(AccountRow row, IReadOnlyList<AccountRow> same, AccountRow shown, IReadOnlyList<AccountRow> rows, bool once)
    {
        var names = Names(same.Where(r => r != row));
        var shared = same.Count < 2 ? "" : !once ? Phrase.Of($"Uses the same allowance as {names}.") : shown != row ? Phrase.Of($"Same account as “{shown.Name}”.") : Phrase.Of($"Also used by {names}.");
        var second = Second(row, same, rows);
        var unsure = MayBeAnothers(row, rows, rows) ? Phrase.Of("OmniGraft can’t tell whether another Claude entry shares these limits.") : "";
        return once ? (shared, Lines(second, unsure)) : (Lines(shared, second), unsure);
    }

    /// The sign-in of a Claude entry whose limits aren't shown there.
    private static string Second(AccountRow row, IReadOnlyList<AccountRow> same, IReadOnlyList<AccountRow> rows)
    {
        if (row.Account.Paused || row.SignIn?.Claude is not { App: { } app, Command: { } command } both || row.SecondTitle.Length > 0) return "";
        if (SourceOf(row, both) is not { } source) return Phrase.Of("Signed in twice: in the Claude app and in Claude Code.");
        var (its, other, name) = source == LimitSource.App ? (app, command, Apps.ProgramName(Provider.Claude)) : (command, app, Phrase.Of("the Claude app"));
        var there = rows.Where(r => r != row && Login(r) is { } login && login.IsSame(other)).ToList();
        return its.IsSame(other) || there.Any(same.Contains) ? Phrase.Of($"Also signed in: {name}, with the same account.")
            : there.Count > 0 ? Phrase.Of($"Also signed in: {name}, with the same account as {Names(there)}.") : Phrase.Of($"Also signed in: {name}. Its limits aren’t read.");
    }

    private static string Names(IEnumerable<AccountRow> rows) => rows.Select(r => $"“{r.Name}”").DefaultIfEmpty("").Aggregate((some, one) => Phrase.Of($"{some} and {one}"));
    private static string Lines(params string[] lines) => string.Join("\n", lines.Where(l => l.Length > 0));
}
