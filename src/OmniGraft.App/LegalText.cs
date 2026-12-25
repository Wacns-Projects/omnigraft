using System.IO;
using System.Text.RegularExpressions;

namespace OmniGraft.App;

internal enum LegalPart { Heading, Text, Terms, Item }

/// <summary>LICENSE and THIRD-PARTY-NOTICES.md of the repository, which are part of the app, so that both always say the same.</summary>
internal static partial class LegalText
{
    public static IReadOnlyList<(LegalPart Part, string Text)> Licence() => Parse(Read("LICENSE"), isTerms: true);
    public static IReadOnlyList<(LegalPart Part, string Text)> Credits() => Parse(Read("THIRD-PARTY-NOTICES.md"));

    private static string Read(string name)
    {
        using var reader = new StreamReader(typeof(LegalText).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }

    /// Only what those two files use. Lines that were broken for their width are joined again.
    internal static IReadOnlyList<(LegalPart Part, string Text)> Parse(string markdown, bool isTerms = false)
    {
        var (all, text) = (new List<(LegalPart, string)>(), "");
        void End() { if (text.Length > 0) all.Add((isTerms ? LegalPart.Terms : LegalPart.Text, isTerms ? text : Plain(text))); text = ""; }
        foreach (var line in markdown.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()))
        {
            if (line.StartsWith("```", StringComparison.Ordinal)) { End(); isTerms = !isTerms; continue; }
            if (line.Length == 0) { End(); continue; }
            if (!isTerms && line[0] == '#')
            {
                End();
                // The title of the file is that of the window.
                if (line.StartsWith("## ", StringComparison.Ordinal)) all.Add((LegalPart.Heading, Plain(line[3..])));
                continue;
            }
            if (!isTerms && line[0] == '|')
            {
                End();
                if (line.Trim('|').Split('|').Select(c => c.Trim()).ToList() is [var name, var version, var licence, var holder] && version != "Version" && !name.StartsWith("--", StringComparison.Ordinal))
                    all.Add((LegalPart.Item, Plain($"{name}, version {version}. {licence}, {holder}")));
                continue;
            }
            // Each holder has a line of their own, and so has each condition.
            if (isTerms && (line.StartsWith("Copyright", StringComparison.Ordinal) || line[0] == '*')) End();
            text = text.Length == 0 ? line : text + " " + line;
        }
        End();
        return all;
    }

    private static string Plain(string text) => Link().Replace(text, "$1").Replace("<", "").Replace(">", "").Replace("`", "");

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]+\)")] private static partial Regex Link();
}
