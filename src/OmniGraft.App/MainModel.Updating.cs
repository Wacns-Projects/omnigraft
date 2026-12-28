using OmniGraft.Core;

namespace OmniGraft.App;

/// How OmniGraft looks for a new version of itself, fetches it and installs it.
internal sealed partial class MainModel
{
    public bool ChecksForUpdates
    {
        get => Settings.CheckForUpdates;
        set
        {
            Settings.CheckForUpdates = value;
            if (!value) LeaveWaiting();
            Changed();
            Changed(nameof(LooksForUpdates));
            InstallChoiceChanged();
            SaveSettings();
        }
    }

    public bool DownloadsUpdates
    {
        get => Settings.DownloadUpdates;
        set
        {
            Settings.DownloadUpdates = value;
            if (!value) LeaveWaiting();
            Changed();
            InstallChoiceChanged();
            SaveSettings();
        }
    }

    /// Raised when a downloaded update is waiting for the app to quit.
    public event Action? ReadyToUpdate;
    public string UpdateOffer { get => updateOffer; private set { Set(ref updateOffer, value); Changed(nameof(UpdateStatus)); Changed(nameof(OffersUpdate)); Changed(nameof(OffersInstall)); Changed(nameof(HasSkipped)); } }
    public bool OffersUpdate => updateOffer.Length > 0;
    /// Beside the button, so that the answer is where the person looks for it.
    public string UpdateStatus => updateMessage.Length > 0 ? updateMessage : OffersUpdate ? OfferNow : checking ? Phrase.Of("Checking for updates…") : IsOffline ? Phrase.Of($"{Version}. Offline, so no updates are looked for.")
        : HasSkipped ? Phrase.Of($"{Version}. You skipped {Skipped}.") : HasNews ? Phrase.Of($"Updated to {Version}.") : Version;
    public bool HasNews => Settings.NewsSeen != VersionNumber;
    /// The page about the version on offer, whose changes this copy can't know yet. Null when the news is in the app.
    public string? NewsPage => OffersUpdate && newVersion is { } version ? $"{News.Releases}/tag/v{version}" : null;

    public void SawNews()
    {
        if (!HasNews) return;
        Settings.NewsSeen = VersionNumber;
        SaveSettings();
        Changed(nameof(UpdateStatus));
    }

    public bool UpdateFailed => updateFailed;
    /// Raised when the person asked and there is an answer.
    public event Action? UpdateAnswered;
    /// Raised when nothing is installed after all: there is nothing any more, or the person has to choose again.
    public event Action? UpdateStopped;
    /// Downloaded, so that only a restart is left.
    public bool UpdateIsReady => newVersion is not null && readyVersion == newVersion;
    public string UpdateAction => UpdateIsReady ? Phrase.Of("Restart now") : Phrase.Of("Install and restart");
    public string UpdateActionName => UpdateIsReady ? Phrase.Of("Restart OmniGraft to install the update") : Phrase.Of("Install the update and restart OmniGraft");
    /// Being downloaded or prepared. It ends OmniGraft by itself.
    public bool IsUpdating => updating;
    public bool CanUpdate => !updating && !checking;
    public bool CanCheck => CanUpdate;

    public Task CheckForUpdateAsync(bool asked = false) => CheckForUpdateAsync(asked, null);

    private async Task CheckForUpdateAsync(bool asked, (string Version, bool WasAsked)? goesOn)
    {
        if (IsOffline) { if (asked && !updating) SayUpdate($"{NotChecked} {WhyOffline}"); return; }
        // A check that is already running answers the person too.
        checkAsked |= asked && !updating;
        if (checking || updating) return;
        if (!asked && goesOn is null)
        {
            if (!Settings.CheckForUpdates || IsWithin(lastLooked, LooksForUpdatesEvery)) return;
            lastLooked = now();
            if (!await IsCheckDueAsync()) return;
            // The person may have asked meanwhile.
            if (checking || updating) return;
        }
        checking = true;
        UpdateStateChanged();
        // The check at the start must not take away that an update failed before anybody could read it.
        if (checkAsked || !installFailed) ClearUpdateMessage();
        try
        {
            var answer = await AskForUpdateAsync();
            var found = answer.Version;
            if (!TakeAnswer(answer) || found is null) { if (checkAsked) SayNotOffered(); return; }
            var before = stopped;
            var ready = UpdateIsReady || (goesOn == (found, true) || Settings.DownloadUpdates && stopped != found && await Task.Run(() => !backend.Metered)) && newVersion == found && await FetchAsync(found, wasAsked: goesOn == (found, true));
            if (newVersion != found || stopped != before || paused is not null || !ready && IsOffline) return;
            // Told once for each version, and once more if it could only be downloaded later.
            if (!checkAsked && (told == (found, ready) || told == (found, true))) return;
            told = (found, ready);
            Log(new(LogEvent.UpdateFound));
            if (checkAsked) { UpdateAnswered?.Invoke(); return; }
            // The person said when they want to hear of it, or it is about to be installed. If something keeps it from that for a day, they hear of it.
            if (IsPutOff(found)) return;
            if (!ready || !InstallsUpdates || Settings.QuietTried == found) TellOfUpdate(found);
            // Counted from the first time, also over a restart. RemindOfUpdate sees that the day is over.
            else if (Settings.RemindOf != found) RemindLater();
        }
        // Nobody asked, and the next check is hours away.
        catch (Exception e)
        {
            if (checkAsked) SayUpdate(Problem.Describe(e, Phrase.Of("Couldn’t check for updates.")), true);
            // The next look tries it again.
            if (goesOn is not null) (lastChecked, Settings.UpdatesChecked) = (null, null);
        }
        finally
        {
            checking = checkAsked = false;
            UpdateStateChanged();
            GoOnDownloading();
        }
    }

    /// Whether a version is out that isn't on offer yet.
    private async Task<bool> IsNewerOutAsync() =>
        await Task.Run(backend.NewestVersion) is { } newest && newest != newVersion && IsNewer(newest);

    private string Offered(string version) =>
        UpdateIsReady ? Phrase.Of($"OmniGraft {version} is ready. Restart to install it.") : Phrase.Of($"OmniGraft {version} is available.");

    /// Downloads without being asked. When that fails, the update can still be installed by hand.
    private async Task<bool> FetchAsync(string version, bool wasAsked)
    {
        try { await DownloadAsync(version); }
        catch (OperationCanceledException) when (!quitting.IsCancellationRequested) { DownloadStopped(version, wasAsked); return false; }
        catch (Exception) { }
        // It was dropped meanwhile, and came to another end than being stopped.
        if (newVersion != version) { DownloadStopped(version, wasAsked); return false; }
        UpdateOffer = Offered(version);
        return UpdateIsReady;
    }

    private async Task DownloadAsync(string version, CancellationToken cancel = default)
    {
        var running = true;
        Downloaded = 0;
        // Each download deletes the one before.
        (readyVersion, pausing, unwanted) = (null, false, false);
        using var its = CancellationTokenSource.CreateLinkedTokenSource(quitting.Token, cancel);
        download = its;
        UpdateStateChanged();
        UpdateOffer = Phrase.Of($"Downloading OmniGraft {version}…");
        // The last reports can arrive after the end.
        var progress = new Progress<int>(done => { if (running && !its.IsCancellationRequested) (Downloaded, UpdateOffer) = (done, Phrase.Of($"Downloading OmniGraft {version}… {done}%")); });
        try
        {
            await Task.Run(() => backend.DownloadUpdate(((IProgress<int>)progress).Report, its.Token));
            its.Token.ThrowIfCancellationRequested();
            readyVersion = version;
            Log(new(LogEvent.UpdateDownloaded));
        }
        // Its next request was refused before it heard of the stop.
        catch (OfflineException) when (its.IsCancellationRequested) { throw new OperationCanceledException(its.Token); }
        finally
        {
            (running, download) = (false, null);
            UpdateStateChanged();
        }
    }

    private void UpdateStateChanged()
    {
        LookWhyItWaits();
        Changed(nameof(UpdateIsReady));
        Changed(nameof(UpdateAction));
        Changed(nameof(UpdateActionName));
        Changed(nameof(CanUpdate));
        Changed(nameof(CanCheck));
        Changed(nameof(IsDownloading));
        Changed(nameof(CanCancelDownload));
        Changed(nameof(OffersInstall));
        Changed(nameof(HasSkipped));
        Changed(nameof(SkipName));
        Changed(nameof(OfferAgainName));
        Changed(nameof(UpdateStatus));
    }

    /// The answer on screen, when it has a name that can be written anew.
    private Func<string>? updateWords;
    public void SayUpdate(string text, bool isError = false, Func<string>? again = null)
    {
        SetUpdateMessage(text, isError, again);
        if (text.Length > 0) UpdateAnswered?.Invoke();
    }

    /// For the window alone.
    private void SetUpdateMessage(string text, bool isError, Func<string>? again = null)
    {
        updateWords = again;
        (updateMessage, updateFailed, answered, installFailed) = (text, isError, now(), false);
        Changed(nameof(UpdateStatus));
        Changed(nameof(UpdateFailed));
    }

    /// An old answer must not stay beside a new one.
    private void ClearUpdateMessage() => SayUpdate("");

    /// Nor stay for good when nobody checks again.
    private void ForgetOldAnswer()
    {
        if (updateMessage.Length > 0 && now() - answered >= AnswerStaysFor) ClearUpdateMessage();
    }

    private void RememberInstalling(string version)
    {
        // Also those that finished, whose marks go when OmniGraft ends.
        (Settings.Installing, Settings.Finished) = (version, [.. AgentAlerts.Unseen]);
        SaveSettings();
    }

    private void ForgetInstalling()
    {
        if (Settings.Installing.Length == 0) return;
        (Settings.Installing, Settings.Finished) = ("", []);
        SaveSettings();
    }

    /// At the start after an update, which is installed while OmniGraft is closed. HasNews tells of one that worked.
    /// <param name="noWindow">It came back without one, so the person sees nothing of it.</param>
    /// <param name="minimized">Its button is in the taskbar, whether there is an icon or not.</param>
    public void SayIfUpdateFailed(bool noWindow = false, bool minimized = false)
    {
        if (Settings.Installing is not { Length: > 0 } version) return;
        ForgetInstalling();
        var byItself = Settings.QuietTried == version;
        if (!System.Version.TryParse(version, out var wanted)) return;
        if (System.Version.Parse(VersionNumber) >= wanted)
        {
            if (byItself) NoteQuietUpdate(version);
            else if (noWindow) Tell(NoticeKind.Update, Phrase.Of($"OmniGraft was updated to {version}"), minimized ? InTaskbarText : ComesBackText, keep: false);
            return;
        }
        var text = Phrase.Of($"OmniGraft {version} couldn’t be installed, so this is still {VersionNumber}. Quit the accounts that are open and try again, or restart the PC.");
        if (byItself) { SetUpdateMessage(text, true); TellQuietFailed(version); } else SayUpdate(text, true);
        installFailed = true;
    }

    public Task UpdateAsync() => UpdateAsync(null);
    /// <param name="press">Of the notification, which has a way to cancel all of it.</param>
    /// <param name="gently">Asked for in a terminal: nothing at all of OmniGraft is ended for it, as nobody sees what that would be.</param>
    private async Task UpdateAsync(UpdatePress? press, bool gently = false)
    {
        var cancel = press?.Cancel ?? default;
        if (updating || checking || newVersion is not { } version || IsSkipped(version)) return;
        updating = true;
        UpdateStateChanged();
        ClearUpdateMessage();
        try
        {
            if (!await IsStillOfferedAsync(version, changed: press?.Changed)) { UpdateStopped?.Invoke(); return; }
            cancel.ThrowIfCancellationRequested();
            if (!UpdateIsReady) await DownloadAsync(version, cancel);
            UpdateOffer = Phrase.Of($"Installing OmniGraft {version}…");
            // An account that was closed to be restarted would stay closed.
            if (!Several.IsIdle)
            {
                var waits = Phrase.Of("OmniGraft is still at work on your accounts, and restarts when that is done.");
                SayUpdate(waits, again: () => waits);
                await Several.IdleAsync().WaitAsync(cancel);
                ClearUpdateMessage();
            }
            if (Backup.IsErasing)
            {
                var waits = Phrase.Of("The update waits until OmniGraft is done erasing its data.");
                SayUpdate(waits, again: () => waits);
                await Backup.ErasedAsync().WaitAsync(cancel);
                ClearUpdateMessage();
            }
            await Backup.ErasedAsync().WaitAsync(cancel);
            // Only now, as a page can be opened during a download, and a question about a restart that doesn't come would be for nothing.
            if (!gently && !Several.IsQuitting && !cancel.IsCancellationRequested && !MayEndPages(Phrase.Of("Restart OmniGraft for the update?")))
            {
                UpdateOffer = Offered(version);
                UpdateStopped?.Invoke();
                return;
            }
            // Whoever chose Quit meanwhile wants it closed, not started again.
            if (Several.IsQuitting) return;
            cancel.ThrowIfCancellationRequested();
            if (gently)
            {
                if (await StillBusyAsync() is { } busy) throw new GraftException(SaidBusy(busy));
                // Only after that wait, as a session can begin during it.
                if (await Task.Run(() => backend.IsCommandInUse)) throw new StillRunsException("OmniGraft");
                if (WhyBusy() is { } why) throw new GraftException(SaidBusy(why));
            }
            // From here on it can't be cancelled any more.
            press?.Begins();
            RememberInstalling(version);
            // Asked for in a notification, it comes back by the clock, as it was.
            var (withWindow, minimized) = (HasWindow(), WaitsInTaskbar());
            await Task.Run(() => { Asks.Stop(); backend.InstallUpdateAfterExit(withWindow, byItself: gently, minimized: minimized); });
            // Waiting for a command to end can take seconds.
            if (!withWindow && HasWindow()) backend.ComeBackWithWindow();
            Log(new(LogEvent.UpdateInstalled));
            ReadyToUpdate?.Invoke();
        }
        catch (OperationCanceledException) when (!quitting.IsCancellationRequested) { DownloadStopped(version, wasAsked: true); }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            ForgetInstalling();
            UpdateOffer = Offered(version);
            var runs = e as StillRunsException;
            SayUpdate(runs?.Shown ?? Problem.Describe(e, Phrase.Of("The update couldn’t be installed.")), true, runs is null ? null : () => runs.Shown);
            _ = Asks.StartAgainAsync();
        }
        finally
        {
            updating = false;
            UpdateStateChanged();
            GoOnDownloading();
        }
    }
}
