using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>What a restore does with one account of a backup.</summary>
public enum RestoreKind
{
    /// Nothing, as it is here just so.
    Same,
    /// Puts back what the person made of it.
    Changed,
    /// Lists it again, with the folder that is still here.
    Back,
    /// Adds it with an empty folder, so it needs a sign-in.
    New,
    /// Came with the restore that is undone, and leaves the list.
    Leaves,
    /// Its folder belongs to another tool, so it can't be added from a backup.
    LeftOut,
    /// Isn't in the backup, and the list that named it is damaged. It is listed again under the name of its folder.
    Found,
}

/// <summary>One account of a backup, and what of it changes.</summary>
public sealed record RestoreLine(Provider App, string Name, RestoreKind Kind, IReadOnlyList<string> Changes)
{
    public bool IsDefault { get; init; }
    /// It comes back with a login that may be in use on another PC by now, which a check here could end.
    public bool ComesPaused { get; init; }
    /// The name its folder has now, when it was put back from the Recycle Bin and gets its own name again.
    public string? CalledNow { get; init; }
}

/// <summary>Kept counts the accounts that aren't in the backup and stay. Damaged names the files that are set aside.</summary>
public sealed record RestorePlan(IReadOnlyList<RestoreLine> Lines, int Kept, IReadOnlyList<string> Damaged)
{
    public bool ChangesOrder { get; init; }
    /// Without a list that can be read, there is nothing to go back to.
    public bool CanUndo { get; init; } = true;
    /// Then a restore begins a new one, also when it brings no account.
    public bool IsListMissing { get; init; }
    /// The list as it will be. The folder of one that is added is only a guess.
    public IReadOnlyList<Account> After { get; init; } = [];
}

/// <summary>The accounts for a backup, and back from one. An account that is here is never taken away, nor is a folder or a sign-in.</summary>
public sealed partial class AccountStore
{
    private sealed record Step(BackupAccount Saved, Account? Here, Account? After, string? Folder, RestoreKind Kind);

    /// What the list is made of, each with a check that throws when its text is wrong.
    private static readonly (string File, Action<string> Check)[] Parts =
        [(ListName, t => ListIn(t, false)), (NewerApps.Accounts, t => ListIn(t, true)), (DefaultsName, t => DefaultsIn(t)), (NewerApps.Defaults, t => DefaultsIn(t)), ("tags.json", AccountTags.Check), ("marks.json", AccountMarks.Check)];

    /// The parts of the list that were read, and in which something is wrong. Throws for one that can't be opened now, as nobody knows what is in it.
    public IReadOnlyList<string> Damaged() => [.. Parts.Where(p => IsDamaged(p.File, p.Check)).Select(p => p.File)];

    private bool IsDamaged(string file, Action<string> check)
    {
        try
        {
            if (Files.ReadIfThere(Path.Combine(Root, file), new UTF8Encoding(false, throwOnInvalidBytes: true)) is { } text) check(text);
            return false;
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException) { return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"{Path.Combine(Root, file)} can’t be opened now, so nothing was changed. Another program may be using it. Try again in a moment.")); }
    }

    /// Throws when any part of the list can't be read or is missing, so that no backup is made of a poorer one.
    public IReadOnlyList<BackupAccount> ForBackup()
    {
        if (Damaged() is { Count: > 0 } damaged) throw new DamagedException(Wording(damaged), damaged);
        if (HasLostList) throw new DamagedException(Phrase.Of("The list of accounts is missing, though there are folders of accounts."), [.. new[] { false, true }.Where(IsListLost).Select(n => NewerApps.FileFor(ListName, n))]);
        var saved = Saved();
        return [.. UsualForBackup(_ => false), .. saved.Select(For)];
    }

    /// The apps' own accounts. For somebody who has nothing of NewerApps those aren't named, so that a backup is as it always was.
    private IEnumerable<BackupAccount> UsualForBackup(Func<Provider, bool> isNeeded)
    {
        var (defaults, hasNewer) = (Defaults(), File.Exists(ListFor(true)) || File.Exists(DefaultsFor(true)));
        return Enum.GetValues<Provider>().Select(p => defaults.GetValueOrDefault(p) ?? Account.Default(p))
            .Where(a => !NewerApps.Has(a.Provider) || hasNewer || a != Account.Default(a.Provider) || isNeeded(a.Provider)).Select(For);
    }

    private static string Wording(IReadOnlyList<string> files)
    {
        var its = files.Count == 1 ? files[0] : Phrase.Of($"{string.Join(Phrase.Comma, files.SkipLast(1))} and {files[^1]}");
        return Phrase.Count(files.Count, $"{its} is damaged.", $"{its} are damaged.", "several files");
    }

    private bool HasFolders() => HasFolders(false) || HasFolders(true);

    private bool HasFolders(bool isNewer)
    {
        try { return Enum.GetValues<Provider>().Where(p => NewerApps.Has(p) == isNewer).Select(p => Path.Combine(Profiles, Providers.Key(p))).Any(p => Directory.Exists(p) && Directory.EnumerateDirectories(p).Any()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    private BackupAccount For(Account account) => new()
    {
        App = account.Provider, Id = account.IsDefault ? Account.DefaultName : AccountFile.IdOf(account), Name = account.Name, Created = account.Created,
        Folder = OwnFolderOf(account) is { } own && !account.Imported && IsFolderName(Path.GetFileName(own)) ? Path.GetFileName(own) : null, IsElsewhere = account.Imported || account.LimitsOnly, IsFromFile = AccountFile.IsFromFile(account),
        NameFromEmail = account.NameFromEmail, Group = account.Group, MoreTags = account.MoreTags, Note = account.Note, Initials = account.Initials, Colour = account.Colour,
        Paused = account.Paused, ReadFrom = account.ReadFrom,
    };

    /// The one below profiles that OmniGraft made for an account, or null.
    internal string? OwnFolderOf(Account account) => !account.IsDefault && !account.LimitsOnly && !account.IsPersonsFolder && Path.GetDirectoryName(Files.Full(account.HomeDir!)) is { } folder
        && Files.Same(Path.GetDirectoryName(folder) ?? "", Path.Combine(Profiles, Providers.Key(account.Provider))) ? folder : null;

    /// Changes nothing. A list that is damaged counts as an empty one, which a restore sets aside.
    /// <param name="isUndo">See Restore.</param>
    /// <param name="leaves">The ids of those that TakeBack takes off the list.</param>
    /// <param name="unread">The files that were damaged when what is undone was done.</param>
    public RestorePlan LookAtRestore(IReadOnlyList<BackupAccount> saved, bool isUndo = false, IReadOnlySet<string>? leaves = null, IReadOnlyList<string>? unread = null) => Alone(() =>
    {
        var damaged = Damaged();
        var isLost = IsLost(false, damaged) || IsLost(true, damaged);
        var found = Unclaimed(saved, damaged);
        IReadOnlyList<Account> list = [.. new[] { false, true }.Where(n => !IsLost(n, damaged)).SelectMany(SavedIn), .. found];
        var gone = list.Where(a => leaves?.Contains(AccountFile.IdOf(a)) == true).ToList();
        list = [.. list.Except(gone)];
        var steps = Plan(list, KeepNow(list, saved, unread), isUndo);
        var here = steps.Where(s => s is { Here: not null, Saved.IsDefault: false }).Select(s => list.ToList().IndexOf(s.Here!)).ToList();
        return new RestorePlan([.. steps.Select(LineOf), .. found.Select(a => new RestoreLine(a.Provider, a.Name, RestoreKind.Found, []) { ComesPaused = true }), .. gone.Select(a => new RestoreLine(a.Provider, a.Name, RestoreKind.Leaves, []))],
            list.Except(found).Count(a => !steps.Any(s => s.Here == a)), damaged)
        {
            ChangesOrder = !here.SequenceEqual(here.Order()), IsListMissing = IsListMissing, CanUndo = !isLost || !HasLostList && !damaged.Intersect(NewerApps.Both(ListName)).Any(),
            After = [.. list.Select(a => steps.FirstOrDefault(s => s.Here == a)?.After ?? a), .. steps.Where(s => s is { Here: null, After: not null })
                .Select(s => s.Kind == RestoreKind.New ? s.After! with { DataDir = Path.Combine(Profiles, Providers.Key(s.Saved.App), s.After!.Name, "data") } : s.After!)],
        };
    });

    private static RestoreLine LineOf(Step step) => new(step.Saved.App, step.After?.Name ?? step.Saved.Name, step.Kind, step.Kind == RestoreKind.Changed ? Changes(step.Here!, step.After!) : [])
        { IsDefault = step.Saved.IsDefault, ComesPaused = step is { Kind: RestoreKind.Back, After.Paused: true },
            CalledNow = step is { Kind: RestoreKind.Back, Folder: { } folder } && Path.GetFileName(folder) is var name && name != WithoutNumber(name) ? name : null };

    private static List<string> Changes(Account a, Account b) => [.. new (string What, bool IsOther)[]
    {
        (Phrase.Of("name", "what changes of an account"), a.Name != b.Name), (Phrase.Of("tags", "what changes of an account"), !a.Tags.SequenceEqual(b.Tags)), (Phrase.Of("note", "what changes of an account"), a.Note != b.Note),
        (Phrase.Of("initials", "what changes of an account"), a.Initials != b.Initials), (Phrase.Of("colour", "what changes of an account"), a.Colour != b.Colour),
        (Phrase.Of("pause", "what changes of an account"), a.Paused != b.Paused), (Phrase.Of("sign-in for limits", "what changes of an account"), LimitSource.Known(a.ReadFrom) != LimitSource.Known(b.ReadFrom)),
    }.Where(c => c.IsOther).Select(c => c.What)];

    private List<Step> Plan(IReadOnlyList<Account> list, IReadOnlyList<BackupAccount> saved, bool isUndo)
    {
        var defaults = Defaults();
        var here = saved.Where(s => !s.IsDefault).ToDictionary(s => s, s => list.FirstOrDefault(a => a.Provider == s.App && AccountFile.IdOf(a) == s.Id));
        var taken = list.Where(a => !here.ContainsValue(a)).Select(a => (a.Provider, a.Name.ToUpperInvariant())).ToHashSet();
        List<string> left;
        // Without knowing for certain that nobody uses a folder, none is taken up again.
        try { left = LeftOf(list); } catch (GraftException) { left = []; }
        var (steps, takenBack) = (new List<Step>(), TakenBack());
        foreach (var its in saved)
        {
            if (its.IsDefault)
            {
                var own = defaults.GetValueOrDefault(its.App) ?? Account.Default(its.App);
                Add(own, own, null, RestoreKind.Changed);
                continue;
            }
            var known = here[its];
            // The person removed it since, or its list is another one by now.
            if (known is null && isUndo) continue;
            var folder = known is null && !its.IsElsewhere ? left.FirstOrDefault(f => IsFolderOf(f, its, takenBack)) : null;
            var before = folder is null ? null : takenBack.FirstOrDefault(t => t.Id == its.Id)?.Account;
            if (known is null && its.IsElsewhere) { steps.Add(new(its, null, null, null, RestoreKind.LeftOut)); continue; }
            var name = its.Name;
            for (var n = 2; !taken.Add((its.App, name.ToUpperInvariant())); n++) name = $"{(its.Name.Length > 36 ? its.Name[..36] : its.Name)}-{n}";
            // A new one gets its folder when it is made.
            var place = folder is null ? null : PlaceFor(folder);
            var start = known ?? new Account
            {
                // Under another name, only this still tells that it is the same one.
                Provider = its.App, Name = name, Created = before?.Created ?? its.Created, Source = before is not null ? before.Source : its.IsFromFile || folder is null || !Path.GetFileName(place)!.Equals(its.Folder, StringComparison.OrdinalIgnoreCase) ? AccountFile.SourceOf(its.Id) : null,
                DataDir = Path.Combine(place ?? "", "data"), HomeDir = Path.Combine(place ?? "", "home"),
            };
            Add(known, start with { Name = name, NameFromEmail = name == start.Name && known is not null ? start.NameFromEmail : its.NameFromEmail }, folder, known is not null ? RestoreKind.Changed : folder is not null ? RestoreKind.Back : RestoreKind.New);

            void Add(Account? was, Account start, string? folder, RestoreKind kind)
            {
                var after = start with
                {
                    Group = Kept(was?.Group, its.Group), MoreTags = Kept(was?.MoreTags, its.MoreTags), Note = Kept(was?.Note, its.Note), Initials = its.Initials, Colour = its.Colour, ReadFrom = its.ReadFrom,
                    // A login that was moved to another PC pauses its account here, and a check could end it there. So nothing here ends a pause, and one that comes back with a login begins with it.
                    Paused = its.Paused || was?.Paused == true || kind == RestoreKind.Back && SignIn.Read(start with { DataDir = Path.Combine(folder!, "data"), HomeDir = Path.Combine(folder!, "home") }).SignedIn != false,
                };
                steps.Add(new(its, was, after, folder, kind == RestoreKind.Changed && Changes(was!, after).Count == 0 ? RestoreKind.Same : kind));
                // A backup is read without characters that nobody sees. A text that differs only in them stays as it is.
                string? Kept(string? now, string? then) => !isUndo && now is not null && then == string.Join('\n', now.Split('\n').Select(l => Tidy(AccountFile.Plain(l), int.MaxValue))) ? now : then;
            }
        }
        return steps;
    }

    /// Of just this account, and not of another one that had the same name. Its folder was made in the moment of its date, which copying it here from elsewhere would change.
    /// One that was in the Recycle Bin is called work.1 instead of work.
    private static bool IsFolderOf(string folder, BackupAccount its, IReadOnlyList<Taken> takenBack)
    {
        // Made here by a restore that was undone, so the backup doesn't know its folder.
        if (takenBack.Any(t => t.Id == its.Id && t.Account.Provider == its.App && Files.Same(t.Account.HomeDir!, Path.Combine(folder, "home")))) return true;
        if (its.Folder is not { } word) return false;
        var name = Path.GetFileName(folder);
        if (!name.Equals(word, StringComparison.OrdinalIgnoreCase) && !WithoutNumber(name).Equals(word, StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(Path.GetDirectoryName(folder))!.Equals(Providers.Key(its.App), StringComparison.OrdinalIgnoreCase)) return false;
        if (!Directory.Exists(Path.Combine(folder, "home")) || (Directory.GetCreationTimeUtc(folder) - its.Created.UtcDateTime).Duration() > TimeSpan.FromMinutes(1)) return false;
        return its.IsFromFile || AccountFile.IdOf(new() { Provider = its.App, Name = its.Name, Created = its.Created, DataDir = Path.Combine(Path.GetDirectoryName(folder)!, word, "data") }) == its.Id;
    }

    /// Puts back what the backup says. It can be done again after it was cut off, and then only does the rest.
    /// <param name="isUndo">Only changes the accounts that are here, and brings none back.</param>
    /// <param name="unread">See LookAtRestore.</param>
    public IReadOnlyList<RestoreLine> Restore(IReadOnlyList<BackupAccount> saved, bool isUndo = false, IReadOnlyList<string>? unread = null)
    {
        MendList(saved);
        var lines = new List<RestoreLine>();
        List<Step> steps = [];
        Locked(list =>
        {
            steps = Plan(list, KeepNow(list, saved, unread), isUndo);
            var made = new Dictionary<Step, (Account Account, int At)>();
            // Those that are here first, as one can have the name that a new one gets.
            foreach (var step in steps.Where(s => !s.Saved.IsDefault && s.After is not null).OrderBy(s => s.Here is null).ThenBy(s => s.Kind == RestoreKind.New))
            {
                var account = step.After!;
                if (step.Kind == RestoreKind.New)
                {
                    var its = Make(list, account.Provider, account.Name, account.Source);
                    account = account with { DataDir = its.DataDir, HomeDir = its.HomeDir, Created = its.Created };
                }
                // The one it had before it was in the bin.
                else if (step is { Kind: RestoreKind.Back, Folder: { } folder } && Path.GetDirectoryName(account.HomeDir!) is { } place && !Files.Same(folder, place)) Files.Move(folder, place);
                var at = step.Here is { } was ? list.IndexOf(was) : list.Count;
                if (step.Here is null) list.Add(account); else list[at] = account;
                if (step.Here is { } old && old.Name != account.Name) { new ProjectFolders(this).Renamed(account); new PreferredAccounts(this).Renamed(account); }
                made[step] = (account, at);
            }
            // In the order of the backup, in the places these have. The others keep theirs.
            var all = steps.Where(made.ContainsKey).Select(s => made[s]).ToList();
            foreach (var (at, account) in all.Select(m => m.At).Order().Zip(all.Select(m => m.Account))) list[at] = account;
            return true;
        });
        foreach (var step in steps)
        {
            // Those of the apps are saved apart.
            if (step is { Saved.IsDefault: true, Kind: RestoreKind.Changed, After: { } own })
            {
                Describe(own.Provider, own.Name, own.Group, own.Note, own.Paused, own.ReadFrom, [.. own.Tags.Skip(own.Group is null ? 0 : 1)]);
                Mark(own.Provider, own.Name, own.Initials ?? "", own.Colour ?? "");
            }
            lines.Add(LineOf(step));
        }
        return lines;
    }

    /// Takes the accounts that a restore added off the list again, and forgets nothing of them, so that another restore brings all of it back. Their folders stay, unless they are still as
    /// empty as they were made and nothing was counted or chosen for them. Hands back how many are open and stay.
    public int TakeBack(IReadOnlySet<string> ids)
    {
        var open = 0;
        foreach (var account in Saved().Where(a => ids.Contains(AccountFile.IdOf(a))))
        {
            if (IsOpen(account)) { open++; continue; }
            var folder = OwnFolderOf(account);
            // Claude Code would go on calling us for an account that isn't here any more.
            HookFile.Leave(this, account);
            Alone(() => { NoteTaken(account); return true; });
            Unlist(account);
            if (folder is null || HasRecords(account)) continue;
            foreach (var one in new[] { account.DataDir!, account.HomeDir!, folder })
                try { if (Directory.Exists(one) && !Files.IsLink(one)) Directory.Delete(one, recursive: false); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return open;
    }

    /// The person may restore just because the list is damaged. What is wrong stays, under another name.
    private void MendList(IReadOnlyList<BackupAccount> saved) => Alone(() =>
    {
        var damaged = Damaged();
        var found = Unclaimed(saved, damaged);
        var lost = new[] { false, true }.Where(n => IsLost(n, damaged)).ToList();
        foreach (var file in damaged) SetAsideDamaged(Path.Combine(Root, file));
        // Nobody replaces it while the gate is held, so it is really missing.
        foreach (var isNewer in lost) Files.WriteAtomic(ListFor(isNewer), JsonSerializer.Serialize(found.Where(a => NewerApps.Has(a.Provider) == isNewer), Json));
        return true;
    });

    /// As “name.damaged.json” beside the one that takes its place.
    /// <param name="stays">Whether the file stays too. The same one is kept only once.</param>
    public static void SetAsideDamaged(string file, bool stays = false)
    {
        var start = Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file) + ".damaged");
        var aside = start + ".json";
        var its = Files.Retry(() => File.ReadAllBytes(file));
        var isKept = false;
        for (var n = 2; Path.Exists(aside) && !(isKept = File.Exists(aside) && Files.Retry(() => File.ReadAllBytes(aside)).AsSpan().SequenceEqual(its)); n++) aside = $"{start}-{n}.json";
        Files.Retry(() =>
        {
            if (stays && !isKept) File.Copy(file, aside);
            else if (!stays) File.Move(file, aside, overwrite: isKept);
            return true;
        });
    }

    /// Takes an account off the list and forgets nothing else, as the rest goes into the Recycle Bin with OmniGraft's own files. Hands back where it was.
    internal int Unlist(Account account) => Locked(list =>
    {
        var at = list.FindIndex(a => IsSame(a, account));
        if (at < 0) throw new GraftException(Phrase.Of($"'{account.Name}' was changed or removed meanwhile."));
        list.RemoveAt(at);
        return at;
    });

    /// Copies of the list and what belongs to it, for the Recycle Bin: each account that is erased leaves the real ones.
    internal void KeepList(DateTimeOffset now)
    {
        foreach (var (file, _) in Parts.Where(p => File.Exists(Path.Combine(Root, p.File))))
            Files.WriteAtomic(Path.Combine(Root, Erase.Backups, $"{Path.GetFileNameWithoutExtension(file)} before erasing {now.UtcDateTime:yyyyMMdd-HHmmss}.json"), Files.Retry(() => File.ReadAllBytes(Path.Combine(Root, file))));
    }

    /// Where it was, after its folder couldn't be erased. Under another name when a new account has its own by now.
    /// <param name="was">Where its data was, when its folder has another name by now.</param>
    internal Account PutBack(Account account, int at, string? was = null) => Locked(list =>
    {
        var name = account.Name;
        for (var n = 2; list.Any(a => a.Provider == account.Provider && Named(a, name)); n++) name = $"{(account.Name.Length > 36 ? account.Name[..36] : account.Name)}-{n}";
        var its = name == account.Name ? account : account with { Name = name, NameFromEmail = false };
        list.Insert(Math.Clamp(at, 0, list.Count), its);
        if (its.Name != account.Name || was is not null) { new ProjectFolders(this).Renamed(its, was); new PreferredAccounts(this).Renamed(its, was); }
        if (was is not null) new ShortCommands(this).Follow(its, was);
        return its;
    });
}
