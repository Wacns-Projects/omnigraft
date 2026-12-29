using OmniGraft.Core;

namespace OmniGraft.App;

/// What is told about limits, when, and what else it starts.
internal sealed partial class MainModel
{
    public QuietHours Quiet => field ??= new(Settings, now) { IsInFront = () => IsInFront(), IsStillTrue = IsStillTrue };
    /// Whether the person is using a window of OmniGraft. Set by the running app.
    public Func<bool> IsInFront { get; set; } = () => false;

    public bool AlertWhenTooFast { get => Settings.AlertWhenTooFast; set => Choose(() => Settings.AlertWhenTooFast = value); }
    public bool AlertWhenMuchLeft { get => Settings.AlertWhenMuchLeft; set => Choose(() => Settings.AlertWhenMuchLeft = value); }
    public bool AlertBeforeExpiry { get => Settings.AlertBeforeExpiry; set => Choose(() => Settings.AlertBeforeExpiry = value); }
    public bool AlertWhenResetEarly { get => Settings.AlertWhenResetEarly; set => Choose(() => Settings.AlertWhenResetEarly = value); }
    public bool AlertWhenWorthChanges { get => Settings.AlertWhenWorthChanges; set => Choose(() => Settings.AlertWhenWorthChanges = value); }
    public bool AlertsAtAll => Settings.AlertBelow != 0 || Settings.OwnLevels.Any(l => l.Below != "0");
    public void ChooseLevel(AccountLink? account, bool isLong, string below) => Choose(() => Levels.Choose(Settings, account, isLong, below));

    /// The chosen sound, or none while it should be quiet.
    public string Heard(string sound) => Settings.MuteSounds || Quiet.IsOn ? Settings.Silent : sound;

    public bool QuietAtNight { get => Settings.QuietAtNight; set => Choose(() => Settings.QuietAtNight = value); }
    public int QuietFrom { get => Settings.QuietFrom; set => Choose(() => Settings.QuietFrom = value); }
    public int QuietTo { get => Settings.QuietTo; set => Choose(() => Settings.QuietTo = value); }
    public IReadOnlyList<Choice<int>> QuietTimes => Enumerable.Range(0, 48).Select(i => new Choice<int>(i * 30, ClockTime.Text(new TimeOnly(i / 2, i % 2 * 30)))).ToList();
    public string QuietState => !Settings.QuietAtNight ? "" : Settings.QuietFrom == Settings.QuietTo ? Phrase.Of("Choose two different times. Until then, nothing is held back.")
        : !Quiet.IsOn ? "" : Phrase.Of($"It is quiet now, until {ClockTime.Text(new TimeOnly(Settings.QuietTo / 60, Settings.QuietTo % 60))}.")
            + (Quiet.Count == 0 ? "" : " " + Phrase.Count(Quiet.Count, $"1 notification is held back.", $"{Wording.Plain(Quiet.Count):count} notifications are held back."));

    public bool QuietInFront { get => Settings.QuietInFront; set => Choose(() => Settings.QuietInFront = value); }
    public string FrontState => Quiet.IsOn || !Quiet.IsLooking || Quiet.CountInFront is not (> 0 and var held) ? ""
        : Phrase.Count(held, $"1 notification is held back until you use another program.", $"{Wording.Plain(held):count} notifications are held back until you use another program.");

    /// Holds a notification back in quiet hours. One that isn't kept is forgotten when OmniGraft quits.
    public bool HoldsBack(string title, string text, bool keep, Place about = Place.Accounts, Provider? app = null)
    {
        if (!Quiet.Hold(title, text, keep, about: about, app: app)) return false;
        if (keep) SaveSettings();
        Changed(nameof(QuietState));
        return true;
    }

    /// The page that has more about the notification that is raised now.
    public Place AlertIsAbout { get; private set; }
    private void Raise(string title, Func<string> text, Place about, string? undetailed = null, CameBack? back = null) { (AlertIsAbout, AlertUndetailed, AlertWords, AlertBack) = (about, undetailed ?? Undetailed.Any, text, back); Alert?.Invoke(title, text()); }
    /// About OmniGraft itself or all apps together, which can't be muted.
    private void Tell(string kind, string title, string text, bool keep, Place about = Place.Accounts)
    {
        var held = HoldsBack(title, text, keep, about);
        Remember(new PastNotice(Guid.NewGuid(), now(), kind, title, text) { Held = held ? HeldBy.QuietHours : null });
        if (!held) Raise(title, () => text, about, kind == NoticeKind.Budget ? Undetailed.Usage : Undetailed.Update);
    }

    /// Shows what was held once the quiet hours are over, one notification at a time. Called every few seconds.
    public void TellHeld()
    {
        // .NET keeps the time zone it started with, and would hold the quiet hours of the old one after a journey.
        TimeZoneInfo.ClearCachedData();
        Changed(nameof(QuietState));
        Changed(nameof(FrontState));
        var held = Settings.Held.Count;
        var next = Quiet.Next();
        if (Settings.Held.Count != held) SaveSettings();
        if (next is not var (title, _)) return;
        Changed(nameof(QuietState));
        Changed(nameof(FrontState));
        Raise(title, Quiet.NextWords, Quiet.NextWasAbout, back: Quiet.NextBack);
        SendToService(Quiet.NextLimits);
    }

    /// The marks, and what is held back, are saved together, so that nothing is told twice or lost after a restart.
    private void TellAbout(AccountRow row, IReadOnlyList<(Limit Limit, string Label, UsageAlert? Alert)> due, bool expires, bool marked)
    {
        // Each entry of Claude is read and told about by itself.
        var listed = row.Shares is null ? row : row.StandsAt ?? row;
        var told = new List<(HeldNotice Notice, LimitEvent What)>();
        var more = new List<LimitEvent>();
        var back = due.Where(d => d.Alert == UsageAlert.Back).Select(d => (d.Limit, d.Label)).ToList();
        // A limit for one kind of work never stopped the account, so alone it is told by its name.
        var isUsable = back.Any(b => !b.Limit.Extra);
        foreach (var group in ByGroup(back))
        {
            told.Add((UsableAgain(row, listed, group), EventOf(row, listed, group[0].Limit, LimitEvent.Back)));
            more.AddRange(group.Skip(1).Select(b => EventOf(row, listed, b.Limit, LimitEvent.Back)));
        }
        foreach (var (limit, label, alert) in due)
            if (alert is { } its && !(isUsable && its == UsageAlert.Back)) told.Add(Worded(row, listed, limit, label, its));
        // The entry it is told about can be signed out by now, though another one read the limit. Your own program still hears of the limit.
        foreach (var its in told.Where(t => t.Notice.Back is { } came && UsabilityOf(came) != Usability.Usable).ToList()) { told.Remove(its); more.Add(its.What); }
        if (expires && row.SavedResets is { FirstExpires: { } end } saved)
            told.Add((new(now(), Phrase.Of($"A saved reset of {Providers.Label(row.Account.Provider)} expires soon"), $"{listed.RealName}: {SavedCount(saved)}", [Expiry(saved, end)], App: row.Account.Provider, Name: listed.RealName, Key: Key(listed.Account)),
                new(LimitEvent.ResetExpires, row.Account.Provider, listed.RealName) { Expires = end }));
        TellAll(listed, told, more, marked);
    }

    private void TellAll(AccountRow listed, IReadOnlyList<(HeldNotice Notice, LimitEvent What)> told, IReadOnlyList<LimitEvent> more, bool marked)
    {
        var muted = Mutes(listed.Account.Provider);
        var shown = told.Select(t => t.Notice).Where(n => !muted && !Quiet.Hold(n.Title, n.Text, keep: true, n.Times, n.About, aboutLimit: true, app: n.App, name: n.Name, key: n.Key, back: n.Back)).ToList();
        if (marked || told.Count > 0) SaveSettings();
        if (told.Count > shown.Count) { Changed(nameof(QuietState)); Changed(nameof(FrontState)); }
        // Either all of them were held back or none.
        var why = muted ? HeldBy.Muted : told.Count == shown.Count ? null : Quiet.IsOn ? HeldBy.QuietHours : HeldBy.InFront;
        Remember(() => [.. told.Select(t => Past(t.Notice, t.What, listed, why))]);
        foreach (var notice in shown) Raise(notice.Title, () => notice.Worded(notice.At), notice.About, notice.About == Place.Usage ? Undetailed.Usage : Undetailed.Account, notice.Back);
        SendToService(shown);
        if (!Settings.RunsCommand || told.Count + more.Count == 0) return;
        // Here and not at each program: one that isn't there fails at once, before the next one is in the queue.
        if (running.IsCompleted) failed = false;
        foreach (var what in told.Select(t => t.What).Concat(more)) _ = RunCommandAsync(what);
    }

    private (HeldNotice, LimitEvent) Worded(AccountRow row, AccountRow listed, Limit limit, string label, UsageAlert alert)
    {
        var app = Providers.Label(row.Account.Provider);
        var left = $"{listed.RealName}: {LeftOf(limit, label)}";
        var (at, read) = (now(), row.LastSuccess ?? now());
        List<HeldTime> times = limit.Resets is { } end && alert != UsageAlert.Back ? [new(HeldKind.Resets, end)] : [];
        if (alert == UsageAlert.TooFast) times.Insert(0, new(HeldKind.RunsOut, Forecast.RunsOut(limit, read) ?? at));
        var (title, text, kind) = alert switch
        {
            UsageAlert.Low => (Phrase.Of($"{app} usage is low"), left, LimitEvent.Low),
            UsageAlert.UsedUp => (Phrase.Of($"{app} limit used up"), $"{listed.RealName}: {Phrase.Of($"{Wording.LimitName(label)} limit.")}", LimitEvent.UsedUp),
            UsageAlert.TooFast => (Phrase.Of($"{app} limit may run out early"), left, LimitEvent.TooFast),
            UsageAlert.MuchLeft => (Phrase.Of($"Much is left of a {app} limit"), left, LimitEvent.MuchLeft),
            _ => (Phrase.Of($"{app} limit is back"), left + string.Concat(OwnChosen(row).Where(l => l.Limit.Remaining <= 0).Select(l => " " + StillUsedUp(l.Label))), LimitEvent.Back),
        };
        return (new(at, title, text, times, App: row.Account.Provider, Name: listed.RealName, Key: Key(listed.Account)) { Back = alert == UsageAlert.Back ? BackOf(listed, [limit]) : null }, EventOf(row, listed, limit, kind));
    }

    private static string LeftOf(Limit limit, string label) => Phrase.Of($"{Wording.LimitName(label)} limit, {Wording.Within(limit.Remaining, false)}.");
    private static string StillUsedUp(string label) => Phrase.Of($"The {Inside(label)} limit is still used up.");

    private static LimitEvent EventOf(AccountRow row, AccountRow listed, Limit limit, string kind) =>
        new(kind, row.Account.Provider, listed.RealName) { Limit = limit.Name, Left = limit.Remaining, Resets = limit.Resets };

    private static string SavedCount(SavedResets saved) => Phrase.Count(saved.Count, $"1 saved reset to use in ChatGPT.", $"{Wording.Plain(saved.Count):count} saved resets to use in ChatGPT.");
    private static HeldTime Expiry(SavedResets saved, DateTimeOffset end) => new(saved.Count == 1 ? HeldKind.Expires : HeldKind.FirstExpires, end);
    private string SavedText(SavedResets saved) => SavedCount(saved) + (saved.FirstExpires is { } end ? " " + Expiry(saved, end).Text(now(), now()) : "");

    /// Asked for whenever it is shown, as there can be a time in it.
    private Func<string> commandState = Nothing;
    private static readonly Func<string> Nothing = () => "";
    private Task running = Task.CompletedTask;
    private int commands;
    private bool failed;
    private string? missing;

    public bool RunsCommand { get => Settings.RunsCommand; set { commandState = Nothing; Choose(() => Settings.RunsCommand = value); _ = LookForCommandAsync(); } }
    /// Windows puts quotes around a path that it copies.
    public string CommandProgram
    {
        get => Settings.CommandProgram;
        set
        {
            var program = value.Trim().Trim('"').Trim();
            if (program == Settings.CommandProgram) return;
            commandState = Nothing;
            Choose(() => Settings.CommandProgram = program);
            _ = LookForCommandAsync();
        }
    }
    public string CommandArguments
    {
        get => Settings.CommandArguments;
        set
        {
            var arguments = value.ReplaceLineEndings("\n").Trim('\n');
            if (arguments == Settings.CommandArguments) return;
            commandState = Nothing;
            Choose(() => Settings.CommandArguments = arguments);
        }
    }
    public string CommandState => commandState() is { Length: > 0 } said ? said : !Settings.RunsCommand ? ""
        : LimitCommand.Unusable(Settings.CommandProgram) ?? (missing == Settings.CommandProgram ? LimitCommand.Missing : "");
    /// For Settings, where the program is not seen otherwise.
    public string CommandSummary => !Settings.RunsCommand ? Phrase.Of("Off") : CommandState is { Length: > 0 } state ? $"{Phrase.Of("On.")} {state}" : Phrase.Of("On");
    private void SayCommand(Func<string> text) { commandState = text; Changed(nameof(CommandState)); Changed(nameof(CommandSummary)); }

    /// Not on the window's thread: a program on a network that is away can take many seconds to be missed.
    public async Task LookForCommandAsync()
    {
        var program = Settings.CommandProgram;
        if (!Settings.RunsCommand || LimitCommand.Unusable(program) is not null) return;
        var isThere = await Task.Run(() => LimitCommand.Problem(program) is null);
        if (program != Settings.CommandProgram) return;
        missing = isThere ? null : program;
        // What an earlier run said about it is over.
        if (isThere && commandState() == LimitCommand.Missing) commandState = Nothing;
        Changed(nameof(CommandState));
        Changed(nameof(CommandSummary));
    }

    /// With made-up values, for the person to see that it works.
    public Task TryCommandAsync() =>
        RunCommandAsync(new(LimitEvent.Test, Provider.Claude, "example") { Limit = "5-hour", Left = 9, Resets = now().AddHours(1) });

    /// One after another, so that several events at once don't start a crowd of programs. The next one waits no longer than a minute.
    private Task RunCommandAsync(LimitEvent what) => running = RunAfterAsync(running, what, Settings.CommandProgram, Settings.CommandArguments);

    private async Task RunAfterAsync(Task before, LimitEvent what, string program, string arguments)
    {
        var (mine, isTry) = (++commands, what.Kind == LimitEvent.Test);
        // A failure stays while the other events that came with it work, or nobody would see it. What the person tries is always answered.
        void Result(Func<string> text, bool isFailure = false)
        {
            if (!isTry && isFailure) failed = true;
            if (isTry || isFailure || !failed && mine == commands) SayCommand(text);
        }
        if (isTry && !before.IsCompleted) Result(() => Phrase.Of("Waiting for the program that still runs…"));
        await before;
        try
        {
            Result(() => Phrase.Of("Running…"));
            var time = now();
            var code = await Task.Run(() => backend.RunCommandAsync(program, arguments, what, quitting.Token));
            var isOff = isTry && !Settings.RunsCommand;
            Result(() => code switch
            {
                null => Phrase.Of($"Started at {ClockTime.Text(time)}, and still running after a minute."),
                0 => Phrase.Of($"Ran at {ClockTime.Text(time)}.") + (isOff ? " " + Phrase.Of("It doesn’t run on limit events yet: turn it on above.") : ""),
                var other => Phrase.Of($"Ran at {ClockTime.Text(time)}, and ended with the code {other}, which mostly means a problem."),
            }, code is not (null or 0));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { var problem = Problem.Describe(e, Phrase.Of("The program couldn’t be started.")); Result(() => problem, true); }
    }
}
