namespace OmniGraft.Core;

/// <summary>Folders of accounts that were removed while their files were kept.</summary>
public sealed partial class AccountStore
{
    /// Tests say what is in a variable, and where the apps' own accounts are.
    internal Func<string, EnvironmentVariableTarget, string?> Variable { get; init; } = Environment.GetEnvironmentVariable;
    internal Func<Provider, Space.Usual> Usual { get; init; } = Space.UsualOf;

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
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException($"The list of accounts can’t be kept as it is meanwhile. {e.Message}"); }
    }

    /// Only while the gate is held. Without it the list can seem to be missing while another program replaces it, and then no folder would have an account.
    private List<string> LeftNow()
    {
        var accounts = SurelySaved();
        if (!TokenPlaces.IsLocal(Files.Plain(Root))) throw new GraftException("OmniGraft’s own folder is on another computer.");
        // A folder whose tokens are counted is in use as well, and so are those of the apps' own accounts.
        var used = accounts.SelectMany(a => new[] { a.DataDir!, a.HomeDir! }).Concat(TokenChoices.Load(Root).Places.Select(p => p.Folder))
            .Concat(Enum.GetValues<Provider>().Select(Usual).SelectMany(u => u.Data.Concat(u.Homes))).Concat(Chosen())
            .SelectMany(NamesOf).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        try
        {
            return Enum.GetValues<Provider>().Select(p => Path.Combine(Profiles, Providers.Key(p))).Where(AppCaches.IsFolder).SelectMany(p => Directory.GetDirectories(p))
                .Where(f => !Files.IsLink(f) && !NamesOf(f).Any(own => used.Any(u => Files.Same(u, own) || Files.IsInside(u, own) || Files.IsInside(own, u)))).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException($"The folders of the accounts can’t be listed. {e.Message}"); }
    }

    /// Saved takes a missing list for one without accounts, which is right only before the first one.
    private IReadOnlyList<Account> SurelySaved()
    {
        try
        {
            // Open meanwhile, so that it is there and nobody replaces it.
            using var held = Files.Retry(() => new FileStream(ListFile, FileMode.Open, FileAccess.Read, FileShare.Read));
            return Saved();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException("The list of accounts is missing or can’t be read."); }
    }

    /// The folders that variables lead the apps to. Launcher.ChosenHome passes over those inside OmniGraft's folder, which are the ones that matter here.
    private IEnumerable<string> Chosen()
    {
        foreach (var name in new[] { "CLAUDE_CONFIG_DIR", "CODEX_HOME", "CODEX_ELECTRON_USER_DATA_PATH" })
            // OmniGraft may have been started before one was saved.
            foreach (var from in Enum.GetValues<EnvironmentVariableTarget>())
                if (Variable(name, from) is { Length: > 0 } folder)
                    yield return Path.IsPathFullyQualified(folder) ? folder : throw new GraftException($"The variable {name} doesn’t hold a full path.");
    }

    /// Under another name, one folder would look like two. Those elsewhere aren't looked at, which could start Linux or wait.
    private static string[] NamesOf(string folder)
    {
        folder = Files.Full(Files.Plain(folder));
        if (TokenPlaces.IsLocal(folder)) return [folder, Files.Real(folder)];
        // Linux has the drives of Windows there.
        if (Wsl.Split(folder) is var (_, path) && !path.StartsWith(@"mnt\", StringComparison.OrdinalIgnoreCase)) return [folder];
        throw new GraftException("An account uses a folder on a network, which can be one of these under another name.");
    }

    /// Puts a leftover folder into the Recycle Bin, whole or not at all.
    public void RecycleLeft(string folder) => RecycleLeft(folder, RecycleBin.PutWhole);

    internal void RecycleLeft(string folder, Action<string> recycle)
    {
        folder = Files.Full(folder);
        var parent = Files.Real(Path.GetDirectoryName(folder)!);
        // No account has a point in its name. In the bin the folder is found under this one.
        string aside;
        using (Gate())
        {
            if (!LeftNow().Any(f => Files.Same(f, folder))) throw new GraftException("This folder is gone, or an account uses it. Nothing was deleted.");
            for (var n = 1; Path.Exists(aside = $"{folder}.{n}"); n++) { }
            // Windows refuses while a program has something open in it.
            try { Directory.Move(folder, aside); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException("A program is using this folder, so nothing was deleted. Close it, then try again."); }
        }
        var links = new List<(string Link, string Target)>();
        try
        {
            // An account of Antigravity has links to the person's own Documents and others. They must not go along.
            foreach (var link in LinksIn(aside, Path.Combine(parent, Path.GetFileName(aside))))
            {
                if (link is not DirectoryInfo || link.LinkTarget is not { } target || !TokenPlaces.HasDrive(target)) throw new IOException($"It has a link that OmniGraft doesn’t know in it: {link.Name}.");
                links.Add((link.FullName, target));
            }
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
                    Files.Retry(() => { Directory.Move(aside, folder); return true; });
                }
                catch (Exception again) when (again is IOException or UnauthorizedAccessException) { throw new GraftException($"The folder couldn’t be put into the Recycle Bin, and is called {Path.GetFileName(aside)} now. {e.Message}"); }
            throw new GraftException($"The folder couldn’t be put into the Recycle Bin, so it stays. {e.Message}");
        }
    }

    /// Fails when the bin couldn't take the folder as it is.
    internal static List<FileSystemInfo> LinksIn(string folder, string real)
    {
        var (found, todo) = (new List<FileSystemInfo>(), new Stack<(string Folder, string Real)>([(folder, real)]));
        while (todo.TryPop(out var at))
        {
            using var held = Files.Hold(at.Folder, at.Real) ?? throw new IOException($"{Path.GetFileName(at.Folder)} was replaced by a link or another folder.");
            foreach (var entry in new DirectoryInfo(at.Folder).EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) found.Add(entry);
                else if (entry.FullName.Length > RecycleBin.Longest) throw new IOException("Some paths in it are too long for the bin. Open the folder to delete it yourself.");
                else if (entry is DirectoryInfo) todo.Push((entry.FullName, Path.Combine(at.Real, entry.Name)));
        }
        return found;
    }
}
