using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One colour for each app, the same on every page. A name always stands beside it, so nobody has to tell them apart.</summary>
internal static class AppColours
{
    // In the order of Provider. Checked for the common kinds of colour blindness, and for contrast with the page and with the letter on them.
    private static readonly Color[] Light = [Color.FromRgb(0xB8, 0x4F, 0x22), Color.FromRgb(0x00, 0x80, 0x68), Color.FromRgb(0x4A, 0x5B, 0xD0), Color.FromRgb(0x75, 0x00, 0x63), Color.FromRgb(0x1F, 0x1F, 0x23)];
    private static readonly Color[] Dark = [Color.FromRgb(0xD0, 0x60, 0x2F), Color.FromRgb(0x2B, 0xB5, 0x96), Color.FromRgb(0x7A, 0x83, 0xEE), Color.FromRgb(0xF3, 0xA2, 0xFC), Color.FromRgb(0xFA, 0xFA, 0xFC)];

    /// For the stripe that a person can give an account, in the order of AccountMarks.Colours. Checked in the same way, all against each other and against the page.
    private static readonly Color[] LightStripes = [Color.FromRgb(0xCC, 0x72, 0x10), Color.FromRgb(0x3E, 0x5E, 0x0E), Color.FromRgb(0x11, 0x95, 0xB4), Color.FromRgb(0x2B, 0x33, 0xCE), Color.FromRgb(0x9E, 0x57, 0xF9), Color.FromRgb(0xAB, 0x1D, 0x72)];
    private static readonly Color[] DarkStripes = [Color.FromRgb(0x96, 0x6C, 0x13), Color.FromRgb(0x8C, 0xD0, 0x3C), Color.FromRgb(0x2B, 0xAD, 0xC1), Color.FromRgb(0x3C, 0x72, 0xCB), Color.FromRgb(0xAF, 0x7A, 0xFE), Color.FromRgb(0xE9, 0x29, 0x80)];
    /// Whether accounts show theirs. In high contrast all would look alike.
    public const string ShowsAccounts = "ShowsAccountColours";
    public static string KeyOf(string colour) => $"Account{colour}Brush";

    public static string KeyOf(Provider app) => $"{app}Brush";

    /// The same apps, further apart for whoever sees little red, green or blue. By calculation, as those of limits below, also on a row that is chosen.
    private static readonly Color[] ClearLight = [Color.FromRgb(0x84, 0x36, 0x07), Color.FromRgb(0x01, 0x84, 0x72), Color.FromRgb(0x5E, 0x17, 0xCD), Color.FromRgb(0x36, 0x00, 0x3F), Color.FromRgb(0x00, 0x00, 0x00)];
    private static readonly Color[] ClearDark = [Color.FromRgb(0xDD, 0x5B, 0x01), Color.FromRgb(0x00, 0xA2, 0x96), Color.FromRgb(0xA2, 0x60, 0xF0), Color.FromRgb(0xFF, 0xA2, 0xFC), Color.FromRgb(0xFF, 0xFF, 0xFF)];

    /// Of the bar of a limit: enough left, amber and red. Usually those of the theme.
    public const string Fine = "LimitFineBrush", Amber = "LimitAmberBrush", Red = "LimitRedBrush";
    /// The empty part of every bar and ring. The theme has the colour of a button for it, which in high contrast is that of the window, so nobody would see how long a bar can get.
    public const string Track = "BarTrackBrush";
    /// The same for many small ones side by side, such as the days without use in the calendar, which would be too much in that colour.
    public const string QuietTrack = "QuietTrackBrush";
    private static readonly (string Own, string InTheme)[] Tracks = [(Track, "ControlStrongFillColorDefaultBrush"), (QuietTrack, "ControlStrongFillColorDisabledBrush")];
    private static readonly string[] Limits = [Fine, Amber, Red], InTheme = [Accent, "SystemFillColorCautionBrush", "SystemFillColorCriticalBrush"];
    /// Windows' amber and red are as good as one colour without green light. These also differ in how light they are, and the blue doesn't follow the accent.
    private static readonly Color[] ClearLimitsLight = [Color.FromRgb(0x2E, 0x5B, 0xDA), Color.FromRgb(0xA3, 0x81, 0x18), Color.FromRgb(0x94, 0x16, 0x39)];
    private static readonly Color[] ClearLimitsDark = [Color.FromRgb(0x46, 0x9E, 0xFA), Color.FromRgb(0xFE, 0xE4, 0x84), Color.FromRgb(0xF3, 0x60, 0x6D)];

    /// The theme has the accent of Windows for the marks and bars that are plain, and that can be as dark as what is under it. The colour for what is chosen never is.
    public const string Accent = "AccentFillColorDefaultBrush";
    /// What stands on it, such as the count in the menu and the knob of a switch.
    public const string OnAccent = "TextOnAccentFillColorPrimaryBrush";
    /// What stands on the page itself in the accent, such as the sign of an agent at work, and a switch under the mouse.
    public const string AccentText = "AccentTextFillColorPrimaryBrush", AccentUnderMouse = "AccentFillColorSecondaryBrush";
    /// All that the theme has in the accent of Windows, some of it only in its own buttons, links and text boxes, and what it is in high contrast.
    private static readonly (string Key, Func<Color> InContrast)[] Accents =
    [
        (Accent, () => SystemColors.HighlightColor), (AccentUnderMouse, () => SystemColors.HighlightColor), ("AccentFillColorTertiaryBrush", () => SystemColors.HighlightColor),
        ("AccentFillColorSelectedTextBackgroundBrush", () => SystemColors.HighlightColor), ("SystemFillColorAttentionBrush", () => SystemColors.HighlightColor), (OnAccent, () => SystemColors.HighlightTextColor),
        (AccentText, () => SystemColors.HotTrackColor), ("AccentTextFillColorSecondaryBrush", () => SystemColors.HotTrackColor), ("AccentTextFillColorTertiaryBrush", () => SystemColors.HotTrackColor),
    ];

    /// Again whenever the look changes. In high contrast, the person's own colours count. Find is where the colours of the theme are.
    public static void Dress(ResourceDictionary resources, bool isDark, bool isHighContrast, bool isClear = false, Func<string, object?>? find = null)
    {
        foreach (var (key, inContrast) in Accents)
            if (isHighContrast) resources[key] = Fixed(inContrast());
            // Back to those of the theme, which stand behind them.
            else if (find is not null) resources.Remove(key);
        for (var i = 0; i < Limits.Length; i++)
            // The accent of Windows can be too dark on black. What is chosen can always be seen.
            if (isHighContrast && i == 0) resources[Fine] = Fixed(SystemColors.HighlightColor);
            else if (isClear && !isHighContrast) resources[Limits[i]] = Fixed((isDark ? ClearLimitsDark : ClearLimitsLight)[i]);
            else if ((find is null ? resources[InTheme[i]] : find(InTheme[i])) is SolidColorBrush its) resources[Limits[i]] = Fixed(its.Color);
        foreach (var (own, inTheme) in Tracks)
            if (isHighContrast) resources[own] = Fixed(SystemColors.WindowTextColor);
            else if ((find is null ? resources[inTheme] : find(inTheme)) is SolidColorBrush track) resources[own] = Fixed(track.Color);
        var colours = isClear ? isDark ? ClearDark : ClearLight : isDark ? Dark : Light;
        foreach (var app in Enum.GetValues<Provider>())
            resources[KeyOf(app)] = Fixed(isHighContrast ? SystemColors.WindowTextColor : colours[(int)app]);
        for (var i = 0; i < AccountMarks.Colours.Count; i++) resources[KeyOf(AccountMarks.Colours[i])] = Fixed(isHighContrast ? SystemColors.WindowTextColor : (isDark ? DarkStripes : LightStripes)[i]);
        resources[ShowsAccounts] = !isHighContrast;
        resources["OnAppBrush"] = Fixed(isHighContrast ? SystemColors.WindowColor : isDark ? Colors.Black : Colors.White);
    }

    /// What Windows or the person chose, told by the colour text has now.
    public static void Dress(Application app, bool isClear) =>
        Dress(app.Resources, IsDark((app.TryFindResource("TextFillColorPrimaryBrush") as SolidColorBrush)?.Color), SystemParameters.HighContrast, isClear, app.TryFindResource);

    /// What would be hard to see over a picture or what shines through, where the page can be as light as #363636 or as dark as #DBDBDB, and what it is there. By calculation, all still as far from each other as they have to be.
    private static readonly Dictionary<Color, Color> StrongLight = Pairs("CC7210 B9670D 1195B4 0E87A3 9E57F9 9B55F5 A38118 987816"),
        StrongDark = Pairs("D0602F DE6733 DD5B01 E86001 A260F0 AB68FE 966C13 A88633 8CD03C 8ED035 2BADC1 3FC6B8 3C72CB 3E92C9 AF7AFE AF7BFF E92980 F7428D");
    private static Dictionary<Color, Color> Pairs(string codes) => codes.Split(' ').Select(c => Shade.Read("#" + c)!.Value).Chunk(2).ToDictionary(p => p[0], p => p[1]);
    /// After Dress, which takes it back the next time.
    internal static void Strengthen(ResourceDictionary resources, bool isDark)
    {
        foreach (var key in Enum.GetValues<Provider>().Select(KeyOf).Concat(AccountMarks.Colours.Select(KeyOf)).Concat(Limits))
            if (resources[key] is SolidColorBrush its && (isDark ? StrongDark : StrongLight).TryGetValue(its.Color, out var strong)) resources[key] = Fixed(strong);
    }

    internal static Color Usual(Provider app, bool isDark) => (isDark ? Dark : Light)[(int)app];
    /// For an accent colour that looks like the amber or red of a limit that runs low.
    internal static void DressFine(ResourceDictionary resources, bool isDark) => resources[Fine] = Fixed((isDark ? ClearLimitsDark : ClearLimitsLight)[0]);

    /// The look is dark when its text is light.
    internal static bool IsDark(Color? text) => text is { } its && its.R + its.G + its.B > 382;

    internal static SolidColorBrush Fixed(Color colour)
    {
        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        return brush;
    }
}
