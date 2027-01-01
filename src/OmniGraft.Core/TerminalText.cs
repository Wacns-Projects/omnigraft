using System.Text;

namespace OmniGraft.Core;

/// <summary>What goes between a terminal of OmniGraft and the rest of the PC. The programs in it can write anything, also what was made to deceive.</summary>
public static class TerminalText
{
    public const int LongestPaste = 500_000, LongestTitle = 60, LongestLink = 2000;

    /// For pasting: no sign that a terminal or a program would take for a key or a command, and without the last line break, so that Enter stays with the person.
    public static string Pasted(string text) =>
        string.Concat(text.ReplaceLineEndings("\n").Where(c => c is '\n' or '\t' || !char.IsControl(c))).TrimEnd('\n');

    public static int Lines(string pasted) => pasted.Count(c => c == '\n') + 1;

    /// A title that a program gave its terminal, as one short line. "" when nothing is left.
    public static string Title(string text)
    {
        var line = OneLine(text);
        if (line.Length <= LongestTitle) return line;
        // Never half of a sign that has two parts.
        var end = char.IsHighSurrogate(line[LongestTitle - 2]) ? LongestTitle - 2 : LongestTitle - 1;
        return line[..end].TrimEnd() + "…";
    }

    /// A saved command or its name. It can never be sent by itself, as it has no line break.
    public static string OneLine(string text)
    {
        var line = new StringBuilder(text.Length);
        foreach (var sign in text)
        {
            // Those that turn the direction or can't be seen could make it look like another text.
            if (sign is '\u200B' or '\u2060' or '\uFEFF' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069')) continue;
            var its = char.IsControl(sign) || sign is '\u2028' or '\u2029' ? ' ' : sign;
            if (its != ' ' || line.Length > 0 && line[^1] != ' ' || sign == ' ' && line.Length > 0) line.Append(its);
        }
        return line.ToString().Trim();
    }

    /// The address of a web page, or null for everything else that a program can put behind a text.
    public static string? Link(string text) =>
        text.Length <= LongestLink && !text.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)) && Uri.TryCreate(text, UriKind.Absolute, out var to)
        && (to.Scheme == Uri.UriSchemeHttps || to.Scheme == Uri.UriSchemeHttp) && to.Host.Length > 0 && to.UserInfo.Length == 0 ? to.AbsoluteUri : null;
}
