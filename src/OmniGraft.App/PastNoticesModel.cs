using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One notification of the past, as it is listed.</summary>
internal sealed class PastNoticeRow : TalkRow
{
    private readonly string spokenTime;
    private string answer = "";

    public PastNoticeRow(PastNotice notice, AccountRow? account, string name, DateTimeOffset now, string heading, bool isLast)
    {
        (Notice, Heading, IsLast) = (notice, heading, isLast);
        foreach (var app in Enum.GetValues<Provider>()) if (Providers.Key(app) == notice.App) Provider = app;
        (Colour, Picture) = (account?.Colour, account?.Picture);
        Letter = account?.Letter ?? (Provider is { } its ? Providers.Label(its)[..1] : "");
        var times = (notice.Times ?? []).Where(t => Enum.IsDefined(typeof(HeldKind), t.Kind)).Select(t => new HeldTime(Enum.Parse<HeldKind>(t.Kind), t.At)).ToList();
        var said = new HeldNotice(notice.At, notice.Title, notice.Text, times).Worded(now).Trim();
        Text = name.Length > 0 && said.Length > 0 ? $"{name}: {said}" : name + said;
        spokenTime = Wording.At(notice.At, now);
        Time = ClockTime.Text(Wording.Here(notice.At, now));
        (Reason, ReasonIcon) = notice.Held switch
        {
            null => ("", ""),
            HeldBy.QuietHours => (Phrase.Of("Held back in your quiet hours"), "\uE708"),
            HeldBy.InFront => (Phrase.Of("Held back while you used OmniGraft"), "\uE7B3"),
            HeldBy.Muted => (Provider is { } app ? Phrase.Of($"Not shown, because {Providers.Label(app)} was muted") : Phrase.Of("Not shown, because the app was muted"), "\uE7ED"),
            _ => (Phrase.Of("Held back"), "\uE7ED"),
        };
    }

    public PastNotice Notice { get; }
    public Provider? Provider { get; }
    public bool HasApp => Provider is not null;
    public string Letter { get; }
    /// What the person chose for the account.
    public string? Colour { get; }
    public string? Picture { get; }
    public string Title => Notice.Title;
    public string Text { get; }
    /// Both, as the title alone doesn't say what about.
    public string Copied => $"{Title}\n{Text}".Trim();
    public string Time { get; }
    public string Reason { get; }
    public string ReasonIcon { get; }
    /// Why nothing could be shown for it.
    public string Answer { get => answer; set { Set(ref answer, value); Changed(nameof(Spoken)); } }
    public override string Heading { get; }
    public override bool IsFirst => Heading.Length > 0;
    public override bool IsLast { get; }
    /// With the day, as the heading over the group isn't part of the row.
    public string Spoken => string.Join(". ", new[] { Title, Text.TrimEnd('.'), spokenTime, Reason, Answer }.Where(t => t.Length > 0));
    public override string ToString() => Spoken;
}

/// <summary>The list of past notifications, and where each leads.</summary>
internal sealed class PastNoticesModel(MainModel model) : Observable
{
    internal static string Removed => Phrase.Of("An account that was removed");
    public IReadOnlyList<PastNoticeRow> Rows { get; private set; } = [];
    public bool HasRows => Rows.Count > 0;
    /// Those in the file that the list leaves out because of their date.
    public IReadOnlyList<Guid> LeftOut { get; private set; } = [];
    private bool whole = true;
    public bool CanClear => HasRows || LeftOut.Count > 0 || !whole;
    public string ClearQuestion => !HasRows && LeftOut.Count == 0 ? Phrase.Of("Delete the list? It is damaged and can’t be read.")
        : !HasRows ? Phrase.Count(LeftOut.Count, $"Delete the notification that is left out because of its date?", $"Delete the {Wording.Plain(LeftOut.Count):count} notifications that are left out because of their date?")
        : Phrase.Count(Rows.Count, $"Delete the notification from this list?", $"Delete all {Wording.Plain(Rows.Count):count} notifications from this list?")
            + (LeftOut.Count == 0 ? "" : " " + Phrase.Count(LeftOut.Count, $"1 more, which is left out because of its date, goes too.", $"{Wording.Plain(LeftOut.Count):count} more, which are left out because of their date, go too."));
    /// What is to know about the list as a whole.
    public string Note { get; private set; } = "";
    public string EmptyTitle { get; private set; } = "";
    public string EmptyHint { get; private set; } = "";
    public string EmptyCopied => $"{EmptyTitle}\n{EmptyHint}".Trim();

    /// What is on screen, to write it again. Its names are made each time.
    private (IReadOnlyList<PastNotice> Notices, bool Whole, IReadOnlyList<Guid> LeftOut, string Problem)? last;
    public void NamesChanged() { if (last is { } read) Show(read); }
    /// Whose answer has a message from elsewhere in it.
    private Guid? failed;
    private static string NotRead => Phrase.Of("The list couldn’t be read.");
    private static string NoSessions => Phrase.Of("The open sessions couldn’t be read.");

    public async Task LoadAsync() => Show(await ReadAsync());

    public async Task<(IReadOnlyList<PastNotice> Notices, bool Whole, IReadOnlyList<Guid> LeftOut, string Problem)> ReadAsync()
    {
        try { return await model.LoadNoticesAsync() is var (notices, isWhole, leftOut) ? (notices, isWhole, leftOut, "") : default; }
        catch (Exception e) when (e is not OutOfMemoryException) { return ([], true, [], Problem.Describe(e, NotRead)); }
    }

    /// Only when that takes a while.
    public void SayReading() { EmptyTitle = Phrase.Of("Reading the list…"); Changed(""); }

    public void Show((IReadOnlyList<PastNotice> Notices, bool Whole, IReadOnlyList<Guid> LeftOut, string Problem) read)
    {
        last = read;
        (var notices, whole, LeftOut, var problem) = read;
        var now = model.Now;
        var answers = Rows.Where(r => r.Answer.Length > 0).ToDictionary(r => r.Notice.Id, r => r.Answer);
        var days = notices.GroupBy(n => Wording.Here(n.At, now).Date).ToList();
        Rows = days.SelectMany(d => d.Select((n, i) => RowOf(n, i == 0 ? DayOf(n.At, now) : "", i == d.Count() - 1))).ToList();
        Note = string.Join(" ", new[]
        {
            whole ? "" : Phrase.Of("A part of the list was damaged and is left out."),
            HasRows && !model.KeepNotices ? Phrase.Of("New notifications aren’t added, because the list is turned off in Settings.") : "",
            HasRows || LeftOut.Count == 0 ? "" : Phrase.Count(LeftOut.Count, $"1 is left out because of its date. Clear list… deletes it.", $"{Wording.Plain(LeftOut.Count):count} are left out because of their date. Clear list… deletes them."),
        }.Where(t => t.Length > 0));
        (EmptyTitle, EmptyHint) = HasRows ? ("", "") : problem.Length > 0 ? (Phrase.Of("The list can’t be shown"), HiddenNames.Said(problem, NotRead))
            : model.KeepNotices ? (Phrase.Of("No notifications yet"), Phrase.Count(PastNotices.KeptDays, $"What OmniGraft tells you from now on is listed here for 1 day.", $"What OmniGraft tells you from now on is listed here for {Wording.Plain(PastNotices.KeptDays):count} days."))
            : (Phrase.Of("The list is turned off"), Phrase.Of("Settings › Notifications has the switch for it."));
        Changed("");

        PastNoticeRow RowOf(PastNotice notice, string heading, bool isLast)
        {
            var (row, isKnown) = model.AccountOf(notice);
            // The one it has now, so that it is found again in the list of accounts. Nothing is known while that can't be read.
            var name = row?.Name ?? (notice.Account is null || !model.ShowsList ? "" : isKnown ? Phrase.Of("Default", "an account") : Removed);
            // Somebody may be reading the answer.
            return new(notice, row, name, now, heading, isLast) { Answer = answers.GetValueOrDefault(notice.Id, "") is var answer && notice.Id == failed ? HiddenNames.Said(answer, NoSessions) : answer };
        }
    }

    internal static string DayOf(DateTimeOffset at, DateTimeOffset now) => (now.Date - Wording.Here(at, now).Date).Days switch { 0 => Phrase.Of("Today"), 1 => Phrase.Of("Yesterday"), _ => Wording.Day(at, now) };

    /// Where the notification itself would lead, or why that isn't there any more.
    public async Task<(Action<MainWindow>? Go, string Answer)> LeadAsync(PastNotice notice)
    {
        failed = null;
        switch (notice.Kind)
        {
            case NoticeKind.Limit when notice.About == NoticeAbout.Usage: return (w => w.GoTo(Place.Usage), "");
            case NoticeKind.Limit:
                if (model.AccountOf(notice).Row is not { } row)
                    return (null, model.ShowsList ? Phrase.Of("This account isn’t in the list of accounts any more.") : model.LoadError.Length > 0 ? Phrase.Of("The list of accounts can’t be read now.") : Phrase.Of("The list of accounts is still being read. Try again in a moment."));
                if (!model.Rows.Contains(row)) return (null, Phrase.Of($"{Providers.Label(row.Provider)} is hidden under Settings › Look, and its accounts with it."));
                return (w => w.ShowAccount(row), "");
            case NoticeKind.Budget: return (w => w.GoTo(Place.Usage), "");
            case NoticeKind.Update: return model.OffersUpdate ? (w => w.GoTo(Place.Accounts), "") : (null, Phrase.Of("No update is waiting now."));
            case NoticeKind.ClaudeUpdate: return model.ShowsList && (model.Followers.Any(f => f.Text.Length > 0) || model.Groups.Any(g => g.Caution.Length > 0) || model.ClaudeInstaller.Text.Length > 0) ? (w => w.GoTo(Place.Accounts), "") : (null, Phrase.Of("There is nothing more to see about this update."));
            case NoticeKind.Agent:
                if (!model.ShowConversations) return (null, Phrase.Of("Agents aren’t shown, because conversations are turned off in Settings."));
                if (!model.KnowsSession(notice)) return (w => w.ShowAgents(), "");
                try
                {
                    if (await model.SessionOfAsync(notice) is not { } session) return (null, Phrase.Of("This session isn’t open any more, or has finished long ago."));
                    return await model.GoToAsync(session, guesses: false) ? (_ => { }, "") : (null, Phrase.Of("This session is open, but its window wasn’t found. The page Agents has all open sessions."));
                }
                catch (Exception e) when (e is not OutOfMemoryException) { failed = notice.Id; return (null, Problem.Describe(e, NoSessions)); }
            // Of the same ones on several PCs. What was here before can be put back there.
            case NoticeKind.Settings: return (w => { w.GoTo(Place.Settings); w.SettingsHere.Choose(w.SettingsHere.BackupAndReset); }, "");
            default: return (null, Phrase.Of("This is from a newer version of OmniGraft, which knows what it leads to."));
        }
    }
}
