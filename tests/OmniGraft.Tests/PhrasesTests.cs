using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// The language holds for the whole program, so nothing else may run while these change it.
[CollectionDefinition("Language", DisableParallelization = true)]
public sealed class Language;

/// <summary>Texts in other languages: how one is found, filled and counted, and what a wrong file does.</summary>
[Collection("Language")]
public sealed class PhrasesTests : IDisposable
{
    public void Dispose() => Phrase.Book = null;

    /// What stands around a part in a language from right to left: nothing beside it is drawn into it, and it keeps its own order.
    private const string From = "\u200F\u200E", To = "\u200E\u200F";

    private static PhraseBook Book(string code, params (string English, object Its)[] texts) =>
        PhraseBook.Read(JsonSerializer.Serialize(new { language = "Test", code, rightToLeft = code == "ar", texts = texts.ToDictionary(t => t.English, t => t.Its) }));

    [Fact]
    public void Without_a_language_every_text_is_the_English_one()
    {
        var (name, count) = ("work", 3);
        Assert.Equal(("Settings", "Move work up", "Half 0.50"), (Phrase.Of("Settings"), Phrase.Of($"Move {name} up"), Phrase.Of($"Half {0.5.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}")));
        Assert.Equal(("1 setting", "3 settings"), (Phrase.Count(1, $"1 setting", $"{count:count} settings"), Phrase.Count(count, $"1 setting", $"{count:count} settings")));
        Assert.Equal("Open", Phrase.Of("Open", "a state"));
    }

    [Fact]
    public void A_text_and_the_parts_of_a_sentence_come_in_the_order_of_the_language()
    {
        Phrase.Book = Book("de", ("_Settings", "_Einstellungen"), ("{0} of {1}", "von {1} sind es {0}"), ("Open [a state]", "Offen"));
        var (some, all) = (2, 5);
        // The letter for Alt is no part of the text.
        Assert.Equal(("_Einstellungen", "von 5 sind es 2"), (Phrase.Of("Settin_gs"), Phrase.Of($"{some} of {all}")));
        Assert.Equal(("Offen", "Open"), (Phrase.Of("Open", "a state"), Phrase.Of("Open")));
        // English where the file has nothing.
        Assert.Equal(("Not there", "5 not there"), (Phrase.Of("Not there"), Phrase.Of($"{all} not there")));
        Assert.Equal(("1 day", "5 days"), (Phrase.Count(1, $"1 day", $"{some:count} days"), Phrase.Count(5, $"1 day", $"{all:count} days")));
    }

    [Fact]
    public void Only_what_is_asked_for_with_a_letter_for_Alt_gets_one()
    {
        // A button and what a screen reader calls it have one text in the file.
        Phrase.Book = Book("de", ("_Save", "_Speichern"), ("Close", "Schließen"), ("Move {0}", "{0} _schieben"));
        var name = "a_b";
        Assert.Equal(("_Speichern", "Speichern"), (Phrase.Of("_Save"), Phrase.Of("Save")));
        Assert.Equal("Schließen", Phrase.Of("_Close"));
        Assert.Equal(("a_b schieben", "a_b _schieben"), (Phrase.Of($"Move {name}"), Phrase.Of($"_Move {name}")));
    }

    [Fact]
    public void One_English_text_for_a_number_of_things_can_have_two_meanings()
    {
        // Russian has one case for what is deleted and another for where it is.
        Phrase.Book = Book("ru", ("{count} folders", new { one = "{count} папка", few = "{count} папки", many = "{count} папок", other = "{count} папки" }),
            ("{count} folders [where]", new { one = "{count} папке", other = "{count} папках" }));
        static string Folders(int count, string about = "") => Phrase.Count(count, $"1 folder", $"{count:count} folders", about);
        Assert.Equal(("21 папка", "3 папки", "21 папке", "3 папках"), (Folders(21), Folders(3), Folders(21, "where"), Folders(3, "where")));
        // English for a meaning that the file doesn’t have.
        Assert.Equal("5 folders", Folders(5, "another"));
        Phrase.Book = null;
        Assert.Equal(("1 folder", "3 folders"), (Folders(1, "where"), Folders(3, "where")));
    }

    [Theory]
    // Each of these is said of one number only.
    [InlineData("ar", "zero", true)]
    [InlineData("ar", "one", true)]
    [InlineData("ar", "two", true)]
    [InlineData("he", "two", true)]
    [InlineData("de", "one", true)]
    [InlineData("pl", "one", true)]
    // 21 is one in Russian, none is one in French, and 10 is none in Latvian.
    [InlineData("ru", "one", false)]
    [InlineData("hr", "one", false)]
    [InlineData("fr", "one", false)]
    [InlineData("pt-BR", "one", false)]
    [InlineData("pt-PT", "one", true)]
    [InlineData("lv", "zero", false)]
    [InlineData("lt", "one", false)]
    [InlineData("sl", "two", false)]
    [InlineData("ar", "few", false)]
    [InlineData("de", "other", false)]
    public void A_form_leaves_out_the_number_only_where_it_is_said_of_a_single_one(string code, string form, bool may)
    {
        var forms = new Dictionary<string, string> { ["other"] = "{0}: {count}" };
        forms[form] = "{0}: x";
        var book = Book(code, ("{0} has {count} days", forms));
        Assert.Equal(may ? 0 : 1, book.Problems.Count);
        // Any other part, such as a name, is always needed.
        forms = new() { ["other"] = "{0}: {count}" };
        forms[form] = "{count} x";
        Assert.Single(Book(code, ("{0} has {count} days", forms)).Problems);
        // And so is a number that isn't the one that the form goes by.
        forms = new() { ["other"] = "{0} {1}" };
        forms[form] = "{0}";
        Assert.Single(Book(code, ("{0} of {1} days", forms)).Problems);
    }

    [Theory]
    [InlineData("ar", 0, "zero")]
    [InlineData("ar", 1, "one")]
    [InlineData("ar", 2, "two")]
    [InlineData("ar", 3, "few")]
    [InlineData("ar", 11, "many")]
    [InlineData("ar", 100, "other")]
    [InlineData("ar", 103, "few")]
    [InlineData("ru", 21, "one")]
    [InlineData("ru", 22, "few")]
    [InlineData("ru", 12, "many")]
    [InlineData("pl", 21, "many")]
    [InlineData("cs", 4, "few")]
    [InlineData("fr", 0, "one")]
    [InlineData("pt", 0, "one")]
    [InlineData("pt-PT", 0, "other")]
    [InlineData("ja", 1, "other")]
    [InlineData("de", 1, "one")]
    [InlineData("de", 0, "other")]
    public void A_number_of_things_has_the_form_of_the_language(string code, long count, string form) =>
        Assert.Equal(form, PhraseBook.PluralOf(code, count).ToString().ToLowerInvariant());

    [Fact]
    public void A_form_that_is_missing_is_the_usual_one()
    {
        Phrase.Book = Book("ar", ("{count} days", new { two = "يومان", other = "{count} يوم" }));
        static string Days(int count) => Phrase.Count(count, $"1 day", $"{count:count} days");
        Assert.Equal(("يومان", $"{From}7{To} يوم", $"{From}1{To} يوم"), (Days(2), Days(7), Days(1)));
    }

    [Fact]
    public void In_a_sentence_from_right_to_left_only_what_is_not_has_its_own_direction()
    {
        Phrase.Book = Book("ar", ("Saved as {0}.", "حُفظ باسم {0}."));
        // Not written into the sentence itself: C# makes one text of a sentence and a constant, which no file knows.
        static string Saved(string file) => Phrase.Of($"Saved as {file}.");
        Assert.Equal(($"حُفظ باسم {From}C:\\a b\\1.txt{To}.", "حُفظ باسم \u200Fملف\u200F.", "حُفظ باسم ."), (Saved(@"C:\a b\1.txt"), Saved("ملف"), Saved("")));
        // Each word of a name that isn't Arabic stays whole, with the signs that belong to it.
        Assert.Equal($"حُفظ باسم \u200Fعمل \u200E-5%\u200E (\u200EA-1\u200E).\u200F.", Saved("عمل -5% (A-1)."));
        // A mark in a name doesn't pass for one of ours, or the name would go unprotected.
        Assert.Equal(($"حُفظ باسم {From}5-hour\u200E{To}.", "حُفظ باسم \u200Fعمل \u200E72%\u200E\u200E\u200F."), (Saved("5-hour\u200E"), Saved("عمل 72%\u200E")));
    }

    [Theory]
    [InlineData("ar")]
    [InlineData("ru")]
    public void Signs_in_a_name_that_turn_what_follows_are_taken_out(string code)
    {
        Phrase.Book = Book(code, ("Saved as {0}.", "{0}."));
        static string Saved(string file) => Phrase.Bare(Phrase.Of($"Saved as {file}."));
        Assert.Equal("exe.fdp.", Saved("exe\u202E.fd\u2066p\u2069\u202A\u202C"));
    }

    [Fact]
    public void An_Arabic_name_in_a_language_from_left_to_right_keeps_to_itself()
    {
        Phrase.Book = Book("de", ("Saved as {0}.", "{0}, 7 gesichert"));
        static string Saved(string file) => Phrase.Of($"Saved as {file}.");
        Assert.Equal(("a, 7 gesichert", "\u200Eعمل\u200E, 7 gesichert"), (Saved("a"), Saved("عمل")));
        // Neither do marks that turn what follows, without any Arabic letter.
        Assert.Equal(("\u200Eabc\u200F\u200E, 7 gesichert", "\u200Eabc\u061C\u200E, 7 gesichert"), (Saved("abc\u200F"), Saved("abc\u061C")));
        // Folders stay in their order. A name with a hyphen does by itself.
        Assert.Equal(("\u200EC:\\\u200Eعمل\\\u200Eملف\u200E, 7 gesichert", "\u200Eعمل-ملف\u200E, 7 gesichert"), (Saved(@"C:\عمل\ملف"), Saved("عمل-ملف")));
    }

    [Fact]
    public void What_leaves_the_window_has_no_hidden_marks()
    {
        Assert.Equal("a\u200Eb", Phrase.Bare("a\u200Eb"));
        Phrase.Book = Book("ar", ("Run {0}", "شغّل {0}"));
        var command = "omnigraft list";
        Assert.Equal("شغّل omnigraft list", Phrase.Bare(Phrase.Of($"Run {command}")));
    }

    [Fact]
    public void A_file_can_name_single_texts_that_no_native_speaker_has_read()
    {
        var book = PhraseBook.Read("""{"language":"T","code":"de","readByNative":true,"unread":["B"],"texts":{"A":"a","B":"b"}}""");
        Assert.Equal(["B"], book.Unread);
        Assert.Equal("a", (Phrase.Book = book) is null ? "" : Phrase.Of("A"));
    }

    [Fact]
    public void What_is_wrong_in_a_file_is_left_out_and_the_rest_holds()
    {
        var book = PhraseBook.Read("""
            {"language":"T","code":"de","texts":{"A {0}":"ohne","B {0}":"{0} und {1}","C":"","D":3,"E":{"one":"x"},"F":{"other":"x","some":"y"},"G":"gut","_G":"doppelt",
             "{count} H":{"one":"eins","other":"{count} h"},"{0} I":{"few":"ohne","other":"{0} i"},"J {0}":"{0:N9999} {","K{0}":"{0} } {"}}
            """);
        Phrase.Book = book;
        Assert.Equal(["A {0}", "B {0}", "C", "D", "E", "F", "_G", "{0} I", "J {0}"], book.Problems.Select(p => p.Split(": ")[0]));
        Assert.Equal(("A 1", "gut", "1 } {", "J 1"), (Phrase.Of($"A {1}"), Phrase.Of("G"), Phrase.Of($"K{1}"), Phrase.Of($"J {1}")));
        // What a part says is never read as a part.
        Assert.Equal("{0} } {", Phrase.Of($"K{"{0}"}"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{\"language\":\"T\",\"code\":\"de\"}")]
    [InlineData("{\"language\":\"T\",\"texts\":{}}")]
    [InlineData("{\"language\":\"T\",\"code\":\"de\",\"texts\":[]}")]
    public void A_file_that_is_no_language_says_so(string json) => Assert.Contains("language file", Assert.Throws<GraftException>(() => PhraseBook.Read(json)).Message);
}
