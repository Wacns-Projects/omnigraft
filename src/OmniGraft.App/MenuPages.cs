using System.Collections.ObjectModel;

namespace OmniGraft.App;

/// <summary>Which pages there are, which of them stand in the menu, and in what order. The menu, its numbers, the palette and Settings all ask here.
/// A page can be hidden, which only takes it out of the menu, or turned off with its feature, and then it is nowhere.</summary>
internal static class MenuPages
{
    private static readonly Place[] all = Enum.GetValues<Place>();

    public static string Label(Place page) => page == Place.Usage ? "Usage and cost" : page.ToString();
    public static string Icon(Place page) => page switch
    {
        Place.Accounts => "\uE716", Place.Usage => "\uE9D9", Place.Conversations => "\uE8BD", Place.Agents => "\uE99A", Place.Subscriptions => "\uE8C7", _ => "\uE713",
    };

    public static KeyAction KeyOf(Place page) => Enum.Parse<KeyAction>(page.ToString());

    /// Without them, nobody would find the way back.
    public static bool Stays(Place page) => page is Place.Accounts or Place.Settings;
    /// False while its feature is turned off.
    public static bool IsThere(Settings settings, Place page) => settings.ShowConversations || page is not (Place.Conversations or Place.Agents);
    public static bool IsHidden(Settings settings, Place page) => !Stays(page) && settings.HiddenPages.Contains(page.ToString());

    /// Every page. One that the saved order doesn't know, as it is new, comes after the one it follows originally.
    public static IReadOnlyList<Place> Order(Settings settings)
    {
        var names = Enum.GetNames<Place>();
        return [.. Names(settings).Where(names.Contains).Select(Enum.Parse<Place>)];
    }

    /// Also those that only a newer version has, in their places.
    private static List<string> Names(Settings settings)
    {
        var order = settings.PageOrder.ToList();
        for (var i = 0; i < all.Length; i++)
            if (!order.Contains($"{all[i]}")) order.Insert(i == 0 ? 0 : order.IndexOf($"{all[i - 1]}") + 1, $"{all[i]}");
        return order;
    }

    public static IReadOnlyList<Place> InMenu(Settings settings) => [.. Order(settings).Where(p => IsThere(settings, p) && !IsHidden(settings, p))];
    /// Those that can only be opened from elsewhere.
    public static IReadOnlyList<Place> LeftOut(Settings settings) => [.. Order(settings).Where(p => IsThere(settings, p) && IsHidden(settings, p))];

    /// Only this page moves, also among pages that only a newer version has.
    public static void Move(Settings settings, Place page, Place beside, bool after)
    {
        if (page == beside) return;
        var order = Names(settings);
        order.Remove($"{page}");
        order.Insert(order.IndexOf($"{beside}") + (after ? 1 : 0), $"{page}");
        settings.PageOrder = order;
    }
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
