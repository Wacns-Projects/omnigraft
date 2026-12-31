using OmniGraft.Core;

namespace OmniGraft.App;

/// The figures of a row: as they were before, as they are shown, and their past.
internal sealed partial class MainModel
{
    /// Shows what was known when OmniGraft last ran, until the first reading of this run.
    private void Restore()
    {
        foreach (var row in AllRows.Where(r => !r.LookedUp))
        {
            row.LookedUp = true;
            if (memory.Of(row.Account) is not { } known || known.Read > now()) continue;
            if (known.WaitUntil > now()) row.WaitUntil = known.WaitUntil;
            if (known.Plan == "Free") row.FreeFor = known.Who ?? "";
            row.LastRead = known.Asked <= now() ? known.Asked : null;
            var limits = known.Limits.Where(l => Figures.StillHolds(l, known.Read, now())).ToList();
            row.OverOf = limits.Count < known.Limits.Count ? known.Read : known.OverOf;
            // A wait holds for an account whose checks are off too, as they can be turned on again.
            if (limits.Count == 0 || row.Account.Paused)
            {
                // Whoever signs in next must not get the reason of somebody else.
                if (known.Who is not null || known.ReadAs is not null) row.LastOf = new(known.Who, known.ReadAs, known.Source);
                continue;
            }
            (row.RawLimits, row.Plan, row.SavedResets) = (limits, known.Plan ?? "", known.SavedResets);
            (row.Spending, row.Who, row.WhosePast, row.Source) = (known.Spending, known.Who, known.WhosePast ?? known.Who, known.Source);
            row.ReadAs = known.ReadAs;
            (row.Restored, row.LastSuccess, row.LastRead) = (true, known.Read, row.LastRead ?? known.Read);
        }
    }

    /// Finished when the last figures are on the disk.
    internal Task Saved => saves.Done;

    private void SaveFigures()
    {
        if (!ShowsList) return;
        var all = AllRows.Where(r => r.LastSuccess is not null && r.RawLimits.Count > 0 || r.WaitUntil > now() || now() - r.LastRead < ReadAtMostEvery || r.FreeFor is not null || r.OverOf is not null || r.LastOf is not null).ToDictionary(r => Key(r.Account), r =>
            new Figures(r.LastSuccess ?? now(), r.Account.Created, r.RawLimits)
            {
                Plan = r.Plan.Length > 0 ? r.Plan : r.FreeFor is null ? null : "Free", SavedResets = r.SavedResets, Spending = r.Spending, WaitUntil = r.WaitUntil, Asked = r.LastRead, Who = r.Who ?? Last(r)?.Who ?? (r.FreeFor is { Length: > 0 } free ? free : null), WhosePast = r.WhosePast, Source = r.Source ?? Last(r)?.Source, ReadAs = r.ReadAs ?? Last(r)?.ReadAs, OverOf = r.OverOf,
            });
        static ReadOf? Last(AccountRow row) => row.LastSuccess is null ? row.LastOf : null;
        memory.Keep(all);
    }

    /// The entries whose past readings belong to the figures a row shows. ChatGPT's all have every reading already.
    internal static IReadOnlyList<AccountRow> PastsOf(AccountRow row) => row.Shares is null && row.Joined.Count > 0 ? row.Joined : [row];
    /// Whether a reading that HistoryAsync gave still belongs there, as somebody else can have signed in since.
    internal static bool IsPastOf(AccountRow row, LimitReading reading) => PastsOf(row).Any(r => IsFrom(r, row, reading));
    private static string? PersonOf(AccountRow row) => Figures.Mark(row.Account, row.ReadAs?.Who);
    /// Marks are different at each entry.
    private static bool IsFrom(AccountRow read, AccountRow row, LimitReading reading) => read.LastSuccess is not null && EntryOf(read, []).Has(reading, read == row);

    /// The past readings of the person and organisation whose figures the row shows, and of the sign-in they were read with. The oldest first.
    public async Task<IReadOnlyList<LimitReading>> HistoryAsync(AccountRow row)
    {
        await saves.Done;
        var from = PastsOf(row).Select(r => (Row: r, r.Account)).ToList();
        var all = await Task.Run(() => from.SelectMany(f => backend.LoadHistory(f.Account).Select(r => (f.Row, Reading: r))).ToList());
        // Compared last, as somebody else can have signed in meanwhile.
        return all.Where(r => PastsOf(row).Contains(r.Row) && IsFrom(r.Row, row, r.Reading)).Select(r => r.Reading).Where(r => r.At > now().AddDays(-LimitHistory.KeptDays)).OrderBy(r => r.At).ToList();
    }

    /// Erases the past readings of an account, whoever they are of. Returns what is wrong, or null.
    public async Task<string?> ClearHistoryAsync(AccountRow row)
    {
        try { await memory.ClearAsync(row.Account); return null; }
        catch (Exception e) { return Problem.Describe(e, Phrase.Of("The history couldn’t be cleared.")); }
    }

    /// Says how old figures are once that matters.
    private string Age(AccountRow row)
    {
        // The note says it then.
        if (row.UsageFailed && !row.IsCurrent || row.AtWork || row.Chosen.Count == 0) return "";
        return OldSince(row) is { } read ? Phrase.Of($"As of {Wording.At(read, now())}") : "";
    }

    /// Goes after an old figure. Whatever isn't IsCurrent is never told as if it were of now: no warning, no pace, no advice, no icon.
    private string AsOf(AccountRow row) => OldSince(row) is { } read ? " " + Phrase.Of($"as of {Wording.At(read, now())}", "after a figure") : "";
    private DateTimeOffset? OldSince(AccountRow row) => row.ReadAt is { } read && (!row.IsCurrent || DailyShare.IsOld(now() - read, PaceOf(row))) ? read : null;

    private bool IsOld(TimeSpan age) => DailyShare.IsOld(age, Settings.RefreshEvery);

    /// The limits of its own last reading that the person wants to see.
    private IReadOnlyList<(Limit Limit, string Label, bool Pinned)> OwnChosen(AccountRow row) => Listing.Choose(row.RawLimits, row.Account.Provider, Settings);

    private void DropOver(AccountRow row)
    {
        if (row.LastSuccess is { } read && now() - read >= GetsOld && row.RawLimits.Any(l => !Figures.StillHolds(l, read, now())))
        {
            var holding = row.RawLimits.Where(l => Figures.StillHolds(l, read, now())).ToList();
            KeepOver(row, holding);
            (row.RawLimits, row.OverOf) = (holding, read);
            if (row.RawLimits.Count == 0 && row.UsageNote.Length == 0) row.UsageNote = Phrase.Of("The limits have reset since they were last read. Choose Refresh to see them.");
        }
    }

    private void ShowLimits(AccountRow row)
    {
        DropOver(row);
        var from = row.Newest;
        if (from != row) DropOver(from);
        row.Chosen = OwnChosen(from);
        row.Written = row.WrittenFrom;
        // Another entry can have brought newer figures since it failed. While it is read, the note says that.
        if (row.UsageFailed && !row.Reading && row.Problem.Length > 0) row.SayNote(AsRead(row, row.ProblemWords));
        row.Limits = row.Chosen.Select(l => LimitRow.From(l.Limit, Settings, now(), row.ReadAt, l.Label) with { IsPinned = l.Pinned }).ToList();
        var lines = row.Chosen.Select(l => (Name: l.Label, End: EndOf(row, l.Limit))).Where(l => l.End is not null)
            .Select(l => Phrase.Of($"At this pace, the {Inside(l.Name)} limit runs out about {Wording.When(l.End!.Value, now())}.")).ToList();
        var soon = lines.ToList();
        // Once one has expired, only a new reading can say how many are left.
        if (from.SavedResets is { } saved && !(saved.FirstExpires <= now()))
            lines.Add(SavedText(saved));
        lines.AddRange(Wording.Spending(from.Spending));
        var stopped = row.IsCurrent && from.Stopped is { } why ? Usage.Said(why) : null;
        if (stopped is not null) lines.Insert(0, stopped);
        // Claude and ChatGPT normally have one, so that its absence could look like a fault.
        if (row.IsCurrent && row.Provider is (Provider.Claude or Provider.ChatGpt) && from.RawLimits.Count > 0 && from.NoShortLimit)
            lines.Add(Phrase.Of("This account has no 5-hour limit."));
        var allHidden = from.RawLimits.Count > 0 && row.Chosen.Count == 0 ? Phrase.Of("Every limit of this account is hidden. Choose in Settings which ones to show.") : null;
        if (allHidden is not null) lines.Add(allHidden);
        row.Outlook = string.Join("\n", lines);
        row.Soon = string.Join("\n", soon.Concat(new[] { stopped, allHidden }.OfType<string>()).Distinct());
        row.ReadWith = from == row && row.RawLimits.Count > 0 ? Wording.ReadWith(row.Source, row.Account.ReadFrom) : "";
        (row.Age, row.AsOf) = (Age(row), AsOf(row));
    }

    /// The name of a limit inside a sentence.
    private static string Inside(string limit) => Wording.LimitWithin(limit);

    private static void Pause(AccountRow row)
    {
        Forget(row);
        row.UsageNote = Phrase.Of("Usage checks are off for this account.");
    }

    private static void Forget(AccountRow row)
    {
        if (row.Who is not null || row.ReadAs is not null) row.LastOf = new(row.Who, row.ReadAs, row.Source);
        (row.RawLimits, row.Chosen, row.Limits, row.SavedResets, row.SavedCount) = ([], [], [], null, null);
        (row.Spending, row.Stopped, row.Allowance, row.SharesWith, row.Who, row.WhosePast, row.Source, row.NoShortLimit) = (null, null, null, null, null, null, null, false);
        (row.Plan, row.Outlook, row.Soon, row.ReadWith, row.Age, row.UsageFailed, row.Restored) = ("", "", "", "", "", false, false);
        (row.AtWork, row.IsOutdated, row.ReadAs, row.ProblemWords, row.OverOf, row.Over) = (false, false, null, Nothing, null, null);
        (row.Joined, row.Newest, row.Written, row.Seen) = ([], row, null, []);
        (row.Second, row.FirstTitle, row.SecondTitle, row.SecondNote, row.SecondLimits) = (null, "", "", "", []);
    }

    /// What the marks of an account begin with. The two sign-ins can be different people, and the app's can change its organisation, so what was told about one says nothing about another.
    private static (string? Shared, string Account) MarksOf(AccountRow row)
    {
        var shared = row.Shares is { } whose ? $"{Providers.Key(row.Account.Provider)}|{ReadGate.CodeOf(whose)}" : null;
        return (shared, shared ?? Key(row.Account) + (row.Source == LimitSource.Command ? "|" + row.Source : row.Source == LimitSource.App && row.Who is { } who ? "|" + who : ""));
    }
}
