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
internal enum Standing { UsedUp, Low, ResetsSoon, MostLeft, None }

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
        var current = rows.Where(r => r.IsCurrent && r.LowestLeft is not null).ToList();
        var most = current.Count < 2 ? null : current.MaxBy(r => r.Usable);
        // Two that are equal are both a good choice, so neither is "the" one.
        if (most is not null && current.Count(r => r.Usable >= most.Usable) > 1) most = null;
        foreach (var row in rows)
            row.SharesWith = row.Allowance is null ? null : rows.FirstOrDefault(r => r != row && r.Allowance == row.Allowance);
        foreach (var row in rows)
            row.Standing = !row.IsCurrent || row.Usable is not { } left ? Standing.None
                : left <= 0 ? Standing.UsedUp
                : left < settings.RedBelow ? Standing.Low
                // Worth using before it is gone. A 5-hour limit always resets soon, so that says nothing.
                : row.Chosen.Any(l => l.Limit is { Extra: false, Remaining: >= 20, Window: { } window } && window >= TimeSpan.FromDays(1)
                    && l.Limit.Resets - now is { } wait && wait > TimeSpan.Zero && wait <= TimeSpan.FromDays(1)) ? Standing.ResetsSoon
                : row == most ? Standing.MostLeft : Standing.None;
    }

    /// What all accounts of an app have left together, limit by limit. Empty when there is nothing to add up.
    public static string Together(IReadOnlyList<AccountRow> rows, Settings settings)
    {
        // One allowance counts once, however many accounts use it.
        var current = rows.Where(r => r.IsCurrent && r.Chosen.Count > 0).DistinctBy(r => (object?)r.Allowance ?? r).ToList();
        if (current.Count < 2) return "";
        var parts = current.SelectMany(r => r.Chosen).GroupBy(l => l.Label).Where(g => g.Count() > 1).Take(3)
            .Select(g => (g.Key, Left: g.Average(l => Math.Clamp(l.Limit.Remaining, 0, 100))))
            .Select(g => $"{Wording.Capital(g.Key)} {(settings.ShowUsed ? Wording.Used(g.Left) : Wording.Left(g.Left)).ToLowerInvariant()}").ToList();
        if (parts.Count == 0) return "";
        var low = current.Count(r => r.Standing is Standing.Low or Standing.UsedUp);
        return $"On average over {current.Count} accounts: {string.Join(", ", parts)}." + (low == 0 ? "" : low == 1 ? " 1 is running low." : $" {low} are running low.");
    }
}
