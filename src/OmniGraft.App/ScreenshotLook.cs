using System.Globalization;
using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>For the pictures of --screenshot: a look that the made-up person chose, such as "usage-settings+violet+clear+12h", or "zoom150" and "contrast".</summary>
internal static class ScreenshotLook
{
    public static void Choose(MainModel model, IReadOnlyCollection<string> more)
    {
        foreach (var word in more)
            if (word == "clear") model.ClearColours = true;
            else if (word == "circles") model.Rings = true;
            else if (word is "12h" or "24h") model.Clock = word == "12h" ? ClockFormat.Hours12 : ClockFormat.Hours24;
            else if (word.StartsWith("numbers") && Enum.TryParse<NumberForm>(word[7..], true, out var form)) model.NumberForm = form;
            else if (word.StartsWith("lines") && Enum.TryParse<LineSpace>(word[5..], true, out var space)) model.LineSpace = space;
            else if (word == "fontgone") model.Font = "Atkinson Hyperlegible";
            // A name without its spaces, as in "fontcomicsansms".
            else if (word.StartsWith("font") && Fonts.SystemFontFamilies.FirstOrDefault(f => f.Source.Replace(" ", "").Equals(word[4..], StringComparison.OrdinalIgnoreCase)) is { } font) model.Font = font.Source;
            else if (word.StartsWith("zoom") && int.TryParse(word[4..], NumberStyles.None, CultureInfo.InvariantCulture, out var percent) && Settings.ZoomChoices.Contains(percent)) model.Zoom = percent;
            else if (!char.IsDigit(word.FirstOrDefault('0')) && Enum.TryParse<Accent>(word, true, out var accent)) model.Accent = accent;
        // Last, as each choice above can dress the app anew.
        if (more.Contains("contrast") && Application.Current is { } app) ShowContrast(app);
    }

    /// Imitates the theme "Aquatic", as only the person can turn on high contrast, and then for the whole PC. What asks Windows itself whether it is on still hears no.
    private static void ShowContrast(Application app)
    {
        static Color Of(string colour) => (Color)ColorConverter.ConvertFromString(colour);
        var (back, text) = (Of("#202020"), Of("#FFFFFF"));
        app.ThemeMode = ThemeMode.None;
        foreach (var (colour, brush, its) in new (ResourceKey, ResourceKey, Color)[]
        {
            (SystemColors.WindowColorKey, SystemColors.WindowBrushKey, back), (SystemColors.WindowTextColorKey, SystemColors.WindowTextBrushKey, text),
            (SystemColors.ControlColorKey, SystemColors.ControlBrushKey, back), (SystemColors.ControlTextColorKey, SystemColors.ControlTextBrushKey, text),
            (SystemColors.HighlightColorKey, SystemColors.HighlightBrushKey, Of("#8EE3F0")), (SystemColors.HighlightTextColorKey, SystemColors.HighlightTextBrushKey, Of("#263B50")),
            (SystemColors.HotTrackColorKey, SystemColors.HotTrackBrushKey, Of("#75E9FC")), (SystemColors.GrayTextColorKey, SystemColors.GrayTextBrushKey, Of("#A6A6A6")),
        })
            (app.Resources[colour], app.Resources[brush]) = (its, new SolidColorBrush(its));
        app.Resources.MergedDictionaries.Add(new() { Source = new("/PresentationFramework.Fluent;component/Themes/Fluent.HC.xaml", UriKind.Relative) });
        AppColours.Dress(app.Resources, isDark: true, isHighContrast: true, find: app.TryFindResource);
        foreach (var key in Enum.GetValues<Provider>().Select(AppColours.KeyOf).Concat(AccountMarks.Colours.Select(AppColours.KeyOf))) app.Resources[key] = new SolidColorBrush(text);
        (app.Resources[AppColours.QuietTrack], app.Resources[AppColours.AccentUnderMouse], app.Resources[AppColours.AccentText]) =
            (new SolidColorBrush(text), new SolidColorBrush(Of("#8EE3F0")), new SolidColorBrush(Of("#75E9FC")));
        (app.Resources["OnAppBrush"], app.Resources[AppColours.Track], app.Resources[AppColours.Fine], app.Resources[AppColours.Accent], app.Resources[AppColours.OnAccent]) =
            (new SolidColorBrush(back), new SolidColorBrush(text), new SolidColorBrush(Of("#8EE3F0")), new SolidColorBrush(Of("#8EE3F0")), new SolidColorBrush(Of("#263B50")));
    }
}
