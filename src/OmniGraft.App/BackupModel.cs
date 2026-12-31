using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Backups of the choices and the accounts, putting one back, and starting again. Each answer stands beside its own button.</summary>
internal sealed class BackupModel(IBackups backups, Func<DateTimeOffset> now, Func<bool> isDaily, Func<string> waitsFor, Func<Task> quiet, Func<Task> load, CancellationToken quit) : Observable
{
    private static readonly Func<string> Nothing = () => "";
    private Func<string> saved = Nothing, restored = Nothing, reset = Nothing, erased = Nothing;
    private bool isBusy, isTrying;
    private string daily = "";
    private IReadOnlyList<MadeBackup> made = [];
    private UndoOffer? undo;
    private Damage? found;
    private DateTime looked;

    /// What a restart would end, or "".
    internal Func<string> WhyNoRestart { get; init; } = () => "";

    /// Whether settings are kept the same on several PCs, which ends on this one when they are put back.
    internal Func<bool> IsSynced { get; init; } = () => false;

    /// Ends OmniGraft and starts it again.
    public event Action? Restart;
    /// An account went into the Recycle Bin while others follow.
    public event Action<Account>? Gone;

    private readonly CancellationTokenSource stop = new();
    private Task running = Task.CompletedTask;

    /// From the look at what there is until the question was answered with no, or erasing is over. OmniGraft's own commands would stand in the way of it.
    public bool HoldsChecks { get; private set; }
    public void LetChecks() => HoldsChecks = false;
    public bool IsErasing { get; private set; }
    /// From the first account on. Before that, erasing only looks once more.
    public bool IsMoving => isMoving;
    private volatile bool isMoving;

    /// Before the app quits. An account that is just going is finished first, and no other one follows. A look at what there is changes nothing and is left alone.
    public async Task QuitAsync()
    {
        stop.Cancel();
        await IdleAsync();
    }

    public async Task IdleAsync() { try { await running; } catch (Exception e) when (e is not OutOfMemoryException) { } }

    /// Until it was said how erasing ended, or OmniGraft quits because of it.
    public async Task ErasedAsync() { while (IsErasing || restarts) await Task.Delay(100); }
    private bool restarts;

    /// The same as QuitAsync for Windows, which doesn't wait for long. Nothing in there needs this thread.
    public void Finish(TimeSpan most)
    {
        stop.Cancel();
        try { running.Wait(most); } catch (AggregateException) { }
    }

    /// Saves, puts back, resets or erases now, or is about to start OmniGraft again.
    public bool IsAtWork => isBusy || IsErasing || HoldsChecks || restarts;
    public bool IsFree => !isBusy && Waits.Length == 0;
    /// Why the buttons are off, for the card and for a screen reader.
    public string Waits => isBusy ? "" : waitsFor();
    public string SaveState => saved();
    public string RestoreState => restored();
    public string ResetState => reset();
    public string EraseState => erased();
    private void Say(ref Func<string> place, string name, Func<string> its) { place = its; Changed(name); }

    public IReadOnlyList<MadeBackup> Made => made;
    public string DailyNote => string.Join(" ", new[]
    {
        Phrase.Count(Backups.Most, $"Once a day, when something changed. The last 1 is kept in OmniGraft’s folder.", $"Once a day, when something changed. The last {Numbers.Count(Backups.Most):count} are kept in OmniGraft’s folder."),
        daily.Length > 0 ? daily : made.FirstOrDefault(m => !m.IsAhead) is { } last ? Phrase.Of($"Last one: {TimeOf(last.Made)}.") : Phrase.Of("None yet.", "a backup"),
        found is not null && made.FirstOrDefault(m => m.IsLastGood) is { } good ? Phrase.Count(found.Files.Count, $"The one from {TimeOf(good.Made)} is kept until you restore one, as {Backups.Names(found.Files)} was damaged or missing after it.", $"The one from {TimeOf(good.Made)} is kept until you restore one, as {Backups.Names(found.Files)} were damaged or missing after it.") : "",
        found is not null && made.Any(m => m.IsLastGood) && made.Count(m => m.IsKept) is > 0 and var kept ? Phrase.Count(kept, $"So is one from before an earlier damage.", $"So are {Numbers.Count(kept):count} from before earlier damages.") : "",
    }.Where(s => s.Length > 0));
    public bool CanUndoRestore => undo is { Kind: not NextKind.Reset };
    public bool CanUndoReset => undo is { Kind: NextKind.Reset };
    public string UndoRestoreNote => undo is null ? "" : Phrase.Of($"Restored {TimeOf(undo.At)}. You see what would change before anything does.");
    public string UndoResetNote => undo is null ? "" : Phrase.Of($"Reset {TimeOf(undo.At)}. You see what would change before anything does.");

    public string TimeOf(DateTimeOffset time) => time.ToLocalTime().Date == now().LocalDateTime.Date ? Phrase.Of($"today {Wording.At(time, now())}") : Wording.At(time, now());

    public string NameForFile => $"OmniGraft {now().LocalDateTime:yyyy-MM-dd}{BackupFile.Ending}";

    /// What the start did, beside the button it began with.
    public void Tell(StartResult result)
    {
        // A failure can name an account.
        Func<string> its = result.Failed ? () => HiddenNames.Said(result.Text, Phrase.Of("It couldn’t be done.")) : () => result.Text;
        if (result.Kind == NextKind.Erase) Say(ref erased, nameof(EraseState), its);
        else if (result.IsOfReset) Say(ref reset, nameof(ResetState), its);
        else Say(ref restored, nameof(RestoreState), its);
    }

    /// When the page is opened.
    public async Task LookAsync()
    {
        try { (made, undo, found, choices) = await Task.Run(() => (backups.Made(), backups.Undo(), backups.Found(), backups.Choices)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Changed("");
    }

    // The second folder, and the sign-ins.

    private BackupChoices choices = new();
    private Func<string> second = () => "", logins = () => "";
    public string SecondFolder => choices.Folder is { } folder ? Phrase.Of($"Each daily backup is copied to {HiddenNames.Folder(folder)} too.") : Phrase.Of("A copy of each daily backup in a folder of your choice, such as one of OneDrive or on another drive.");
    public string SecondButton => choices.Folder is null ? Phrase.Of("Choose…") : Phrase.Of("Stop");
    public bool HasSecond => choices.Folder is not null;
    public string SecondState => second();
    public string LoginsState => logins();
    public bool BacksUpLogins { get => choices.Logins; set { if (value != choices.Logins) _ = ChooseAsync(choices with { Logins = value }); } }

    public async Task ChooseAsync(BackupChoices next)
    {
        var isFolder = next.Folder != choices.Folder;
        string problem = "";
        try { await Task.Run(() => backups.Choose(next)); }
        catch (Exception e) when (e is not OutOfMemoryException) { problem = Problem.Describe(e, Phrase.Of("The choice couldn’t be saved.")); }
        choices = await Task.Run(() => backups.Choices);
        if (isFolder) second = () => problem; else logins = () => problem;
        Changed("");
    }

    public async Task PutLoginsBackAsync()
    {
        try
        {
            var back = await Task.Run(backups.PutLoginsBack);
            logins = () => back.Count == 0 ? Phrase.Of("No account lacks a sign-in that is in the backup.") : Phrase.Of($"Put back for {MainModel.Listed([.. back.Select(HiddenNames.Name)])}. If the app asks to sign in anyway, the copy was too old.");
        }
        catch (Exception e) when (e is not OutOfMemoryException) { var its = Problem.Describe(e, Phrase.Of("The sign-ins couldn’t be put back.")); logins = () => its; }
        Changed("");
    }

    /// Asked every few minutes. It does something once a day.
    public async Task DailyAsync()
    {
        if (!isDaily() || isTrying || isBusy || looked == now().LocalDateTime.Date) return;
        isTrying = true;
        try
        {
            await Task.Run(backups.SaveDaily, quit);
            (looked, daily) = (now().LocalDateTime.Date, "");
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { daily = Problem.Describe(e, Phrase.Of("The last one couldn’t be made.")); }
        finally { isTrying = false; }
        await LookAsync();
    }

    public async Task SaveAsync(string file)
    {
        if (!await WorkAsync(() => backups.Save(file), e => Say(ref saved, nameof(SaveState), () => Problem.Describe(e, Phrase.Of("The backup couldn’t be saved."))))) return;
        Say(ref saved, nameof(SaveState), () => Phrase.Of($"Saved as {HiddenNames.Folder(Path.GetFileName(file))}. Names and notes in it can be read by whoever has the file."));
    }

    /// For the dialog. A text says what is wrong.
    public async Task<(RestoreOffer? Offer, string Problem)> ReadAsync(string file)
    {
        try { return (await Task.Run(() => backups.Read(file), quit), ""); }
        catch (Exception e) when (e is not OutOfMemoryException) { return (null, Problem.Describe(e, Phrase.Of("The backup couldn’t be opened."))); }
    }

    public async Task<IReadOnlyList<SettingChange>> LookAtResetAsync()
    {
        Say(ref reset, nameof(ResetState), Nothing);
        IReadOnlyList<SettingChange> changes = [];
        if (!await WorkAsync(() => changes = backups.LookAtReset(), e => Say(ref reset, nameof(ResetState), () => Problem.Describe(e, Phrase.Of("The settings couldn’t be read."))))) return [];
        if (changes.Count == 0) Say(ref reset, nameof(ResetState), () => Phrase.Of("Every choice is as at the beginning already."));
        return changes;
    }

    /// Null when there is nothing to show, and why stands beside the button then.
    public async Task<RestoreOffer?> LookAtUndoAsync()
    {
        Action<Func<string>> say = CanUndoReset ? e => Say(ref reset, nameof(ResetState), e) : e => Say(ref restored, nameof(RestoreState), e);
        say(Nothing);
        RestoreOffer? offer = null;
        if (!await WorkAsync(() => offer = backups.LookAtUndo(), e => say(() => Problem.Describe(e, Phrase.Of("What there was before couldn’t be read."))))) return null;
        if (offer!.HasDamagedSettings || offer.Settings.Count > 0 || offer.Accounts is { } plan && (plan.ChangesOrder || plan.Lines.Any(l => l.Kind != RestoreKind.Same))) return offer;
        say(() => Phrase.Of("Everything is as it was before already."));
        return null;
    }

    public Task RestoreAsync(Backup backup, bool settings, bool accounts) => NextAsync(() => backups.Prepare(NextKind.Restore, backup, settings, accounts), e => Say(ref restored, nameof(RestoreState), e));
    public Task ResetAsync() => NextAsync(() => backups.Prepare(NextKind.Reset), e => Say(ref reset, nameof(ResetState), e));
    public Task UndoAsync() => CanUndoReset ? NextAsync(() => backups.Prepare(NextKind.Undo), e => Say(ref reset, nameof(ResetState), e)) : NextAsync(() => backups.Prepare(NextKind.Undo), e => Say(ref restored, nameof(RestoreState), e));

    private async Task NextAsync(Action prepare, Action<Func<string>> say)
    {
        if (WhyNoRestart() is { Length: > 0 } why) { say(() => why); return; }
        say(Nothing);
        if (await WorkAsync(prepare, e => say(() => Problem.Describe(e, Phrase.Of("This couldn’t be done, and nothing was changed."))))) Restart?.Invoke();
    }

    /// Null when there is something in the way, which stands beside the button then.
    public async Task<EraseLook?> LookAtEraseAsync()
    {
        Say(ref erased, nameof(EraseState), () => Phrase.Of("Looking at what there is…"));
        EraseLook? look = null;
        HoldsChecks = true;
        if (!await WorkAsync(() => look = backups.LookAtErase(), e => Say(ref erased, nameof(EraseState), () => Problem.Describe(e, Phrase.Of("OmniGraft couldn’t look at everything, so nothing can be erased."))), quiet, isOnlyLook: true)) { LetChecks(); return null; }
        if (look!.Blocks.Count == 0) { Say(ref erased, nameof(EraseState), Nothing); return look; }
        LetChecks();
        Say(ref erased, nameof(EraseState), () => string.Join("\n", look.Blocks.Take(5).Select(b => b.Account is { } account ? $"{HiddenNames.FullName(account)}: {b.Why}" : HiddenNames.Said(b.Why, Phrase.Of("Something is in the way.")))
            .Prepend(Phrase.Of("Nothing was erased, as this is in the way:")).Concat(look.Blocks.Count > 5 ? [Phrase.Count(look.Blocks.Count - 5, $"And 1 more.", $"And {Numbers.Count(look.Blocks.Count - 5):count} more.")] : [])));
        return null;
    }

    public async Task EraseAsync(EraseLook look)
    {
        var gone = 0;
        var at = new Progress<int>(i => { for (; gone < i; gone++) Gone?.Invoke(look.Accounts[gone]); if (isBusy) Say(ref erased, nameof(EraseState), () => i < look.Accounts.Count ? Phrase.Of($"Erasing account {i + 1} of {look.Accounts.Count}…") : Phrase.Of("Erasing the rest…")); });
        Say(ref erased, nameof(EraseState), () => Phrase.Of("Erasing…"));
        (HoldsChecks, IsErasing) = (true, true);
        var isDone = false;
        try { restarts = isDone = await WorkAsync(() => backups.EraseAccounts(look, i => { isMoving = true; ((IProgress<int>)at).Report(i); }, stop.Token), e => Say(ref erased, nameof(EraseState), () => Problem.Describe(e, Phrase.Of("Not everything could be erased.")))); }
        finally { IsErasing = isMoving = false; }
        if (isDone) { Restart?.Invoke(); return; }
        HoldsChecks = false;
        await load();
    }

    /// One at a time. False when it failed.
    private async Task<bool> WorkAsync(Action work, Action<Exception> failed, Func<Task>? first = null, bool isOnlyLook = false)
    {
        if (!IsFree) { failed(new GraftException(Waits.Length > 0 ? Waits : Phrase.Of("Something else is still being done."))); return false; }
        isBusy = true;
        Changed(nameof(IsFree));
        try
        {
            if (first is not null) await first();
            var its = Task.Run(work);
            if (!isOnlyLook) running = its;
            await its;
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { failed(e); return false; }
        finally { isBusy = false; Changed(nameof(IsFree)); Changed(nameof(Waits)); }
    }

    /// Names were hidden or shown, another clock was chosen, or what the buttons waited for is over.
    public void Again() => Changed("");
}
