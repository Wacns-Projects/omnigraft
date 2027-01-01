using System.Collections.ObjectModel;
using System.IO;
using OmniGraft.Core;

namespace OmniGraft.App;

/// One planned prompt, as the list shows it.
internal sealed class PlannedRow(PlannedWork its, string account, bool isRunning, string problem, DateTimeOffset now)
{
    public PlannedWork Its => its;
    public bool IsRunning => isRunning;
    public bool IsFree => !isRunning;
    public string Name => its.Name.Length > 0 ? its.Name : PlannedText.Short(its.Prompt);
    public string About => Phrase.Of($"{PlannedText.When(its)}, as {account}");
    public string State => isRunning ? Phrase.Of("Runs now…") : problem.Length > 0 ? problem : its.Next is { } next ? Phrase.Of($"Next: {PlannedText.At(next, now)}") : its.After is { IsOn: true } ? Phrase.Of("Waits for it to happen") : Phrase.Of("Off");
    public string LastText => isRunning || its.Last is not { } last ? "" : its.Ended switch
    {
        PlannedEnd.Done => Phrase.Of($"Done, begun {PlannedText.At(last, now)}"),
        PlannedEnd.Failed => Phrase.Of($"Didn’t work, begun {PlannedText.At(last, now)}"),
        PlannedEnd.Missed => Phrase.Of($"Left out {PlannedText.At(last, now)}, as OmniGraft wasn’t running then"),
        _ => Phrase.Of($"Cut off, begun {PlannedText.At(last, now)}"),
    };
    public string Said => isRunning ? "" : its.Said;
    public string SwitchText => its.IsOn ? Phrase.Of("Turn off") : Phrase.Of("Turn on");
    public string RunText => isRunning ? Phrase.Of("Stop") : Phrase.Of("Run now");
    public string SwitchName => $"{SwitchText}: {Name}";
    public string RunName => $"{RunText}: {Name}";
    public string EditName => Phrase.Of($"Edit {Name}");
    public string RemoveName => Phrase.Of($"Remove {Name}");
}

internal static class PlannedText
{
    public static string Short(string prompt) => prompt.ReplaceLineEndings(" ").Trim() is var one && one.Length > 60 ? one[..60].TrimEnd() + "…" : one;

    public static string When(PlannedWork its)
    {
        if (its.After is { } after)
        {
            var where = HiddenNames.Folder(after.What);
            return after.Event switch
            {
                WorkEvent.SessionDone => where.Length > 0 ? Phrase.Of($"After a session in {where} is finished") : Phrase.Of("After any session is finished"),
                WorkEvent.LimitFull => Phrase.Of("When the limit of this account is full again"),
                _ => Phrase.Of($"After {where} changed"),
            };
        }
        var time = ClockTime.Text(TimeOnly.FromDateTime(its.At));
        return its.Repeats switch
        {
            Repeats.Daily => Phrase.Of($"Every day at {time}"),
            Repeats.Workdays => Phrase.Of($"Monday to Friday at {time}"),
            Repeats.Weekly => Phrase.Of($"Every {its.At.ToString("dddd", Wording.Dates)} at {time}"),
            _ => Phrase.Of($"Once, on {its.At.ToString("d", Wording.Dates)} at {time}"),
        };
    }

    public static string At(DateTimeOffset at, DateTimeOffset now)
    {
        var (local, today) = (at.ToLocalTime(), now.ToLocalTime().Date);
        return local.Date == today ? Phrase.Of($"today at {ClockTime.Text(local)}") : local.Date == today.AddDays(1) ? Phrase.Of($"tomorrow at {ClockTime.Text(local)}")
            : Phrase.Of($"{local.ToString("d", Wording.Dates)} at {ClockTime.Text(local)}");
    }
}

/// <summary>Runs the planned prompts while OmniGraft does, one at a time for each account. Used from the UI thread only.</summary>
internal sealed class PlannedModel(IBackend backend, Func<DateTimeOffset> now, Func<IEnumerable<AccountRow>> rows, CancellationToken quitting) : Observable
{
    private readonly Dictionary<Guid, CancellationTokenSource> running = [];
    private IReadOnlyList<PlannedWork> all = [];
    private string problem = "";
    private bool isLoaded;
    /// One change after another, or an older list could be saved over a newer one and a task would run twice.
    private readonly SemaphoreSlim turn = new(1, 1);

    public ObservableCollection<PlannedRow> Rows { get; } = [];
    public string Problem => problem;
    /// In the window's list of agents.
    public string Line => problem.Length > 0 ? problem : running.Count > 0 ? Phrase.Count(running.Count, $"1 planned task runs now", $"{Numbers.Count(running.Count):count} planned tasks run now")
        : all.Where(p => p.Next is not null).MinBy(p => p.Next) is { } first ? Phrase.Of($"Next planned task: {PlannedText.At(first.Next!.Value, now())}")
        : all.Count(p => p.After is { IsOn: true }) is > 0 and var wait ? Phrase.Count(wait, $"1 task waits for something to happen", $"{Numbers.Count(wait):count} tasks wait for something to happen") : Phrase.Of("No task is planned");
    /// An update waits for one that runs or begins in a few minutes.
    public bool IsAtWork => running.Count > 0 || all.Any(p => p.Next is { } next && next - now() < TimeSpan.FromMinutes(5) && next - now() > -PlannedWork.StillRuns);

    /// When one is over: what it is, what came of it and whose it is.
    public event Action<string, string, Account>? Ended;

    private void Show()
    {
        Rows.Clear();
        foreach (var its in all.OrderBy(p => p.Next is null).ThenBy(p => p.Next).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var row = RowOf(its);
            Rows.Add(new(its, row?.FullName ?? Phrase.Of("a removed account"), running.ContainsKey(its.Id), row is null ? Phrase.Of("Its account is gone. Choose another one under Edit.") : "", now()));
        }
        Changed(nameof(Line));
        Changed(nameof(Problem));
        Changed(nameof(HasRows));
    }
    public bool HasRows => Rows.Count > 0;

    private AccountRow? RowOf(PlannedWork its) => rows().FirstOrDefault(r => MainModel.LinkTo(r) == its.Account);

    public async Task LoadAsync()
    {
        await turn.WaitAsync(CancellationToken.None);
        try { (all, problem) = (await Task.Run(backend.LoadPlanned), ""); }
        catch (Exception e) when (e is not OutOfMemoryException) { (all, problem) = ([], App.Problem.Describe(e, Phrase.Of("The planned tasks couldn’t be read."))); }
        finally { turn.Release(); }
        isLoaded = true;
        Show();
    }

    private async Task<string?> ChangeAsync(Func<IReadOnlyList<PlannedWork>, IReadOnlyList<PlannedWork>> change)
    {
        if (!isLoaded) await LoadAsync();
        await turn.WaitAsync(CancellationToken.None);
        var before = all;
        try
        {
            if (problem.Length > 0) return problem;
            all = change(all);
            var next = all; await Task.Run(() => backend.SavePlanned(next), CancellationToken.None);
            return null;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { all = before; return App.Problem.Describe(e, Phrase.Of("The planned tasks couldn’t be saved.")); }
        finally { turn.Release(); Show(); }
    }

    private Task<string?> PutAsync(Guid id, Func<PlannedWork, PlannedWork> change) => ChangeAsync(l => [.. l.Select(p => p.Id == id ? change(p) : p)]);

    /// A new one or a changed one. It is on from then, if its time is still to come.
    public async Task<string?> SaveAsync(PlannedWork its)
    {
        var next = its.Set(now(), TimeZoneInfo.Local);
        if (!next.IsOn) return Phrase.Of("This time is past already. Choose a later one.");
        // What changed while it was off or had another folder is none of its business.
        Anew(its.Id);
        return await ChangeAsync(l => l.Any(p => p.Id == its.Id) ? [.. l.Select(p => p.Id == its.Id ? next : p)] : [.. l, next]);
    }

    public Task<string?> RemoveAsync(PlannedWork its) { Stop(its); return ChangeAsync(l => [.. l.Where(p => p.Id != its.Id)]); }
    public Task<string?> SwitchAsync(PlannedWork its) => its.IsOn ? PutAsync(its.Id, p => p.Off()) : SaveAsync(its);
    public void Stop(PlannedWork its) { if (running.TryGetValue(its.Id, out var stop)) stop.Cancel(); }

    /// Looked at every few seconds.
    public async Task LookAsync()
    {
        if (!isLoaded) await LoadAsync();
        // Nine o'clock stays nine o'clock in another time zone.
        foreach (var its in all.Where(p => p.Next is { } next && !running.ContainsKey(p.Id) && Here(next) != next.Offset).ToList()) await PutAsync(its.Id, p => p.Next is { } next ? p with { Next = new(next.DateTime, Here(next)) } : p);
        foreach (var its in all.Where(p => p.Next <= now() && !running.ContainsKey(p.Id)).ToList())
        {
            if (now() - its.Next > PlannedWork.StillRuns) { await PutAsync(its.Id, p => p.Missed(now(), TimeZoneInfo.Local)); continue; }
            // It has its turn when the other one of this account is over.
            if (all.Any(p => p.Account == its.Account && running.ContainsKey(p.Id))) continue;
            _ = RunAsync(its);
        }
        await LookForEventsAsync();
    }

    // What was so at the last look. The first one only says how things are, so nothing begins for what was before.
    private readonly Dictionary<string, AgentState> sessions = [];
    private readonly Dictionary<Guid, (DateTime Seen, DateTime Told)> files = [];
    private readonly Dictionary<AccountLink, bool> wasLow = [];
    private bool knowsSessions;
    /// Something happened, and it has to wait for its turn.
    private readonly HashSet<Guid> due = [];
    private void Anew(Guid id) { files.Remove(id); due.Remove(id); }
    /// The ID of each conversation that OmniGraft itself began, so that one task can't set off the next without end.
    public Func<string, bool> IsOurs { get; init; } = _ => false;
    /// Folders in which a task of the board works now.
    public Func<IEnumerable<string>> Busy { get; init; } = () => [];

    private async Task LookForEventsAsync()
    {
        var waits = all.Where(p => p.After is { IsOn: true }).ToList();
        var done = waits.Any(p => p.After!.Event == WorkEvent.SessionDone) ? await FinishedAsync() : Forget();
        due.IntersectWith(waits.Select(p => p.Id));
        var limits = waits.Where(p => p.After!.Event == WorkEvent.LimitFull).Select(p => p.Account).ToHashSet();
        foreach (var gone in wasLow.Keys.Where(a => !limits.Contains(a)).ToList()) wasLow.Remove(gone);
        // Once for each account, as looking at it is what notices it.
        var full = limits.Where(IsFullAgain).ToHashSet();
        foreach (var its in waits)
        {
            var happened = its.After!.Event switch
            {
                WorkEvent.SessionDone => done.Any(a => its.After.What.Length == 0 || Within(a.Folder, its.After.What)),
                WorkEvent.LimitFull => full.Contains(its.Account),
                _ => await HasChangedAsync(its),
            };
            // What happens while it runs is most likely its own work.
            if (running.ContainsKey(its.Id)) { due.Remove(its.Id); continue; }
            if (happened) due.Add(its.Id);
            // Nothing is saved up for another day.
            if (its.After.IsUsedUp(now(), TimeZoneInfo.Local)) { due.Remove(its.Id); continue; }
            if (!due.Contains(its.Id) || all.Any(p => p.Account == its.Account && running.ContainsKey(p.Id)) || !its.After.MayRun(now(), its.Last, TimeZoneInfo.Local)) continue;
            due.Remove(its.Id);
            _ = RunAsync(its);
        }
    }

    private List<Agent> Forget() { sessions.Clear(); knowsSessions = false; return []; }

    private async Task<List<Agent>> FinishedAsync()
    {
        var accounts = rows().Select(r => r.Account).ToList();
        IReadOnlyList<Agent> open;
        try { open = await Task.Run(() => backend.Agents(accounts, quitting), quitting); }
        catch (Exception e) when (e is not OutOfMemoryException) { return []; }
        // A task that runs now has a session too.
        var busy = all.Where(p => running.ContainsKey(p.Id)).Select(p => p.Folder).Concat(Busy()).ToList();
        var done = open.Where(a => knowsSessions && a.State == AgentState.Idle && sessions.TryGetValue(a.Key, out var before) && before is AgentState.Working or AgentState.Waiting
            && !IsOurs(a.Id) && all.All(p => p.Session != a.Id) && !busy.Any(f => Within(a.Folder, f))).ToList();
        sessions.Clear();
        foreach (var its in open) sessions[its.Key] = its.State;
        knowsSessions = true;
        return done;
    }

    internal static bool Within(string folder, string place) => folder.Length > 0 && (Path.TrimEndingDirectorySeparator(folder) + "\\").StartsWith(Path.TrimEndingDirectorySeparator(place) + "\\", StringComparison.OrdinalIgnoreCase);

    /// The limit that comes back first was used and now isn't.
    private bool IsFullAgain(AccountLink whose)
    {
        if (rows().FirstOrDefault(r => MainModel.LinkTo(r) == whose) is not { ReadingIsCurrent: true } row || row.RawLimits.Where(l => !l.Extra).MinBy(l => l.Window ?? TimeSpan.MaxValue) is not { } limit) return false;
        var (isLow, before) = (limit.Remaining < 95, wasLow.GetValueOrDefault(whose));
        wasLow[whose] = isLow;
        return before && !isLow;
    }

    /// Not before it was left alone for a few seconds, as a file is often written in parts. In a folder, what lies straight in it counts.
    private async Task<bool> HasChangedAsync(PlannedWork its)
    {
        var place = its.After!.What;
        var at = await Task.Run(() => LastChange(place), CancellationToken.None);
        if (at is not { } last) return false;
        if (!files.TryGetValue(its.Id, out var known)) { files[its.Id] = (last, last); return false; }
        files[its.Id] = (last, known.Told);
        if (last == known.Told || last != known.Seen) return false;
        files[its.Id] = (last, last);
        return true;
    }

    private static DateTime? LastChange(string place)
    {
        try
        {
            if (!StartFolder.IsOnDrive(place)) return null;
            if (File.Exists(place)) return File.GetLastWriteTimeUtc(place);
            var folder = new DirectoryInfo(place);
            return folder.Exists ? folder.EnumerateFiles().Take(5000).Select(f => f.LastWriteTimeUtc).Append(folder.LastWriteTimeUtc).Max() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    private static TimeSpan Here(DateTimeOffset at) => TimeZoneInfo.Local.GetUtcOffset(at.DateTime);

    public async Task<string?> RunAsync(PlannedWork its)
    {
        if (running.ContainsKey(its.Id)) return null;
        // Two at once could change the same files.
        if (all.Any(p => p.Account == its.Account && running.ContainsKey(p.Id))) return Phrase.Of("Another task of this account runs now. Start this one when it is over.");
        if (RowOf(its)?.Account is not { } account)
        {
            await PutAsync(its.Id, p => p.Begun(now(), TimeZoneInfo.Local).Failed(Phrase.Of("Its account is gone. Choose another one under Edit.")));
            return null;
        }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(quitting);
        running[its.Id] = stop;
        try
        {
            // What can't be saved doesn't run, or it would begin again each time.
            if (await PutAsync(its.Id, p => p.Begun(now(), TimeZoneInfo.Local)) is { } unsaved) return unsaved;
            Func<PlannedWork, PlannedWork> end;
            try { var answer = await Task.Run(() => backend.RunPlannedAsync(account, its, stop.Token)); end = p => p.Done(answer); }
            catch (OperationCanceledException) { end = p => p.Failed(Phrase.Of("It was stopped.")); }
            catch (Exception e) when (e is not OutOfMemoryException) { var why = App.Problem.Describe(e, Phrase.Of("It couldn’t be started.")); end = p => p.Failed(why); }
            running.Remove(its.Id);
            // What it wrote itself must not set it off again.
            Anew(its.Id);
            var wasStopped = stop.IsCancellationRequested;
            var failed = await PutAsync(its.Id, end);
            if (!wasStopped && all.FirstOrDefault(p => p.Id == its.Id) is { } over)
                Ended?.Invoke(over.Ended == PlannedEnd.Done ? Phrase.Of("A planned task is done") : Phrase.Of("A planned task didn’t work"), $"{new PlannedRow(over, "", false, "", now()).Name}: {PlannedText.Short(over.Said)}", account);
            return failed;
        }
        finally { if (running.Remove(its.Id)) Show(); }
    }
}
