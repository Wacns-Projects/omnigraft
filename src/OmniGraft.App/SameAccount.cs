using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Which entries of an app use up one allowance. Only what is certain counts: entries that can't be told apart or matched stay apart.</summary>
internal static class SameAccount
{
    /// The entry itself and all that share its allowance, in the order given. Two can be joined by a third one.
    public static List<AccountRow> Of(AccountRow row, IReadOnlyList<AccountRow> rows)
    {
        List<AccountRow> same = [row];
        for (var i = 0; i < same.Count; i++) same.AddRange(rows.Where(r => !same.Contains(r) && Share(same[i], r)).ToList());
        return same.Count == 1 ? same : rows.Where(same.Contains).ToList();
    }

    /// One allowance counts once, however many entries use it.
    public static IEnumerable<AccountRow> Once(IEnumerable<AccountRow> some, IReadOnlyList<AccountRow> all) => some.DistinctBy(r => Of(r, all)[0]);

    /// False for figures from before somebody else signed in. For Claude, Login sees to that.
    public static bool OwnsFigures(AccountRow row) => row.Shares is null || row.SignIn is { } signIn && row.Who == Figures.WhoIs(row.Account, signIn);

    private static bool Share(AccountRow a, AccountRow b) =>
        a.Shares is { } whose && whose == b.Shares || Login(a) is { } one && Login(b) is { } other && one.IsSame(other);

    /// The Claude sign-in whose limits the entry shows, or would show. Null when that isn't certain.
    private static ClaudeLogin? Login(AccountRow row)
    {
        if (row.Account.Paused || row.SignIn?.Claude is not { } both) return null;
        var login = both.Of(SourceOf(row, both));
        // Its figures can be from before somebody else signed in.
        return row.RawLimits.Count == 0 || login is not null && row.ReadAs?.IsSame(login) == true ? login : null;
    }

    private static string? SourceOf(AccountRow row, ClaudeLogins both) => row.Source ?? LimitSource.Known(row.Account.ReadFrom)
        ?? (both.Command is null ? LimitSource.App : both.App is null ? LimitSource.Command : null);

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
        var shared = same.Count < 2 ? "" : !once ? $"Uses the same allowance as {names}." : shown != row ? $"Same account as “{shown.Name}”." : $"Also used by {names}.";
        var second = Second(row, same, rows);
        var unsure = MayBeAnothers(row, rows, rows) ? "OmniGraft can’t tell whether another Claude entry shares these limits." : "";
        return once ? (shared, Lines(second, unsure)) : (Lines(shared, second), unsure);
    }

    /// The sign-in of a Claude entry whose limits aren't shown there.
    private static string Second(AccountRow row, IReadOnlyList<AccountRow> same, IReadOnlyList<AccountRow> rows)
    {
        if (row.Account.Paused || row.SignIn?.Claude is not { App: { } app, Command: { } command } both) return "";
        if (SourceOf(row, both) is not { } source) return "Signed in twice: in the Claude app and in Claude Code.";
        var (its, other, name) = source == LimitSource.App ? (app, command, "Claude Code") : (command, app, "the Claude app");
        var there = rows.Where(r => r != row && Login(r) is { } login && login.IsSame(other)).ToList();
        return $"Also signed in: {name}" + (its.IsSame(other) || there.Any(same.Contains) ? ", with the same account."
            : there.Count > 0 ? $", with the same account as {Names(there)}." : ". Its limits aren’t read.");
    }

    private static string Names(IEnumerable<AccountRow> rows) => string.Join(" and ", rows.Select(r => $"“{r.Name}”"));
    private static string Lines(params string[] lines) => string.Join("\n", lines.Where(l => l.Length > 0));
}
