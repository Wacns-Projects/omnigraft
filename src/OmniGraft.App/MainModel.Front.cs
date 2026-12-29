using OmniGraft.Core;

namespace OmniGraft.App;

/// The account whose window is in front, at the icon by the clock.
internal sealed partial class MainModel
{
    private string front = "";
    private bool isFront, looksInFront;

    public bool NameInFront { get => Settings.NameInFront; set { Choose(() => Settings.NameInFront = value); _ = LookInFrontAsync(); } }
    /// Nothing is looked at for an icon that isn't there.
    private bool WantsFront => ShowsTrayIcon && (Settings.NameInFront || Settings.TrayShows == Settings.InFront);

    /// The account in front, or the last one that was while another program is there. Null before the first one, and when it was removed.
    public AccountRow? InFront => WantsFront && front.Length > 0 ? Rows.FirstOrDefault(r => Key(r.Account) == front) : null;
    public string InFrontText => InFront is not { } row ? "" : isFront ? Phrase.Of($"In front: {row.TrayTextWithApp}") : Phrase.Of($"Last in front: {row.TrayTextWithApp}");
    public event Action? InFrontChanged;

    /// About every second while it is wanted. The taskbar and our own windows only come in front of what the person is at, so nothing changes with them.
    public async Task LookInFrontAsync()
    {
        if (looksInFront) return;
        if (!WantsFront) { front = ""; return; }
        if (backend.Front().Window is not (not 0 and var window)) return;
        looksInFront = true;
        try
        {
            var accounts = Rows.Select(r => r.Account).ToList();
            // A session in a terminal is known by the look at the sessions, when that names the conversation in front.
            var its = await Task.Run(() => backend.AccountOf(window, accounts)) ?? (AgentAlerts.InFront is { } session && session.Window == window ? session.Home : null);
            var (key, now) = (its is null ? front : Key(its), its is not null);
            if ((key, now) == (front, isFront)) return;
            (front, isFront) = (key, now);
            InFrontChanged?.Invoke();
        }
        // The next look can go well.
        catch (Exception e) when (e is not OutOfMemoryException) { }
        finally { looksInFront = false; }
    }
}
