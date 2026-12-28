using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One statement above the accounts. It stands for the account it names, so that a click can show it.</summary>
internal sealed record StripLine(string What, string Name, string Figure, AccountRow Row)
{
    public string Spoken => Phrase.Of($"{What}: {Name}, {Figure}. Show this account");
}

/// <summary>Which account has the most left and which one runs out first, over all apps. It says what the rows say, and nothing where there is nothing to compare.</summary>
internal static class Strip
{
    /// Ends says when a limit runs out, as the row itself does.
    public static (StripLine? Most, StripLine? First) Of(IEnumerable<IReadOnlyList<AccountRow>> apps, Settings settings, DateTimeOffset now, Func<AccountRow, Limit, DateTimeOffset?> ends, Func<AccountRow, bool> isOld)
    {
        // Entries for one account have the same figures. The one that lists them is shown.
        var all = apps.SelectMany(rows => SameAccount.Once(rows.Where(r => r.IsCurrent && !isOld(r) && r.Usable is not null), rows)).Select(r => r.ListedAt ?? r).ToList();
        if (all.Count < 2) return default;
        // Compared as they are written, or two rows with the same figure would differ here.
        var most = all.GroupBy(r => Math.Floor(r.Usable!.Value)).MaxBy(g => g.Key)!.ToList();
        var first = all.Where(r => r.Usable > 0).SelectMany(r => r.MainChosen.Select(l => (Row: r, l.Label, End: ends(r, l.Limit)))).Where(l => l.End is not null).OrderBy(l => l.End).FirstOrDefault();
        return (most is [{ Usable: >= 1 and var left } best] ? new(Phrase.Of("Most left", "what is left of a limit"), MiniLimits.NameOf(best), settings.ShowUsed ? Wording.Used(left) : Wording.Left(left), best) : null,
            first.Row is null ? null : new(Phrase.Of("Runs out first"), MiniLimits.NameOf(first.Row), Phrase.Of($"{Wording.LimitName(first.Label)} limit about {Wording.When(first.End!.Value, now)}"), first.Row));
    }
}

internal sealed partial class MainModel
{
    /// Null when there is nothing to say. A search or a filter asks something else, and what it leaves out couldn't be shown.
    public StripLine? MostLeft { get => mostLeft; private set => Set(ref mostLeft, value); }
    public StripLine? RunsOutFirst { get => runsOutFirst; private set => Set(ref runsOutFirst, value); }
    private StripLine? mostLeft, runsOutFirst;

    private void ShowStrip()
    {
        (MostLeft, RunsOutFirst) = LeavesOut ? default : Strip.Of(Groups.Where(g => !g.IsHidden).Select(g => (IReadOnlyList<AccountRow>)g.Rows), Settings, now(), EndOf, r => r.ReadAt is not { } read || IsOld(now() - read));
        foreach (var row in AllRows) row.LineSaysMost = MostLeft is not null;
    }

    /// When a limit runs out at this pace, if that is still to come. An old figure says nothing about the pace now.
    private DateTimeOffset? EndOf(AccountRow row, Limit limit) => Settings.ShowPace && row.IsCurrent && Forecast.RunsOut(limit, row.ReadAt ?? now()) is { } end && end > now() ? end : null;
}
