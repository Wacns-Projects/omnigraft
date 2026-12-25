using OmniGraft.Core;

namespace OmniGraft.App;

internal partial class DemoBackend
{
    /// For pictures.
    public bool StartIsBlocked { get; init; }
    public void ShowStartupApps() => throw new GraftException("The demo doesn’t open the settings of Windows.");
    public bool FromSetup => true;
    public void OpenPage(string page) => throw new GraftException("The demo opens no browser.");

    public Checkup CheckUp() => new(
    [
        new(Provider.Claude, @"C:\Program Files\Claude\claude.exe", "1.24012.3", new(1, 24310, 0), @"C:\Users\you\.local\bin\claude.exe", "2.3.41"),
        new(Provider.ChatGpt, @"C:\Program Files\ChatGPT\ChatGPT.exe", "26.1215.4120.0", null, @"C:\Users\you\bin\codex.exe", "0.151.0"),
        new(Provider.Antigravity, null, null, null, null, null),
    ], @"C:\Users\you\.omnigraft", true, new("edge", "Microsoft Edge", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"), 7, null);

    /// In megabytes. They add up to what OmniGraft itself takes.
    private static readonly Dictionary<OwnKind, double> OwnMegabytes = new()
    {
        [OwnKind.Kept] = 128, [OwnKind.Deleted] = 41, [OwnKind.Exports] = 36, [OwnKind.Counts] = 27, [OwnKind.Lists] = 0.4, [OwnKind.Backups] = 0.3, [OwnKind.Speech] = 182, [OwnKind.Logs] = 0.9, [OwnKind.Leftovers] = 2.1, [OwnKind.Notices] = 0.1, [OwnKind.Other] = 0.2,
    };
    private readonly HashSet<OwnKind> ownDeleted = [];

    private Dictionary<OwnKind, long> OwnNow()
    {
        lock (gate) return OwnMegabytes.Where(o => !ownDeleted.Contains(o.Key)).ToDictionary(o => o.Key, o => (long)(o.Value * 1024 * 1024));
    }

    /// For the picture of the question.
    internal static IReadOnlyDictionary<OwnKind, long> OwnFiles => new DemoBackend().OwnNow();

    private SpaceUse OwnUse() => OwnNow() is var own && own.GetValueOrDefault(OwnKind.Speech) is var speech ? SpaceUse.None with { Kinds = new Dictionary<SpaceKind, long> { [SpaceKind.AppFiles] = speech, [SpaceKind.Copies] = own.Values.Sum() - speech }, Files = 900 } : SpaceUse.None;

    public CleanResult DeleteOwn(IReadOnlyCollection<OwnKind> kinds)
    {
        var freed = OwnNow().Where(o => kinds.Contains(o.Key)).Sum(o => o.Value);
        lock (gate) ownDeleted.UnionWith(kinds);
        var now = OwnNow();
        return new(freed, 0, []) { Own = Space.DeletableOwn.ToDictionary(k => k, k => now.GetValueOrDefault(k)) };
    }
}
