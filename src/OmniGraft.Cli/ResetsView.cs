using System.Globalization;
using OmniGraft.Core;

/// <summary>What `omnigraft resets` writes: from what is saved on this PC, without asking a service.</summary>
internal static class ResetsView
{
    public const string Usage = "omnigraft resets [<app> [<name>]] [--json]";

    /// Whose is null for a plan that is for no account in the list.
    internal sealed record Row(Account? Whose, ComingReset What);

    /// The limits are known without them too, so a list that can't be read is only said.
    public static (IReadOnlyList<Subscription> Plans, string? Problem) Plans(string root)
    {
        try { return (new Subscriptions(root).Load(), null); }
        catch (GraftException e) { return ([], e.Message); }
    }

    public static List<Row> Rows(IReadOnlyList<AccountResets> all, IEnumerable<Subscription> plans, bool isWhole, DateOnly today) =>
        [.. all.SelectMany(a => a.Coming.Select(c => new Row(a.Account, c)))
            .Concat(plans.Select(p => (Whose: all.FirstOrDefault(a => p.Account == new AccountLink(Figures.KeyOf(a.Account), a.Account.Created))?.Account, Next: ComingResets.Next(p, today)))
                .Where(p => p.Next is not null && (isWhole || p.Whose is not null)).Select(p => new Row(p.Whose, p.Next!)))
            .OrderBy(r => r.What.Moment)];

    public static IEnumerable<string> Lines(IReadOnlyList<AccountResets> all, IReadOnlyList<Row> rows, Func<Account, string> title, DateTimeOffset now, string? withoutPlans = null)
    {
        if (rows.Count == 0) yield return withoutPlans is null ? "No reset or renewal is known." : "No reset is known.";
        else
            foreach (var line in Table.Lines(["WHEN", "APP", "NAME", "WHAT", "LEFT", "READ"], rows.Select(r => new[]
            {
                r.What.At is { } at ? LimitText.When(at, now) : Day(r.What.Day, now), r.Whose is { } its ? Providers.Label(its.Provider) : "-", r.Whose?.Name ?? "-",
                r.What.Kind switch { ResetKind.Renewal => $"{r.What.Name} renews", ResetKind.End => $"{r.What.Name} ends", _ => $"{r.What.Name} limit resets" },
                // Rounded down, so a limit never looks better than it is.
                r.What.Left is { } left ? $"{Math.Floor(left):0}%" : "-", r.What.Read is { } read ? LimitText.When(read, now) : "-",
            }))) yield return line;
        foreach (var a in all.Where(a => a.SameAs is not null)) yield return $"{title(a.Account)}: the same account as '{a.SameAs!.Name}'.";
        foreach (var a in all.Where(a => a.Problem is not null)) yield return $"{title(a.Account)}: no reset is known. {a.Problem}";
        foreach (var a in all.Where(a => a.MayBeAnothers && a.Coming.Count > 0)) yield return $"{title(a.Account)}: nothing tells whether the same person is still signed in since it was read.";
        if (withoutPlans is not null) yield return $"Renewals are missing here. {withoutPlans}";
        if (rows.Any(r => r.What.IsLimit) || all.Any(a => a.Problem is NoReset.NotRead + "." or NoReset.Over + ".")) yield return "Limits are as OmniGraft last read them. For newer ones, run 'omnigraft usage' first.";
        foreach (var app in rows.Where(r => r.What.IsLimit).Select(r => r.Whose?.Provider).OfType<Provider>().Where(AppParts.LimitsAreHere).Distinct())
            yield return $"The figures of {Providers.Label(app)} are of its last use before OmniGraft looked. After you use it again, run 'omnigraft usage'.";
        if (rows.Any(r => r.What.Kind == ResetKind.Short)) yield return "After its reset, a limit of a few hours begins again when the account is next used.";
    }

    /// Without a time, or it would look like midnight.
    private static string Day(DateOnly day, DateTimeOffset now) =>
        day == DateOnly.FromDateTime(now.LocalDateTime) ? "today" : day.ToString(day.Year == now.LocalDateTime.Year ? "ddd d MMM" : "ddd d MMM yyyy", CultureInfo.InvariantCulture);

    public static object Json(IReadOnlyList<AccountResets> all, IReadOnlyList<Row> rows, string? withoutPlans = null) => new
    {
        renewalsProblem = withoutPlans,
        resets = rows.Select(r => new
        {
            app = r.Whose is { } its ? Providers.Key(its.Provider) : null, name = r.Whose?.Name,
            kind = r.What.Kind switch { ResetKind.Renewal => "renewal", ResetKind.End => "end", _ => "limit" }, what = r.What.Name,
            at = r.What.At?.ToUniversalTime(), day = r.What.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            beginsWhenUsed = r.What.IsLimit ? r.What.Kind == ResetKind.Short : (bool?)null, remainingPercent = r.What.Left, read = r.What.Read?.ToUniversalTime(),
        }),
        accounts = all.Select(a => new { app = Providers.Key(a.Account.Provider), name = a.Account.Name, read = a.Read?.ToUniversalTime(), sameAs = a.SameAs?.Name, maybeOfAnotherSignIn = a.MayBeAnothers, problem = a.Problem }),
    };
}
