using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Notices when an update of an app closes its accounts that are open, opens the extra ones again, and says so under the heading of the app.
/// Used from the UI thread only.</summary>
internal sealed partial class AppUpdates(Provider app, IBackend backend, Func<DateTimeOffset> now, Func<bool> wanted, Func<Account, AccountRow?> rowOf, CancellationToken quitting) : Observable
{
    private static readonly TimeSpan LooksEvery = TimeSpan.FromSeconds(3), OpensWithin = TimeSpan.FromSeconds(30), StaysFor = TimeSpan.FromMinutes(5);

    public Provider App => app;
    private string Label => Providers.Label(app);

    private readonly CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(quitting);
    /// Each is followed once, until it ends.
    private readonly HashSet<AppMain> known = [];
    private readonly List<AppRun> followed = [];
    private readonly HashSet<AppMain> asked = [];
    private readonly List<AppExit> exits = [];
    /// The last start of each account that was seen, by its folder.
    private readonly Dictionary<string, AppRun> starts = [];
    /// Accounts opened after an update, with its version, so that none is opened twice for one.
    private readonly HashSet<(string? Folder, Version Version)> opened = [];
    /// What the last update closed, and which of them stayed closed because of a question, by folder.
    private IReadOnlyList<Account> together = [];
    private readonly HashSet<string?> held = [];
    /// The PC was locked, so nobody would have read it. It is told once it is unlocked.
    private bool tellsLater;
    private IReadOnlyList<AppRun> open = [];
    private IReadOnlyList<int>? processes;
    private bool working, mainByHand;
    private int looks, seen;

    private Version? version;
    private IReadOnlyList<Account> back = [], closed = [];
    private AppRun? stray;
    private string text = "", problem = "";
    private DateTimeOffset said;

    internal Func<TimeSpan, CancellationToken, Task> Wait { get; set; } = Task.Delay;
    /// Asks the person whether an account may open beside another one.
    internal Func<string, bool> Confirms { get; init; } = _ => true;
    /// Ends when nothing is left to do about what has ended so far.
    internal Task Settled { get; private set; } = Task.CompletedTask;

    /// Raised when there is something new to tell.
    public event Action? Told;
    public string Text { get => text; private set => Set(ref text, value); }
    /// Whether it stands over the list, as the group of the app is hidden.
    public bool IsOnTop { get; set { if (field != value) { field = value; Changed(nameof(IsOnTop)); } } }
    public bool CanOpenAgain => closed.Count > 0;
    public bool HasStray => stray is not null;
    public bool IsIdle => !working;
    /// Something is told once the PC is unlocked.
    public bool HasWaiting => tellsLater;
    /// From the question whether to erase until it is over, as an account that opens then would lose its folder while it runs.
    public Func<bool> IsHeldBack { get; init; } = () => false;

    /// When Windows shuts down, which closes Claude too.
    public void Stop() => stop.Cancel();

    /// Before looking which accounts are open. See needs the number.
    public int BeginLook() => ++looks;

    /// Which accounts were found open.
    public void See(IReadOnlyList<OpenAccount> found, int look)
    {
        var runs = found.Where(o => o.Main is not null && o.Account.Provider == app).Select(o => new AppRun(o.Account, o.Main!)).ToList();
        foreach (var run in runs) if ((run.Main.Version ?? run.Main.SetUp) is not null && known.Add(run.Main)) _ = FollowAsync(run);
        foreach (var run in runs)
            if (!starts.TryGetValue(run.Account.DataDir ?? "", out var last) || last.Main.Started < run.Main.Started) starts[run.Account.DataDir ?? ""] = run;
        // Windows can take its time, and by then a later look may have been answered.
        if (look < seen) return;
        (open, seen) = (runs, look);
        if (working) return;
        var came = closed.Where(IsOpen).ToList();
        var isGone = stray is not null && !open.Any(r => r.Main == stray.Main);
        // One that was removed from the list can't be opened again.
        var left = closed.Where(a => !IsOpen(a) && rowOf(a) is not null).ToList();
        if (left.Count < closed.Count || isGone) Show(version!, [.. back, .. came], left, isGone ? null : stray);
    }

    private bool IsHeld(Account account) => held.Contains(account.DataDir);
    private bool IsOpen(Account account) => open.Any(r => AppUpdate.IsSame(r.Account, account));

    private async Task FollowAsync(AppRun run)
    {
        followed.Add(run);
        try
        {
            if (await backend.EndOf(run.Main, stop.Token) is not { } at || stop.IsCancellationRequested) return;
            var exit = new AppExit(run.Account, run.Main.Version, at, asked.Remove(run.Main));
            if (run.Main.SetUp is null) exits.Add(exit);
            // The main one comes back by itself.
            else if (!exit.Asked && !run.Account.IsDefault) setUps.Add(new(exit, run.Main, [.. open.Select(r => r.Account)]));
            else return;
            if (Settled.IsCompleted) Settled = SettleAsync();
        }
        catch (OperationCanceledException) { }
        finally { followed.Remove(run); }
    }

    /// OmniGraft is about to close it, which must never bring it back.
    public void Closes(Account account) => asked.UnionWith(followed.Where(r => AppUpdate.IsSame(r.Account, account)).Select(r => r.Main));
    public void StaysOpen(Account account) => asked.ExceptWith(followed.Where(r => AppUpdate.IsSame(r.Account, account)).Select(r => r.Main));
    /// A main one that the person opens here isn't one that opened by itself.
    public void OpensByHand(Account account) => mainByHand |= account.IsDefault && account.Provider == app;

    private async Task SettleAsync()
    {
        try { while (exits.Count + setUps.Count > 0) await (exits.Count > 0 ? SettleOneAsync() : SettleSetUpAsync()); }
        catch (OperationCanceledException) { }
        // Nobody asked for this, and what it couldn't find out is no reason to open anything.
        catch (Exception) { exits.Clear(); setUps.Clear(); }
    }

    private async Task SettleOneAsync()
    {
        IReadOnlyList<AppExit> ended = [];
        IReadOnlyList<DateTimeOffset>? installs = [];
        (Version? Installed, DateTimeOffset Since) here = (null, now());
        (mainByHand, processes) = (false, null);
        var (told, toldOfStray) = (false, false);
        while (wanted())
        {
            ended = exits.ToList();
            // Until the last one has had its time.
            if (AppUpdate.IsLogged(app) && (installs is { Count: 0 } || now() - ended.Max(e => e.At) <= AppUpdate.LooksInLogFor))
            {
                var since = ended.Min(e => e.At) - AppUpdate.LogBefore;
                installs = await Task.Run(() => backend.Installs(app, since), stop.Token);
            }
            if (installs is { Count: > 0 } || !AppUpdate.IsLogged(app))
            {
                var installed = await Task.Run(() => backend.InstalledVersion(app), stop.Token);
                if (installed != here.Installed) here = (installed, now());
                // Without knowing what is open, nothing may be opened.
                if (!await LookAsync())
                {
                    if (now() - ended.Max(e => e.At) > AppUpdate.InstallsWithin + AppUpdate.OthersOpenWithin) break;
                    await Wait(LooksEvery, stop.Token);
                    continue;
                }
            }
            // The person has chosen a button, which comes first.
            if (working) { await Wait(LooksEvery, stop.Token); continue; }
            var tried = ended.Select(e => e.Account).Where(a => here.Installed is { } its && opened.Contains((a.DataDir, its))).ToList();
            var step = AppUpdate.Next(new(ended, installs, here.Installed, here.Since, open, tried, now()) { Seen = [.. starts.Values], MainByHand = mainByHand });
            if (step.Move == UpdateMove.Nothing) break;
            if (step.Move == UpdateMove.Open)
            {
                foreach (var account in step.Open) opened.Add((account.DataDir, here.Installed!));
                together = step.Together;
                await OpenAsync(step.Open, byHand: false);
                continue;
            }
            if (step.IsSettled)
            {
                var its = mainByHand ? null : step.Stray;
                var newStray = its is not null && !toldOfStray;
                if (!told || newStray)
                {
                    IReadOnlyList<Account> came = told ? back.Where(IsOpen).ToList() : step.Closed.Where(IsOpen).ToList();
                    problem = "";
                    // Not those that were removed from the list meanwhile.
                    // An update before it can have left others closed, which are tried again once the PC is unlocked.
                    Show(here.Installed!, came, told ? closed : (tellsLater ? closed : []).Concat(step.Closed).DistinctBy(a => a.DataDir).Where(a => !IsOpen(a) && rowOf(a) is not null).ToList(), its);
                    (told, toldOfStray) = (true, its is not null);
                    await TellAsync();
                }
            }
            if (step.Move == UpdateMove.Done) break;
            await Wait(LooksEvery, stop.Token);
        }
        exits.RemoveRange(0, wanted() ? ended.Count : exits.Count);
    }

    /// Looks which accounts are open, if one began or ended since the last look. False when that can't be told.
    private async Task<bool> LookAsync(bool again = false)
    {
        try
        {
            var there = await Task.Run(() => backend.AppProcesses(app), stop.Token);
            if (!again && processes is not null && there.SequenceEqual(processes)) return true;
            var (accounts, look) = (Accounts(), BeginLook());
            See(await Task.Run(() => backend.OpenAccounts(accounts), stop.Token), look);
            processes = there;
            return true;
        }
        catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException)) { processes = null; return false; }
    }

    private List<Account> Accounts() => [Account.Default(app), .. followed.Where(r => !r.Account.IsDefault).Select(r => r.Account)
        .Concat(exits.Where(e => !e.Account.IsDefault).Select(e => e.Account)).Concat(setUps.Select(s => s.Exit.Account)).Concat(closed).DistinctBy(a => a.DataDir).Select(a => rowOf(a)?.Account ?? a)];

    /// Opens them, and waits until they are there. Those that were just open together may be so again. Beside any other one there can be a question,
    /// which is asked only when the person is here, by hand. Otherwise the account stays closed.
    private async Task OpenAsync(IReadOnlyList<Account> accounts, bool byHand)
    {
        var begun = false;
        foreach (var account in accounts)
        {
            held.Remove(account.DataDir);
            while (IsHeldBack()) await Wait(TimeSpan.FromSeconds(1), stop.Token);
            // The app itself or another tool may have been quicker.
            if (!await LookAsync(again: true) || IsOpen(account)) continue;
            stop.Token.ThrowIfCancellationRequested();
            if (!byHand && !wanted()) return;
            // It can have been removed meanwhile.
            if (rowOf(account) is not { } row) continue;
            // The person is opening it.
            if (row.Busy) { begun = true; continue; }
            row.Busy = true;
            try
            {
                if (await Task.Run(() => backend.OpenQuestion(row.Account, together), stop.Token) is { } question && !(byHand && Confirms(question)))
                {
                    held.Add(account.DataDir);
                    continue;
                }
                while (IsHeldBack()) await Wait(TimeSpan.FromSeconds(1), stop.Token);
                // Erasing can have taken it meanwhile.
                if (rowOf(account) is not { } still) continue;
                await Task.Run(() => backend.Open(still.Account), stop.Token);
                begun = true;
            }
            catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException)) { problem = Problem.Describe(e, Phrase.Of($"{row.FullName} couldn’t be opened.")); }
            finally { row.Busy = false; }
        }
        for (var until = now() + OpensWithin; begun && !(await LookAsync() && accounts.All(a => IsOpen(a) || IsHeld(a))) && now() < until;) await Wait(TimeSpan.FromSeconds(1), stop.Token);
    }

    public async Task OpenAgainAsync()
    {
        if (!working && closed.Count > 0) await OpenClosedAsync(closed, byHand: true);
    }

    private async Task TellAsync()
    {
        if (Text.Length == 0) return;
        tellsLater = await Task.Run(() => backend.IsLocked, stop.Token);
        if (!tellsLater) Told?.Invoke();
    }

    /// Tells what an update did while the PC was locked, once it is unlocked. What didn't open meanwhile is tried once more. Called every few seconds.
    public async Task TellLaterAsync()
    {
        bool IsBusy() => !tellsLater || working || IsHeldBack() || !Settled.IsCompleted || stop.IsCancellationRequested;
        if (IsBusy() || await Task.Run(() => backend.IsLocked) || IsBusy()) return;
        tellsLater = false;
        var its = closed.Where(a => !IsHeld(a)).ToList();
        if (its.Count > 0 && wanted()) await OpenClosedAsync(its, byHand: false);
        if (Text.Length > 0 && !stop.IsCancellationRequested) Told?.Invoke();
    }

    private async Task OpenClosedAsync(IReadOnlyList<Account> accounts, bool byHand)
    {
        Work(Phrase.Of($"Opening {Named(accounts)}…"));
        problem = "";
        try { await OpenAsync(accounts, byHand); }
        catch (OperationCanceledException) { }
        finally { working = false; }
        var came = closed.Where(IsOpen).ToList();
        if (accounts.Any(a => !IsOpen(a) && !IsHeld(a)) && problem.Length == 0) problem = DidntOpen;
        Show(version!, [.. back, .. came], closed.Except(came).ToList(), stray);
    }

    public async Task CloseStrayAsync()
    {
        if (working || stray is not { } its) return;
        Work(Phrase.Of($"Closing your main {Label}…"));
        Closes(its.Account);
        var ended = false;
        try { ended = await Task.Run(() => backend.AskToEnd(its.Main)); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        finally { working = false; }
        if (!ended) StaysOpen(its.Account);
        problem = ended ? "" : Phrase.Of("It is still open. Check its window.");
        Show(version!, back, closed, ended ? null : its);
    }

    public void KeepStray()
    {
        if (working) return;
        problem = "";
        Show(version!, back, closed, null);
    }

    private void Work(string what)
    {
        (working, Text) = (true, what);
        Changed(nameof(IsIdle));
    }

    internal void Show(Version version, IReadOnlyList<Account> back, IReadOnlyList<Account> closed, AppRun? stray)
    {
        if (closed.Count == 0 && stray is null) problem = "";
        (this.version, this.back, this.closed, this.stray, said) = (version, back, closed, stray, now());
        Text = Say();
        words = Again();
        Changed(nameof(CanOpenAgain));
        Changed(nameof(HasStray));
        Changed(nameof(IsIdle));
    }

    /// Writes what was told last, for a notification that is read later, when more can have happened.
    public Func<string> Words => words;
    private Func<string> words = () => "";
    private Func<string> Again()
    {
        var (version, back, closed, stray, problem, kept) = (this.version, this.back, this.closed, this.stray, this.problem, this.closed.Where(IsHeld).ToList());
        return () => Say(version, back, closed, stray, HiddenNames.Said(problem, DidntOpen), kept);
    }

    private string Say() => Again()();
    private string Say(Version? version, IReadOnlyList<Account> back, IReadOnlyList<Account> closed, AppRun? stray, string problem, IReadOnlyList<Account> kept)
    {
        if (back.Count == 0 && closed.Count == 0 && stray is null) return "";
        // Claude does so by itself. For the others, somebody clicked in one of the accounts.
        var byItself = app == Provider.Claude;
        var said = back.Count == 0 && closed.Count > 0 ? byItself ? Phrase.Of($"Claude updated itself and closed {Named(closed)}.") : Phrase.Of($"{Label} was updated, which closed {Named(closed)}.")
            : (byItself ? Phrase.Of($"Claude updated itself to {ClaudeVersions.Short(version!)}.") : Phrase.Of($"{Label} was updated to {ClaudeVersions.Short(version!)}."))
                + (back.Count == 0 ? "" : " " + Phrase.Count(back.Count, $"{Named(back)} is open again.", $"{Named(back)} are open again."))
                + (closed.Count == 0 ? "" : " " + Phrase.Count(closed.Count, $"{Named(closed)} is still closed.", $"{Named(closed)} are still closed."));
        return said + (stray is null ? "" : " " + Phrase.Of($"Your main {Label} opened too."))
            + (kept.Count == 0 ? "" : " " + Phrase.Count(kept.Count, $"{Named(kept)} wasn’t opened, because another {Label} with some of the same conversations was open.",
                $"{Named(kept)} weren’t opened, because another {Label} with some of the same conversations was open."))
            + (problem.Length == 0 ? "" : " " + problem);
    }

    /// The names were hidden, or can be seen again.
    public void NamesChanged()
    {
        if (text.Length == 0) return;
        problem = HiddenNames.Said(problem, DidntOpen);
        Text = working ? Phrase.Of("One moment…") : version is null ? HiddenNames.Said(text, "") : Say();
    }

    private string DidntOpen => Phrase.Of($"It didn’t open. Try again, or open {Label} yourself.");
    public string OpenAgainSpoken => Phrase.Of($"Open again the accounts that the update of {Label} closed");
    public string CloseSpoken => Phrase.Of($"Close the main {Label}");
    public string KeepSpoken => Phrase.Of($"Keep the main {Label} open");
    private string Named(IReadOnlyList<Account> accounts) => MainModel.Listed(accounts.Select(a => HiddenNames.Name(rowOf(a)?.Account ?? a)).ToList());

    /// One with a button stays until it is answered.
    public void ForgetOldAnswer()
    {
        if (text.Length > 0 && !working && !CanOpenAgain && !HasStray && now() - said >= StaysFor) Text = "";
    }
}
