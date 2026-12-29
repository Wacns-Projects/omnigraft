using OmniGraft.Core;

namespace OmniGraft.App;

/// Widgets on the desktop. There is none until the person adds one.
internal sealed partial class MainModel
{
    public IReadOnlyList<DeskWidget> DeskWidgets { get => Settings.DeskWidgets; set => Choose(() => Settings.DeskWidgets = [.. value.Take(App.DeskWidgets.Most)]); }
    public string WidgetNote => Settings.DeskWidgets.Count is not 0 and var count ? Phrase.Count(count, $"1 on the desktop", $"{Numbers.Count(count):count} on the desktop", "widgets") : Phrase.Of("Small windows behind all others. None yet");
    public static IReadOnlyList<Choice<WidgetKind>> WidgetKinds => [.. Enum.GetValues<WidgetKind>().Select(k => new Choice<WidgetKind>(k, App.DeskWidgets.NameOf(k)))];

    /// After it was moved, which changes nothing that it shows.
    internal void KeepWidget(string id, WidgetSpot spot)
    {
        if (Settings.DeskWidgets.FindIndex(w => w.Id == id) is not (>= 0 and var at) || Settings.DeskWidgets[at].Spots.LastOrDefault() == spot) return;
        Settings.DeskWidgets[at] = Settings.DeskWidgets[at].At(spot);
        SaveSettings();
    }

    /// Puts one beside a corner of a screen, for people who don't drag. False while it isn't there.
    public Func<string, ScreenNow, ScreenCorner, bool>? PutWidget { get; set; }
}
