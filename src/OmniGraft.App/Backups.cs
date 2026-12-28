using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OmniGraft.Core;

namespace OmniGraft.App;

internal enum NextKind { Restore, Reset, Undo, Erase }

/// <summary>A backup that OmniGraft made by itself.</summary>
internal sealed record MadeBackup(string File, DateTimeOffset Made)
{
    /// The clock was wrong when it was made. It is no newer than the others.
    public bool IsAhead { get; init; }
    /// The last one before a file was found damaged. It stays until something is restored.
    public bool IsLastGood { get; init; }
    /// The same for an earlier damage. The later one can lack what was lost then.
    public bool IsKept { get; init; }
}

/// <summary>Files that were found damaged or missing, and the last backup from before.</summary>
internal sealed record Damage(DateTimeOffset At, IReadOnlyList<string> Files, string? LastGood)
{
    /// The last ones before earlier damages, when nothing was restored since.
    public IReadOnlyList<string> Kept { get; init; } = [];
    /// Missing ones that only the daily look noticed, which nobody sees. The next start says them. Null in a note of 0.7.19, which doesn't know.
    public IReadOnlyList<string>? Unsaid { get; init; }
    /// Those of Files that are there again. When one of them goes once more, that is another loss.
    public IReadOnlyList<string> Back { get; init; } = [];
}

/// <summary>What can be undone: a restore or a reset, and when it was done.</summary>
internal sealed record UndoOffer(NextKind Kind, DateTimeOffset At);

/// <summary>What a backup would change. Settings is null when they are all as in the backup already, and Accounts when it has no list.</summary>
internal sealed record RestoreOffer(Backup Backup, IReadOnlyList<SettingChange> Settings, RestorePlan? Accounts)
{
    /// Without the accounts, as some choices are about one that only comes with them.
    public IReadOnlyList<SettingChange> SettingsAlone { get; init; } = Settings;
    public bool HasDamagedSettings { get; init; }
    /// For an undo: there was no list before that could be put back.
    public bool AccountsStay { get; init; }
}

/// <summary>What was done at this start. It names nobody, so it can be shown whenever.</summary>
internal sealed record StartResult(NextKind Kind, bool Failed, Func<string> Says)
{
    public StartResult(NextKind kind, bool failed, string text) : this(kind, failed, () => text) { }
    /// Written anew each time, as it can have a time in it.
    public string Text => Says();
    /// A reset, or the undo of one.
    public bool IsOfReset { get; init; } = Kind == NextKind.Reset;
}

internal interface IBackups
{
    /// The newest first, and after them those from a time that is still to come.
    IReadOnlyList<MadeBackup> Made();
    Damage? Found();
    UndoOffer? Undo();
    void Save(string file);
    /// One for today, if anything changed since the last one. Throws when the settings or the list can't be read.
    void SaveDaily();
    RestoreOffer Read(string file);
    IReadOnlyList<SettingChange> LookAtReset();
    /// What there is now against what was before the restore or the reset.
    RestoreOffer LookAtUndo();
    /// What the next start does before anything else.
    void Prepare(NextKind kind, Backup? backup = null, bool settings = true, bool accounts = true);
    EraseLook LookAtErase();
    /// Whether names and emails are hidden on screen now, which can be only because the settings couldn't be read. They stay hidden then.
    Func<(bool Names, bool Emails)> Hides { set { } }
    /// What was looked at and nothing else, one after another. The rest is noted down for the next start, when nobody writes to it any more. What it throws says what went and what stays.
    /// <param name="stop">Ends it after the account in hand. The next start says so then.</param>
    void EraseAccounts(EraseLook look, Action<int> begins, CancellationToken stop);
}

/// <summary>Backups of the choices and the list of accounts, in the folder backups. A restore, a reset, its undo and the last part of erasing are only noted down here
/// and done by the next start: OmniGraft holds its settings while it runs, and would write the old ones over the new.</summary>
internal sealed partial class Backups(AccountStore store, Func<DateTimeOffset>? clock = null) : IBackups
{
    public const int Most = 7;
    private const int MostKept = 3;
    private sealed record Next(string Id, NextKind Kind, bool Settings, bool Accounts, JsonObject? Backup, bool IsOfReset = false)
    {
        /// What was in the Recycle Bin of each drive when the accounts had gone.
        public IReadOnlyDictionary<string, IReadOnlyList<string>>? Seen { get; init; }
        public bool HidesNames { get; init; }
        public bool HidesEmails { get; init; }
    }
    /// Before is settings.json as it was. Lists the ids that the backup had, as those that weren't here before came with it.
    private sealed record Before(string Id, NextKind Kind, DateTimeOffset At, bool IsDone, string? Settings, JsonObject? Accounts, IReadOnlyList<string> Ids)
    {
        /// What the restore found and did, to say it also when it was cut off in between.
        public IReadOnlyList<string> Damaged { get; init; } = [];
        public int Added { get; init; }
        public int Paused { get; init; }
        public int Found { get; init; }
    }

    private readonly Func<DateTimeOffset> now = clock ?? (() => DateTimeOffset.Now);
    private string Folder => Path.Combine(store.Root, "backups");
    private string NextFile => Path.Combine(Folder, "next.json");
    private string UndoFile => Path.Combine(Folder, "undo.json");
    private string FoundFile => Path.Combine(Folder, "found damaged.json");
    private const string SettingsName = "settings.json", ListName = "accounts.json", TagsName = "tags.json", MarksName = "marks.json", DefaultsName = "defaults.json";
    private const string NewerList = AccountStore.NewerListName, NewerDefaults = AccountStore.NewerDefaultsName;
    /// Tests have no Recycle Bin.
    internal Func<AccountStore, int, int, EraseWork> Begin { get; init; } = (store, accounts, folders) => new(store, accounts, folders);
    internal Func<AccountStore, IReadOnlyDictionary<string, IReadOnlyList<string>>?, IReadOnlyList<string>> EraseRest { get; init; } = Erase.Rest;
    internal Func<AccountStore, EraseLook> LookToErase { get; init; } = Erase.Look;
    /// What OmniGraft put into the files of the apps and into Windows. Throws when something of it can't be taken out.
    public Action TakeOutside { get; init; } = () => { };
    /// OmniGraft's own reading in the folders of accounts, which Windows wouldn't move then. Let back when erasing stopped.
    public Action SendReadersAway { get; init; } = () => { };
    public Action LetReadersBack { get; init; } = () => { };
    public Func<(bool Names, bool Emails)> Hides { private get; set; } = () => default;
    /// Why that wouldn't work now, seen before anything goes.
    public Func<IReadOnlyList<string>> StuckOutside { get; init; } = () => [];

    [GeneratedRegex(@"^(\d{4}-\d\d-\d\d \d\d-\d\d-\d\d)\.omnigraft-backup$")] private static partial Regex OwnName();
    private const string NameOfTime = "yyyy-MM-dd HH-mm-ss";

    public IReadOnlyList<MadeBackup> Made()
    {
        if (!Directory.Exists(Folder)) return [];
        var (found, today) = (Found(), now().LocalDateTime.Date);
        static bool Is(string file, string? name) => Path.GetFileName(file).Equals(Path.GetFileName(name), StringComparison.OrdinalIgnoreCase);
        return [.. Directory.EnumerateFiles(Folder).Select(f => (File: f, Name: OwnName().Match(Path.GetFileName(f)))).Where(f => f.Name.Success)
            .Select(f => DateTime.TryParseExact(f.Name.Groups[1].Value, NameOfTime, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var at)
                ? new MadeBackup(f.File, at) { IsAhead = at.Date > today, IsLastGood = Is(f.File, found?.LastGood), IsKept = found?.Kept?.Any(k => Is(f.File, k)) == true } : null)
            .OfType<MadeBackup>().OrderBy(m => m.IsAhead).ThenByDescending(m => m.Made)];
    }

    public Damage? Found() => Quietly<Damage>(FoundFile) is { Files: not null } its ? its : null;

    public UndoOffer? Undo() => Quietly<Before>(UndoFile) is { IsDone: true } before && (before.Settings ?? (object?)before.Accounts) is not null ? new(before.Kind, before.At) : null;

    public void Save(string file) => BackupFile.Save(file, Now());

    private Backup Now()
    {
        var settings = SettingsNow(out var isDamaged);
        if (isDamaged) throw new DamagedException($"{SettingsName} is damaged.", SettingsName);
        return new(now(), SettingsBackup.Of(settings, store.All()), store.ForBackup());
    }

    /// Settings.Load hands back the original choices for a file that can't be opened and for a damaged one. Here they would look like the person's own.
    private Settings SettingsNow(out bool isDamaged, bool waits = true)
    {
        isDamaged = false;
        try { return Settings.From(Settings.Read(store.Root, waits)); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return new() { NewsSeen = MainModel.VersionNumber }; }
        catch (JsonException) { isDamaged = true; var its = new Settings(); its.LeaveOffline(); return its; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException($"{SettingsName} can’t be opened now, so nothing was changed. Another program may be using it. Try again in a moment."); }
    }

    /// For what is saved over them next.
    private Settings SettingsToChange()
    {
        var its = SettingsNow(out var isDamaged);
        if (isDamaged) AccountStore.SetAsideDamaged(Settings.PathIn(store.Root));
        return its;
    }

    public void SaveDaily()
    {
        var (made, today) = (Made(), now());
        if (Found() is { } found && found.At.LocalDateTime.Date == today.LocalDateTime.Date) throw new GraftException($"{Names(found.Files)} found damaged or missing today, so none is made until tomorrow.");
        Backup backup;
        IReadOnlyList<string> missing = [];
        try
        {
            if ((missing = LookForMissing()).Count > 0) throw new DamagedException($"{Names(missing)} missing.", missing);
            store.ForgetLostList();
            if (made.Any(m => m.Made.LocalDateTime.Date == today.LocalDateTime.Date && Good(m.File) is not null)) return;
            backup = Now();
        }
        catch (DamagedException e) { Note(e.Files, missing); store.ForgetLostList(); throw; }
        // As it would be read again, or a character that nobody sees would make each of them another one.
        if (made.FirstOrDefault(m => !m.IsAhead) is { } last && Good(last.File) is { } before && BackupFile.HaveSame(before, BackupFile.Of(BackupFile.ToJson(backup)))) return;
        BackupFile.Save(Path.Combine(Folder, today.LocalDateTime.ToString(NameOfTime, CultureInfo.InvariantCulture) + BackupFile.Ending), backup);
        foreach (var old in Made().Skip(Most).Where(m => !m.IsLastGood && !m.IsKept)) File.Delete(old.File);
    }

    /// The last good backup stays then, however many poorer ones follow.
    /// <param name="unsaid">Those that the next start has to say.</param>
    private void Note(IReadOnlyList<string> files, IReadOnlyList<string> unsaid)
    {
        var (was, made) = (Found(), Made().Select(m => (Its: m, Backup: Good(m.File))).Where(m => m.Backup is not null).ToList());
        var kept = was?.LastGood is { } name ? made.FirstOrDefault(m => Path.GetFileName(m.Its.File) == name).Backup : null;
        // One that was made since shows that these parts were well again, so this is another damage. Otherwise it only goes on.
        var since = made.FirstOrDefault(m => was is not null && !m.Its.IsAhead && m.Its.Made > was.At && (kept is null || !IsPoorer(m.Backup!, kept, files))).Its;
        // It says nothing about what was lost before, so the one from then stays too.
        IReadOnlyList<string> earlier = since is null ? was?.Kept ?? [] : [.. new[] { was!.LastGood }.OfType<string>().Concat(was.Kept ?? []).Take(MostKept)];
        unsaid = [.. (was?.Unsaid ?? []).Union(unsaid)];
        if (since is not null) was = null;
        WriteOwn(FoundFile, new Damage(now(), [.. (was?.Files ?? []).Union(files)], was?.LastGood ?? Path.GetFileName((since ?? made.FirstOrDefault().Its)?.File)) { Kept = earlier, Unsaid = unsaid, Back = [.. (was?.Back ?? []).Except(files)] });
    }

    /// Whether it has only what took the place of one of these files.
    private static bool IsPoorer(Backup its, Backup than, IReadOnlyList<string> files) =>
        files.Contains(SettingsName) && HasChoices(than) && !HasChoices(its) || files.Any(f => f != SettingsName && Has(than, f) && !Has(its, f));
    /// Of the one list only what is in it. The other files are about the accounts of both.
    private static bool Has(Backup its, string file) => file switch { ListName => HasAdded(its, false), NewerList => HasAdded(its, true), _ => HasAdded(its, false) || HasAdded(its, true) };
    private static bool HasChoices(Backup? its) => SettingsBackup.Of(new(), []) is var original && its?.Settings.Any(s => original.ContainsKey(s.Key) && !JsonNode.DeepEquals(s.Value, original[s.Key])) == true;
    private static bool HasAdded(Backup? its, bool isNewer) => its?.Accounts?.Any(a => !a.IsDefault && AccountStore.IsNewer(a.App) == isNewer) == true;

    /// One that can't be read is no backup.
    private static Backup? Good(string file)
    {
        try { return BackupFile.Read(file); }
        catch (GraftException) { return null; }
    }

    /// Files that were here and aren't any more, each only once: whoever doesn't want back what is gone goes on without it. The original choices and an empty list would take their place unseen, and soon be in a backup. Nothing is missing at a first start.
    private IReadOnlyList<string> LookForMissing()
    {
        // A program that replaces one takes it away for a moment.
        bool IsGone(string name) { for (var n = 0; n < 10; n++, Thread.Sleep(20)) if (File.Exists(Path.Combine(store.Root, name))) return false; return true; }
        var (newest, last) = Made().Select(m => (m, Good(m.File))).FirstOrDefault(m => m.Item2 is not null);
        bool Had(Func<BackupAccount, bool> what) => last?.Accounts?.Any(what) == true;
        var found = Found();
        // A backup that was made since had it again.
        bool IsKnown(string name) => found?.Files.Contains(name) == true && found.Back?.Contains(name) != true && !(newest is { IsAhead: false } && newest.Made > found.At);
        var gone = new (string Name, bool WasHere)[]
        {
            (SettingsName, HasChoices(last)),
            (ListName, store.IsListLost(false) || HasAdded(last, false)),
            (NewerList, store.IsListLost(true) || HasAdded(last, true)),
            (TagsName, Had(a => a.MoreTags is { Length: > 0 })),
            (MarksName, Had(a => a.Initials is { Length: > 0 } || a.Colour is { Length: > 0 })),
            (NewerDefaults, Had(a => AccountStore.IsNewer(a.App) && a.IsDefault && (a.Paused || (a.Group ?? a.Note) is { Length: > 0 }))),
            (DefaultsName, Had(a => !AccountStore.IsNewer(a.App) && a.IsDefault && (a.Paused || (a.Group ?? a.Note ?? a.ReadFrom) is { Length: > 0 }))),
        }.Where(f => f.WasHere && IsGone(f.Name)).Select(f => f.Name).ToList();
        var anew = new[] { false, true }.Where(n => store.WasListLost(n, HasAdded(last, n))).Select(n => n ? NewerList : ListName);
        IReadOnlyList<string> lost = [.. gone.Union(anew).Where(f => !IsKnown(f))];
        if (found is not null)
        {
            var its = found with { Unsaid = found.Unsaid ?? [.. found.Files.Where(gone.Contains)], Back = [.. found.Files.Where(f => !gone.Contains(f) && IsReadable(f))] };
            if (found.Unsaid is null || !its.Back.SequenceEqual(found.Back ?? [])) TryNote(its);
        }
        return lost;
    }

    private bool IsReadable(string name)
    {
        if (!File.Exists(Path.Combine(store.Root, name))) return false;
        try
        {
            if (name != SettingsName) return !store.Damaged().Contains(name);
            SettingsNow(out var isDamaged, waits: false);
            return !isDamaged;
        }
        catch (GraftException) { return false; }
    }

    /// Without it, something is only said once more.
    private void TryNote(Damage its) { try { WriteOwn(FoundFile, its); } catch (GraftException) { } }

    /// Whether the person put back what was missing.
    private bool IsAsBefore()
    {
        try { return Found()?.LastGood is { } good && Good(Path.Combine(Folder, good)) is { } before && BackupFile.HaveSame(before, BackupFile.Of(BackupFile.ToJson(Now()))); }
        catch (GraftException) { return false; }
    }

    /// The app would save the choices of the beginning over damaged ones, and they would soon be in a backup. Hands back what the person has to know.
    private string? LookForDamage()
    {
        IReadOnlyList<string> files = [];
        try { files = store.Damaged(); } catch (GraftException) { }
        var isDamaged = false;
        // Settings.Load waits for one that is held, and that is long enough.
        try { SettingsNow(out isDamaged, waits: false); } catch (GraftException) { }
        if (isDamaged) files = [.. files, SettingsName];
        var lost = LookForMissing();
        // Before the note, as another damage could make a poorer backup the last good one.
        var isAsBefore = Found()?.Unsaid is { Count: > 0 } && IsAsBefore();
        if (files.Count + lost.Count > 0) Note([.. files, .. lost], []);
        store.ForgetLostList();
        var unsaid = Found()?.Unsaid ?? [];
        if (Found() is { } noted && unsaid.Count > 0) TryNote(noted with { Unsaid = [] });
        // What the daily look had noticed can be there again by now, put back or written anew.
        List<string> again = [.. unsaid.Except(lost).Except(files).Where(f => File.Exists(Path.Combine(store.Root, f)))];
        List<string> missing = [.. lost.Union(unsaid).Except(files).Except(again)];
        if (isAsBefore) again = [];
        if (files.Count + missing.Count + again.Count == 0) return null;
        var said = new List<string>();
        if (isDamaged)
        {
            // Only a copy, as Settings.Load has to see it too: it hides names and looks for no updates then.
            AccountStore.SetAsideDamaged(Settings.PathIn(store.Root), stays: true);
            said.Add($"{SettingsName} was damaged, so your choices are as at the beginning. It is kept with “damaged” in its name.");
        }
        if (missing.Contains(SettingsName)) said.Add($"{SettingsName} is missing, so your choices are as at the beginning.");
        if (missing.Contains(ListName)) said.Add(!File.Exists(Path.Combine(store.Root, ListName)) ? $"{ListName} is missing, so the accounts you added aren’t in the list.{(store.IsListLost(false) ? " Their folders are still here." : "")}"
            : $"{ListName} was missing when the list was last changed, so the accounts from before aren’t in it.");
        if (missing.Contains(NewerList)) said.Add(!File.Exists(Path.Combine(store.Root, NewerList)) ? $"{NewerList} is missing, so the accounts of Kimi and Grok you added aren’t in the list.{(store.IsListLost(true) ? " Their folders are still here." : "")}"
            : $"{NewerList} was missing when the list was last changed, so the accounts of Kimi and Grok from before aren’t in it.");
        if (missing.Contains(TagsName)) said.Add($"{TagsName} is missing, so accounts with several tags have only their first one.");
        if (missing.Contains(MarksName)) said.Add($"{MarksName} is missing, so the initials and colours you chose are gone.");
        if (missing.Contains(DefaultsName)) said.Add($"{DefaultsName} is missing, so the tags, notes and pauses of the apps’ own accounts are gone.");
        if (missing.Contains(NewerDefaults)) said.Add($"{NewerDefaults} is missing, so the tags, notes and pauses of the usual accounts of Kimi and Grok are gone.");
        if (again.Count > 0) said.Add($"{Names(again)} missing for a while. Look whether everything is as it was.");
        // The page with the accounts says it of a damaged list.
        if (said.Count == 0) return null;
        return string.Join(" ", said) + (Found()?.LastGood is null ? "" : " You can restore the last backup from before.");
    }

    internal static string Names(IReadOnlyList<string> files) => files.Count == 1 ? $"{files[0]} was" : $"{string.Join(", ", files.SkipLast(1))} and {files[^1]} were";

    public RestoreOffer Read(string file)
    {
        var backup = BackupFile.Read(file);
        var settings = Hidden(SettingsNow(out var isDamaged));
        var plan = backup.Accounts is { } accounts ? store.LookAtRestore(accounts) : null;
        var alone = Changes(AccountsNow());
        return new(backup, plan is null ? alone : Changes(plan.After), plan) { SettingsAlone = alone, HasDamagedSettings = isDamaged };
        IReadOnlyList<SettingChange> Changes(IReadOnlyList<Account> with) => SettingsBackup.Changes(settings, SettingsBackup.Restored(settings, backup.Settings, with, IdsIn(backup)));
    }

    /// Those the backup knows, or null when it has no list.
    private static HashSet<string>? IdsIn(Backup backup) => backup.Accounts?.Select(a => a.Id).ToHashSet();

    private Settings Hidden(Settings its) => Hidden(its, Hides());
    private static Settings Hidden(Settings its, (bool Names, bool Emails) hides)
    {
        (its.HideNames, its.HideEmails) = (its.HideNames || hides.Names, its.HideEmails || hides.Emails);
        return its;
    }

    public RestoreOffer LookAtUndo()
    {
        if (ReadOwn<Before>(UndoFile) is not { IsDone: true } before) throw new GraftException("There is nothing to undo any more.");
        var settings = Hidden(SettingsNow(out var isDamaged));
        var accounts = before.Accounts is { } saved ? BackupFile.Of(saved, isOwn: true).Accounts : null;
        // Throws when the list isn't good enough to change.
        if (accounts is not null) store.ForBackup();
        return new(new(before.At, [], null), before.Settings is { } was ? SettingsBackup.Changes(settings, SettingsBackup.PutBack(was, settings)) : [], accounts is null ? null : store.LookAtRestore(accounts, isUndo: true, CameWith(before, accounts), before.Damaged))
            { HasDamagedSettings = isDamaged && before.Settings is not null, AccountsStay = accounts is null && before.Ids is { Count: > 0 } };
    }

    /// The ids of the accounts that weren't here before the restore.
    private static HashSet<string> CameWith(Before before, IReadOnlyList<BackupAccount> accounts) => before.Ids.Except(accounts.Select(a => a.Id)).ToHashSet();

    private IReadOnlyList<Account> AccountsNow() { try { return store.All(); } catch (DamagedException) { return []; } }

    public IReadOnlyList<SettingChange> LookAtReset() => Hidden(SettingsNow(out _)) is var its ? SettingsBackup.Changes(its, SettingsBackup.Reset(its)) : [];

    public void Prepare(NextKind kind, Backup? backup = null, bool settings = true, bool accounts = true) => Prepare(kind, backup, settings, accounts, null);

    private void Prepare(NextKind kind, Backup? backup, bool settings, bool accounts, IReadOnlyDictionary<string, IReadOnlyList<string>>? seen) =>
        WriteOwn(NextFile, new Next(Guid.NewGuid().ToString("N"), kind, settings, accounts && backup?.Accounts is not null, backup is null ? null : BackupFile.ToJson(backup), kind == NextKind.Reset || kind == NextKind.Undo && Undo()?.Kind == NextKind.Reset) { Seen = seen, HidesNames = Hides().Names, HidesEmails = Hides().Emails });

    public EraseLook LookAtErase()
    {
        var look = LookToErase(store);
        return look with { Blocks = [.. look.Blocks, .. StuckOutside().Select(w => new EraseBlock(null, w))] };
    }

    public void EraseAccounts(EraseLook look, Action<int> begins, CancellationToken stop)
    {
        var (accounts, isOutside) = (look.Accounts, false);
        EraseWork? work = null;
        try
        {
            // What was seen before the question can be over by now. This changes nothing, so nobody waits for it when OmniGraft closes.
            var now = Task.Run(() => { SendReadersAway(); return LookAtErase(); }).WaitAsync(stop).GetAwaiter().GetResult();
            if (now.Blocks is [var first, ..]) throw new GraftException(first.Account is null ? first.Why : $"{HiddenNames.FullName(first.Account)}: {first.Why}");
            if (now.Accounts.Any(n => !accounts.Any(a => a.Provider == n.Provider && a.Created == n.Created && a.DataDir == n.DataDir)) || now.Left.Except(look.Left, StringComparer.OrdinalIgnoreCase).Any())
                throw new GraftException("An account was added or removed meanwhile. Try again.");
            work = Begin(store, accounts.Count, look.Left.Count);
            for (var i = 0; i < accounts.Count; i++)
            {
                stop.ThrowIfCancellationRequested();
                begins(i);
                try { work.One(accounts[i]); }
                catch (BinLostException) { throw; }
                catch (GraftException e) { throw new GraftException($"{HiddenNames.FullName(accounts[i])}: {e.Message}"); }
            }
            begins(accounts.Count);
            if (store.Saved().Count > 0) throw new GraftException("An account was added meanwhile. Try again.");
            foreach (var folder in look.Left) { stop.ThrowIfCancellationRequested(); work.Left(folder); }
            stop.ThrowIfCancellationRequested();
            // Only now, as an account that stays would go on without them.
            TakeOutside();
            isOutside = true;
            Prepare(NextKind.Erase, null, true, true, work.Seen);
            work.Over();
        }
        // Its note stays, and the next start says what went.
        catch (OperationCanceledException) { LetReadersBack(); throw new GraftException($"It was stopped, as OmniGraft is closing. {Tail()}"); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            work?.Over();
            LetReadersBack();
            throw new GraftException($"{Problem.Describe(e, "Not everything could be erased.")} {Tail()}");
        }

        string Tail() => work is null || work.GoneAccounts + work.GoneFolders == 0 && !isOutside ? "Nothing was erased."
            : work.GoneAccounts < accounts.Count ? $"{work.GoneAccounts} of {accounts.Count} accounts went before that, into the Recycle Bin. The others and OmniGraft’s own files stay."
            : $"The folders of accounts that went before that are in the Recycle Bin. OmniGraft’s own files stay{(isOutside ? ", but its entries in Claude Code, Codex and Windows are gone" : "")}.";
    }

    /// The first thing a start does, before any setting is read. Null when there was nothing to do.
    public StartResult? Start()
    {
        var cut = CutOff();
        var result = DoNext() ?? cut;
        // Nothing is left to look at.
        if (result is { Kind: NextKind.Erase, Failed: false }) return result;
        string? found;
        try { found = LookForDamage(); }
        // It would stop every start.
        catch (Exception e) when (e is not OutOfMemoryException) { return result; }
        return found is null ? result : result is null ? new(NextKind.Restore, true, found) : result with { Says = () => $"{result.Text} {found}" };
    }

    /// Erasing that ended half way because OmniGraft did. The accounts that are left stay: nothing goes without a new question.
    private StartResult? CutOff()
    {
        // Then the accounts had all gone, and only what was agreed to is left to do.
        if (Quietly<Next>(NextFile) is { Kind: NextKind.Erase }) { EraseWork.Forget(store); return null; }
        try
        {
            if (EraseWork.Mend(store) is not { } cut) return null;
            // Written anew each time, as it has a name in it.
            Func<string> renamed = cut.Renamed is { } its ? () => $" There is a new account of the same name by now, so it is called {HiddenNames.FullName(its)}." : () => "";
            if (cut.WasOver) return new(NextKind.Erase, cut.Problem is not null, () => (cut.Problem ?? "What couldn’t be erased last time is back in its place.") + renamed());
            var folders = cut.Folders == 0 ? "" : $"{(cut.Accounts > 0 ? " and " : "")}{cut.GoneFolders} of {(cut.Folders == 1 ? "1 folder" : $"{cut.Folders} folders")} of removed accounts";
            var went = cut.GoneAccounts + cut.GoneFolders == 0 ? "Nothing was erased." : $"{(cut.Accounts > 0 ? $"{cut.GoneAccounts} of {Accounts(cut.Accounts)}" : "")}{folders} went into the Recycle Bin. The rest and OmniGraft’s own files stay.";
            return new(NextKind.Erase, true, () => $"OmniGraft was closed while it erased. {(cut is { Accounts: 0, Folders: 0, Problem: not null } ? "" : went + " ")}{(cut.Problem is { } why ? why + " " : "")}{(cut.Renamed is null ? "" : $"The account in hand is back.{renamed()} ")}To go on, choose Erase again.");
        }
        // It would stop every start.
        catch (Exception e) when (e is not OutOfMemoryException) { return new(NextKind.Erase, true, Problem.Describe(e, "OmniGraft was closed while it erased, and can’t tell what went.")); }
    }

    private StartResult? DoNext()
    {
        if (!File.Exists(NextFile)) return null;
        Next? next = null;
        try
        {
            next = ReadOwn<Next>(NextFile);
            Func<string> says = next switch
            {
                null or { Kind: NextKind.Restore, Backup: null } => throw new GraftException("What was to be done at this start can’t be read, so nothing was changed."),
                { Kind: NextKind.Erase } => Always(Erased(next.Seen)),
                { Kind: NextKind.Undo } => Always(Undone(next)),
                _ => Applied(next),
            };
            File.Delete(NextFile);
            // Only while nothing else is in it.
            if (next.Kind == NextKind.Erase) try { Directory.Delete(Folder); } catch (IOException) { }
            return new(next.Kind, false, says) { IsOfReset = next.IsOfReset };
        }
        // Whatever it is: nothing else has started yet, and it would stop every start from now on.
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // What was done until then can be undone. Without knowing what was to be done, it is whatever isn't finished.
            if (Quietly<Before>(UndoFile) is { IsDone: false } part && (next is null || part.Id == next.Id)) try { WriteOwn(UndoFile, part with { IsDone = true }); } catch (GraftException) { }
            // Never again at each start.
            try { File.Delete(NextFile); } catch (Exception again) when (again is IOException or UnauthorizedAccessException) { }
            return new(next?.Kind ?? NextKind.Restore, true, Problem.Describe(e, "This couldn’t be done.")) { IsOfReset = next?.IsOfReset == true };
        }
    }

    private static Func<string> Always(string text) => () => text;

    private Func<string> Applied(Next next)
    {
        var backup = next.Backup is { } its ? BackupFile.Of(its) : null;
        Before? before = null;
        // A damaged one is about an earlier restore, or can't be used either way. One that only can't be opened now stops this, as it may be about this one.
        try { before = ReadOwn<Before>(UndoFile); } catch (DamagedException) { }
        // Only the first time. After it was cut off, a part of it is done already.
        if (before is null || before.Id != next.Id)
        {
            Backup? was = null;
            // Without a list that can be read there is nothing to put back.
            if (next.Accounts && store.ForUndo(backup!.Accounts!) is { } list) was = new(now(), [], list);
            var plan = next.Accounts ? store.LookAtRestore(backup!.Accounts!) : null;
            var isDamaged = false;
            if (next.Settings) SettingsNow(out isDamaged);
            var text = next.Settings && !isDamaged ? Settings.WithoutPassword(Files.ReadIfThere(Settings.PathIn(store.Root))) : null;
            before = new(next.Id, next.Kind, now(), false, next.Settings && !isDamaged ? text ?? "{}" : null,
                was is null ? null : BackupFile.ToOwnJson(was), next.Accounts ? [.. backup!.Accounts!.Where(a => !a.IsDefault).Select(a => a.Id)] : [])
            {
                Damaged = [.. plan?.Damaged ?? [], .. isDamaged ? [SettingsName] : Array.Empty<string>()],
                Added = plan?.Lines.Count(l => l.Kind == RestoreKind.New) ?? 0, Paused = plan?.Lines.Count(l => l is { ComesPaused: true, Kind: RestoreKind.Back }) ?? 0, Found = plan?.Lines.Count(l => l.Kind == RestoreKind.Found) ?? 0,
            };
            WriteOwn(UndoFile, before);
        }
        var synced = "";
        IReadOnlyList<RestoreLine> lines = next.Accounts ? store.Restore(backup!.Accounts!) : [];
        if (next.Settings)
        {
            var old = Hidden(SettingsToChange(), (next.HidesNames, next.HidesEmails));
            synced = new SyncFiles(store).Stop();
            (next.Kind == NextKind.Reset ? SettingsBackup.Reset(old) : SettingsBackup.Restored(old, backup!.Settings, store.All(), IdsIn(backup))).Save(store.Root);
        }
        WriteOwn(UndoFile, before with { IsDone = true, At = now() });
        // A reset repairs nothing.
        if (next.Kind == NextKind.Restore) Mended(next);
        var damaged = before.Damaged is { Count: > 0 } files ? $" {Names(files)} damaged. {(files.Count == 1 ? "It is" : "They are")} kept with “damaged” in the name." : "";
        if (next.Kind == NextKind.Reset) return Always("The settings are as they were at the beginning." + damaged + synced);
        var (all, own) = (lines.Count(l => !l.IsDefault && l.Kind != RestoreKind.LeftOut), lines.Count(l => l is { IsDefault: true, Kind: RestoreKind.Changed }));
        var who = all > 0 ? Accounts(all) : own == 1 ? "the app’s own account" : own > 1 ? "the apps’ own accounts" : "the accounts";
        var what = (next.Settings, next.Accounts) switch { (true, true) => $"The settings and {who} were", (true, _) => "The settings were", _ => $"{Wording.Capital(who)} {(all == 1 || all == 0 && own == 1 ? "was" : "were")}" };
        var found = before.Found == 0 ? "" : $" {Accounts(before.Found)} here {(before.Found == 1 ? "isn’t" : "aren’t")} in the backup, and {(before.Found == 1 ? "is listed under the name of its folder" : "are listed under the names of their folders")}, paused.";
        var stays = next.Accounts && before.Accounts is null ? $" {(next.Settings && before.Settings is not null ? "The accounts" : "The restore")} can’t be undone, as there was no good list before." : "";
        return () => $"{what} restored from the backup of {Wording.At(backup!.Made, now())}.{(before.Added > 0 ? $" {before.Added} of them {(before.Added == 1 ? "needs" : "need")} a sign-in." : "")}"
            + (before.Paused > 0 ? $" {before.Paused} of them came back paused, as {(before.Paused == 1 ? "its sign-in" : "their sign-ins")} may be in use on another PC by now." : "") + found + damaged + stays + synced;
    }

    /// What was found damaged was restored, so the backup from before it is one like any other again.
    private void Mended(Next next)
    {
        if (next.Accounts) store.ForgetLostList();
        if (Found() is not { } found) return;
        var left = found.Files.Where(f => f == SettingsName ? !next.Settings : !next.Accounts).ToList();
        if (left.Count > 0) WriteOwn(FoundFile, found with { Files = left, Unsaid = found.Unsaid?.Intersect(left).ToList() }); else File.Delete(FoundFile);
    }

    private static string Accounts(int count) => count == 1 ? "1 account" : $"{count} accounts";

    private string Undone(Next next)
    {
        // Cut off after its last step.
        if (ReadOwn<Before>(UndoFile) is not { } before) return "It is as it was before.";
        var (open, synced) = (0, "");
        // Before anything is changed.
        SettingsNow(out _);
        if (before.Accounts is { } saved && BackupFile.Of(saved, isOwn: true).Accounts is { } accounts)
        {
            store.ForBackup();
            open = store.TakeBack(CameWith(before, accounts));
            store.Restore(accounts, isUndo: true, before.Damaged);
        }
        if (before.Settings is { } settings)
        {
            synced = new SyncFiles(store).Stop();
            SettingsBackup.PutBack(settings, Hidden(SettingsToChange(), (next.HidesNames, next.HidesEmails))).Save(store.Root);
        }
        File.Delete(UndoFile);
        return (before.Kind == NextKind.Reset ? "Your settings are back." : "The restore is undone.") + (before is { Accounts: null, Ids.Count: > 0 } ? " The accounts stay, as there was no good list before." : "") + (open > 0 ? $" {Wording.Capital(Accounts(open))} stayed in the list, as {(open == 1 ? "it is" : "they are")} open." : "") + synced;
    }

    private string Erased(IReadOnlyDictionary<string, IReadOnlyList<string>>? seen)
    {
        var stays = EraseRest(store, seen);
        return "Everything OmniGraft had stored is in the Recycle Bin. The folder of an account has a number behind its name there, such as work.1. Empty the bin to delete all of it for good." + (stays.Count > 0 ? $" {(stays.Count == 1 ? "1 item" : $"{stays.Count} items")} in its folder {(stays.Count == 1 ? "isn’t" : "aren’t")} from OmniGraft and {(stays.Count == 1 ? "stays" : "stay")}." : "");
    }

    /// Null only when it isn't there.
    private static T? ReadOwn<T>(string file) where T : class
    {
        try { return File.Exists(file) && Files.ReadIfThere(file) is { } text ? JsonSerializer.Deserialize<T>(text) ?? throw new JsonException() : null; }
        catch (Exception e) when (e is JsonException or ArgumentException) { throw new DamagedException("OmniGraft’s own note about this is damaged, so nothing was changed.", Path.GetFileName(file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException("OmniGraft’s own note about this can’t be opened now. Another program may be using it."); }
    }

    /// Where nothing depends on it.
    private static T? Quietly<T>(string file) where T : class { try { return ReadOwn<T>(file); } catch (GraftException) { return null; } }

    private static void WriteOwn<T>(string file, T its)
    {
        try { Files.WriteAtomic(file, JsonSerializer.Serialize(its)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException($"This couldn’t be noted down for the next start, so nothing was changed. {e.Message}"); }
    }
}
