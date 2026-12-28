using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The language of the windows. A window or a part of one calls Dress after InitializeComponent, and what its XAML says is then in the chosen language. Texts in C# go through Phrase.
/// One language holds from the start of OmniGraft to its end. In English none of this does anything.</summary>
internal static class Languages
{
    /// Those that people may choose, by the names of their files in the folder Languages. Nobody writes them down: a language is offered once nearly all of its file is translated.
    /// Crowdin gives only what somebody has approved. Until then there is no choice in Settings, and OmniGraft stays English on every PC. docs/languages.md has more. Only tests and pictures set it.
    internal static IReadOnlyList<string> Ready { get => ready ?? (offered ??= [.. Files.Where(c => IsDone(Read(c)))]); set => ready = value; }
    private static IReadOnlyList<string>? ready, offered;
    /// A few new texts in a version don't take a language away. They are English until they are translated.
    internal const double Enough = 0.9;
    internal static bool IsDone(PhraseBook book) => book.Share >= Enough;
    private static bool IsReady(string code) => ready is null && offered is null ? IsDone(Read(code)) : Ready.Contains(code);

    /// Every language there is a file for, also those that aren't ready.
    internal static IEnumerable<string> Files => typeof(Languages).Assembly.GetManifestResourceNames().Where(n => n.StartsWith(Folder)).Select(n => n[Folder.Length..^Ending.Length]).Order(StringComparer.Ordinal);
    private const string Folder = "Languages/", Ending = ".po";

    /// The start asks first whether a language is done, and then for the language.
    private static PhraseBook? last;
    internal static PhraseBook Read(string code)
    {
        if (last is { } its && its.Code == code) return its;
        using var file = new StreamReader(typeof(Languages).Assembly.GetManifestResourceStream(Folder + code + Ending) ?? throw new GraftException($"OmniGraft has no language “{code}”."));
        return last = PhraseBook.Read(file.ReadToEnd(), code);
    }

    /// For somebody who translates: a file of theirs, or the code of one that OmniGraft has. Only with --demo.
    public static void Try(string codeOrFile)
    {
        if (!codeOrFile.EndsWith(Ending, StringComparison.OrdinalIgnoreCase)) { Use(Read(codeOrFile)); return; }
        try { Use(PhraseBook.Read(File.ReadAllText(codeOrFile))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException("The language file can’t be opened."); }
    }

    /// Before the first text, which can be a message before any window or be kept by one.
    public static void StartFrom(string root) => Start(Chosen(root));

    /// The only choice that is needed before the settings are. "" when nobody can say it now: a damaged file is dealt with by whoever reads all of it.
    /// One look without waiting, as every start does this, also one that only shows the window that is open. Whoever reads all of the settings has the patience for a file that is held.
    internal static string Chosen(string root)
    {
        try
        {
            using var file = new StreamReader(new FileStream(SettingsFile.PathIn(root), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            return JsonNode.Parse(file.ReadToEnd()) is JsonObject all && all[nameof(Settings.Language)] is JsonValue its && its.TryGetValue(out string? code) ? code : "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException) { return ""; }
    }

    /// The language that was chosen, or that of Windows for "". English when there is none that is ready. A second time only at the start itself, when a restore brought another one.
    public static void Start(string chosen, CultureInfo? windows = null)
    {
        var code = CodeFor(chosen, windows ?? CultureInfo.CurrentUICulture);
        if (code == Phrase.Book?.Code) return;
        if (Phrase.Book is not null && ofWindows is not null) (CultureInfo.CurrentCulture, CultureInfo.DefaultThreadCurrentCulture) = (ofWindows, null);
        Use(code is null ? null : Read(code));
    }
    private static CultureInfo? ofWindows;

    /// Null for English. One that was chosen in a later version, and isn't here, is English too.
    internal static string? CodeFor(string chosen, CultureInfo windows)
    {
        // Only the file that is asked for is read, as the first window waits for this.
        string? Its(string name) => (ready ?? Files).FirstOrDefault(r => r.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } code && IsReady(code) ? code : null;
        if (chosen.Length > 0) return Its(chosen);
        for (var its = windows; its.Name.Length > 0; its = its.Parent)
            if (Its(its.Name) is { } code) return code;
        return null;
    }

    /// For Settings: as Windows, English, and each that is ready, by the names that they have themselves.
    public static IReadOnlyList<Choice<string>> Choices => [new("", Phrase.Of("Same as Windows")), new("en", "English"), .. Ready.Select(r => new Choice<string>(r, Read(r).Name))];

    internal static void Use(PhraseBook? book)
    {
        if (Phrase.Book is null) ofWindows = CultureInfo.CurrentCulture;
        Phrase.Book = book;
        if (book is null) return;
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = Mixed(book.Code, CultureInfo.CurrentCulture);
        Listen();
    }

    /// Days and months in the language of the app, and all else as the person has it in Windows: the clock, the order of a short date, the marks in numbers and the first day of the week.
    internal static CultureInfo Mixed(string code, CultureInfo region)
    {
        CultureInfo its;
        try { its = CultureInfo.GetCultureInfo(code, predefinedOnly: true); }
        catch (CultureNotFoundException) { return region; }
        if (its.TwoLetterISOLanguageName == region.TwoLetterISOLanguageName) return region;
        var mixed = (CultureInfo)its.Clone();
        mixed.NumberFormat = (NumberFormatInfo)region.NumberFormat.Clone();
        var dates = mixed.DateTimeFormat;
        if (dates.Calendar is not GregorianCalendar && its.OptionalCalendars.OfType<GregorianCalendar>().FirstOrDefault() is { } calendar) dates.Calendar = calendar;
        var from = region.DateTimeFormat;
        // Another calendar has other years, so its pattern would say something wrong here.
        if (from.Calendar is GregorianCalendar) (dates.ShortDatePattern, dates.DateSeparator) = (from.ShortDatePattern, from.DateSeparator);
        (dates.ShortTimePattern, dates.LongTimePattern, dates.TimeSeparator, dates.FirstDayOfWeek) = (from.ShortTimePattern, from.LongTimePattern, from.TimeSeparator, from.FirstDayOfWeek);
        return CultureInfo.ReadOnly(mixed);
    }

    /// For a file that stays English: its texts and its days and months, but the clock and the numbers of the person.
    internal static T InEnglish<T>(Func<T> make)
    {
        if (Phrase.Book is null) return make();
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = Mixed("en", before);
        try { return Phrase.InEnglish(make); }
        finally { CultureInfo.CurrentCulture = before; }
    }

    private static bool listens;
    /// From right to left holds for all of a window. Neither a tip nor a menu is a part of the window it belongs to.
    private static void Listen()
    {
        if (listens) return;
        listens = true;
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => Turn((FrameworkElement)s)));
        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler((s, _) => Turn((FrameworkElement)s)));
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((s, _) => Turn((FrameworkElement)s)));
    }

    private static bool IsRightToLeft => Phrase.Book is { IsRightToLeft: true };
    private static void Turn(FrameworkElement part) { if (IsRightToLeft) part.FlowDirection = FlowDirection.RightToLeft; }

    /// A picture that points somewhere, such as an arrow back. Pictures of letters never turn round by themselves.
    public static void TurnPicture(FrameworkElement picture)
    {
        if (IsRightToLeft) (picture.RenderTransformOrigin, picture.RenderTransform) = (new(0.5, 0.5), new ScaleTransform(-1, 1));
    }

    /// What can be text for people, each once: that of a menu is the header of all others too. Only what is written in the XAML of the part itself: what is bound comes from C#, or is the person's own.
    private static readonly DependencyProperty[] Texts =
    [
        TextBlock.TextProperty, Run.TextProperty, ContentControl.ContentProperty, HeaderedContentControl.HeaderProperty, Window.TitleProperty, FrameworkElement.ToolTipProperty,
        AutomationProperties.NameProperty, AutomationProperties.HelpTextProperty, KeyTip.TextProperty,
        SettingLine.TextProperty, SettingLine.NoteProperty, SettingLine.InfoProperty, SettingCard.HeadingProperty, SettingCard.NoteProperty,
    ];

    /// Tells two meanings of one English text apart, as the second part of Phrase.Of does: local:Languages.About="a heading". It holds for all texts of the element.
    public static readonly DependencyProperty AboutProperty = DependencyProperty.RegisterAttached("About", typeof(string), typeof(Languages), new(""));
    public static string GetAbout(DependencyObject on) => (string)on.GetValue(AboutProperty);
    public static void SetAbout(DependencyObject on, string about) => on.SetValue(AboutProperty, about);

    /// As the style Choice has it.
    private const double ChoiceWidth = 220;

    /// A menu or a tip can belong to several buttons, and is translated once.
    private static readonly DependencyProperty IsDressedProperty = DependencyProperty.RegisterAttached("IsDressed", typeof(bool), typeof(Languages));

    public static void Dress(FrameworkElement part)
    {
        if (Phrase.Book is null) return;
        Turn(part);
        Dress(part, part);
    }

    private static void Dress(DependencyObject part, DependencyObject root)
    {
        if (part is SettingCategory category) category.Title = Phrase.Of(category.Title, GetAbout(part));
        if (part is CautionText caution) caution.Text = Phrase.Of(caution.Text, GetAbout(part));
        if (part is SettingLine line && line.ReadLocalValue(SettingLine.TextProperty) is string name) Name(line, name, line.Words);
        // Its text is that of the runs in it too, where nobody would look for the letter that goes with Alt.
        if (part is AccessText key)
        {
            if (key.ReadLocalValue(AccessText.TextProperty) is string words) key.Text = Said(words, GetAbout(key));
            return;
        }
        // Many languages need more room than English. Its MaxWidth still keeps it inside a narrow window.
        if (part is ComboBox { Width: ChoiceWidth } choice) choice.Width = ChoiceWidth * 1.35;
        var inside = LogicalTreeHelper.GetChildren(part).OfType<DependencyObject>().ToList();
        // The properties that the part doesn't have are never set on it.
        foreach (var property in Texts)
            if (part.ReadLocalValue(property) is string text && text.Any(char.IsLetter)
                // Then the text is made of its parts, and each of those has its turn.
                && !(property == TextBlock.TextProperty && inside.Count > 0)) part.SetValue(property, Said(text, GetAbout(part)));
        foreach (var beside in new[] { part.ReadLocalValue(FrameworkElement.ContextMenuProperty), part.ReadLocalValue(FrameworkElement.ToolTipProperty) }.OfType<DependencyObject>())
        {
            if ((bool)beside.GetValue(IsDressedProperty)) continue;
            beside.SetValue(IsDressedProperty, true);
            Dress(beside, root);
        }
        // A control of our own does this itself.
        if (part is UserControl && part != root) return;
        foreach (var child in inside) Dress(child, root);
    }

    /// The search finds a setting by its English words too.
    private static void Name(SettingLine line, string english, string words)
    {
        line.English = english.Replace("_", "");
        line.Words = string.Join(' ', new[] { words.Length > 0 ? Phrase.Of(words) : "", words, line.English }.Where(w => w.Length > 0));
    }

    /// For a text that a control of our own takes from the XAML of a page.
    internal static string FromPage(string english) => Phrase.Of(english);

    /// For a control of our own that has a line in it, and takes the name and the words of that from the page. The page sets them after the control has dressed itself.
    internal static void Rename(SettingLine line, string english, string words)
    {
        (line.Text, line.Words) = (Phrase.Of(english), words);
        if (Phrase.Book is not null) Name(line, english, words);
    }

    /// The space at its ends separates it from what stands beside it.
    private static string Said(string text, string about)
    {
        var plain = text.Trim();
        var at = text.IndexOf(plain, StringComparison.Ordinal);
        return text[..at] + Phrase.Of(plain, about) + text[(at + plain.Length)..];
    }
}

/// <summary>For a text in a style or a template, where Dress doesn't come: Text="{local:Said Off}", or "{local:Said Show, 'what is listed'}" with its meaning.</summary>
internal sealed class SaidExtension(string text, string about) : MarkupExtension
{
    public SaidExtension(string text) : this(text, "") { }
    [ConstructorArgument("about")] public string About { get; set; } = about;
    [ConstructorArgument("text")] public string Text { get; set; } = text;
    public override object ProvideValue(IServiceProvider services) => Phrase.Of(Text, About);
}
