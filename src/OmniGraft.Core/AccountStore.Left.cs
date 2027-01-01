namespace OmniGraft.Core;

/// <summary>Folders of accounts that were removed while their files were kept.</summary>
public sealed partial class AccountStore
{
    /// Tests say what is in a variable, and where the apps' own accounts are.
    internal Func<string, EnvironmentVariableTarget, string?> Variable { get; init; } = Environment.GetEnvironmentVariable;
    internal Func<Provider, Space.Usual> Usual { get; init; } = Space.UsualOf;

    /// Before anything opens an account or starts a command for it, which would make its folder anew. The apps' own accounts are never erased.
    /// Nor on another network than the one it is kept to.
    public void RefuseToOpen(Account account)
    {
        AccountNetwork.Require(account, Root);
        if (account.IsDefault) return;
        if (EraseWork.IsUnderWay(Root)) throw new GraftException(Phrase.Of("OmniGraft is erasing its data, so this account can’t be opened now. If it isn’t, quit OmniGraft and open it again."));
        if (!IsListed(account)) throw new GraftException(Phrase.Of("This account isn’t in the list any more, so it wasn’t opened."));
        if (AccountPlace.WhyMoving(Root, account) is { } moving) throw new GraftException(moving);
    }

    /// Makes its folder ready. Nobody moves that away meanwhile, as whoever does takes the same gate for it. The gate of the list can be held for minutes while another account is deleted,
    /// so only an account without its folder waits for that: it may be the one that goes.
    internal void Opening(Account account, Action prepare)
    {
        if (account.IsDefault) return;
        Directory.CreateDirectory(Root);
        bool IsWhole() => Directory.Exists(account.DataDir) && Directory.Exists(account.HomeDir);
        var isWhole = IsWhole();
        using var gate = isWhole ? null : Gate();
        using var opening = OpeningGate();
        RefuseToOpen(account);
        if (isWhole && !IsWhole()) throw new GraftException(Phrase.Of("The folder of this account was just moved or deleted. Try again in a moment."));
        prepare();
    }

    /// The account as the list has it now, or null when it is gone or has other folders.
    internal Account? Listed(Account account) => account.IsDefault ? account
        : Saved().FirstOrDefault(a => a.Provider == account.Provider && a.Created == account.Created && Files.Same(a.DataDir!, account.DataDir!) && Files.Same(a.HomeDir!, account.HomeDir!));

    /// Decided by where the accounts' folders are, not by names: a renamed account keeps its old folder. Throws when that can't be told for certain, as a folder in use would look left over.
    public IReadOnlyList<string> LeftFolders()
    {
        if (!AppCaches.IsFolder(Root) || !AppCaches.IsFolder(Profiles)) return [];
        try
        {
            using var gate = Gate();
            return LeftNow();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"The list of accounts can’t be kept as it is meanwhile. {e.Message}")); }
    }

    /// Only while the gate is held. Without it the list can seem to be missing while another program replaces it, and then no folder would have an account.
    private List<string> LeftNow() => LeftOf(SurelySaved());

    private List<string> LeftOf(IReadOnlyList<Account> accounts)
    {
        if (!TokenPlaces.IsLocal(Files.Plain(Root))) throw new GraftException(Phrase.Of("OmniGraft’s own folder is on another computer."));
        // A folder whose tokens are counted is in use as well, and so are those of the apps' own accounts.
        var used = accounts.SelectMany(a => new[] { a.DataDir!, a.HomeDir! }).Concat(TokenChoices.Load(Root).Places.Select(p => p.Folder))
            .Concat(Enum.GetValues<Provider>().Select(Usual).SelectMany(u => u.Data.Concat(u.Homes))).Concat(Chosen())
            .SelectMany(NamesOf).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        try
        {
            return Enum.GetValues<Provider>().Select(p => Path.Combine(Profiles, Providers.Key(p))).Where(AppCaches.IsFolder).SelectMany(p => Directory.GetDirectories(p))
                .Where(f => !Files.IsLink(f) && !NamesOf(f).Any(own => used.Any(u => Files.Same(u, own) || Files.IsInside(u, own) || Files.IsInside(own, u)))).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"The folders of the accounts can’t be listed. {e.Message}")); }
    }

    /// Saved takes a missing list for one without accounts, which is right only before the first one.
    private IReadOnlyList<Account> SurelySaved()
    {
        try
        {
            // Open meanwhile, so that it is there and nobody replaces it.
            using var held = Files.Retry(() => new FileStream(ListFile, FileMode.Open, FileAccess.Read, FileShare.Read));
            using var more = HasFolders(true) ? Files.Retry(() => new FileStream(ListFor(true), FileMode.Open, FileAccess.Read, FileShare.Read)) : null;
            return Saved();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of("The list of accounts is missing or can’t be read.")); }
    }

    /// The folders that variables lead the apps to. Launcher.ChosenHome passes over those inside OmniGraft's folder, which are the ones that matter here.
    private IEnumerable<string> Chosen()
    {
        foreach (var name in new[] { "CLAUDE_CONFIG_DIR", "CODEX_HOME", "CODEX_ELECTRON_USER_DATA_PATH", "KIMI_CODE_HOME", "GROK_HOME" })
            // OmniGraft may have been started before one was saved.
            foreach (var from in Enum.GetValues<EnvironmentVariableTarget>())
                if (Variable(name, from) is { Length: > 0 } folder)
                    yield return Path.IsPathFullyQualified(folder) ? folder : throw new GraftException(Phrase.Of($"The variable {name} doesn’t hold a full path."));
    }

    /// Under another name, one folder would look like two. Those elsewhere aren't looked at, which could start Linux or wait.
    private static string[] NamesOf(string folder)
    {
        folder = Files.Full(Files.Plain(folder));
        if (TokenPlaces.IsLocal(folder)) return [folder, Files.Real(folder)];
        // Linux has the drives of Windows there.
        if (Wsl.Split(folder) is var (_, path) && !path.StartsWith(@"mnt\", StringComparison.OrdinalIgnoreCase)) return [folder];
        throw new GraftException(Phrase.Of("An account uses a folder on a network, which can be one of these under another name."));
    }

    /// Puts a leftover folder into the Recycle Bin, whole or not at all.
    public void RecycleLeft(string folder) => RecycleLeft(folder, RecycleBin.PutWhole);

    /// <param name="notes">Gets the other name, and then the links that are taken off, each before it is done.</param>
    /// <param name="last">Why it has to stay, asked right before it goes, while nothing here can open an account.</param>
    internal void RecycleLeft(string folder, Action<string> recycle, Action<string, IReadOnlyList<(string Link, string Target)>>? notes = null, Func<string?>? last = null)
    {
        folder = Files.Full(folder);
        var parent = Files.Real(Path.GetDirectoryName(folder)!);
        // No account has a point in its name. In the bin the folder is found under this one.
        string aside;
        using (Gate())
        {
            if (!LeftNow().Any(f => Files.Same(f, folder))) throw new GraftException(Phrase.Of("This folder is gone, or an account uses it. Nothing was deleted."));
            using var opening = OpeningGate();
            if (last?.Invoke() is { } why) throw new GraftException(why);
            for (var n = 1; Path.Exists(aside = $"{folder}.{n}") || AccountBin.HasName(this, aside); n++) { }
            notes?.Invoke(aside, []);
            // Windows refuses while a program has something open in it.
            try { Files.Move(folder, aside); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of("A program is using this folder, so it stays. Close it, then try again.")); }
        }
        IReadOnlyList<(string Link, string Target)> links = [];
        try
        {
            links = LinksToTakeOff(aside, Path.Combine(parent, Path.GetFileName(aside)));
            if (links.Count > 0) notes?.Invoke(aside, links);
            foreach (var (link, _) in links) Directory.Delete(link);
            recycle(aside);
        }
        // Whatever the bin throws, the folder must not stay under the other name.
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (Directory.Exists(aside))
                try
                {
                    foreach (var (link, target) in links) if (!Path.Exists(link) && !Files.IsLink(link)) Files.CreateJunction(link, target);
                    Files.Move(aside, folder);
                }
                catch (Exception again) when (again is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"The folder couldn’t be put into the Recycle Bin, and is called {Path.GetFileName(aside)} now. {e.Message}")); }
            throw new GraftException(Phrase.Of($"The folder couldn’t be put into the Recycle Bin, so it stays. {e.Message}"));
        }
    }

    /// An account of Antigravity has links to the person's own Documents and others. They must not go along. Fails for one that couldn't be made again.
    private static List<(string Link, string Target)> LinksToTakeOff(string folder, string real, int longer = 0) => [.. LinksIn(folder, real, longer).Select(link =>
        link is DirectoryInfo && link.LinkTarget is { } target && TokenPlaces.HasDrive(target) ? (link.FullName, target) : throw new IOException(Phrase.Of($"It has a link that OmniGraft doesn’t know in it: {link.Name}.")))];

    /// What RecycleLeft would refuse, before anything is moved. Without is the account that leaves the list for it.
    internal string? WhyNotRecycled(string folder, Account? without = null)
    {
        try
        {
            folder = Files.Full(folder);
            if (Files.IsLink(folder)) return MovedAway;
            // It is called by another name for a moment, which has two more letters.
            LinksToTakeOff(folder, Files.Real(folder), longer: 2);
            return LeftOf([.. SurelySaved().Where(a => without is null || !IsSame(a, without))]).Any(f => Files.Same(f, folder)) ? null : Phrase.Of("Another account, a variable of Windows or a folder whose tokens are counted leads into its folder.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or GraftException) { return e.Message; }
    }

    /// Fails when the bin couldn't take the folder as it is, or once its path is longer by so many letters.
    internal static List<FileSystemInfo> LinksIn(string folder, string real, int longer = 0)
    {
        var (found, todo) = (new List<FileSystemInfo>(), new Stack<(string Folder, string Real)>([(folder, real)]));
        while (todo.TryPop(out var at))
        {
            using var held = Files.Hold(at.Folder, at.Real) ?? throw new IOException(Phrase.Of($"{Path.GetFileName(at.Folder)} was replaced by a link or another folder."));
            foreach (var entry in new DirectoryInfo(at.Folder).EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) found.Add(entry);
                else if (entry.FullName.Length + longer > RecycleBin.Longest) throw new IOException(Phrase.Of("Some paths in it are too long for the bin. Open the folder to delete it yourself."));
                else if (entry is DirectoryInfo) todo.Push((entry.FullName, Path.Combine(at.Real, entry.Name)));
        }
        return found;
    }
}
