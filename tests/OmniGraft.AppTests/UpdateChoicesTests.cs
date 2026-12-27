using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using OmniGraft.App;
using Velopack;
using Velopack.Locators;
using Velopack.Logging;
using Velopack.Sources;
using Xunit;

namespace OmniGraft.AppTests;

/// Cancelling a download, skipping a version, and how often to look for one.
public sealed class UpdateChoicesTests : IDisposable
{
    public UpdateChoicesTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private readonly FakeBackend backend = new();
    private readonly List<string> told = [];
    private readonly string folder = Directory.CreateTempSubdirectory("og-updates-").FullName;
    /// A download that should not have begun never ends: the test then fails instead of waiting.
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);
    private DateTimeOffset time = AppTests.Now;
    public void Dispose() => Directory.Delete(folder, true);

    private MainModel Start(Action<Settings>? choose = null)
    {
        choose?.Invoke(backend.LoadSettings());
        var model = new MainModel(backend, () => time);
        model.Alert += (title, _) => told.Add(title);
        return model;
    }

    private static async Task Until(Func<bool> done) { for (var i = 0; !done(); i++) { Assert.True(i < 1000); await Task.Delay(5); } }

    /// Cancels as soon as it can be.
    private static async Task Cancel(MainModel model, Func<Task> begin)
    {
        var work = begin();
        await Until(() => model.CanCancelDownload);
        Assert.Equal((true, false, false), (model.IsDownloading, model.OffersInstall, model.CanUpdate));
        model.CancelDownload();
        Assert.False(model.CanCancelDownload);
        await work.WaitAsync(Soon);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_download_by_itself_can_be_cancelled_and_is_offered_again_but_not_begun_again(bool wasDone)
    {
        (backend.NewVersion, backend.DownloadEnds, backend.IgnoresCancel) = ("9.0.0", new(), wasDone);
        var model = Start();
        if (wasDone) _ = Until(() => model.IsDownloading && !model.CanCancelDownload).ContinueWith(_ => backend.DownloadEnds.SetResult(), TaskScheduler.Default);
        await Cancel(model, () => model.CheckForUpdateAsync());
        Assert.Equal((false, true, true, false), (model.IsDownloading, model.OffersInstall, model.CanUpdate, model.UpdateIsReady));
        Assert.Equal(("Install and restart", "OmniGraft 9.0.0 is available.", "Download cancelled. OmniGraft 9.0.0 is still available.", false), (model.UpdateAction, model.UpdateOffer, model.UpdateStatus, model.UpdateFailed));
        Assert.Equal((1, 1), (backend.Downloads, backend.Dropped));

        // Neither a later check nor one by hand downloads it against the person's will, and nobody is told of what they know.
        time = time.AddHours(13);
        await model.CheckForUpdateAsync().WaitAsync(Soon);
        await model.CheckForUpdateAsync(asked: true).WaitAsync(Soon);
        Assert.Equal((3, 1), (backend.UpdateChecks, backend.Downloads));
        Assert.Empty(told);

        // The button does, and the next version comes by itself again.
        backend.DownloadEnds = null;
        backend.InstallProblem = new("Finish there.");
        await model.UpdateAsync().WaitAsync(Soon);
        Assert.Equal((2, true), (backend.Downloads, model.UpdateIsReady));
        backend.NewVersion = "9.1.0";
        time = time.AddHours(13);
        await model.CheckForUpdateAsync().WaitAsync(Soon);
        Assert.Equal((3, "OmniGraft 9.1.0 is ready. Restart to install it."), (backend.Downloads, model.UpdateOffer));
        Assert.Equal(["OmniGraft 9.1.0 is ready"], told);
    }

    [Fact]
    public async Task A_download_before_installing_can_be_cancelled_and_nothing_is_installed()
    {
        (backend.NewVersion, backend.DownloadEnds) = ("9.0.0", new());
        var model = Start(s => s.DownloadUpdates = false);
        var ends = 0;
        model.ReadyToUpdate += () => ends++;
        await model.CheckForUpdateAsync().WaitAsync(Soon);
        await Cancel(model, model.UpdateAsync);
        Assert.Equal((0, false, "", true, 1), (ends, backend.Installing, model.Settings.Installing, model.OffersInstall, backend.Dropped));
        Assert.StartsWith("Download cancelled.", model.UpdateStatus);
        backend.DownloadEnds = null;
        await model.UpdateAsync().WaitAsync(Soon);
        Assert.Equal((1, true, 2), (ends, backend.Installing, backend.Downloads));
    }

    [Fact]
    public async Task Quitting_during_a_download_is_not_a_cancel()
    {
        (backend.NewVersion, backend.DownloadEnds) = ("9.0.0", new());
        var model = Start();
        var check = model.CheckForUpdateAsync();
        await Until(() => model.CanCancelDownload);
        model.Quit();
        await check.WaitAsync(Soon);
        Assert.DoesNotContain("cancelled", model.UpdateStatus);
        Assert.Equal(0, backend.Dropped);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_skipped_version_is_left_alone_and_the_next_one_is_not(bool downloads)
    {
        backend.NewVersion = "9.0.0";
        var model = Start(s => s.DownloadUpdates = downloads);
        await model.CheckForUpdateAsync().WaitAsync(Soon);
        Assert.Equal(downloads, model.UpdateIsReady);
        Assert.Equal("Skip OmniGraft 9.0.0", model.SkipName);
        told.Clear();
        model.SkipUpdate();
        // What was downloaded is gone, and nothing leads to it any more.
        Assert.Equal((1, "9.0.0"), (backend.Dropped, backend.LoadSettings().SkippedVersion));
        Assert.Equal((false, false, false, true), (model.UpdateIsReady, model.OffersUpdate, model.OffersInstall, model.HasSkipped));
        await model.UpdateAsync().WaitAsync(Soon);
        Assert.False(backend.Installing);

        // Also after a new start, and a look every few minutes doesn't take it for new each time.
        foreach (var next in new[] { model, Start() })
        {
            var (checks, downloaded) = (backend.UpdateChecks, backend.Downloads);
            time = time.AddHours(13);
            await next.CheckForUpdateAsync();
            for (var i = 0; i < 5; i++) { time = time.AddMinutes(15); await next.CheckForUpdateAsync(); }
            Assert.Equal((checks + 1, downloaded), (backend.UpdateChecks, backend.Downloads));
            Assert.Equal((false, true, $"{MainModel.Version}. You skipped 9.0.0."), (next.OffersUpdate, next.HasSkipped, next.UpdateStatus));
            // A check by hand doesn't say that this is the newest.
            await next.CheckForUpdateAsync(asked: true);
            Assert.Equal(("OmniGraft 9.0.0 is out. You skipped it.", false, true, downloaded), (next.UpdateStatus, next.OffersUpdate, next.HasSkipped, backend.Downloads));
            model = next;
        }
        Assert.Empty(told);

        backend.NewVersion = "9.1.0";
        time = time.AddMinutes(15);
        await model.CheckForUpdateAsync().WaitAsync(Soon);
        Assert.Equal((true, false, downloads), (model.OffersUpdate, model.HasSkipped, model.UpdateIsReady));
        Assert.Equal(downloads ? "OmniGraft 9.1.0 is ready" : "OmniGraft 9.1.0 is available", Assert.Single(told));
    }

    [Fact]
    public async Task Skipping_can_be_taken_back_also_later_and_without_a_connection()
    {
        backend.NewVersion = "9.0.0";
        // Before the first check of this start, it is known from the last one.
        var model = Start(s => (s.SkippedVersion, s.UpdatesEvery, s.UpdatesChecked) = ("9.0.0", 7, time));
        await model.CheckForUpdateAsync().WaitAsync(Soon);
        Assert.Equal((0, true, "Offer OmniGraft 9.0.0 again"), (backend.UpdateChecks, model.HasSkipped, model.OfferAgainName));
        backend.CheckAnswer = new();
        backend.CheckAnswer.SetException(new OmniGraft.Core.GraftException("No connection."));
        await model.OfferAgainAsync().WaitAsync(Soon);
        Assert.Equal(("No connection.", true, false, ""), (model.UpdateStatus, model.UpdateFailed, model.HasSkipped, model.Settings.SkippedVersion));
        // The next look doesn't wait for a week.
        backend.CheckAnswer = null;
        time = time.AddMinutes(15);
        await model.CheckForUpdateAsync().WaitAsync(Soon);
        Assert.Equal((true, 1), (model.UpdateIsReady, backend.Downloads));

        model.SkipUpdate();
        await model.OfferAgainAsync().WaitAsync(Soon);
        Assert.Equal((true, 2), (model.UpdateIsReady, backend.Downloads));
    }

    [Fact]
    public async Task A_version_that_is_installed_or_gone_is_not_called_skipped()
    {
        Assert.False(Start(s => s.SkippedVersion = MainModel.VersionNumber).HasSkipped);
        var model = Start(s => s.SkippedVersion = "9.0.0");
        Assert.True(model.HasSkipped);
        await model.CheckForUpdateAsync().WaitAsync(Soon);
        Assert.False(model.HasSkipped);
    }

    [Fact]
    public async Task What_the_quiet_hours_held_about_a_skipped_version_is_not_told()
    {
        backend.NewVersion = "9.0.0";
        var model = Start(s => (s.QuietAtNight, s.QuietFrom, s.QuietTo) = (true, 0, 1439));
        await model.CheckForUpdateAsync().WaitAsync(Soon);
        Assert.Equal(1, model.Quiet.Count);
        model.SkipUpdate();
        model.Settings.QuietAtNight = false;
        model.TellHeld();
        Assert.Empty(told);
    }

    [Theory]
    [InlineData(1, "found")]
    [InlineData(7, "found")]
    [InlineData(7, "ready")]
    [InlineData(7, "quit")]
    [InlineData(7, "cancelled")]
    [InlineData(7, "failed")]
    [InlineData(Settings.OnlyWhenAsked, "ready")]
    [InlineData(0, "ready")]
    public async Task What_is_not_installed_or_skipped_is_offered_again_at_each_start(int every, string how)
    {
        backend.NewVersion = "9.0.0";
        backend.SettingsIn = folder;
        var model = Start();
        model.LooksForUpdates = every;
        model.DownloadsUpdates = how != "found";
        if (how is "quit" or "cancelled") backend.DownloadEnds = new();
        var check = model.CheckForUpdateAsync(asked: every < 0);
        if (backend.DownloadEnds is not null)
        {
            await Until(() => model.CanCancelDownload);
            if (how == "quit") model.Quit(); else model.CancelDownload();
        }
        await check.WaitAsync(Soon);
        if (how == "failed") await model.UpdateAsync().WaitAsync(Soon);
        backend.DownloadEnds = null;
        (var downloads, var checks, backend.Installing) = (backend.Downloads, backend.UpdateChecks, false);

        for (var start = 0; start < 2; start++)
        {
            time = time.AddHours(1);
            model = Start();
            model.SayIfUpdateFailed();
            Assert.Equal((true, true, how == "failed" && start == 0), (model.OffersInstall, model.CanUpdate, model.UpdateFailed));
            // The list of past notifications says so too.
            Assert.NotNull((await new PastNoticesModel(model).LeadAsync(new(Guid.NewGuid(), time, OmniGraft.Core.NoticeKind.Update, "", ""))).Go);
        }
        // Without asking more often than was chosen. What was cancelled or cut off waits for the person.
        if (every != 0)
        {
            await model.CheckForUpdateAsync().WaitAsync(Soon);
            Assert.Equal((checks, 0, downloads), (backend.UpdateChecks, backend.Looks, backend.Downloads));
        }
        // It is looked for anew before it is installed, and not downloaded twice.
        var ends = 0;
        model.ReadyToUpdate += () => ends++;
        await model.UpdateAsync().WaitAsync(Soon);
        Assert.Equal((1, true, checks + 1, how is "ready" or "failed" ? downloads : downloads + 1), (ends, backend.Installing, backend.UpdateChecks, backend.Downloads));
    }

    [Fact]
    public async Task What_was_found_before_the_start_can_be_gone_or_have_a_successor()
    {
        backend.NewVersion = "9.0.0";
        MainModel Later() => Start(s => (s.UpdatesEvery, s.DownloadUpdates) = (7, false));
        await Later().CheckForUpdateAsync().WaitAsync(Soon);
        var model = Later();
        backend.CheckAnswer = new();
        backend.CheckAnswer.SetException(new OmniGraft.Core.GraftException("No connection."));
        await model.UpdateAsync().WaitAsync(Soon);
        Assert.Equal(("No connection.", "OmniGraft 9.0.0 is available.", true, false), (model.UpdateStatus, model.UpdateOffer, model.OffersInstall, backend.Installing));
        (backend.CheckAnswer, backend.NewVersion) = (null, "9.1.0");
        await model.UpdateAsync().WaitAsync(Soon);
        // The person agreed to the other one, so they choose again, and can read about it or skip it first.
        Assert.Equal((false, "", 0), (backend.Installing, model.Settings.Installing, backend.Downloads));
        Assert.Equal(("OmniGraft 9.1.0 is out by now.", "OmniGraft 9.1.0 is available.", false), (model.UpdateStatus, model.UpdateOffer, model.UpdateFailed));
        Assert.Equal(("Skip OmniGraft 9.1.0", true, true), (model.SkipName, model.OffersInstall, model.NewsPage!.EndsWith("/v9.1.0")));
        await model.UpdateAsync().WaitAsync(Soon);
        Assert.Equal((true, "9.1.0"), (backend.Installing, model.Settings.Installing));

        (backend.Installing, backend.NewVersion) = (false, null);
        model = Later();
        Assert.True(model.OffersInstall);
        await model.UpdateAsync().WaitAsync(Soon);
        Assert.Equal((false, false, $"{MainModel.Version} is the newest version."), (backend.Installing, model.OffersUpdate, model.UpdateStatus));
        Assert.False(Later().OffersUpdate);

        // One that was skipped before the first check of a start is deleted and stays away.
        backend.NewVersion = "9.0.0";
        await Later().CheckForUpdateAsync(asked: true).WaitAsync(Soon);
        model = Later();
        model.SkipUpdate();
        Assert.Equal((1, true, false), (backend.Dropped, model.HasSkipped, Later().OffersUpdate));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_version_that_was_withdrawn_is_offered_again_when_it_is_back(bool changed)
    {
        backend.NewVersion = "9.0.0";
        var model = Start();
        await model.CheckForUpdateAsync().WaitAsync(Soon);
        Assert.True(model.UpdateIsReady);
        backend.NewVersion = null;
        await model.CheckForUpdateAsync(asked: true).WaitAsync(Soon);
        Assert.Equal((false, false, null), (model.OffersUpdate, model.UpdateIsReady, backend.OnDisk));
        backend.NewVersion = "9.0.0";
        var answers = 0;
        model.UpdateAnswered += () => answers++;
        await model.CheckForUpdateAsync(asked: true).WaitAsync(Soon);
        Assert.Equal((true, true, 2, 1), (model.OffersInstall, model.UpdateIsReady, backend.Downloads, answers));
        // Asked once more, there is an answer too, also when its contents are others by now.
        if (changed) backend.Published++;
        await model.CheckForUpdateAsync(asked: true).WaitAsync(Soon);
        Assert.Equal((true, changed ? 3 : 2, 2), (model.UpdateIsReady, backend.Downloads, answers));
        // What was damaged since is downloaded again before it is installed.
        backend.OnDisk = null;
        await model.UpdateAsync().WaitAsync(Soon);
        Assert.Equal((true, changed ? 4 : 3), (backend.Installing, backend.Downloads));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Every_press_asks_anew_what_is_out(bool downloads)
    {
        backend.NewVersion = "9.0.0";
        var model = Start(s => s.DownloadUpdates = downloads);
        var ends = 0;
        model.ReadyToUpdate += () => ends++;
        await model.CheckForUpdateAsync().WaitAsync(Soon);
        Assert.Equal(downloads, model.UpdateIsReady);

        // Withdrawn since the check: never installed, and gone from the disk.
        backend.NewVersion = null;
        await model.UpdateAsync().WaitAsync(Soon);
        Assert.Equal((0, false, false, null), (ends, backend.Installing, model.OffersUpdate, backend.OnDisk));
        Assert.Equal(($"{MainModel.Version} is the newest version.", false, ""), (model.UpdateStatus, model.UpdateFailed, model.Settings.FoundVersion));

        // Published again with other contents since the check: those are installed.
        backend.NewVersion = "9.0.0";
        await model.CheckForUpdateAsync(asked: true).WaitAsync(Soon);
        backend.Published++;
        await model.UpdateAsync().WaitAsync(Soon);
        Assert.Equal((1, ("9.0.0", 1)), (ends, backend.Applied));

        // Another version since the check waits for one more press.
        backend.Installing = false;
        backend.NewVersion = "9.1.0";
        await model.UpdateAsync().WaitAsync(Soon);
        Assert.Equal((1, false, "OmniGraft 9.1.0 is out by now.", false), (ends, backend.Installing, model.UpdateStatus, model.UpdateIsReady));
        // Also when the newer one was withdrawn.
        backend.NewVersion = "9.0.0";
        await model.UpdateAsync().WaitAsync(Soon);
        Assert.Equal((1, false, "OmniGraft 9.1.0 was withdrawn. OmniGraft 9.0.0 is available."), (ends, backend.Installing, model.UpdateStatus));
        await model.UpdateAsync().WaitAsync(Soon);
        Assert.Equal((2, ("9.0.0", 1)), (ends, backend.Applied));
        // One that was skipped is no news.
        (backend.Installing, backend.NewVersion, model.Settings.SkippedVersion) = (false, "9.1.0", "9.1.0");
        await model.UpdateAsync().WaitAsync(Soon);
        Assert.Equal((2, false, "OmniGraft 9.1.0 is out. You skipped it."), (ends, model.OffersUpdate, model.UpdateStatus));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public async Task Without_a_connection_only_what_is_here_and_whole_is_installed(bool noConnection, bool whole, bool installs)
    {
        backend.NewVersion = "9.0.0";
        var model = Start();
        await model.CheckForUpdateAsync().WaitAsync(Soon);
        if (!whole) backend.OnDisk = null;
        backend.CheckAnswer = new();
        backend.CheckAnswer.SetException(noConnection ? new NoConnectionException("No connection.") : new OmniGraft.Core.GraftException("Something else."));
        await model.UpdateAsync().WaitAsync(Soon);
        Assert.Equal((installs, 1, !installs), (backend.Installing, backend.Downloads, model.UpdateFailed));
        if (installs) return;
        Assert.Equal((noConnection ? "No connection." : "Something else.", true, whole), (model.UpdateStatus, model.OffersInstall, model.UpdateIsReady));
    }

    [Fact]
    public async Task After_a_download_that_failed_the_next_press_looks_again()
    {
        backend.NewVersion = "9.0.0";
        var model = Start(s => s.DownloadUpdates = false);
        await model.CheckForUpdateAsync().WaitAsync(Soon);
        backend.UpdateProblem = new OmniGraft.Core.GraftException("It is gone.");
        await model.UpdateAsync().WaitAsync(Soon);
        Assert.Equal(("It is gone.", 2, true), (model.UpdateStatus, backend.UpdateChecks, model.OffersInstall));
        (backend.UpdateProblem, backend.NewVersion) = (null, null);
        await model.UpdateAsync().WaitAsync(Soon);
        Assert.Equal((false, 3, 1), (model.OffersUpdate, backend.UpdateChecks, backend.Downloads));
    }

    [Fact]
    public async Task A_copy_that_was_not_installed_leaves_the_choices_of_the_other_alone()
    {
        void Say(string found, string skipped) => (backend.LoadSettings().FoundVersion, backend.LoadSettings().SkippedVersion) = (found, skipped);
        backend.FromSetup = false;
        backend.CheckAnswer = new();
        backend.CheckAnswer.SetException(new OmniGraft.Core.GraftException("This copy wasn't installed."));
        Say("9.0.0", "");
        var model = Start();
        Assert.Equal((false, MainModel.Version), (model.OffersUpdate, model.UpdateStatus));
        model.SkipUpdate();
        await model.UpdateAsync().WaitAsync(Soon);
        await model.CheckForUpdateAsync(asked: true).WaitAsync(Soon);
        Assert.Equal(("9.0.0", "", "This copy wasn't installed."), (model.Settings.FoundVersion, model.Settings.SkippedVersion, model.UpdateStatus));
        Say("", "9.0.0");
        model = Start();
        Assert.Equal((false, MainModel.Version), (model.HasSkipped, model.UpdateStatus));
        await model.OfferAgainAsync().WaitAsync(Soon);
        Assert.Equal("9.0.0", model.Settings.SkippedVersion);
        // The installed one still has both.
        backend.FromSetup = true;
        Assert.True(Start().HasSkipped);
        Say("9.0.0", "");
        Assert.True(Start().OffersInstall);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task While_it_installs_it_does_not_say_that_it_downloads(bool downloads)
    {
        backend.NewVersion = "9.0.0";
        var model = Start(s => s.DownloadUpdates = downloads);
        await model.CheckForUpdateAsync().WaitAsync(Soon);
        var said = "";
        backend.Preparing = () => said = model.UpdateStatus;
        await model.UpdateAsync().WaitAsync(Soon);
        Assert.Equal("Installing OmniGraft 9.0.0…", said);
    }

    [Fact]
    public async Task With_hidden_details_a_skipped_version_is_not_told_of_later()
    {
        backend.NewVersion = "9.0.0";
        var model = Start();
        model.Alert += (title, text) => model.Withhold(title, text);
        await model.CheckForUpdateAsync().WaitAsync(Soon);
        model.Withhold("ChatGPT has finished", "The report");
        model.SkipUpdate();
        model.SayWithheld();
        Assert.Contains("The report", model.Message);
        Assert.DoesNotContain("9.0.0", model.Message);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    public async Task Less_often_counts_from_the_last_answer_also_after_a_new_start(int days)
    {
        var model = Start(s => s.UpdatesEvery = days);
        async Task<int> After(TimeSpan passed, bool starts = false)
        {
            if (starts) model = Start();
            time += passed;
            await model.CheckForUpdateAsync().WaitAsync(Soon);
            return backend.UpdateChecks;
        }
        Assert.Equal(1, await After(default));
        Assert.Equal(1, await After(TimeSpan.FromHours(1), starts: true));
        Assert.Equal(1, await After(TimeSpan.FromDays(days) - TimeSpan.FromHours(2)));
        Assert.Equal(2, await After(TimeSpan.FromHours(1)));
        // Nothing is asked in between, not even the small file.
        Assert.Equal(0, backend.Looks);
        // One without an answer is tried again soon, but not sooner than ever.
        backend.CheckAnswer = new();
        backend.CheckAnswer.SetException(new OmniGraft.Core.GraftException("No connection."));
        Assert.Equal(3, await After(TimeSpan.FromDays(days)));
        backend.CheckAnswer = null;
        Assert.Equal(3, await After(TimeSpan.FromMinutes(14)));
        Assert.Equal(4, await After(TimeSpan.FromMinutes(1)));
        // One by hand counts.
        time = time.AddDays(days);
        await model.CheckForUpdateAsync(asked: true).WaitAsync(Soon);
        Assert.Equal(5, await After(TimeSpan.FromHours(1)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    public async Task A_wrong_clock_never_stops_the_checks(int days)
    {
        var model = Start(s => s.UpdatesEvery = days);
        var right = time;
        time = right.AddYears(10);
        await model.CheckForUpdateAsync().WaitAsync(Soon);
        Assert.Equal(1, backend.UpdateChecks);
        // Set right while it runs, and with the time saved then.
        time = right;
        await model.CheckForUpdateAsync().WaitAsync(Soon);
        Assert.Equal(2, backend.UpdateChecks);
        backend.LoadSettings().UpdatesChecked = right.AddYears(10);
        await Start().CheckForUpdateAsync();
        Assert.Equal((3, right), (backend.UpdateChecks, backend.LoadSettings().UpdatesChecked));
    }

    [Fact]
    public void How_often_is_one_choice_and_an_older_one_is_kept()
    {
        void Write(string json) => File.WriteAllText(Path.Combine(folder, "settings.json"), json);
        MainModel Read() { backend.SettingsIn = folder; return new(backend); }
        Write("""{ "CheckForUpdates": false }""");
        Assert.Equal(Settings.OnlyWhenAsked, Read().LooksForUpdates);
        Write("""{ "CheckForUpdates": true }""");
        Assert.Equal(0, Read().LooksForUpdates);
        Write("""{ "UpdatesEvery": 3, "UpdatesChecked": "soon", "SkippedVersion": null }""");
        var model = Read();
        Assert.Equal((0, null, ""), (model.LooksForUpdates, model.Settings.UpdatesChecked, model.Settings.SkippedVersion));
        foreach (var choice in new[] { 7, 1, Settings.OnlyWhenAsked, 0 })
        {
            model.LooksForUpdates = choice;
            Assert.Equal((choice, choice != Settings.OnlyWhenAsked), (Read().LooksForUpdates, Read().ChecksForUpdates));
        }
    }

    /// Hands out a package of Velopack's own list, slowly.
    private sealed class SlowSource(byte[] package) : IUpdateSource
    {
        public byte[] Package { get; set; } = package;
        public bool IsWithdrawn { get; set; }
        /// What comes in place of the package, or of the list.
        public byte[]? Other { get; set; }
        public Exception? Problem { get; set; }
        public Exception? ListProblem { get; set; }
        public int Downloads { get; private set; }
        public TaskCompletionSource Half { get; } = new();
        public TaskCompletionSource Rest { get; } = new();
        public Task<VelopackAssetFeed> GetReleaseFeed(IVelopackLogger logger, string? appId, string channel, Guid? stagingId = null, VelopackAsset? latestLocalRelease = null) =>
            ListProblem is { } e ? Task.FromException<VelopackAssetFeed>(e) : Task.FromResult(new VelopackAssetFeed { Assets = IsWithdrawn ? [] : [new() { PackageId = "OmniGraft", Version = SemanticVersion.Parse("9.0.0"), Type = VelopackAssetType.Full, FileName = "OmniGraft-9.0.0-full.nupkg", Size = Package.Length, SHA1 = Convert.ToHexString(SHA1.HashData(Package)), SHA256 = Convert.ToHexString(SHA256.HashData(Package)) }] });
        public async Task DownloadReleaseEntry(IVelopackLogger logger, VelopackAsset releaseEntry, string localFile, Action<int> progress, CancellationToken cancelToken = default)
        {
            Downloads++;
            if (Problem is { } e) throw e;
            if (Other is { } other) { await File.WriteAllBytesAsync(localFile, other, cancelToken); return; }
            await using var file = File.Create(localFile);
            await file.WriteAsync(Package.AsMemory(0, Package.Length / 2), cancelToken);
            await file.FlushAsync(cancelToken);
            Half.TrySetResult();
            await Rest.Task.WaitAsync(cancelToken);
            await file.WriteAsync(Package.AsMemory(Package.Length / 2), cancelToken);
        }
    }

    [Fact]
    public async Task A_cancelled_download_leaves_no_file_and_a_skipped_one_neither()
    {
        var packages = Directory.CreateDirectory(Path.Combine(folder, "packages")).FullName;
        var source = new SlowSource(new byte[100_000]);
        var updates = new Updates(new TestVelopackLocator("OmniGraft", "0.1.0", packages, folder, folder, Path.Combine(folder, "Update.exe")), source: source);
        string[] Files() => [.. Directory.EnumerateFiles(packages, "*OmniGraft*").Select(f => Path.GetFileName(f)!)];
        Assert.Equal("9.0.0", await updates.FindAsync());
        using var cancel = new CancellationTokenSource();
        var download = updates.DownloadAsync(_ => { }, cancel.Token);
        await source.Half.Task;
        Assert.Equal(["OmniGraft-9.0.0-full.nupkg.partial"], Files());
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download.WaitAsync(Soon));
        Assert.Empty(Files());
        // Again from the beginning, and whole.
        source.Rest.SetResult();
        await updates.DownloadAsync(_ => { }, default);
        Assert.Equal(["OmniGraft-9.0.0-full.nupkg"], Files());
        // What another program wrote there, or one that can't be deleted now, is no problem.
        using (File.Open(Path.Combine(packages, Files()[0]), FileMode.Open, FileAccess.Read, FileShare.Read)) updates.Drop();
        File.WriteAllText(Path.Combine(packages, "other.txt"), "");
        updates.Drop();
        Assert.Empty(Files());
        Assert.True(File.Exists(Path.Combine(packages, "other.txt")));
    }

    [Fact]
    public async Task A_download_that_is_gone_or_was_replaced_is_not_blamed_on_the_connection()
    {
        var packages = Directory.CreateDirectory(Path.Combine(folder, "packages")).FullName;
        var source = new SlowSource(PackageOf("9.0.0", "first"));
        var updates = new Updates(new TestVelopackLocator("OmniGraft", "0.1.0", packages, folder, folder, Path.Combine(folder, "Update.exe")), source: source);
        async Task<string> Says(Func<Task> what) => (await Assert.ThrowsAnyAsync<OmniGraft.Core.GraftException>(what)).Message;
        await updates.FindAsync();
        Task Download() => updates.DownloadAsync(_ => { }, default);

        source.Problem = new HttpRequestException("404", null, System.Net.HttpStatusCode.NotFound);
        Assert.Equal("OmniGraft 9.0.0 can't be downloaded any more. Try again to see what is out now.", await Says(Download));
        source.Problem = new HttpRequestException("no such host");
        Assert.Contains("Check your connection", await Says(Download));
        (source.Problem, source.Other) = (null, PackageOf("9.0.0", "other"));
        Assert.Equal("The download of OmniGraft 9.0.0 isn't what was published. It was deleted. Try again to see what is out now.", await Says(Download));
        Assert.False(updates.HasDownload());
        Assert.Empty(Directory.EnumerateFiles(packages, "*9.0.0*"));

        // Only without an answer may what is here already be installed.
        source.ListProblem = new HttpRequestException("no such host");
        await Assert.ThrowsAsync<NoConnectionException>(() => updates.FindAsync());
        source.ListProblem = new HttpRequestException("404", null, System.Net.HttpStatusCode.NotFound);
        Assert.Equal("GitHub has no list of versions at the moment. Try again later.", (await Assert.ThrowsAsync<OmniGraft.Core.GraftException>(() => updates.FindAsync())).Message);
    }

    private static byte[] PackageOf(string version, string inside)
    {
        using var file = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(file, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            using var spec = new StreamWriter(zip.CreateEntry("OmniGraft.nuspec").Open());
            spec.Write($"""<?xml version="1.0" encoding="utf-8"?><package xmlns="http://schemas.microsoft.com/packaging/2010/07/nuspec.xsd"><metadata><id>OmniGraft</id><version>{version}</version><title>{inside}</title><description>x</description><authors>x</authors></metadata></package>""");
        }
        return file.ToArray();
    }

    [Fact]
    public async Task A_package_counts_only_with_the_contents_that_are_offered_now()
    {
        var packages = Directory.CreateDirectory(Path.Combine(folder, "packages")).FullName;
        string At(string version) => Path.Combine(packages, $"OmniGraft-{version}-full.nupkg");
        // That of the running version is needed by Velopack, and an older one is none of our business.
        File.WriteAllBytes(At("0.1.0"), PackageOf("0.1.0", "runs"));
        File.WriteAllBytes(At("0.0.9"), PackageOf("0.0.9", "old"));
        var source = new SlowSource(PackageOf("9.0.0", "broken"));
        source.Rest.SetResult();
        Updates New() => new(new TestVelopackLocator("OmniGraft", "0.1.0", packages, folder, folder, Path.Combine(folder, "Update.exe")), source: source);
        void Unharmed() => Assert.Equal(PackageOf("0.1.0", "runs").Length, new FileInfo(At("0.1.0")).Length);

        // From before the start: whole, so it isn't downloaded again.
        File.WriteAllBytes(At("9.0.0"), source.Package);
        var updates = New();
        await updates.FindAsync();
        Assert.True(updates.HasDownload());
        Assert.True(File.Exists(At("0.0.9")));
        await updates.DownloadAsync(_ => { }, default);
        Assert.Equal(0, source.Downloads);

        // Published again with other contents of the same length, or damaged here.
        foreach (var change in new Action[] { () => source.Package = PackageOf("9.0.0", "mended"), () => { var bytes = File.ReadAllBytes(At("9.0.0")); bytes[^1] ^= 1; File.WriteAllBytes(At("9.0.0"), bytes); }, () => File.WriteAllText(At("9.0.0"), "") })
        {
            File.WriteAllBytes(At("9.0.0"), source.Package);
            change();
            updates = New();
            await updates.FindAsync();
            // Also when nobody asked first whether it is there.
            var before = source.Downloads;
            await updates.DownloadAsync(_ => { }, default);
            Assert.Equal((before + 1, true), (source.Downloads, File.ReadAllBytes(At("9.0.0")).SequenceEqual(source.Package)));
            File.WriteAllBytes(At("9.0.0"), [1, 2, 3]);
            Assert.False(updates.HasDownload());
            Assert.False(File.Exists(At("9.0.0")));
        }

        // Withdrawn: nothing newer than the running version stays.
        File.WriteAllBytes(At("0.1.0"), PackageOf("0.1.0", "runs"));
        File.WriteAllBytes(At("9.0.0"), source.Package);
        File.WriteAllBytes(At("8.0.0"), PackageOf("8.0.0", "older"));
        source.IsWithdrawn = true;
        updates = New();
        Assert.Null(await updates.FindAsync());
        Assert.False(updates.HasDownload());
        Assert.Equal((false, false), (File.Exists(At("9.0.0")), File.Exists(At("8.0.0"))));
        Unharmed();
        // Skipped before anybody looked.
        File.WriteAllBytes(At("9.0.0"), source.Package);
        New().Drop();
        Assert.False(File.Exists(At("9.0.0")));
        Unharmed();

        // One that can't be deleted is never taken for the new one.
        source.IsWithdrawn = false;
        File.WriteAllBytes(At("9.0.0"), [1, 2, 3]);
        updates = New();
        await updates.FindAsync();
        using (File.Open(At("9.0.0"), FileMode.Open, FileAccess.Read, FileShare.Read))
            await Assert.ThrowsAsync<OmniGraft.Core.GraftException>(() => updates.DownloadAsync(_ => { }, default));
        Unharmed();
    }
}
