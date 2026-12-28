# Languages

For everybody who wants to translate OmniGraft, and for those who write its texts.

**Nobody can choose a language yet.** The way to translate is there, and one part of the app is done as a proof: the menu of places, and **Settings > Look**, in Arabic. **Settings > Backup and reset > Several PCs**, **Add account > Use a folder you have**, **Continue in another app** and the window with the files of a conversation can be translated too, and nobody has yet. A text that was added since can still be English there.
A half-translated app isn't released, so the choice stays hidden until enough is done.

**The Arabic words haven't been read by a native speaker.** They are a draft, and `readByNative` in the file says so.

## Translate

A language is one file, `src/OmniGraft.App/Languages/<code>.json`, such as `ar.json` or `pt-BR.json`. It holds texts and nothing else, so it can't run anything.

```json
{
  "language": "Deutsch",
  "code": "de",
  "rightToLeft": false,
  "readByNative": false,
  "texts": {
    "Settings": "Einstellungen",
    "Move {0} up": "{0} nach oben",
    "right [a screen]": "rechts",
    "{count} settings": { "one": "{count} Einstellung", "other": "{count} Einstellungen" }
  },
  "unread": []
}
```

- `language` is the name that the language has in itself. `code` is the short name that Windows uses.
- On the left is the English text, exactly as in the app. It is the key. On the right is yours. A text that is missing is shown in English.
- `{0}` and `{1}` are parts that OmniGraft fills in, such as a name or a number, and `{key}` is the shortcut key in a tip. Put them where your language wants them. Each has to be there.
- Words in square brackets at the end, as in `right [a screen]`, say what is meant. Leave them out on the right.
- A text with a number has one form for each kind of number: `zero`, `one`, `two`, `few`, `many` and `other`, [as Unicode has them](https://www.unicode.org/cldr/charts/latest/supplemental/language_plural_rules.html). `other` is needed, and so are those your language uses. `{count}` is that number.
- A form may leave out `{count}`, and nothing else, where it is said of a single number only: “one setting” in German or Arabic, and “two settings” in Arabic. In Russian `one` is also 21, and in French also 0, so the number has to stay there.
- `readByNative` says that somebody who grew up with the language has read all of it. `unread` lists, by their English, the texts that were added since and that nobody like that has read yet.
- A `_` marks the letter that goes with Alt. The keys have none. Put one before a letter of your own, or leave it out. A name that a screen reader says uses the same text without it.
- The texts that are only words, such as `mode colour color night`, are what people may type to find a setting. Write the words that people use in your language. The English ones are found too.
- Names stay: Claude, ChatGPT, OmniGraft, Windows, the keys such as Ctrl, and what is typed, such as `omnigraft`.

Try a file with made-up accounts, without touching your own. No build is needed:

```text
OmniGraft.exe --demo --language C:\path\to\de.json
```

A text with a mistake, such as a missing `{0}`, is left out and shown in English. The tests name it.

## What stays English

- The `omnigraft` command with its help, as scripts read it, and the log.
- Files that are exported, and the names in settings files. The calendar file is the exception, as a person reads it in their calendar.
- What the services, their apps and Windows say. It is shown as it comes.
- The legal texts and the changelog.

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
| `Phrase.Comma` | between the parts of a list |
| `Languages.Dress(this)` | everything written in the XAML of a window or a part, after `InitializeComponent()` |
| `local:Languages.About="a heading"` | an element in XAML whose text has two meanings. It holds for all texts of that element |
| `{local:Said 'Off'}`, `{local:Said Show, 'what is listed'}` | a text in a style, a template or a page's resources, which `Dress` doesn't reach |

Why this way:

- **English in place.** Resource files with names for each text would mean touching every line of XAML and most of the C#, and reading code would mean looking up names. Here XAML stays as it is, and C# gets one word around a text.
- **A new text is hard to forget.** One in XAML is translated without doing anything. One in C# is found by a test that reads the source, and by one that shows the area in a made-up language and looks for plain English. Others find the traps below.
- **No package.** The whole of it is two small files. English costs nothing: no file is read, and every text is used as it is.
- **The choice holds from the next start.** Changing it at once would mean making every open window anew, with all that was typed in it.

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
- Never compare, cut or search a text that is shown. The code finds a setting by `FoundSetting.Key`, which is its English name. A test finds those that do. Those in areas that aren't translated yet are listed in it (`CutLater`), to be mended with their areas.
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

Known, and to be solved with their areas: a price, a percentage or “5-hour” that stands alone or in a text that isn't translated yet is turned round, as long as it doesn't go through `Phrase.Apart`; the time of a reset is cut off in the list of accounts when texts are two fifths longer, a box with a coloured square cuts a long choice without dots, and pictures with a direction, such as that of **Export…**, don't turn yet.

## What there is to translate

Counted in version 0.7.37, by a script that takes two words or more between quotes, or one with a capital letter, as a text. Some of them are never shown, so the real numbers are a little lower.

| Where | Texts | Of these |
|---|---|---|
| XAML | 1,344 | 1,146 different, 35 in templates and styles, 7 texts made of several parts |
| C# of the app | 3,280 | 544 sentences with parts |
| C# of the core | 1,300 | 265 sentences with parts. Errors, health check, names of settings |
| The command | 312 | stays English |

Also in the C# code, by what they look like:

- About 150 places that choose between one and several, such as `count == 1 ?` or an added “s”.
- About 450 places that join texts with `+`. Most join whole sentences. Those that make one sentence have to be written anew. Among them are “ as of 10:02” behind a figure, “{0} limit resets” and “used up until” in the calendar of resets, “{0} or {1}” in lists of apps, and the sentences about what Kimi and Grok don’t count.
- About 120 dates and times and 170 numbers, nearly all through `Wording`, `Numbers` and `ClockTime` already.
- Names of choices in the code that are shown as they are, such as `Accent.Blue`. The count misses these.

## Areas

Each area is done on its own: put its texts through `Phrase`, and add its files to `Areas` in `LanguagesTests`. The test then lists what each language file doesn't have yet. That fails only for a language that people can choose. In the others the text is English until somebody translates it, so nobody needs to know Arabic to change an English text. A text that is no longer in the app has to leave every file.

25 of the most awkward texts of areas 1 to 9 were tried in Arabic and Russian in December 2026 (`LanguageTrialTests`): notifications, menus, a tip with a key, lists of names, two numbers in one sentence. All of them can be said this way, once they are written as whole sentences.

| Order | Area | Texts, about | Can be done beside |
|---|---|---|---|
| done | Menu of places, Settings > Look | 390 | |
| done, English only | Settings > Backup and reset > Several PCs | 130 | |
| done, English only | Continue in another app, in an open conversation | 40 | |
| 1 | Shared: `MainModel.cs`, names of settings, messages, common errors of the core, why no reset is known | 450 | nothing, as all others use it |
| 2 | Accounts, with sign-in, adding, importing and several at once | 910 | 3 to 6 |
| 3 | By the clock: panel, icon, mini window, rings | 90 | 2, 4 to 6 |
| 4 | Limits and notifications, with their settings | 290 | 2, 3, 5, 6 |
| 5 | Usage and cost, with the calendar of resets | 470 | 2 to 4, 6 |
| 6 | Subscriptions, keyboard shortcuts, search with Ctrl+K | 260 | 2 to 5 |
| 7 | Settings: updates, internet, commands | 550 | 8 to 11 |
| 8 | Storage, the rest of backup and reset | 650 | 7, 9 to 11 |
| 9 | Conversations | 700 | 7, 8, 10, 11 |
| 10 | Agents, with their settings | 500 | 7 to 9, 11 |
| 11 | Dictation, help pages, health check | 470 | 7 to 10 |

After 1 to 6, all that people see every day is translated. That is the earliest point for a first language, once somebody who grew up with it has read it. A test refuses one without `readByNative`. Its code then goes into `Languages.Ready`, and the choice appears in **Settings > Look**. The setting then also belongs in `SettingTable`, for `omnigraft settings`, and somebody decides in `SyncGroups` whether it goes along to other PCs. Until then it never does.
Areas side by side meet only in the language files, `SettingsPage.xaml` and the list in the test.
