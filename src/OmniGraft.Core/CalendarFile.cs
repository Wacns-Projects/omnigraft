using System.Security.Cryptography;
using System.Text;

namespace OmniGraft.Core;

/// <summary>An entry of a calendar file. Id stays the same for the same thing, so that a later file changes the entry. Without At it is the whole day.</summary>
public sealed record CalendarEntry(string Id, string Title, string Text, DateOnly Day, DateTimeOffset? At = null);

/// <summary>A calendar file as RFC 5545 has it. Times are in UTC, which every calendar shows in its own zone, so no rule for summer time has to be in the file.</summary>
public static class CalendarFile
{
    /// Bytes in a line, without its end.
    private const int Longest = 75;
    private static readonly DateTimeOffset First = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// Tells nothing about the account: the parts can be guessed, and so can the hash of them alone, but not the secret.
    public static string IdOf(string secret, params string[] parts) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(string.Join('\n', parts))))[..32] + "@omnigraft";

    public static string Write(IEnumerable<CalendarEntry> entries, DateTimeOffset now)
    {
        var text = new StringBuilder();
        // Goes up with time, as a calendar can leave an entry as it is when the number isn't higher.
        var number = (int)Math.Clamp((now - First).TotalMinutes, 0, int.MaxValue);
        Line("BEGIN:VCALENDAR");
        Line("VERSION:2.0");
        Line("PRODID:-//OmniGraft//Reset calendar//EN");
        Line("CALSCALE:GREGORIAN");
        Line("METHOD:PUBLISH");
        foreach (var entry in entries.DistinctBy(e => e.Id))
        {
            Line("BEGIN:VEVENT");
            Line("UID:" + entry.Id);
            Line("DTSTAMP:" + Time(now));
            Line("LAST-MODIFIED:" + Time(now));
            Line($"SEQUENCE:{number}");
            Line(entry.At is { } at ? "DTSTART:" + Time(at) : FormattableString.Invariant($"DTSTART;VALUE=DATE:{entry.Day:yyyyMMdd}"));
            Line("SUMMARY:" + Quoted(entry.Title));
            Line("DESCRIPTION:" + Quoted(entry.Text));
            // Nobody is busy because of it.
            Line("TRANSP:TRANSPARENT");
            Line("END:VEVENT");
        }
        Line("END:VCALENDAR");
        return text.ToString();

        void Line(string line)
        {
            var used = 0;
            foreach (var rune in line.EnumerateRunes())
            {
                if (used + rune.Utf8SequenceLength > Longest) { text.Append("\r\n "); used = 1; }
                text.Append(rune.ToString());
                used += rune.Utf8SequenceLength;
            }
            text.Append("\r\n");
        }
    }

    private static string Time(DateTimeOffset at) => FormattableString.Invariant($"{at.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}");

    /// A name can be typed by a person or come from a service, so nothing in it may begin a line of its own.
    private static string Quoted(string text) => string.Concat(text.ReplaceLineEndings("\n").Select(c => c switch
    {
        '\\' => @"\\", ';' => @"\;", ',' => @"\,", '\n' => @"\n", '\t' => " ", _ => char.IsControl(c) ? "" : c.ToString(),
    }));
}
