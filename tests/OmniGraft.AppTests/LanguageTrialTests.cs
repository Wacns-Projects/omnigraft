using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>The most awkward texts of the app, tried in Arabic and Russian before anybody translates their areas: what can't be said here can't be said anywhere.
/// The words are a draft and stand in no language file. The English is as the areas will have to write it, in whole sentences.</summary>
[Collection("Look")]
public sealed class LanguageTrialTests : IDisposable
{
    public void Dispose() => Languages.Use(null);

    private const string Arabic = """
        {"language":"T","code":"ar","rightToLeft":true,"texts":{
        ", ":"، ","{0} and {1}":"{0} و{1}","{0} usage is low":"بقي القليل من {0}","{0}: {1} limit, {2}.":"{0}: حد «{1}»، {2}.","{0} left [inside a sentence]":"بقي {0}",
        "The {0} limit is still used up.":"لا يزال حد «{0}» مستنفدًا.",
        "{count} saved resets to use in ChatGPT.":{"one":"تجديد محفوظ واحد لاستخدامه في ChatGPT.","two":"تجديدان محفوظان لاستخدامهما في ChatGPT.","few":"{count} تجديدات محفوظة لاستخدامها في ChatGPT.","many":"{count} تجديدًا محفوظًا لاستخدامه في ChatGPT.","other":"{count} تجديد محفوظ لاستخدامه في ChatGPT."},
        "Have a look at {count} agents":{"one":"ألقِ نظرة على وكيل واحد","two":"ألقِ نظرة على وكيلين","few":"ألقِ نظرة على {count} وكلاء","many":"ألقِ نظرة على {count} وكيلًا","other":"ألقِ نظرة على {count} وكيل"},
        "{0} are open again.":{"one":"{0} مفتوح من جديد.","two":"{0} مفتوحان من جديد.","other":"{0} مفتوحة من جديد."},
        "Refreshed {0} of {count} accounts.":{"one":"حُدّث {0} من حساب واحد.","two":"حُدّث {0} من حسابين.","few":"حُدّث {0} من {count} حسابات.","many":"حُدّث {0} من {count} حسابًا.","other":"حُدّث {0} من {count} حساب."},
        "This deletes {0} in {1}.":"سيحذف هذا {0} في {1}.",
        "{count} conversations [what is deleted]":{"one":"محادثة واحدة","two":"محادثتين","few":"{count} محادثات","many":"{count} محادثة","other":"{count} محادثة"},
        "{count} folders [where]":{"one":"مجلد واحد","two":"مجلدين","few":"{count} مجلدات","many":"{count} مجلدًا","other":"{count} مجلد"},
        "Shortened {count} times, last on {0} at {1}.":{"one":"اختُصرت مرة واحدة، في {0} الساعة {1}.","two":"اختُصرت مرتين، آخرهما في {0} الساعة {1}.","few":"اختُصرت {count} مرات، آخرها في {0} الساعة {1}.","many":"اختُصرت {count} مرة، آخرها في {0} الساعة {1}.","other":"اختُصرت {count} مرة، آخرها في {0} الساعة {1}."},
        "Working memory: about {0} of {1} tokens ({2}).":"ذاكرة العمل: نحو {0} من {1} من الرموز ({2}).",
        "Resets {0}":"يتجدد {0}","tomorrow {0}":"غدًا {0}","_Make a picture…":"إنشاء _صورة…",
        "_Keep copies of {count} that are deleted soon":{"one":"ا_حتفظ بنسخة من واحدة ستُحذف قريبًا","two":"ا_حتفظ بنسخ من اثنتين ستُحذفان قريبًا","other":"ا_حتفظ بنسخ من {count} ستُحذف قريبًا"},
        "Zoom in{key}: larger text":"تكبير{key}: نص أكبر","{0} or {1}":"{0} أو {1}","Saved in {0}, {1} in all.":"حُفظ في {0}، {1} إجمالًا.",
        "In {count} days: {0}":{"one":"بعد يوم: {0}","two":"بعد يومين: {0}","few":"بعد {count} أيام: {0}","many":"بعد {count} يومًا: {0}","other":"بعد {count} يوم: {0}"},
        "{count} plans renew":{"one":"خطة واحدة تتجدد","two":"خطتان تتجددان","few":"{count} خطط تتجدد","other":"{count} خطة تتجدد"},"{count} plans end":{"one":"خطة واحدة تنتهي","two":"خطتان تنتهيان","few":"{count} خطط تنتهي","other":"{count} خطة تنتهي"},
        "Claude updated itself to {0} and closed {1}.":"حدّث Claude نفسه إلى {0} وأغلق {1}."}}
        """;
    private const string Russian = """
        {"language":"T","code":"ru","texts":{
        "{0} and {1}":"{0} и {1}","{0} usage is low":"{0}: лимит почти исчерпан","{0}: {1} limit, {2}.":"{0}: лимит «{1}», {2}.","{0} left [inside a sentence]":"осталось {0}",
        "The {0} limit is still used up.":"Лимит «{0}» всё ещё исчерпан.",
        "{count} saved resets to use in ChatGPT.":{"one":"{count} сохранённый сброс для ChatGPT.","few":"{count} сохранённых сброса для ChatGPT.","many":"{count} сохранённых сбросов для ChatGPT.","other":"{count} сохранённого сброса для ChatGPT."},
        "Have a look at {count} agents":{"one":"Посмотрите {count} агента","other":"Посмотрите {count} агентов"},
        "{0} are open again.":"Снова открыто: {0}.",
        "Refreshed {0} of {count} accounts.":{"one":"Обновлено {0} из {count} аккаунта.","other":"Обновлено {0} из {count} аккаунтов."},
        "This deletes {0} in {1}.":"Будет удалено: {0} в {1}.",
        "{count} conversations [what is deleted]":{"one":"{count} беседа","few":"{count} беседы","many":"{count} бесед","other":"{count} беседы"},
        "{count} folders [where]":{"one":"{count} папке","other":"{count} папках"},
        "Shortened {count} times, last on {0} at {1}.":{"few":"Сокращено {count} раза, последний раз {0} в {1}.","other":"Сокращено {count} раз, последний раз {0} в {1}."},
        "Working memory: about {0} of {1} tokens ({2}).":"Рабочая память: токенов около {0} из {1} ({2}).",
        "Resets {0}":"Сброс {0}","tomorrow {0}":"завтра в {0}","_Make a picture…":"Создать _картинку…",
        "_Keep copies of {count} that are deleted soon":{"one":"С_охранить копию {count}, которая скоро удалится","other":"С_охранить копии {count}, которые скоро удалятся"},
        "Zoom in{key}: larger text":"Крупнее{key}: текст больше","{0} or {1}":"{0} или {1}","Saved in {0}, {1} in all.":"Сохранено в {0}, всего {1}.",
        "In {count} days: {0}":{"one":"Через {count} день: {0}","few":"Через {count} дня: {0}","other":"Через {count} дней: {0}"},
        "{count} plans renew":{"one":"{count} план продлевается","few":"{count} плана продлеваются","other":"{count} планов продлеваются"},"{count} plans end":{"one":"{count} план заканчивается","few":"{count} плана заканчиваются","other":"{count} планов заканчиваются"},
        "Claude updated itself to {0} and closed {1}.":"Claude обновился до {0} и закрыл: {1}."}}
        """;

    /// Each as the code of its area would say it, with numbers that are hard: 1, 2, 5, 11, 21, 102.
    private static IEnumerable<string> Said()
    {
        var (app, name, other, label, share) = ("Claude", "work", "home", "5-hour", "9%");
        // Not written into the sentences: C# makes one plain text of a sentence whose parts are all constant.
        var (used, window, part, time, day, path, size, version) = ("1,2 Mio.", "2 Mio.", "60%", "14:30", "5.8.", @"C:\a b\1.txt", "5 MB", "1.2.3");
        string And(string one, string two) => Phrase.Of($"{one} and {two}");
        string Resets(int count) => Phrase.Count(count, $"1 saved reset to use in ChatGPT.", $"{count:count} saved resets to use in ChatGPT.");
        string Agents(int count) => Phrase.Count(count, $"Have a look at 1 agent", $"Have a look at {count:count} agents");
        string Open(int count, string names) => Phrase.Count(count, $"{names} is open again.", $"{names} are open again.");
        string Refreshed(int count, int all) => Phrase.Count(all, $"Refreshed {count} of 1 account.", $"Refreshed {count} of {all:count} accounts.");
        string Deletes(int chats, int folders) => Phrase.Of($"This deletes {Phrase.Count(chats, $"1 conversation", $"{chats:count} conversations", "what is deleted")} in {Phrase.Count(folders, $"1 folder", $"{folders:count} folders", "where")}.");
        string Shortened(int count) => Phrase.Count(count, $"Shortened once, on {day} at {time}.", $"Shortened {count:count} times, last on {day} at {time}.");
        // A notification: the title, and a text of three parts.
        yield return Phrase.Of($"{app} usage is low");
        yield return Phrase.Of($"{name}: {label} limit, {Phrase.Of($"{share} left", "inside a sentence")}.") + " " + Phrase.Of($"The {label} limit is still used up.");
        yield return Resets(1); yield return Resets(2); yield return Resets(21);
        yield return Agents(5); yield return Agents(11);
        // Names, and the number is only in the verb.
        yield return Open(1, name); yield return Open(2, And(name, other));
        yield return Refreshed(1, 21); yield return Refreshed(0, 2);
        // Two numbers of things in one sentence.
        yield return Deletes(1, 2); yield return Deletes(5, 21); yield return Deletes(102, 1);
        yield return Shortened(2); yield return Shortened(5);
        // Short numbers have one form in each language, as nobody counts them.
        yield return Phrase.Of($"Working memory: about {used} of {window} tokens ({part}).");
        yield return Phrase.Of($"Resets {Phrase.Of($"tomorrow {time}")}");
        // Menus.
        yield return Phrase.Of("_Make a picture…");
        yield return Phrase.Count(2, $"_Keep a copy of 1 that is deleted soon", $"_Keep copies of {2:count} that are deleted soon");
        // A tip that changes with the keys.
        yield return KeyTip.In(Phrase.Of("Zoom in{key}: larger text"), "Ctrl++", "");
        yield return Phrase.Of($"Saved in {path}, {size} in all.");
        yield return Phrase.Count(3, $"Tomorrow: {And("Pro", "Max")}", $"In {3:count} days: {And("Pro", "Max")}");
        yield return string.Join(Phrase.Comma, Phrase.Count(3, $"1 plan renews", $"{3:count} plans renew"), Phrase.Count(1, $"1 plan ends", $"{1:count} plans end"));
        yield return Phrase.Of($"Claude updated itself to {version} and closed {And(name, other)}.");
    }

    [Fact]
    public void The_hardest_texts_can_be_said_in_Russian()
    {
        Phrase.Book = PhraseBook.Read(Russian);
        Assert.Empty(Phrase.Book.Problems);
        Assert.Equal(
        [
            "Claude: лимит почти исчерпан", "work: лимит «5-hour», осталось 9%. Лимит «5-hour» всё ещё исчерпан.",
            "1 сохранённый сброс для ChatGPT.", "2 сохранённых сброса для ChatGPT.", "21 сохранённый сброс для ChatGPT.", "Посмотрите 5 агентов", "Посмотрите 11 агентов",
            "Снова открыто: work.", "Снова открыто: work и home.", "Обновлено 1 из 21 аккаунта.", "Обновлено 0 из 2 аккаунтов.",
            "Будет удалено: 1 беседа в 2 папках.", "Будет удалено: 5 бесед в 21 папке.", "Будет удалено: 102 беседы в 1 папке.",
            "Сокращено 2 раза, последний раз 5.8. в 14:30.", "Сокращено 5 раз, последний раз 5.8. в 14:30.", "Рабочая память: токенов около 1,2 Mio. из 2 Mio. (60%).", "Сброс завтра в 14:30",
            "Создать _картинку…", "С_охранить копии 2, которые скоро удалятся", "Крупнее (Ctrl++): текст больше", "Сохранено в C:\\a b\\1.txt, всего 5 MB.", "Через 3 дня: Pro и Max",
            "3 плана продлеваются, 1 план заканчивается", "Claude обновился до 1.2.3 и закрыл: work и home.",
        ], Said());
    }

    [Fact]
    public void The_hardest_texts_can_be_said_in_Arabic()
    {
        Phrase.Book = PhraseBook.Read(Arabic);
        Assert.Empty(Phrase.Book.Problems);
        Assert.Equal(
        [
            "بقي القليل من Claude", "work: حد «5-hour»، بقي 9%. لا يزال حد «5-hour» مستنفدًا.",
            "تجديد محفوظ واحد لاستخدامه في ChatGPT.", "تجديدان محفوظان لاستخدامهما في ChatGPT.", "21 تجديدًا محفوظًا لاستخدامه في ChatGPT.", "ألقِ نظرة على 5 وكلاء", "ألقِ نظرة على 11 وكيلًا",
            "work مفتوح من جديد.", "work وhome مفتوحان من جديد.", "حُدّث 1 من 21 حسابًا.", "حُدّث 0 من حسابين.",
            "سيحذف هذا محادثة واحدة في مجلدين.", "سيحذف هذا 5 محادثات في 21 مجلدًا.", "سيحذف هذا 102 محادثة في مجلد واحد.",
            "اختُصرت مرتين، آخرهما في 5.8. الساعة 14:30.", "اختُصرت 5 مرات، آخرها في 5.8. الساعة 14:30.", "ذاكرة العمل: نحو 1,2 Mio. من 2 Mio. من الرموز (60%).", "يتجدد غدًا 14:30",
            "إنشاء _صورة…", "ا_حتفظ بنسخ من اثنتين ستُحذفان قريبًا", "تكبير (Ctrl++): نص أكبر", "حُفظ في C:\\a b\\1.txt، 5 MB إجمالًا.", "بعد 3 أيام: Pro وMax",
            "3 خطط تتجدد، خطة واحدة تنتهي", "حدّث Claude نفسه إلى 1.2.3 وأغلق work وhome.",
        ], Said().Select(Phrase.Bare));
    }

    /// The characters from left to right, as WPF places them. It knows nothing of the signs that Unicode has for whole passages, only of the marks, so a comparison of strings shows nothing.
    internal static string Seen(string text, FlowDirection way = FlowDirection.RightToLeft)
    {
        var its = new TextBlock { Text = text, FlowDirection = way, FontSize = 20 };
        its.Measure(new(4000, 100));
        its.Arrange(new(its.DesiredSize));
        its.UpdateLayout();
        double At(int i, LogicalDirection side) => its.ContentStart.GetPositionAtOffset(i + 1)!.GetCharacterRect(side).X;
        return string.Concat(Enumerable.Range(0, text.Length).Where(i => char.GetUnicodeCategory(text[i]) != UnicodeCategory.Format)
            // From right to left the window is a mirror, so the first letter is at zero on the right.
            .OrderBy(i => (At(i, LogicalDirection.Forward) + At(i + 1, LogicalDirection.Backward)) * (way == FlowDirection.RightToLeft ? -1 : 1)).Select(i => text[i]));
    }
    private static string Turned(string text) => new(text.Reverse().ToArray());

    [Fact]
    public void No_name_or_figure_changes_how_the_rest_of_a_sentence_reads() => TokensWindowTests.OnWindowThread(() =>
    {
        Phrase.Book = PhraseBook.Read("""{"language":"T","code":"ar","rightToLeft":true,"texts":{"{0}, {1} left":"قبل {0}, {1} بعد","{0} is off":"OmniGraft {0}"}}""");
        static string Both(string one, string two) => Seen(Phrase.Of($"{one}, {two} left"));
        // From the right: a word, the first part, a comma, the second part, a word. Each part reads as it does alone.
        string Whole(string one, string two) => $"{Turned("بعد")} {two} ,{one} {Turned("قبل")}";
        foreach (var part in new[] { "72%", "$1.50", "5-hour", "-3", "C:\\a b\\1.txt", "a@b.de", "Ctrl++", "(x)", "1920 × 1080" }) Assert.Equal(Whole(part, "7"), Both(part, "7"));
        Assert.Equal(Whole("7", "a."), Both("7", "a."));
        // Signs that turn everything after them, put into a name on purpose or by a copy.
        Assert.Equal(Whole("abcd", "7"), Both("ab\u202Ecd\u2067", "7"));
        // Marks in a name that look like those of Phrase.
        Assert.Equal(Whole("5-hour", "7"), Both("5-hour\u200E", "7"));
        Assert.Equal(Whole("5-hour", "7"), Both("5-hour\u200F", "7"));
        Assert.Equal(Whole($"72% {Turned("عمل")}", "7"), Both("عمل 72%\u200E", "7"));
        // A name of the person's own in Arabic, with a figure in it, and a folder with an Arabic name: each word whole, in the order that the sentence is read.
        Assert.Equal(Whole($"72% {Turned("عمل")}", "7"), Both("عمل 72%", "7"));
        Assert.Equal(Whole($"\\x.txt{Turned("ملف")}C:\\ab\\", "7"), Both("C:\\ab\\ملف\\x.txt", "7"));
        var full = "72%";
        Assert.Equal("72% OmniGraft", Seen(Phrase.Of($"{full} is off")));
        // A sentence in a sentence, twice.
        static string Off(string its) => Phrase.Of($"{its} is off");
        Assert.Equal("72% OmniGraft OmniGraft OmniGraft", Seen(Off(Off(Off(full)))));
        Phrase.Book = PhraseBook.Read("""{"language":"T","code":"de","texts":{"{0}, {1} left":"noch {0}, {1} da"}}""");
        static string Left(string one) => Seen(Phrase.Of($"{one}, {7} left"), FlowDirection.LeftToRight);
        Assert.Equal(("noch abc, 7 da", "noch abc, 7 da", $"noch {Turned("عمل")}, 7 da"), (Left("abc\u200F"), Left("abc\u061C"), Left("عمل")));
        Assert.Equal($"noch C:\\{Turned("عمل")}\\{Turned("ملف")}, 7 da", Left("C:\\عمل\\ملف"));
        return Task.CompletedTask;
    });
}
