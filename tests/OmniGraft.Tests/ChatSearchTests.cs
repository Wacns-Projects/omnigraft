using System.Globalization;
using System.Text;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ChatSearchTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-chat-search-" + Guid.NewGuid().ToString("N"));
    public ChatSearchTests() => Directory.CreateDirectory(root);
    public void Dispose() => Directory.Delete(root, true);

    /// A line has a list of texts, and a command has JSON that is saved as text.
    private sealed class MadeUp : ChatReader
    {
        public override IEnumerable<SecretRoot> Roots(Account home) => [];
        public int Lines;
        public Action? OnLine;
        public override ChatList List(Account account, CancellationToken cancel) => new([]);
        public override Func<JsonElement, IEnumerable<ChatStep>> Steps(ChatPart part) => StepsOf;

        private IEnumerable<ChatStep> StepsOf(JsonElement line)
        {
            Interlocked.Increment(ref Lines);
            OnLine?.Invoke();
            foreach (var text in line.Field("say").Items()) yield return new(StepKind.Reply, null, "", text.GetString()!, default);
            if (line.Field("run").Text() is not { } run) yield break;
            using var inside = JsonDocument.Parse(run);
            yield return new(StepKind.Command, null, "Shell", inside.RootElement.Field("command").Text() ?? "", default);
            if (inside.RootElement.Field("file").Text() is { } file) yield return new(StepKind.Change, null, file, inside.RootElement.Field("text").Text() ?? "", default);
        }
    }

    private int number;
    private Chat ChatOf(params string[] lines)
    {
        var file = Path.Combine(root, $"{++number}.jsonl");
        File.WriteAllText(file, string.Concat(lines.Select(l => l + "\n")));
        return new(new() { Provider = Provider.Claude, Name = "work", DataDir = root, HomeDir = root }, $"{number}", file, "", "", DateTimeOffset.UnixEpoch.AddDays(-number)) { Size = new FileInfo(file).Length };
    }

    private static string Say(params string[] texts) => $"{{\"say\":[{string.Join(',', texts.Select(t => Quoted(t)))}]}}";

    /// JSON may escape any character it likes, and a random one here does.
    private static string Quoted(string text, Random? random = null)
    {
        var json = new StringBuilder("\"");
        var often = false;
        foreach (var c in text)
        {
            // Both halves of a character or neither.
            if (!char.IsLowSurrogate(c)) often = random?.Next(6) == 0;
            json.Append(c switch
            {
                _ when often => random!.Next(2) == 0 ? $"\\u{(int)c:x4}" : $"\\u{(int)c:X4}",
                '"' => "\\\"", '\\' => @"\\", '\n' => "\\n", '\r' => "\\r", '\t' => "\\t", '\b' => "\\b", '\f' => "\\f",
                '/' when random?.Next(2) == 0 => "\\/",
                < ' ' => $"\\u{(int)c:x4}",
                _ => c.ToString(),
            });
        }
        return json.Append('"').ToString();
    }

    private static List<ChatMatch> Find(IReadOnlyList<Chat> chats, string words, ChatReader? reader = null)
    {
        var found = new List<ChatMatch>();
        ChatSearch.Find(chats, words, m => { lock (found) found.Add(m); }, new Reports(), default, reader ?? new MadeUp());
        return found;
    }

    private sealed class Reports : List<double>, IProgress<double>
    {
        public void Report(double value) { lock (this) Add(value); }
    }

    private bool Finds(string text, string words) => Find([ChatOf(Say(text))], words).Count == 1;

    [Theory]
    [InlineData("npm test", "npm|test")]
    [InlineData("  \"npm test\"  cart ", "npm test|cart")]
    [InlineData("\"npm te", "npm te")]
    [InlineData("5\" say\"so\"", "5\"|say\"so\"")]
    [InlineData("\"", "")]
    [InlineData("total \"", "total")]
    [InlineData("a b A", "a|b")]
    [InlineData("\"\" a", "\"\"|a")]
    [InlineData("  ", "")]
    public void WordsInQuotesStayTogether(string typed, string expected) => Assert.Equal(expected, string.Join('|', ChatSearch.Words(typed)));

    [Theory]
    [InlineData("The TOTAL is wrong", "total")]
    [InlineData("The total is wrong", "WRONG total")]
    [InlineData("The total is wrong", "\"total is\"")]
    [InlineData(@"see C:\new\table.txt", @"c:\new\TABLE")]
    [InlineData("he said \"no\" twice", "said\"no")] // Not there, see below.
    [InlineData("a \"no\" b", "\"no\"")]
    [InlineData("first\nsecond", "second")]
    [InlineData("first\nsecond", "first second")]
    [InlineData("Die GRÖSSE und die Größe", "größe")]
    [InlineData("ÜBER", "über")]
    [InlineData("إصلاح صفحة الدفع", "صفحة")]
    [InlineData("done 😀 now", "😀")]
    [InlineData("src/app.cs", "src/app")]
    [InlineData("--- a line", "---")]
    public void WordsAreFoundInAnyCase(string text, string words) => Assert.Equal(words != "said\"no", Finds(text, words));

    [Theory]
    [InlineData("The total is wrong", "\"total wrong\"")]
    [InlineData("The total is wrong", "total right")]
    [InlineData("first\nsecond", "nsecond")] // The line holds \nsecond.
    [InlineData("nothing", "say")]           // The name of the field.
    [InlineData("nothing", "")]
    [InlineData("Größe", "GRÖSSE")]
    public void OtherTextIsNotFound(string text, string words) => Assert.False(Finds(text, words));

    [Fact]
    public void AllWordsHaveToBeInTheSameStep()
    {
        var chat = ChatOf(Say("cart", "total"), Say("cart total"));
        Assert.Equal(new StepPlace(chat.File, Say("cart", "total").Length + 1, 0), Assert.Single(ChatSearch.FindIn(chat, "total cart", default, new MadeUp())));
    }

    [Fact]
    public void OnlyTheFirstPlacesAreShownAndTheRestIsCounted()
    {
        var chat = ChatOf(Say("one word", "none"), Say("nothing"), Say("x", "two word"), Say("three word"), Say("four word", "five word"));
        var match = Assert.Single(Find([chat, ChatOf(Say("nothing"))], "word"));
        Assert.Equal((chat, 2), (match.Chat, match.More));
        Assert.Equal(["one word", "two word", "three word"], match.Hits.Select(h => h.Extract));
        Assert.Equal([0, 1, 0], match.Hits.Select(h => h.Place.Part));
        var all = ChatSearch.FindIn(chat, "word", default, new MadeUp());
        Assert.Equal(5, all.Count);
        Assert.Equal(match.Hits.Select(h => h.Place), all.Take(3));
        Assert.Equal(all.OrderBy(p => p.Offset).ThenBy(p => p.Part), all);
    }

    [Fact]
    public void TextThatIsCutForReadingIsSearchedToo() => Assert.Equal("…" + new string('a', 39) + " needle", Assert.Single(Assert.Single(Find([ChatOf(Say(new string('a', 9000) + " needle"))], "needle")).Hits).Extract);

    /// Every letter that Windows or .NET might take for a plain one when case doesn't matter.
    [Fact]
    public void NoOtherLetterIsAPlainOneInAnotherCase()
    {
        for (var c = 128; c <= char.MaxValue; c++)
            for (var plain = '0'; plain <= 'z'; plain++)
                if (char.IsAsciiLetterOrDigit(plain) && ((char)c).ToString().Contains(plain.ToString(), StringComparison.OrdinalIgnoreCase)) Assert.Fail($"{c:x4} is {plain}");
    }

    [Theory]
    [InlineData(@"{""say"":[""caf\u00e9""]}", "CAFÉ")]
    [InlineData(@"{""say"":[""caf\u00C9""]}", "café")]
    [InlineData(@"{""say"":[""\u0074o\u0074al""]}", "total")]
    [InlineData(@"{""say"":[""a\/b""]}", "a/b")]
    [InlineData(@"{""say"":[""a\nbig""]}", "big")]
    [InlineData(@"{""say"":[""\ud83d\ude00""]}", "😀")]
    [InlineData(@"{""say"":[""ⱥ""]}", "Ⱥ")] // Three bytes and two.
    [InlineData(@"{""say"":[""Ⱥ""]}", "ⱥ")]
    [InlineData(@"{""run"":""{\""command\"":\""caf\\u00e9 \\u0074otal\""}""}", "café total")]
    [InlineData(@"{""run"":""{\""command\"":\""\u005cu0074otal\""}""}", "total")]
    [InlineData(@"{""run"":""{\""command\"":\""\\\u0075\u00300e9\""}""}", "É")]
    [InlineData(@"{""run"":""{\""command\"":\""\\u\u0030\u003074otal\""}""}", "total")]
    public void AnEscapedLetterIsFound(string line, string words) => Assert.Single(ChatSearch.FindIn(ChatOf(line), words, default, new MadeUp()));

    [Fact]
    public void TheQuickLookNeverMissesWhatTheSlowSearchFinds()
    {
        var random = new Random(4);
        string[] bits = ["total", "Total", "cart", "n", "u00", "0041", "k", "K", "ı", "İ", "ſ", "s", "é", "É", "e\u0301", "ß", "ẞ", "ǆ", "Ǆ", "ⱥ", "Ⱥ", "ﬁ", "µ", "Μ", "ÿ", "Ÿ", "Ω", "ω", "σ", "ς", "ا", "صفحة", "漢字", "😀", "𐐀", "𐐨",
            "\\", "/", "\"", "\n", "\r\n", "\t", "\u001b[31m", "\u2028", " ", " ", ".", "-", "<", "&", "\\u0074", "\\n"];
        string Some(int most) => string.Concat(Enumerable.Range(0, random.Next(1, most)).Select(_ => bits[random.Next(bits.Length)]));
        string OtherCase(string text) => string.Concat(text.Select(c => random.Next(3) switch { 0 => char.ToUpperInvariant(c), 1 => char.ToLowerInvariant(c), _ => c }));

        var (found, turnedDown) = (0, 0);
        for (var i = 0; i < 60_000; i++)
        {
            var text = Some(14);
            var escapes = random.Next(2) == 0 ? random : null;
            var line = random.Next(3) == 0 ? $"{{\"run\":{Quoted($"{{\"command\":{Quoted(text, escapes)}}}", escapes)}}}" : $"{{\"say\":[{Quoted(text, escapes)}]}}";
            // Mostly something that is in it.
            var from = random.Next(text.Length);
            var typed = random.Next(4) == 0 ? Some(3) : OtherCase(text.Substring(from, random.Next(1, Math.Min(12, text.Length - from) + 1)));
            var words = ChatSearch.Words(typed);
            if (words.Count == 0) continue;

            using var parsed = JsonDocument.Parse(line);
            var shown = Assert.Single(new MadeUp().Steps(new(""))(parsed.RootElement)).Text;
            Assert.Equal(text, shown);
            var slow = words.All(w => shown.Contains(w, StringComparison.OrdinalIgnoreCase));
            var quick = new QuickLook(words).MayHold(Encoding.UTF8.GetBytes(line));
            Assert.True(quick || !slow, $"Missed {JsonSerializer.Serialize(typed)} in {line}");
            if (slow) found++;
            if (!quick) turnedDown++;
        }
        // Otherwise this proves nothing.
        Assert.InRange(found, 20_000, 60_000);
        Assert.InRange(turnedDown, 2_000, 60_000);
    }

    [Fact]
    public void AWordIsFoundWhereverItLiesInALongLine()
    {
        var look = new QuickLook(["Needle"]);
        for (var before = 8150; before < 8210; before++)
            foreach (var after in new[] { 0, 1, 9000 })
                Assert.True(look.MayHold(Encoding.UTF8.GetBytes(new string('n', before) + "nEEDLE" + new string('e', after))));
        Assert.False(look.MayHold(Encoding.UTF8.GetBytes(new string('n', 8192) + "eedx" + new string('e', 9000))));
        var most = new string('a', 20_000);
        Assert.True(new QuickLook([most]).MayHold(Encoding.UTF8.GetBytes("é" + most)));
    }

    [Fact]
    public void LinesWithoutTheWordAreNotParsed()
    {
        var reader = new MadeUp();
        Find([ChatOf([.. Enumerable.Repeat(Say("nothing \u001b[31m here"), 100), Say("needle")])], "needle", reader);
        Assert.Equal(1, reader.Lines);
        Find([ChatOf([.. Enumerable.Repeat(Say("nothing \u001b[31m here", @"C:\users"), 100), Say("صفحة")])], "صفحة", reader);
        Assert.Equal(2, reader.Lines);
    }

    [Theory]
    [InlineData("total", "total")]
    [InlineData("\r\n\t the\n\n\n   total\u001b[0m\u2028is  wrong \n", "the total [0m is wrong")]
    public void AnExtractIsOneLine(string text, string expected) => Assert.Equal(expected, ChatSearch.Extract(text, "total"));

    [Fact]
    public void AnExtractIsShortAndShowsTheWord()
    {
        var words = string.Join(' ', Enumerable.Range(0, 5000));
        var extract = ChatSearch.Extract(words, "2500");
        Assert.InRange(extract.Length, 100, 130);
        Assert.Contains(" 2500 ", extract);
        Assert.StartsWith("…", extract);
        Assert.EndsWith("…", extract);
        Assert.InRange(ChatSearch.Extract(words, words[100..9000]).Length, 100, 230);
        // Accents without end are not one character.
        Assert.InRange(ChatSearch.Extract("a" + new string('\u0301', 9000) + "total" + new string('\u0301', 9000), "total").Length, 5, 300);
    }

    [Theory]
    [InlineData("😀", 60)]
    [InlineData("e\u0301", 60)]
    [InlineData("👩‍👩‍👧", 60)]
    [InlineData("🇩🇪", 20)] // Only right when the first of them is near.
    public void AnExtractNeverCutsACharacter(string character, int times)
    {
        for (var shift = 0; shift < 12; shift++)
        {
            var text = string.Concat(Enumerable.Repeat(character, times)) + new string('x', shift) + "total" + new string('x', shift) + string.Concat(Enumerable.Repeat(character, times));
            var extract = ChatSearch.Extract(text, "TOTAL");
            Assert.Contains("total", extract);
            Assert.All(StringInfo.GetTextElementEnumerator(extract.Trim('…')).All(), e => Assert.True(e == character || e.Length == 1 && char.IsAscii(e[0]), e));
        }
    }

    [Fact]
    public void OneFileThatCannotBeReadDoesNotStopTheRest()
    {
        var (gone, locked, damaged, packed, good) = (ChatOf(Say("word")), ChatOf(Say("word")), ChatOf(Say("word 1"), "{\"say\":[7]}", "{word", Say("word 2")), ChatOf(), ChatOf("{word", Say("word")));
        File.Delete(gone.File);
        packed = packed with { File = packed.File + ".zst" };
        File.WriteAllText(packed.File, "this isn't packed, whatever its name says: word");
        using var hold = new FileStream(locked.File, FileMode.Open, FileAccess.Read, FileShare.None);
        // Reading a number as text fails in the made-up reader, once a line with one gets that far.
        var found = new List<ChatMatch>();
        var unread = ChatSearch.Find([gone, locked, damaged, packed, good], "word", m => { lock (found) found.Add(m); }, new Reports(), default, new MadeUp());
        // The locked and the packed one. The app deleted the first, so nothing is missing there, and the damaged line has no "word" to look for.
        Assert.Equal(2, unread);
        Assert.Equal([damaged.Id, good.Id], found.Select(m => m.Chat.Id).Order());
        Assert.Throws<FileNotFoundException>(() => ChatSearch.FindIn(gone, "word", default, new MadeUp()));
    }

    /// The path of a changed file is only in the step's name. The names of tools would be found nearly everywhere.
    [Theory]
    [InlineData("cart", @"src\cart.ts")]
    [InlineData("new cart", @"src\cart.ts")]
    [InlineData("shell", null)]
    public void AChangedFileIsFoundByItsPath(string words, string? shown) =>
        Assert.Equal(shown, Find([ChatOf($"{{\"run\":{Quoted("""{"file":"src\\cart.ts","text":"+ new"}""")}}}")], words).SingleOrDefault()?.Hits[0].Extract);

    [Fact]
    public void WhatWasFoundBeforeADamagedRecordStillCounts()
    {
        // The number is read as text, which the made-up reader doesn't expect.
        ChatMatch? match = null;
        Assert.Equal(1, ChatSearch.Find([ChatOf(Say("word 1"), "{\"say\":[\"word 2\",7]}", Say("word 3"))], "word", m => match = m, new Reports(), default, new MadeUp()));
        Assert.Equal(["word 1", "word 2"], match!.Hits.Select(h => h.Extract));
    }

    /// Such as JSON saved as text that isn't JSON after all, or half a file.
    [Fact]
    public void NoKindOfDamageEndsTheSearch()
    {
        var (inside, packed, good) = (ChatOf(Say("word 1"), "{\"run\":\"{word\"}"), ChatOf(), ChatOf(Say("word")));
        packed = packed with { File = packed.File + ".zst" };
        using (var whole = new ZstdSharp.Compressor())
        {
            var random = new Random(4);
            var bytes = whole.Wrap(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 20_000).Select(_ => Say($"word {random.Next()}") + "\n")))).ToArray();
            File.WriteAllBytes(packed.File, bytes[..(bytes.Length / 2)]);
        }
        Assert.Equal([inside.Id, packed.Id, good.Id], Find([inside, packed, good], "word").Select(m => m.Chat.Id).Order());
    }

    [Fact]
    public void ARecordThatIsStillBeingWrittenIsSearched()
    {
        var chat = ChatOf(Say("word"));
        using var writing = new FileStream(chat.File, FileMode.Append, FileAccess.Write, FileShare.Read);
        writing.Write("{\"say\":[\"wo"u8);
        writing.Flush();
        Assert.Single(ChatSearch.FindIn(chat, "word", default, new MadeUp()));
    }

    [Fact]
    public void ProgressOnlyGrowsAndEndsAtOne()
    {
        var reports = new Reports();
        ChatSearch.Find([.. Enumerable.Range(0, 40).Select(i => ChatOf(Say(new string('a', i * 1000))) with { Size = i % 3 == 0 ? 0 : i * 1000 })], "word", _ => Assert.Fail(), reports, default, new MadeUp());
        Assert.Equal(reports.Order(), reports);
        Assert.InRange(reports.Count, 5, 41);
        Assert.Equal(1, reports[^1]);
        Assert.All(reports, r => Assert.InRange(r, 0, 1));
    }

    [Fact]
    public void ACancelStopsInTheMiddleOfAFile()
    {
        using var cancel = new CancellationTokenSource();
        var reader = new MadeUp { OnLine = cancel.Cancel };
        var chat = ChatOf([.. Enumerable.Repeat(Say("word"), 1000)]);
        Assert.ThrowsAny<OperationCanceledException>(() => ChatSearch.Find([chat], "word", _ => Assert.Fail(), new Reports(), cancel.Token, reader));
        Assert.Equal(1, reader.Lines);
    }

    [Fact]
    public void AProblemOfTheCallerIsNotHidden() =>
        Assert.Throws<InvalidOperationException>(() => ChatSearch.Find([ChatOf(Say("word"))], "word", _ => throw new InvalidOperationException(), new Reports(), default, new MadeUp()));

    [Fact]
    public void NothingIsWritten()
    {
        var chats = new[] { ChatOf(Say("word")), ChatOf(Say("other")) };
        (string, long, DateTime)[] Now() => [.. new DirectoryInfo(root).GetFiles().Select(f => (f.Name, f.Length, f.LastWriteTimeUtc))];
        var before = Now();
        Find(chats, "word");
        Assert.Equal(before, Now());
    }
}

file static class TextElements
{
    public static IEnumerable<string> All(this TextElementEnumerator elements)
    {
        while (elements.MoveNext()) yield return elements.GetTextElement();
    }
}
