using OmniGraft.Core;

namespace OmniGraft.App;

/// The mini window as rings at the edge of the screen.
internal sealed partial class MainModel
{
    /// The screens that are there. Replaced by tests.
    internal static Func<IReadOnlyList<ScreenNow>> Screens = ScreenNow.All;

    public static IReadOnlyList<Choice<MiniForm>> MiniForms =>
        [new(MiniForm.Window, Phrase.Of("A small window")), new(MiniForm.LeftEdge, Phrase.Of("Rings at the left edge")), new(MiniForm.RightEdge, Phrase.Of("Rings at the right edge"))];
    public MiniForm MiniForm { get => Settings.MiniForm; set { if (value != Settings.MiniForm) Choose(() => Settings.MiniForm = value); } }
    public bool MiniIsAtEdge => Settings.MiniForm != MiniForm.Window;
    /// Out of the way until the mouse comes to the edge.
    public bool MiniSlides { get => Settings.MiniSlides; set => Choose(() => Settings.MiniSlides = value); }

    public bool OffersMiniScreen => MiniIsAtEdge && Screens().Count > 1;
    public IReadOnlyList<Choice<ScreenSpot?>> MiniScreens => EdgePlace.Choices(Screens());
    /// The screen itself, not its place in the list, which another screen can take. While the chosen one is gone, the one where the rings are now.
    /// A list that is filled anew hands back nothing.
    public Choice<ScreenSpot?>? MiniScreen
    {
        get
        {
            var screens = Screens();
            var at = EdgePlace.ScreenFor(screens, Settings.MiniScreen);
            return EdgePlace.Choices(screens).First(c => c.Key == (at == screens[0] ? null : EdgePlace.SpotOf(at)));
        }
        set { if (value is not null && value.Key != MiniScreen!.Key) Choose(() => Settings.MiniScreen = value.Key); }
    }

    /// A screen came, went or was changed.
    public event Action? ScreensChanged;
    public void LookAtScreens()
    {
        // Windows can have put other windows over ours, or ours elsewhere.
        BeginAnew();
        ScreensChanged?.Invoke();
    }

    /// Gives the rings the keyboard, which they never take by themselves. Null while they aren't on screen.
    public Action? GoToRings { get; set; }
}
