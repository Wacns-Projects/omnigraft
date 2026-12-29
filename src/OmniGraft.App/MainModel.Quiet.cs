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

    /// How often in a row the window has to be found left behind others, once a minute. Somebody who works beside it comes back to it within the hour to see what is left, and one who doesn't has
    /// forgotten it. Being covered says less than being closed, so it is far longer than above, but short enough that an update still comes the same day. Counted and not taken from the clock, or a night
    /// in which the PC slept would do, and OmniGraft would restart just as the person sits down.
    internal const int LeftLooks = 60;
    private int leftLooks;
    /// What to keep of a window that is left behind others now. Null when it isn't, or when something in it would be lost. Set by the running app.
    public Func<LeftWindow?> LeftWindow { get; set; } = () => null;
    /// Words that were looked for wait until names are shown again, and would be lost.
    internal bool HasSearchAside => aside.Search.Length > 0;

    /// Whether that can happen at all as things are in the window now, for what is said about it. Set by the running app.
    public Func<bool> CanBeLeft { get; set; } = () => true;
    /// Whether somebody has the window before them now, whatever is in it. Set by the running app.
    public Func<bool> IsBack { get; set; } = () => false;

    /// Its window came back, also when it went away again before the next look.
    public void WasUsed() { BeginAnew(); newsSince = null; }
    /// Also when nobody was there, so what a notification left out is still to be told.
    private void BeginAnew() => (unusedSince, leftLooks) = (null, 0);

    /// A new version waits for OmniGraft to end, and comes back as nobody was there.
    private bool endsQuietly;
    /// OmniGraft can take a while to end, and somebody who came back in that time wants to see the window again.
    public void LookWhoIsBack() { if (endsQuietly && IsBack()) backend.ComeBackWithWindow(); }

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
    internal bool IsAtWork => !ShowsList || ClaudeInstaller.IsBusy || !Several.IsIdle || Several.IsQuitting || backup?.IsAtWork == true || Storage.IsBusy || Health.IsRunning
        || Dictation.IsDownloading || Dictation.CanCancel || Dictation.HasWords
        || opening > 0 || AllRows.Any(r => r.SigningIn || r.Reading || r.Busy) || OldChats.IsAtWork || !running.IsCompleted || !sending.IsCompleted || commandUpdates.Values.Any(u => !u.Ended.IsCompleted)
        || !ClaudeUpdates.IsIdle || !ClaudeUpdates.Settled.IsCompleted || ClaudeUpdates.HasWaiting || ClaudeUpdates.CanOpenAgain || ClaudeUpdates.HasStray
        || Asks.Current is not null || messages.All.Any(t => t.IsInUse)
        // Each is only in memory: a web page of Kimi, which ends with OmniGraft, hours of keeping the PC awake, what is told once the quiet hours are over, what a notification left out, and what isn't saved yet.
        || HoldsPages || Awake.Choice > 0 || Quiet.HoldsBriefly || HoldsNews || Settings.HasUnsaved || Sync.HasUnsaved
        || atWork.Any(its => its());

    /// It can name a conversation, so it isn't saved. Counted from the first that came since a window was open, as otherwise news every day would hold the update back for ever.
    /// A notification that offers to open an account is news too: Windows takes it away with the program that hears its button.
    private bool HoldsNews => IsWithin(newsSince, TimeSpan.FromDays(1)) && (OffersAccount() || withheld.Any(w => OfferedIn(w.Title) is null));
    /// Whether such a notification is still there. Set by the running app.
    public Func<bool> OffersAccount { get; set; } = () => false;
    public void NoteOffer() => newsSince ??= now();
    private DateTimeOffset? newsSince;

    /// Closed or minimized, or left behind others for long.
    private bool IsOutOfUse => !HasWindow() || leftLooks > LeftLooks && LeftWindow() is not null;
    private bool MayRestart(string version) => InstallsUpdates && UpdateIsReady && newVersion == version && !IsSkipped(version) && backend.FromSetup && IsOutOfUse && !IsAtWork;

    /// Looked at every minute. Each version is tried once: when that fails, the person hears of it and it is up to them.
    public async Task InstallQuietlyAsync()
    {
        // A page has a reason of its own, and what else goes on is counted from its end.
        busyLooks = IsAtWork && !WithPage.Any() ? busyLooks + 1 : 0;
        LookWhyItWaits();
        // Whoever opens OmniGraft sees there what is new.
        var isLeft = HasWindow();
        if (isLeft)
        {
            if (!InstallsUpdates || LeftWindow() is null) { BeginAnew(); return; }
            unusedSince = null;
            if (++leftLooks <= LeftLooks) return;
        }
        else (leftLooks, unusedSince) = (0, unusedSince ?? now());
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
            // What was told just now is still being added to the past notifications, and would be missing there.
            while (!saves.Done.IsCompleted) await saves.Done;
            // Everything can have changed meanwhile. From here on nothing else gets a turn until OmniGraft ends.
            // One that was closed just now is waited for like any other.
            if (!MayRestart(version) || HasWindow() != isLeft) return;
            if (isLeft && (LeftWindow() is not { } kept || !backend.KeepWindow(kept))) return;
            (Settings.QuietTried, Settings.Installing, Settings.Finished) = (version, version, [.. AgentAlerts.Unseen]);
            // Without this on the disk, a version that fails would be tried for ever.
            if (!TrySave()) { backend.KeepWindow(null); (Settings.QuietTried, Settings.Installing, Settings.Finished) = ("", "", []); return; }
            Asks.Stop();
            backend.InstallUpdateAfterExit(withWindow: false, byItself: true, minimized: WaitsInTaskbar(), behind: isLeft);
            endsQuietly = true;
            LookWhoIsBack();
            Log(new(LogEvent.UpdateInstalled));
            ReadyToUpdate?.Invoke();
        }
        catch (StillRunsException)
        {
            // Begun just now. Nothing is wrong with the version.
            commandHeld = true;
            backend.KeepWindow(null);
            Settings.QuietTried = "";
            ForgetInstalling();
            _ = Asks.StartAgainAsync();
        }
        catch (Exception e) when (Settings.QuietTried == version)
        {
            backend.KeepWindow(null);
            ForgetInstalling();
            SetUpdateMessage(Problem.Describe(e, Phrase.Of("The update couldn’t be installed.")), true);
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
        Tell(NoticeKind.Update, Phrase.Of($"OmniGraft {version} couldn’t be installed by itself"), Phrase.Of("It isn’t tried again without you. Open OmniGraft to install it."), keep: true);

    /// At the start after it. Nothing pops up when it worked, but the past notifications have it.
    private void NoteQuietUpdate(string version) =>
        Remember(new PastNotice(Guid.NewGuid(), now(), NoticeKind.Update, Phrase.Of($"OmniGraft was updated to {version}"), Phrase.Of("It was installed by itself, as you chose in Settings.")));

    /// Whether the settings are on the disk now.
    private bool TrySave()
    {
        try { backend.SaveSettings(Settings); }
        catch (Exception e) when (e is not OutOfMemoryException) { return false; }
        return !Settings.HasUnsaved;
    }
}
