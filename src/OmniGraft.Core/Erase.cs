using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>What erasing everything would take, and why it can't be done now. Conversations counts the files in the folders with kept, deleted and exported ones.</summary>
public sealed record EraseLook(IReadOnlyList<Account> Accounts, int LeftFolders, int Conversations, IReadOnlyList<EraseBlock> Blocks)
{
    /// Those without a folder that OmniGraft made. They only leave the list.
    public IReadOnlyList<Account> OnlyListed { get; init; } = [];
    /// The person's own files in the folders of the accounts, which go with them.
    public IReadOnlyList<HomeFiles> Others { get; init; } = [];
    /// The folders of removed accounts.
    public IReadOnlyList<string> Left { get; init; } = [];
    /// How much goes into the bin, and how many things in OmniGraft's folder stay, as they aren't known.
    public long Bytes { get; init; }
    public int Stays { get; init; }
    /// OmniGraft's own files by name, when its folder was chosen by the person and other programs can have files called the same in it.
    public IReadOnlyList<string> OwnNames { get; init; } = [];
}

/// <summary>Why nothing can be erased: about an account, or about everything.</summary>
public sealed record EraseBlock(Account? Account, Func<string> Says)
{
    public EraseBlock(Account? account, string why) : this(account, () => why) { }
    /// Written anew each time, as it can have a number in it.
    public string Why => Says();
}

/// <summary>Puts everything OmniGraft has stored into the Recycle Bin. The apps' own accounts, the folders of other tools and files that nobody here knows are never touched.</summary>
public static partial class Erase
{
    /// Everything of ours in the folder but the accounts, the gate and the backups, which go last.
    internal static readonly IReadOnlySet<string> Items = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "accounts.json", "settings.json", "defaults.json", "tags.json", "marks.json", "terminal.json", "starts.json", "short-commands.json", "projects.json", ProjectNotes.FileName, SettingSets.FileName, ApiServices.FileName, PlannedWorks.FileName, OwnAgents.FileName, TaskBoard.FileName, AskedWorks.FileName, SavedCommands.FileName, TerminalPage.FolderName, OtherPcs.FileName, Phones.FileName, SkillOrigins.FileName, OwnFigures.FileName, Metrics.FileName, ToolSets.FolderName, OtherAssistants.BackupName, "subscriptions.json",
        "conversations.json", HarmlessSecrets.FileName, ChosenPrograms.FileName, AppLock.FileName, WebFolder.FileName, WebFolder.MirrorName, WebFolder.PendingName, "limits.json", "tokens.json", "sync.json", "notices.jsonl", PastDictations.FileName, LeftWatch.FileName, StoppedWatch.FileName, CommandNews.FileName, ClaudeStop.FileName, LastOpen.FileName, SignedAs.FileName, AccountBin.FileName, PreferredAccounts.FileName, RemovedKeys.FileName, ChatShares.FileName, SetupShare.FileName, SetupShare.FolderName, "usage-log.txt", "usage-log.old.txt", ProblemLog.FileName, ProblemLog.OldName, "hooks left behind.txt", "wallpaper.jpg",
        NewerApps.Accounts, NewerApps.Defaults, NewerApps.Projects, "history", "tokens", "hooks", "checks", "speech", "icons", AccountPictures.FolderName, "kept", "deleted", "exports", OnlinePages.FolderName, "short-commands", "short-commands-old", SessionProgram.FolderName, TemporarySession.FolderName, AssistantMemory.FolderName,
    };
    internal const string Aside = "erased OmniGraft files", Backups = "backups";

    /// <summary>What is asked of Windows. Works says why a folder can't go because a command runs in it, and Bin why the Recycle Bin wouldn't take something. Tests have their own.</summary>
    internal sealed record Asks(Func<Account, bool> Runs, Func<string, string?> Works, Func<string, string?> Bin, Func<string, BinState> Room)
    {
        /// Whether Claude's setting for updates is one of ours.
        public Func<string, bool> StopsClaude { get; init; } = root =>
        {
            try { return ClaudePolicy.OfThisPerson() is { } policy && new ClaudeStop(policy, root).Look() is ClaudeStopState.Stopped or ClaudeStopState.Overruled; }
            catch (GraftException) { return true; }
        };

        public static Asks Windows()
        {
            var running = new RunningCommands.OneLook();
            return new(a => Running.Find(a) is not null, running.Why, RecycleBin.WhyNot, RecycleBin.StateFor);
        }
    }

    /// Whether nobody has used OmniGraft in this folder. What erasing everything leaves behind doesn't count: the gates, and the place of the backups once it is empty.
    /// Nor does what the installer put there, which comes before the first start.
    public static bool IsUnused(string root) => !Directory.Exists(root) || Directory.EnumerateFileSystemEntries(root).All(e => Path.GetFileName(e).ToLowerInvariant() switch
    {
        ".lock" or AccountStore.OpeningLock => File.Exists(e),
        Backups => Directory.Exists(e) && !Directory.EnumerateFileSystemEntries(e).Any(),
        ShortCommands.ListName => ShortCommands.IsOnlyOfInstaller(e),
        ShortCommands.FolderName => Directory.Exists(e) && Directory.EnumerateFileSystemEntries(e).All(f => Path.GetFileName(f).Equals(ShortCommands.Itself + ".exe", StringComparison.OrdinalIgnoreCase)),
        SessionProgram.FolderName => Directory.Exists(e) && Directory.EnumerateFileSystemEntries(e).All(f => SessionProgram.Named().IsMatch(Path.GetFileName(f))),
        _ => false,
    });

    internal static bool HasBackups(string root) => Directory.Exists(Path.Combine(root, Backups)) && Directory.EnumerateFiles(Path.Combine(root, Backups)).Any();

    /// Nothing is changed. What can't be told for certain is a reason not to.
    public static EraseLook Look(AccountStore store) => Look(store, Asks.Windows());

    internal static EraseLook Look(AccountStore store, Asks asks)
    {
        var (blocks, accounts, left) = (new List<EraseBlock>(), (IReadOnlyList<Account>)[], (IReadOnlyList<string>)[]);
        try { (accounts, left) = (store.Saved(), store.LeftFolders()); }
        catch (GraftException e) { blocks.Add(new(null, e.Message)); }
        if (EraseWork.WhyNot(store.Root) is { } unfinished) blocks.Add(new(null, unfinished));
        // Without its file, nobody could take the setting away here any more.
        if (File.Exists(Path.Combine(store.Root, ClaudeStop.FileName)) && asks.StopsClaude(store.Root)) blocks.Add(new(null, Phrase.Of("OmniGraft keeps Claude from updating itself. Turn that off first, under Settings > Accounts and files.")));
        foreach (var account in accounts)
            if ((InUse(store, account, accounts, asks) ?? (FolderOf(account) is { } folder ? Trouble(folder, account) : null)) is { } why) blocks.Add(new(account, why));
        foreach (var folder in left)
            if ((Works(folder, asks) ?? Trouble(folder, null)) is { } trouble) blocks.Add(new(null, $"{Phrase.Of("The folder of a removed account can’t go into the Recycle Bin.")} {trouble}"));
        List<OwnPart> own = [];
        try { if (Directory.Exists(store.Root)) own = Own(store); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { blocks.Add(new(null, $"{Phrase.Of("OmniGraft’s own files can’t be listed.")} {e.Message}")); }
        var earlier = new DirectoryInfo(Path.Combine(store.Root, Aside));
        if (earlier.Exists && IsHeld(earlier.FullName)) blocks.Add(new(null, Phrase.Of($"A program is using “{earlier.Name}”. Close it first.")));
        if (OwnTrouble(own, asks) is { } its) blocks.Add(new(null, $"{Phrase.Of("OmniGraft’s own files can’t go into the Recycle Bin.")} {its}"));
        var (others, bytes) = (new List<HomeFiles>(), 0L);
        try
        {
            var folders = accounts.Select(a => (Folder: FolderOf(a), Account: (Account?)a)).Concat(left.Select(f => (Folder: (string?)f, Account: (Account?)null))).Where(f => f.Folder is not null).ToList();
            others.AddRange(folders.Select(f => OthersIn(f.Folder!, f.Account)).OfType<HomeFiles>());
            // Each fits alone, but all of them have to at once.
            List<(string Path, long Bytes)> goes = [.. folders.Select(f => (f.Folder!, BinWatch.SizeOf(f.Folder!))), .. own.SelectMany(o => o.Takes).Select(t => t.Item.FullName).Concat(earlier.Exists ? [earlier.FullName] : []).Select(p => (p, BinWatch.SizeOf(p)))];
            bytes = goes.Sum(g => g.Bytes);
            if (goes.Count > 0 && new BinWatch(asks.Room).NoRoom(goes) is { } full) blocks.Add(new(null, full));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { blocks.Add(new(null, $"{Phrase.Of("OmniGraft can’t tell how much there is.")} {e.Message}")); }
        return new(accounts, left.Count, own.Where(o => o.Item.Name.ToLowerInvariant() is "kept" or "deleted" or "exports").SelectMany(o => o.Takes).Sum(t => Count(t.Item))
            + new[] { "kept", "deleted", "exports" }.Select(n => new DirectoryInfo(Path.Combine(earlier.FullName, n))).Where(d => d.Exists).Sum(Count), blocks)
            { OnlyListed = [.. accounts.Where(a => store.OwnFolderOf(a) is null)], Left = left, Others = others, Bytes = bytes, Stays = own.Sum(o => o.Stays.Count),
              OwnNames = Files.Same(store.Root, AccountStore.UsualRoot) ? [] : [.. own.SelectMany(o => o.Item is FileInfo ? o.Takes.Select(t => t.Item.Name) : o.Item.Name == "speech" ? o.Takes.SelectMany(NamesIn) : [])] };

        // Models for dictation have the name that their maker gave them.
        static IEnumerable<string> NamesIn((FileSystemInfo Item, string To) taken) => taken.Item is DirectoryInfo folder ? folder.EnumerateFiles().Select(f => Path.Combine(folder.Name, f.Name)) : [Path.Combine("speech", taken.Item.Name)];

        string? FolderOf(Account account) => store.OwnFolderOf(account) is { } folder && Directory.Exists(folder) ? folder : null;
        string? Trouble(string folder, Account? without) => store.WhyNotRecycled(folder, without) ?? (IsHeld(folder) ? Phrase.Of("A program has something in its folder open, such as a terminal. Close it first.") : asks.Bin(folder));
    }

    internal static string? Works(string folder, Asks asks)
    {
        try { return asks.Works(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { return Phrase.Of("Windows doesn’t say whether a command runs in it. Try again in a moment."); }
    }

    /// Why an account can't go now, as somebody works with it.
    internal static string? InUse(AccountStore store, Account account, IReadOnlyList<Account> accounts, Asks asks)
    {
        if (account.LimitsOnly) return null;
        if (AccountPlace.WhyMoving(store.Root, account) is { } moving) return moving;
        var all = accounts.Prepend(Account.Default(Provider.Claude)).ToList();
        try
        {
            if (AccountStore.IsOpen(account) || asks.Runs(account)) return Phrase.Of("It is open. Quit it first.");
            if (ChatResume.UserOf(account, all) is not null) return Phrase.Of("One of its conversations is open in Claude Code. Close it first.");
            if (ChatResume.UserOf(account, all, isUnclear: true) is not null) return Phrase.Of("One of its conversations may be open in Claude Code. Close Claude Code first.");
        }
        catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException or InvalidOperationException) { return Phrase.Of("Windows doesn’t say whether it is open. Try again in a moment."); }
        return (store.OwnFolderOf(account) ?? store.WindowFolderOf(account)) is { } folder ? Works(folder, asks) : null;
    }

    /// Seen before any account goes, with the same rules as in Rest.
    private static string? OwnTrouble(List<OwnPart> own, Asks asks)
    {
        try
        {
            foreach (var part in own.Where(o => o.Takes.Count > 0))
            {
                foreach (var (item, to) in part.Takes)
                {
                    var longer = to.Length + 1 + item.Name.Length - item.FullName.Length;
                    if (item is DirectoryInfo && AccountStore.LinksIn(item.FullName, Files.Real(item.FullName), longer).Count > 0) continue;
                    if (item.FullName.Length + longer > RecycleBin.Longest) return Phrase.Of($"The path of {item.Name} is too long for the bin.");
                    // OmniGraft itself can hold a model for dictation, and ends before these go.
                    if (part.Item.Name != "speech" && IsHeld(item.FullName)) return Phrase.Of($"A program is using {part.Item.Name}. Close it first.");
                }
                if (asks.Bin(part.Item.FullName) is { } why) return $"{part.Item.Name}: {why}";
            }
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return e.Message; }
    }

    /// Whether a program has something open in it that Windows then wouldn't move.
    private static bool IsHeld(string path) =>
        (Directory.Exists(path) ? Directory.EnumerateFileSystemEntries(path, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }).Prepend(path) : [path]).Any(Files.IsHeld);

    private static int Count(FileSystemInfo item)
    {
        try { return item is DirectoryInfo folder ? folder.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true }).Count() : 1; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// Before the first account goes.
    public static void KeepList(AccountStore store) => store.KeepList(DateTimeOffset.UtcNow);

    /// The rest, before anything else runs: nobody writes to it then. Can be done again after it was cut off. Hands back what isn't ours and stays.
    public static IReadOnlyList<string> Rest(AccountStore store, IReadOnlyDictionary<string, IReadOnlyList<string>>? seen) => Rest(store, RecycleBin.PutWhole, new(RecycleBin.StateFor, seen));

    internal static IReadOnlyList<string> Rest(AccountStore store, Action<string> recycle, BinWatch watch)
    {
        if (!Directory.Exists(store.Root)) return [];
        var (aside, went, figures) = (Path.Combine(store.Root, Aside), false, "");
        try { figures = new Metrics(store.Root).Load(); }
        catch (GraftException) { }
        IReadOnlyList<string> left;
        // Also when it stops before anything of it was moved here.
        try { left = store.Alone(Go); }
        catch (GraftException) { PutBackEarlier(); throw; }
        // Outside of what puts them back, as they went.
        if (went) watch.After(aside);
        // A monitoring system would go on with figures that nobody keeps up to date.
        if (went && figures.Length > 0) Metrics.TakeAway(figures);
        return left;

        IReadOnlyList<string> Go()
        {
            // Whoever lost the list for a moment must not lose the folders in it.
            if (store.Saved().Count > 0) throw new GraftException(Phrase.Of("There are still accounts in the list, so nothing more was erased."));
            Directory.CreateDirectory(aside);
            var moved = new List<(string From, string To)>();
            var stays = new List<string>();
            try
            {
                foreach (var part in Own(store))
                {
                    foreach (var (item, to) in part.Takes) Take(item, to);
                    stays.AddRange(part.Stays);
                }
                if (Directory.EnumerateFileSystemEntries(aside).Any())
                {
                    watch.Before(aside, BinWatch.SizeOf(aside));
                    recycle(aside);
                    went = true;
                }
                else Directory.Delete(aside);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                foreach (var (from, to) in Enumerable.Reverse(moved))
                    PutBack(to, from);
                throw new GraftException($"{Phrase.Of("OmniGraft’s own files couldn’t be put into the Recycle Bin, so they stay. What was erased before is in there.")} {e.Message}");
            }
            foreach (var folder in Enum.GetValues<Provider>().Select(p => Path.Combine(store.Root, "profiles", Providers.Key(p))).Append(Path.Combine(store.Root, "profiles")))
                if (Directory.Exists(folder) && !Files.IsLink(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
            // A folder of an account that nobody could take stays as well. With an empty list it is one of a removed account, and without any it would look as if the list had been lost.
            if (!Directory.Exists(Path.Combine(store.Root, "profiles"))) return stays;
            foreach (var name in Enum.GetValues<Provider>().Where(p => !NewerApps.Has(p) || Directory.Exists(Path.Combine(store.Root, "profiles", Providers.Key(p)))).Select(p => NewerApps.FileFor("accounts.json", NewerApps.Has(p))).Distinct())
                Files.WriteAtomic(Path.Combine(store.Root, name), "[]");
            return [.. stays, "profiles"];

            void Take(FileSystemInfo item, string to)
            {
                if (item is DirectoryInfo && AccountStore.LinksIn(item.FullName, Files.Real(item.FullName)).Count > 0) { stays.Add(item.Name); return; }
                Directory.CreateDirectory(to);
                var target = Path.Combine(to, item.Name);
                for (var n = 2; Path.Exists(target); n++) target = Path.Combine(to, $"{item.Name}-{n}");
                Files.Move(item.FullName, target);
                moved.Add((item.FullName, target));
            }
        }

        // What a start before this one had moved, when it was cut off.
        void PutBackEarlier()
        {
            if (!Directory.Exists(aside)) return;
            try
            {
                foreach (var item in new DirectoryInfo(aside).GetFileSystemInfos())
                {
                    var own = Path.Combine(store.Root, item.Name);
                    if (item is DirectoryInfo folder && Directory.Exists(own)) foreach (var part in folder.GetFileSystemInfos()) PutBack(part.FullName, Path.Combine(own, part.Name));
                    else PutBack(item.FullName, own);
                }
                foreach (var folder in new DirectoryInfo(aside).GetDirectories().Append(new(aside))) if (!folder.EnumerateFileSystemInfos().Any()) folder.Delete();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        static void PutBack(string from, string to)
        {
            if (Path.Exists(from) && !Path.Exists(to)) try { Files.Move(from, to); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
