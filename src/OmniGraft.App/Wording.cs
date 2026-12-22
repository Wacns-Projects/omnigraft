using System.Globalization;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Text shown to the person that depends on numbers or times.</summary>
internal static class Wording
{
    public static string Left(double remaining) => remaining switch
    {
        <= 0 => "None left",
        < 1 => "<1% left",
        _ => $"{Math.Floor(Math.Min(remaining, 100)):0}% left",
    };

    public static string Resets(DateTimeOffset? resets, DateTimeOffset now, CultureInfo? culture = null)
    {
        if (resets is not { } at) return "";
        if (at <= now) return "Resets now";
        culture ??= CultureInfo.CurrentCulture;
        at = at.ToOffset(now.Offset);
        var time = at.ToString("t", culture);
        return (at.Date - now.Date).Days switch
        {
            0 => $"Resets {time}",
            1 => $"Resets tomorrow {time}",
            // A weekday a full week away would read as today.
            < 7 => $"Resets {at.ToString("ddd", culture)} {time}",
            _ => $"Resets {at.ToString("M", culture)}",
        };
    }

    /// When something was read: the time, with the day when that wasn't today.
    public static string At(DateTimeOffset time, DateTimeOffset now, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        time = time.ToOffset(now.Offset);
        var clock = time.ToString("t", culture);
        return (now.Date - time.Date).Days switch
        {
            0 => clock,
            1 => $"yesterday {clock}",
            _ => $"{time.ToString("M", culture)} {clock}",
        };
    }

    public static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];
}
