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

    private static PhraseBook Book(string code, params (string English, object Its)[] texts) => PhraseBook.Read(Po.Of(code, texts));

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
        Phrase.Book = Book("ru", ("{count} folders", new[] { "{count} папка", "{count} папки", "{count} папок" }),
            ("{count} folders [where]", new[] { "{count} папке", "{count} папках", "{count} папках" }));
        static string Folders(int count, string about = "") => Phrase.Count(count, $"1 folder", $"{count:count} folders", about);
        Assert.Equal(("21 папка", "3 папки", "21 папке", "3 папках"), (Folders(21), Folders(3), Folders(21, "where"), Folders(3, "where")));
        // English for a meaning that the file doesn’t have.
        Assert.Equal("5 folders", Folders(5, "another"));
        Phrase.Book = null;
        Assert.Equal(("1 folder", "3 folders"), (Folders(1, "where"), Folders(3, "where")));
    }

    [Theory]
    // Each of these is said of one number only.
    [InlineData("ar", 0, true)]
    [InlineData("ar", 1, true)]
    [InlineData("ar", 2, true)]
    [InlineData("he", 1, true)]
    [InlineData("de", 0, true)]
    [InlineData("pl", 0, true)]
    [InlineData("pt-PT", 0, true)]
    // 21 is one in Russian, none is one in French, and 10 is none in Latvian.
    [InlineData("ru", 0, false)]
    [InlineData("hr", 0, false)]
    [InlineData("fr", 0, false)]
    [InlineData("pt-BR", 0, false)]
    [InlineData("lv", 0, false)]
    [InlineData("lt", 0, false)]
    [InlineData("sl", 1, false)]
    [InlineData("ar", 3, false)]
    [InlineData("de", 1, false)]
    public void A_form_leaves_out_the_number_only_where_it_is_said_of_a_single_one(string code, int form, bool may)
    {
        PhraseBook With(string english, string usual, string its)
        {
            var forms = Enumerable.Repeat(usual, new PluralRule(Po.Rule(code)).Count).ToArray();
            forms[form] = its;
            return Book(code, (english, forms));
        }
        Assert.Equal(may ? 0 : 1, With("{0} has {count} days", "{0}: {count}", "{0}: x").Problems.Count);
        // Any other part, such as a name, is always needed.
        Assert.Single(With("{0} has {count} days", "{0}: {count}", "{count} x").Problems);
        // And so is a number that isn't the one that the form goes by.
        Assert.Single(With("{0} of {1} days", "{0} {1}", "{0}").Problems);
    }

    [Theory]
    [InlineData("ar", "0:0 1:1 2:2 3:3 10:3 11:4 99:4 100:5 102:5 103:3 111:4")]
    [InlineData("ru", "0:2 1:0 2:1 5:2 11:2 12:2 21:0 22:1 112:2")]
    [InlineData("pl", "0:2 1:0 2:1 5:2 12:2 21:2 22:1")]
    [InlineData("cs", "0:2 1:0 2:1 4:1 5:2 21:2")]
    [InlineData("fr", "0:0 1:0 2:1")]
    [InlineData("pt-PT", "0:1 1:0")]
    [InlineData("ja", "0:0 1:0 7:0")]
    [InlineData("de", "0:1 1:0 2:1 -1:0")]
    public void A_number_of_things_has_the_form_that_the_file_says(string code, string forms)
    {
        var book = Book(code);
        Assert.All(forms.Split(' ').Select(f => f.Split(':').Select(int.Parse).ToArray()), f => Assert.Equal((f[0], f[1]), (f[0], book.FormOf(f[0]))));
    }

    [Theory]
    [InlineData("nplurals=2; plural=n", 0)]
    [InlineData("nplurals=2; plural=1/n;", 0)]
    [InlineData("nplurals=2; plural=(n != 1;", 0)]
    [InlineData("nplurals=2; plural=n = 1;", 0)]
    [InlineData("nplurals=2; plural=n>1 ? 1;", 0)]
    [InlineData("nplurals=2; plural=Exit(1);", 0)]
    [InlineData("nplurals=2; plural=99999999999999999999;", 0)]
    [InlineData("nplurals=0; plural=0;", 0)]
    [InlineData("nplurals=200; plural=0;", 0)]
    [InlineData("nplurals=2;", 0)]
    [InlineData("", 0)]
    [InlineData("nplurals=2; plural=!(n==1);", 2)]
    [InlineData("nplurals=3; plural=n>1&&n<9?n*2/(n+n)+1-0*n:0;", 3)]
    // Division by zero only where the number is asked about first.
    [InlineData("nplurals=2; plural=(n==0 ? 0 : 1);", 2)]
    public void A_line_that_is_no_rule_for_numbers_is_refused(string line, int forms)
    {
        if (forms > 0) Assert.Equal(forms, new PluralRule(line).Count);
        else Assert.Contains("Plural-Forms", Assert.Throws<GraftException>(() => new PluralRule(line)).Message);
    }

    [Fact]
    public void A_rule_of_endless_depth_or_length_is_refused_and_not_run()
    {
        foreach (var its in new[] { new string('(', 200) + "n" + new string(')', 200), new string('!', 300) + "n", string.Concat(Enumerable.Repeat("n+", 400)) + "n" })
            Assert.Throws<GraftException>(() => new PluralRule($"nplurals=2; plural={its};"));
    }

    [Fact]
    public void A_form_that_is_missing_is_the_last_one()
    {
        Phrase.Book = Book("ar", ("{count} days", new[] { "", "", "يومان", "", "", "{count} يوم" }));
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
    public void A_file_is_read_as_others_write_it()
    {
        var po = "\uFEFF# Somebody\r\n" + Po.Head("pt-BR").Replace("\n", "\r\n") + """

            #. A note, with "quotes".
            #: SettingsPage.xaml MainWindow.xaml
            msgctxt "a "
            "state"
            msgid ""
            "Say \"yes\"\n"
            "and\ta \\"
            msgstr "Diga "
            "\"sim\"\n\t\\"
            #, fuzzy, c-format
            #| msgid "Old"
            msgid "Guess"
            msgstr "Palpite"
            msgid "Close"
            msgstr "Fechar"
            #, fuzzy
            #~ msgid "Gone"
            #~ msgstr "Foi"
            msgid "Open"
            msgstr "Abrir"
            msgid "Later"
            msgstr ""
            """;
        var book = PhraseBook.Read(po);
        Assert.Equal(("pt-BR", "português (Brasil)", false, 2), (book.Code, book.Name, book.IsRightToLeft, book.Forms));
        Assert.Equal(["Say \"yes\"\nand\ta \\ [a state]", "Close", "Open"], book.Texts);
        Assert.Empty(book.Problems);
        // One is a guess, and one is still to do.
        Assert.Equal(0.6, book.Share);
        Phrase.Book = book;
        Assert.Equal(("Diga \"sim\"\n\t\\", "Guess", "Later"), (Phrase.Of("Say \"yes\"\nand\ta \\", "a state"), Phrase.Of("Guess"), Phrase.Of("Later")));
        // The name of the file wins over what stands in it.
        Assert.Equal(("ar", true), (PhraseBook.Read(po, "ar").Code, PhraseBook.Read(po, "ar").IsRightToLeft));
    }

    [Fact]
    public void What_is_wrong_in_a_file_is_left_out_and_the_rest_holds()
    {
        var book = Book("de", ("A {0}", "ohne"), ("B {0}", "{0} und {1}"), ("C", " "), ("D", ""), ("E {count}", new[] { "x", "" }), ("F {count}", new[] { "x", "{count}", "y" }), ("G", "gut"), ("_G", "doppelt"),
            ("{count} H", new[] { "eins", "{count} h" }), ("{0} I {count}", new[] { "ohne", "{0} i {count}" }), ("J {0}", "{0:N9999} {"), ("K{0}", "{0} } {"));
        Phrase.Book = book;
        Assert.Equal(["A {0}", "B {0}", "C", "E {count}", "F {count}", "_G", "{0} I {count}", "J {0}"], book.Problems.Select(p => p.Split(": ")[0]));
        Assert.Equal(("A 1", "gut", "1 } {", "J 1"), (Phrase.Of($"A {1}"), Phrase.Of("G"), Phrase.Of($"K{1}"), Phrase.Of($"J {1}")));
        // What a part says is never read as a part.
        Assert.Equal("{0} } {", Phrase.Of($"K{"{0}"}"));
    }

    [Fact]
    public void A_last_form_that_is_only_for_none_stands_for_no_other()
    {
        // As gettext has it for Latvian. The form for none would be said of five.
        static PhraseBook Book(string several) => PhraseBook.Read("msgid \"\"\nmsgstr \"Language: lv\\nPlural-Forms: nplurals=3; plural=(n%10==1 && n%100!=11 ? 0 : n != 0 ? 1 : 2);\\n\"\n\n"
            + $"msgid \"1 account\"\nmsgid_plural \"{{count}} accounts\"\nmsgstr[0] \"{{count}} konts\"\nmsgstr[1] \"{several}\"\nmsgstr[2] \"nav kontu\"\n");
        Assert.Contains("msgstr[1] is missing", Assert.Single(Book("").Problems));
        Assert.Empty(Book("{count} konti").Problems);
    }

    [Fact]
    public void Braces_that_belong_to_a_sentence_are_no_part_of_it()
    {
        var book = PhraseBook.Read(Po.Of("de", ("Between the first { and the last } of {0}.", "Zwischen der ersten { und der letzten } von {0}."), ("After the { of {0}.", "Nach der {.")));
        Assert.Equal("After the { of {0}.: {0} is missing", Assert.Single(book.Problems));
        Phrase.Book = book;
        Assert.Equal("Zwischen der ersten { und der letzten } von 5.", Phrase.Of($"Between the first {{ and the last }} of {5}.").Replace("\u200E", "").Replace("\u200F", ""));
    }

    [Fact]
    public void Without_a_rule_for_numbers_only_plain_texts_are_taken()
    {
        var book = PhraseBook.Read("msgid \"\"\nmsgstr \"Language: de\\n\"\n\nmsgid \"One\"\nmsgstr \"Eins\"\n\nmsgid \"1 day\"\nmsgid_plural \"{count} days\"\nmsgstr[0] \"1 Tag\"\nmsgstr[1] \"{count} Tage\"\n");
        Assert.Equal(["One"], book.Texts);
        Assert.Contains("Plural-Forms", Assert.Single(book.Problems));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{\"language\":\"T\",\"code\":\"de\"}")]
    [InlineData("msgid \"One\"\nmsgstr \"Eins\"")]
    [InlineData("msgid \"\"\nmsgstr \"Language: de\\n\"\nmsgid \"One\"")]
    [InlineData("msgid \"\"\nmsgstr \"Language: de\\n\"\nmsgid \"One\nmsgstr \"Eins\"")]
    [InlineData("msgid \"\"\nmsgstr \"Language: de\\n\"\nmsgid \"One\"\nmsgstr \"\\q\"")]
    [InlineData("msgid \"\"\nmsgstr \"Language: de\\n\"\nmsgid \"One\"\nmsgstr \"a\"\nmsgstr \"b\"")]
    [InlineData("msgid \"\"\nmsgstr \"Language: de\\n\"\nmsgid \"One\"\nmsgstr[0] \"a\"")]
    [InlineData("\"One\"")]
    public void A_file_that_is_no_language_says_so(string po) => Assert.Contains("language file", Assert.Throws<GraftException>(() => PhraseBook.Read(po)).Message);
}
