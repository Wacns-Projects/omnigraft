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
    /// The folder's name can be that of another account by now, as an account keeps its folder when it is renamed. The label it stands in takes a single _ for a key.
    public string Name => HiddenNames.RemovedFolder(left).Replace("_", "__");
    /// For the search of the settings.
    public override string ToString() => Name;
    public string Text => string.Join(" ", new[]
    {
        StorageModel.Parts(left.Use) is { Length: > 0 } parts ? parts + "." : left.Use.IsEmpty ? Phrase.Of("It is empty.") : left.Use.Files > 0 ? Phrase.Of("Its files have nothing in them.") : "",
        left.Use.LastUsed is { } last ? Phrase.Of($"Last changed {Wording.Day(last, DateTimeOffset.Now)}.") : "",
        left.HasSignIn ? Phrase.Of("A sign-in is still in it.") : "",
        left.Use.Links > 0 ? Phrase.Of("It has links to other places. What is there, such as a sign-in, isn’t looked at and stays.") : "",
        left.Use.Unread > 0 ? Phrase.Of("Windows didn’t let OmniGraft look into all of it.") : "",
        left.IsTooLong ? Phrase.Of("Some paths in it are too long for the Recycle Bin, so it can’t be deleted here. Open the folder to delete it yourself.") : "",
    }.Where(t => t.Length > 0));
    public string OpenSpoken => HiddenNames.OpenRemoved(left);
    public string DeleteSpoken => HiddenNames.DeleteRemoved(left);
    /// With the real name, so that nobody deletes another one than they mean. Whoever asks it asks first while names are hidden.
    public string Question => string.Join("\n\n", Phrase.Of($"Put the folder “{left.Name}” of a removed {Providers.Label(left.App)} account into the Recycle Bin?"), Text, Phrase.Of("The space is free after you empty the Recycle Bin."));
    /// Written anew when names are hidden or shown.
    public string Answer => answer();
    public void Say(Func<string> its) { answer = its; Changed(nameof(Answer)); }
    public void NamesChanged() => Changed("");
    /// Why it can't be deleted now, for a screen reader. The card says the same.
    public string Waits { get => waits; set { Set(ref waits, value); Changed(nameof(IsFree)); } }
    public bool IsFree => waits.Length == 0 && !left.IsTooLong;
}

/// <summary>An account that was removed with its files, which are in the Recycle Bin.</summary>
internal sealed class BinnedLine(BinnedAccount its) : Observable
{
    private Func<string> answer = () => "";
    private bool isFree = true;
    public BinnedAccount Its => its;
    private string Said => StorageModel.NameOf(its.Account);
    /// The label takes a single _ for a key.
    public string Name => Said.Replace("_", "__");
    /// For the search of the settings.
    public override string ToString() => Name;
    public string Text => its.IsOut ? Phrase.Of($"Removed {Wording.Day(its.At, DateTimeOffset.Now)}. Its files were taken out of the bin again.") : Phrase.Of($"Removed {Wording.Day(its.At, DateTimeOffset.Now)}.");
    public string BackSpoken => Phrase.Of($"Bring back {Said}");
    public string Answer => answer();
    public void Say(Func<string> says) { answer = says; Changed(nameof(Answer)); }
    public bool IsFree { get => isFree; set => Set(ref isFree, value); }
    public void NamesChanged() => Changed("");
}

/// <summary>One line in the question before something is deleted.</summary>
internal abstract class DeleteLine(string name, long bytes, string text, bool canChoose) : Observable
{
    private bool? chosen;
    public string Name => name;
    public long Bytes => bytes;
    public string Size => StorageModel.Size(bytes);
    public string Text => text;
    public bool CanChoose => canChoose;
    /// Has no box, as it is never deleted here.
    public virtual bool IsOnlyShown => false;
    /// All that can be, until the person says otherwise.
    public bool Chosen { get => chosen ?? canChoose; set => Set(ref chosen, value); }
    public string Spoken => $"{Name}, {Size}. {Text}";
}

/// <summary>An account in the question before its caches are deleted.</summary>
internal sealed class CacheLine(AccountSpace space, bool isOpen) : DeleteLine(StorageModel.NameOf(space.Account), space.CanFree, isOpen ? Phrase.Of("Open now. Quit it first, then its caches can be deleted.") : About(space), !isOpen)
{
    public AccountSpace Space => space;
    private static string About(AccountSpace space) =>
        string.Join(" · ", space.Use.Caches.Where(c => c.Value > 0).OrderByDescending(c => c.Value).Select(c => StorageModel.Whole(Words(c.Key, StorageModel.Size(c.Value)))));
    private static string Words(CacheKind kind, string size) => kind switch { CacheKind.Pages => Phrase.Of($"Web pages {size}"), CacheKind.Scripts => Phrase.Of($"Scripts {size}"), _ => Phrase.Of($"Graphics {size}") };
}

/// <summary>A kind of OmniGraft's own files, in the list of them. Whoever opens the list may only want to look, so none is chosen at first.</summary>
internal sealed class OwnLine : DeleteLine
{
    public OwnLine(OwnKind kind, long bytes, string text) : base(StorageModel.NameOf(kind), bytes, text, Space.DeletableOwn.Contains(kind)) => (Kind, Chosen) = (kind, false);
    public OwnKind Kind { get; }
    public override bool IsOnlyShown => !CanChoose;
}

/// <summary>What takes the space, and what of it can go. Nothing is measured before the person looks.</summary>
internal sealed class StorageModel(IBackend backend, Func<IReadOnlyList<Account>> accounts, Func<DateTimeOffset> now, CancellationToken quit) : Observable
{
    /// One at a time, from the press of a button to the end of what it does. The question in between belongs to it.
    private enum Work { None, Measuring, Choosing, Cleaning, ChoosingOwn, CleaningOwn, Recycling }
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
    private Func<string> said = Nothing, cleanState = Nothing, ownState = Nothing;
    private static readonly Func<string> Nothing = () => "";
    /// What a program or Windows says, or ours alone when a name may be left in it.
    private static string Told(Exception e, string ours) => HiddenNames.Said(Problem.Describe(e, ours), ours);

    /// Told of the folders before they are shown, as nothing else knows their names.
    public Action<IReadOnlyList<LeftSpace>>? Found { get; init; }

    /// Reads the list of accounts again when one came back.
    public Func<Task>? Returned { get; init; }
    public IReadOnlyList<BinnedLine> Binned { get; private set; } = [];
    public bool HasBinned => Binned.Count > 0;

    /// Quick, so it doesn't wait for the measuring. What can't be looked at isn't offered.
    public async Task LookIntoBinAsync()
    {
        try
        {
            var all = await Task.Run(backend.Binned);
            Binned = [.. all.Select(b => Binned.FirstOrDefault(l => l.Its == b) ?? new BinnedLine(b))];
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Binned = []; }
        Changed(nameof(Binned));
        Changed(nameof(HasBinned));
    }

    /// What it is called now that it is back, or null when the line says why it isn't.
    public async Task<string?> BringBackAsync(BinnedLine line)
    {
        if (!line.IsFree) return null;
        line.IsFree = false;
        line.Say(() => Phrase.Of("Bringing it back…"));
        try
        {
            var back = await Task.Run(() => backend.BringBack(line.Its));
            if (Returned is { } load) await load();
            await LookIntoBinAsync();
            return NameOf(back);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { line.Say(() => Told(e, Phrase.Of("The account couldn’t be brought back."))); return null; }
        finally { line.IsFree = true; }
    }

    public void NamesChanged()
    {
        foreach (var line in Binned) line.NamesChanged();
        if (report is not null) ShowBars(report);
        foreach (var line in Left) line.NamesChanged();
        Changed("");
    }

    /// Raised when the measuring is over, with what there is to say.
    public event Action<string>? Ended;

    public bool IsBusy => work != Work.None;
    public bool IsMeasuring => work == Work.Measuring;
    public bool CanMeasure => work is Work.None or Work.Measuring;
    public bool HasReport => report is not null;
    /// Not kept as a text, as the time gets a day with it once it is no longer today.
    public string Status => Joined(said() is { Length: > 0 } || showsOld ? Joined(said(), showsOld ? Before() : "") : report is { IsWhole: true } ? Measured(report) : "", IsMeasuring ? "" : Waits);
    public string CleanNote => Joined(Phrase.Of("The apps make them again. Sign-ins, conversations and settings stay."), work is Work.Choosing or Work.Cleaning ? "" : Waits);
    public string LeftNote => Joined(Phrase.Of("These accounts were removed and their files kept. A deleted folder goes into the Recycle Bin."), DeleteWaits);
    /// Why the buttons are off.
    private string Waits => work switch
    {
        Work.Measuring => Phrase.Of("Waits until the space is measured."), Work.Choosing => Phrase.Of("Waits until the caches are chosen."), Work.Cleaning => Phrase.Of("Waits until the caches are deleted."),
        Work.ChoosingOwn => Phrase.Of("Waits until OmniGraft’s files are chosen."), Work.CleaningOwn => Phrase.Of("Waits until OmniGraft’s files are deleted."),
        Work.Recycling => Phrase.Of("Waits until the folder is in the Recycle Bin."), _ => "",
    };
    /// The same of the buttons of the folders, which stand further down.
    private string DeleteWaits => work switch
    {
        Work.Measuring => Phrase.Of("Delete… waits until the space is measured."), Work.Choosing => Phrase.Of("Delete… waits until the caches are chosen."), Work.Cleaning => Phrase.Of("Delete… waits until the caches are deleted."),
        Work.ChoosingOwn => Phrase.Of("Delete… waits until OmniGraft’s files are chosen."), Work.CleaningOwn => Phrase.Of("Delete… waits until OmniGraft’s files are deleted."),
        Work.Recycling => Phrase.Of("Delete… waits until the folder is in the Recycle Bin."), _ => "",
    };
    public string MeasureButton => IsMeasuring ? Phrase.Of("Stop", "measuring") : Phrase.Of("Measure again");
    public string MeasureSpoken => Phrase.Of(IsMeasuring ? "Stop measuring" : "Measure the space again");
    public string TotalName => Phrase.Of(report is { IsWhole: false } ? "Used by what was measured" : "Used in all");
    public string Total => report is null ? IsMeasuring ? "…" : "–" : Size(report.Total);
    public string CanFree => report is null ? IsMeasuring ? "…" : "–" : Size(report.CanFree);
    public bool CanClean => work == Work.None && report?.CanFree > 0;
    /// What came of the last deleting, beside its button.
    public string CleanState => cleanState();
    private void SayClean(Func<string> its) { cleanState = its; Changed(nameof(CleanState)); }
    public bool CanShowOwn => work == Work.None && report?.Own.Total > 0;
    public string OwnNote => Joined(report is null or { IsWhole: false, Own.Total: 0 } ? IsMeasuring ? "" : Phrase.Of("Not measured yet.") : report.Own.Total == 0 ? Phrase.Of("None were found.")
        : Joined(Phrase.Of($"{Size(report.Own.Total)} in all."), report.CanFreeOwn > 0 ? Phrase.Of($"{Size(report.CanFreeOwn)} of it, logs and leftovers, can be deleted.") : Phrase.Of("There are no logs or leftovers to delete now.")), work is Work.ChoosingOwn or Work.CleaningOwn ? "" : Waits);
    /// For the search of the settings.
    public static string BinWords => Phrase.Of("restore undelete undo deleted");
    /// The same, as the kinds stand only in the list that the button opens.
    public static string OwnWords => string.Join(' ', Enum.GetValues<OwnKind>().Where(k => k is not (OwnKind.Other or OwnKind.Notices or OwnKind.Dictations)).SelectMany(k => NameOf(k).Split(' ')).Select(w => w.ToLowerInvariant()).Where(w => w is not ("and" or "of" or "from")).Concat(Phrase.Of("clean up cleanup delete copies temporary model").Split(' ')).Distinct());
    public string OwnState => ownState();
    private void SayOwn(Func<string> its) { ownState = its; Changed(nameof(OwnState)); }
    public string LeftProblem => report?.LeftProblem is { } problem ? Joined(Phrase.Of("Folders of removed accounts can’t be told apart now."), HiddenNames.Said(problem, "")) : "";
    public IReadOnlyList<SpaceLine> ByAccount { get; private set; } = [];
    public IReadOnlyList<SpaceLine> ByKind { get; private set; } = [];
    public IReadOnlyList<LeftLine> Left { get; private set; } = [];
    public bool HasLeft => Left.Count > 0;

    /// When the person comes to the page. What they stopped stays stopped, unless there are other accounts now.
    public Task ComeAsync()
    {
        isHere = true;
        _ = LookIntoBinAsync();
        if (work != Work.None) return Task.CompletedTask;
        ShowState();
        if (!wasLeft && !IsOld && (stoppedByPerson || report is { IsWhole: true })) return Task.CompletedTask;
        SayClean(Nothing);
        SayOwn(Nothing);
        return MeasureAsync();
    }

    public void Leave()
    {
        isHere = false;
        // Without a stop it has just measured everything, and only its end is still to come.
        if (!IsMeasuring || stoppedByPerson || stop is null) return;
        wasLeft = true;
        stop.Cancel();
    }

    public Task MeasureOrStopAsync()
    {
        if (work == Work.None) { SayClean(Nothing); SayOwn(Nothing); return MeasureAsync(); }
        if (!IsMeasuring || stop is null) return Task.CompletedTask;
        (stoppedByPerson, wasLeft) = (true, false);
        stop.Cancel();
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
        said = () => Phrase.Of("Measuring…");
        Begin(Work.Measuring);
        var progress = new Progress<SpaceReport>(r =>
        {
            if (stop != its || its.IsCancellationRequested) return;
            said = () => Joined(Phrase.Of($"Measuring {(r.At is { } at ? NameOf(at) : r.Now)}."), FilesIn(r));
            Look();
            if (before is null && (report is null || r.Accounts.Count > shownAccounts)) Show(r);
        });
        var all = accounts();
        try
        {
            var measured = await Task.Run(() => backend.MeasureSpace(all, progress, its.Token));
            if (measured.IsWhole) (measuredAt, wasLeft) = (now(), false);
            if (measured.IsWhole || before is null) { measuredOf = Marks(all); Show(measured); }
            said = measured.IsWhole || !stoppedByPerson ? Nothing : before is null ? () => Phrase.Of($"Stopped after {Seconds(measured.Took)}. Only what is listed here was measured.") : () => Phrase.Of("Stopped.");
            showsOld = !measured.IsWhole && stoppedByPerson && before is not null;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { (said, showsOld) = (() => Told(e, Phrase.Of("The space couldn’t be measured.")), before is not null); }
        finally { stop = null; }
    }

    /// What to say beside figures that aren't new.
    private string Before() => IsOld ? Phrase.Of($"These are the figures from {Wording.At(measuredAt, now())}, and the accounts have changed since.") : Phrase.Of($"These are the figures from {Wording.At(measuredAt, now())}.");
    /// Nobody counts one file, and English has said “1 files” here.
    private static string FilesIn(SpaceReport its) => Phrase.Count(its.Files, $"1 file in {Seconds(its.Took)}.", $"{Numbers.Count(its.Files):count} files in {Seconds(its.Took)}.");

    private string Measured(SpaceReport whole)
    {
        var (at, unread) = (Wording.At(measuredAt, now()), whole.Accounts.Sum(a => a.Use.Unread) + whole.Own.Unread + whole.Left.Sum(l => l.Use.Unread));
        return Joined(at == Wording.At(measuredAt, measuredAt) ? Phrase.Of($"Measured at {at}, in {Seconds(whole.Took)}.") : Phrase.Of($"Measured {at}, in {Seconds(whole.Took)}."),
            unread == 0 ? "" : Phrase.Count(unread, $"Windows didn’t let OmniGraft look into 1 folder.", $"Windows didn’t let OmniGraft look into {Numbers.Count(unread):count} folders."));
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
        foreach (var name in new[] { nameof(IsMeasuring), nameof(CanMeasure), nameof(MeasureButton), nameof(MeasureSpoken), nameof(Status), nameof(CanClean), nameof(CleanNote), nameof(CanShowOwn), nameof(OwnNote), nameof(LeftNote), nameof(Total), nameof(CanFree) }) Changed(name);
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
            .Select(a => (Name: NameOf(a.Account), a.Use, Notes: string.Join(" ", a.Notes.Select(n => HiddenNames.Said(n, Phrase.Of("A part of it wasn’t measured.")))), App: (Provider?)a.Account.Provider)).ToList();
        if (shown.Left.Count > 0) lines.Add((Phrase.Of("Removed accounts"), Sum(shown.Left.Select(l => l.Use)), Phrase.Of("Listed below, folder by folder"), null));
        if (shown.Own.Total > 0) lines.Add((Phrase.Of("OmniGraft itself"), shown.Own, "", null));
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
            SayClean(IsOld ? () => Phrase.Of("The accounts have changed. Measure again, then you can choose.") : () => Phrase.Of("The accounts have changed, so the space was measured again. Now you can choose."));
            return;
        }
        SayClean(Nothing);
        Begin(Work.Choosing);
        try
        {
            if (await CachesAsync() is not { } lines || !ask(lines)) return;
            SayClean(() => Phrase.Of("Deleting caches…"));
            Begin(Work.Cleaning);
            await DeleteAsync(lines.Where(l => l.Chosen).Select(l => l.Space).ToList());
        }
        finally { End(); }
    }

    /// OmniGraft's own files by kind, the largest first.
    internal static IReadOnlyList<OwnLine> OwnLines(IReadOnlyDictionary<OwnKind, long> own) => own.Where(k => k.Value > 0).OrderByDescending(k => k.Value).Select(k => new OwnLine(k.Key, k.Value, About(k.Key))).ToList();

    /// Shows them, and deletes the logs and leftovers that the person chose there.
    public async Task CleanOwnAsync(Func<IReadOnlyList<OwnLine>, bool> ask)
    {
        if (!CanShowOwn) return;
        SayOwn(Nothing);
        Begin(Work.ChoosingOwn);
        try
        {
            var lines = OwnLines(report!.OwnKinds);
            if (!ask(lines) || lines.Where(l => l.Chosen && l.CanChoose).Select(l => l.Kind).ToList() is not { Count: > 0 } kinds) return;
            SayOwn(() => Phrase.Of("Deleting…"));
            Begin(Work.CleaningOwn);
            var result = await Task.Run(() => backend.DeleteOwn(kinds));
            if (result.Own is { } now) ShowOwn(now);
            SayOwn(() => Joined(Freed(result.Freed), result.Stayed > 0 ? Phrase.Of("What a program is using stayed.") : "", HiddenNames.Said(result.Problem ?? "", Phrase.Of("Not all of it could be deleted."))));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { SayOwn(() => Told(e, Phrase.Of("The files couldn’t be deleted."))); }
        finally { End(); }
    }

    /// With what is there now of the kinds that can be deleted. A log can have grown or gone since the measuring, so what was freed doesn't say it.
    private void ShowOwn(IReadOnlyDictionary<OwnKind, long> now)
    {
        var own = new Dictionary<OwnKind, long>(report!.OwnKinds);
        foreach (var (kind, bytes) in now) own[kind] = bytes;
        var all = new Dictionary<SpaceKind, long>(report.Own.Kinds);
        all[SpaceKind.Copies] = Math.Max(0, all.GetValueOrDefault(SpaceKind.Copies) + own.Values.Sum() - report.OwnKinds.Values.Sum());
        Show(report with { OwnKinds = own, Own = report.Own with { Kinds = all } });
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
        catch (Exception e) when (e is not OutOfMemoryException) { SayClean(() => Told(e, Phrase.Of("It can’t be told which accounts are open, so nothing was deleted."))); return null; }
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
                open.AddRange(result.Open.Select<string, Func<string>>(o => () => o == Providers.Label(space.Account.Provider) ? NameOf(space.Account) : Phrase.Of($"the own browser of {NameOf(space.Account)}")));
                if (result.Problem is { } problem) problems.Add(() => $"{NameOf(space.Account)}: {HiddenNames.Said(problem, Phrase.Of("Not all of it could be deleted."))}");
                var kinds = new Dictionary<SpaceKind, long>(space.Use.Kinds) { [SpaceKind.Caches] = result.Caches.Values.Sum() };
                Show(report! with { Accounts = report.Accounts.Select(a => a == space ? a with { Use = a.Use with { Kinds = kinds, Caches = result.Caches } } : a).ToList() });
            }
            catch (Exception e) when (e is not OutOfMemoryException) { problems.Add(() => $"{NameOf(space.Account)}: {Told(e, Phrase.Of("The caches couldn’t be deleted."))}"); }
        SayClean(() => Joined([Freed(freed), stayed ? Phrase.Of("What a program is using stayed.") : "", open.Count > 0 ? Phrase.Of($"Still open, so left as it was: {string.Join(Phrase.Comma, open.Select(o => o()))}.") : "", .. problems.Select(p => p())]));
    }

    private static string Freed(long bytes) => bytes > 0 ? Phrase.Of($"{Size(bytes)} deleted.") : Phrase.Of("Nothing was deleted.");

    public void ShowFolder(LeftLine line)
    {
        line.Say(Nothing);
        try { backend.ShowLeftFolder(line.Left.Folder); }
        catch (Exception e) when (e is not OutOfMemoryException) { line.Say(() => Told(e, Phrase.Of("The folder couldn’t be opened."))); }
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
            line.Say(() => Phrase.Of("Putting it into the Recycle Bin…"));
            await Task.Run(() => backend.RecycleLeft(line.Left.Folder));
            Show(report! with { Left = report.Left.Where(l => l.Folder != line.Left.Folder).ToList() });
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { line.Say(() => Told(e, Phrase.Of("The folder couldn’t be deleted."))); return false; }
        finally { End(); }
    }

    internal static string NameOf(Account account) => account.IsDefault ? Providers.Label(account.Provider) : HiddenNames.Hides ? HiddenNames.Name(account) : $"{Providers.Label(account.Provider)} ({account.Name})";

    private static string Seconds(TimeSpan took)
    {
        var (seconds, minutes) = (Math.Max(1, (long)Math.Round(took.TotalSeconds, MidpointRounding.AwayFromZero)), (long)Math.Round(took.TotalMinutes, MidpointRounding.AwayFromZero));
        return took.TotalSeconds < 90 ? Phrase.Count(seconds, $"1 second", $"{Numbers.Count(seconds):count} seconds", "how long it took") : Phrase.Count(minutes, $"1 minute", $"{Numbers.Count(minutes):count} minutes", "how long it took");
    }

    /// The largest first.
    internal static string Parts(SpaceUse use) => string.Join(" · ", use.Kinds.Where(k => k.Value > 0).OrderByDescending(k => k.Value).Select(k => Whole($"{NameOf(k.Key)} {Size(k.Value)}")));
    /// On one line, so that no number stands apart from its unit.
    internal static string Whole(string text) => text.Replace(' ', '\u00A0');

    private static string NameOf(SpaceKind kind) => kind switch
    {
        SpaceKind.Conversations => Phrase.Of("Conversations"), SpaceKind.Caches => Phrase.Of("Caches"), SpaceKind.AppFiles => Phrase.Of("App files"), SpaceKind.Extensions => Phrase.Of("Plugins and extensions"),
        SpaceKind.Browser => Phrase.Of("Own browsers"), SpaceKind.Copies => Phrase.Of("OmniGraft’s files"), _ => Phrase.Of("Other", "files"),
    };

    private static string About(SpaceKind kind) => kind switch
    {
        SpaceKind.Conversations => Phrase.Of("Chats and sessions, with the files that belong to them"),
        SpaceKind.Caches => Phrase.Of("Parts of web pages, scripts and graphics that the apps make again by themselves"),
        SpaceKind.AppFiles => Phrase.Of("Programs, virtual machines and logs that the apps put there"),
        SpaceKind.Extensions => Phrase.Of("What was added to the apps"),
        SpaceKind.Browser => Phrase.Of("Sign-ins and history of the browsers that belong to one account"),
        SpaceKind.Copies => Phrase.Of("Kept, exported and deleted conversations, the counted tokens and settings"),
        _ => Phrase.Of("Settings, sign-ins and everything that OmniGraft doesn’t know. It is never deleted here"),
    };

    internal static string NameOf(OwnKind kind) => kind switch
    {
        OwnKind.Kept => Phrase.Of("Kept conversations"), OwnKind.Deleted => Phrase.Of("Deleted conversations"), OwnKind.Exports => Phrase.Of("Conversations from exports"), OwnKind.Counts => Phrase.Of("Counted tokens and past limits"),
        OwnKind.Lists => Phrase.Of("Accounts and settings"), OwnKind.Backups => Phrase.Of("Backups of app settings"), OwnKind.Speech => Phrase.Of("Speech model"), OwnKind.Logs => Phrase.Of("Logs"), OwnKind.Leftovers => Phrase.Of("Leftovers"),
        OwnKind.Unmatched => Phrase.Of("Folders of unknown accounts"), OwnKind.Notices => Phrase.Of("Past notifications"), OwnKind.Dictations => Phrase.Of("Past dictations"), _ => Phrase.Of("Everything else"),
    };

    /// What it is, and for what can be deleted also what is lost.
    private static string About(OwnKind kind) => kind switch
    {
        OwnKind.Kept => Phrase.Of("Copies of conversations. They can be the only ones that are left."),
        OwnKind.Deleted => Phrase.Of("Conversations you deleted and can still bring back, and earlier versions of files of restored ones."),
        OwnKind.Exports => Phrase.Of("What you opened from the files that claude.ai or ChatGPT sent you."),
        OwnKind.Counts => Phrase.Of("They can’t be counted again once the apps have deleted old conversations. You can erase the tokens on the page Usage and cost, and past limits at each limit."),
        OwnKind.Lists => Phrase.Of("Your accounts, tags, start options, subscriptions and choices, and the backups of them."),
        OwnKind.Backups => Phrase.Of("Settings of Claude Code and Codex from before OmniGraft changed them."),
        OwnKind.Speech => Phrase.Of("Types what you say. You can remove it in Settings, Dictation."),
        OwnKind.Logs => Phrase.Of("What went wrong, and what OmniGraft did. Once it is deleted, you can’t look back at that. A new log begins by itself, unless it is off in Help and about."),
        OwnKind.Leftovers => Phrase.Of("Half-written files from when OmniGraft or the PC stopped in the middle, at least a day old. Nothing uses them."),
        OwnKind.Unmatched => Phrase.Of("They couldn’t be matched to the list of accounts, and can hold sign-ins and conversations."),
        OwnKind.Notices => Phrase.Of("What OmniGraft told you, for about 30 days. You can clear the list in Settings, Notifications."),
        OwnKind.Dictations => Phrase.Of("What you dictated, for as long as you chose. You can delete it in Settings, Dictation."),
        _ => Phrase.Of("Pictures for shortcuts, notes about the last checks, and what OmniGraft doesn’t know."),
    };

    /// As the Explorer counts, so that both say the same.
    internal static string Size(long bytes)
    {
        if (bytes < 1024) return Phrase.Of($"{(bytes == 0 ? "0" : "1")} KB");
        var (value, unit) = (bytes / 1024.0, 0);
        while (value >= 999.5 && unit < 3) (value, unit) = (value / 1024, unit + 1);
        var number = value.ToString(value < 9.95 && unit > 0 ? "0.0" : "0", Numbers.Of());
        return unit switch { 0 => Phrase.Of($"{number} KB"), 1 => Phrase.Of($"{number} MB"), 2 => Phrase.Of($"{number} GB"), _ => Phrase.Of($"{number} TB") };
    }
}
