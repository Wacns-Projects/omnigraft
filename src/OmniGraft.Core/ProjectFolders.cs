using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>A folder that is tied to an account. Account is null when that one isn't in the list any more, and Name is what it was called.</summary>
/// <param name="Lost">The real folder it led to when it was tied, when it can't be looked at now or leads elsewhere.</param>
public sealed record ProjectFolder(Provider App, string Folder, Account? Account, string Name, string? Lost = null);

/// <summary>Which account is used in which folder and in all below it, for each app, in projects.json and, for NewerApps, in a file beside it. Nothing is written into the folders themselves.</summary>
public sealed class ProjectFolders(AccountStore store)
{
    private sealed record Entry(string App, string Account, DateTimeOffset Created, string Name, string Folder, string Real)
    {
        public bool Is(Account account) => AccountKey.Fits(account, App, Account, Created);
    }
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private string PlaceFor(bool isNewer) => Path.Combine(store.Root, NewerApps.FileFor("projects.json", isNewer));
    private static bool IsNewer(string app) => Enum.GetValues<Provider>().Any(p => NewerApps.Has(p) && Providers.Key(p) == app);

    private List<Entry> Read() => [.. Read(PlaceFor(false)), .. Read(PlaceFor(true))];

    private static List<Entry> Read(string place)
    {
        try
        {
            if (Files.ReadIfThere(place, new UTF8Encoding(false, throwOnInvalidBytes: true)) is not { } text) return [];
            var all = JsonSerializer.Deserialize<List<Entry>>(text, Json);
            return all is not null && all.All(e => e is { App: not null, Account: not null, Name: not null, Folder: not null, Real: not null } && Enum.GetValues<Provider>().Any(p => Providers.Key(p) == e.App) && Path.IsPathFullyQualified(e.Folder) && Path.IsPathFullyQualified(e.Real)) ? all : throw new JsonException();
        }
        // Never as if there were none, or the work of one account could go to another.
        catch (Exception e) when (e is JsonException or DecoderFallbackException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"{place} can’t be read. It says which account belongs to which folder, so fix it or move it aside."));
        }
    }

    /// Each change is about one app, so only its file is written.
    private void Write(List<Entry> all, Provider app)
    {
        var isNewer = NewerApps.Has(app);
        Files.WriteAtomic(PlaceFor(isNewer), JsonSerializer.Serialize(all.Where(e => IsNewer(e.App) == isNewer), Json));
    }

    /// Without links, so that every way into a folder counts as the same. Another PC isn't asked.
    private static string Real(string folder) => Files.Full(folder) is var full && StartFolder.IsOnDrive(full) ? Files.Real(full) : full;

    /// Where a tie leads now, or null when nobody can say, such as for a link that is gone or a drive that isn't there.
    private static string? Now(Entry entry) => Directory.Exists(entry.Folder) && Real(entry.Folder) is var real && Directory.Exists(real) && !IsLink(real) ? real : null;
    /// One that couldn't be followed is handed back as it is.
    private static bool IsLink(string folder) => new DirectoryInfo(folder).LinkTarget is not null;

    private static IEnumerable<(Entry Entry, string Real, bool IsLost)> Places(Entry entry)
    {
        var now = Now(entry);
        if (now is not null) yield return (entry, now, false);
        if (now is null || !Files.Same(now, entry.Real)) yield return (entry, entry.Real, true);
    }

    private static ProjectFolder Of(Entry entry, IReadOnlyList<Account> accounts)
    {
        var account = accounts.FirstOrDefault(entry.Is);
        return new(Providers.Parse(entry.App), entry.Folder, account, account?.Name ?? entry.Name);
    }

    public IReadOnlyList<ProjectFolder> All()
    {
        var accounts = store.All();
        return Read().Select(e => Of(e, accounts)).OrderBy(f => f.App).ThenBy(f => f.Folder, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// The nearest tied folder at or above this one, also when its account is gone. Null without one.
    public ProjectFolder? At(Provider app, string folder)
    {
        var here = Real(folder);
        // A tie holds where it leads now. The folder it led to before must not fall to one above it without a word, so it counts there too, as lost.
        var nearest = Read().Where(e => e.App == Providers.Key(app)).SelectMany(Places)
            .Where(e => Files.Same(e.Real, here) || Files.IsInside(here, e.Real)).OrderByDescending(e => e.Real.Length).ThenBy(e => e.IsLost).FirstOrDefault();
        return nearest.Entry is null ? null : Of(nearest.Entry, store.All()) with { Lost = nearest.IsLost ? nearest.Real : null };
    }

    /// The account for work in a folder: the one it is tied to, never another one instead, or else the one the person prefers. Then there is no folder.
    public (Account Account, string? Folder) For(Provider app, string folder)
    {
        var (label, key) = (Providers.Label(app), Providers.Key(app));
        if (At(app, folder) is not { } tied) return new PreferredAccounts(store).Of(app) is { } preferred ? (preferred, null) : throw new GraftException($"No {label} account is tied to this folder or to one above it. Name an account, as in 'omnigraft run {key} <name>'"
            + (StartFolder.IsOnDrive(Files.Full(folder)) ? $", or tie one with 'omnigraft project {key} <name>'." : ".") + $" For everywhere: 'omnigraft prefer {key} <name>'.");
        if (tied.Lost is { } lost)
            throw new GraftException($"{tied.Folder} is tied to the {label} account '{tied.Name}' and led to {lost}, but it can't be found now or leads elsewhere. Nothing was started. Name an account, as in 'omnigraft run {key} <name>', or go to {lost} and tie it again with 'omnigraft project {key} <name>'.");
        return tied.Account is { } account ? (account, tied.Folder)
            : throw new GraftException($"{tied.Folder} is tied to the {label} account '{tied.Name}', which isn't in the list any more. Nothing was started. Go to that folder and tie it to another with 'omnigraft project {key} <name>', or run 'omnigraft project {key} --remove'.");
    }

    /// Instead of the account that the same folder was tied to before. Hands back the folder, and the names of other accounts that lost their tie to it.
    public (string Folder, IReadOnlyList<string> From) Tie(Account account, string folder) => store.Alone(() =>
    {
        account.RefuseIfOnlyRead();
        if (!store.IsListed(account)) throw new GraftException(Phrase.Of("This account was removed meanwhile, so nothing was changed."));
        // One part, so that it stays in its order.
        var command = $"omnigraft run {Providers.Key(account.Provider)} {account.Name}";
        if (Path.IsPathFullyQualified(folder) && !StartFolder.IsOnDrive(folder))
            throw new GraftException(Phrase.Of($"A project folder has to be on a drive of this PC. Name the account instead: {command}. Nothing was changed."));
        if (StartFolder.Problem(folder) is { } problem) throw new GraftException($"{problem} {Phrase.Of("Nothing was changed.")}");
        folder = Files.Full(folder);
        var (all, real) = (Read(), Real(folder));
        var lost = Release(all, account.Provider, folder, real, _ => true).Lost.Where(e => !e.Is(account)).ToList();
        var accounts = lost.Count == 0 ? [] : store.All();
        all.Add(new(Providers.Key(account.Provider), account.DataDir ?? "", account.Created, account.Name, folder, real));
        Write(all, account.Provider);
        return (folder, (IReadOnlyList<string>)[.. lost.Select(e => Of(e, accounts).Name).Distinct()]);
    });

    /// Only this folder, not one above it. Says whether it was tied.
    /// <param name="shown">The account that the person saw it tied to. When it is another one by now, nothing is changed. Null unties it from any.</param>
    public bool Untie(Provider app, string folder, Account? shown = null) => store.Alone(() =>
    {
        var all = Read();
        if (!Release(all, app, folder, Real(folder), e => shown is null || e.Is(shown) ? true
            : throw new GraftException(Phrase.Of($"{folder} is tied to “{Of(e, store.All()).Name}” by now, so nothing was changed."))).Found) return false;
        Write(all, app);
        return true;
    });

    /// Takes a folder from the tie it has. One that leads elsewhere by now stays there and only gives up the folder it led to before, so it isn't lost.
    private static (bool Found, List<Entry> Lost) Release(List<Entry> all, Provider app, string folder, string real, Func<Entry, bool> may)
    {
        var (found, lost) = (false, new List<Entry>());
        for (var i = all.Count - 1; i >= 0; i--)
        {
            var (entry, now) = (all[i], Now(all[i]));
            if (entry.App != Providers.Key(app)) continue;
            var isIt = Files.Same(entry.Folder, folder) || Files.Same(now ?? entry.Real, real);
            if (!isIt && !Files.Same(entry.Real, real) || !may(entry)) continue;
            found = true;
            if (isIt) { all.RemoveAt(i); lost.Add(entry); } else all[i] = entry with { Real = now! };
        }
        return (found, lost);
    }

    /// So that the right name is said once the account is gone. By the store, which has its turn already.
    /// <param name="was">Where its data was, when its folder has another name too.</param>
    internal void Renamed(Account account, string? was = null)
    {
        var before = was is null ? account : account with { DataDir = was };
        try
        {
            var all = Read();
            if (all.Any(e => e.Is(before))) Write([.. all.Select(e => e.Is(before) ? e with { Name = account.Name, Account = account.DataDir ?? "" } : e)], account.Provider);
        }
        catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { }
    }
}
