using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>The saved accounts, in accounts.json under the OmniGraft folder. Those of NewerApps are in a file beside it, and so are the notes about the apps' own accounts.</summary>
public sealed partial class AccountStore(string root)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string DefaultRoot =>
        Environment.GetEnvironmentVariable("OMNIGRAFT_HOME") is { Length: > 0 } custom
            ? custom
            : UsualRoot;
    /// Where nobody else puts anything.
    internal static string UsualRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".omnigraft");

    public string Root { get; } = Files.Full(root);
    /// Which commands run now. Tests say it.
    internal Func<IReadOnlyList<RunningCommands.Entry>> CommandsNow { get; init; } = RunningCommands.Now;
    private const string ListName = "accounts.json", DefaultsName = "defaults.json";
    /// Where those of an app that came later are.
    public const string NewerListName = NewerApps.Accounts, NewerDefaultsName = NewerApps.Defaults;
    public static bool IsNewer(Provider app) => NewerApps.Has(app);
    private string ListFile => ListFor(false);
    private string ListFor(bool isNewer) => Path.Combine(Root, NewerApps.FileFor(ListName, isNewer));
    // Kept apart, because the list holds only accounts with folders of their own.
    private string DefaultsFor(bool isNewer) => Path.Combine(Root, NewerApps.FileFor(DefaultsName, isNewer));
    private string Profiles => Path.Combine(Root, "profiles");

    public IReadOnlyList<Account> Saved() => [.. SavedIn(false), .. SavedIn(true)];

    private IReadOnlyList<Account> SavedIn(bool isNewer)
    {
        var file = ListFor(isNewer);
        try
        {
            // Strict, or a list saved in another encoding would quietly name different folders.
            return Files.ReadIfThere(file, new UTF8Encoding(false, throwOnInvalidBytes: true)) is { } text ? AccountMarks.AddTo(AccountTags.AddTo(ListIn(text, isNewer), Root), Root) : [];
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException) { throw new DamagedException(Phrase.Of($"{file} can't be read, so nothing was changed. Fix it or move it aside."), Path.GetFileName(file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"{file} can't be opened now, so nothing was changed. Another program may be using it. Try again in a moment.")); }
    }

    private static List<Account> ListIn(string text, bool isNewer) =>
        JsonSerializer.Deserialize<List<Account>>(text, Json) is { } list && list.All(a => IsUsable(a) && NewerApps.Has(a.Provider) == isNewer) ? list : throw new JsonException();

    /// Writes only what differs, so that a change to one app can't harm the other file. Without what was there before, all is written.
    private void WriteList(IReadOnlyList<Account>? before, IReadOnlyList<Account> list)
    {
        var written = new List<bool>();
        // One that is missing was lost, and is written anew, or it would be missing for ever. Only that of NewerApps comes with their first account.
        bool IsOther(bool isNewer) => Of(list, isNewer) is var now && (before is null || !now.SequenceEqual(Of(before, isNewer)) || !File.Exists(ListFor(isNewer))) && (!isNewer || now.Count > 0 || File.Exists(ListFor(true)) || HasFolders(true));
        try
        {
            foreach (var isNewer in new[] { true, false })
            {
                if (!IsOther(isNewer)) continue;
                Write(isNewer, list);
                written.Add(isNewer);
            }
        }
        catch (Exception e) when (before is not null && written.Count > 0 && e is IOException or UnauthorizedAccessException)
        {
            // Both or none.
            foreach (var isNewer in written) Write(isNewer, before!);
            throw;
        }

        static List<Account> Of(IReadOnlyList<Account> all, bool isNewer) => [.. all.Where(a => NewerApps.Has(a.Provider) == isNewer)];
        void Write(bool isNewer, IReadOnlyList<Account> all) => Files.WriteAtomic(ListFor(isNewer), JsonSerializer.Serialize(Of(all, isNewer), Json));
    }

    internal static bool IsUsable(Account? a) =>
        a is not null && Enum.IsDefined(a.Provider) && a.Name is not null && IsWord(a.Name) && !IsReserved(a.Name)
        && IsFullPath(a.DataDir) && IsFullPath(a.HomeDir);

    private static bool IsFullPath(string? path) =>
        path is not null && !path.Contains('\0') && Path.IsPathFullyQualified(path);

    /// Every account, with each app's own default first.
    public IReadOnlyList<Account> All()
    {
        var saved = Saved();
        var defaults = Defaults();
        return Enum.GetValues<Provider>()
            .SelectMany(p => saved.Where(a => a.Provider == p && !IsUsual(a) && !IsUsualByNow(a)).Prepend(defaults.GetValueOrDefault(p) ?? Account.Default(p))).ToList();
    }

    /// The usual Claude uses the folder by now, such as when CLAUDE_CONFIG_DIR was changed. Its sign-in would be read, and its chats counted, twice.
    private static bool IsUsual(Account account) => account.LimitsOnly && TokenPlaces.UserOf(account.HomeDir!, []) is not null;

    /// The tags, note, pause and chosen sign-in of each app's own account. Losing those must not hide the accounts themselves.
    private Dictionary<Provider, Account> Defaults()
    {
        // One that can't be read costs only the notes in it.
        IEnumerable<Account> In(bool isNewer)
        {
            List<Account?> saved;
            try { saved = Files.ReadIfThere(DefaultsFor(isNewer)) is { } text ? DefaultsIn(text) : []; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { saved = []; }
            return Enum.GetValues<Provider>().Where(p => NewerApps.Has(p) == isNewer).Select(p => saved.FirstOrDefault(a => a?.Provider == p) is { } a ? Noted(a) : Account.Default(p));
        }
        // One that only has further tags, as an older version took the first one away, is in the other file alone.
        return AccountMarks.AddTo(AccountTags.AddTo([.. In(false), .. In(true)], Root), Root).ToDictionary(a => a.Provider);
    }

    private static List<Account?> DefaultsIn(string text) => JsonSerializer.Deserialize<List<Account?>>(text, Json) ?? [];

    private static Account Noted(Account a) => Account.Default(a.Provider) with { Group = a.Group, Note = a.Note, Paused = a.Paused, ReadFrom = a.ReadFrom };

    /// Changes what the person noted about an account. Works for the default ones too. The group is the first tag.
    /// Null for more keeps the others, and null for both leaves all tags as they are saved now.
    public Account Describe(Provider provider, string name, string? group, string? note, bool paused, string? readFrom, IReadOnlyList<string>? more = null) => Edit(provider, name, a => a with
    {
        // One that is as it was isn't cut either.
        Group = group is null && more is null || group == a.Group ? a.Group : Tidy(group, 40), MoreTags = more is null ? a.MoreTags : AccountTags.Join(Tidy(group, 40), more), Note = Tidy(note, LongestNote), Paused = paused,
        ReadFrom = provider == Provider.Claude ? LimitSource.Known(readFrom) : null,
    });

    /// Changes what is noted about an account, from how it is saved now.
    private Account Edit(Provider provider, string name, Func<Account, Account> change) => Locked(list =>
    {
        if (name.Equals(Account.DefaultName, StringComparison.OrdinalIgnoreCase))
        {
            var file = DefaultsFor(NewerApps.Has(provider));
            // What is noted about its other apps would be written over unread. One that can't be opened now stops this.
            if (IsDamaged(Path.GetFileName(file), t => DefaultsIn(t))) SetAsideDamaged(file, stays: true);
            var defaults = Defaults();
            var before = defaults.GetValueOrDefault(provider) ?? Account.Default(provider);
            var described = defaults[provider] = change(before);
            SaveWithTags([before], [described], () =>
                Files.WriteAtomic(file, JsonSerializer.Serialize(defaults.Values.Where(a => NewerApps.Has(a.Provider) == NewerApps.Has(provider) && a with { MoreTags = null, Initials = null, Colour = null, Picture = null } != Account.Default(a.Provider)).ToList(), Json)));
            return described;
        }
        var index = IndexOf(list, provider, name);
        return list[index] = change(list[index]);
    });

    /// Changes what is on the square of an account. Works for the default ones too. Null leaves it, and "" is what it has without a choice. The picture is any file, of which a copy is made.
    public Account Mark(Provider provider, string name, string? initials, string? colour, string? picture = null) => Mark(provider, name, initials, colour, picture, null);

    private Account Mark(Provider provider, string name, string? initials, string? colour, string? picture, Account? meant)
    {
        if (picture is { Length: > 0 }) picture = AccountPictures.Take(Root, picture);
        string? had = null;
        var its = Locked(list =>
        {
            var isDefault = name.Equals(Account.DefaultName, StringComparison.OrdinalIgnoreCase);
            var before = isDefault ? Defaults().GetValueOrDefault(provider) ?? Account.Default(provider) : list[IndexOf(list, provider, name, meant)];
            had = before.Picture;
            var marked = before with
            {
                Initials = initials is null ? before.Initials : AccountMarks.Initials(initials), Colour = colour is null ? before.Colour : AccountMarks.Colour(colour),
                Picture = picture switch { null => before.Picture, "" => null, _ => picture },
            };
            if (isDefault) AccountMarks.Save([before], [marked], Root);
            // Saved with the list.
            else list[IndexOf(list, provider, name)] = marked;
            return marked;
        });
        if (had != its.Picture) AccountPictures.Tidy(Root, had, All());
        return its;
    }

    internal static string? Tidy(string? text, int longest) => ChatNote.Tidy(text ?? "", longest) is { Length: > 0 } tidy ? tidy : null;

    /// The tags of an account as they are saved now. Throws when they can't be read, which All only leaves out.
    public IReadOnlyList<string> TagsOf(Account account) =>
        AccountTags.Of(All().FirstOrDefault(a => a.Provider == account.Provider && a.Created == account.Created && (a.IsDefault ? account.IsDefault : !account.IsDefault && Files.Same(a.DataDir!, account.DataDir!))) ?? account, Root);

    /// What is saved beside the list. Hands back what undoes both.
    private Action? SaveBeside(IReadOnlyList<Account> before, IReadOnlyList<Account> after)
    {
        var tagsBack = AccountTags.Save(before, after, Root);
        try { return tagsBack + AccountMarks.Save(before, after, Root); }
        catch { tagsBack?.Invoke(); throw; }
    }

    /// Tags are in two files. When the second one can't be written, the first one is put back, or a tag that moves between them would be lost.
    private void SaveWithTags(IReadOnlyList<Account> before, IReadOnlyList<Account> after, Action writeList)
    {
        var putBack = SaveBeside(before, after);
        try { writeList(); }
        catch (Exception e) when (putBack is not null)
        {
            try { putBack(); }
            catch (Exception again) when (again is IOException or UnauthorizedAccessException)
            {
                throw new GraftException(Phrase.Of($"The change couldn't be saved, and the tags are only partly as they were. Look at them once this is solved: {e.Message}"));
            }
            throw;
        }
    }

    /// Puts an account right before or after another one of its app. The app's own account always stays first, so beside it means after it.
    public void Move(Provider provider, string name, string beside, bool after) => Move(provider, name, beside, after, null, null);

    private void Move(Provider provider, string name, string beside, bool after, Account? meant, Account? besideMeant) => Locked(list =>
    {
        var index = IndexOf(list, provider, name, meant);
        var account = list[index];
        if (Named(account, beside)) return true;
        list.RemoveAt(index);
        var at = beside.Equals(Account.DefaultName, StringComparison.OrdinalIgnoreCase) ? list.FindIndex(a => a.Provider == provider)
            : IndexOf(list, provider, beside, besideMeant) + (after ? 1 : 0);
        list.Insert(at < 0 ? list.Count : at, account);
        return true;
    });

    public Account Find(Provider provider, string name) =>
        All().FirstOrDefault(a => a.Provider == provider && Named(a, name))
        ?? throw UsedByItself(Saved(), provider, name) ?? new GraftException(Phrase.Of($"No {Providers.Label(provider)} account called '{name}'. Run 'omnigraft list' to see them."));

    /// <param name="fromEmail">See Account.NameFromEmail.</param>
    public Account Add(Provider provider, string name, string? source = null, bool fromEmail = false) => Locked(list =>
    {
        var account = Make(list, provider, name, source) with { NameFromEmail = fromEmail };
        list.Add(account);
        return account;
    });

    /// Makes the folders of a new account, which isn't in the list yet.
    private Account Make(List<Account> list, Provider provider, string name, string? source)
    {
        if (source is not null && list.Any(a => a.Source == source))
            throw new GraftException(Phrase.Of($"'{name}' was already imported."));
        name = NameFor(list, provider, name);
        // A folder left from a removed account still holds its login.
        var folder = Path.Combine(Profiles, Providers.Key(provider), name);
        // One missing from the disk may still belong to an account that was renamed.
        for (var n = 2; Path.Exists(folder) || list.Any(a => Files.IsInside(a.DataDir!, folder) || Files.IsInside(a.HomeDir!, folder)); n++)
            folder = Path.Combine(Profiles, Providers.Key(provider), $"{name}-{n}");
        var account = new Account
        {
            Provider = provider, Name = name, Source = source, Created = DateTimeOffset.UtcNow,
            DataDir = Path.Combine(folder, "data"), HomeDir = Path.Combine(folder, "home"),
        };
        Directory.CreateDirectory(account.DataDir);
        new TokenLog(Root).Forget(account);
        new LimitHistory(Root).Forget(account);
        // Not in Remove: the same sign-in can be added again from another tool, and its wait isn't over.
        new ReadGate(Root).Forget(account);
        Directory.CreateDirectory(account.HomeDir);
        return account;
    }

    /// Adds the accounts of a file, all or none. The list is saved before the logins, so that after a power cut no login is left
    /// where nothing shows it.
    internal IReadOnlyList<Account> AddAll(IReadOnlyList<AccountOffer> offers, bool onlyHere, IReadOnlyList<string> usualHomes, Func<Account, bool> isInUse, TimeSpan? wait = null)
    {
        if (offers.Count == 0 || offers.Any(o => o.Kind == OfferKind.Known)) throw new GraftException(Phrase.Of("Choose at least one account that isn’t here yet."));
        var (made, logins, added) = (new List<Account>(), new List<(string File, byte[]? Before)>(), new List<(Account Account, AccountOffer Offer)>());
        var held = new List<IDisposable?>();
        Action? putTagsBack = null;
        try
        {
            Directory.CreateDirectory(Root);
            var order = Saved().ToList();
            // Before the list, which others need meanwhile. An export takes them in the same order, so that neither waits for the other.
            foreach (var offer in offers.Where(o => o.Kind == OfferKind.Login).OrderBy(o => order.FindIndex(a => Files.Same(a.DataDir!, o.Here!.DataDir!)))) held.Add(LoginUse.Alone(offer.Here!, wait));
            using var gate = Gate();
            NoteLostLists(MissingLists(), offers.Any(o => NewerApps.Has(o.App)));
            var before = Saved();
            var list = before.ToList();
            try
            {
                foreach (var offer in offers)
                {
                    var paused = (offer.Login ?? (object?)offer.Other) is not null && !onlyHere;
                    Account account;
                    if (offer.Kind == OfferKind.Login)
                    {
                        var index = list.FindIndex(a => a.Created == offer.Here!.Created && Files.Same(a.DataDir!, offer.Here.DataDir!));
                        if (index < 0) throw new GraftException(Phrase.Of($"“{offer.Name}” was removed meanwhile. Choose the file again."));
                        account = list[index] = list[index] with { Paused = paused };
                        if (isInUse(account)) throw new GraftException(Phrase.Of($"“{account.Name}” is open. Quit it first, then import its login."));
                    }
                    else
                    {
                        account = Make(list, offer.App, offer.Name, offer.Source) with { Group = Tidy(offer.Group, 40), MoreTags = offer.MoreTags, Initials = offer.Initials, Colour = offer.Colour, Note = Tidy(offer.Note, 200), Paused = paused, ReadFrom = offer.ReadFrom, NameFromEmail = offer.IsRenamed ? false : offer.NameFromEmail };
                        made.Add(account);
                        list.Add(account);
                    }
                    added.Add((account, offer));
                }
                putTagsBack = SaveBeside(before, list);
                WriteList(before, list);
                foreach (var (account, offer) in added)
                {
                    if (offer.Other is { } its)
                    {
                        var place = SavedLogins.PathIn(account.Provider, account.HomeDir!)!;
                        // The app was signed in since the file was looked at.
                        if (File.Exists(place)) throw new GraftException(Phrase.Of($"“{account.Name}” was signed in meanwhile. Choose the file again."));
                        Directory.CreateDirectory(Path.GetDirectoryName(place)!);
                        logins.Add((place, null));
                        Files.WriteAtomic(place, SavedLogins.Bytes(its));
                    }
                    if (offer.Login is not { } login) continue;
                    // Another OmniGraft can have brought it since the file was looked at.
                    if (login.UserOf(list.Where(a => a != account).Prepend(Account.Default(Provider.ChatGpt)), usualHomes) is { } user)
                        throw new GraftException(Phrase.Of($"The login of “{offer.Name}” is used by “{user.Name}” already."));
                    if (offer.Kind == OfferKind.New) held.Add(LoginUse.Alone(account, wait));
                    var file = CodexLogin.FileIn(account.HomeDir!);
                    var old = offer.Older is null ? null : File.ReadAllBytes(file);
                    login.Write(account.HomeDir!, Root, offer.Older);
                    // Only what was written here is taken back, never a login that was kept.
                    logins.Add((file, old));
                }
                return added.Select(a => a.Account).ToList();
            }
            catch
            {
                TakeBack(made, logins, before, () => LetGo(held), putTagsBack);
                throw;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"The accounts couldn’t be added. {e.Message}")); }
        finally { LetGo(held); }

        // The folder of an account can't be deleted while its file is open.
        static void LetGo(List<IDisposable?> held) { foreach (var one in held) one?.Dispose(); held.Clear(); }
    }

    /// The logins first, as they matter most. What can't be taken back doesn't keep the rest from it.
    private void TakeBack(List<Account> made, List<(string File, byte[]? Before)> logins, IReadOnlyList<Account> before, Action letGo, Action? putTagsBack)
    {
        var left = new List<string>();
        void Try(string what, Action undo)
        {
            try { undo(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { left.Add(what); }
        }
        foreach (var (file, old) in logins)
            Try(file, () =>
            {
                if (old is null) { Files.Retry(() => { File.Delete(file); return true; }); return; }
                Files.WriteAtomic(file, old);
                CodexSandbox.LockLogin(Path.GetDirectoryName(file)!);
            });
        // No check could use one of them until here, and the folders can't be deleted before.
        letGo();
        foreach (var folder in made.Select(a => Path.GetDirectoryName(a.HomeDir!)!)) Try(folder, () => Files.DeleteTree(folder));
        Try(ListFile, () => WriteList(null, before));
        if (putTagsBack is not null) Try(Phrase.Of("the tags", "in a list"), putTagsBack);
        if (left.Count > 0) throw new GraftException(Phrase.Of($"The accounts couldn’t be added, and this couldn’t be taken back: {string.Join(Phrase.Comma, left)}. Nothing else was changed. Restart the PC, then import the file again."));
    }

    /// Changes nothing else, and says whether it had to.
    internal bool Pause(Account account, bool paused) => Locked(list =>
    {
        var index = list.FindIndex(a => a.Provider == account.Provider && Files.Same(a.DataDir!, account.DataDir!));
        if (index < 0) throw new GraftException(Phrase.Of($"“{account.Name}” isn’t in the list any more."));
        if (list[index].Paused == paused) return false;
        list[index] = list[index] with { Paused = paused };
        return true;
    });

    /// Uses another tool's data folder where it is.
    public Account Import(Provider provider, string name, string dataDir, bool fromEmail = false) => Locked(list =>
    {
        if (list.Any(a => Files.Same(a.DataDir!, dataDir)))
            throw new GraftException(Phrase.Of($"{dataDir} is already in the list."));
        if (!Directory.Exists(dataDir)) throw new GraftException(Phrase.Of($"There is no folder at '{dataDir}'."));
        name = NameFor(list, provider, name);
        var account = new Account
        {
            Provider = provider, Name = name, Created = DateTimeOffset.UtcNow, Imported = true, NameFromEmail = fromEmail,
            DataDir = Files.Full(dataDir),
            HomeDir = Path.Combine(Profiles, Providers.Key(provider), name + "-" + Guid.NewGuid().ToString("N")[..6], "home"),
        };
        Directory.CreateDirectory(account.HomeDir);
        new LimitHistory(Root).Forget(account);
        list.Add(account);
        return account;
    });

    /// Lists a folder of another tool only to show the limits of the sign-in in it. Nothing is written there.
    public Account Watch(string folder) => Watch(folder, Usage.ClaudeLogins);

    internal Account Watch(string folder, Func<Account, IReadOnlySet<string>> logins)
    {
        folder = OtherSignIns.Look(folder);
        var own = Files.Real(Root);
        if (Files.Same(folder, own) || Files.IsInside(folder, own) || Files.IsInside(own, folder))
            throw new GraftException(Phrase.Of("OmniGraft keeps its own files there, so it can't be added."));
        return Locked(list =>
        {
            if (TokenPlaces.UserOf(folder, list) is { } user)
                throw new GraftException(user.IsDefault
                    ? $"{Phrase.Of($"This folder is the same as, inside or around one of {Providers.Label(user.Provider)} ({user.Name}), which needs no adding.")} {AlwaysThere(user)}"
                    : Phrase.Of($"This folder is the same as, inside or around one of {Providers.Label(user.Provider)} ({user.Name}), which is in the list already."));
            if (OtherSignIns.HasGrokBot(folder, list)) throw new GraftException(Phrase.Of($"{folder} is already in the list."));
            var app = OtherSignIns.AppOf(folder);
            var account = new Account
            {
                Provider = app, Name = TokenPlaces.NameFor(folder, app, list), Created = DateTimeOffset.UtcNow,
                Imported = true, LimitsOnly = true, DataDir = folder, HomeDir = folder,
            };
            // Read as two accounts, one sign-in would be asked about more than once a minute.
            var found = app == Provider.Claude ? logins(account) : new HashSet<string>();
            if (list.Append(Account.Default(Provider.Claude)).FirstOrDefault(a => a.Provider == Provider.Claude && logins(a).Overlaps(found)) is { } same)
                throw new GraftException(same.IsDefault
                    ? $"{Phrase.Of($"This folder has the same sign-in as Claude ({same.Name}), which needs no adding.")} {AlwaysThere(same)}"
                    : Phrase.Of($"This folder has the same sign-in as Claude ({same.Name}), whose limits are shown already."));
            new LimitHistory(Root).Forget(account);
            list.Add(account);
            return account;
        });
    }

    private static string AlwaysThere(Account account) =>
        Phrase.Of($"The window shows it only while the {Providers.Label(account.Provider)} app is installed, but 'omnigraft usage' works without it.");

    public Account Rename(Provider provider, string from, string to) => Rename(provider, from, to, null);

    private Account Rename(Provider provider, string from, string to, Account? meant) => Locked(list =>
    {
        var index = IndexOf(list, provider, from, meant);
        var old = list[index];
        list.RemoveAt(index);
        // From now on it is the person's own.
        var renamed = old with { Name = NameFor(list, provider, to), NameFromEmail = false };
        list.Insert(index, renamed);
        new ProjectFolders(this).Renamed(renamed);
        new PreferredAccounts(this).Renamed(renamed);
        return renamed;
    });

    /// Forgets an account. Its files stay unless deleteData, and a folder from
    /// another tool always stays.
    public Account Remove(Provider provider, string name, bool deleteData) => Remove(provider, name, deleteData, null);

    private Account Remove(Provider provider, string name, bool deleteData, Account? meant) => Locked(list =>
    {
        var index = IndexOf(list, provider, name, meant);
        var account = list[index];
        var whose = WhoseLimits(account);
        if (account.LimitsOnly && deleteData) throw new GraftException(Account.OnlyRead);
        if (account.IsPersonsFolder && deleteData) throw new GraftException(Account.FolderStays);
        // Not even looked at in another tool's folder, where it could get in the way.
        if (!account.LimitsOnly && IsOpen(account))
            throw new GraftException(Phrase.Of($"{Providers.Label(provider)} is open as '{account.Name}'. Close it, then try again."));
        if (!account.LimitsOnly && AccountPlace.WhyMoving(Root, account) is { } moving) throw new GraftException(moving);
        if (deleteData)
        {
            if (AccountPlace.Of(this, account) is not null) throw new GraftException(MovedAway);
            // Nothing else of these apps is ever open.
            if (!AppParts.HasDesktop(provider) && RunningCommands.Why(account.HomeDir!, CommandsNow()) is { } busy) throw new GraftException($"{busy} {Phrase.Of("Nothing was deleted.")}");
            // Windows doesn't notice that one, because its command runs from the folder of the other account.
            var all = list.Prepend(Account.Default(Provider.Claude)).ToList();
            if (ChatResume.UserOf(account, all) is { } user)
                throw new GraftException(Phrase.Of($"A conversation of '{account.Name}' is open in Claude Code as '{user.Name}'. Close it, then try again."));
            if (ChatResume.UserOf(account, all, isUnclear: true) is { } unclear)
                throw new GraftException(Phrase.Of($"A conversation of '{account.Name}' may be open in Claude Code as '{unclear.Name}', so nothing was deleted. Close Claude Code there, then try again."));
            // The folder of its browser is ours for an imported account too.
            // It goes first, because it holds a live web sign-in and the rest may fail.
            string[] folders = [OwnBrowser.FolderOf(account), .. account.Imported ? Array.Empty<string>() : [account.DataDir!], account.HomeDir!];
            // All of them first, so that a refusal deletes nothing.
            foreach (var folder in folders)
                if (!IsOwn(folder, account, list))
                    throw new GraftException(Phrase.Of($"{folder} isn't a folder OmniGraft made for this account alone, so nothing was deleted."));
            SetAside(folders, account);
            try { foreach (var folder in folders) Files.DeleteTree(Aside(folder)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new GraftException(Phrase.Of($"Only some files of '{account.Name}' could be deleted, so it is no longer signed in.") + " "
                    + Phrase.Of("Remove it again to delete the rest."));
            }
            var parent = Path.GetDirectoryName(account.HomeDir!)!;
            if (Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any()) Directory.Delete(parent);
            LoginBackup.Drop(Root, [account]);
        }
        // Claude Code would go on calling us for an account that isn't here any more.
        HookFile.Leave(this, account);
        Forget(account, whose);
        list.RemoveAt(index);
        return account;
    });

    internal static string MovedAway => Phrase.Of("Its files were moved to another folder. Move them back first, under … beside the account.");

    /// Has to be asked while the sign-in is still there.
    internal static string? WhoseLimits(Account account) => account.Provider == Provider.ChatGpt ? SignIn.Read(account).Allowance : null;

    /// What OmniGraft keeps about an account that left the list, once its files went.
    internal void ForgetRecords(Account account, string? whose) => Alone(() => { Forget(account, whose); return true; });

    private void Forget(Account account, string? whose)
    {
        new ShortCommands(this).Forget(account);
        // Nothing would show them again, not even a new account of this name.
        if (!IsCountedAnyway(account)) new TokenLog(Root).Forget(account);
        new LimitHistory(Root).Forget(account);
        new AccountStarts(Root).Forget(account);
        new ApiServices(Root).Forget(account);
        new OwnFigures(Root).Forget(account);
        new SetupShare(Root).Forget(account);
        new ChatShares(Root).Forget(account);
        new ReadGate(Root).ForgetAnswer(account, whose);
    }

    /// The person added the same folder to count its chats, and those that are gone from it can't be counted again.
    private bool IsCountedAnyway(Account account)
    {
        if (!account.LimitsOnly) return false;
        try { return TokenChoices.Load(Root).Places.Any(p => p.Provider == account.Provider && Files.Same(p.Folder, account.HomeDir!)); }
        catch (GraftException) { return true; }
    }

    // Always the same name, so that removing again finds what an interrupted removal left.
    internal static string Aside(string folder) => Files.Full(folder) + ".removing";

    /// Windows won't rename a folder while a file in it is open, so a command still running as
    /// the account is noticed here, before anything is deleted.
    private void SetAside(string[] folders, Account account)
    {
        var moved = new List<string>();
        try
        {
            // This can take long, and nobody opens these.
            foreach (var folder in folders) Files.DeleteTree(Aside(folder));
            // Whoever is just opening the account would make its folders anew.
            using var opening = OpeningGate();
            foreach (var folder in folders)
            {
                if (!Directory.Exists(folder)) continue;
                Directory.Move(folder, Aside(folder));
                moved.Add(folder);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            foreach (var folder in moved) Files.Retry(() => { Directory.Move(Aside(folder), folder); return true; });
            throw new GraftException(Phrase.Of($"Some files of '{account.Name}' are in use, so nothing was deleted.") + " " + (OwnBrowser.Left(account).Count > 0
                ? Phrase.Of($"Close {Providers.Label(account.Provider)}, its own browser and any command using this account, then try again.")
                : Phrase.Of($"Close {Providers.Label(account.Provider)} and any command using this account, then try again.")));
        }
    }

    /// The list can be edited by hand, so a folder is deleted only if it is one Add or
    /// Import would make, no other account uses it, and no link leads out on the way to it.
    private bool IsOwn(string folder, Account account, List<Account> list)
    {
        folder = Files.Full(folder);
        if (!Files.IsInside(folder, Profiles)) return false;
        var parts = Path.GetRelativePath(Profiles, folder).Split(Path.DirectorySeparatorChar);
        if (parts.Length != 3 || !parts[0].Equals(Providers.Key(account.Provider), StringComparison.OrdinalIgnoreCase)
            || !parts[1].All(IsWordCharacter) || parts[2].ToLowerInvariant() is not ("data" or "home" or OwnBrowser.FolderName)) return false;
        if (list.Any(a => !ReferenceEquals(a, account) && (Files.Same(a.DataDir!, folder) || Files.Same(a.HomeDir!, folder)))) return false;
        return !Files.IsLink(Profiles) && !Files.IsLink(Path.Combine(Profiles, parts[0]))
            && !Files.IsLink(Path.Combine(Profiles, parts[0], parts[1]));
    }

    // Chromium holds this file open for as long as the app uses the folder.
    internal static bool IsOpen(Account account) => IsHeld(account.DataDir!);

    internal static bool IsHeld(string data)
    {
        try { using var file = new FileStream(Path.Combine(data, "lockfile"), FileMode.Open, FileAccess.Read, FileShare.None); }
        catch (Exception e) { return Files.IsInUse(e); }
        return false;
    }

    private static bool Named(Account a, string name) => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase);

    /// Meant is the account as it was shown, when it has to be the same one still.
    private static int IndexOf(List<Account> list, Provider provider, string name, Account? meant = null)
    {
        if (name.Equals(Account.DefaultName, StringComparison.OrdinalIgnoreCase))
            throw new GraftException(Phrase.Of("The default account belongs to the app itself and can't be changed here."));
        var index = list.FindIndex(a => a.Provider == provider && Named(a, name));
        if (index < 0) throw new GraftException(Phrase.Of($"No {Providers.Label(provider)} account called '{name}'."));
        if (meant is not null) RefuseIfAnother(list[index], meant);
        return index;
    }

    internal static string CheckName(List<Account> list, Provider provider, string name)
    {
        name = name.Trim();
        if (!IsWord(name))
            throw new GraftException(Phrase.Of("Use 1 to 40 letters, digits, '-' or '_' for a name, not starting with '-'."));
        if (IsReserved(name)) throw new GraftException(Phrase.Of($"'{name}' is reserved. Choose another name."));
        if (list.Any(a => a.Provider == provider && Named(a, name)))
            throw new GraftException(Phrase.Of($"There is already a {Providers.Label(provider)} account called '{name}'."));
        return name;
    }

    internal static bool IsName(string name) => IsWord(name) && !IsReserved(name);

    // The name becomes a folder and a command-line word.
    private static bool IsWord(string name) => name.Length is > 0 and <= 40 && name.All(IsWordCharacter) && name[0] != '-';

    private static bool IsWordCharacter(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_';

    private static bool IsReserved(string name)
    {
        var n = name.ToLowerInvariant();
        return n is Account.DefaultName or "con" or "prn" or "aux" or "nul"
            || (n.Length == 4 && (n.StartsWith("com") || n.StartsWith("lpt")) && char.IsAsciiDigit(n[3]));
    }

    /// Writes an account's token counts unless they are nobody's any more. A removal, which deletes them, waits until it is done.
    internal void WhileCounted(Account account, Action write)
    {
        Directory.CreateDirectory(Root);
        using var gate = Gate();
        if (IsCounted(account)) write();
    }

    /// By the folder, which the file with the counts is named after.
    private bool IsCounted(Account account)
    {
        try
        {
            return Saved().Append(Account.Default(account.Provider)).Concat(TokenChoices.Load(Root).Places.Select(p => p.ToAccount()))
                .Any(a => a.Provider == account.Provider && Files.Same(TokenRecords.Home(a), TokenRecords.Home(account)));
        }
        // Chats that are gone can't be counted again.
        catch (GraftException) { return true; }
    }

    /// Does something unless the account was removed meanwhile, which waits until it is done. Returns whether it was done.
    public bool WhileListed(Account account, Action action)
    {
        if (account.IsDefault) { action(); return true; }
        Directory.CreateDirectory(Root);
        using var gate = Gate();
        // The same folder can be added again, as another account.
        if (!Saved().Any(a => a.Created == account.Created && Files.Same(a.DataDir!, account.DataDir!))) return false;
        action();
        return true;
    }

    private T Locked<T>(Func<List<Account>, T> change)
    {
        try
        {
            Directory.CreateDirectory(Root);
            using var gate = Gate();
            var missing = MissingLists();
            var before = Saved();
            var list = before.ToList();
            var result = change(list);
            // The app's own accounts are in another file, which is saved by now.
            if (!list.SequenceEqual(before)) { NoteLostLists(missing, list.Any(a => NewerApps.Has(a.Provider))); SaveWithTags(before, list, () => WriteList(before, list)); }
            return result;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"The change to the account list couldn't be saved. {e.Message}"));
        }
    }

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Turns = new(StringComparer.OrdinalIgnoreCase);

    /// The file keeps other programs out. Within this one it goes by turns, or whoever has just finished would take it again
    /// while the others still sleep, and one of them could wait until everybody else is done.
    private Turn Gate() => Gate(".lock");
    /// Held only while the folder of one account is made ready or moved away. Taken after the other one, never before it.
    private Turn OpeningGate() => Gate(OpeningLock);
    internal const string OpeningLock = ".opening.lock";

    /// Told once somebody has asked for a turn and has a place among those who wait, for the tests of one place only.
    internal static readonly AsyncLocal<Action?> Asked = new();

    private Turn Gate(string file)
    {
        var waited = Stopwatch.StartNew();
        var turn = Turns.GetOrAdd(Path.Combine(Root, file), _ => new(1, 1));
        // WaitAsync hands over in the order of asking. Wait lets whoever asks right after a release go first.
        var comes = turn.WaitAsync(LongestWait);
        Asked.Value?.Invoke();
        if (!comes.GetAwaiter().GetResult()) throw Busy();
        try
        {
            while (true)
            {
                try { return new(turn, new FileStream(Path.Combine(Root, file), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)); }
                catch (IOException e) when (Files.IsInUse(e))
                {
                    if (waited.Elapsed > LongestWait) throw Busy();
                    Thread.Sleep(Random.Shared.Next(10, 50));
                }
            }
        }
        catch
        {
            turn.Release();
            throw;
        }
    }

    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(10);
    private static GraftException Busy() => new(Phrase.Of("Another OmniGraft is busy. Try again in a moment."));

    private sealed class Turn(SemaphoreSlim turn, FileStream file) : IDisposable
    {
        private int _over;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _over, 1) != 0) return;
            try { file.Dispose(); }
            finally { turn.Release(); }
        }
    }
}
