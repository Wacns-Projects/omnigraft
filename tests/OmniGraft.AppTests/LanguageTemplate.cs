using System.Text;
using OmniGraft.Core;
using OmniGraft.Tests;

namespace OmniGraft.AppTests;

/// <summary>Every text that can be translated, as the file from which Crowdin makes the languages. It is made from the code, so nobody keeps it up by hand.</summary>
internal static class LanguageTemplate
{
    private const string Head = """
        # The texts of OmniGraft. Made from the code by LanguageTemplateTests, so change nothing here. docs/languages.md tells how.
        msgid ""
        msgstr ""
        "Project-Id-Version: OmniGraft\n"
        "Language: \n"
        "MIME-Version: 1.0\n"
        "Content-Type: text/plain; charset=UTF-8\n"
        "Content-Transfer-Encoding: 8bit\n"
        "Plural-Forms: nplurals=2; plural=(n != 1);\n"

        """;

    /// <param name="problems">Texts that no language file can keep apart. A meaning as the second argument of Phrase does.</param>
    public static string Of(IEnumerable<TextsInCode.Text> known, out List<string> problems)
    {
        // The letter for Alt is another in each language, so it says nothing.
        var all = known.Select(t => t with { Its = PhraseBook.Plain(t.Its), One = PhraseBook.Plain(t.One) }).ToList();
        problems = [.. all.GroupBy(t => t.Its).Where(g => g.Select(t => (t.Counts, t.One)).Distinct().Count() > 1).Select(g => $"“{g.Key}” is there as {string.Join(" and as ", g.Select(t => $"{(t.Counts ? $"“{t.One}” and more" : "a plain text")} in {t.File}").Distinct())}"),
            // What a file finds a text by is the one for one thing.
            .. all.GroupBy(t => (t.About, Id: Id(t))).Where(g => g.Select(t => t.Its).Distinct().Count() > 1).Select(g => $"“{g.Key.Id}” is the same for {string.Join(" and for ", g.Select(t => $"“{t.Its}” in {t.File}").Distinct())}"),
            .. all.Where(t => t.One.Contains("{") && Holes(t.One).Except(Holes(t.English)).Any()).Select(t => $"“{t.One}” in {t.File} has a part that “{t.English}” doesn't have, so no other language can say it").Distinct()];
        var made = new StringBuilder(Head.ReplaceLineEndings("\n"));
        foreach (var its in all.GroupBy(t => t.Its))
        {
            var first = its.First();
            made.Append('\n');
            if (its.Any(t => t.IsForSearch)) made.Append("#. Nobody sees these: words that people may type to find a setting. Write those that they would type in your language.\n");
            if (its.Select(t => t.Kind).FirstOrDefault(k => k.Length > 0) is { } kind) made.Append($"#. It is {kind}.\n");
            var parts = (first.Holes ?? []).Where(h => !h.EndsWith(":count")).ToList();
            for (var i = 0; i < parts.Count; i++) made.Append($"#. {{{i}}}: {Short(parts[i])}\n");
            foreach (var file in its.Select(t => t.File).Where(f => f.Length > 0).Distinct().Order(StringComparer.Ordinal)) made.Append($"#: {file}\n");
            if (first.About.Length > 0) made.Append($"msgctxt {Po.Quoted(first.About)}\n");
            made.Append($"msgid {Po.Quoted(Id(first))}\n").Append(first.Counts ? $"msgid_plural {Po.Quoted(first.English)}\nmsgstr[0] \"\"\nmsgstr[1] \"\"\n" : "msgstr \"\"\n");
        }
        return made.ToString();
    }

    private static string Id(TextsInCode.Text text) => text.Counts ? text.One : text.English;
    private static IEnumerable<string> Holes(string text) => System.Text.RegularExpressions.Regex.Matches(text, @"\{[^}]*\}").Select(m => m.Value);
    /// The code of a part, which mostly says by its name what it is.
    private static string Short(string code) => string.Join(' ', code.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) is var its && its.Length > 80 ? its[..79] + "…" : its;
}
