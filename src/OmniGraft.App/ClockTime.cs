using System.Globalization;

namespace OmniGraft.App;

/// <summary>Whether times are shown in 24 hours, or in 12 with AM and PM.</summary>
internal enum ClockFormat { Windows, Hours24, Hours12 }

/// <summary>Every time of day that the app shows goes through here, so that one choice holds for all of them. Files and the omnigraft command have a form of their own, which never changes.</summary>
internal static class ClockTime
{
    /// What the person chose. MainModel sets it.
    public static ClockFormat Choice { get; set; }

    public static string Text(DateTimeOffset at, CultureInfo? culture = null) => at.ToString("t", Of(culture));
    public static string Text(TimeOnly at, CultureInfo? culture = null) => at.ToString("t", Of(culture));

    private static DateTimeFormatInfo Of(CultureInfo? culture) => Chosen((culture ?? CultureInfo.CurrentCulture).DateTimeFormat);

    /// The same dates, with the clock that was chosen. One that is right already stays as Windows writes it, such as 10.30 in Finnish.
    public static DateTimeFormatInfo Chosen(DateTimeFormatInfo dates)
    {
        if (Choice == ClockFormat.Windows || Has24(dates.ShortTimePattern) == (Choice == ClockFormat.Hours24)) return dates;
        var own = (DateTimeFormatInfo)dates.Clone();
        (own.ShortTimePattern, own.LongTimePattern) = Choice == ClockFormat.Hours24 ? ("HH:mm", "HH:mm:ss") : ("h:mm tt", "h:mm:ss tt");
        // Many languages with 24 hours have no words for the halves of the day.
        if (own.AMDesignator.Length == 0 || own.PMDesignator.Length == 0) (own.AMDesignator, own.PMDesignator) = ("AM", "PM");
        return own;
    }

    /// Letters between quotes are only text, such as the h in "HH 'h' mm".
    private static bool Has24(string pattern)
    {
        var quote = '\0';
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            if (quote != '\0') { if (c == quote) quote = '\0'; }
            else if (c is '\'' or '"') quote = c;
            else if (c == '\\') i++;
            else if (c is 'H' or 'h') return c == 'H';
        }
        return true;
    }
}
