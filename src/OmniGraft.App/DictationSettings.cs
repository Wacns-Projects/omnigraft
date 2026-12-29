using System.Globalization;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What the person chose about dictation. Neither sound nor what was said is ever part of it.</summary>
internal sealed class DictationSettings
{
    /// Keys with a use of their own while others are held are left out: a letter or Space would be typed when Ctrl is let go first, and Windows keeps F12.
    /// So is Pause: keyboards say that it was let go as soon as it is pressed.
    public static readonly IReadOnlyList<(string Name, int Key)> Keys = [("F7", 0x76), ("F8", 0x77), ("F9", 0x78), ("F13", 0x7C), ("Insert", 0x2D)];

    /// Those that Whisper knows best. Only English was tried.
    private static readonly string[] Known = "ar bg ca cs da de el en es et fa fi fr he hi hr hu id it ja ko lt lv ms nl no pl pt ro ru sk sl sr sv th tr uk ur vi zh".Split(' ');
    /// While OmniGraft is in another language, each has the name that it calls itself by.
    public static IReadOnlyList<KeyValuePair<string, string>> Languages => Known
        .Select(c => new KeyValuePair<string, string>(c, Phrase.Book is null ? CultureInfo.GetCultureInfo(c).EnglishName : CultureInfo.GetCultureInfo(c).NativeName)).OrderBy(l => l.Value, StringComparer.Ordinal).ToList();

    public bool On { get; set; }
    public string Key { get; set; } = "F9";
    public string Language { get; set; } = OfWindows();
    public string Model { get; set; } = SpeechModel.All[0].Id;
    /// Types in English what is said in another language. Whisper does that by itself.
    public bool ToEnglish { get; set; }
    /// The key is pressed to begin and again to end, so the hands are free between.
    public bool HandsFree { get; set; }
    public bool AlsoCopy { get; set; }
    public bool Tidy { get; set; }
    /// One on each line, as OwnWords reads them.
    public string Names { get; set; } = "";
    public string Shortcuts { get; set; } = "";
    /// Off until the person wants it, as others who use the PC could read what was said.
    public bool KeepPast { get; set; }
    public static readonly int[] DayChoices = [7, 30, 90, 365];
    public int PastDays { get; set; } = 30;

    public static DictationSettings Checked(DictationSettings? saved)
    {
        saved ??= new();
        if (!Keys.Any(k => k.Name == saved.Key)) saved.Key = "F9";
        if (!SpeechModel.All.Any(m => m.Id == saved.Model)) saved.Model = SpeechModel.All[0].Id;
        if (!Known.Contains(saved.Language)) saved.Language = OfWindows();
        (saved.Names, saved.Shortcuts) = (Cut(saved.Names), Cut(saved.Shortcuts));
        if (!DayChoices.Contains(saved.PastDays)) saved.PastDays = 30;
        return saved;
    }

    internal static string Cut(string? lines) => lines is null ? "" : lines.Length <= OwnWords.Longest ? lines : lines[..OwnWords.Longest];

    private static string OfWindows()
    {
        var code = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        if (code is "nb" or "nn") code = "no";
        return Known.Contains(code) ? code : "en";
    }
}
