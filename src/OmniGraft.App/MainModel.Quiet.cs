using OmniGraft.Core;

namespace OmniGraft.App;

/// Updates that are installed without asking, for somebody who chose that, while nobody uses OmniGraft and nothing can be cut off.
internal sealed partial class MainModel
{
    /// So that it isn't restarted under the hands of somebody who only just closed the window.
    internal static readonly TimeSpan UnusedFor = TimeSpan.FromMinutes(5);
    /// After a command was in the way, or GitHub gave no answer.
    internal static readonly TimeSpan TriesQuietlyEvery = TimeSpan.FromMinutes(15);

    private DateTimeOffset? unusedSince, triedQuietly;

    /// Whether anything of OmniGraft is open that a restart would take away. Set by the running app.
    public Func<bool> HasWindow { get; set; } = () => true;
    /// Whether its window is minimized to the taskbar, where it is again after a restart.
    public Func<bool> WaitsInTaskbar { get; set; } = () => false;

    /// Its window came back, also when it went away again before the next look.
    public void WasUsed() => unusedSince = newsSince = null;

    /// Without a check or a download there is nothing that could be installed.
    public bool CanInstallByItself => Settings.CheckForUpdates && Settings.DownloadUpdates;
    public bool InstallsUpdates
    {
        get => Settings.InstallUpdates && CanInstallByItself;
        set
        {
            Settings.InstallUpdates = value;
            Changed();
            LookWhyItWaits();
            SaveSettings();
        }
    }
    private void InstallChoiceChanged() { Changed(nameof(CanInstallByItself)); Changed(nameof(InstallsUpdates)); LookWhyItWaits(); }

    /// Work of a window that goes on while the window is hidden.
    private readonly List<Func<bool>> atWork = [];
    internal T Watched<T>(T its, Func<T, bool> isAtWork) { atWork.Add(() => isAtWork(its)); return its; }

    /// Everything that a restart would cut off, or that OmniGraft would forget by it. Whatever is built later and sends, starts or waits for something by itself belongs here too.
    internal bool IsAtWork => !ShowsList || !Several.IsIdle || Several.IsQuitting || backup?.IsAtWork == true || Storage.IsBusy || Health.IsRunning
        || Dictation.IsDownloading || Dictation.CanCancel || Dictation.HasWords
        || opening > 0 || AllRows.Any(r => r.SigningIn || r.Reading || r.Busy) || keepingOld || !running.IsCompleted || commandUpdates.Values.Any(u => !u.Ended.IsCompleted)
        || !ClaudeUpdates.IsIdle || !ClaudeUpdates.Settled.IsCompleted || ClaudeUpdates.HasWaiting || ClaudeUpdates.CanOpenAgain || ClaudeUpdates.HasStray
        || Asks.Current is not null || messages.All.Any(t => t.IsInUse)
        // Each is only in memory: hours of keeping the PC awake, what is told once the quiet hours are over, and what a notification left out.
        || Awake.Choice > 0 || Quiet.HoldsBriefly || HoldsNews || Settings.HasUnsaved
        || atWork.Any(its => its());

    /// It can name a conversation, so it isn't saved. Counted from the first that came since a window was open, as otherwise news every day would hold the update back for ever.
    private bool HoldsNews => IsWithin(newsSince, TimeSpan.FromDays(1)) && withheld.Any(w => OfferedIn(w.Title) is null);
    private DateTimeOffset? newsSince;

    private bool MayRestart(string version) => InstallsUpdates && UpdateIsReady && newVersion == version && !IsSkipped(version) && backend.FromSetup && !HasWindow() && !IsAtWork;

    /// Looked at every minute. Each version is tried once: when that fails, the person hears of it and it is up to them.
    public async Task InstallQuietlyAsync()
    {
        busyLooks = IsAtWork ? busyLooks + 1 : 0;
        LookWhyItWaits();
        // Whoever opens OmniGraft sees there what is new.
        if (HasWindow()) { WasUsed(); return; }
        unusedSince ??= now();
        // Offline, nobody can ask whether the version was withdrawn.
        if (IsOffline || updating || checking || newVersion is not { } version || Settings.QuietTried == version || !MayRestart(version)) return;
        if (IsWithin(unusedSince, UnusedFor) || IsWithin(triedQuietly, TriesQuietlyEvery)) return;
        triedQuietly = now();
        updating = true;
        UpdateStateChanged();
        try
        {
            // Before anything is touched: also what ends when asked, as nothing starts that again in a session.
            if (commandHeld = await Task.Run(() => backend.IsCommandInUse)) return;
            if (!await IsStillOfferedAsync(version, says: false))
            {
                // It was withdrawn or has a successor, which is installed the next time.
                if (newVersion is { } next && !UpdateIsReady && !IsSkipped(next) && stopped != next && !await Task.Run(() => backend.Metered) && newVersion == next) { triedQuietly = null; await FetchAsync(next, wasAsked: false); }
                return;
            }
            // Everything can have changed meanwhile. From here on nothing else gets a turn until OmniGraft ends.
            if (!MayRestart(version)) return;
            (Settings.QuietTried, Settings.Installing, Settings.Finished) = (version, version, [.. AgentAlerts.Unseen]);
            // Without this on the disk, a version that fails would be tried for ever.
            if (!TrySave()) { (Settings.QuietTried, Settings.Installing, Settings.Finished) = ("", "", []); return; }
            Asks.Stop();
            backend.InstallUpdateAfterExit(withWindow: false, byItself: true, minimized: WaitsInTaskbar());
            Log(new(LogEvent.UpdateInstalled));
            ReadyToUpdate?.Invoke();
        }
        catch (StillRunsException)
        {
            // Begun just now. Nothing is wrong with the version.
            commandHeld = true;
            Settings.QuietTried = "";
            ForgetInstalling();
            _ = Asks.StartAgainAsync();
        }
        catch (Exception e) when (Settings.QuietTried == version)
        {
            ForgetInstalling();
            SetUpdateMessage(Problem.Describe(e, "The update couldn’t be installed."), true);
            TellQuietFailed(version);
            _ = Asks.StartAgainAsync();
        }
        // No answer from GitHub, or a download that failed.
        catch (Exception) { }
        finally
        {
            updating = false;
            UpdateOffer = newVersion is { } offered && !IsSkipped(offered) ? Offered(offered) : "";
            UpdateStateChanged();
            GoOnDownloading();
        }
    }

    private void TellQuietFailed(string version) =>
        Tell(NoticeKind.Update, $"OmniGraft {version} couldn’t be installed by itself", "It isn’t tried again without you. Open OmniGraft to install it.", keep: true);

    /// At the start after it. Nothing pops up when it worked, but the past notifications have it.
    private void NoteQuietUpdate(string version) =>
        Remember(new PastNotice(Guid.NewGuid(), now(), NoticeKind.Update, $"OmniGraft was updated to {version}", "It was installed by itself, as you chose in Settings."));

    /// Whether the settings are on the disk now.
    private bool TrySave()
    {
        try { backend.SaveSettings(Settings); }
        catch (Exception e) when (e is not OutOfMemoryException) { return false; }
        return !Settings.HasUnsaved;
    }
}
