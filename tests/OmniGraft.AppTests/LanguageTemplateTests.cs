using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>The template that Crowdin reads has the texts that OmniGraft has now.</summary>
[Collection("Look")]
public sealed class LanguageTemplateTests
{
    private static readonly string Kept = Path.Combine(TextsInCode.Source(), "OmniGraft.App", "Languages", "OmniGraft.pot");

    [Fact]
    public void The_template_has_every_text_as_it_is_now()
    {
        var its = LanguageTemplate.Of(LanguagesTests.Translatable(), out var problems);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        // Neither the command nor a language file finds a text in the template that the app then doesn't ask for by the same name.
        var book = PhraseBook.Read(its, "en");
        Assert.Empty(book.Problems);
        // Where a test fails for a changed text, the new file is among what the run on GitHub keeps.
        if (Environment.GetEnvironmentVariable("OMNIGRAFT_WRITE_POT") is { Length: > 0 } place) File.WriteAllText(place == "1" ? Kept : place, its);
        var (now, kept) = (its.Split('\n'), File.Exists(Kept) ? File.ReadAllText(Kept).ReplaceLineEndings("\n").Split('\n') : []);
        var added = now.Except(kept).Where(l => l.StartsWith("msg")).Take(20).ToList();
        var gone = kept.Except(now).Where(l => l.StartsWith("msg")).Take(20).ToList();
        Assert.True(now.SequenceEqual(kept), $"The texts have changed, so src/OmniGraft.App/Languages/OmniGraft.pot has to be made anew. Run this test with OMNIGRAFT_WRITE_POT=1 and add the file to your change.\nNew:\n{string.Join("\n", added)}\nGone:\n{string.Join("\n", gone)}");
    }

    private static string Made(string code, out List<string> problems)
    {
        var (its, others) = (new List<TextsInCode.Text>(), new List<TextsInCode.Text>());
        TextsInCode.Read(code, "A.cs", its, others);
        Assert.Empty(others);
        return LanguageTemplate.Of(its, out problems);
    }

    [Fact]
    public void A_text_stands_in_the_template_with_its_meaning_and_its_parts()
    {
        var its = Made("Phrase.Of(\"_Open\", \"a state\") + Phrase.Of(\"Open\") + Phrase.Of(\"_Open\") + Phrase.Count(n, $\"{x.Name} has 1 of {all}\", $\"{Numbers.Count(n):count} of {all} are in {x.Name}\")", out var problems);
        Assert.Empty(problems);
        Assert.EndsWith("""

            #: A.cs
            msgctxt "a state"
            msgid "Open"
            msgstr ""

            #: A.cs
            msgid "Open"
            msgstr ""

            #. {0}: all
            #. {1}: x.Name
            #: A.cs
            msgid "{1} has 1 of {0}"
            msgid_plural "{count} of {0} are in {1}"
            msgstr[0] ""
            msgstr[1] ""

            """.ReplaceLineEndings("\n"), its);
    }

    [Theory]
    [InlineData("Phrase.Count(n, $\"1 day\", $\"{n:count} days\") + Phrase.Count(n, $\"One day\", $\"{n:count} days\")", "“{count} days” is there as")]
    [InlineData("Phrase.Count(n, $\"1 day\", $\"{n:count} days\") + Phrase.Count(n, $\"1 day\", $\"{n:count} days more\")", "“1 day” is the same for")]
    [InlineData("Phrase.Of(\"1 day\") + Phrase.Count(n, $\"1 day\", $\"{n:count} days\")", "“1 day” is the same for")]
    [InlineData("Phrase.Count(n, $\"Only {name}\", $\"{n:count} days\")", "“Only {name}” in A.cs has a part")]
    public void Two_texts_that_a_file_would_take_for_one_are_named(string code, string problem)
    {
        Made(code, out var problems);
        Assert.StartsWith(problem, Assert.Single(problems));
    }
}
