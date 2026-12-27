using OmniGraft.Core;

namespace OmniGraft.App;

/// How the window comes and goes, and what it shows when it comes back.
internal sealed partial class MainModel
{
    private bool wasListed;

    public bool QuitOnClose { get => Settings.QuitOnClose; set => Choose(() => Settings.QuitOnClose = value); }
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
            return now is null || now.Name == was.Name ? $"{HiddenNames.FullName(was)} is no longer in the list, so nothing was done." : $"{HiddenNames.FullName(was)} has another name now, so nothing was done.";
        }
        catch (Exception e) { return Problem.Describe(e, "The account list can’t be read."); }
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
