using System.Text.Json.Serialization;
using OmniGraft.Core;

namespace OmniGraft.App;

[JsonConverter(typeof(JsonStringEnumConverter<SortBy>))]
internal enum SortBy { MyOrder, LeastLeft, MostLeft, SoonestReset, Plan, OpenFirst }

internal enum Filter { All, Open, Low, Plenty, Attention }

/// <summary>How much room an account takes: everything, one line, or one line while it has plenty left.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<Layout>))]
internal enum Layout { Full, Lines, FoldPlenty, Cards }

/// <summary>What stands out about an account, the most urgent first.</summary>
internal enum Standing { Blocked, Verify, Unpaid, UsedUp, Low, ResetsSoon, MostLeft, None }

/// <summary>The person's choice for one limit of an app. The list they are in is also their order, after the pinned ones.</summary>
internal sealed record LimitChoice(Provider App, string Name, string Label = "", bool Hidden = false, bool Pinned = false);

/// <summary>Which limits are shown, under which names and in what order.</summary>
internal static class Listing
{
    /// Pinned limits come first. Limits without a choice come last, as the service sends them.
    public static IReadOnlyList<(Limit Limit, string Label, bool Pinned)> Choose(IEnumerable<Limit> limits, Provider app, Settings settings)
    {
        var chosen = limits.Select(l => (Limit: l, At: settings.Limits.FindIndex(c => c.App == app && c.Name == l.Name)))
            .Where(l => l.At < 0 || !settings.Limits[l.At].Hidden)
            .OrderBy(l => l.At < 0 ? int.MaxValue : l.At)
            .Select(l => (l.Limit, l.At >= 0 && settings.Limits[l.At].Label is { Length: > 0 } label ? label : l.Limit.Name, Pinned: l.At >= 0 && settings.Limits[l.At].Pinned))
            .OrderBy(l => !l.Pinned);
        return (settings.TightestFirst ? chosen.ThenBy(l => l.Pinned ? 0 : l.Limit.Remaining) : chosen).ToList();
    }

    public static IEnumerable<AccountRow> Sort(IEnumerable<AccountRow> rows, SortBy by) => by switch
    {
        SortBy.LeastLeft => rows.OrderBy(r => r.Usable ?? double.MaxValue),
        SortBy.MostLeft => rows.OrderByDescending(r => r.Usable ?? double.MinValue),
        SortBy.SoonestReset => rows.OrderBy(r => r.SoonestReset ?? DateTimeOffset.MaxValue),
        SortBy.Plan => rows.OrderBy(r => r.PlanText.Length == 0).ThenBy(r => r.PlanText, StringComparer.CurrentCultureIgnoreCase),
        SortBy.OpenFirst => rows.OrderBy(r => r.IsOpen != true),
        _ => rows,
    };

    public static bool Fits(AccountRow row, Filter filter) => filter switch
    {
        Filter.Open => row.IsOpen == true,
        Filter.Low => row.Standing is Standing.Low or Standing.UsedUp,
        Filter.Plenty => row.HasPlenty,
        Filter.Attention => row.SignIn is { SignedIn: false } || row.UsageFailed,
        _ => true,
    };

    /// Compares the accounts of one app. Old figures take no part.
    public static void Rank(IReadOnlyList<AccountRow> rows, Settings settings, DateTimeOffset now)
    {
        var current = SameAccount.Once(rows.Where(r => r.IsCurrent && r.LowestLeft is not null), rows).ToList();
        var most = current.Count < 2 ? null : current.MaxBy(r => r.Usable);
        // Two that are equal are both a good choice, so neither is "the" one.
        if (most is not null && current.Count(r => r.Usable >= most.Usable) > 1) most = null;
        foreach (var row in rows)
            row.Standing = row.Block is { } block ? block.IsVerifying ? Standing.Verify : Standing.Blocked : row.IsUnpaid ? Standing.Unpaid : !row.IsCurrent || row.Usable is not { } left ? Standing.None
                : left <= 0 ? Standing.UsedUp
                : left < settings.RedBelow ? Standing.Low
                // Worth using before it is gone. A 5-hour limit always resets soon, so that says nothing.
                : EndingSoon(row, now).Any() ? Standing.ResetsSoon
                : most is not null && SameAccount.Of(row, rows).Contains(most) ? Standing.MostLeft : Standing.None;
    }

    /// The long limits with something left that is gone within a day.
    public static IEnumerable<Limit> EndingSoon(AccountRow row, DateTimeOffset now) => row.Chosen.Select(l => l.Limit).Where(l => l is { Extra: false, Remaining: >= 20, Window: { } window }
        && window >= TimeSpan.FromDays(1) && l.Resets - now is { } wait && wait > TimeSpan.Zero && wait <= TimeSpan.FromDays(1));

    /// Finds the entries that use one allowance, the newest reading of it, and the entry that stands for them. Nothing here goes by what the main window lists.
    public static void Join(IReadOnlyList<AccountRow> rows, Settings settings)
    {
        foreach (var row in rows)
        {
            var same = SameAccount.Of(row, rows);
            row.Joined = same.Count > 1 ? same : [];
            row.SharesWith = same.FirstOrDefault(r => r != row);
            row.Newest = same.Where(r => r.RawLimits.Count > 0 && SameAccount.OwnsFigures(r)).MaxBy(r => r.LastSuccess) ?? row;
            row.StandsAt = settings.ListOnce && same[0] != row ? same[0] : null;
            // Entries of Claude are each read, so each keeps its own.
            row.LevelsAt = row.Shares is not null && same[0] != row ? same[0] : null;
        }
    }

    /// Chooses the entry that lists the limits of a shared account in the main window. One that is on screen goes first, or its limits would be nowhere.
    public static void Pair(IReadOnlyList<AccountRow> rows, Settings settings)
    {
        foreach (var row in rows)
        {
            var same = SameAccount.Of(row, rows);
            // All of them have the same figures, so it only matters which can be seen.
            var shown = same.FirstOrDefault(r => r.IsMatch) ?? same[0];
            row.ListedAt = settings.ListOnce && shown != row ? shown : null;
            (row.SharedText, row.UsesText) = SameAccount.Texts(row, same, shown, rows, settings.ListOnce);
            row.PanelShared = SameAccount.Texts(row, same, same[0], rows, settings.ListOnce).Shared;
        }
    }

    /// What all accounts of an app have left together, limit by limit. Empty when there is nothing to add up.
    public static string Together(IReadOnlyList<AccountRow> rows, Settings settings)
    {
        var current = SameAccount.Once(rows.Where(r => r.IsCurrent && r.Chosen.Count > 0), rows).ToList();
        if (current.Count < 2) return "";
        var parts = current.SelectMany(r => r.Chosen).GroupBy(l => l.Label).Where(g => g.Count() > 1).Take(3)
            .Select(g => (g.Key, Left: g.Average(l => Math.Clamp(l.Limit.Remaining, 0, 100))))
            .Select(g => $"{Wording.LimitName(g.Key)} {Wording.Within(g.Left, settings.ShowUsed)}").ToList();
        if (parts.Count == 0) return "";
        var low = current.Count(r => r.Standing is Standing.Low or Standing.UsedUp);
        var unsure = current.Any(r => SameAccount.MayBeAnothers(r, current, rows));
        var list = string.Join(Phrase.Comma, parts);
        return (unsure ? Phrase.Count(current.Count, $"On average over 1 entry: {list}.", $"On average over {Numbers.Count(current.Count):count} entries: {list}.")
                : Phrase.Count(current.Count, $"On average over 1 account: {list}.", $"On average over {Numbers.Count(current.Count):count} accounts: {list}."))
            + (low == 0 ? "" : " " + Phrase.Count(low, $"1 is running low.", $"{Numbers.Count(low):count} are running low."))
            + (unsure ? " " + Phrase.Of("Some may use the same account.") : "");
    }
}
