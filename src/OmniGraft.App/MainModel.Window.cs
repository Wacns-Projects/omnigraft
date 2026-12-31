using OmniGraft.Core;

namespace OmniGraft.App;

/// How the window comes and goes, and what it shows when it comes back.
internal sealed partial class MainModel
{
    private bool wasListed;

    public bool QuitOnClose { get => Settings.QuitOnClose; set => Choose(() => Settings.QuitOnClose = value); }
    /// Without it, the window stays in the taskbar when it is closed.
    public bool ShowsTrayIcon { get => !Settings.HideTrayIcon; set => Choose(() => Settings.HideTrayIcon = !value); }
    public string TrayIconNote => (ShowsTrayIcon, QuitOnClose) switch
    {
        (true, true) => Phrase.Of("Closing the window quits OmniGraft, with or without it"),
        (true, false) => Phrase.Of("Without it, the window stays in the taskbar when you close it"),
        (false, true) => Phrase.Of("Closing the window quits OmniGraft, and so does the button below. The icon comes only for as long as a notification is shown."),
        _ => Phrase.Of("The window stays in the taskbar when you close it, and opening OmniGraft again always shows it. The icon comes only for as long as a notification is shown. The button below quits OmniGraft."),
    };
    /// What the icon would have in its menu.
    public bool OffersQuit => !ShowsTrayIcon;
    /// The name stands at the icon and in the panel, which only its key opens while there is no icon.
    public bool CanNameOnScreen => ShowConversations && (ShowsTrayIcon || UsageKey.Works);
    public string OnScreenNote => ShowsTrayIcon ? "" : UsageKey.Works ? Phrase.Of($"The icon is hidden now. {UsageKey.Text} shows the name, above your limits.")
        : Phrase.Of("Not while the icon by the clock is hidden. You can show it again under Windows and updates.");
    public bool NameWindows { get => Settings.NameWindows; set => Choose(() => Settings.NameWindows = value); }
    /// The end of OmniGraft.
    public void UnnameWindows() => backend.NameWindows(false);
    public string CloseNote => Settings.QuitOnClose ? "" : ShowsTrayIcon ? Phrase.Of("It then stays at its icon by the clock") : Phrase.Of("It then stays in the taskbar");
    public string StartNote => ShowsTrayIcon ? Phrase.Of("Without the window, only its icon by the clock shows") : Phrase.Of("Without the window, only its button in the taskbar shows");
    public string InstallNote => Phrase.Of("When OmniGraft has been closed or minimized for 5 minutes, or left out of sight behind other windows for an hour, and nothing is running that it would cut off. OmniGraft restarts for it and comes back the same way, without coming to the front. It needs the two choices above.");
    /// After an update without a window.
    public string ComesBackText => ShowsTrayIcon ? Phrase.Of("It is by the clock, as before.") : InTaskbarText;
    private static string InTaskbarText => Phrase.Of("It is in the taskbar, as before.");
    public string OutNote => ShowsTrayIcon ? Phrase.Of("The icon by the clock brings it back. Minimizing then hides it as well.") : Phrase.Of("Not while the icon by the clock is hidden, as nothing would bring it back");
    /// Under the choices about the icon.
    public string TrayCardNote => ShowsTrayIcon ? "" : Phrase.Of("The icon is hidden now. You can show it again under Windows and updates.");
    public bool ClickOpensWindow { get => Settings.ClickOpensWindow; set => Choose(() => Settings.ClickOpensWindow = value); }
    public bool ShowAtSignIn { get => Settings.ShowAtSignIn; set => Choose(() => Settings.ShowAtSignIn = value); }

    /// With one screen there is nothing to choose, unless the chosen one is away.
    public bool OffersOpenOn => Screens().Count > 1 || Settings.OpenOn is not null;
    public IReadOnlyList<Choice<ScreenSpot?>> OpenOnChoices => WindowScreens.Choices(Screens(), Settings.OpenOn);
    /// A list that is filled anew hands back nothing.
    public Choice<ScreenSpot?>? OpenOn
    {
        get => WindowScreens.Chosen(Screens(), Settings.OpenOn);
        set { if (value is not null && value.Key != OpenOn!.Key) Choose(() => Settings.OpenOn = value.Key); }
    }

    /// What the list shows once names can be seen again: a tag that is put aside comes back unless there is another filter by then.
    private string ToList => aside.Tag.Length > 0 ? "#" + aside.Tag : Shown!;

    private void KeepListed()
    {
        if (ToList == Settings.Listed) return;
        Settings.Listed = ToList;
        SaveSettings();
    }

    /// Looks an account up again before something is done with it, as another program can have changed the list. Says what is wrong, or nothing.
    public async Task<string> LookAgainAsync(AccountRow row, Account was)
    {
        try
        {
            var now = (await Task.Run(backend.Accounts)).FirstOrDefault(a => (a.Provider, a.DataDir, a.Created) == (was.Provider, was.DataDir, was.Created));
            if (now?.Name == was.Name && Rows.Contains(row)) return "";
            await LoadAsync();
            return now is null || now.Name == was.Name ? Phrase.Of($"{HiddenNames.FullName(was)} is no longer in the list, so nothing was done.") : Phrase.Of($"{HiddenNames.FullName(was)} has another name now, so nothing was done.");
        }
        catch (Exception e) { return Problem.Describe(e, Phrase.Of("The account list can’t be read.")); }
    }

    /// Only once the accounts are there, as before that no tag is known.
    private void ListAsBefore()
    {
        if (wasListed) return;
        wasListed = true;
        // It can be one of the names, so it waits like one that was there when they were hidden.
        if (Settings.HideNames && Settings.Listed.StartsWith('#')) aside.Tag = Settings.Listed[1..];
        else Shown = Settings.Listed;
    }
}
