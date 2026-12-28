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

    private const string CutOff = "something that a restart would cut off";

    /// What it waits for, and what else than a restart ends that. Null when nothing holds it back.
    private (string For, string Else)? Reason => held.First switch
    {
        Holds.Window => ("while its window is open", $"{(QuitOnClose ? "" : "close or ")}minimize the window for 5 minutes"),
        Holds.Windows => ("while several of its windows are open", QuitOnClose ? "minimize this one and close the others for 5 minutes" : "close them for 5 minutes"),
        Holds.OtherWindow => ("while a page or dialog of it is open in a window", "close that window for 5 minutes"),
        Holds.Awake => ("while the PC is kept awake", "end that"),
        Holds.Page => ("while Kimi’s web page is on", "stop that page in the menu of its account"),
        Holds.Work => ($"for {CutOff}, such as a sign-in or a dictation", "finish that"),
        Holds.Command => ("for a terminal or session that uses OmniGraft", "close that"),
        _ => null,
    };
    /// The text beside the buttons is then a few lines long.
    public bool ExplainsWait => Reason is not null;
    /// Whoever only closes the window would otherwise wonder why nothing happens then.
    private string Also => held.Also switch
    {
        Holds.Awake => " It also waits while the PC is kept awake.",
        Holds.Page => " It also waits while Kimi’s web page is on.",
        Holds.Work => $" It also waits for {CutOff}, such as a sign-in or a dictation.",
        Holds.Command => " At the last try, a terminal or session that uses OmniGraft was in the way too.",
        _ => "",
    };

    /// Below the menu, beside the button that restarts now.
    private string OfferNow => Reason is { } its && newVersion is { } version && updateOffer == Offered(version)
        ? $"OmniGraft {version} is ready, but waits {its.For}. Restart now, or {its.Else}.{Also}" : updateOffer;

    /// In the notification of a day later, the only one of these that reaches somebody whose window was left behind others.
    private string ReadyText => Reason is { } its ? $"It waits {its.For}. Restart OmniGraft, or {its.Else}. Your accounts stay open." : "Restart OmniGraft to install it. Your accounts stay open.";

    /// For the tip of the icon, as a dot alone says nothing to somebody who can't see it. Short, as the limits stand there too.
    public string UpdateHint => !UpdateWaits ? "" : $"OmniGraft {newVersion} " + held.First switch
    {
        Holds.Window => $"waits until its window is {(QuitOnClose ? "" : canBeLeft ? "closed, " : "closed or ")}minimized{(canBeLeft ? " or long out of sight" : "")}",
        Holds.Windows or Holds.OtherWindow => "waits until its windows are closed",
        Holds.Awake => "waits while the PC is kept awake",
        Holds.Page => "waits while Kimi’s web page is on",
        Holds.Work => $"waits for {CutOff}",
        Holds.Command => "waits for a terminal or session that uses it",
        _ => "is waiting to be installed",
    };
}
