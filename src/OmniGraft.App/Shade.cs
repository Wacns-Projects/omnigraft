using System.Globalization;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What can be calculated about colours: how light they are, how well one is read on another, and which one is near enough and can be read.</summary>
internal static class Shade
{
    /// What text needs, by WCAG 2.2, and what a bar or a mark needs.
    public const double ForText = 4.5, ForMarks = 3;

    /// The page of Windows itself. A light page is never darker than its light one, and a dark page never lighter than its dark one, so everything on it is read at least as well as there:
    /// text, warnings, and the colours of apps, accounts and limits.
    private static readonly Color LightPage = Color.FromRgb(0xF3, 0xF3, 0xF3), DarkPage = Color.FromRgb(0x20, 0x20, 0x20);
    public static Color UsualPage(bool isDark) => isDark ? DarkPage : LightPage;
    /// How light a page has to be at least in the light look, and may be at most in the dark one.
    public static readonly double Lightest = Light(DarkPage), Darkest = Light(LightPage);

    private static double Linear(byte part) => part / 255.0 is var c && c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    private static byte Byte(double linear) => (byte)Math.Round(255 * (Math.Clamp(linear, 0, 1) is var c && c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055));
    private static (double R, double G, double B) Linear(Color c) => (Linear(c.R), Linear(c.G), Linear(c.B));
    private static double Light((double R, double G, double B) c) => 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;
    /// From 0 for black to 1 for white, as an eye takes it.
    public static double Light(Color colour) => Light(Linear(colour));

    public static double Contrast(Color a, Color b) => Light(a) is var x && Light(b) is var y ? (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05) : 0;

    /// What is seen when a colour that lets something through lies over another, as the cards of the theme do.
    public static Color Over(Color under, Color over)
    {
        byte Mix(byte a, byte b) => (byte)Math.Round(a + (b - a) * over.A / 255.0);
        return Color.FromRgb(Mix(under.R, over.R), Mix(under.G, over.G), Mix(under.B, over.B));
    }
    /// A card on a page, as the theme has it in CardBackgroundFillColorDefault.
    public static Color Card(Color page, bool isDark) => Over(page, Color.FromArgb(isDark ? (byte)0x0D : (byte)0xB3, 255, 255, 255));

    /// Only "#" and six digits or letters from A to F. .NET itself would take much more, such as the path of a file with colours.
    public static Color? Read(string? text) =>
        text is ['#', _, _, _, _, _, _] && text.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0 && int.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var all)
            ? Color.FromRgb((byte)(all >> 16), (byte)(all >> 8), (byte)all) : null;
    public static string Write(Color colour) => $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}";
    /// The colour as it is saved, or "" for none.
    public static string Clean(string? text) => Read(text) is { } colour ? Write(colour) : "";

    private static Color Of((double R, double G, double B) c) => Color.FromRgb(Byte(c.R), Byte(c.G), Byte(c.B));
    private static (double R, double G, double B) Mix((double R, double G, double B) a, (double R, double G, double B) b, double part) => (a.R + (b.R - a.R) * part, a.G + (b.G - a.G) * part, a.B + (b.B - a.B) * part);
    private static (double R, double G, double B) Grey(double light) => (light, light, light);

    /// The same kind of colour, exactly as light as wanted: with less or more of its own light, and with white in it only where that isn't enough.
    private static (double R, double G, double B) AsLight((double R, double G, double B) c, double light)
    {
        var its = Light(c);
        if (its <= 0) return Grey(light);
        var times = Math.Min(light / its, 1 / Math.Max(c.R, Math.Max(c.G, c.B)));
        c = (c.R * times, c.G * times, c.B * times);
        its = Light(c);
        return its >= light || its >= 1 ? c : Mix(c, Grey(1), (light - its) / (1 - its));
    }

    /// The page for a colour that somebody would like to have: that colour itself where everything can be read on it, or else a shade of it.
    public static Color Page(Color wanted, bool isDark)
    {
        var bound = isDark ? Lightest : Darkest;
        bool Fits(Color page) => isDark ? Light(page) <= bound : Light(page) >= bound;
        if (Fits(wanted)) return wanted;
        var (most, least) = (Math.Max(wanted.R, Math.Max(wanted.G, wanted.B)), Math.Min(wanted.R, Math.Min(wanted.G, wanted.B)));
        byte Pure(byte its) => most == least ? (byte)255 : (byte)((its - least) * 255 / (most - least));
        // A strong colour gives a strong tint, and a grey none. Never so much that it would tire the eye.
        var (grey, tint, strength) = (Grey(bound), AsLight(Linear(Color.FromRgb(Pure(wanted.R), Pure(wanted.G), Pure(wanted.B))), bound), Math.Min(1, (most - least) / 128.0));
        var page = Of(grey);
        for (var part = 0.05; part <= 1 && Tint(page) < (isDark ? 26 : 20) * strength; part += 0.05) page = Of(Mix(grey, tint, part));
        // Whole numbers can be a hair past it.
        while (!Fits(page)) page = isDark ? Color.FromRgb(Less(page.R), Less(page.G), Less(page.B)) : Color.FromRgb(More(page.R), More(page.G), More(page.B));
        return page;
        static int Tint(Color c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));
        static byte Less(byte b) => (byte)Math.Max(0, b - 1);
        static byte More(byte b) => (byte)Math.Min(255, b + 1);
    }

    /// The shades for buttons, links and selected text from one colour, each as near to it as can be read on these pages.
    public static AccentColours.Shades Accent(Color wanted, Color lightPage, Color darkPage)
    {
        Color Nearest(bool isDark, Color page)
        {
            var card = Card(page, isDark);
            var letters = isDark ? Colors.Black : Colors.White;
            // Links are a step further from the page, and stand on pictures and what shines through too.
            var worst = Card(Worst(UsualPage(isDark), isDark), isDark);
            if (!isDark) worst = Worst(UsualPage(false), false);
            bool Fits(Color c) => Contrast(isDark ? AccentColours.DarkLink(c) : AccentColours.LightLink(c), worst) >= ForText && Contrast(c, worst) >= ForMarks && Contrast(c, letters) >= ForText && Contrast(c, page) >= ForText && Contrast(c, card) >= ForText
                // A button under the mouse lets a tenth of the card through.
                && Contrast(Over(card, Color.FromArgb(230, c.R, c.G, c.B)), letters) >= ForText;
            if (Fits(wanted)) return wanted;
            var (from, its) = (Linear(wanted), Light(wanted));
            for (var step = 0.01; step < 1; step += 0.01)
                if (Of(AsLight(from, isDark ? its + (1 - its) * step : its * (1 - step))) is var shade && Fits(shade)) return shade;
            return isDark ? Colors.White : Colors.Black;
        }
        // Selected text is white in both looks, which leaves little choice.
        const double middle = 0.1775;
        return new(Nearest(false, lightPage), Nearest(true, darkPage), Of(AsLight(Linear(wanted), middle)));
    }

    /// Whether a bar in this colour could be taken for one of a limit that runs low, also by people who see little red, green or blue.
    public static bool IsLikeWarning(Color colour, bool isDark) => LooksLikeWarning(colour, isDark) || (isDark ? DarkWarnings : LightWarnings).Any(w => Sights.Skip(1).Any(s => Apart(colour, w, s) < 7.5));
    /// The same for most people.
    public static bool LooksLikeWarning(Color colour, bool isDark) => (isDark ? DarkWarnings : LightWarnings).Any(w => Apart(colour, w, Sights[0]) < 15);
    /// The one of these apps in the charts whose colour somebody could take it for.
    public static Provider? LikeApp(Color colour, bool isDark, IEnumerable<Provider> apps) => apps.Where(p => AppParts.HasTokens(p) && Apart(colour, AppColours.Usual(p, isDark), Sights[0]) < 10).Select(p => (Provider?)p).FirstOrDefault();
    /// Amber and red of the theme.
    private static readonly Color[] LightWarnings = [Color.FromRgb(0x9D, 0x5D, 0x00), Color.FromRgb(0xC4, 0x2B, 0x1C)], DarkWarnings = [Color.FromRgb(0xFC, 0xE1, 0x00), Color.FromRgb(0xFF, 0x99, 0xA4)];
    /// What people see: all, and without red, green or blue (Machado and others, 2009).
    private static readonly double[][] Sights =
    [
        [1, 0, 0, 0, 1, 0, 0, 0, 1], [0.152286, 1.052583, -0.204868, 0.114503, 0.786281, 0.099216, -0.003882, -0.048116, 1.051998],
        [0.367322, 0.860646, -0.227968, 0.280085, 0.672501, 0.047413, -0.011820, 0.042940, 0.968881], [1.255528, -0.076749, -0.178779, -0.078411, 0.930809, 0.147602, 0.004733, 0.691367, 0.303900],
    ];

    /// In hundredths of Oklab, where equal steps look about equally far apart.
    private static double Apart(Color a, Color b, double[] seen)
    {
        var (x, y) = (Seen(a, seen), Seen(b, seen));
        return 100 * Math.Sqrt((x.L - y.L) * (x.L - y.L) + (x.A - y.A) * (x.A - y.A) + (x.B - y.B) * (x.B - y.B));
    }

    private static (double L, double A, double B) Seen(Color colour, double[] seen)
    {
        var c = Linear(colour);
        double Part(int row) => Math.Clamp(seen[row] * c.R + seen[row + 1] * c.G + seen[row + 2] * c.B, 0, 1);
        var (r, g, b) = (Part(0), Part(3), Part(6));
        var (l, m, s) = (Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b), Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b), Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b));
        return (0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s, 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s, 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
    }

    /// The page's colour over what shines through, so that text and quiet text are read at 4.5:1 even over pure black or white. Its own colours for warnings are for that, too.
    public static Color Veiled(Color page) => Color.FromArgb(0xE6, page.R, page.G, page.B);
    /// The worst there can be behind text then.
    public static Color Worst(Color page, bool isDark) => Over(isDark ? Colors.White : Colors.Black, Veiled(page));
    /// For a page like that: amber, red and green for text, a little stronger than the theme's.
    public static (string Key, Color Its)[] StrongWarnings(bool isDark) =>
    [
        ("SystemFillColorCautionBrush", isDark ? Color.FromRgb(0xFC, 0xE1, 0x00) : Color.FromRgb(0x7F, 0x4B, 0x00)), ("SystemFillColorCriticalBrush", isDark ? Color.FromRgb(0xFF, 0xB0, 0xB8) : Color.FromRgb(0xAC, 0x20, 0x12)),
        ("SystemFillColorSuccessBrush", isDark ? Color.FromRgb(0x86, 0xDB, 0x7A) : Color.FromRgb(0x0C, 0x66, 0x0C)),
    ];

    /// The points of a picture, blue first and four bytes each, as they can be behind text: from the worst page above to white, or from black to it, and with as much of their colour as that leaves room for.
    public static void Soften(byte[] points, bool isDark)
    {
        var bound = Light(Worst(UsualPage(isDark), isDark));
        double[] linear = [.. Enumerable.Range(0, 256).Select(b => Linear((byte)b))];
        // Fine enough for the darkest steps. Rounded to the safe side.
        var bytes = new byte[16_385];
        for (var i = 0; i < bytes.Length; i++)
        {
            var (its, b) = (i / 16_384.0, 0);
            while (b < 255 && linear[b + 1] <= its) b++;
            bytes[i] = (byte)(isDark || linear[b] >= its ? b : b + 1);
        }
        byte Of(double its) => bytes[(int)(isDark ? Math.Floor(its * 16_384) : Math.Ceiling(its * 16_384 - 1e-9))];
        for (var i = 0; i + 3 < points.Length; i += 4)
        {
            var (r, g, b) = (linear[points[i + 2]], linear[points[i + 1]], linear[points[i]]);
            var its = Light((r, g, b));
            var light = isDark ? bound * its : bound + (1 - bound) * its;
            var (most, least) = (Math.Max(r, Math.Max(g, b)) - its, its - Math.Min(r, Math.Min(g, b)));
            var part = Math.Min(1, Math.Min(most > 0 ? (1 - light) / most : 1, least > 0 ? light / least : 1));
            (points[i + 2], points[i + 1], points[i]) = (Of(Math.Clamp(light + (r - its) * part, 0, 1)), Of(Math.Clamp(light + (g - its) * part, 0, 1)), Of(Math.Clamp(light + (b - its) * part, 0, 1)));
        }
    }
}
