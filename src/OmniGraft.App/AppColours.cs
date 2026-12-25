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

    /// For the stripe that a person can give an account, in the order of AccountMarks.Colours. Checked in the same way, all against each other and against the page.
    private static readonly Color[] LightStripes = [Color.FromRgb(0xCC, 0x72, 0x10), Color.FromRgb(0x3E, 0x5E, 0x0E), Color.FromRgb(0x11, 0x95, 0xB4), Color.FromRgb(0x2B, 0x33, 0xCE), Color.FromRgb(0x9E, 0x57, 0xF9), Color.FromRgb(0xAB, 0x1D, 0x72)];
    private static readonly Color[] DarkStripes = [Color.FromRgb(0x96, 0x6C, 0x13), Color.FromRgb(0x8C, 0xD0, 0x3C), Color.FromRgb(0x2B, 0xAD, 0xC1), Color.FromRgb(0x3C, 0x72, 0xCB), Color.FromRgb(0xAF, 0x7A, 0xFE), Color.FromRgb(0xE9, 0x29, 0x80)];
    /// Whether accounts show theirs. In high contrast all would look alike.
    public const string ShowsAccounts = "ShowsAccountColours";
    public static string KeyOf(string colour) => $"Account{colour}Brush";

    public static string KeyOf(Provider app) => app switch { Provider.Claude => "ClaudeBrush", Provider.ChatGpt => "ChatGptBrush", _ => "AntigravityBrush" };

    /// Again whenever the look changes. In high contrast, the person's own colours count.
    public static void Dress(ResourceDictionary resources, bool isDark, bool isHighContrast)
    {
        var colours = isDark ? Dark : Light;
        foreach (var app in Enum.GetValues<Provider>())
            resources[KeyOf(app)] = Fixed(isHighContrast ? SystemColors.WindowTextColor : colours[app switch { Provider.Claude => 0, Provider.ChatGpt => 1, _ => 2 }]);
        for (var i = 0; i < AccountMarks.Colours.Count; i++) resources[KeyOf(AccountMarks.Colours[i])] = Fixed(isHighContrast ? SystemColors.WindowTextColor : (isDark ? DarkStripes : LightStripes)[i]);
        resources[ShowsAccounts] = !isHighContrast;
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
