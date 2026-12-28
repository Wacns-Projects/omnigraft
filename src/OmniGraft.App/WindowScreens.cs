using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The screen on which the person wants the window to open. Only with numbers, so that it can be tried with screens that aren't there.</summary>
internal static class WindowScreens
{
    /// The main screen, whichever that is then. Not a place, as that is another one once a screen is moved.
    public static ScreenSpot Main { get; } = new(0, 0) { Id = "main" };

    /// The chosen one, also when it was moved. Null without a choice, and while it isn't there.
    public static ScreenNow? For(IReadOnlyList<ScreenNow> screens, ScreenSpot? spot)
    {
        if (spot is null) return null;
        if (spot == Main) return screens[0];
        if (spot.Id is { Length: > 0 } id) return screens.FirstOrDefault(s => s.Id == id);
        // Windows didn't say which monitor it is, so it is the one at that place.
        return screens.FirstOrDefault(s => s.Whole.And(new(spot.Left, spot.Top, 1, 1)).Width > 0);
    }

    /// One that isn't there stays in the list while it is chosen, or it would seem that OmniGraft forgot it.
    public static IReadOnlyList<Choice<ScreenSpot?>> Choices(IReadOnlyList<ScreenNow> screens, ScreenSpot? chosen) =>
    [
        new(null, Phrase.Of("Where it was last")), new(Main, Phrase.Of("The main screen")), .. EdgePlace.Choices(screens).Skip(1),
        .. chosen is not null && Apart(screens, chosen) is { } name ? [new Choice<ScreenSpot?>(chosen, name)] : Array.Empty<Choice<ScreenSpot?>>(),
    ];

    /// What a chosen one is called that is none of the others in the list. One that is the main screen by now is still something else than whichever is that.
    private static string? Apart(IReadOnlyList<ScreenNow> screens, ScreenSpot chosen) => chosen == Main ? null
        : For(screens, chosen) is not { } its ? Phrase.Of("Chosen screen, not there now") : its == screens[0] ? Phrase.Of("Chosen screen, now main") : null;

    public static Choice<ScreenSpot?> Chosen(IReadOnlyList<ScreenNow> screens, ScreenSpot? chosen)
    {
        // The others are named by where they are now.
        var key = chosen is null || chosen == Main || For(screens, chosen) is not { } its || its == screens[0] ? chosen : EdgePlace.SpotOf(its);
        return Choices(screens, chosen).First(c => c.Key == key);
    }

    /// Where the window is to go to be on the chosen screen: in its middle, as large as it was. Null when it stays, because it is there already or nothing else is chosen.
    public static WindowPlace? Move(IReadOnlyList<ScreenNow> screens, ScreenSpot? chosen, WindowPlace last) =>
        For(screens, chosen) is not { } screen || WindowSpot.CanStay(last, screens) && ScreenNow.Of(last.Box, screens) == screen ? null : Middle(screen, last.Width, last.Height, last.IsMaximized);

    /// Whole on that screen, and no larger than it.
    public static WindowPlace Middle(ScreenNow screen, double width, double height, bool isMaximized = false)
    {
        var (area, scale) = (screen.Area, screen.Scale);
        var (wide, high) = (Math.Min((int)Math.Round(width * scale), area.Width), Math.Min((int)Math.Round(height * scale), area.Height));
        return new(area.Left + (area.Width - wide) / 2, area.Top + (area.Height - high) / 2, wide / scale, high / scale, isMaximized) { Scale = scale, On = screen.Name };
    }
}
