using OmniGraft.Core;

namespace OmniGraft.App;

/// Why an update that installs by itself doesn't do so yet, and what the person can do about it. Said wherever the update is shown.
internal sealed partial class MainModel
{
    private enum Holds { Nothing, Window, OtherWindow, Windows, Awake, Page, Work, Command }

    /// Whether its own window is on screen, also behind others. Set by the running app.
    public Func<bool> ShowsWindow { get; set; } = () => false;

    /// Kept, so that a text doesn't change under somebody who reads it, and Windows isn't asked for our windows each time.
    private (Holds First, Holds Also) held;
    /// Whether being left behind others for long is enough too, for a window that is open.
    private bool canBeLeft;
    /// The looks in a row that met work. Most of it, such as reading usage, is over at the next one and no reason to name.
    private int busyLooks;
    /// At the last try. Finding out takes too long to do it for a text.
    private bool commandHeld;

    private bool WouldInstall => InstallsUpdates && UpdateIsReady && OffersInstall && UpdateWaits && newVersion != Settings.QuietTried && backend.FromSetup && !IsOffline;

    /// Each minute, and when a window of OmniGraft comes or goes.
    public void LookWhyItWaits()
    {
        var work = Awake.Choice > 0 ? Holds.Awake : WithPage.Any() ? Holds.Page : busyLooks > 1 ? Holds.Work : commandHeld ? Holds.Command : Holds.Nothing;
        var now = !WouldInstall ? default : (ShowsWindow(), HasDialog()) switch
        {
            (true, true) => (Holds.Windows, work),
            (true, false) => (Holds.Window, work),
            (false, true) => (Holds.OtherWindow, work),
            _ => (work, Holds.Nothing),
        };
        var isEnough = now.Item1 == Holds.Window && CanBeLeft();
        if (now == held && isEnough == canBeLeft) return;
        (held, canBeLeft) = (now, isEnough);
        Changed(nameof(UpdateStatus));
        Changed(nameof(UpdateHint));
    }

    /// What it waits for. Each is said twice, as the version is named beside the button and stands above the text in a notification.
    private string ReadyBut(string version) => held.First switch
    {
        Holds.Window => Phrase.Of($"OmniGraft {version} is ready, but waits while its window is open."),
        Holds.Windows => Phrase.Of($"OmniGraft {version} is ready, but waits while several of its windows are open."),
        Holds.OtherWindow => Phrase.Of($"OmniGraft {version} is ready, but waits while a page or dialog of it is open in a window."),
        Holds.Awake => Phrase.Of($"OmniGraft {version} is ready, but waits while the PC is kept awake."),
        Holds.Page => Phrase.Of($"OmniGraft {version} is ready, but waits while Kimi’s web page is on."),
        Holds.Work => Phrase.Of($"OmniGraft {version} is ready, but waits for something that a restart would cut off, such as a sign-in or a dictation."),
        _ => Phrase.Of($"OmniGraft {version} is ready, but waits for a terminal or session that uses OmniGraft."),
    };
    private string ItWaits => held.First switch
    {
        Holds.Window => Phrase.Of("It waits while its window is open."),
        Holds.Windows => Phrase.Of("It waits while several of its windows are open."),
        Holds.OtherWindow => Phrase.Of("It waits while a page or dialog of it is open in a window."),
        Holds.Awake => Phrase.Of("It waits while the PC is kept awake."),
        Holds.Page => Phrase.Of("It waits while Kimi’s web page is on."),
        Holds.Work => Phrase.Of("It waits for something that a restart would cut off, such as a sign-in or a dictation."),
        _ => Phrase.Of("It waits for a terminal or session that uses OmniGraft."),
    };
    /// What else than a restart ends that.
    private string RestartNowOr => held.First switch
    {
        Holds.Window => QuitOnClose ? Phrase.Of("Restart now, or minimize the window for 5 minutes.") : Phrase.Of("Restart now, or close or minimize the window for 5 minutes."),
        Holds.Windows => QuitOnClose ? Phrase.Of("Restart now, or minimize this one and close the others for 5 minutes.") : Phrase.Of("Restart now, or close them for 5 minutes."),
        Holds.OtherWindow => Phrase.Of("Restart now, or close that window for 5 minutes."),
        Holds.Awake => Phrase.Of("Restart now, or end that."),
        Holds.Page => Phrase.Of("Restart now, or stop that page in the menu of its account."),
        Holds.Work => Phrase.Of("Restart now, or finish that."),
        _ => Phrase.Of("Restart now, or close that."),
    };
    private string RestartItOr => held.First switch
    {
        Holds.Window => QuitOnClose ? Phrase.Of("Restart OmniGraft, or minimize the window for 5 minutes.") : Phrase.Of("Restart OmniGraft, or close or minimize the window for 5 minutes."),
        Holds.Windows => QuitOnClose ? Phrase.Of("Restart OmniGraft, or minimize this one and close the others for 5 minutes.") : Phrase.Of("Restart OmniGraft, or close them for 5 minutes."),
        Holds.OtherWindow => Phrase.Of("Restart OmniGraft, or close that window for 5 minutes."),
        Holds.Awake => Phrase.Of("Restart OmniGraft, or end that."),
        Holds.Page => Phrase.Of("Restart OmniGraft, or stop that page in the menu of its account."),
        Holds.Work => Phrase.Of("Restart OmniGraft, or finish that."),
        _ => Phrase.Of("Restart OmniGraft, or close that."),
    };
    /// The text beside the buttons is then a few lines long.
    public bool ExplainsWait => held.First != Holds.Nothing;
    /// Whoever only closes the window would otherwise wonder why nothing happens then.
    private string Also => held.Also switch
    {
        Holds.Awake => " " + Phrase.Of("It also waits while the PC is kept awake."),
        Holds.Page => " " + Phrase.Of("It also waits while Kimi’s web page is on."),
        Holds.Work => " " + Phrase.Of("It also waits for something that a restart would cut off, such as a sign-in or a dictation."),
        Holds.Command => " " + Phrase.Of("At the last try, a terminal or session that uses OmniGraft was in the way too."),
        _ => "",
    };

    /// Below the menu, beside the button that restarts now.
    private string OfferNow => ExplainsWait && newVersion is { } version && updateOffer == Offered(version) ? $"{ReadyBut(version)} {RestartNowOr}{Also}" : updateOffer;

    /// In the notification of a day later, the only one of these that reaches somebody whose window was left behind others.
    private string ReadyText => ExplainsWait ? $"{ItWaits} {RestartItOr} {Phrase.Of("Your accounts stay open.")}" : Phrase.Of("Restart OmniGraft to install it. Your accounts stay open.");

    /// For the tip of the icon, as a dot alone says nothing to somebody who can't see it. Short, as the limits stand there too.
    public string UpdateHint => !UpdateWaits ? "" : (held.First, QuitOnClose, canBeLeft) switch
    {
        (Holds.Window, true, true) => Phrase.Of($"OmniGraft {newVersion} waits until its window is minimized or long out of sight"),
        (Holds.Window, true, false) => Phrase.Of($"OmniGraft {newVersion} waits until its window is minimized"),
        (Holds.Window, false, true) => Phrase.Of($"OmniGraft {newVersion} waits until its window is closed, minimized or long out of sight"),
        (Holds.Window, false, false) => Phrase.Of($"OmniGraft {newVersion} waits until its window is closed or minimized"),
        (Holds.Windows or Holds.OtherWindow, _, _) => Phrase.Of($"OmniGraft {newVersion} waits until its windows are closed"),
        (Holds.Awake, _, _) => Phrase.Of($"OmniGraft {newVersion} waits while the PC is kept awake"),
        (Holds.Page, _, _) => Phrase.Of($"OmniGraft {newVersion} waits while Kimi’s web page is on"),
        (Holds.Work, _, _) => Phrase.Of($"OmniGraft {newVersion} waits for something that a restart would cut off"),
        (Holds.Command, _, _) => Phrase.Of($"OmniGraft {newVersion} waits for a terminal or session that uses it"),
        _ => Phrase.Of($"OmniGraft {newVersion} is waiting to be installed"),
    };
}
