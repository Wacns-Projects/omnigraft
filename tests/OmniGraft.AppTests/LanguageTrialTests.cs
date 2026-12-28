using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using OmniGraft.App;
using OmniGraft.Core;
using OmniGraft.Tests;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>The most awkward texts of the app, tried in Arabic and Russian before anybody translates their areas: what can't be said here can't be said anywhere.
/// The words are a draft and stand in no language file. The English is as the areas will have to write it, in whole sentences.</summary>
[Collection("Look")]
public sealed class LanguageTrialTests : IDisposable
{
    public void Dispose() => Languages.Use(null);

    private const string Arabic = """
        msgid ""
        msgstr ""
        "Language: ar\n"
        "MIME-Version: 1.0\n"
        "Content-Type: text/plain; charset=UTF-8\n"
        "Content-Transfer-Encoding: 8bit\n"
        "Plural-Forms: nplurals=6; plural=(n==0 ? 0 : n==1 ? 1 : n==2 ? 2 : n%100>=3 && n%100<=10 ? 3 : n%100>=11 ? 4 : 5);\n"

        msgid ", "
        msgstr "، "

        msgid "{0} and {1}"
        msgstr "{0} و{1}"

        msgid "{0} usage is low"
        msgstr "بقي القليل من {0}"

        msgid "{0}: {1} limit, {2}."
        msgstr "{0}: حد «{1}»، {2}."

        msgctxt "inside a sentence"
        msgid "{0} left"
        msgstr "بقي {0}"

        msgid "The {0} limit is still used up."
        msgstr "لا يزال حد «{0}» مستنفدًا."

        msgid "1 saved reset to use in ChatGPT."
        msgid_plural "{count} saved resets to use in ChatGPT."
        msgstr[0] "{count} تجديد محفوظ لاستخدامه في ChatGPT."
        msgstr[1] "تجديد محفوظ واحد لاستخدامه في ChatGPT."
        msgstr[2] "تجديدان محفوظان لاستخدامهما في ChatGPT."
        msgstr[3] "{count} تجديدات محفوظة لاستخدامها في ChatGPT."
        msgstr[4] "{count} تجديدًا محفوظًا لاستخدامه في ChatGPT."
        msgstr[5] "{count} تجديد محفوظ لاستخدامه في ChatGPT."

        msgid "Have a look at 1 agent"
        msgid_plural "Have a look at {count} agents"
        msgstr[0] "ألقِ نظرة على {count} وكيل"
        msgstr[1] "ألقِ نظرة على وكيل واحد"
        msgstr[2] "ألقِ نظرة على وكيلين"
        msgstr[3] "ألقِ نظرة على {count} وكلاء"
        msgstr[4] "ألقِ نظرة على {count} وكيلًا"
        msgstr[5] "ألقِ نظرة على {count} وكيل"

        msgid "{0} is open again."
        msgid_plural "{0} are open again."
        msgstr[0] "{0} مفتوحة من جديد."
        msgstr[1] "{0} مفتوح من جديد."
        msgstr[2] "{0} مفتوحان من جديد."
        msgstr[3] "{0} مفتوحة من جديد."
        msgstr[4] "{0} مفتوحة من جديد."
        msgstr[5] "{0} مفتوحة من جديد."

        msgid "Refreshed {0} of 1 account."
        msgid_plural "Refreshed {0} of {count} accounts."
        msgstr[0] "حُدّث {0} من {count} حساب."
        msgstr[1] "حُدّث {0} من حساب واحد."
        msgstr[2] "حُدّث {0} من حسابين."
        msgstr[3] "حُدّث {0} من {count} حسابات."
        msgstr[4] "حُدّث {0} من {count} حسابًا."
        msgstr[5] "حُدّث {0} من {count} حساب."

        msgid "This deletes {0} in {1}."
        msgstr "سيحذف هذا {0} في {1}."

        msgctxt "what is deleted"
        msgid "1 conversation"
        msgid_plural "{count} conversations"
        msgstr[0] "{count} محادثة"
        msgstr[1] "محادثة واحدة"
        msgstr[2] "محادثتين"
        msgstr[3] "{count} محادثات"
        msgstr[4] "{count} محادثة"
        msgstr[5] "{count} محادثة"

        msgctxt "where"
        msgid "1 folder"
        msgid_plural "{count} folders"
        msgstr[0] "{count} مجلد"
        msgstr[1] "مجلد واحد"
        msgstr[2] "مجلدين"
        msgstr[3] "{count} مجلدات"
        msgstr[4] "{count} مجلدًا"
        msgstr[5] "{count} مجلد"

        msgid "Shortened once, on {0} at {1}."
        msgid_plural "Shortened {count} times, last on {0} at {1}."
        msgstr[0] "اختُصرت {count} مرة، آخرها في {0} الساعة {1}."
        msgstr[1] "اختُصرت مرة واحدة، في {0} الساعة {1}."
        msgstr[2] "اختُصرت مرتين، آخرهما في {0} الساعة {1}."
        msgstr[3] "اختُصرت {count} مرات، آخرها في {0} الساعة {1}."
        msgstr[4] "اختُصرت {count} مرة، آخرها في {0} الساعة {1}."
        msgstr[5] "اختُصرت {count} مرة، آخرها في {0} الساعة {1}."

        msgid "Working memory: about {0} of {1} tokens ({2})."
        msgstr "ذاكرة العمل: نحو {0} من {1} من الرموز ({2})."

        msgid "Resets {0}"
        msgstr "يتجدد {0}"

        msgid "tomorrow {0}"
        msgstr "غدًا {0}"

        msgid "_Make a picture…"
        msgstr "إنشاء _صورة…"

        msgid "Keep a copy of 1 that is deleted soon"
        msgid_plural "_Keep copies of {count} that are deleted soon"
        msgstr[0] "ا_حتفظ بنسخ من {count} ستُحذف قريبًا"
        msgstr[1] "ا_حتفظ بنسخة من واحدة ستُحذف قريبًا"
        msgstr[2] "ا_حتفظ بنسخ من اثنتين ستُحذفان قريبًا"
        msgstr[3] "ا_حتفظ بنسخ من {count} ستُحذف قريبًا"
        msgstr[4] "ا_حتفظ بنسخ من {count} ستُحذف قريبًا"
        msgstr[5] "ا_حتفظ بنسخ من {count} ستُحذف قريبًا"

        msgid "Zoom in{key}: larger text"
        msgstr "تكبير{key}: نص أكبر"

        msgid "{0} or {1}"
        msgstr "{0} أو {1}"

        msgid "Saved in {0}, {1} in all."
        msgstr "حُفظ في {0}، {1} إجمالًا."

        msgid "Tomorrow: {0}"
        msgid_plural "In {count} days: {0}"
        msgstr[0] "بعد {count} يوم: {0}"
        msgstr[1] "بعد يوم: {0}"
        msgstr[2] "بعد يومين: {0}"
        msgstr[3] "بعد {count} أيام: {0}"
        msgstr[4] "بعد {count} يومًا: {0}"
        msgstr[5] "بعد {count} يوم: {0}"

        msgid "1 plan renews"
        msgid_plural "{count} plans renew"
        msgstr[0] "{count} خطة تتجدد"
        msgstr[1] "خطة واحدة تتجدد"
        msgstr[2] "خطتان تتجددان"
        msgstr[3] "{count} خطط تتجدد"
        msgstr[4] "{count} خطة تتجدد"
        msgstr[5] "{count} خطة تتجدد"

        msgid "1 plan ends"
        msgid_plural "{count} plans end"
        msgstr[0] "{count} خطة تنتهي"
        msgstr[1] "خطة واحدة تنتهي"
        msgstr[2] "خطتان تنتهيان"
        msgstr[3] "{count} خطط تنتهي"
        msgstr[4] "{count} خطة تنتهي"
        msgstr[5] "{count} خطة تنتهي"

        msgid "Claude updated itself to {0} and closed {1}."
        msgstr "حدّث Claude نفسه إلى {0} وأغلق {1}."
        """;
    private const string Russian = """
        msgid ""
        msgstr ""
        "Language: ru\n"
        "MIME-Version: 1.0\n"
        "Content-Type: text/plain; charset=UTF-8\n"
        "Content-Transfer-Encoding: 8bit\n"
        "Plural-Forms: nplurals=3; plural=(n%10==1 && n%100!=11 ? 0 : n%10>=2 && n%10<=4 && (n%100<12 || n%100>14) ? 1 : 2);\n"

        msgid "{0} and {1}"
        msgstr "{0} и {1}"

        msgid "{0} usage is low"
        msgstr "{0}: лимит почти исчерпан"

        msgid "{0}: {1} limit, {2}."
        msgstr "{0}: лимит «{1}», {2}."

        msgctxt "inside a sentence"
        msgid "{0} left"
        msgstr "осталось {0}"

        msgid "The {0} limit is still used up."
        msgstr "Лимит «{0}» всё ещё исчерпан."

        msgid "1 saved reset to use in ChatGPT."
        msgid_plural "{count} saved resets to use in ChatGPT."
        msgstr[0] "{count} сохранённый сброс для ChatGPT."
        msgstr[1] "{count} сохранённых сброса для ChatGPT."
        msgstr[2] "{count} сохранённых сбросов для ChatGPT."

        msgid "Have a look at 1 agent"
        msgid_plural "Have a look at {count} agents"
        msgstr[0] "Посмотрите {count} агента"
        msgstr[1] "Посмотрите {count} агентов"
        msgstr[2] "Посмотрите {count} агентов"

        msgid "{0} are open again."
        msgstr "Снова открыто: {0}."

        msgid "Refreshed {0} of 1 account."
        msgid_plural "Refreshed {0} of {count} accounts."
        msgstr[0] "Обновлено {0} из {count} аккаунта."
        msgstr[1] "Обновлено {0} из {count} аккаунтов."
        msgstr[2] "Обновлено {0} из {count} аккаунтов."

        msgid "This deletes {0} in {1}."
        msgstr "Будет удалено: {0} в {1}."

        msgctxt "what is deleted"
        msgid "1 conversation"
        msgid_plural "{count} conversations"
        msgstr[0] "{count} беседа"
        msgstr[1] "{count} беседы"
        msgstr[2] "{count} бесед"

        msgctxt "where"
        msgid "1 folder"
        msgid_plural "{count} folders"
        msgstr[0] "{count} папке"
        msgstr[1] "{count} папках"
        msgstr[2] "{count} папках"

        msgid "Shortened once, on {0} at {1}."
        msgid_plural "Shortened {count} times, last on {0} at {1}."
        msgstr[0] "Сокращено {count} раз, последний раз {0} в {1}."
        msgstr[1] "Сокращено {count} раза, последний раз {0} в {1}."
        msgstr[2] "Сокращено {count} раз, последний раз {0} в {1}."

        msgid "Working memory: about {0} of {1} tokens ({2})."
        msgstr "Рабочая память: токенов около {0} из {1} ({2})."

        msgid "Resets {0}"
        msgstr "Сброс {0}"

        msgid "tomorrow {0}"
        msgstr "завтра в {0}"

        msgid "_Make a picture…"
        msgstr "Создать _картинку…"

        msgid "Keep a copy of 1 that is deleted soon"
        msgid_plural "_Keep copies of {count} that are deleted soon"
        msgstr[0] "С_охранить копию {count}, которая скоро удалится"
        msgstr[1] "С_охранить копии {count}, которые скоро удалятся"
        msgstr[2] "С_охранить копии {count}, которые скоро удалятся"

        msgid "Zoom in{key}: larger text"
        msgstr "Крупнее{key}: текст больше"

        msgid "{0} or {1}"
        msgstr "{0} или {1}"

        msgid "Saved in {0}, {1} in all."
        msgstr "Сохранено в {0}, всего {1}."

        msgid "Tomorrow: {0}"
        msgid_plural "In {count} days: {0}"
        msgstr[0] "Через {count} день: {0}"
        msgstr[1] "Через {count} дня: {0}"
        msgstr[2] "Через {count} дней: {0}"

        msgid "1 plan renews"
        msgid_plural "{count} plans renew"
        msgstr[0] "{count} план продлевается"
        msgstr[1] "{count} плана продлеваются"
        msgstr[2] "{count} планов продлеваются"

        msgid "1 plan ends"
        msgid_plural "{count} plans end"
        msgstr[0] "{count} план заканчивается"
        msgstr[1] "{count} плана заканчиваются"
        msgstr[2] "{count} планов заканчиваются"

        msgid "Claude updated itself to {0} and closed {1}."
        msgstr "Claude обновился до {0} и закрыл: {1}."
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
        Phrase.Book = PhraseBook.Read(Po.Of("ar", ("{0}, {1} left", "قبل {0}, {1} بعد"), ("{0} is off", "OmniGraft {0}")));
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
        Phrase.Book = PhraseBook.Read(Po.Of("de", ("{0}, {1} left", "noch {0}, {1} da")));
        static string Left(string one) => Seen(Phrase.Of($"{one}, {7} left"), FlowDirection.LeftToRight);
        Assert.Equal(("noch abc, 7 da", "noch abc, 7 da", $"noch {Turned("عمل")}, 7 da"), (Left("abc\u200F"), Left("abc\u061C"), Left("عمل")));
        Assert.Equal($"noch C:\\{Turned("عمل")}\\{Turned("ملف")}, 7 da", Left("C:\\عمل\\ملف"));
        return Task.CompletedTask;
    });
}
