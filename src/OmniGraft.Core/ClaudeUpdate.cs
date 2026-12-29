using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace OmniGraft.Core;

/// <summary>The main process of a Claude that is open. Without a version for a Claude that isn't a package, whose updates Windows knows nothing of.</summary>
public sealed record ClaudeMain(int Id, DateTimeOffset Started, Version? Version)
{
    /// The version of one that its .exe installer put there.
    public Version? SetUp { get; init; }
}

public sealed record ClaudeRun(Account Account, ClaudeMain Main);

/// <summary>A Claude that ended. Asked means that OmniGraft was told to close it.</summary>
public sealed record ClaudeExit(Account Account, Version? Version, DateTimeOffset At, bool Asked = false);

/// <summary>What is known after a Claude has ended. Installs are the times when Windows began to install a Claude and closed it for that,
/// or null when its log can't be read. Tried are the accounts that were opened already, whatever came of it.</summary>
public sealed record UpdateFacts(IReadOnlyList<ClaudeExit> Exits, IReadOnlyList<DateTimeOffset>? Installs, Version? Installed, DateTimeOffset InstalledSince,
    IReadOnlyList<ClaudeRun> Open, IReadOnlyList<Account> Tried, DateTimeOffset Now)
{
    /// The last start of each account that was seen, whether it is still open or not.
    public IReadOnlyList<ClaudeRun> Seen { get; init; } = [];
}

public enum UpdateMove { Nothing, Wait, Open, Done }

/// <summary>What to do now. Closed are the extra accounts that the update closed, and Stray is a main Claude that opened although it wasn't open before.</summary>
public sealed record UpdateStep(UpdateMove Move)
{
    public IReadOnlyList<Account> Open { get; init; } = [];
    public IReadOnlyList<Account> Closed { get; init; } = [];
    public ClaudeRun? Stray { get; init; }
    /// All that the update closed, the main one too, so they were open together.
    public IReadOnlyList<Account> Together { get; init; } = [];
    /// Nothing is left to open.
    public bool IsSettled { get; init; }
}

/// <summary>An update of the packaged Claude closes every account that is open, and brings back only the main one.
/// This tells such an ending from every other, and which accounts to open again.</summary>
public static class ClaudeUpdate
{
    /// Where Windows' own log has the installation, seen from the ending. In the updates seen, a Claude began to close within a second of it,
    /// and everything had ended 56 seconds after it at the latest. One that ended seconds before it was closed by the person.
    public static readonly TimeSpan LogBefore = TimeSpan.FromSeconds(120), LogAfter = TimeSpan.FromSeconds(2);
    /// How long to look for it, as it may be written down later than the time it bears.
    public static readonly TimeSpan LooksInLogFor = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan InstallsWithin = TimeSpan.FromMinutes(5);
    /// Claude can open its main account by a task, 75 seconds later, and another tool may open the accounts it brought.
    public static readonly TimeSpan OpensAfter = TimeSpan.FromSeconds(10), OthersOpenWithin = TimeSpan.FromSeconds(90);

    public static UpdateStep Next(UpdateFacts facts)
    {
        if (facts.Exits.Count == 0 || facts.Installs is null) return new(UpdateMove.Nothing);
        var since = facts.Now - facts.Exits.Max(e => e.At);
        var byInstall = facts.Exits.Where(e => !e.Asked && e.Version is not null && facts.Installs.Any(i => i >= e.At - LogBefore && i <= e.At + LogAfter)).ToList();
        if (byInstall.Count == 0) return new(since <= LooksInLogFor ? UpdateMove.Wait : UpdateMove.Nothing);
        var ended = byInstall.Where(e => facts.Installed > e.Version).ToList();
        if (ended.Count == 0) return new(since <= InstallsWithin ? UpdateMove.Wait : UpdateMove.Nothing);

        var closed = ended.Where(e => !e.Account.IsDefault).OrderBy(e => e.At).DistinctBy(e => e.Account.DataDir).ToList();
        if (closed.Count == 0) return new(UpdateMove.Nothing);
        // One that came back, in whatever way, and isn't open any more was closed by the person.
        closed.RemoveAll(e => !facts.Open.Any(r => IsSame(r.Account, e.Account)) && CameBack(e, facts));
        var main = facts.Open.FirstOrDefault(r => r.Account.IsDefault);
        // One that the person had closed just before counts as closed.
        var mainWasOpen = byInstall.Any(e => e.Account.IsDefault);
        var missing = closed.Where(e => !facts.Open.Any(r => IsSame(r.Account, e.Account)) && !facts.Tried.Any(a => IsSame(a, e.Account))).ToList();
        var due = missing.Where(e => facts.Now >= (e.At > facts.InstalledSince ? e.At : facts.InstalledSince)
            + (e.Account.Imported || mainWasOpen && main is null ? OthersOpenWithin : OpensAfter)).ToList();
        var stray = !mainWasOpen && main?.Main.Started > ended.Min(e => e.At) ? main : null;
        return new(due.Count > 0 ? UpdateMove.Open
            // A main Claude that opens by that task is still to come.
            : missing.Count > 0 || !mainWasOpen && main is null && facts.Now < facts.InstalledSince + OthersOpenWithin ? UpdateMove.Wait : UpdateMove.Done)
        {
            Open = due.Select(e => e.Account).ToList(), Closed = closed.Select(e => e.Account).ToList(), Stray = stray, IsSettled = missing.Count == 0,
            Together = ended.Select(e => e.Account).ToList(),
        };
    }

    private static bool CameBack(ClaudeExit exit, UpdateFacts facts) => facts.Seen.Any(r => IsSame(r.Account, exit.Account) && r.Main.Started > exit.At)
        || facts.Exits.Any(e => IsSame(e.Account, exit.Account) && e.At > exit.At);

    /// The name or the choices of an account can change while it is open.
    public static bool IsSame(Account a, Account b) => a.Provider == b.Provider && a.DataDir == b.DataDir;

    public const string Log = "Microsoft-Windows-AppXDeploymentServer/Operational";
    public static string Query(DateTimeOffset since) =>
        $"*[System[EventID=603 and TimeCreated[@SystemTime>='{since.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)}']]]";

    /// When Windows began to install Claude, by one entry of its log. Null for any other entry, and for one in a form that isn't known.
    /// An entry also names the person and the PC, so nothing else of it leaves this.
    public static DateTimeOffset? InstallAt(string xml)
    {
        XElement entry;
        try { entry = XElement.Parse(xml); }
        catch (XmlException) { return null; }
        string? Data(string name) => entry.Descendants().FirstOrDefault(e => e.Name.LocalName == nameof(Data) && (string?)e.Attribute(nameof(e.Name)) == name)?.Value;
        const int register = 20, closesTheApp = 1;
        return entry.Descendants().FirstOrDefault(e => e.Name.LocalName == "EventID")?.Value == "603"
            && Data(nameof(Path)) is { } family && Apps.ClaudeFamilies.Contains(family, StringComparer.OrdinalIgnoreCase)
            && int.TryParse(Data("DeploymentOperation"), NumberStyles.None, CultureInfo.InvariantCulture, out var operation) && operation == register
            && long.TryParse(Data("Flags"), NumberStyles.None, CultureInfo.InvariantCulture, out var flags) && (flags & closesTheApp) != 0
            && DateTimeOffset.TryParse((string?)entry.Descendants().FirstOrDefault(e => e.Name.LocalName == "TimeCreated")?.Attribute("SystemTime"),
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null;
    }
}
