using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public class KeyCombinationTests
{
    [Theory]
    [InlineData("Ctrl+Shift+U", true, false, true, 'U')]
    [InlineData("Ctrl+Alt+Shift+F24", true, true, true, 0x87)]
    [InlineData("Alt+Shift+Page Down", false, true, true, 0x22)]
    [InlineData("Ctrl+Alt+7", true, true, false, '7')]
    public void A_combination_is_written_and_read_back(string text, bool ctrl, bool alt, bool shift, int key)
    {
        var combination = new KeyCombination(ctrl, alt, shift, key);
        Assert.Equal((text, null), (combination.ToString(), combination.Problem));
        Assert.Equal(combination, KeyCombination.Parse(text));
        Assert.Equal(combination, KeyCombination.Parse(text.ToLowerInvariant()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("U")]
    [InlineData("Ctrl+C")]
    [InlineData("Shift+U")]
    [InlineData("Ctrl+Alt+Delete")]
    [InlineData("Ctrl+Win+Shift+U")]
    [InlineData("Ctrl+Shift+")]
    [InlineData("Ctrl+Shift+?")]
    public void Anything_else_is_no_shortcut(string? text) => Assert.Null(KeyCombination.Parse(text));

    [Fact]
    public void What_people_read_is_in_their_language_and_what_is_saved_is_not()
    {
        Assert.Equal("Ctrl+Shift+Page Down", new KeyCombination(true, false, true, 0x22).Shown);
        try
        {
            Phrase.Book = PhraseBook.Made("de", false, text => text.Replace(" [a key]", "") switch { "Ctrl" => "Strg", "Shift" => "Umschalt", "Page Down" => "Bild ab", "Up" => "Nach oben", var other => other });
            var key = new KeyCombination(true, false, true, 0x22);
            Assert.Equal(("Strg+Umschalt+Bild ab", "Ctrl+Shift+Page Down"), (key.Shown, key.ToString()));
            Assert.Equal(key, KeyCombination.Parse("Ctrl+Shift+Page Down"));
            // Letters and F keys are the same everywhere.
            Assert.Equal(("Alt+Nach oben", "F5"), (KeyCombination.InWords("Alt+Up"), KeyCombination.InWords("F5")));
        }
        finally { Phrase.Book = null; }
    }

    [Fact]
    public void What_is_wrong_is_said()
    {
        Assert.Equal("Hold two of Ctrl, Alt and Shift with the key.", new KeyCombination(true, false, false, 'C').Problem);
        Assert.StartsWith("This key can’t be used.", new KeyCombination(true, true, false, 0x2E).Problem);
    }
}
