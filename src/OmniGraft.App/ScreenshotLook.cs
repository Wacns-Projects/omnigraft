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
            // The choice of language, as it will be once some are ready.
            else if (word == "languages") Languages.Ready = [.. Languages.Files];
            // For the pictures of right to left, and of texts that are longer: "languageright", "languagelong", or that of a file, as in "languagear".
            else if (word.StartsWith("language")) Languages.Use(word[8..] switch { "long" => MadeUpLanguages.Long, "right" => MadeUpLanguages.Right, var code => Languages.Read(code) });
            else if (word == "circles") model.Rings = true;
            else if (word is "12h" or "24h") model.Clock = word == "12h" ? ClockFormat.Hours12 : ClockFormat.Hours24;
            else if (word.StartsWith("numbers") && Enum.TryParse<NumberForm>(word[7..], true, out var form)) model.NumberForm = form;
            else if (word.StartsWith("lines") && Enum.TryParse<LineSpace>(word[5..], true, out var space)) model.LineSpace = space;
            else if (word == "fontgone") model.Font = "Atkinson Hyperlegible";
            // "schemesea" or "backsolid", and own colours as in "page402060" and "accentff0000". The picture is made up.
            else if (word.StartsWith("scheme") && Enum.TryParse<Scheme>(word[6..], true, out var scheme)) model.Scheme = scheme;
            else if (word.StartsWith("page") && Shade.Read("#" + word[4..]) is { } page) (model.Scheme, model.OwnPage) = (Scheme.Own, Shade.Write(page));
            else if (word.StartsWith("accent") && Shade.Read("#" + word[6..]) is { } own) (model.Scheme, model.OwnAccent) = (Scheme.Own, Shade.Write(own));
            else if (word.StartsWith("back") && Enum.TryParse<WindowBack>(word[4..], true, out var back))
            {
                if (back == WindowBack.Picture) model.TakePicture(MadeUp());
                model.WindowBack = back;
            }
            else if (word == "themefile") _ = OpenTheme(model);
            // A name without its spaces, as in "fontcomicsansms".
            else if (word.StartsWith("font") && Fonts.SystemFontFamilies.FirstOrDefault(f => f.Source.Replace(" ", "").Equals(word[4..], StringComparison.OrdinalIgnoreCase)) is { } font) model.Font = font.Source;
            else if (word.StartsWith("zoom") && int.TryParse(word[4..], NumberStyles.None, CultureInfo.InvariantCulture, out var percent) && Settings.ZoomChoices.Contains(percent)) model.Zoom = percent;
            else if (!char.IsDigit(word.FirstOrDefault('0')) && Enum.TryParse<Accent>(word, true, out var accent)) model.Accent = accent;
        // Last, as each choice above can dress the app anew.
        if (more.Contains("contrast") && Application.Current is { } app) ShowContrast(app);
    }

    /// As after a theme file was opened, which can be taken back.
    private static async Task OpenTheme(MainModel model)
    {
        var folder = System.IO.Directory.CreateTempSubdirectory("omnigraft-look-").FullName;
        try
        {
            var file = System.IO.Path.Combine(folder, "Evening" + ThemeFile.Ending);
            ThemeFile.Save(file, "#7A4FC9", "#A84BC9");
            await model.OpenThemeAsync(file);
        }
        finally { System.IO.Directory.Delete(folder, true); }
    }

    /// Hills under a sky, with everything a photo can have: dark, light and strong colours.
    private static byte[] MadeUp()
    {
        var drawing = new DrawingVisual();
        using (var pen = drawing.RenderOpen())
        {
            pen.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x1B, 0x4F, 0xA8), Color.FromRgb(0xFF, 0xC4, 0x6B), 90), null, new(0, 0, 1600, 1000));
            pen.DrawEllipse(Brushes.White, null, new(1150, 380), 90, 90);
            foreach (var (colour, x, high) in new[] { (Color.FromRgb(0x5E, 0x7F, 0x9E), 300, 420), (Color.FromRgb(0x2E, 0x6B, 0x45), 1200, 340), (Color.FromRgb(0x12, 0x22, 0x18), 700, 200) })
                pen.DrawEllipse(new SolidColorBrush(colour), null, new(x, 1000), 900, high);
        }
        var its = new System.Windows.Media.Imaging.RenderTargetBitmap(1600, 1000, 96, 96, PixelFormats.Pbgra32);
        its.Render(drawing);
        using var made = new System.IO.MemoryStream();
        new System.Windows.Media.Imaging.JpegBitmapEncoder { Frames = { System.Windows.Media.Imaging.BitmapFrame.Create(its) } }.Save(made);
        return made.ToArray();
    }

    /// Imitates the theme "Aquatic", as only the person can turn on high contrast, and then for the whole PC. What asks Windows itself whether it is on still hears no.
    private static void ShowContrast(Application app)
    {
        static Color Of(string colour) => (Color)ColorConverter.ConvertFromString(colour);
        var (back, text) = (Of("#202020"), Of("#FFFFFF"));
        app.ThemeMode = ThemeMode.None;
        Schemes.Choose(app.Resources, null, isDark: true, isHighContrast: true);
        WindowPaint.Choose(WindowBack.Windows, null, isDark: true, isHighContrast: true, "", null);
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
