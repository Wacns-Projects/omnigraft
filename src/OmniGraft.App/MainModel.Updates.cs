using OmniGraft.Core;

namespace OmniGraft.App;

/// What the person can choose about updates of OmniGraft: how often to look, to stop a download, and to skip a version.
internal sealed partial class MainModel
{
    /// The download that runs now.
    private CancellationTokenSource? download;
    /// Its download was cancelled, so it isn't started again without being asked. Only until OmniGraft ends.
    private string? stopped;

    /// One of Settings.UpdateChoices.
    public int LooksForUpdates
    {
        get => Settings.CheckForUpdates ? Settings.UpdatesEvery : Settings.OnlyWhenAsked;
        set
        {
            if (value != Settings.OnlyWhenAsked) Settings.UpdatesEvery = value;
            ChecksForUpdates = value != Settings.OnlyWhenAsked;
        }
    }

    /// A time that is still to come was saved by a wrong clock, and doesn't count.
    private bool IsWithin(DateTimeOffset? time, TimeSpan span) => time is { } at && now() - at is var past && past >= TimeSpan.Zero && past < span;

    private async Task<bool> IsCheckDueAsync() => Settings.UpdatesEvery > 0 ? !IsWithin(Settings.UpdatesChecked, TimeSpan.FromDays(Settings.UpdatesEvery))
        // Counted from the last answer, so that a check without a connection is tried again soon.
        // The small file only names the newest version for everybody.
        : !IsWithin(lastChecked, Settings.TestVersions ? TestsEvery : ChecksEvery) || await IsNewerOutAsync();

    private static bool IsNewer(string? version) => System.Version.TryParse(version, out var there) && there > System.Version.Parse(VersionNumber);

    /// At the start: what was found before and is neither installed nor skipped. Whether it is still there, and whether what was
    /// downloaded of it is whole, is looked at before it is installed. A copy without the setup has the same settings and can't install it.
    private void OfferFound()
    {
        if (Settings.FoundWithTests && !Settings.TestVersions) return;
        if (IsNewer(Settings.FoundVersion) && !IsSkipped(Settings.FoundVersion) && backend.FromSetup) updateOffer = Offered(newVersion = Settings.FoundVersion);
    }

    /// Takes over what GitHub answered. False when there is nothing to offer.
    private bool TakeAnswer((string? Version, bool IsHere) answer)
    {
        var (found, isHere) = answer;
        lastChecked = Settings.UpdatesChecked = now();
        var (before, offered) = (newVersion, found is not null && !IsSkipped(found));
        var kept = offered ? found! : "";
        Settings.FoundWithTests = Settings.TestVersions;
        // With the shortest choice the next start checks in any case, so the time alone needn't be saved.
        var saves = Settings.UpdatesEvery > 0 || Settings.FoundVersion != kept;
        Settings.FoundVersion = kept;
        if (saves) SaveSettings();
        if (before is not null && before != found) Forget(before);
        (newVersion, readyVersion) = (found, offered && isHere ? found : null);
        UpdateOffer = offered ? Offered(found!) : "";
        return offered;
    }

    /// Before every install, as it can be withdrawn, replaced or have a successor since the last check. The person agreed to this
    /// version only, so another one waits for them to choose it.
    private async Task<bool> IsStillOfferedAsync(string version, bool says = true, Action? changed = null)
    {
        UpdateOffer = Phrase.Of("Checking for updates…");
        try { if (!TakeAnswer(await AskForUpdateAsync())) { changed?.Invoke(); if (says) SayNotOffered(); return false; } }
        catch (NoConnectionException) when (says && UpdateIsReady)
        {
            // What is here and as it was offered last needs no connection.
            if (await Task.Run(backend.HasUpdate)) return true;
            readyVersion = null;
            throw;
        }
        if (newVersion == version) return true;
        if (!says) return false;
        // They know of it.
        told = (newVersion!, true);
        changed?.Invoke();
        SayUpdate(System.Version.Parse(newVersion!) > System.Version.Parse(version) ? Phrase.Of($"OmniGraft {newVersion} is out by now.")
            : Phrase.Of($"OmniGraft {version} was withdrawn. OmniGraft {newVersion} is available."));
        return false;
    }

    private void SayNotOffered() => SayUpdate(newVersion is null ? Phrase.Of($"{Version} is the newest version.") : Phrase.Of($"OmniGraft {newVersion} is out. You skipped it."));

    /// It is gone or not wanted, so what was held back about it isn't told any more.
    private void Forget(string version)
    {
        Quiet.Drop(AvailableTitle(version), ReadyTitle(version));
        withheld.RemoveAll(w => w.Title == AvailableTitle(version) || w.Title == ReadyTitle(version));
        if (Settings.RemindOf == version) ForgetReminder();
    }

    public bool IsDownloading => download is not null;
    /// The percentage of the download that runs.
    public int Downloaded { get; private set; }
    public bool CanCancelDownload => download is { IsCancellationRequested: false };
    /// Something to install or to skip, and not on its way.
    public bool OffersInstall => OffersUpdate && !IsDownloading;

    public void CancelDownload()
    {
        // Also one that was just made to wait, which wouldn't go on then.
        pausing = false;
        StopDownload();
    }

    private void StopDownload()
    {
        if (!CanCancelDownload) return;
        // Before it ends, which writes the offer again.
        UpdateOffer = Phrase.Of("Stopping the download…");
        download!.Cancel();
        UpdateStateChanged();
    }

    /// Staying offline stopped a download, which nobody decided against. It goes on once OmniGraft may connect again.
    private bool pausing;
    private (string Version, bool WasAsked)? paused;
    /// Since the download began, the person chose that nothing is looked for or downloaded by itself.
    private bool unwanted;

    private void PauseDownload()
    {
        if (!CanCancelDownload) return;
        pausing = true;
        StopDownload();
    }

    /// Only downloads, also when it was on its way to be installed: OmniGraft doesn't restart by itself some time later, unless it installs updates by itself.
    private void GoOnDownloading()
    {
        if (paused is not { } its || IsOffline || checking || updating) return;
        paused = null;
        _ = CheckForUpdateAsync(false, its);
    }

    /// The person chose meanwhile that nothing happens by itself. One that they asked for still goes on.
    private void LeaveWaiting()
    {
        unwanted = true;
        if (paused is not { WasAsked: false } its) return;
        paused = null;
        if (updateMessage.StartsWith(Waits(its.Version), StringComparison.Ordinal)) SayUpdate("");
    }

    private static string Waits(string version) => Phrase.Of($"The download of OmniGraft {version} waits.");

    /// The person cancelled it. It can also have come to its end just before.
    private void DownloadStopped(string version, bool wasAsked)
    {
        readyVersion = null;
        backend.DropUpdate();
        // The person left the test versions, and this was one.
        if (newVersion != version) { UpdateOffer = ""; return; }
        if (pausing)
        {
            pausing = false;
            UpdateOffer = Offered(version);
            if (unwanted && !wasAsked) return;
            paused = (version, wasAsked);
            // After a restart nothing else knows of it, and the next check could be a week away.
            (lastChecked, Settings.UpdatesChecked) = (null, null);
            SaveSettings();
            SayUpdate($"{Waits(version)} {WhyOffline}".TrimEnd());
            return;
        }
        UpdateOffer = Offered(version);
        SayStopped(version);
    }

    private void SayStopped(string version)
    {
        // They know of it.
        (stopped, told) = (version, (version, true));
        SayUpdate(Phrase.Of($"Download cancelled. OmniGraft {version} is still available."));
    }

    private bool IsSkipped(string? version) => version is not null && version == Settings.SkippedVersion;
    /// The version that was skipped, unless it is no news any more. "" for none.
    private string Skipped => System.Version.TryParse(Settings.SkippedVersion, out var skipped) && skipped > System.Version.Parse(VersionNumber)
        && !OffersUpdate && (lastChecked is null || IsSkipped(newVersion)) && backend.FromSetup ? Settings.SkippedVersion : "";
    public bool HasSkipped => Skipped.Length > 0;
    public string SkipName => Phrase.Of($"Skip OmniGraft {newVersion}");
    public string OfferAgainName => Phrase.Of($"Offer OmniGraft {Skipped} again");

    /// Not offered, downloaded or told of again. A later version is. What was downloaded goes, as nothing would ever use it.
    public void SkipUpdate()
    {
        if (!CanUpdate || !OffersInstall || newVersion is not { } version) return;
        (Settings.SkippedVersion, Settings.FoundVersion) = (version, "");
        SaveSettings();
        (readyVersion, paused) = (null, null);
        backend.DropUpdate();
        Forget(version);
        UpdateOffer = "";
        SayUpdate(Phrase.Of($"You skipped OmniGraft {version}. The next version will be offered."));
        UpdateStateChanged();
    }

    /// Looks for it anew, because it may be gone or have a successor by now.
    public Task OfferAgainAsync()
    {
        if (!CanUpdate || !HasSkipped) return Task.CompletedTask;
        Settings.SkippedVersion = "";
        // Without an answer now, the next look comes soon.
        (lastChecked, Settings.UpdatesChecked, stopped) = (null, null, null);
        SaveSettings();
        return CheckForUpdateAsync(asked: true);
    }

    private static string AvailableTitle(string version) => Phrase.Of($"OmniGraft {version} is available");
    private static string ReadyTitle(string version) => Phrase.Of($"OmniGraft {version} is ready");
}
