using OmniGraft.Core;

namespace OmniGraft.App;

internal partial class DemoBackend
{
    /// For pictures: false goes on until it is stopped.
    public bool Measures { get; init; } = true;
    public bool MeasuringFails { get; init; }
    private readonly HashSet<string> cleaned = [], recycled = [];

    private static SpaceUse Use(double conversations = 0, double caches = 0, double app = 0, double extensions = 0, double browser = 0, double copies = 0, double other = 0, int days = 1)
    {
        static long Of(double megabytes) => (long)(megabytes * 1024 * 1024);
        return new(new Dictionary<SpaceKind, long>
        {
            [SpaceKind.Conversations] = Of(conversations), [SpaceKind.Caches] = Of(caches), [SpaceKind.AppFiles] = Of(app), [SpaceKind.Extensions] = Of(extensions),
            [SpaceKind.Browser] = Of(browser), [SpaceKind.Copies] = Of(copies), [SpaceKind.Other] = Of(other),
        }, new Dictionary<CacheKind, long> { [CacheKind.Pages] = Of(caches * 3 / 4), [CacheKind.Scripts] = Of(caches / 8), [CacheKind.Graphics] = Of(caches / 8) }, 1000, 0, DateTimeOffset.Now.AddDays(-days));
    }

    private static SpaceUse UseOf(Account account) => Id(account) switch
    {
        "Claude/default" => Use(9840, 188, 8960, 690, 0, 0, 260), "Claude/work" => Use(2210, 412, 655, 184, 96, 0, 41), "Claude/studio" => Use(640, 96, 330, 0, 0, 0, 12),
        "ChatGpt/default" => Use(171, 604, 2030, 3170, 0, 0, 122), "ChatGpt/work" => Use(88, 341, 1650, 74, 0, 0, 30), "ChatGpt/research" => Use(12, 228, 0, 74, 0, 0, 9), "ChatGpt/laptop" => Use(7, 58, 0, 0, 0, 0, 3),
        // Nothing of these is known to be a cache.
        "Kimi/default" => Use(210, 0, 164, 12, 0, 0, 9), "Kimi/studio" => Use(0, 0, 0, 0, 0, 0, 1), "Grok/default" => Use(86, 0, 312, 24, 0, 0, 14), "Grok/work" => Use(140, 0, 6, 0, 0, 0, 11),
        _ => Use(290, 57, 48, 0, 0, 0, 18),
    };

    private AccountSpace SpaceOf(Account account)
    {
        var use = UseOf(account);
        lock (gate) if (cleaned.Contains(Id(account))) use = use with { Kinds = use.Kinds.Where(k => k.Key != SpaceKind.Caches).ToDictionary(), Caches = new Dictionary<CacheKind, long>() };
        return new(account, use, []);
    }

    public SpaceReport MeasureSpace(IReadOnlyList<Account> accounts, IProgress<SpaceReport> progress, CancellationToken cancel)
    {
        SpaceReport Report(int count, bool isWhole) => new(accounts.Take(count).Select(SpaceOf).ToList(), isWhole ? OwnUse() : SpaceUse.None, isWhole ? LeftFolders() : [], isWhole, TimeSpan.FromSeconds(isWhole ? 14 : 5),
            isWhole ? 84_210 : 31_874) { OwnKinds = isWhole ? OwnNow() : new Dictionary<OwnKind, long>(), At = isWhole ? null : accounts.FirstOrDefault(a => a.Name == "studio") };
        if (MeasuringFails) throw new UnauthorizedAccessException();
        if (Measures) return Report(accounts.Count, true);
        progress.Report(Report(2, false));
        cancel.WaitHandle.WaitOne();
        return Report(2, false);
    }

    private List<LeftSpace> LeftFolders()
    {
        lock (gate) return new LeftSpace[]
        {
            new(@"C:\Users\you\.omnigraft\profiles\claude\old-client", Provider.Claude, "old-client", Use(410, 96, 330, 0, 0, 0, 8, days: 95), true),
            new(@"C:\Users\you\.omnigraft\profiles\chatgpt\trial", Provider.ChatGpt, "trial", Use(0, 41, 0, 0, 0, 0, 2, days: 160), false),
            new(@"C:\Users\you\.omnigraft\profiles\antigravity\long-paths", Provider.Antigravity, "long-paths", Use(120, 30, 0, 0, 0, 0, 4, days: 40) with { Links = 2 }, true) { IsTooLong = true },
        }.Where(l => HasMany || !l.IsTooLong).Where(l => !recycled.Contains(l.Folder)).ToList();
    }

    public CleanResult DeleteCaches(Account account)
    {
        lock (gate) return open.Contains(Id(account)) ? new(0, 0, [Providers.Label(account.Provider)]) { Caches = UseOf(account).Caches } : new(cleaned.Add(Id(account)) ? UseOf(account).Of(SpaceKind.Caches) : 0, 0, []);
    }

    public void ShowLeftFolder(string folder) => throw new GraftException(Phrase.Of("The demo has no folders to show."));
    public void RecycleLeft(string folder) { lock (gate) recycled.Add(folder); }

    /// For the picture of the question.
    internal static IReadOnlyList<CacheLine> CacheLines(IEnumerable<Account> accounts) =>
        accounts.Select(a => new AccountSpace(a, UseOf(a), [])).OrderByDescending(s => s.CanFree).Select(s => new CacheLine(s, s.Account.IsDefault && s.Account.Provider == Provider.Claude || s.Account.Name == "work" && s.Account.Provider == Provider.Claude)).ToList();
}
