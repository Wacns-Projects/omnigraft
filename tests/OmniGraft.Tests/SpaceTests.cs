using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>All folders are made up. The default accounts are led to folders of the test, so that nothing looks at the real ones.</summary>
public sealed class SpaceTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    private readonly HashSet<string> running = [];
    private readonly Space space;
    private readonly List<string> recycled = [];
    private string? usualData;
    private readonly Dictionary<(string, EnvironmentVariableTarget), string> variables = [];

    public SpaceTests()
    {
        store = StoreAt(temp.At("own"));
        space = SpaceWith(a => running.Contains(a.Name));
        Wsl.RunningForTests.Value = () => throw new InvalidOperationException("It asked for Linux.");
    }

    private AccountStore StoreAt(string root) => new(root) { Variable = (name, from) => variables.GetValueOrDefault((name, from)), Usual = UsualOf };
    private Space.Usual UsualOf(Provider app) => new([usualData ?? temp.At("usual", Providers.Key(app), "data")], [temp.At("usual", Providers.Key(app), "home"), temp.At("usual", Providers.Key(app), "other-home")]);
    private Space SpaceWith(Func<Account, bool> runs, Action<string>? emptying = null) =>
        new(store, UsualOf, runs) { Emptying = emptying };

    public void Dispose() { Wsl.RunningForTests.Value = null; temp.Dispose(); }

    private sealed class Told(Action<SpaceReport> action) : IProgress<SpaceReport> { public void Report(SpaceReport value) => action(value); }
    private SpaceReport Measure(CancellationToken cancel = default, Action<SpaceReport>? told = null) => space.Measure(store.All(), new Told(told ?? (_ => { })), cancel);
    private static string Put(int size, params string[] parts)
    {
        var file = Path.Combine(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, new byte[size]);
        return file;
    }

    [Fact]
    public void The_cache_that_Kimi_from_npm_keeps_can_be_deleted_and_nothing_beside_it()
    {
        usualData = temp.At("kimi-code");
        var (cache, other) = (Put(50, usualData, "compile", "a", "b.bin"), Put(5, usualData, "other", "c"));
        var kimi = Account.Default(Provider.Kimi);
        Assert.Equal(50, space.Measure([kimi], new Told(_ => { }), default).Accounts.Single().CanFree);
        Assert.Equal(50, space.Clean(kimi).Freed);
        Assert.Equal((false, true), (File.Exists(cache), File.Exists(other)));
    }

    [Fact]
    public void It_says_which_account_it_is_at_and_not_only_its_name()
    {
        var account = Made();
        var seen = new List<SpaceReport>();
        Measure(told: seen.Add);
        Assert.Contains(seen, r => r is { At: { } at, Now: "" } && at == account);
        Assert.DoesNotContain(seen, r => r.Now.Contains(account.Name));
    }

    /// An account whose app was used once.
    private Account Made(string name = "work", Provider app = Provider.Claude)
    {
        var account = store.Add(app, name);
        Put(10, account.DataDir!, "Local State");
        return account;
    }

    private static readonly string[] OfData = ["ShaderCache", "GrShaderCache", "GraphiteDawnCache"], OfProfile = ["Cache", "Shared Dictionary", "Code Cache", "GPUCache", "DawnWebGPUCache", "DawnGraphiteCache"];
    public static TheoryData<string> Caches
    {
        get
        {
            var all = new TheoryData<string>();
            foreach (var name in OfData) all.Add(name);
            foreach (var place in new[] { "", "Default/", "Profile 2/", "Partitions/x/", "Default/Partitions/y/" }) foreach (var name in OfProfile) all.Add(place + name);
            return all;
        }
    }

    /// Everything beside the caches that must stay, by kinds of thing.
    private static readonly string[] Kept =
    [
        "Local State", "Preferences", "config.json", "claude_desktop_config.json", "Network/Cookies", "Local Storage/leveldb/1.ldb", "Session Storage/1.log", "IndexedDB/a/1.ldb", "Service Worker/CacheStorage/1", "Service Worker/ScriptCache/1",
        "WebStorage/1/CacheStorage/1", "Login Data", "Claude Extensions/one/Cache/1.js", "Default/Extensions/a/Cache/1.js", "vm_bundles/x/sessiondata.vhdx", "local-agent-mode-sessions/Cache/1.json", "claude-code/1/claude.exe", "component_crx_cache/1",
        "Partitions/x/Network/Cookies", "Partitions/x/deeper/Cache/1", "Default/History", "Default/Cached/1", "Profile x/Cache/1", "Unknown/Cache/1", "Cache2/1", "GPUPersistentCache/1", "Cache.old/1",
    ];

    [Theory, MemberData(nameof(Caches))]
    public void EachCacheIsDeletedAndEverythingBesideItStays(string cache)
    {
        var account = Made();
        foreach (var file in Kept) Put(7, account.DataDir!, file);
        Put(9, account.HomeDir!, "projects", "a", "Cache", "1.jsonl");
        Put(9, account.HomeDir!, "Cache", "1");
        Put(100, account.DataDir!, cache, "deep", "er", "data_1");
        File.SetAttributes(Put(50, account.DataDir!, cache, "index"), FileAttributes.ReadOnly);
        var measured = Measure().Accounts.Single(a => a.Account.Name == "work");
        Assert.Equal((150, 150), (measured.Use.Of(SpaceKind.Caches), measured.CanFree));

        var result = space.Clean(account);

        Assert.Equal((150L, 0, 0), (result.Freed, result.Stayed, result.Open.Count));
        Assert.False(Directory.Exists(Path.Combine(account.DataDir!, cache)));
        Assert.All(Kept, file => Assert.True(File.Exists(Path.Combine(account.DataDir!, file)), file));
        Assert.True(File.Exists(Path.Combine(account.HomeDir!, "projects", "a", "Cache", "1.jsonl")));
        Assert.True(File.Exists(Path.Combine(account.HomeDir!, "Cache", "1")));
        Assert.Equal(0, Measure().CanFree);
    }

    [Fact]
    public void AFolderThatIsNoAppsFolderHasNoCaches()
    {
        var account = store.Add(Provider.Claude, "work");
        var file = Put(100, account.DataDir!, "Cache", "1");
        Assert.Equal(0, Measure().CanFree);
        Assert.Equal(0, space.Clean(account).Freed);
        Assert.True(File.Exists(file));
        Assert.Equal(100, Measure().Accounts.Single(a => a.Account.Name == "work").Use.Of(SpaceKind.Other));
    }

    [Fact]
    public void TheDefaultAccountAndTheOwnBrowserAreCleanedByTheSameList()
    {
        var usual = temp.At("usual", "claude", "data");
        foreach (var name in new[] { "Local State", "Cache/1", "Cookies" }) Put(10, usual, name);
        var account = Made();
        var browser = Path.Combine(OwnBrowser.FolderOf(account), "edge");
        foreach (var name in new[] { "Local State", "Default/Cache/1", "Default/Network/Cookies" }) Put(10, browser, name);
        var measured = Measure();
        Assert.Equal(20, measured.CanFree);
        Assert.Equal(20, measured.Accounts.Single(a => a.Account.Name == "work").Use.Of(SpaceKind.Browser));
        Assert.Equal((10L, 10L), (space.Clean(Account.Default(Provider.Claude)).Freed, space.Clean(account).Freed));
        Assert.True(File.Exists(Path.Combine(usual, "Cookies")) && File.Exists(Path.Combine(browser, "Default/Network/Cookies")));
    }

    [Fact]
    public void AnotherToolsFolderIsNeverCleaned()
    {
        var folder = temp.Folder("other", ".claude");
        temp.File("{}", "other", ".claude", ".credentials.json");
        foreach (var name in new[] { "Local State", "Cache/1" }) Put(10, folder, name);
        var account = store.Watch(folder, _ => new HashSet<string>());
        Assert.Equal((0L, 10L), (Measure().CanFree, Measure().Accounts.Single(a => a.Account.LimitsOnly).Use.Of(SpaceKind.Caches)));
        Assert.Throws<GraftException>(() => space.Clean(account));
        Assert.True(File.Exists(Path.Combine(folder, "Cache", "1")));
    }

    [Theory]
    [InlineData("runs")]
    [InlineData("holds its folder")]
    public void AnOpenAppKeepsItsCaches(string how)
    {
        var account = Made();
        var file = Put(10, account.DataDir!, "Cache", "1");
        if (how == "runs") running.Add("work");
        using (how == "runs" ? null : new FileStream(Path.Combine(account.DataDir!, "lockfile"), FileMode.Create, FileAccess.Write, FileShare.Read))
            Assert.Equal((0L, "Claude"), (space.Clean(account).Freed, string.Join('|', space.Clean(account).Open)));
        Assert.True(File.Exists(file));
        running.Clear();
        Assert.Equal(10, space.Clean(account).Freed);
    }

    [Fact]
    public void NothingIsDeletedWhenWindowsCantSayWhatRuns()
    {
        var account = Made();
        var file = Put(10, account.DataDir!, "Cache", "1");
        Assert.Throws<GraftException>(() => new Space(store, _ => new([], [temp.At("none")]), _ => throw new GraftException("It can't be told.")).Clean(account));
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void AnOpenBrowserKeepsItsCachesAndTheAppsGo()
    {
        var account = Made();
        Put(10, account.DataDir!, "Cache", "1");
        var browser = Path.Combine(OwnBrowser.FolderOf(account), "chrome");
        foreach (var name in new[] { "Local State", "Default/Cache/1" }) Put(10, browser, name);
        using var held = new FileStream(Path.Combine(browser, "lockfile"), FileMode.Create, FileAccess.Write, FileShare.Read);
        var result = space.Clean(account);
        Assert.Equal((10L, "Its own browser"), (result.Freed, string.Join('|', result.Open)));
        Assert.True(File.Exists(Path.Combine(browser, "Default/Cache/1")));
    }

    [Fact]
    public void ACacheWithAFileInUseStaysWholeAndTheOthersGo()
    {
        var account = Made();
        string[] files = [Put(10, account.DataDir!, "Cache", "a"), Put(10, account.DataDir!, "Cache", "b", "locked"), Put(10, account.DataDir!, "Cache", "c")];
        Put(30, account.DataDir!, "GPUCache", "1");
        using (new FileStream(files[1], FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            var result = space.Clean(account);
            Assert.Equal((30L, 1), (result.Freed, result.Stayed));
            Assert.All(files, f => Assert.True(File.Exists(f)));
        }
        Assert.Equal(30, space.Clean(account).Freed);
    }

    [Fact]
    public void WhatAnInterruptedDeletionLeftIsMeasuredAndGoesTheNextTime()
    {
        var account = Made();
        var locked = Put(10, account.DataDir!, "Cache.removing", "locked");
        Put(20, account.DataDir!, "Cache.removing", "z", "1");
        Put(5, account.DataDir!, "Cache", "1");
        Assert.Equal(35, Measure().CanFree);
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            // The rest goes on after the one in use, and the new cache waits until its name is free.
            Assert.Equal((20L, 2), (space.Clean(account) is var result ? result.Freed : 0, result.Stayed));
            Assert.Equal(15, Measure().CanFree);
        }
        Assert.Equal(15, space.Clean(account).Freed);
        Assert.False(Path.Exists(Path.Combine(account.DataDir!, "Cache.removing")));
    }

    [Theory]
    [InlineData("Cache")]
    [InlineData("Default")]
    [InlineData("Partitions")]
    [InlineData("Partitions/x")]
    [InlineData("Cache/inside")]
    [InlineData("Unknown")]
    public void LinksAreNeitherMeasuredNorCleaned(string link)
    {
        var account = Made();
        string[] outside = [.. new[] { "1", "Cache/1", "x/Cache/1" }.Select(n => Put(1000, temp.At("outside"), n))];
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(account.DataDir!, link))!);
        Files.CreateJunction(Path.Combine(account.DataDir!, link), temp.At("outside"));
        Assert.Equal((10L, 0L), (Measure().Total - ListSize, Measure().CanFree));
        space.Clean(account);
        Assert.All(outside, f => Assert.True(File.Exists(f), f));
    }

    private long ListSize => new DirectoryInfo(store.Root).GetFiles().Sum(f => f.Length);

    /// Puts a link to a folder outside in the place of this one, as someone does who moves it to another drive.
    private string[] Replace(string folder)
    {
        string[] outside = [Put(1000, temp.At("outside"), "1"), Put(1000, temp.At("outside"), "deep", "2")];
        Directory.Move(folder, temp.At("moved"));
        Files.CreateJunction(folder, temp.At("outside"));
        return outside;
    }

    [Theory]
    [InlineData("Cache")]
    [InlineData("Cache.removing")]
    public void ACacheThatBecomesALinkWhileProgramsAreLookedAtIsLeftAlone(string name)
    {
        var account = Made();
        var cache = Path.Combine(account.DataDir!, name);
        Put(10, cache, "1");
        Put(10, account.DataDir!, "GPUCache", "1");
        string[] outside = [];
        var result = SpaceWith(_ => { outside = Replace(cache); return false; }).Clean(account);
        Assert.All(outside, f => Assert.True(File.Exists(f), f));
        Assert.True(Files.IsLink(cache));
        Assert.Contains($"“{name}” was replaced", result.Problem);
        Assert.Equal((0L, true), (result.Freed, File.Exists(Path.Combine(account.DataDir!, "GPUCache", "1"))));
    }

    [Theory]
    [InlineData("deep")]
    [InlineData("")]
    public void AFolderThatBecomesALinkWhileItIsEmptiedStopsIt(string part)
    {
        var account = Made();
        Put(10, account.DataDir!, "Cache", "1");
        Put(10, account.DataDir!, "Cache", "deep", "2");
        Put(10, account.DataDir!, "GPUCache", "1");
        string[] outside = [];
        var at = Files.Full(Path.Combine(account.DataDir!, "Cache.removing", part));
        var result = SpaceWith(_ => false, f => { if (f == at) outside = Replace(at); }).Clean(account);
        Assert.Equal(2, outside.Length);
        Assert.All(outside, f => Assert.True(File.Exists(f), f));
        Assert.NotNull(result.Problem);
        // Both have their names again.
        Assert.True(Files.IsLink(Path.Combine(account.DataDir!, "Cache", part)));
        Assert.True(File.Exists(Path.Combine(account.DataDir!, "GPUCache", "1")));
        Assert.Empty(Directory.GetDirectories(account.DataDir!, "*.removing"));
    }

    [Fact]
    public void AnAccountThatChangedSinceTheMeasuringIsntCleaned()
    {
        var folder = temp.Folder("other", ".claude");
        temp.File("{}", "other", ".claude", ".credentials.json");
        string[] files = [Put(10, folder, "Local State"), Put(10, folder, "Cache", "1")];
        var before = store.Import(Provider.Claude, "work", folder);
        store.Remove(Provider.Claude, "work", deleteData: false);
        Assert.Contains("removed or changed", Assert.Throws<GraftException>(() => space.Clean(before)).Message);
        store.Watch(folder, _ => new HashSet<string>());
        Assert.Throws<GraftException>(() => space.Clean(before));
        // Removed while Windows is asked what runs.
        var account = Made("late");
        var file = Put(10, account.DataDir!, "Cache", "1");
        Assert.Contains("removed or changed", SpaceWith(_ => { store.Remove(Provider.Claude, "late", deleteData: false); return false; }).Clean(account).Problem);
        Assert.All([.. files, file], f => Assert.True(File.Exists(f), f));
        // Another name is no other account.
        account = Made("last");
        Put(10, account.DataDir!, "Cache", "1");
        store.Rename(Provider.Claude, "last", "best");
        Assert.Equal(10, space.Clean(account).Freed);
    }

    /// Puts an account into the list that couldn't be added here.
    private void List(Account account)
    {
        Directory.CreateDirectory(store.Root);
        File.WriteAllText(Path.Combine(store.Root, "accounts.json"), System.Text.Json.JsonSerializer.Serialize(store.Saved().Append(account)));
    }

    [Theory]
    [InlineData("data")]
    [InlineData("")]
    public void AnAccountBehindALinkIsLeftAlone(string part)
    {
        var account = Made();
        Put(10, account.DataDir!, "Cache", "1");
        var folder = Files.Full(Path.Combine(Path.GetDirectoryName(account.DataDir!)!, part));
        Directory.Move(folder, temp.At("elsewhere"));
        Files.CreateJunction(folder, temp.At("elsewhere"));
        var measured = Measure().Accounts.Single(a => a.Account.Name == "work");
        Assert.Equal((0L, 0L), (measured.Use.Total, measured.CanFree));
        Assert.Contains("link", measured.Notes[0]);
        Assert.Equal(0, space.Clean(account).Freed);
        Assert.True(File.Exists(Path.Combine(account.DataDir!, "Cache", "1")));
    }

    [Theory]
    [InlineData(@"\\wsl$\og-none\home\me", "Linux")]
    [InlineData(@"\\wsl.localhost\og-none\home\me", "Linux")]
    [InlineData(@"\\server.example.com\share\me", "another computer")]
    public void FoldersInLinuxOrElsewhereArentLookedAt(string folder, string why)
    {
        var account = Account.Default(Provider.Claude) with { Name = "far", DataDir = folder + @"\data", HomeDir = folder + @"\home" };
        var measured = space.Measure([account, account with { LimitsOnly = true, DataDir = folder, HomeDir = folder }], new Told(_ => { }), default);
        Assert.All(measured.Accounts, a => Assert.Contains(why, a.Notes[0]));
        List(account);
        Assert.Equal(0, space.Clean(account).Freed);
    }

    [Fact]
    public void ThePartsAddUpToEveryFileOnce()
    {
        var (work, codex, agy) = (Made(), Made("team", Provider.ChatGpt), Made("lab", Provider.Antigravity));
        Put(1, work.HomeDir!, "projects", "p", "1.jsonl");
        Put(2, work.HomeDir!, "plugins", "1");
        Put(4, work.HomeDir!, ".credentials.json");
        Put(8, work.DataDir!, "vm_bundles", "x", "1");
        Put(16, work.DataDir!, "Default", "Partitions", "a", "Extensions", "b", "1");
        Put(32, work.DataDir!, "Default", "Partitions", "a", "GPUCache", "1");
        Put(64, codex.HomeDir!, ".tmp", "marketplaces", "1");
        Put(128, agy.HomeDir!, ".gemini", "antigravity", "brain", "a", "1");
        Put(256, Path.GetDirectoryName(work.HomeDir!)!, "home.removing", "1");
        Put(512, store.Root, "kept", "a", "1");
        Put(1024, store.Root, "speech", "model");
        Put(2048, store.Root, "profiles", "claude", "gone", "home", "projects", "1");
        Put(4096, store.Root, "profiles", "stray");
        var report = Measure();
        SpaceUse Of(string name) => report.Accounts.Single(a => a.Account.Name == name).Use;
        Assert.Equal((1L, 32L, 8L, 16 + 2L, 4 + 10 + 256L), (Of("work").Of(SpaceKind.Conversations), Of("work").Of(SpaceKind.Caches), Of("work").Of(SpaceKind.AppFiles), Of("work").Of(SpaceKind.Extensions), Of("work").Of(SpaceKind.Other)));
        Assert.Equal((64L, 128L), (Of("team").Of(SpaceKind.Extensions), Of("lab").Of(SpaceKind.Conversations)));
        Assert.Equal((512 + ListSize, 1024L, 4096L), (report.Own.Of(SpaceKind.Copies), report.Own.Of(SpaceKind.AppFiles), report.Own.Of(SpaceKind.Other)));
        Assert.Equal(("gone", Provider.Claude, 2048L), (Assert.Single(report.Left).Name, report.Left[0].App, report.Left[0].Use.Of(SpaceKind.Conversations)));
        Assert.True(report.IsWhole);
        Assert.All(report.Accounts, a => Assert.Equal(a.Use.Of(SpaceKind.Caches), a.Use.Caches.Values.Sum()));
        Assert.Equal(Directory.GetFiles(store.Root, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length), report.Total);
    }

    [Fact]
    public void Of_Kimi_and_Grok_what_is_known_has_its_kind_and_the_rest_is_only_shown()
    {
        (string Name, SpaceKind Kind)[] kimi =
        [
            ("sessions/a/1.jsonl", SpaceKind.Conversations), ("session_index.jsonl", SpaceKind.Conversations), ("database/1.db", SpaceKind.Conversations), ("user-history/1", SpaceKind.Conversations),
            ("skills/a/SKILL.md", SpaceKind.Extensions), ("plugins/1", SpaceKind.Extensions), ("bin/kimi.exe", SpaceKind.AppFiles), ("logs/1", SpaceKind.AppFiles), ("updates/1", SpaceKind.AppFiles),
            ("credentials/kimi-code.json", SpaceKind.Other), ("config.toml", SpaceKind.Other), ("mcp.json", SpaceKind.Other), ("AGENTS.md", SpaceKind.Other), ("worktrees/a/1", SpaceKind.Other), ("cache/1", SpaceKind.Other), ("something new/1", SpaceKind.Other),
        ],
        grok =
        [
            ("sessions/a/1.jsonl", SpaceKind.Conversations), ("trace-exports/1", SpaceKind.Conversations), ("skills/a/SKILL.md", SpaceKind.Extensions), ("installed-plugins/1", SpaceKind.Extensions), ("marketplace-cache/1", SpaceKind.Extensions),
            ("bin/grok.exe", SpaceKind.AppFiles), ("downloads/1", SpaceKind.AppFiles), ("logs/1", SpaceKind.AppFiles), ("docs/1", SpaceKind.AppFiles),
            ("auth.json", SpaceKind.Other), ("config.toml", SpaceKind.Other), ("mcp_credentials.json", SpaceKind.Other), ("memory/1", SpaceKind.Other), ("worktrees/a/1", SpaceKind.Other), ("upload_queue/1", SpaceKind.Other), ("cache/1", SpaceKind.Other),
        ];
        foreach (var (app, files) in new[] { (Provider.Kimi, kimi), (Provider.Grok, grok) })
        {
            var account = store.Add(app, "work");
            for (var n = 0; n < files.Length; n++) Put(1 << n, [account.HomeDir!, .. files[n].Name.Split('/')]);
            var use = Measure().Accounts.Single(a => a.Account == account).Use;
            foreach (var kind in Enum.GetValues<SpaceKind>()) Assert.Equal((app, kind, files.Select((f, n) => f.Kind == kind ? 1L << n : 0).Sum()), (app, kind, use.Of(kind)));
            // A folder that is called a cache is none that OmniGraft knows.
            Assert.Empty(use.Caches);
        }
        Assert.Equal(0, Measure().CanFree);
    }

    [Fact]
    public void A_folder_that_an_account_of_Kimi_or_Grok_left_says_that_a_sign_in_and_conversations_are_in_it()
    {
        foreach (var (app, file, signIn) in new[] { (Provider.Kimi, "credentials/kimi-code.json", """{"access_token":"made-up","refresh_token":"made-up"}"""), (Provider.Grok, "auth.json", """{"https://auth.x.ai/x":{"auth_mode":"oidc","key":"made-up","refresh_token":"made-up"}}""") })
        {
            var home = store.Add(app, "gone").HomeDir!;
            var saved = Put(1, [home, .. file.Split('/')]);
            File.WriteAllText(saved, signIn);
            Put(512, home, "sessions", "a", "1.jsonl");
            Put(64, home, "config.toml");
            store.Remove(app, "gone", deleteData: false);
            var report = Measure();
            var left = report.Left.Single(l => l.App == app);
            Assert.Equal((true, 512L, 64 + signIn.Length, 0L), (left.HasSignIn, left.Use.Of(SpaceKind.Conversations), left.Use.Of(SpaceKind.Other), report.CanFree));
        }
    }

    [Fact]
    public void BothFoldersOfTheUsualAccountCount()
    {
        Put(1, temp.At("usual", "chatgpt"), "home", "sessions", "1.jsonl");
        Put(2, temp.At("usual", "chatgpt"), "other-home", "sessions", "2.jsonl");
        Assert.Equal(3, Measure().Accounts.Single(a => a.Account is { IsDefault: true, Provider: Provider.ChatGpt }).Use.Of(SpaceKind.Conversations));
    }

    [Fact]
    public void OneFolderOfTwoAccountsCountsOnce()
    {
        var work = Made();
        Put(100, work.HomeDir!, "projects", "1");
        var report = space.Measure([work, work with { Name = "twin" }], new Told(_ => { }), default);
        Assert.Equal([110L, 0L], report.Accounts.Select(a => a.Use.Total));
    }

    [Fact]
    public void AFileWithSeveralNamesCountsOnce()
    {
        var work = Made();
        var file = Put(100, work.HomeDir!, "file-history", "a", "1");
        Directory.CreateDirectory(Path.Combine(work.HomeDir!, "file-history", "b"));
        foreach (var name in new[] { "a/2", "b/1" }) Assert.True(CreateHardLink(Path.Combine(work.HomeDir!, "file-history", name), file, 0));
        // The same size and name, but another file.
        Put(100, work.HomeDir!, "file-history", "c", "1");
        Assert.Equal(200, Measure().Accounts.Single(a => a.Account.Name == "work").Use.Of(SpaceKind.Conversations));
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool CreateHardLink(string link, string file, nint security);

    [Fact]
    public void StoppingHandsBackOnlyWhatWasFinished()
    {
        Made("first");
        var second = Made("second");
        for (var i = 0; i < 50; i++) Put(1, second.HomeDir!, "projects", $"{i}");
        using var stop = new CancellationTokenSource();
        var report = Measure(stop.Token, r => { if (r.Accounts.Any(a => a.Account.Name == "first")) stop.Cancel(); });
        Assert.False(report.IsWhole);
        Assert.Equal("first", report.Accounts[^1].Account.Name);
        Assert.Equal(0, report.Own.Total);
    }

    [Fact]
    public void StoppingDoesntWaitForTheEndOfALargeFolder()
    {
        var work = store.Add(Provider.Claude, "work");
        for (var i = 0; i < 50; i++) Put(1, work.HomeDir!, $"{i}");
        using var stop = new CancellationTokenSource();
        Assert.InRange(Measure(stop.Token, r => { if (r.Files > 0) stop.Cancel(); }).Files, 1, 5);
    }

    private const string Store = @"C:\Program Files\WindowsApps\Claude_2.0.0.0_x64__pzs8sxrjxfjjc\app\claude.exe", Own = @"C:\Users\me\AppData\Local\AnthropicClaude\app-1.0\claude.exe", Command = @"C:\Users\me\.local\bin\claude.exe";

    [Theory]
    [InlineData(Store, "", 1, true, false)]
    [InlineData(Own, "", 1, true, false)]
    [InlineData(Own, @"--user-data-dir=C:\none\work", 1, false, true)]
    [InlineData(Own, "--type=renderer", 1, false, false)]
    [InlineData(Command, "", 1, false, false)]
    // One that Windows doesn't show.
    [InlineData(Command, "", 2, null, null)]
    public void WhetherAnAppIsOpenIsToldForEveryCopyOfItOrNotAtAll(string exe, string option, int running, bool? isDefault, bool? isWork)
    {
        Running.Entry[] all = [new(1, exe, $"\"{exe}\" {option}"), new(2, @"C:\x\ChatGPT.exe", "ChatGPT.exe")];
        var work = Account.Default(Provider.Claude) with { Name = "work", DataDir = @"C:\none\work", HomeDir = @"C:\none\home" };
        bool? Open(Account account) { try { return Space.IsOpen(account, all, running, e => e == Own); } catch (GraftException) { return null; } }
        Assert.Equal((isDefault, isWork), (Open(Account.Default(Provider.Claude)), Open(work)));
    }

    [Fact]
    public void AVeryDeepFolderAndALockedFileAreNoFault()
    {
        var work = Made();
        var deep = work.HomeDir!;
        for (var i = 0; i < 400; i++) deep = Path.Combine(deep, "folder");
        Put(5, deep, "file");
        using var held = new FileStream(Put(6, work.HomeDir!, "locked"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var use = Measure().Accounts.Single(a => a.Account.Name == "work").Use;
        Assert.Equal((21L, 3, 0), (use.Total, use.Files, use.Unread));
        Directory.Move(Path.Combine(work.HomeDir!, "folder"), temp.At("f"));
        Files.DeleteTree(temp.At("f"));
    }

    [Fact]
    public void OnlyFoldersOfNoAccountAreLeftOver()
    {
        var work = Made();
        store.Rename(Provider.Claude, "work", "job");
        Made("gone");
        store.Remove(Provider.Claude, "gone", deleteData: false);
        temp.Folder("own", "profiles", "elsewhere", "x");
        Files.CreateJunction(temp.At("own", "profiles", "claude", "link"), temp.Folder("outside"));
        var gone = temp.At("own", "profiles", "claude", "gone");
        Assert.Equal([gone], store.LeftFolders());

        TokenChoices.Change(store.Root, c => c with { Places = [new(Provider.Claude, "old", Path.Combine(gone, "home"))] });
        Assert.Empty(store.LeftFolders());
        Assert.True(Directory.Exists(work.HomeDir));
    }

    [Fact]
    public void NoFolderIsLeftOverWhileTheListCantBeRead()
    {
        var work = Made();
        File.WriteAllText(Path.Combine(store.Root, "accounts.json"), "[oops");
        Assert.ThrowsAny<GraftException>(store.LeftFolders);
        Assert.ThrowsAny<GraftException>(() => store.RecycleLeft(Path.GetDirectoryName(work.HomeDir!)!, recycled.Add));
        var report = space.Measure([work], new Told(_ => { }), default);
        Assert.Empty(report.Left);
        Assert.NotNull(report.LeftProblem);
        Assert.Empty(recycled);
    }

    [Theory]
    [InlineData("CLAUDE_CONFIG_DIR", EnvironmentVariableTarget.Process, "gone/home")]
    [InlineData("CLAUDE_CONFIG_DIR", EnvironmentVariableTarget.User, "gone")]
    [InlineData("CODEX_HOME", EnvironmentVariableTarget.Machine, "gone/home/deeper")]
    [InlineData("CODEX_HOME", EnvironmentVariableTarget.User, "")]
    [InlineData("CODEX_ELECTRON_USER_DATA_PATH", EnvironmentVariableTarget.Process, "gone/data")]
    // Not a full path, so nobody knows which one it is.
    [InlineData("CODEX_HOME", EnvironmentVariableTarget.Process, null)]
    public void AFolderThatAVariableLeadsToIsInUse(string name, EnvironmentVariableTarget from, string? place)
    {
        var gone = Gone(Provider.Claude);
        Assert.Equal([gone], store.LeftFolders());
        variables[(name, from)] = place is null ? @"gone\home" : temp.At("own", "profiles", "claude", place);
        if (place is null) Assert.Contains(name, Assert.Throws<GraftException>(store.LeftFolders).Message);
        else Assert.Empty(store.LeftFolders());
        Assert.Throws<GraftException>(() => store.RecycleLeft(gone, recycled.Add));
        Assert.Empty(recycled);
        Assert.True(Directory.Exists(gone));
    }

    [Fact]
    public void AFolderOfAnAppsOwnAccountIsInUse()
    {
        var gone = Gone(Provider.Claude);
        foreach (var place in new[] { gone, Path.Combine(gone, "data"), store.Root })
        {
            usualData = place;
            Assert.Empty(store.LeftFolders());
            Assert.Throws<GraftException>(() => store.RecycleLeft(gone, recycled.Add));
        }
        Assert.Empty(recycled);
    }

    [Fact]
    public void AnAccountIsKnownUnderAnotherFormOfItsPath()
    {
        var (work, gone) = (Made(), Gone(Provider.Claude));
        var other = StoreAt(@"\\?\" + store.Root);
        Assert.Equal([@"\\?\" + gone], other.LeftFolders());
        Assert.Throws<GraftException>(() => other.RecycleLeft(Path.GetDirectoryName(work.HomeDir!)!, recycled.Add));
        Assert.Empty(recycled);
    }

    [Theory]
    [InlineData(@"\\server.example.com\share\me", false)]
    [InlineData(@"\\wsl$\og-none\mnt\c\me", false)]
    [InlineData(@"\\wsl$\og-none\home\me", true)]
    public void NothingIsLeftOverWhileAnAccountMayUseItUnderAnotherName(string folder, bool isTold)
    {
        var gone = Gone(Provider.Claude);
        List(Account.Default(Provider.Claude) with { Name = "far", DataDir = folder + @"\data", HomeDir = folder + @"\home" });
        if (isTold) Assert.Equal([gone], store.LeftFolders());
        else Assert.Throws<GraftException>(() => store.RecycleLeft(gone, recycled.Add));
        Assert.Empty(recycled);
    }

    [Fact]
    public void AFolderWithPathsTooLongForTheBinStays()
    {
        var folder = Gone(Provider.Claude);
        Assert.False(Assert.Single(Measure().Left).IsTooLong);
        var file = Put(10, folder, "home", new string('a', 120), new string('b', 120));
        Assert.True(Assert.Single(Measure().Left).IsTooLong);
        Assert.Contains("too long", Assert.Throws<GraftException>(() => store.RecycleLeft(folder, recycled.Add)).Message);
        Assert.Empty(recycled);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void ALeftoverFolderIsEmptyOnlyWhenThatIsCertain()
    {
        Made();
        var folder = temp.Folder("own", "profiles", "claude", "gone", "home");
        Assert.True(Assert.Single(Measure().Left).Use.IsEmpty);
        Put(0, folder, "nothing");
        Assert.False(Assert.Single(Measure().Left).Use.IsEmpty);
        File.Delete(Path.Combine(folder, "nothing"));
        Files.CreateJunction(Path.Combine(Path.GetDirectoryName(folder)!, "data"), temp.Folder("outside"));
        var use = Assert.Single(Measure().Left).Use;
        Assert.Equal((false, 1), (use.IsEmpty, use.Links));
        Assert.False((use with { Links = 0, Unread = 1 }).IsEmpty);
    }

    [Fact]
    public void AFolderThatGoesWhileItIsMeasuredIsntListed()
    {
        var folder = Gone(Provider.Claude);
        Made();
        var report = Measure(told: _ => { if (Directory.Exists(folder)) Directory.Delete(folder, true); });
        Assert.True(report.IsWhole);
        Assert.Empty(report.Left);
    }

    [Fact]
    public void ALinkInThePlaceOfALeftoverFolderIsntLookedInto()
    {
        var link = temp.At("link");
        Files.CreateJunction(link, temp.Folder("outside"));
        Assert.Contains("replaced by a link", Assert.Throws<IOException>(() => AccountStore.LinksIn(link, link)).Message);
        Assert.Empty(AccountStore.LinksIn(temp.At("outside"), Files.Real(temp.At("outside"))));
    }

    [Fact]
    public void NoFolderIsLeftOverWhileTheListIsMissing()
    {
        var folder = Path.GetDirectoryName(Made().HomeDir!)!;
        File.Delete(Path.Combine(store.Root, "accounts.json"));
        Assert.Contains("missing", Assert.Throws<GraftException>(store.LeftFolders).Message);
        Assert.Throws<GraftException>(() => store.RecycleLeft(folder, recycled.Add));
        Assert.Empty(recycled);
        Assert.True(Directory.Exists(folder));
        Assert.NotNull(Measure().LeftProblem);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatIsLeftOverIsDecidedOnlyOnceNobodyChangesTheList(bool deletes)
    {
        var (work, gone) = (Path.GetDirectoryName(Made().HomeDir!)!, Gone(Provider.Claude));
        var list = Path.Combine(store.Root, "accounts.json");
        Task<IReadOnlyList<string>> asked;
        // Another program changes the list, and for a moment it has no accounts.
        using (new FileStream(Path.Combine(store.Root, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            var before = File.ReadAllText(list);
            File.WriteAllText(list, "[]");
            asked = Task.Run(() => { if (deletes) store.RecycleLeft(work, recycled.Add); return store.LeftFolders(); });
            await Task.WhenAny(asked, Task.Delay(500));
            Assert.False(asked.IsCompleted);
            File.WriteAllText(list, before);
        }
        if (deletes) await Assert.ThrowsAsync<GraftException>(() => asked);
        else Assert.Equal([gone], await asked);
        Assert.Empty(recycled);
        Assert.True(Directory.Exists(work));
    }

    private string Gone(Provider app = Provider.Antigravity)
    {
        var account = Made("gone", app);
        Put(10, account.HomeDir!, "file");
        store.Remove(app, "gone", deleteData: false);
        return Path.GetDirectoryName(account.HomeDir!)!;
    }

    [Fact]
    public void ALeftoverFolderGoesToTheBinWithoutItsLinks()
    {
        var folder = Gone();
        var outside = Put(10, temp.At("outside"), "mine");
        Files.CreateJunction(Path.Combine(folder, "home", "Documents"), temp.At("outside"));
        store.RecycleLeft(folder, f => { recycled.Add(f); Assert.True(File.Exists(Path.Combine(f, "home", "file"))); Assert.False(Path.Exists(Path.Combine(f, "home", "Documents"))); });
        Assert.StartsWith(folder + ".", Assert.Single(recycled));
        Assert.False(Directory.Exists(folder));
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public void ALeftoverFolderIsAsItWasWhenTheBinRefuses()
    {
        var folder = Gone();
        Files.CreateJunction(Path.Combine(folder, "home", "Documents"), temp.At("outside", "..", "outside"));
        Put(10, temp.At("outside"), "mine");
        foreach (var problem in new Exception[] { new IOException("Too big."), new InvalidDataException("It can't be packed."), new ArgumentException("A time.") })
            Assert.Contains("so it stays", Assert.Throws<GraftException>(() => store.RecycleLeft(folder, _ => throw problem)).Message);
        Assert.True(File.Exists(Path.Combine(folder, "home", "Documents", "mine")));
        Assert.Equal([folder], store.LeftFolders());
    }

    [Fact]
    public void ALeftoverFolderInUseOrOfAnAccountStays()
    {
        var folder = Gone();
        using (new FileStream(Path.Combine(folder, "home", "file"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            Assert.Contains("is using", Assert.Throws<GraftException>(() => store.RecycleLeft(folder, recycled.Add)).Message);
        var work = Made();
        foreach (var other in new[] { Path.GetDirectoryName(work.HomeDir!)!, work.HomeDir!, temp.Folder("elsewhere"), store.Root, temp.At("own", "profiles") })
            Assert.Throws<GraftException>(() => store.RecycleLeft(other, recycled.Add));
        Assert.Empty(recycled);
        Assert.True(Directory.Exists(folder) && Directory.Exists(work.HomeDir));
    }

    [Fact]
    public void ASignInInALeftoverFolderIsToldOnlyWhenItIsSurelyThere()
    {
        var folder = Gone(Provider.ChatGpt);
        Assert.False(Assert.Single(Measure().Left).HasSignIn);
        File.WriteAllText(Path.Combine(folder, "home", "auth.json"), """{"tokens":{"refresh_token":"made-up"}}""");
        Assert.True(Assert.Single(Measure().Left).HasSignIn);
    }
}
