using OmniGraft.Core;

namespace OmniGraft.App;

/// How an update that waits is shown while no window is open: a dot at the clock, and a notification that can be answered.
internal sealed partial class MainModel
{
    internal static readonly TimeSpan RemindsAfter = TimeSpan.FromDays(1);

    public bool UpdateWaits => OffersUpdate && newVersion is { } version && !IsSkipped(version);
    /// For the tip of the icon, as a dot alone says nothing to somebody who can't see it.
    public string UpdateHint => UpdateWaits ? $"OmniGraft {newVersion} is waiting to be installed" : "";

    private void TellOfUpdate(string version)
    {
        ForgetReminder();
        if (UpdateIsReady) Tell(NoticeKind.Update, ReadyTitle(version), "Restart OmniGraft to install it. Your accounts stay open.", keep: false);
        else Tell(NoticeKind.Update, AvailableTitle(version), "Open OmniGraft to install it.", keep: false);
    }

    /// The person chose Later, or it will be installed by itself. Saved, as OmniGraft can be closed within that day.
    public void RemindLater()
    {
        if (newVersion is not { } version) return;
        (Settings.RemindOf, Settings.RemindSince) = (version, now());
        SaveSettings();
    }

    /// Whether it isn't time yet to tell of this version again.
    private bool IsPutOff(string version) => Settings.RemindOf == version && IsWithin(Settings.RemindSince, RemindsAfter);

    private void ForgetReminder()
    {
        if (Settings.RemindOf.Length == 0) return;
        (Settings.RemindOf, Settings.RemindSince) = ("", null);
        SaveSettings();
    }

    /// Looked at every minute.
    public void RemindOfUpdate()
    {
        if (Settings.RemindOf is not { Length: > 0 } of || IsPutOff(of) || !CanUpdate || IsOffline && !UpdateIsReady) return;
        ForgetReminder();
        if (of == newVersion && OffersInstall && newVersion is { } version && !IsSkipped(version)) TellOfUpdate(version);
    }

    /// The version that a notification with this title offers, or null. It can be shown hours later, once the quiet hours are over.
    public string? OfferedIn(string title) => OffersInstall && newVersion is { } version && (title == ReadyTitle(version) || title == AvailableTitle(version)) ? version : null;

    /// The person agreed to this version only. False when it isn't the one on offer any more.
    public async Task<bool> InstallOfferedAsync(string version, UpdatePress press)
    {
        while (checking && !press.Cancel.IsCancellationRequested) await Task.Delay(100, quitting.Token);
        // The check that still runs then downloads nothing.
        if (press.Cancel.IsCancellationRequested) { SayStopped(version); return true; }
        if (newVersion != version || !OffersInstall || updating) return false;
        await UpdateAsync(press);
        return true;
    }
}

/// <summary>A press on the notification, which goes on without a window.</summary>
/// <param name="Cancel">Holds for all of it, until the installation begins.</param>
/// <param name="Begins">The installation begins.</param>
/// <param name="Changed">Another version is on offer by now, or none. Before the window says which, so that it can be opened for that.</param>
internal sealed record UpdatePress(CancellationToken Cancel, Action Begins, Action Changed);
