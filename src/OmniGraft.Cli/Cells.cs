using System.Globalization;
using System.Text;
using OmniGraft.Core;

/// <summary>Text by the room it takes in a terminal, where a sign of Chinese or an emoji is as wide as two letters.</summary>
internal static class Cells
{
    /// The signs outside the large blocks below that Unicode calls wide: https://www.unicode.org/reports/tr11/
    private static readonly (int From, int To)[] Wide =
    [
        (0x231A, 0x231B), (0x23E9, 0x23EC), (0x23F0, 0x23F0), (0x23F3, 0x23F3), (0x25FD, 0x25FE), (0x2614, 0x2615), (0x2648, 0x2653), (0x267F, 0x267F), (0x2693, 0x2693), (0x26A1, 0x26A1), (0x26AA, 0x26AB), (0x26BD, 0x26BE),
        (0x26C4, 0x26C5), (0x26CE, 0x26CE), (0x26D4, 0x26D4), (0x26EA, 0x26EA), (0x26F2, 0x26F3), (0x26F5, 0x26F5), (0x26FA, 0x26FA), (0x26FD, 0x26FD), (0x2705, 0x2705), (0x270A, 0x270B), (0x2728, 0x2728), (0x274C, 0x274C),
        (0x274E, 0x274E), (0x2753, 0x2755), (0x2757, 0x2757), (0x2795, 0x2797), (0x27B0, 0x27B0), (0x27BF, 0x27BF), (0x2B1B, 0x2B1C), (0x2B50, 0x2B50), (0x2B55, 0x2B55), (0x1F004, 0x1F004), (0x1F0CF, 0x1F0CF), (0x1F18E, 0x1F18E),
        (0x1F191, 0x1F19A), (0x1F200, 0x1F265),
    ];

    private static int Of(Rune rune) => Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format ? 0
        : rune.Value is >= 0x1100 and <= 0x115F or >= 0x2E80 and <= 0xA4CF or >= 0xAC00 and <= 0xD7A3 or >= 0xF900 and <= 0xFAFF or >= 0xFE30 and <= 0xFE6F or >= 0xFF00 and <= 0xFF60 or >= 0xFFE0 and <= 0xFFE6
            or >= 0x1F300 and <= 0x1FAFF or >= 0x20000 and <= 0x3FFFD || Wide.Any(w => rune.Value >= w.From && rune.Value <= w.To) ? 2 : 1;

    public static int Width(string text) => text.EnumerateRunes().Sum(Of);

    /// The beginning that fits.
    private static string Start(string text, int most)
    {
        var (start, room) = (new StringBuilder(), most);
        foreach (var rune in text.EnumerateRunes())
        {
            if ((room -= Of(rune)) < 0) break;
            start.Append(rune.ToString());
        }
        return start.ToString();
    }

    /// Cut with dots where it is too long. Never anything that a terminal would obey.
    public static string Cut(string text, int most)
    {
        text = AccountFile.Plain(text);
        return most <= 0 ? "" : Width(text) <= most ? text : most <= 3 ? Start(text, most) : Start(text, most - 3) + "...";
    }

    /// Exactly this wide.
    public static string Pad(string text, int width) { text = Cut(text, width); return text + new string(' ', Math.Max(0, width - Width(text))); }

    /// The end of what is being typed.
    public static string End(string text, int most)
    {
        while (Width(text) > most) text = text[(char.IsHighSurrogate(text[0]) && text.Length > 1 ? 2 : 1)..];
        return text;
    }

    public static List<string> Wrap(string text, int width)
    {
        var (all, line) = (new List<string>(), "");
        foreach (var word in AccountFile.Plain(text.ReplaceLineEndings(" ")).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length > 0 && Width(line) + 1 + Width(word) > width) { all.Add(line); line = ""; }
            line = line.Length == 0 ? Cut(word, width) : line + " " + word;
        }
        if (line.Length > 0) all.Add(line);
        return all;
    }
}
