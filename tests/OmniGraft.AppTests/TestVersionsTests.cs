using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using OmniGraft.App;
using Velopack.Locators;
using Velopack.Sources;
using Xunit;

namespace OmniGraft.AppTests;

/// Versions that aren't out for everybody yet, and those for another processor.
public sealed class TestVersionsTests : IDisposable
{
    public TestVersionsTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private readonly FakeBackend backend = new();
    private readonly string folder = Directory.CreateTempSubdirectory("og-tests-").FullName;
    private DateTimeOffset time = AppTests.Now;
    public void Dispose() => Directory.Delete(folder, true);

    /// What GitHub answers, for Velopack's own way of reading it.
    private sealed class GitHub(params (string Version, bool IsTest)[] releases) : IFileDownloader
    {
        /// One that came out while GitHub had no ARM PCs.
        public string? WithoutArm { get; init; }
        public List<string> Asked { get; } = [];
        private static string Package(string version, string channel) => $"OmniGraft-{version}{(channel == "win" ? "" : "-" + channel)}-full.nupkg";
        public Task<string> DownloadString(string url, IDictionary<string, string>? headers = null, double timeout = 30)
        {
            Asked.Add(url);
            object Asset(string version, string name) => new { name, url = $"https://api.github.com/{version}/{name}", browser_download_url = $"https://github.com/{version}/{name}" };
            var day = AppTests.Now;
            // As GitHub: ten at most, the newest first.
            return Task.FromResult(JsonSerializer.Serialize(releases.Take(10).Select(r => new
            {
                name = r.Version, prerelease = r.IsTest, published_at = day = day.AddDays(-1),
                assets = new[] { "win", "win-arm64" }.Where(c => c == "win" || r.Version != WithoutArm).SelectMany(c => new[] { Asset(r.Version, $"releases.{c}.json"), Asset(r.Version, Package(r.Version, c)) }),
            })));
        }
        public Task<byte[]> DownloadBytes(string url, IDictionary<string, string>? headers = null, double timeout = 30)
        {
            Asked.Add(url);
            var parts = url.Split('/');
            var (version, channel) = (parts[^2], parts[^1]["releases.".Length..^".json".Length]);
            return Task.FromResult(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { Assets = new[] { new { PackageId = "OmniGraft", Version = version, Type = "Full", FileName = Package(version, channel), SHA1 = "00", SHA256 = "00", Size = 1 } } })));
        }
        public Task DownloadFile(string url, string targetFile, Action<int> progress, IDictionary<string, string>? headers = null, double timeout = 30, CancellationToken cancelToken = default)
        {
            Asked.Add(url);
            return File.WriteAllTextAsync(targetFile, "x", cancelToken);
        }
    }

    private TestVelopackLocator Installed(string version, string channel) =>
        new("OmniGraft", version, Directory.CreateDirectory(Path.Combine(folder, "packages")).FullName, folder, folder, Path.Combine(folder, "Update.exe"), channel);

    /// Copies that are installed already read the releases with exactly this source and these names.
    [Theory]
    [InlineData("0.7.25", "0.8.0")]
    [InlineData("0.8.0", null)]
    public async Task A_copy_from_before_never_finds_a_test_version_or_one_for_ARM(string runs, string? finds)
    {
        var github = new GitHub(("0.9.1", true), ("0.9.0", true), ("0.8.0", false), ("0.7.25", false));
        var updates = new Updates(Installed(runs, "win"), source: new GithubSource(Updates.Project, null, prerelease: false, github));
        Assert.Equal(finds, await updates.FindAsync());
        Assert.DoesNotContain(github.Asked, a => a.Contains("arm64") || a.Contains("0.9."));
    }

    [Theory]
    [InlineData("0.7.25", false, "0.8.0")]
    [InlineData("0.7.25", true, "0.9.1")]
    // Never back to a lower one, whichever way it was chosen.
    [InlineData("0.9.1", false, null)]
    [InlineData("0.9.1", true, null)]
    [InlineData("0.9.0", true, "0.9.1")]
    public async Task Test_versions_are_found_only_when_they_are_chosen(string runs, bool chosen, string? finds)
    {
        var github = new GitHub(("0.9.1", true), ("0.9.0", true), ("0.8.0", false), ("0.7.25", false));
        var updates = new Updates(Installed(runs, "win"), source: new ReleaseSource(() => chosen, github));
        Assert.Equal(finds, await updates.FindAsync(chosen));
    }

    [Fact]
    public async Task Leaving_the_test_versions_counts_at_the_next_look_and_the_next_normal_one_comes()
    {
        var chosen = true;
        var github = new GitHub(("0.9.2", false), ("0.9.1", true), ("0.8.0", false));
        var updates = new Updates(Installed("0.9.1", "win"), source: new ReleaseSource(() => chosen, github));
        chosen = false;
        Assert.Equal("0.9.2", await updates.FindAsync());
        github = new(("0.9.1", true), ("0.8.0", false));
        updates = new Updates(Installed("0.8.0", "win"), source: new ReleaseSource(() => chosen, github));
        chosen = true;
        Assert.Equal("0.9.1", await updates.FindAsync(true));
        chosen = false;
        Assert.Null(await updates.FindAsync());
        Assert.False(updates.HasDownload());
    }

    [Fact]
    public async Task A_copy_for_ARM_stays_with_its_own_packages()
    {
        var github = new GitHub(("0.9.0", false), ("0.8.0", false));
        var updates = new Updates(Installed("0.8.0", "win-arm64"), source: new ReleaseSource(() => false, github));
        Assert.Equal("0.9.0", await updates.FindAsync());
        // It isn't what the list says, and is thrown away. What counts is which one was asked for.
        await Assert.ThrowsAnyAsync<Exception>(() => updates.DownloadAsync(_ => { }, default));
        Assert.EndsWith("/0.9.0/OmniGraft-0.9.0-win-arm64-full.nupkg", github.Asked[^1]);
        Assert.DoesNotContain(github.Asked, a => a.EndsWith("releases.win.json"));
        Assert.Equal(("releases.win-arm64.json", "releases.win.json"), (OmniGraft.Core.Releases.ListFor(Architecture.Arm64), OmniGraft.Core.Releases.ListFor(Architecture.X64)));
    }

    [Fact]
    public async Task A_copy_for_ARM_passes_over_a_release_without_its_files()
    {
        foreach (var (channel, finds) in new[] { ("win-arm64", "0.8.5"), ("win", "0.9.0") })
        {
            var github = new GitHub(("0.9.0", false), ("0.8.5", false), ("0.8.0", false)) { WithoutArm = "0.9.0" };
            Assert.Equal(finds, await new Updates(Installed("0.8.0", channel), source: new ReleaseSource(() => false, github)).FindAsync());
        }
    }

    private MainModel Start(Action<Settings>? choose = null)
    {
        choose?.Invoke(backend.LoadSettings());
        return new(backend, () => time);
    }

    private static async Task Until(Func<bool> done) { for (var i = 0; !done(); i++) { Assert.True(i < 1000); await Task.Delay(5); } }

    [Fact]
    public async Task Choosing_them_looks_at_once_and_leaving_takes_the_offer_away_for_good()
    {
        backend.TestVersion = "9.1.0";
        var model = Start();
        await model.CheckForUpdateAsync();
        Assert.Equal("", model.UpdateOffer);
        model.GetsTestVersions = true;
        await Until(() => model.UpdateIsReady && model.CanUpdate);
        Assert.Equal(("OmniGraft 9.1.0 is ready. Restart to install it.", "9.1.0", true), (model.UpdateOffer, model.Settings.FoundVersion, model.Settings.FoundWithTests));

        var dropped = backend.Dropped;
        model.GetsTestVersions = false;
        await Until(() => model.CanUpdate && backend.Dropped > dropped);
        Assert.Equal(("", false, ""), (model.UpdateOffer, model.UpdateIsReady, model.Settings.FoundVersion));
        // Nor at the next start.
        Assert.Equal("", Start().UpdateOffer);
    }

    [Fact]
    public async Task A_download_that_runs_is_stopped_and_not_offered_again()
    {
        (backend.TestVersion, backend.DownloadEnds) = ("9.1.0", new());
        var model = Start(s => s.TestVersions = true);
        var work = model.CheckForUpdateAsync();
        await Until(() => model.CanCancelDownload);
        model.GetsTestVersions = false;
        await work.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(("", false, false), (model.UpdateOffer, model.OffersUpdate, model.UpdateIsReady));
        Assert.DoesNotContain("9.1.0", model.UpdateStatus);
    }

    [Fact]
    public async Task A_download_that_fails_while_it_is_stopped_is_dropped_too_and_nobody_is_told()
    {
        (backend.TestVersion, backend.DownloadEnds, backend.IgnoresCancel) = ("9.1.0", new(), true);
        var model = Start(s => s.TestVersions = true);
        var told = 0;
        model.Alert += (_, _) => told++;
        var work = model.CheckForUpdateAsync();
        await Until(() => model.CanCancelDownload);
        model.GetsTestVersions = false;
        backend.DownloadEnds.SetException(new IOException("The connection was lost."));
        await work.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(("", false, false, 0), (model.UpdateOffer, model.OffersUpdate, model.UpdateIsReady, told));
        Assert.DoesNotContain("9.1.0", model.UpdateStatus);
    }

    /// The choice changes after the answer and before the download, while something else is looked at.
    [Theory]
    [InlineData("package")]
    [InlineData("connection")]
    public async Task Leaving_them_just_before_the_download_begins_stops_it_too(string at)
    {
        backend.TestVersion = "9.1.0";
        var model = Start(s => s.TestVersions = true);
        var told = 0;
        model.Alert += (_, _) => told++;
        using var goesOn = new ManualResetEventSlim();
        var isThere = false;
        backend.LooksAt = what => { if (what != at) return; isThere = true; Assert.True(goesOn.Wait(TimeSpan.FromSeconds(10))); };
        var work = model.CheckForUpdateAsync();
        await Until(() => Volatile.Read(ref isThere));
        model.GetsTestVersions = false;
        goesOn.Set();
        await work.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal((0, "", "", 0), (backend.Downloads, model.UpdateOffer, model.Settings.FoundVersion, told));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Nothing_goes_on_saying_that_the_one_that_was_dropped_waits(bool offline)
    {
        (backend.TestVersion, backend.DownloadEnds) = ("9.1.0", new());
        var model = Start(s => s.TestVersions = true);
        var work = model.CheckForUpdateAsync();
        await Until(() => model.CanCancelDownload);
        if (offline) model.StaysOffline = true; else model.CancelDownload();
        await work.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains("9.1.0", model.UpdateStatus);
        // Then nothing is looked for by itself, which would take the text away.
        if (!offline) model.Settings.CheckForUpdates = false;
        model.GetsTestVersions = false;
        Assert.DoesNotContain("9.1.0", model.UpdateStatus);
    }

    [Fact]
    public async Task Choosing_them_lets_a_download_go_on()
    {
        (backend.NewVersion, backend.DownloadEnds) = ("9.0.0", new());
        var model = Start();
        var work = model.CheckForUpdateAsync();
        await Until(() => model.CanCancelDownload);
        model.GetsTestVersions = true;
        Assert.True(model.CanCancelDownload);
        backend.DownloadEnds.SetResult();
        await work.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(model.UpdateIsReady);
    }

    [Fact]
    public async Task An_answer_that_was_on_its_way_when_the_choice_changed_does_not_count()
    {
        (backend.TestVersion, backend.CheckAnswer) = ("9.1.0", new());
        var model = Start(s => s.TestVersions = true);
        var work = model.CheckForUpdateAsync();
        await Until(() => backend.UpdateChecks == 1);
        model.GetsTestVersions = false;
        var answer = backend.CheckAnswer;
        backend.CheckAnswer = null;
        answer.SetResult("9.1.0");
        await work.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal((2, ""), (backend.UpdateChecks, model.UpdateOffer));
    }

    /// A reset or a restored backup changes the choice past the switch.
    [Fact]
    public void One_that_was_found_is_not_offered_once_the_choice_is_gone()
    {
        Assert.NotEqual("", Start(s => (s.TestVersions, s.FoundWithTests, s.FoundVersion) = (true, true, "9.1.0")).UpdateOffer);
        var reset = SettingsBackup.Reset(backend.LoadSettings());
        Assert.Equal((false, true, "9.1.0"), (reset.TestVersions, reset.FoundWithTests, reset.FoundVersion));
        Assert.Equal("", Start(s => s.TestVersions = false).UpdateOffer);
    }

    [Fact]
    public async Task Whoever_chose_them_is_looked_for_each_hour()
    {
        backend.TestVersion = "9.1.0";
        var model = Start(s => (s.TestVersions, s.DownloadUpdates) = (true, false));
        await model.CheckForUpdateAsync();
        time = time.AddMinutes(45);
        await model.CheckForUpdateAsync();
        // One look at the small file finds nothing newer.
        Assert.Equal(1, backend.UpdateChecks);
        time = time.AddMinutes(16);
        await model.CheckForUpdateAsync();
        Assert.Equal(2, backend.UpdateChecks);
    }

    [Fact]
    public void The_line_always_says_how_to_get_back()
    {
        Assert.Contains("until a newer one is out for everybody", MainModel.TestNoteOf(true, false));
        Assert.Contains("until a newer version is out for everybody", MainModel.TestNoteOf(true, true));
        Assert.Contains("never goes back to an older one", MainModel.TestNoteOf(false, true));
        Assert.DoesNotContain("test version " + MainModel.VersionNumber, MainModel.TestNoteOf(false, false));
    }
}
