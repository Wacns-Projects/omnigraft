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
    public void What_is_wrong_is_said()
    {
        Assert.Equal("Hold two of Ctrl, Alt and Shift with the key.", new KeyCombination(true, false, false, 'C').Problem);
        Assert.StartsWith("This key can’t be used.", new KeyCombination(true, true, false, 0x2E).Problem);
    }
}
