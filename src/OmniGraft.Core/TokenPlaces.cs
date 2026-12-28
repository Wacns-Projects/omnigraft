namespace OmniGraft.Core;

/// <summary>A .claude or .codex folder of no account here, such as one of an old PC, whose chats the person wants counted.</summary>
public sealed record TokenPlace(Provider Provider, string Name, string Folder)
{
    /// For counting only. It is in no list of accounts, and nothing opens, reads the limits of or removes it.
    public Account ToAccount() => new() { Provider = Provider, Name = Name, DataDir = Folder, HomeDir = Folder, IsPlace = true };
}

/// <summary>Finds and checks the folders in TokenChoices.Places. Sign-ins in them are never opened.</summary>
public static class TokenPlaces
{
    private static string NotHere => Phrase.Of("Only folders on this PC can be used, not those on a network or inside Linux.");
    private static string Elsewhere => Phrase.Of("Only folders on this PC can be used, not those on a network.");

    // By the text alone: looking for one of the others could start Linux or wait for another computer.
    internal static bool HasDrive(string path) =>
        path.Length > 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/' && !path.Contains('\0');

    internal static bool IsLocal(string path) => HasDrive(path) && new DriveInfo(path[..1]).DriveType != DriveType.Network;

    /// Such as on a drive that isn't connected, or in a Linux that doesn't run. What was counted of it before still holds. This can take a moment.
    public static bool IsGone(Account account) => (account.IsPlace || account.LimitsOnly || account.IsPersonsFolder)
        && !((Wsl.Split(account.HomeDir) is var (linux, _) ? Wsl.Runs(linux) : IsLocal(account.HomeDir!)) && Directory.Exists(account.HomeDir));

    /// The Linux it is in, or null.
    public static string? LinuxOf(string folder) => Wsl.Split(folder)?.Name;

    /// The places to count beside these accounts. One that an account uses by now, or that another place holds, is left out, or its chats would count twice.
    public static IReadOnlyList<Account> Accounts(TokenChoices choices, IEnumerable<Account> accounts)
    {
        if (choices.Places.Count == 0) return [];
        var (counted, found) = (Folders(accounts), new List<Account>());
        foreach (var place in choices.Places.Select(p => p.ToAccount()))
        {
            if (Overlapping(place.HomeDir!, counted) is not null) continue;
            found.Add(place);
            counted.Add((place, Real(place.HomeDir!)));
        }
        return found;
    }

    /// Which app the folder's chats are of, and its real path.
    public static (Provider Provider, string Folder) Look(string folder)
    {
        folder = Wsl.Split(folder) is var (linux, path) ? InLinux(linux, path) : Local(folder, Elsewhere);
        try
        {
            if (HoldsClaude(folder)) return (Provider.Claude, folder);
            if (TokenRecords.Files(new TokenPlace(Provider.ChatGpt, "", folder).ToAccount()).Any(f => f.File.Name.StartsWith("rollout-"))) return (Provider.ChatGpt, folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"{folder} couldn't be read.") + " " + e.Message); }
        throw new GraftException(Phrase.Of("No chats of Claude Code or Codex were found there. Choose the .claude or .codex folder itself, and one that isn't kept online only."));
    }

    /// The real path of a folder on this PC. Refuses any other before looking for it.
    internal static string Local(string folder, string? refusal = null)
    {
        if (!IsLocal(folder)) throw new GraftException(refusal ?? NotHere);
        folder = Real(folder);
        return IsLocal(folder) ? folder : throw new GraftException(refusal ?? NotHere);
    }

    private static string InLinux(string name, string path)
    {
        // Linux sees the drives of Windows there, and their folders would count twice.
        if (path.Split('\\') is ["mnt", { Length: 1 }, ..]) throw new GraftException(Phrase.Of("This folder is on a drive of Windows. Choose it there instead."));
        if (!Wsl.Runs(name)) throw new GraftException(Phrase.Of($"Linux ({name}) isn't running. Start it, then add the folder again."));
        return $@"\\wsl$\{name}\{path}";
    }

    /// Any folder can have one called projects, so there have to be chats where Claude Code puts them.
    private static bool HoldsClaude(string folder)
    {
        var projects = new DirectoryInfo(Path.Combine(folder, "projects"));
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        return projects.Exists && !Files.IsLink(folder) && !Files.IsLink(projects.FullName)
            && projects.EnumerateDirectories("*", options).Any(d => d.EnumerateFiles("*.jsonl", options).Any());
    }

    /// Adds what Look found, with a name made from its path.
    public static TokenChoices With(TokenChoices choices, Provider provider, string folder, IReadOnlyList<Account> accounts)
    {
        var places = choices.Places.Select(p => p.ToAccount()).ToList();
        if (Overlapping(folder, Folders([.. accounts, .. places])) is { } other)
            throw new GraftException(Phrase.Of($"This folder is the same as, inside or around one of {Providers.Label(other.Provider)} ({other.Name}), which is counted already."));
        return choices with { Places = [.. choices.Places, new(provider, NameFor(folder, provider, accounts.Concat(places)), folder)] };
    }

    /// A name made from a folder's path that none of these accounts has.
    internal static string NameFor(string folder, Provider provider, IEnumerable<Account> accounts)
    {
        var own = Path.GetFileName(folder);
        // "D:\Old PC\.claude" is better known as "Old PC".
        if (own.ToLowerInvariant() is ".claude" or ".codex") own = Path.GetFileName(Path.GetDirectoryName(folder)) ?? "";
        if (!own.Any(char.IsAsciiLetterOrDigit)) own = "folder";
        return ClaudeGraft.AccountName(own, accounts.Where(a => a.Provider == provider).Select(a => a.Name));
    }

    /// The account that uses this folder, or one inside or around it. The usual accounts of Claude and ChatGPT are always asked too.
    internal static Account? UserOf(string folder, IEnumerable<Account> accounts) => Overlapping(folder, Folders(accounts));

    public static TokenChoices Without(TokenChoices choices, TokenPlace place) => choices with { Places = choices.Places.Where(p => !IsSame(p, place)).ToList() };

    public static TokenChoices Renamed(TokenChoices choices, TokenPlace place, string name, IEnumerable<Account> accounts)
    {
        var others = choices.Places.Where(p => !IsSame(p, place)).Select(p => p.ToAccount());
        name = AccountStore.CheckName([.. accounts, .. others], place.Provider, name);
        return choices with { Places = choices.Places.Select(p => IsSame(p, place) ? p with { Name = name } : p).ToList() };
    }

    /// An account can use the folder by now, such as when CLAUDE_CONFIG_DIR was changed. Its counts are then in the same file.
    public static bool SharesCounts(TokenPlace place, IEnumerable<Account> accounts) =>
        accounts.Append(Account.Default(place.Provider)).Any(a => a.Provider == place.Provider && Files.Same(TokenRecords.Home(a), place.Folder));

    public static bool IsSame(TokenPlace one, TokenPlace other) => one.Provider == other.Provider && Files.Same(one.Folder, other.Folder);

    internal static bool IsUsable(TokenPlace? place) =>
        place is { Name: not null, Folder: not null } && AppParts.HasSessions(place.Provider) && place.Name.Trim().Length > 0 && (HasDrive(place.Folder) || Wsl.Stored(place.Folder) == place.Folder);

    /// Where the accounts' tools keep chats, and the usual ones even when their app isn't there.
    private static List<(Account Account, string Folder)> Folders(IEnumerable<Account> accounts) =>
        accounts.Concat([Account.Default(Provider.Claude), Account.Default(Provider.ChatGpt)]).Where(a => AppParts.HasSessions(a.Provider))
            .SelectMany(a => new[] { TokenRecords.Home(a), a.Provider == Provider.Claude ? a.DataDir ?? Usage.DefaultClaudeData() : null }
                .OfType<string>().Distinct().Select(f => (a, Real(f)))).ToList();

    private static Account? Overlapping(string folder, List<(Account Account, string Folder)> counted)
    {
        folder = Real(folder);
        return counted.FirstOrDefault(c => Files.Same(c.Folder, folder) || Files.IsInside(folder, c.Folder) || Files.IsInside(c.Folder, folder)).Account;
    }

    /// Without links and short names, by which one folder can have several paths.
    public static string Real(string path) => IsLocal(path) ? Files.Real(path) : Files.Full(path);
}
