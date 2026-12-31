using OmniGraft.Core;

namespace OmniGraft.App;

/// When limits reset and plans renew. All of it comes from the last readings and the person's own list: nothing here asks a service.
internal sealed partial class MainModel
{
    /// Every account that has something to come, in the person's order, and then the plans that are for none of them.
    public IReadOnlyList<ResetRow> ResetRows()
    {
        var plans = Subscriptions.All.Where(s => !s.HasEnded(Today)).ToList();
        var rows = new List<ResetRow>();
        foreach (var (row, same) in ResetAccounts())
        {
            var links = same.Select(LinkTo).ToList();
            var its = plans.Where(p => p.Account is { } link && links.Contains(link)).ToList();
            plans.RemoveAll(its.Contains);
            // The account that was added first keeps its mark when others join it later.
            var whose = same.Select(r => r.Account).OrderBy(a => a.Created).ThenBy(Key, StringComparer.Ordinal).First();
            var marks = LimitMarks(row, whose).Concat(its.Select(PlanMark)).OrderBy(m => m.Moment).ToList();
            if (marks.Count > 0) rows.Add(new($"{Key(whose)}|{whose.Created:O}", NameOf(row), marks) { App = row.Provider, Letter = row.Letter, Colour = row.Colour, Picture = row.Picture });
        }
        rows.AddRange(plans.Select(p => (Plan: p, Mark: Alone(PlanMark(p)))).OrderBy(p => p.Mark.Moment)
            .Select(p => new ResetRow(p.Plan.Id.ToString(), HiddenNames.Own(p.Plan.Name), [p.Mark]) { Letter = AccountMark.First(HiddenNames.Own(p.Plan.Name)) }));
        return rows;

        // The row has the name of the plan already.
        ResetMark Alone(ResetMark mark) => mark with { Title = mark.What.Kind == ResetKind.End ? Phrase.Of("Ends", "a plan") : Phrase.Of("Renews", "a plan"), Brief = PlanWhen(mark.What), Words = PlanWhen(mark.What) + "." };
        string PlanWhen(ComingReset its) => its.Kind == ResetKind.End ? Phrase.Of($"Ends {DayOf(its)}") : Phrase.Of($"Renews {DayOf(its)}");
    }

    private string DayOf(ComingReset its) => its.Day == Today ? Phrase.Of("today", "inside a sentence") : Wording.Day(its.Day, Today, Wording.Dates);

    /// For which accounts no reset of a limit is known, and why.
    public IReadOnlyList<string> WithoutReset() =>
        [.. ResetAccounts().Where(a => LimitMarks(a.Row, a.Row.Account).Count == 0).GroupBy(a => WhyNone(a.Row)).Select(g => $"{g.Key}: {string.Join(Phrase.Comma, g.Select(a => NameOf(a.Row)))}")];

    /// One allowance counts once, however many entries use it.
    private IEnumerable<(AccountRow Row, IReadOnlyList<AccountRow> Same)> ResetAccounts() => Groups.Where(g => !g.IsHidden)
        .SelectMany(g => SameAccount.Once(g.Rows, g.Rows).Select(r => (r, (IReadOnlyList<AccountRow>)SameAccount.Of(r, g.Rows)))).Where(a => a.r.Installed || !a.r.Account.IsDefault);

    private static string NameOf(AccountRow row) => HiddenNames.WithApp(row.Account, usual: Phrase.Of("default", "an account"));

    private string WhyNone(AccountRow row) =>
        NoReset.Why(row.Account, row.SignIn, row.ReadAt, row.Newest.RawLimits, now(), row.Newest.OverOf is { } read && read == (row.ReadAt ?? read),
            row is { ReadAt: null, LastOf: { } last, SignIn: { } signIn } && Figures.AreLeftOut(row.Account, signIn, last.Who, last.ReadAs, last.Source)).Replace('\'', '’');

    private List<ResetMark> LimitMarks(AccountRow row, Account whose)
    {
        if (row.Account.Paused || row.ReadAt is not { } read) return [];
        var at = now();
        var isOld = !row.IsCurrent || DailyShare.IsOld(at - read, PaceOf(row));
        return [.. row.Chosen.SelectMany(l => ComingResets.Of([l.Limit], read, at).Select(r =>
        {
            var (resets, name, asOf) = (r.At!.Value, Wording.LimitName(l.Label), Wording.At(read, at));
            var when = Wording.When(resets, at);
            var brief = l.Limit.Remaining <= 0
                ? isOld ? Phrase.Of($"{name} limit used up until {when}, as of {asOf}") : Phrase.Of($"{name} limit used up until {when}")
                : isOld ? Phrase.Of($"{name} limit resets {when}, as of {asOf}") : Phrase.Of($"{name} limit resets {when}");
            var left = Settings.ShowUsed ? Wording.Used(l.Limit.Remaining) : Wording.Left(l.Limit.Remaining);
            var old = isOld ? " " + Phrase.Of($"As of {asOf}.") : "";
            return new ResetMark(r, resets, DateOnly.FromDateTime(Wording.Here(resets, at).DateTime), Phrase.Of($"{name} limit resets"), $"{Phrase.Of($"{name} limit")}: {left}. {Wording.Resets(resets, at)}.{old}", isOld)
            {
                Left = isOld ? Phrase.Of($"{left}, as of {asOf}") : left, Id = ["limit", Key(whose), whose.Created.UtcDateTime.ToString("O"), l.Limit.Name],
                Brief = brief,
            };
        }))];
    }

    private ResetMark PlanMark(Subscription plan) => PlanMark(plan, ComingResets.Next(plan, Today)!);

    private ResetMark PlanMark(Subscription plan, ComingReset its)
    {
        var name = HiddenNames.Own(plan.Name);
        var title = plan.Renews ? Phrase.Of($"{name} renews") : Phrase.Of($"{name} ends");
        var brief = plan.Renews ? Phrase.Of($"{name} renews {DayOf(its)}") : Phrase.Of($"{name} ends {DayOf(its)}");
        return new(its, ResetCalendar.Begins(its.Day.ToDateTime(default), now()), its.Day, title, brief + ".", false)
        {
            // By its month, so that another day in the same month changes the entry.
            Brief = brief, Id = ["plan", plan.Id.ToString("N"), its.Day.ToString(plan.Every == Every.Year ? "yyyy" : "yyyy-MM", System.Globalization.CultureInfo.InvariantCulture)],
        };
    }

    /// For the calendar file: each reset that is known, and a year of renewals. Names are as they are shown now.
    public IReadOnlyList<CalendarEntry> CalendarEntries()
    {
        if (Settings.CalendarId.Length == 0) { Settings.CalendarId = Guid.NewGuid().ToString("N"); SaveSettings(); }
        var plans = Subscriptions.All.ToDictionary(s => s.Id);
        return [.. ResetRows().SelectMany(row => row.All.SelectMany(mark => mark.What.Plan is not { } id ? [Entry(row, mark)]
            : ComingResets.Of(plans[id], Today, Today.AddYears(1)).DefaultIfEmpty(mark.What).Select(r => Entry(row, PlanMark(plans[id], r)))))];

        CalendarEntry Entry(ResetRow row, ResetMark mark) => new(CalendarFile.IdOf(Settings.CalendarId, [.. mark.Id]), Phrase.Bare(row.HasApp ? $"{row.Name}: {mark.Title}" : mark.Title), Phrase.Bare(About(row, mark)), mark.Day, mark.What.At);
        // Whoever reads it does so on another day, so it says nothing like “tomorrow”.
        string About(ResetRow row, ResetMark mark)
        {
            if (mark.What.Read is not { } read) return Phrase.Of("From your list of subscriptions in OmniGraft.");
            var then = Wording.Here(read, now());
            var (left, day) = (Settings.ShowUsed ? Wording.Used(mark.What.Left!.Value) : Wording.Left(mark.What.Left!.Value), then.ToString("D", Wording.Dates));
            return (row.App is { } app && AppParts.LimitsAreHere(app) ? Phrase.Of($"{left} when {Providers.Label(app)} wrote it down on {day} at {ClockTime.Text(then)}.") : Phrase.Of($"{left} when OmniGraft read it on {day} at {ClockTime.Text(then)}."))
                + (mark.What.Kind == ResetKind.Short ? " " + Phrase.Of("After this, the limit begins again when the account is next used.") : "");
        }
    }

    /// Returns what came of it, to say beside the button.
    public async Task<string> SaveCalendarAsync(string file)
    {
        var entries = CalendarEntries();
        try { await System.IO.File.WriteAllTextAsync(file, CalendarFile.Write(entries, now())); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { return Problem.Describe(e, Phrase.Of("The file couldn’t be saved.")); }
        return Phrase.Count(entries.Count, $"Saved with 1 date.", $"Saved with {Wording.Plain(entries.Count):count} dates.");
    }
}
