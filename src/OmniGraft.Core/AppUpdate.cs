using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace OmniGraft.Core;

/// <summary>The main process of an account that is open. Without a version for a Claude that isn't a package, whose updates Windows knows nothing of.</summary>
public sealed record AppMain(int Id, DateTimeOffset Started, Version? Version)
{
    /// The version of one that its .exe installer put there.
    public Version? SetUp { get; init; }
}

public sealed record AppRun(Account Account, AppMain Main);

/// <summary>An account that ended. Asked means that OmniGraft was told to close it.</summary>
public sealed record AppExit(Account Account, Version? Version, DateTimeOffset At, bool Asked = false);

/// <summary>What is known after accounts of one app have ended. Installs are the times when Windows began to install the app and closed it for that,
/// or null when its log can't be read. Tried are the accounts that were opened already, whatever came of it.</summary>
public sealed record UpdateFacts(IReadOnlyList<AppExit> Exits, IReadOnlyList<DateTimeOffset>? Installs, Version? Installed, DateTimeOffset InstalledSince,
    IReadOnlyList<AppRun> Open, IReadOnlyList<Account> Tried, DateTimeOffset Now)
{
    /// The last start of each account that was seen, whether it is still open or not.
    public IReadOnlyList<AppRun> Seen { get; init; } = [];
    /// The person opened the main one here, so it says nothing about the update.
    public bool MainByHand { get; init; }
}

public enum UpdateMove { Nothing, Wait, Open, Done }

/// <summary>What to do now. Closed are the accounts that the update closed, for Claude only the extra ones, and Stray is a main one that opened although it wasn't open before.</summary>
public sealed record UpdateStep(UpdateMove Move)
{
    public IReadOnlyList<Account> Open { get; init; } = [];
    public IReadOnlyList<Account> Closed { get; init; } = [];
    public AppRun? Stray { get; init; }
    /// All that the update closed, the main one too, so they were open together.
    public IReadOnlyList<Account> Together { get; init; } = [];
    /// Nothing is left to open.
    public bool IsSettled { get; init; }
}

/// <summary>An update of the packaged Claude, of ChatGPT or of Antigravity closes every account that is open, and brings back only the main one.
/// This tells such an ending from every other, and which accounts to open again.</summary>
public static class AppUpdate
{
    /// Where Windows' own log has the installation, seen from the ending. In the updates seen, a Claude began to close within a second of it,
    /// and everything had ended 56 seconds after it at the latest. One that ended seconds before it was closed by the person.
    public static readonly TimeSpan LogBefore = TimeSpan.FromSeconds(120), LogAfter = TimeSpan.FromSeconds(2);
    /// How long to look for it, as it may be written down later than the time it bears.
    public static readonly TimeSpan LooksInLogFor = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan InstallsWithin = TimeSpan.FromMinutes(5);
    /// Claude can open its main account by a task, 75 seconds later, and another tool may open the accounts it brought.
    public static readonly TimeSpan OpensAfter = TimeSpan.FromSeconds(10), OthersOpenWithin = TimeSpan.FromSeconds(90);

    /// Antigravity's installer isn't in Windows' log. It ends all accounts within a second, some seconds after the one in which somebody clicked,
    /// and had the new program in place 11 seconds later on a quick PC. One that ended long before the last was closed by the person.
    public static readonly TimeSpan EndTogether = TimeSpan.FromSeconds(20), ReplacedWithin = TimeSpan.FromMinutes(3);

    /// ChatGPT was back 18 seconds after its update, and nothing says which account it opens then.
    private static TimeSpan WaitsOf(Provider app) => app == Provider.ChatGpt ? TimeSpan.FromSeconds(30) : OpensAfter;

    /// Whether Windows itself installs the app, and writes it down.
    public static bool IsLogged(Provider app) => app != Provider.Antigravity;

    /// Those that the installer can have ended. Once the newer version is there, one that ran in it already ended for another reason.
    private static List<AppExit> EndedTogether(UpdateFacts facts)
    {
        var all = facts.Exits.Where(e => !e.Asked && e.Version is not null).ToList();
        var old = all.Any(e => facts.Installed > e.Version) ? all.Where(e => facts.Installed > e.Version).ToList() : all;
        return old.Where(e => old.Max(o => o.At) - e.At <= EndTogether).ToList();
    }

    public static UpdateStep Next(UpdateFacts facts)
    {
        if (facts.Exits.Count == 0) return new(UpdateMove.Nothing);
        var app = facts.Exits[0].Account.Provider;
        var isLogged = IsLogged(app);
        if (isLogged && facts.Installs is null) return new(UpdateMove.Nothing);
        var since = facts.Now - facts.Exits.Max(e => e.At);
        var byInstall = !isLogged ? EndedTogether(facts) : facts.Exits.Where(e => !e.Asked && e.Version is not null && facts.Installs!.Any(i => i >= e.At - LogBefore && i <= e.At + LogAfter)).ToList();
        if (byInstall.Count == 0) return new(isLogged && since <= LooksInLogFor ? UpdateMove.Wait : UpdateMove.Nothing);
        var ended = byInstall.Where(e => facts.Installed > e.Version).ToList();
        if (ended.Count == 0) return new(since <= (isLogged ? InstallsWithin : ReplacedWithin) ? UpdateMove.Wait : UpdateMove.Nothing);

        // Whoever has only the main one sees the app itself come back.
        if (ended.All(e => e.Account.IsDefault)) return new(UpdateMove.Nothing);
        // Claude always opens its main account itself. The others do so too, as far as was seen, but nothing says that they always do.
        var closed = ended.Where(e => app != Provider.Claude || !e.Account.IsDefault).OrderBy(e => e.At).DistinctBy(e => e.Account.DataDir ?? "").ToList();
        // One that came back, in whatever way, and isn't open any more was closed by the person.
        closed.RemoveAll(e => !facts.Open.Any(r => IsSame(r.Account, e.Account)) && CameBack(e, facts));
        var main = facts.Open.FirstOrDefault(r => r.Account.IsDefault);
        // One that the person had closed just before counts as closed.
        var mainWasOpen = byInstall.Any(e => e.Account.IsDefault);
        var missing = closed.Where(e => !facts.Open.Any(r => IsSame(r.Account, e.Account)) && !facts.Tried.Any(a => IsSame(a, e.Account))).ToList();
        var due = missing.Where(e => facts.Now >= (e.At > facts.InstalledSince ? e.At : facts.InstalledSince)
            + (e.Account.Imported || e.Account.IsDefault || mainWasOpen && main is null ? OthersOpenWithin : WaitsOf(app))).ToList();
        // Antigravity's installer opens the main one after a click. When it doesn't come, the installer may have run because the person quit the app,
        // and nobody can tell which accounts they wanted closed. So they are only offered.
        if (!isLogged && (facts.MainByHand || !facts.Seen.Concat(facts.Open).Any(r => r.Account.IsDefault && r.Main.Started > ended.Max(e => e.At))))
        {
            if (facts.Now < facts.InstalledSince + OthersOpenWithin) return new(UpdateMove.Wait);
            due = missing = [];
        }
        var stray = !mainWasOpen && main?.Main.Started > ended.Min(e => e.At) ? main : null;
        return new(due.Count > 0 ? UpdateMove.Open
            // A main one that opens by that task is still to come.
            : missing.Count > 0 || !mainWasOpen && main is null && facts.Now < facts.InstalledSince + OthersOpenWithin ? UpdateMove.Wait : UpdateMove.Done)
        {
            Open = due.Select(e => e.Account).ToList(), Closed = closed.Select(e => e.Account).ToList(), Stray = stray, IsSettled = missing.Count == 0,
            Together = ended.Select(e => e.Account).ToList(),
        };
    }

    private static bool CameBack(AppExit exit, UpdateFacts facts) => facts.Seen.Any(r => IsSame(r.Account, exit.Account) && r.Main.Started > exit.At)
        || facts.Exits.Any(e => IsSame(e.Account, exit.Account) && e.At > exit.At);

    /// The name or the choices of an account can change while it is open.
    public static bool IsSame(Account a, Account b) => a.Provider == b.Provider && a.DataDir == b.DataDir;

    public const string Log = "Microsoft-Windows-AppXDeploymentServer/Operational";
    public static string Query(DateTimeOffset since) =>
        $"*[System[EventID=603 and TimeCreated[@SystemTime>='{since.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)}']]]";

    /// When Windows began to install the app and closed it for that, by one entry of its log. Null for any other entry, and for one in a form that isn't known.
    /// An entry also names the person and the PC, so nothing else of it leaves this.
    public static DateTimeOffset? InstallAt(string xml, Provider app = Provider.Claude)
    {
        XElement entry;
        try { entry = XElement.Parse(xml); }
        catch (XmlException) { return null; }
        string? Data(string name) => entry.Descendants().FirstOrDefault(e => e.Name.LocalName == nameof(Data) && (string?)e.Attribute(nameof(e.Name)) == name)?.Value;
        // By force for every app that uses it, as Claude asks, or for this one, as ChatGPT does.
        const int register = 20, closesTheApp = 0x1 | 0x40;
        return entry.Descendants().FirstOrDefault(e => e.Name.LocalName == "EventID")?.Value == "603"
            && Data(nameof(Path)) is { } family && (app == Provider.Claude ? Apps.ClaudeFamilies : Apps.ChatGptFamilies).Contains(family, StringComparer.OrdinalIgnoreCase)
            && int.TryParse(Data("DeploymentOperation"), NumberStyles.None, CultureInfo.InvariantCulture, out var operation) && operation == register
            && long.TryParse(Data("Flags"), NumberStyles.None, CultureInfo.InvariantCulture, out var flags) && (flags & closesTheApp) != 0
            && DateTimeOffset.TryParse((string?)entry.Descendants().FirstOrDefault(e => e.Name.LocalName == "TimeCreated")?.Attribute("SystemTime"),
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null;
    }
}
