using System.Collections.ObjectModel;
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
    public string State => isRunning ? Phrase.Of("Runs now…") : problem.Length > 0 ? problem : its.Next is { } next ? Phrase.Of($"Next: {PlannedText.At(next, now)}") : Phrase.Of("Off");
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
        : all.Where(p => p.Next is not null).MinBy(p => p.Next) is { } first ? Phrase.Of($"Next planned task: {PlannedText.At(first.Next!.Value, now())}") : Phrase.Of("No task is planned");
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
        return await ChangeAsync(l => l.Any(p => p.Id == its.Id) ? [.. l.Select(p => p.Id == its.Id ? next : p)] : [.. l, next]);
    }

    public Task<string?> RemoveAsync(PlannedWork its) { Stop(its); return ChangeAsync(l => [.. l.Where(p => p.Id != its.Id)]); }
    public Task<string?> SwitchAsync(PlannedWork its) => its.IsOn ? PutAsync(its.Id, p => p with { Next = null }) : SaveAsync(its);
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
            var wasStopped = stop.IsCancellationRequested;
            var failed = await PutAsync(its.Id, end);
            if (!wasStopped && all.FirstOrDefault(p => p.Id == its.Id) is { } over)
                Ended?.Invoke(over.Ended == PlannedEnd.Done ? Phrase.Of("A planned task is done") : Phrase.Of("A planned task didn’t work"), $"{new PlannedRow(over, "", false, "", now()).Name}: {PlannedText.Short(over.Said)}", account);
            return failed;
        }
        finally { if (running.Remove(its.Id)) Show(); }
    }
}
