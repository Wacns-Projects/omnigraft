namespace OmniGraft.App;

/// <summary>What the menu of the icon by the clock has, in its original order. Saved by name.</summary>
internal enum TrayItem { Open, Mini, Names, Dictation, Accounts, Refresh, StartWithWindows, Updates, Quit }

/// <summary>Which of them the person wants there, and in what order. Tray.Fill makes the menu from this.
/// What can't wait comes whatever is hidden: an update that is ready, an account list that can't be read, and dictation, whose bar never takes the keyboard.</summary>
internal static class TrayMenu
{
    public static string Label(TrayItem item) => item switch
    {
        TrayItem.Open => "Show OmniGraft", TrayItem.Mini => "Mini window", TrayItem.Names => "Hide names and emails", TrayItem.StartWithWindows => "Start with Windows",
        TrayItem.Updates => "Check for updates", _ => item.ToString(),
    };

    /// Without the first and the last, OmniGraft could be out of reach or never end.
    public static bool Stays(TrayItem item) => item is TrayItem.Open or TrayItem.Dictation or TrayItem.Quit;
    public static bool Has(Settings settings, TrayItem item) => Stays(item) || !settings.HiddenTrayItems.Contains(item.ToString());
    public static IReadOnlyList<TrayItem> Order(Settings settings) => OwnOrder<TrayItem>.Of(settings.TrayMenuOrder);
}
