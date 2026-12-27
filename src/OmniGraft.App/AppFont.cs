using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>How much room each line of text has.</summary>
internal enum LineSpace { Normal, Wide, ExtraWide }

/// <summary>The font of every window and the room of its lines. Both are one FontFamily that a window has and everything in it inherits, so that text of any size grows alike, and rows with it.
/// Pictures of buttons and code have fonts of their own, and keep them. With the original choice nothing is set at all.</summary>
internal static class AppFont
{
    /// Each is on every PC with Windows 11: plain, with wide letters, with serifs and numbers of one height, and with letters that few people mix up.
    public static readonly string[] Suggested = ["Arial", "Verdana", "Cambria", "Comic Sans MS"];
    private const string Sample = "The quick brown fox jumps over the lazy dog, 0123456789 $%.", Needed = "AZaz09.,:%$+-…’“”";

    private static bool listens;

    /// What the person chose, or null for the font of Windows with its own lines.
    public static FontFamily? Family { get; private set; }
    /// How many times as high as usual a line is.
    public static double Times { get; private set; } = 1;
    public static FontFamily Usual => SystemFonts.MessageFontFamily;

    /// "" for the original font. MainModel calls it.
    public static void Choose(string font, LineSpace space)
    {
        Times = TimesOf(space);
        Family = Make(font, space);
        if (!listens && Family is not null)
        {
            listens = true;
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => Begin((Window)s)));
            // Neither is a part of the window it belongs to.
            EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler((s, _) => Dress((Control)s)));
            EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((s, _) => Dress((Control)s)));
        }
        // Tests have windows on more than one thread.
        foreach (var source in PresentationSource.CurrentSources.OfType<HwndSource>().Where(s => s.CheckAccess()).ToList())
            if (source.RootVisual is Window window)
            {
                Dress(window);
                // Those that place themselves follow their own size. The small window would take another place for one that the person chose.
                if (window.SizeToContent != SizeToContent.Manual && window.WindowStartupLocation != WindowStartupLocation.Manual) GrowingWindow.KeepInside(window);
            }
    }

    private static double TimesOf(LineSpace space) => space switch { LineSpace.Wide => 1.2, LineSpace.ExtraWide => 1.4, _ => 1 };

    /// Lines are as high as with the original font, whatever the font would like, and letters stand where they stood. One that is wider is made smaller by as much, so that what fitted still fits.
    internal static FontFamily? Make(string font, LineSpace space)
    {
        if (font.Length == 0 && space == LineSpace.Normal) return null;
        var (usual, times) = (Usual, TimesOf(space));
        var made = new FontFamily { LineSpacing = usual.LineSpacing * times, Baseline = usual.Baseline + usual.LineSpacing * (times - 1) / 2 };
        var scale = font.Length == 0 ? 0 : Narrower(new(font));
        made.FamilyMaps.Add(scale > 0 ? new FontFamilyMap { Target = $"{font}, {usual.Source}", Scale = Math.Min(scale, 1) } : new FontFamilyMap { Target = usual.Source });
        return made;
    }

    /// How much smaller a font has to be to be as wide as the original. 0 for a damaged one.
    private static double Narrower(FontFamily font)
    {
        try { return Measure(Usual) / Measure(font); }
        catch (Exception e) when (IsOfFont(e)) { return 0; }
    }
    /// What a damaged font makes Windows or .NET say. That is no reason to offer none.
    internal static bool IsOfFont(Exception e) => e is System.IO.IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException
        or FormatException or ArithmeticException or IndexOutOfRangeException or System.Runtime.InteropServices.ExternalException;
    /// Below this, its letters would be too small to read.
    private const double Smallest = 0.75;

    /// Replaced by tests.
    internal static Func<FontFamily, double> Measure = Width;
    internal static double Width(FontFamily font) =>
        new FormattedText(Sample, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 100, Brushes.Black, 1).Width;

    /// The same letters in lines of the usual height, for text that is drawn into a place of a fixed height.
    public static Typeface Drawn(DependencyObject at)
    {
        var font = System.Windows.Documents.TextElement.GetFontFamily(at);
        if (font.Source is null && Times != 1)
        {
            var usual = new FontFamily { LineSpacing = Usual.LineSpacing, Baseline = Usual.Baseline };
            foreach (var map in font.FamilyMaps) usual.FamilyMaps.Add(map);
            font = usual;
        }
        return new(font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    }

    /// A dialog that was put in the middle grows to both sides, as it would have.
    private static void Begin(Window window)
    {
        if (Family is null) return;
        var before = window.ActualHeight;
        Dress(window);
        if (window.SizeToContent is not (SizeToContent.Height or SizeToContent.WidthAndHeight) || window.WindowStartupLocation == WindowStartupLocation.Manual) return;
        window.UpdateLayout();
        window.Top -= (window.ActualHeight - before) / 2;
        GrowingWindow.KeepInside(window);
    }

    private static void Dress(Control part)
    {
        if (Family is { } family) part.FontFamily = family;
        else part.ClearValue(Control.FontFamilyProperty);
        part.SetValue(TimesProperty, Times);
    }

    /// Whether this PC has it now. It can have been removed since it was chosen.
    public static bool IsHere(string font) => Fonts.SystemFontFamilies.Any(f => f.Source == font);

    /// Whether it can be the name of a font at all. A file can have anything in its place, and .NET would take some of it for a path.
    public static bool IsName(string? font) => font is { Length: <= 100 } && !font.Any(c => char.IsControl(c) || c is '/' or '\\' or '#');

    /// Those that letters and numbers can be read in. Very wide ones are left out. Looking into every font takes a moment.
    public static IReadOnlyList<string> Installed() => Installed(Fonts.SystemFontFamilies);
    internal static IReadOnlyList<string> Installed(IEnumerable<FontFamily> fonts) => [.. fonts.Where(f => IsForText(f) && Narrower(f) >= Smallest).Select(f => f.Source).Distinct().Order(StringComparer.CurrentCultureIgnoreCase)];

    internal static bool IsForText(FontFamily font)
    {
        try
        {
            return new Typeface(font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out var its) && !its.Symbol && Needed.All(c => its.CharacterToGlyphMap.ContainsKey(c));
        }
        catch (Exception e) when (IsOfFont(e)) { return false; }
    }

    private static readonly DependencyProperty TimesProperty = DependencyProperty.RegisterAttached("Times", typeof(double), typeof(AppFont),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.Inherits, (part, _) => Fit(part)));
    /// How high a text of a few lines may be at the usual height of a line. It takes the place of MaxHeight, which would cut off the last line when lines are higher.
    public static readonly DependencyProperty MostProperty = DependencyProperty.RegisterAttached("Most", typeof(double), typeof(AppFont), new(double.NaN, (part, _) => Fit(part)));
    public static double GetMost(DependencyObject part) => (double)part.GetValue(MostProperty);
    public static void SetMost(DependencyObject part, double most) => part.SetValue(MostProperty, most);
    /// The size of the text whose first line a mark stands beside. The mark goes down with it when lines are higher.
    public static readonly DependencyProperty BesideProperty = DependencyProperty.RegisterAttached("Beside", typeof(double), typeof(AppFont), new(0.0, (part, _) => Fit(part)));
    public static double GetBeside(DependencyObject part) => (double)part.GetValue(BesideProperty);
    public static void SetBeside(DependencyObject part, double size) => part.SetValue(BesideProperty, size);

    /// For what always looks the same, such as a picture that is shared.
    public static void KeepUsual(Control part) { part.FontFamily = Usual; part.SetValue(TimesProperty, 1.0); }

    private static void Fit(DependencyObject part)
    {
        if (part is not FrameworkElement its) return;
        var times = (double)its.GetValue(TimesProperty);
        if (GetMost(its) is var most && !double.IsNaN(most)) its.MaxHeight = most * times;
        if (GetBeside(its) is > 0 and var size) its.RenderTransform = times == 1 ? Transform.Identity : new TranslateTransform(0, Math.Round(size * Usual.LineSpacing * (times - 1) / 2));
    }
}
