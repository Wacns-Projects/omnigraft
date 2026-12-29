using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class SpeechWordsTests
{
    [Theory]
    [InlineData("en", "Um, i think so.", "I think so.")]
    [InlineData("en", "I think, um, we should go.", "I think, we should go.")]
    [InlineData("en", "I think um we should go.", "I think we should go.")]
    [InlineData("en", "I, uh, um, forgot it, uhm.", "I, forgot it.")]
    [InlineData("en", "That is all. Um, the next one. Uh... right.", "That is all. The next one. Right.")]
    [InlineData("en", "Um. Uh. Send it.", "Send it.")]
    [InlineData("en", "Um.", "")]
    [InlineData("en", "send  it , please .", "Send it, please.")]
    [InlineData("en", "It runs on .NET and i'm glad.", "It runs on .NET and I'm glad.")]
    // Not a sound but a word, a name, an answer, a measure or a part of something.
    [InlineData("en", "The UM campus, uh-huh, 5 um wide, um.example.com, umbrella.", "The UM campus, uh-huh, 5 um wide, um.example.com, umbrella.")]
    [InlineData("en", "Is it ready, hmm?", "Is it ready, hmm?")]
    [InlineData("en", "iPhone cases", "iPhone cases")]
    [InlineData("en", "example.com is down", "example.com is down")]
    [InlineData("de", "Es geht um, ähm, die Uhr um 5.", "Es geht um, die Uhr um 5.")]
    [InlineData("de", "Äh, das ist i. O.", "Das ist i. O.")]
    [InlineData("nl", "Uh, er is iets.", "Er is iets.")]
    [InlineData("fr", "Euh, tu viens ?", "Tu viens ?")]
    [InlineData("tr", "um istanbul", "Um istanbul")]
    [InlineData("tr", "istanbul", "İstanbul")]
    [InlineData("ja", "こんにちは。", "こんにちは。")]
    [InlineData("en", "¿Um?", "¿Um?")]
    public void Tidying_changes_only_what_a_rule_is_sure_of(string language, string said, string tidy)
    {
        Assert.Equal(tidy, SpeechTidy.Tidy(said, language));
        Assert.Equal(tidy, SpeechTidy.Tidy(tidy, language));
    }

    private static string With(string names, string shortcuts, string said) => new OwnWords(names, shortcuts).In(said);

    [Theory]
    [InlineData("OmniGraft", "I use omni graft, Omni-Graft and OMNIGRAFT.", "I use OmniGraft, OmniGraft and OmniGraft.")]
    [InlineData("iPhone", "Should I phone her with my iphone?", "Should I phone her with my iPhone?")]
    [InlineData("Ann", "Announce it to ann, ann's here.", "Announce it to Ann, Ann's here.")]
    [InlineData("Jane O'Hara", "jane o’hara called.", "Jane O'Hara called.")]
    [InlineData("cloud code = Claude Code", "Open Cloud  Code now, not cloud codes.", "Open Claude Code now, not cloud codes.")]
    [InlineData("C++\n.NET", "I like c++ and .net.", "I like C++ and .NET.")]
    [InlineData("a+ = [$1]", "An A+ here.", "An [$1] here.")]
    [InlineData("東京 = 東京都", "これは東京です", "これは東京都です")]
    [InlineData("new york = NYC\nnew york times = NYT", "New York Times in New York", "NYT in NYC")]
    // What was put in is not looked at again.
    [InlineData("a one = b two\nb two = c", "a one b two", "b two c")]
    [InlineData("= x\ny =\n--\n", "x y --", "x y --")]
    public void Own_words_are_put_in_as_they_are_written(string names, string said, string typed) => Assert.Equal(typed, With(names, "", said));

    [Fact]
    public void A_shortcut_alone_is_typed_as_it_is()
    {
        const string shortcuts = "my address = 12 Example Street\r\nsign off = Best wishes, Jane!";
        Assert.Equal("12 Example Street", With("", shortcuts, "My address."));
        Assert.Equal("Best wishes, Jane!", With("", shortcuts, "Sign off!"));
        Assert.Equal("Send it to 12 Example Street.", With("", shortcuts, "Send it to my address."));
        // Whichever list it is in, a shortcut counts before a name.
        Assert.Equal("x", With("my address = y", "my address = x", "my address"));
        // A name keeps the full stop of the sentence.
        Assert.Equal("OmniGraft.", With("OmniGraft", "", "omnigraft."));
    }

    [Fact]
    public void Lines_that_cant_be_used_are_named_and_nothing_typed_has_a_line_break()
    {
        var its = new OwnWords("OmniGraft\n\nx =\n= y\n!!", "no sign\na = b = c\nd = e f\u0007\tg");
        Assert.Equal([3, 4, 5], its.BadNames);
        Assert.Equal([1], its.BadShortcuts);
        Assert.Equal("b = c", its.In("a"));
        Assert.Equal("e f g", its.In("d"));
        Assert.Equal("as it was", new OwnWords("", "").In("as it was"));
    }

    [Fact]
    public void Long_lists_and_long_texts_take_no_time()
    {
        var its = new OwnWords(string.Join('\n', Enumerable.Range(0, 900).Select(i => $"Name{i}X")), "");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        its.In(string.Join(' ', Enumerable.Repeat("some words name5x", 300)));
        SpeechTidy.Tidy(string.Join(' ', Enumerable.Repeat("um ,  uh", 2000)), "en");
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"{clock.Elapsed}");
    }
}
