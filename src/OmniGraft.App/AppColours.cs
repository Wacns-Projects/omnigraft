using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One colour for each app, the same on every page. A name always stands beside it, so nobody has to tell them apart.</summary>
internal static class AppColours
{
    // Checked for the common kinds of colour blindness, and for contrast with the page and with the letter on them.
    private static readonly Color[] Light = [Color.FromRgb(0xB8, 0x4F, 0x22), Color.FromRgb(0x00, 0x80, 0x68), Color.FromRgb(0x4A, 0x5B, 0xD0)];
    private static readonly Color[] Dark = [Color.FromRgb(0xD0, 0x60, 0x2F), Color.FromRgb(0x2B, 0xB5, 0x96), Color.FromRgb(0x7A, 0x83, 0xEE)];

    public static string KeyOf(Provider app) => app switch { Provider.Claude => "ClaudeBrush", Provider.ChatGpt => "ChatGptBrush", _ => "AntigravityBrush" };

    /// Again whenever the look changes. In high contrast, the person's own colours count.
    public static void Dress(ResourceDictionary resources, bool isDark, bool isHighContrast)
    {
        var colours = isDark ? Dark : Light;
        foreach (var app in Enum.GetValues<Provider>())
            resources[KeyOf(app)] = Fixed(isHighContrast ? SystemColors.WindowTextColor : colours[app switch { Provider.Claude => 0, Provider.ChatGpt => 1, _ => 2 }]);
        resources["OnAppBrush"] = Fixed(isHighContrast ? SystemColors.WindowColor : isDark ? Colors.Black : Colors.White);
    }

    /// What Windows or the person chose, told by the colour text has now.
    public static void Dress(Application app) =>
        Dress(app.Resources, (app.TryFindResource("TextFillColorPrimaryBrush") as SolidColorBrush)?.Color is { } text && text.R + text.G + text.B > 382, SystemParameters.HighContrast);

    private static SolidColorBrush Fixed(Color colour)
    {
        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        return brush;
    }
}
