# Languages

For everybody who wants to translate OmniGraft, and for those who write its texts.

**A new language needs one file and no change to the code.** OmniGraft finds the file by itself, and offers the language under **Settings > Look** once nine tenths of it are translated. Until then, and for every text that is still missing, it shows English.
It reaches people with the next version.

**OmniGraft stays in English for now**, and no other language is ready. Arabic has a first draft of about 400 texts, among them the menu, **Settings > Look**, the shortcut keys and the names of limits. Nobody who grew up with it has read them.

## Translate

A language is one file, `src/OmniGraft.App/Languages/<code>.po`, such as `ar.po` or `pt-BR.po`, in [the format of gettext](https://www.gnu.org/software/gettext/manual/html_node/PO-Files.html). Many programs for translators open it, such as Poedit. It holds texts and nothing else, so it can't run anything.

To begin a language, copy `OmniGraft.pot` from the same folder and name it after the language. Set `Language` at its top to the code, and `Plural-Forms` to [the line for your language](https://docs.translatehouse.org/projects/localization-guide/en/latest/l10n/pluralforms.html).

```po
#. {0}: name
#: AccountsPage.xaml.cs
msgid "Move {0} up"
msgstr "{0} nach oben"

msgctxt "a screen"
msgid "right"
msgstr "rechts"

msgid "1 setting"
msgid_plural "{count} settings"
msgstr[0] "{count} Einstellung"
msgstr[1] "{count} Einstellungen"
```

- `msgid` is the English text, exactly as in the app, and `msgstr` is yours. Leave it empty for what you haven't translated. Don't take the entry out, as OmniGraft counts by them how much is done.
- `{0}` and `{1}` are parts that OmniGraft fills in. The lines with `#.` say by the names in the code what they are. Put them where your language wants them. Each has to be there.
- `msgctxt` says what is meant, where English has one word for two things.
- A text with a number has one form for each kind of number that your language has, in the order of `Plural-Forms`. The last one is needed. `{count}` is that number.
- A form may leave out `{count}`, and nothing else, where it is said of a single number only: “one setting” in German or Arabic, and “two settings” in Arabic. In Russian the first form is also for 21, and in French also for 0, so the number has to stay there.
- A `_` marks the letter that goes with Alt. The English texts in the file have none. Put one before a letter of your own, or leave it out. A name that a screen reader says uses the same text without it.
- Some texts are only words that people may type to find a setting, such as `mode colour color night`. A line with `#.` says so. Write the words that people use in your language. The English ones are found too.
- An entry marked `#, fuzzy` is a guess. It is shown in English until somebody has looked at it and taken the mark away.
- Names stay: Claude, ChatGPT, OmniGraft, Windows, and what is typed, such as `omnigraft`.

- The names of keys, marked “a key”, are what is printed on the keyboards of your language, such as `Strg` for `Ctrl` in German. Leave them empty if they are the same. Settings are saved with the English ones.

**What’s new** is a file of its own, `src/OmniGraft.App/Languages/News/<code>.md`: a copy of `CHANGELOG.md` with your words. The numbers of the versions and the order and number of the lines stay. It needn't be complete: a version that is missing, or has another number of lines than the English one, is shown in English. It doesn't count for how much of a language is done.

Try a file with made-up accounts, without touching your own. No build is needed:

```text
OmniGraft.exe --demo --language C:\path\to\de.po
```

A text with a mistake, such as a missing `{0}`, is left out and shown in English. The tests name it.

**Before a language is offered, somebody who grew up with it has to have read it.** No test can tell. Whoever looks at the pull request asks.

## The template

`OmniGraft.pot` has every text of the app and is made from the code. A test compares the two, so a change to an English text needs a new one:

```powershell
$env:OMNIGRAFT_WRITE_POT = 1; dotnet test tests/OmniGraft.AppTests --filter LanguageTemplateTests
```

Then add the file to the same change. Nobody has to touch the languages for it: a new or changed text is English there until it is translated. From time to time, a language file has to be brought up to date with the template, such as with **Update from POT file** in Poedit. A test fails once a language that is offered has fewer than 85 of 100 texts of the app.

## What stays English

- The `omnigraft` command with its help, as scripts read it, and the log.
- Files that are exported, and the names in settings files. The calendar file is the exception, as a person reads it in their calendar.
- What the services, their apps and Windows say. It is shown as it comes.
- The legal texts.
- The made-up conversations of the demo, as OmniGraft never translates a conversation.

## How it works

Every text goes through `Phrase` (`src/OmniGraft.Core/Phrases.cs`), with the English text as the key.

| In the code | For |
|---|---|
| `Phrase.Of("Settings")` | a text |
| `Phrase.Of($"Move {name} up")` | a sentence with parts. The key is `Move {0} up` |
| `Phrase.Count(n, $"1 setting", $"{Numbers.Count(n):count} settings")` | a number of things. The key is the second text, `{count} settings` |
| `Phrase.Of("right", "a screen")`, `Phrase.Count(n, …, …, "where")` | a text that has two meanings in English. The key is `right [a screen]` |
| `Phrase.Apart("72%")` | a figure or a path that stands alone, so that it isn't turned round from right to left |
| `Phrase.Bare(text)` | a text that leaves the window: the clipboard, a file, a command. It takes the hidden marks out |
| `Languages.InEnglish(() => …)` | a file that stays English although its words are those of the window, such as a saved conversation |
| `Phrase.Comma` | between the parts of a list |
| `Languages.Dress(this)` | everything written in the XAML of a window or a part, after `InitializeComponent()` |
| `local:Languages.About="a heading"` | an element in XAML whose text has two meanings. It holds for all texts of that element |
| `{local:Said 'Off'}`, `{local:Said Show, 'what is listed'}` | a text in a style, a template or a page's resources, which `Dress` doesn't reach |

Why this way:

- **English in place.** Resource files with names for each text would mean touching every line of XAML and most of the C#, and reading code would mean looking up names. Here XAML stays as it is, and C# gets one word around a text.
- **A new text is hard to forget.** One in XAML is translated without doing anything. One in C# is found by a test that reads the source, and by one that shows the area in a made-up language and looks for plain English. Others find the traps below.
- **Files that others know.** Translators have programs for `.po`, and the rule for its numbers stands in each file, so OmniGraft needs no list of languages.
- **No package.** The whole of it is three small files. English costs nothing: no file is read, and every text is used as it is.
- **The choice holds from the next start.** Changing it at once would mean making every open window anew, with all that was typed in it. It is chosen in the window only, and each PC keeps its own: it doesn't go along with the settings for several PCs, as a PC can belong to somebody else.

Rules for texts in C#:

- Write whole sentences. Never put one together from pieces, as other languages have another order of words.
- `Phrase.Of` takes one text, one sentence with parts, or a condition that chooses between plain texts: `a ? "On" : "Off"`. Anything else, such as `"Moved " + name`, a variable, or a condition with a part in it, would be looked up as another text each time. A test names each such call, in every file.
- In a number of things, mark the number: `{Numbers.Count(n):count}` in the app, or `{n:count}` in the core. Where only the verb changes, as in “{names} are open again”, the sentence has no number.
- Two numbers of things in one sentence: a sentence with two `Phrase.Count` in it, each with its meaning, as many languages have another ending there: `$"This deletes {Phrase.Count(…, "what is deleted")} in {Phrase.Count(…, "where")}."`
- A shortened number, such as 1.2M tokens, is no number of things. Use `Phrase.Of`, and the language takes the one form that fits.
- Two whole sentences may follow each other with a space.
- Where English has one word and another language needs two, say which is meant. “{0} left” was both “72% left” and “what is left of the weekly limit”.
- A part must not be a `const` text, as C# then makes one plain text of the sentence, which no file knows.
- A list that is made once and kept (`{ get; } =`) keeps the language of that moment. Use `=>`.
- Never compare, cut or search a text that is shown. The code finds a setting by `FoundSetting.Key`, which is its English name. A test finds those that do.
- Don't make a text or its first letter small or large to put it into another. Ask for the text with its meaning, as `Wording.Within` does with “{0} left [inside a sentence]”. The same test finds those.
- A control of our own that takes a text in a plain property gets it after its own `Dress`. It translates it itself, as `UsageKeyBox` does. The test names every property with words that it doesn't know.
- One English word in two kinds of places, such as “Restore” over a card and on a button, is named by a test, so that somebody decides whether it is one text or two.

**Numbers, dates and the clock** go through `Numbers`, `Wording` and `ClockTime` as before, and follow Windows or what was chosen under **Settings > Look**. Only the names of days and months come from the language.

## From right to left

The window turns round as a whole: menu, buttons, lists, switches, and the bars of limits, which fill from the right.

These stay from left to right:

- Charts of time, the time line of resets, the calendar of activity and the columns by day. Time goes from left to right in all of them, so that they look the same in a shared picture and in every guide. Their titles turn.
- The rings, which fill as a clock goes round.
- Paths, commands, code, keys, colour codes, model names and figures. As a part of a sentence in `Phrase` they are kept in order by themselves. Alone, a text needs `Phrase.Apart`, and a box or a list `FlowDirection`.
- Pictures of letters. A picture that points somewhere, such as an arrow back, calls `Languages.TurnPicture`.

No part changes how the rest of a sentence reads. Two invisible marks on each side of it (U+200F and U+200E) keep it apart, also from a number or a second name beside it. Signs in a name that would turn what follows, such as U+202E, are taken out.
WPF knows only these two marks. It ignores the newer signs that Unicode has for whole passages (U+202A to U+202E, U+2066 to U+2069), so they are no help here.
Therefore a path that has Arabic folders in it, inside an Arabic sentence, shows its folders from right to left, each of them whole. Alone, in a text with `FlowDirection="LeftToRight"`, it needs a mark behind each separator to stand as in Explorer.
In a language from left to right, an Arabic name is kept apart in the same way. English itself stays as it is.

Two languages are made up, for tests and pictures only. `--view usage-settings+languagelong` makes every text longer and puts accents on it, and `languageright` writes it in Hebrew letters from right to left. What is still plain English in them isn't translated yet. `+languages` shows the choice of language, which is hidden otherwise.

Known, and to be solved with their areas: a price, a percentage or “5-hour” that stands alone or in a text that isn't translated yet is turned round, as long as it doesn't go through `Phrase.Apart`; a box with a coloured square cuts a long choice without dots, and pictures with a direction, such as that of **Export…**, don't turn yet.

## Every text can be translated

All areas of the app go through `Phrase`, `Dress` or `Said`. The files that are done stand in `tests/OmniGraft.AppTests/Areas`, by their names, and a test lists each text in them that nobody could translate. Add a new file of the app there in the change that makes it.
A line `no: Glyph` names a word in the code that nobody sees.

25 of the most awkward texts were tried in Arabic and Russian in December 2026 (`LanguageTrialTests`): notifications, menus, a tip with a key, lists of names, two numbers in one sentence. All of them can be said this way.
