using System.Windows;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>A background and an accent colour that go together, or two of the person's own.</summary>
internal enum Scheme { Original, Sea, Forest, Dusk, Sand, Slate, Own }

/// <summary>The colours that a choice comes to. Null pages are those of Windows, and null shades its accent.</summary>
internal sealed record SchemeLook(Color? LightPage, Color? DarkPage, AccentColours.Shades? Accent)
{
    public Color? Page(bool isDark) => isDark ? DarkPage : LightPage;
}

/// <summary>Colours the page, and what lies on it without letting it through: menus, lists that open, tips and the small windows. Cards, lines and text of the theme are see-through or keep their colours,
/// and Shade.Page never gives a page on which they would be read worse than on that of Windows.</summary>
internal static class Schemes
{
    /// What a scheme is made of. The accents are those that were checked against warnings and apps.
    private static readonly Dictionary<Scheme, (Color Page, Accent Accent)> All = new()
    {
        [Scheme.Sea] = (Color.FromRgb(0x1E, 0x6F, 0xC4), Accent.Blue), [Scheme.Forest] = (Color.FromRgb(0x2E, 0x8B, 0x57), Accent.Teal), [Scheme.Dusk] = (Color.FromRgb(0x7A, 0x4F, 0xC9), Accent.Violet),
        [Scheme.Sand] = (Color.FromRgb(0xC9, 0xA3, 0x5B), Accent.Blue), [Scheme.Slate] = (Color.FromRgb(0x6B, 0x78, 0x90), Accent.Grey),
    };

    /// The two colours that somebody begins with who wants to change a scheme, and that a theme file holds.
    public static (string Page, string Accent) Begin(Scheme scheme, Accent accent) => All.TryGetValue(scheme, out var its)
        ? (Shade.Write(its.Page), Shade.Write(AccentColours.Of(its.Accent)!.Middle))
        : (Shade.Write(Shade.UsualPage(false)), Shade.Write(AccentColours.Of(accent)?.Middle ?? SystemColors.AccentColor));

    public static SchemeLook Of(Settings settings) => Of(settings.Scheme, settings.Accent, settings.OwnPage, settings.OwnAccent);
    public static SchemeLook Of(Scheme scheme, Accent accent, string ownPage = "", string ownAccent = "")
    {
        if (scheme != Scheme.Own) return All.TryGetValue(scheme, out var its) ? new(Shade.Page(its.Page, false), Shade.Page(its.Page, true), AccentColours.Of(its.Accent)) : new(null, null, AccentColours.Of(accent));
        Color? In(bool isDark) => Shade.Read(ownPage) is { } page ? Shade.Page(page, isDark) : null;
        var (light, dark) = (In(false), In(true));
        return new(light, dark, Shade.Read(ownAccent) is { } own ? AccentColours.Of(own) ?? Shade.Accent(own, light ?? Shade.UsualPage(false), dark ?? Shade.UsualPage(true)) : null);
    }

    private static readonly string[] Pages = ["SolidBackgroundFillColorBaseBrush", "ApplicationBackgroundBrush", "WindowBackground", "ContentDialogBackground", "MessageBoxBackground", "NavigationWindowBackground", "LoadingScreenBackground"],
        /// What opens above the page is as light as a card on it.
        Above = ["SolidBackgroundFillColorTertiaryBrush", "SolidBackgroundFillColorQuarternaryBrush", "ComboBoxDropDownBackground", "ContextMenuBackground", "DatePickerPopupBackground", "FlyoutBackground", "ToolTipBackground",
            "ToolTipBackgroundBrush", "SnackBarBackground", "ScrollBarTrackFillPointerOver", "ListBoxBackground", "TabViewItemHeaderBackgroundSelected"],
        /// A box that is typed in.
        Typed = ["ControlFillColorInputActiveBrush", "TextControlBackgroundFocused", "DatePickerBackgroundFocused", "CalendarViewBackground"];
    internal static IReadOnlyList<string> Places { get; } = [.. Pages, .. Above, .. Typed];

    /// In high contrast nothing is left of a scheme.
    internal static void Choose(ResourceDictionary resources, Color? page, bool isDark, bool isHighContrast)
    {
        foreach (var key in Places) resources.Remove(key);
        if (page is not { } its || isHighContrast) return;
        var (back, above) = (AppColours.Fixed(its), AppColours.Fixed(Shade.Card(its, isDark)));
        foreach (var key in Pages) resources[key] = back;
        foreach (var key in Above) resources[key] = above;
        // In the light look such a box is white.
        if (isDark) foreach (var key in Typed) resources[key] = AppColours.Fixed(Color.FromArgb(0xB3, its.R, its.G, its.B));
    }

    /// Everything the person chose about colours, in the order in which one builds on the other.
    public static void Dress(Application app, MainModel model, ThemeMode mode)
    {
        var (look, isHighContrast) = (Of(model.Settings), SystemParameters.HighContrast);
        AccentColours.Dress(app, look.Accent, mode);
        foreach (var (key, _) in Shade.StrongWarnings(false)) app.Resources.Remove(key);
        var isDark = AppColours.IsDark((app.TryFindResource("TextFillColorPrimaryBrush") as SolidColorBrush)?.Color);
        Choose(app.Resources, look.Page(isDark), isDark, isHighContrast);
        AppColours.Dress(app, model.ClearColours);
        if (!model.ClearColours && !isHighContrast && look.Accent is { } accent && Shade.IsLikeWarning(isDark ? accent.Dark : accent.Light, isDark)) AppColours.DressFine(app.Resources, isDark);
        // After the limits took theirs, which stay as they are.
        var (whyNot, picture) = (WindowPaint.WhyNot(), model.PictureBrush(isDark));
        if (WindowPaint.IsUneven(WindowPaint.Of(model.WindowBack, look.Page(isDark), isDark, isHighContrast, whyNot.Length == 0, picture)))
        {
            foreach (var (key, its) in Shade.StrongWarnings(isDark)) app.Resources[key] = AppColours.Fixed(its);
            AppColours.Strengthen(app.Resources, isDark);
        }
        WindowPaint.Choose(model.WindowBack, look.Page(isDark), isDark, isHighContrast, whyNot, picture);
        model.TellColours(whyNot);
    }
}
