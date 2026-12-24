using OmniGraft.Core;

namespace OmniGraft.App;

/// What is told about limits, when, and what else it starts.
internal sealed partial class MainModel
{
    public QuietHours Quiet => field ??= new(Settings, now);
    /// Set by the running app only, so that a picture or a test is never heard. Takes what Tray.Play does.
    public Action<string> PlaySound { get; set; } = _ => { };

    public bool AlertWhenTooFast { get => Settings.AlertWhenTooFast; set => Choose(() => Settings.AlertWhenTooFast = value); }
    public bool AlertWhenMuchLeft { get => Settings.AlertWhenMuchLeft; set => Choose(() => Settings.AlertWhenMuchLeft = value); }
    public bool AlertBeforeExpiry { get => Settings.AlertBeforeExpiry; set => Choose(() => Settings.AlertBeforeExpiry = value); }
    public bool AlertsAtAll => Settings.AlertBelow != 0 || Settings.OwnLevels.Any(l => l.Below != "0");
    public void ChooseLevel(AccountLink? account, bool isLong, string below) => Choose(() => Levels.Choose(Settings, account, isLong, below));

    /// A list without the saved choice hands back null.
    public string? LimitSound { get => Settings.LimitSound; set { if (value is not null) Choose(() => Settings.LimitSound = value); } }
    public IReadOnlyList<Choice<string>> LimitSoundChoices => WindowsSounds.Choices(Settings.LimitSound);
    public bool HasLimitSound => Settings.LimitSound != Settings.Silent;
    public void TryLimitSound() => PlaySound(WindowsSounds.ToTry(Settings.LimitSound));
    public bool MuteSounds { get => Settings.MuteSounds; set => Choose(() => Settings.MuteSounds = value); }
    /// The chosen sound, or none while it should be quiet.
    public string Heard(string sound) => Settings.MuteSounds || Quiet.IsOn ? Settings.Silent : sound;

    public bool QuietAtNight { get => Settings.QuietAtNight; set => Choose(() => Settings.QuietAtNight = value); }
    public int QuietFrom { get => Settings.QuietFrom; set => Choose(() => Settings.QuietFrom = value); }
    public int QuietTo { get => Settings.QuietTo; set => Choose(() => Settings.QuietTo = value); }
    public IReadOnlyList<Choice<int>> QuietTimes { get; } =
        Enumerable.Range(0, 48).Select(i => new Choice<int>(i * 30, new TimeOnly(i / 2, i % 2 * 30).ToString("t"))).ToList();
    public string QuietState => !Settings.QuietAtNight ? "" : Settings.QuietFrom == Settings.QuietTo ? "Choose two different times. Until then, nothing is held back."
        : !Quiet.IsOn ? "" : $"It is quiet now, until {new TimeOnly(Settings.QuietTo / 60, Settings.QuietTo % 60):t}."
            + (Quiet.Count switch { 0 => "", 1 => " 1 notification is held back.", var n => $" {n} notifications are held back." });

    /// Holds a notification back in quiet hours. One that isn't kept is forgotten when OmniGraft quits.
    public bool HoldsBack(string title, string text, bool keep, Place about = Place.Accounts)
    {
        if (!Quiet.Hold(title, text, keep, about: about)) return false;
        if (keep) SaveSettings();
        Changed(nameof(QuietState));
        return true;
    }

    /// The page that has more about the notification that is raised now.
    public Place AlertIsAbout { get; private set; }
    private void Raise(string title, string text, Place about) { AlertIsAbout = about; Alert?.Invoke(title, text); }
    private void Tell(string title, string text, bool keep, Place about = Place.Accounts) { if (!HoldsBack(title, text, keep, about)) Raise(title, text, about); }

    /// Shows what was held once the quiet hours are over, one notification at a time. Called every few seconds.
    public void TellHeld()
    {
        // .NET keeps the time zone it started with, and would hold the quiet hours of the old one after a journey.
        TimeZoneInfo.ClearCachedData();
        Changed(nameof(QuietState));
        if (Quiet.Next() is not var (title, text)) return;
        SaveSettings();
        Changed(nameof(QuietState));
        Raise(title, text, Quiet.NextWasAbout);
    }

    /// The marks, and what is held back, are saved together, so that nothing is told twice or lost after a restart.
    private void TellAbout(AccountRow row, IReadOnlyList<(Limit Limit, string Label, UsageAlert? Alert)> due, bool expires, bool marked)
    {
        var listed = row.ListedAt ?? row;
        var told = new List<(HeldNotice Notice, LimitEvent What)>();
        foreach (var (limit, label, alert) in due)
            if (alert is { } its) told.Add(Worded(row, listed, limit, label, its));
        if (expires && row.SavedResets is { FirstExpires: { } end } saved)
            told.Add((new(now(), $"A saved reset of {Providers.Label(row.Account.Provider)} expires soon", $"{listed.Name}: {SavedCount(saved)}", [Expiry(saved, end)]),
                new(LimitEvent.ResetExpires, row.Account.Provider, listed.Name) { Expires = end }));
        var shown = told.Select(t => t.Notice).Where(n => !Quiet.Hold(n.Title, n.Text, keep: true, n.Times)).ToList();
        if (marked || told.Count > 0) SaveSettings();
        if (told.Count > shown.Count) Changed(nameof(QuietState));
        foreach (var notice in shown) Raise(notice.Title, notice.Worded(notice.At), Place.Accounts);
        if (!Settings.RunsCommand || told.Count == 0) return;
        // Here and not at each program: one that isn't there fails at once, before the next one is in the queue.
        if (running.IsCompleted) failed = false;
        foreach (var (_, what) in told) _ = RunCommandAsync(what);
    }

    private (HeldNotice, LimitEvent) Worded(AccountRow row, AccountRow listed, Limit limit, string label, UsageAlert alert)
    {
        var app = Providers.Label(row.Account.Provider);
        var name = $"{listed.Name}: {Wording.Capital(label)} limit";
        var left = $"{name}, {Wording.Left(limit.Remaining).ToLowerInvariant()}.";
        var at = now();
        List<HeldTime> times = limit.Resets is { } end && alert != UsageAlert.Back ? [new(HeldKind.Resets, end)] : [];
        if (alert == UsageAlert.TooFast) times.Insert(0, new(HeldKind.RunsOut, Forecast.RunsOut(limit, at) ?? at));
        var (title, text, kind) = alert switch
        {
            UsageAlert.Low => ($"{app} usage is low", left, LimitEvent.Low),
            UsageAlert.UsedUp => ($"{app} limit used up", $"{name}.", LimitEvent.UsedUp),
            UsageAlert.TooFast => ($"{app} limit may run out early", left, LimitEvent.TooFast),
            UsageAlert.MuchLeft => ($"Much is left of a {app} limit", left, LimitEvent.MuchLeft),
            _ => ($"{app} limit is back", left + string.Concat(row.Chosen.Where(l => l.Limit.Remaining <= 0).Select(l => $" The {Inside(l.Label)} limit is still used up.")), LimitEvent.Back),
        };
        return (new(at, title, text, times), new(kind, row.Account.Provider, listed.Name) { Limit = limit.Name, Left = limit.Remaining, Resets = limit.Resets });
    }

    private static string SavedCount(SavedResets saved) => $"{(saved.Count == 1 ? "1 saved reset" : $"{saved.Count} saved resets")} to use in ChatGPT.";
    private static HeldTime Expiry(SavedResets saved, DateTimeOffset end) => new(saved.Count == 1 ? HeldKind.Expires : HeldKind.FirstExpires, end);
    private string SavedText(SavedResets saved) => SavedCount(saved) + (saved.FirstExpires is { } end ? " " + Expiry(saved, end).Text(now(), now()) : "");

    private string commandState = "";
    private Task running = Task.CompletedTask;
    private int commands;
    private bool failed;
    private string? missing;

    public bool RunsCommand { get => Settings.RunsCommand; set { commandState = ""; Choose(() => Settings.RunsCommand = value); _ = LookForCommandAsync(); } }
    /// Windows puts quotes around a path that it copies.
    public string CommandProgram
    {
        get => Settings.CommandProgram;
        set
        {
            var program = value.Trim().Trim('"').Trim();
            if (program == Settings.CommandProgram) return;
            commandState = "";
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
            commandState = "";
            Choose(() => Settings.CommandArguments = arguments);
        }
    }
    public string CommandState => commandState.Length > 0 ? commandState : !Settings.RunsCommand ? ""
        : LimitCommand.Unusable(Settings.CommandProgram) ?? (missing == Settings.CommandProgram ? LimitCommand.Missing : "");
    /// For Settings, where the program is not seen otherwise.
    public string CommandSummary => !Settings.RunsCommand ? "Off" : CommandState is { Length: > 0 } state ? $"On. {state}" : "On";
    private void SayCommand(string text) { commandState = text; Changed(nameof(CommandState)); Changed(nameof(CommandSummary)); }

    /// Not on the window's thread: a program on a network that is away can take many seconds to be missed.
    public async Task LookForCommandAsync()
    {
        var program = Settings.CommandProgram;
        if (!Settings.RunsCommand || LimitCommand.Unusable(program) is not null) return;
        var isThere = await Task.Run(() => LimitCommand.Problem(program) is null);
        if (program != Settings.CommandProgram) return;
        missing = isThere ? null : program;
        // What an earlier run said about it is over.
        if (isThere && commandState == LimitCommand.Missing) commandState = "";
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
        void Result(string text, bool isFailure = false)
        {
            if (!isTry && isFailure) failed = true;
            if (isTry || isFailure || !failed && mine == commands) SayCommand(text);
        }
        if (isTry && !before.IsCompleted) Result("Waiting for the program that still runs…");
        await before;
        try
        {
            Result("Running…");
            var time = now();
            var code = await Task.Run(() => backend.RunCommandAsync(program, arguments, what, quitting.Token));
            Result(code switch
            {
                null => $"Started at {time:t}, and still running after a minute.",
                0 => $"Ran at {time:t}." + (isTry && !Settings.RunsCommand ? " It doesn’t run on limit events yet: turn it on above." : ""),
                var other => $"Ran at {time:t}, and ended with the code {other}, which mostly means a problem.",
            }, code is not (null or 0));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { Result(Problem.Describe(e, "The program couldn’t be started."), true); }
    }
}
