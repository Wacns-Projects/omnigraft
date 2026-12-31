using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One statement above the accounts. It stands for the account it names, so that a click can show it.</summary>
internal sealed record StripLine(string What, string Name, string Figure, AccountRow Row)
{
    public string Spoken => Phrase.Of($"{What}: {Name}, {Figure}. Show this account");
    /// Whether it stands for the label “Most left” in the list.
    public bool IsMost { get; init; }
    /// The entry that can be opened from the line: the one it names, or another one of the same account. Null when opening helps nobody now.
    public AccountRow? Opens { get; init; }
}

/// <summary>Which account to use next and which one runs out first, over all apps. It says what the rows say, and nothing where there is nothing to compare.</summary>
internal static class Strip
{
    /// Ends says when a limit runs out, as the row itself does.
    public static (StripLine? Best, StripLine? First) Of(IEnumerable<IReadOnlyList<AccountRow>> apps, Settings settings, DateTimeOffset now, Func<AccountRow, Limit, DateTimeOffset?> ends, Func<AccountRow, bool> isOld)
    {
        // Entries for one account have the same figures. The one that lists them is shown.
        var all = apps.SelectMany(rows => SameAccount.Once(rows.Where(r => r.IsCurrent && !isOld(r) && r.Usable is not null), rows)).Select(r => r.ListedAt ?? r).ToList();
        if (all.Count < 2) return default;
        var first = all.Where(r => r.Usable >= 1).SelectMany(r => r.MainChosen.Select(l => (Row: r, l.Label, End: ends(r, l.Limit)))).Where(l => l.End is not null).OrderBy(l => l.End).FirstOrDefault();
        return (BestOf(all, settings, now), first.Row is null ? null : new(Phrase.Of("Runs out first"), MiniLimits.NameOf(first.Row), Phrase.Of($"{Wording.LimitName(first.Label)} limit about {Wording.When(first.End!.Value, now)}"), first.Row));
    }

    private static StripLine? BestOf(List<AccountRow> all, Settings settings, DateTimeOffset now)
    {
        string Figure(double left) => settings.ShowUsed ? Wording.Used(left) : Wording.Left(left);
        // What a long limit still has is gone with its reset, so that is used before anything that keeps.
        var soon = all.Where(r => r.Standing == Standing.ResetsSoon).Select(r => (Row: r, Limit: Listing.EndingSoon(r, now).MinBy(l => l.Resets)!)).OrderBy(r => r.Limit.Resets).FirstOrDefault();
        if (soon.Row is not null)
            return new(Phrase.Of("Use first", "an account"), MiniLimits.NameOf(soon.Row), Phrase.Of($"{Figure(soon.Limit.Remaining)}, resets {Wording.When(soon.Limit.Resets!.Value, now)}", "a limit"), soon.Row) { Opens = Openable(soon.Row) };
        // Compared as they are written, or two rows with the same figure would differ here.
        var most = all.GroupBy(r => Math.Floor(r.Usable!.Value)).MaxBy(g => g.Key)!;
        if (most.Key >= 1)
            return most.ToList() is [{ Usable: { } left } best] ? new(Phrase.Of("Most left", "what is left of a limit"), MiniLimits.NameOf(best), Figure(left), best) { IsMost = true, Opens = Openable(best) } : null;
        var back = all.Select(r => (Row: r, At: BackAt(r))).Where(r => r.At > now).OrderBy(r => r.At).FirstOrDefault();
        return back.Row is null ? null : new(Phrase.Of("Back first", "an account whose limits are used up"), MiniLimits.NameOf(back.Row), Wording.When(back.At!.Value, now), back.Row);
    }

    /// When every limit that is used up has reset. Null when that isn't known, or when the service has stopped the account.
    private static DateTimeOffset? BackAt(AccountRow row)
    {
        if (row.Newest.Stopped is not null) return null;
        var used = row.MainChosen.Select(l => l.Limit).Where(l => l.Remaining < 1).ToList();
        return used.Any(l => l.Resets is null) ? null : used.Max(l => l.Resets);
    }

    private static AccountRow? Openable(AccountRow row)
    {
        var can = row.Joined.Prepend(row).Where(r => r is { CanOpen: true, Installed: true }).ToList();
        return can.FirstOrDefault(r => r.IsOpen == true) ?? can.FirstOrDefault();
    }
}

internal sealed partial class MainModel
{
    /// Null when there is nothing to say. A search or a filter asks something else, and what it leaves out couldn't be shown.
    public StripLine? Best { get => best; private set => Set(ref best, value); }
    public StripLine? RunsOutFirst { get => runsOutFirst; private set => Set(ref runsOutFirst, value); }
    private StripLine? best, runsOutFirst;

    private void ShowStrip()
    {
        (Best, RunsOutFirst) = LeavesOut ? default : Strip.Of(Groups.Where(g => !g.IsHidden).Select(g => (IReadOnlyList<AccountRow>)g.Rows), Settings, now(), EndOf, r => r.ReadAt is not { } read || IsOld(now() - read));
        foreach (var row in AllRows) row.LineSaysMost = Best?.IsMost == true;
    }

    /// When a limit runs out at this pace, if that is still to come. An old figure says nothing about the pace now.
    private DateTimeOffset? EndOf(AccountRow row, Limit limit) => Settings.ShowPace && row.IsCurrent && Forecast.RunsOut(limit, row.ReadAt ?? now()) is { } end && end > now() ? end : null;
}
