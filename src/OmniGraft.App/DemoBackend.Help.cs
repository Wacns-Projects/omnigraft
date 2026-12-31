using System.Net.Http;
using OmniGraft.Core;

namespace OmniGraft.App;

internal partial class DemoBackend
{
    /// For pictures.
    public bool StartIsBlocked { get; init; }
    public void ShowStartupApps() => throw new GraftException(Phrase.Of("The demo doesn’t open the settings of Windows."));
    public bool CanTakeLinks => true;
    /// For pictures.
    public HashSet<LinkApp> LinksTaken { get; init; } = [];
    public bool MayOfferAnyLinks { get; init; }
    public bool TakesLinks(LinkApp app) => LinksTaken.Contains(app);
    public void TakeLinks(LinkApp app, bool on) { if (on) LinksTaken.Add(app); else LinksTaken.Remove(app); }
    public bool? HasLinks(LinkApp app) => false;
    public bool MayOfferLinks(LinkApp app) => MayOfferAnyLinks;
    public void AskForLinks(LinkApp app) { }
    public void ShowDefaultApps() => throw new GraftException(Phrase.Of("The demo doesn’t open the settings of Windows."));
    public bool FromSetup => true;
    public void OpenPage(string page) => throw new GraftException(Phrase.Of("The demo opens no browser."));

    public Checkup CheckUp() => new(
    [
        new(Provider.Claude, @"C:\Program Files\Claude\claude.exe", "1.24012.3", new(1, 24310, 0), @"C:\Users\you\.local\bin\claude.exe", "2.3.41"),
        new(Provider.ChatGpt, @"C:\Program Files\ChatGPT\ChatGPT.exe", "26.1215.4120.0", null, @"C:\Users\you\bin\codex.exe", "0.151.0"),
        new(Provider.Antigravity, null, null, null, null, null),
        .. HasNewer ? new AppCheck[]
        {
            new(Provider.Kimi, null, null, null, @"C:\Users\you\.kimi-code\bin\kimi.exe", "0.61.0"), new(Provider.Grok, null, null, null, @"C:\Users\you\.grok\bin\grok.exe", "1.4.2"),
        } : [new(Provider.Kimi, null, null, null, null, null), new(Provider.Grok, null, null, null, null, null)],
    ], @"C:\Users\you\.omnigraft", true, new("edge", "Microsoft Edge", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"), 7, null);

    /// Which made-up answer the health check gives, for pictures.
    public string Health { get; init; } = "";

    /// The real check with a made-up PC, so that its words are the real ones too.
    public async Task<HealthResult> CheckHealthAsync(Action<int> done, Action<Exception> failed, CancellationToken cancel)
    {
        var (isFine, isOffline) = (Health == "health-fine", Health == "health-offline");
        var apps = CheckUp().Apps;
        return await HealthCheck.RunAsync(new()
        {
            App = p => apps.First(a => a.App == p), Root = () => @"C:\Users\you\.omnigraft", Added = () => Accounts().Where(a => !a.IsDefault && a.Provider != Provider.Antigravity).ToList(), All = () => [],
            Variables = () => isFine ? [] : [(KeyScope.User, "ANTHROPIC_API_KEY"), (KeyScope.Machine, "CLAUDE_CODE_USE_BEDROCK")],
            HasRoom = (_, needed) => isFine || needed < 1L << 30, UsesProxy = _ => false, Now = () => DateTimeOffset.UtcNow, StartIsBlocked = () => false, OfOrganisation = () => ([], []), OpenLogins = () => Health == "health-removed" ? [.. Accounts().Where(a => !a.IsDefault).Take(2)] : [],
            Ask = async (_, stop) =>
            {
                if (Health is "health-running" or "health-stopped") await Task.Delay(Timeout.Infinite, stop);
                if (isOffline) throw new HttpRequestException(HttpRequestError.NameResolutionError);
                return new(System.Net.HttpStatusCode.OK) { Headers = { Date = DateTimeOffset.UtcNow - (isFine ? TimeSpan.Zero : TimeSpan.FromHours(3)) } };
            },
        }, done, cancel, failed);
    }

    public void CloseLogins(IReadOnlyList<Account> accounts) { }
    private readonly List<RemovedKey> keysOut = [];
    public IReadOnlyList<RemovedKey> RemovedKeys() => Health == "health-removed" && keysOut.Count == 0 ? [new("ANTHROPIC_API_KEY", DateTimeOffset.Now.AddHours(-2))] : [.. keysOut];
    public void RemoveKeys(IReadOnlyList<string> names) => keysOut.AddRange(names.Select(n => new RemovedKey(n, DateTimeOffset.Now)));
    public void PutKeyBack(string name, DateTimeOffset at) => keysOut.RemoveAll(k => k.Name == name && k.At == at);
    public void ShowHealthPlace(HealthPlace place, string? file) => throw new GraftException(Phrase.Of("The demo opens nothing in Windows."));
    public void Log(LogEntry entry) { }
    public int LogRound => 0;
    public void EndLog() { }
    public void ShowLogFolder() => throw new GraftException(Phrase.Of("The demo writes no log."));
    public IReadOnlyList<string> LastOfLog(int lines) =>
    [
        "2026-12-25 09:02:11  app  started", "2026-12-25 09:14:40  app  usage check failed, ChatGPT account 4be21c: HttpRequestException 503 in Usage.ReadChatGptAsync < LiveBackend.ReadUsage",
        "2026-12-25 09:15:02  app  account opened, Claude account 91d0fa", "2026-12-25 09:31:27  app  problem, UnauthorizedAccessException 0x80070005 in AccountStore.Rename < MainModel.RenameAsync",
    ];

    /// In megabytes. They add up to what OmniGraft itself takes.
    private static readonly Dictionary<OwnKind, double> OwnMegabytes = new()
    {
        [OwnKind.Kept] = 128, [OwnKind.Deleted] = 41, [OwnKind.Exports] = 36, [OwnKind.Counts] = 27, [OwnKind.Lists] = 0.4, [OwnKind.Backups] = 0.3, [OwnKind.Speech] = 182, [OwnKind.Logs] = 0.9, [OwnKind.Leftovers] = 2.1, [OwnKind.Notices] = 0.1, [OwnKind.Dictations] = 0.1, [OwnKind.Other] = 0.2,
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
