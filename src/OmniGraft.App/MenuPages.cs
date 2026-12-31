using System.Collections.ObjectModel;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Which pages there are, which of them stand in the menu, and in what order. The menu, its numbers, the palette and Settings all ask here.
/// A page can be hidden, which only takes it out of the menu, or turned off with its feature, and then it is nowhere.</summary>
internal static class MenuPages
{
    public static string Label(Place page) => page switch
    {
        Place.Accounts => Phrase.Of("Accounts"), Place.Usage => Phrase.Of("Usage and cost"), Place.Conversations => Phrase.Of("Conversations"),
        Place.Agents => Phrase.Of("Agents"), Place.Subscriptions => Phrase.Of("Subscriptions"), Place.Tools => Phrase.Of("Tools and skills"), Place.Projects => Phrase.Of("Projects"), _ => Phrase.Of("Settings"),
    };
    public static string Icon(Place page) => page switch
    {
        Place.Accounts => "\uE716", Place.Usage => "\uE9D9", Place.Conversations => "\uE8BD", Place.Agents => "\uE99A", Place.Subscriptions => "\uE8C7", Place.Tools => "\uE90F", Place.Projects => "\uE8F4", _ => "\uE713",
    };

    public static KeyAction KeyOf(Place page) => Enum.Parse<KeyAction>(page.ToString());

    /// Without them, nobody would find the way back.
    public static bool Stays(Place page) => page is Place.Accounts or Place.Settings;
    /// Whether it can be in a window of its own. The accounts are what notifications, the mini window and most of the palette lead to, and Settings what every other page leads to.
    /// Without them the main window would have nothing to go back to.
    public static bool CanGoOut(Place page) => !Stays(page);
    /// False while its feature is turned off.
    public static bool IsThere(Settings settings, Place page) => settings.ShowConversations || page is not (Place.Conversations or Place.Agents);
    public static bool IsHidden(Settings settings, Place page) => !Stays(page) && settings.HiddenPages.Contains(page.ToString());

    /// Every page, also those that are hidden or off.
    public static IReadOnlyList<Place> Order(Settings settings) => OwnOrder<Place>.Of(settings.PageOrder);

    public static IReadOnlyList<Place> InMenu(Settings settings) => [.. Order(settings).Where(p => IsThere(settings, p) && !IsHidden(settings, p))];
    /// Those that can only be opened from elsewhere.
    public static IReadOnlyList<Place> LeftOut(Settings settings) => [.. Order(settings).Where(p => IsThere(settings, p) && IsHidden(settings, p))];

    public static void Move(Settings settings, Place page, Place beside, bool after) => settings.PageOrder = OwnOrder<Place>.Moved(settings.PageOrder, page, beside, after);
}

internal static class InPlace
{
    /// Makes a list on screen the same as another one. Moved one by one, so that the keyboard stays where it is.
    public static void Follow<T>(this ObservableCollection<T> shown, IReadOnlyList<T> wanted)
    {
        foreach (var gone in shown.Except(wanted).ToList()) shown.Remove(gone);
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = shown.IndexOf(wanted[i]);
            if (at < 0) shown.Insert(i, wanted[i]);
            else if (at != i) shown.Move(at, i);
        }
    }
}
