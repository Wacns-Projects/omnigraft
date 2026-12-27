using System.Windows;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>The colour of buttons, switches and what is chosen: Windows' own, or one of a few that were checked.</summary>
internal enum Accent { Windows, Blue, Teal, Violet, Grey }

/// <summary>Puts an accent colour in the place of Windows' own. Every control asks for the same few shades, so they all follow.
/// There is no red, orange or yellow, which would look like a limit that runs low.</summary>
internal static class AccentColours
{
    /// For the light look, which has white letters on it, for the dark one with black letters, and one between them for selected text in both.
    internal sealed record Shades(Color Light, Color Dark, Color Middle);

    // Chosen by calculation. LookTests has what they were checked for.
    private static readonly Dictionary<Accent, Shades> All = new()
    {
        [Accent.Blue] = new(Color.FromRgb(0x07, 0x51, 0x9D), Color.FromRgb(0x6A, 0xB4, 0xFF), Color.FromRgb(0x26, 0x75, 0xD1)),
        [Accent.Teal] = new(Color.FromRgb(0x0F, 0x62, 0x77), Color.FromRgb(0x2E, 0xDC, 0xE6), Color.FromRgb(0x23, 0x7E, 0x97)),
        [Accent.Violet] = new(Color.FromRgb(0x84, 0x1A, 0x9F), Color.FromRgb(0xC4, 0x87, 0xFF), Color.FromRgb(0xA8, 0x4B, 0xC9)),
        [Accent.Grey] = new(Color.FromRgb(0x3A, 0x40, 0x4B), Color.FromRgb(0xCD, 0xD5, 0xE2), Color.FromRgb(0x6E, 0x75, 0x81)),
    };

    /// Null for Windows' own.
    internal static Shades? Of(Accent accent) => All.GetValueOrDefault(accent);

    /// The checked shades of the one that begins with this colour, as somebody's own colour can come from a scheme.
    internal static Shades? Of(Color middle) => All.Values.FirstOrDefault(s => s.Middle == middle);

    /// The colour of a button now, for a square beside the name.
    public static Color Shown(Accent accent, bool isDark) => Of(accent) is { } own ? isDark ? own.Dark : own.Light : isDark ? SystemColors.AccentColorLight2 : SystemColors.AccentColorDark1;

    /// The shades that the theme of WPF asks for. Buttons have Dark1 or Light2, and links Dark2 or Light3.
    private static readonly (ResourceKey Key, Func<Shades, Color> Of)[] Places =
    [
        (SystemColors.AccentColorKey, s => s.Middle),
        (SystemColors.AccentColorDark1Key, s => s.Light), (SystemColors.AccentColorDark2Key, s => LightLink(s.Light)), (SystemColors.AccentColorDark3Key, s => Towards(s.Light, Colors.Black, 0.4)),
        (SystemColors.AccentColorLight1Key, s => Towards(s.Middle, s.Dark, 0.5)), (SystemColors.AccentColorLight2Key, s => s.Dark), (SystemColors.AccentColorLight3Key, s => DarkLink(s.Dark)),
    ];

    internal static Color LightLink(Color button) => Towards(button, Colors.Black, 0.2);
    internal static Color DarkLink(Color button) => Towards(button, Colors.White, 0.3);
    private static Color Towards(Color from, Color to, double part)
    {
        byte Mix(byte a, byte b) => (byte)Math.Round(a + (b - a) * part);
        return Color.FromRgb(Mix(from.R, to.R), Mix(from.G, to.G), Mix(from.B, to.B));
    }

    /// True when something changed. In high contrast, the person's own colours count.
    internal static bool Choose(ResourceDictionary resources, Accent accent, bool isHighContrast) => Choose(resources, Of(accent), isHighContrast);
    internal static bool Choose(ResourceDictionary resources, Shades? shades, bool isHighContrast)
    {
        if (isHighContrast) shades = null;
        var changed = false;
        foreach (var (key, of) in Places)
        {
            object? wanted = shades is null ? null : of(shades);
            if (Equals(resources.Contains(key) ? resources[key] : null, wanted)) continue;
            changed = true;
            if (wanted is null) resources.Remove(key); else resources[key] = wanted;
        }
        return changed;
    }

    public static void Dress(Application app, Shades? shades, ThemeMode mode)
    {
        // The theme reads the shades only while it is loaded, so it has to come anew. Nothing is drawn in between.
        if (Choose(app.Resources, shades, SystemParameters.HighContrast)) app.ThemeMode = ThemeMode.None;
        if (app.ThemeMode != mode) app.ThemeMode = mode;
    }
}
