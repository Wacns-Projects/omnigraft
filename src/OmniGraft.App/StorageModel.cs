using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A bar of the storage page: an account with what it holds, or a kind of data with what that is.</summary>
internal sealed record SpaceLine(string Name, long Bytes, double Share, string Text, Provider? Provider = null)
{
    public bool HasApp => Provider is not null;
    public string Size => StorageModel.Size(Bytes);
    /// Under the mouse, and for a screen reader.
    public string Spoken => $"{Name}: {Size}. {Text}".TrimEnd();
}

/// <summary>A folder that a removed account left.</summary>
internal sealed class LeftLine(LeftSpace left) : Observable
{
    private Func<string> answer = () => "";
    private string waits = "";
    public LeftSpace Left => left;
    // The folder's name can be that of another account by now, as an account keeps its folder when it is renamed.
    private string FullName => HiddenNames.RemovedFolder(left);
    /// The label it stands in takes a single _ for a key.
    public string Name => Wording.Capital(FullName).Replace("_", "__");
    /// For the search of the settings.
    public override string ToString() => Name;
    public string Text => string.Join(" ", new[]
    {
        StorageModel.Parts(left.Use) is { Length: > 0 } parts ? parts + "." : left.Use.IsEmpty ? "It is empty." : left.Use.Files > 0 ? "Its files have nothing in them." : "",
        left.Use.LastUsed is { } last ? $"Last changed {Wording.Day(last, DateTimeOffset.Now)}." : "",
        left.HasSignIn ? "A sign-in is still in it." : "",
        left.Use.Links > 0 ? "It has links to other places. What is there, such as a sign-in, isn’t looked at and stays." : "",
        left.Use.Unread > 0 ? "Windows didn’t let OmniGraft look into all of it." : "",
        left.IsTooLong ? "Some paths in it are too long for the Recycle Bin, so it can’t be deleted here. Open the folder to delete it yourself." : "",
    }.Where(t => t.Length > 0));
    public string OpenSpoken => $"Open the {FullName}";
    public string DeleteSpoken => $"Delete the {FullName}";
    /// With the real name, so that nobody deletes another one than they mean. Whoever asks it asks first while names are hidden.
    public string Question => $"Put the folder “{left.Name}” of a removed {Providers.Label(left.App)} account into the Recycle Bin?\n\n{Text}\n\nThe space is free after you empty the Recycle Bin.";
    /// Written anew when names are hidden or shown.
    public string Answer => answer();
    public void Say(Func<string> its) { answer = its; Changed(nameof(Answer)); }
    public void NamesChanged() => Changed("");
    /// Why it can't be deleted now, for a screen reader. The card says the same.
    public string Waits { get => waits; set { Set(ref waits, value); Changed(nameof(IsFree)); } }
    public bool IsFree => waits.Length == 0 && !left.IsTooLong;
}

/// <summary>An account in the question before its caches are deleted.</summary>
internal sealed class CacheLine(AccountSpace space, bool isOpen) : Observable
{
    private bool chosen = !isOpen;
    public AccountSpace Space => space;
    public string Name => StorageModel.NameOf(space.Account);
    public string Size => StorageModel.Size(space.CanFree);
    public bool IsClosed => !isOpen;
    public bool Chosen { get => chosen; set => Set(ref chosen, value); }
    public string Text => isOpen ? "Open now. Quit it first, then its caches can be deleted."
        : string.Join(" · ", space.Use.Caches.Where(c => c.Value > 0).OrderByDescending(c => c.Value).Select(c => StorageModel.Whole($"{Words(c.Key)} {StorageModel.Size(c.Value)}")));
    public string Spoken => $"{Name}, {Size}. {Text}";
    private static string Words(CacheKind kind) => kind switch { CacheKind.Pages => "Web pages", CacheKind.Scripts => "Scripts", _ => "Graphics" };
}

/// <summary>What takes the space, and what of it can go. Nothing is measured before the person looks.</summary>
internal sealed class StorageModel(IBackend backend, Func<IReadOnlyList<Account>> accounts, Func<DateTimeOffset> now, CancellationToken quit) : Observable
{
    /// One at a time, from the press of a button to the end of what it does. The question in between belongs to it.
    private enum Work { None, Measuring, Choosing, Cleaning, Recycling }
    private Work work;
    private SpaceReport? report;
    private DateTimeOffset measuredAt;
    /// Of the last figures.
    private HashSet<object> measuredOf = [];
    private CancellationTokenSource? stop;
    private bool isHere, wasLeft, stoppedByPerson;
    /// Whether the last measuring brought no new figures.
    private bool showsOld;
    private int shownAccounts;
    /// Written when they are read, as names can be hidden or shown meanwhile.
    private Func<string> said = Nothing, cleanState = Nothing;
    private static readonly Func<string> Nothing = () => "";
    /// What a program or Windows says, or ours alone when a name may be left in it.
    private static string Told(Exception e, string ours) => HiddenNames.Said(Problem.Describe(e, ours), ours);

    /// Told of the folders before they are shown, as nothing else knows their names.
    public Action<IReadOnlyList<LeftSpace>>? Found { get; init; }

    public void NamesChanged()
    {
        if (report is not null) ShowBars(report);
        foreach (var line in Left) line.NamesChanged();
        Changed("");
    }

    /// Raised when the measuring is over, with what there is to say.
    public event Action<string>? Ended;

    public bool IsMeasuring => work == Work.Measuring;
    public bool CanMeasure => work is Work.None or Work.Measuring;
    public bool HasReport => report is not null;
    /// Not kept as a text, as the time gets a day with it once it is no longer today.
    public string Status => Joined(said() is { Length: > 0 } || showsOld ? Joined(said(), showsOld ? Before() : "") : report is { IsWhole: true } ? Measured(report) : "", IsMeasuring ? "" : Waits);
    public string CleanNote => Joined("The apps make them again. Sign-ins, conversations and settings stay.", work is Work.Choosing or Work.Cleaning ? "" : Waits);
    public string LeftNote => Joined("These accounts were removed and their files kept. A deleted folder goes into the Recycle Bin.", Waits.Length > 0 ? "Delete… " + char.ToLowerInvariant(Waits[0]) + Waits[1..] : "");
    /// Why the buttons are off.
    private string Waits => work switch
    {
        Work.Measuring => "Waits until the space is measured.", Work.Choosing => "Waits until the caches are chosen.", Work.Cleaning => "Waits until the caches are deleted.",
        Work.Recycling => "Waits until the folder is in the Recycle Bin.", _ => "",
    };
    public string MeasureButton => IsMeasuring ? "Stop" : "Measure again";
    public string MeasureSpoken => IsMeasuring ? "Stop measuring" : "Measure the space again";
    public string TotalName => report is { IsWhole: false } ? "Used by what was measured" : "Used in all";
    public string Total => report is null ? IsMeasuring ? "…" : "–" : Size(report.Total);
    public string CanFree => report is null ? IsMeasuring ? "…" : "–" : Size(report.CanFree);
    public bool CanClean => work == Work.None && report?.CanFree > 0;
    /// What came of the last deleting, beside its button.
    public string CleanState => cleanState();
    private void SayClean(Func<string> its) { cleanState = its; Changed(nameof(CleanState)); }
    public string LeftProblem => report?.LeftProblem is { } problem ? $"Folders of removed accounts can’t be told apart now. {HiddenNames.Said(problem, "")}".TrimEnd() : "";
    public IReadOnlyList<SpaceLine> ByAccount { get; private set; } = [];
    public IReadOnlyList<SpaceLine> ByKind { get; private set; } = [];
    public IReadOnlyList<LeftLine> Left { get; private set; } = [];
    public bool HasLeft => Left.Count > 0;

    /// When the person comes to the page. What they stopped stays stopped, unless there are other accounts now.
    public Task ComeAsync()
    {
        isHere = true;
        if (work != Work.None) return Task.CompletedTask;
        ShowState();
        if (!wasLeft && !IsOld && (stoppedByPerson || report is { IsWhole: true })) return Task.CompletedTask;
        SayClean(Nothing);
        return MeasureAsync();
    }

    public void Leave()
    {
        isHere = false;
        if (!IsMeasuring || stoppedByPerson) return;
        wasLeft = true;
        stop!.Cancel();
    }

    public Task MeasureOrStopAsync()
    {
        if (work == Work.None) { SayClean(Nothing); return MeasureAsync(); }
        if (!IsMeasuring) return Task.CompletedTask;
        (stoppedByPerson, wasLeft) = (true, false);
        stop!.Cancel();
        return Task.CompletedTask;
    }

    /// The time goes on while the page is open.
    public void Look() => Changed(nameof(Status));

    private static HashSet<object> Marks(IEnumerable<Account> all) => [.. all.Select(a => (object)(a.Provider, a.Name, a.DataDir, a.HomeDir, a.LimitsOnly, a.Created))];
    /// Accounts were added, removed or changed since.
    private bool IsOld => report is not null && !measuredOf.SetEquals(Marks(accounts()));

    private async Task MeasureAsync()
    {
        // The person can come back before the measuring they left has ended.
        do await MeasureOnceAsync(); while (wasLeft && isHere && !quit.IsCancellationRequested);
        Begin(Work.None);
        if (!wasLeft) Ended?.Invoke(Status);
    }

    private async Task MeasureOnceAsync()
    {
        using var its = stop = CancellationTokenSource.CreateLinkedTokenSource(quit);
        stoppedByPerson = wasLeft = showsOld = false;
        // Whole figures stay until there are new ones.
        var before = report is { IsWhole: true } ? report : null;
        said = () => "Measuring…";
        Begin(Work.Measuring);
        var progress = new Progress<SpaceReport>(r =>
        {
            if (stop != its || its.IsCancellationRequested) return;
            said = () => $"Measuring {(r.At is { } at ? NameOf(at) : r.Now)}. {r.Files:N0} files in {Seconds(r.Took)}.";
            Look();
            if (before is null && (report is null || r.Accounts.Count > shownAccounts)) Show(r);
        });
        var all = accounts();
        try
        {
            var measured = await Task.Run(() => backend.MeasureSpace(all, progress, its.Token));
            if (measured.IsWhole) (measuredAt, wasLeft) = (now(), false);
            if (measured.IsWhole || before is null) { measuredOf = Marks(all); Show(measured); }
            said = measured.IsWhole || !stoppedByPerson ? Nothing : before is null ? () => $"Stopped after {Seconds(measured.Took)}. Only what is listed here was measured." : () => "Stopped.";
            showsOld = !measured.IsWhole && stoppedByPerson && before is not null;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { (said, showsOld) = (() => Told(e, "The space couldn’t be measured."), before is not null); }
        finally { stop = null; }
    }

    /// What to say beside figures that aren't new.
    private string Before() => $"These are the figures from {Wording.At(measuredAt, now())}{(IsOld ? ", and the accounts have changed since" : "")}.";

    private string Measured(SpaceReport whole)
    {
        var (at, unread) = (Wording.At(measuredAt, now()), whole.Accounts.Sum(a => a.Use.Unread) + whole.Own.Unread + whole.Left.Sum(l => l.Use.Unread));
        return $"Measured {(at == Wording.At(measuredAt, measuredAt) ? "at " : "")}{at}, in {Seconds(whole.Took)}.{(unread == 0 ? "" : unread == 1 ? " Windows didn’t let OmniGraft look into 1 folder." : $" Windows didn’t let OmniGraft look into {unread:N0} folders.")}";
    }

    private static string Joined(params string[] texts) => string.Join(" ", texts.Where(t => t.Length > 0));

    private void Begin(Work next)
    {
        work = next;
        ShowState();
    }

    private void ShowState()
    {
        foreach (var line in Left) line.Waits = Waits;
        foreach (var name in new[] { nameof(IsMeasuring), nameof(CanMeasure), nameof(MeasureButton), nameof(MeasureSpoken), nameof(Status), nameof(CanClean), nameof(CleanNote), nameof(LeftNote), nameof(Total), nameof(CanFree) }) Changed(name);
    }

    /// After deleting, which the page may have been left and come back to meanwhile.
    private void End()
    {
        Begin(Work.None);
        if (isHere && IsOld) _ = MeasureAsync();
    }

    private void Show(SpaceReport shown)
    {
        (report, shownAccounts) = (shown, shown.Accounts.Count);
        Found?.Invoke(shown.Left);
        ShowBars(shown);
        Left = shown.Left.OrderByDescending(l => l.Use.Total).Select(l => Left.FirstOrDefault(old => old.Left == l) ?? new LeftLine(l) { Waits = Waits }).ToList();
        Changed("");
    }

    private void ShowBars(SpaceReport shown)
    {
        var lines = shown.Accounts.Where(a => a.Use.Total > 0 || a.Notes.Count > 0)
            .Select(a => (Name: NameOf(a.Account), a.Use, Notes: string.Join(" ", a.Notes.Select(n => HiddenNames.Said(n, "A part of it wasn’t measured."))), App: (Provider?)a.Account.Provider)).ToList();
        if (shown.Left.Count > 0) lines.Add(("Removed accounts", Sum(shown.Left.Select(l => l.Use)), "Listed at the end of this page", null));
        if (shown.Own.Total > 0) lines.Add(("OmniGraft itself", shown.Own, "", null));
        var most = Math.Max(1, lines.Select(l => l.Use.Total).DefaultIfEmpty().Max());
        ByAccount = lines.OrderByDescending(l => l.Use.Total).Select(l => new SpaceLine(l.Name, l.Use.Total, 100.0 * l.Use.Total / most, string.Join(". ", new[] { Parts(l.Use), l.Notes }.Where(t => t.Length > 0)), l.App)).ToList();
        var kinds = Sum(lines.Select(l => l.Use)).Kinds.Where(k => k.Value > 0).OrderByDescending(k => k.Value).ToList();
        ByKind = kinds.Select(k => new SpaceLine(NameOf(k.Key), k.Value, 100.0 * k.Value / kinds[0].Value, About(k.Key))).ToList();
    }

    private static SpaceUse Sum(IEnumerable<SpaceUse> all) =>
        SpaceUse.None with { Kinds = all.SelectMany(u => u.Kinds).GroupBy(k => k.Key).ToDictionary(g => g.Key, g => g.Sum(k => k.Value)) };

    /// Asks which caches to delete, and deletes them. What came of it is beside the button.
    public async Task CleanAsync(Func<IReadOnlyList<CacheLine>, bool> ask)
    {
        if (!CanClean) return;
        if (IsOld)
        {
            await MeasureAsync();
            SayClean(IsOld ? () => "The accounts have changed. Measure again, then you can choose." : () => "The accounts have changed, so the space was measured again. Now you can choose.");
            return;
        }
        SayClean(Nothing);
        Begin(Work.Choosing);
        try
        {
            if (await CachesAsync() is not { } lines || !ask(lines)) return;
            SayClean(() => "Deleting caches…");
            Begin(Work.Cleaning);
            await DeleteAsync(lines.Where(l => l.Chosen).Select(l => l.Space).ToList());
        }
        finally { End(); }
    }

    /// The accounts with caches, or null when it can't be told which are open.
    private async Task<IReadOnlyList<CacheLine>?> CachesAsync()
    {
        var its = report!.Accounts.Where(a => a.CanFree > 0).OrderByDescending(a => a.CanFree).ToList();
        try
        {
            var open = (await Task.Run(() => backend.OpenAccounts(its.Select(a => a.Account).ToList()))).Select(o => (o.Account.Provider, o.Account.Name)).ToHashSet();
            return its.Select(a => new CacheLine(a, open.Contains((a.Account.Provider, a.Account.Name)))).ToList();
        }
        catch (Exception e) when (e is not OutOfMemoryException) { SayClean(() => Told(e, "It can’t be told which accounts are open, so nothing was deleted.")); return null; }
    }

    private async Task DeleteAsync(IReadOnlyList<AccountSpace> chosen)
    {
        var (freed, stayed, open, problems) = (0L, false, new List<Func<string>>(), new List<Func<string>>());
        foreach (var space in chosen)
            try
            {
                var result = await Task.Run(() => backend.DeleteCaches(space.Account));
                freed += result.Freed;
                stayed |= result.Stayed > 0;
                open.AddRange(result.Open.Select<string, Func<string>>(o => () => o == Providers.Label(space.Account.Provider) ? NameOf(space.Account) : $"the own browser of {NameOf(space.Account)}"));
                if (result.Problem is { } problem) problems.Add(() => $"{NameOf(space.Account)}: {HiddenNames.Said(problem, "Not all of it could be deleted.")}");
                var kinds = new Dictionary<SpaceKind, long>(space.Use.Kinds) { [SpaceKind.Caches] = result.Caches.Values.Sum() };
                Show(report! with { Accounts = report.Accounts.Select(a => a == space ? a with { Use = a.Use with { Kinds = kinds, Caches = result.Caches } } : a).ToList() });
            }
            catch (Exception e) when (e is not OutOfMemoryException) { problems.Add(() => $"{NameOf(space.Account)}: {Told(e, "The caches couldn’t be deleted.")}"); }
        SayClean(() => Joined([freed > 0 ? $"{Size(freed)} deleted." : "Nothing was deleted.", stayed ? "What a program is using stayed." : "", open.Count > 0 ? $"Still open, so left as it was: {string.Join(", ", open.Select(o => o()))}." : "", .. problems.Select(p => p())]));
    }

    public void ShowFolder(LeftLine line)
    {
        line.Say(Nothing);
        try { backend.ShowLeftFolder(line.Left.Folder); }
        catch (Exception e) when (e is not OutOfMemoryException) { line.Say(() => Told(e, "The folder couldn’t be opened.")); }
    }

    /// Whether it is gone now. If not, the line says why, unless the answer was no.
    public async Task<bool> RecycleAsync(LeftLine line, Func<string, bool> confirm)
    {
        if (work != Work.None || !line.IsFree) return false;
        line.Say(Nothing);
        Begin(Work.Recycling);
        try
        {
            if (!confirm(line.Question)) return false;
            line.Say(() => "Putting it into the Recycle Bin…");
            await Task.Run(() => backend.RecycleLeft(line.Left.Folder));
            Show(report! with { Left = report.Left.Where(l => l.Folder != line.Left.Folder).ToList() });
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { line.Say(() => Told(e, "The folder couldn’t be deleted.")); return false; }
        finally { End(); }
    }

    internal static string NameOf(Account account) => account.IsDefault ? Providers.Label(account.Provider) : HiddenNames.Hides ? HiddenNames.Name(account) : $"{Providers.Label(account.Provider)} ({account.Name})";

    private static string Seconds(TimeSpan took) => took.TotalSeconds < 1.5 ? "1 second" : took.TotalSeconds < 90 ? $"{took.TotalSeconds:0} seconds" : $"{took.TotalMinutes:0} minutes";

    /// The largest first.
    internal static string Parts(SpaceUse use) => string.Join(" · ", use.Kinds.Where(k => k.Value > 0).OrderByDescending(k => k.Value).Select(k => Whole($"{NameOf(k.Key)} {Size(k.Value)}")));
    /// On one line, so that no number stands apart from its unit.
    internal static string Whole(string text) => text.Replace(' ', '\u00A0');

    private static string NameOf(SpaceKind kind) => kind switch
    {
        SpaceKind.Conversations => "Conversations", SpaceKind.Caches => "Caches", SpaceKind.AppFiles => "App files", SpaceKind.Extensions => "Plugins and extensions",
        SpaceKind.Browser => "Own browsers", SpaceKind.Copies => "OmniGraft’s files", _ => "Other",
    };

    private static string About(SpaceKind kind) => kind switch
    {
        SpaceKind.Conversations => "Chats and sessions, with the files that belong to them",
        SpaceKind.Caches => "Parts of web pages, scripts and graphics that the apps make again by themselves",
        SpaceKind.AppFiles => "Programs, virtual machines and logs that the apps put there",
        SpaceKind.Extensions => "What was added to the apps",
        SpaceKind.Browser => "Sign-ins and history of the browsers that belong to one account",
        SpaceKind.Copies => "Kept, exported and deleted conversations, the counted tokens and settings",
        _ => "Settings, sign-ins and everything that OmniGraft doesn’t know. It is never deleted here",
    };

    /// As the Explorer counts, so that both say the same.
    internal static string Size(long bytes)
    {
        if (bytes < 1024) return bytes == 0 ? "0 KB" : "1 KB";
        var (value, unit) = (bytes / 1024.0, 0);
        while (value >= 999.5 && unit < 3) (value, unit) = (value / 1024, unit + 1);
        return $"{value.ToString(value < 9.95 && unit > 0 ? "0.0" : "0")} {new[] { "KB", "MB", "GB", "TB" }[unit]}";
    }
}
