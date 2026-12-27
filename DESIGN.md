# How OmniGraft looks, and where things go

The rules for every window and every new feature. [docs/design.md](docs/design.md) explains how the app works inside.

## Every feature has a place

Decide the place before building. A feature without a fitting group gets a new group, never a loose button.

| Place | What belongs there |
|---|---|
| **Accounts** | The accounts, what they have left, opening them |
| **Usage and cost** | What was used and what it costs: tokens, prices, budget, past limits |
| **Conversations** | Past conversations: find, read, keep, copy, export |
| **Agents** | Sessions that are open now, and answering them |
| **Subscriptions** | The person's own list of plans and payments |
| **Settings** | Choices that are made once, in categories. **Storage** there shows what takes the space and frees it, as Windows' own settings do. **Backup and reset** beside it saves the choices and the list of accounts, puts them back, and starts again: harmless things first, erasing everything last. **Help and about** is the last category: the health check, the log, reporting a problem, the version, the source, the licence and credits |
| **Mini window** | A few limits that stay on screen beside other programs, in one of two forms: a small window, or rings at the edge of the screen. Nothing to do there but choose them |

- **Something to do with one account** goes in the list in `AccountsPage.MakeActions`, with a group: Open, Limits, Account, Arrange or Remove. It is then in the menu and in the details pane by itself.
- **Something to do with several accounts** goes in the list in `AccountsPage.StartSeveral`, in the same groups and with the same words as for one, and only when it makes sense for many. `SeveralWork` does it, one account after another.
- **A choice for one account** goes in a dialog of its own from that list, such as **Terminal options…** (how a terminal that OmniGraft opens starts) or **Short command and project folders…** (how the account is reached from the person's own terminals). Advice there has to work as it is written: while terminals don't find `omnigraft`, the card says so and offers the way. The line for Tab in Settings says it too, and names that card. What holds for all accounts goes in Settings. Each names the other place.
- **A choice** goes in one category of Settings, on a line with a name, a short explanation and its control on the right.
- **Notifications in Settings** are grouped by the question a person has: about limits, which apps, when they come, how they look and sound, past notifications, more. A new choice goes in one of these, and what is changed most often comes first. The name of a line says all by itself, as the search shows it without its neighbours.
- **How everything looks** is chosen in Settings, Look, in this order: what counts everywhere (**Theme and colours**, **Size and time**), what is outside the window (**By the clock**, **Mini window**), and what the window has (**Accounts**, **Apps in the list**, **Pages in the menu**). A new choice goes in one of these groups. One that counts everywhere shows at once in every window, also in an answer that was given before (keep a text with a time as a `Func<string>`), and an example beside it shows what it does. The example is made by the same code as the real thing, with the person’s other choices, such as what counts as low.
- **A note below a card** has one or two sentences: what a person needs to choose. The rest goes in `docs/how-it-works.md`.
- **A setting is found by its words.** The search reads the settings page itself, so every choice stands in a `SettingLine`. What people may call it, and the line doesn't say, goes in `Words`.
- **The palette** (Ctrl+K) has the pages, the settings, the accounts and what can be done with them, under the names of the buttons. An action of an account is in it by itself, one of the whole app is added in `PaletteLines.Commands`. What ends the app asks first and comes after everything that fits as well (`IsLast`). It is only a second way: nothing is found there alone. While names are hidden it has the other names, and a real name, a tag or the name of a folder finds nothing, as a line that comes for it would confirm it. Hiding closes it and showing writes it anew, and Ctrl+Shift+H works in it too.
- **Help** goes under Settings, Help and about, and not in the menu. The health check comes first there, then the log and the report. A new check is one more in `HealthCheck`, so that the window and `omnigraft doctor` say the same. What a person is about to share is shown to them whole first, in the dialog that shares it.
- **A new page** needs a question of its own that people ask often. Otherwise it is a tab, a card or a dialog of an existing page.
- **The menu** has the pages the person wants, in their order. `MenuPages` alone says which those are, for the menu, its numbers, the palette and Settings. Hidden and off are two things: a hidden page is only out of the menu, one whose feature is off (**Show conversations**) is nowhere. Accounts and Settings always stay. Whatever leads to a page, such as the palette, a link or a notification, opens a hidden one too. It then stands last in the menu, below a line and without a number, until it is left. So never ask the menu whether a page exists.
- **A page can be in a window of its own** (`OutWindow`): from its line in the menu, with Ctrl+Enter there, or from the palette. The page itself moves, so it is in one place only and nothing is read twice; what it reads first goes in `AppPage.OnceLoaded`. The main window then has `OutPage` at its place, which says so and leads there or brings the page back, and its line in the menu has a small mark. A click in the menu shows that, and everything that goes to a page (Enter, its key, the palette, a link, a notification) goes to its window. Closing the window brings the page back, with the keyboard on it when that stood on the stand-in; Escape doesn't close it, as it isn't a dialog. Keys that belong to the page work there, and what the main window has brings that one to the front (`FoundLine.IsAnywhere` for what needs no window). It stays when the main window is hidden, ends with OmniGraft, and is there again once the main window is shown the next time. Accounts and Settings stay in the main window (`MenuPages.CanGoOut`), as most else leads to them.
- **One rule each for our windows.** Whether a window of OmniGraft is in use (the main one, that of a page, or a dialog of either) is asked only of `MainWindow.IsInUse`. A window comes to the front only through `MainWindow.Bring` and `WindowFamily.BringForward`: an open dialog always comes before the window that it blocks, whatever led there, and a notification shows its page once the dialog is closed (`ShowPage`).
- **A message of the app** (`MessageStrip`) stands in the main window, and also above a page in its own window when a click has led there, the person is using that window, or no other can be seen. It is read out once, in that window, and one Dismiss is enough for both. It is a notification only when no window shows it.
- **A screen** has the same name wherever one is chosen (`EdgePlace.Choices`): the main screen, else its number, its side seen from the main one, and its size, short enough to be read whole in the box. A chosen screen that is away stays in the list and in the settings, and what belongs there opens on one that is there. One that has become the main screen is still a choice of its own beside “The main screen”. Where the window opens is in Settings, Windows and updates, **Window and icon**, first, and the line is only there with a second screen or a choice. The window of a page opens where it was itself, as the person put it beside something.
- **The menu of the icon by the clock** also has what the person wants, in their order (`TrayMenu`). A new item is a `TrayItem`, put where it belongs in the original order; people with an order of their own find it after the one it follows there. **Show OmniGraft** and **Quit** always stay. Something can only be hidden when the window has it too, and its line in the dialog then says where. What can’t wait comes whatever is hidden: **Restart to update**, an account list that can’t be read, and cancel and copy for dictation. A text that sends people to this menu asks `TrayMenu.Has` first. A line stands on either side of the accounts, and `Tray.Fill` leaves it out at an end or beside another.
- **A dialog** is for one task that is finished and closed. Never for looking something up often.
- **Past notifications** are a dialog from Settings > Notifications and the palette, not a page: people look back when they missed something, and choosing one closes the dialog and leads on. One that leads nowhere says so in its own row, and what is being read stays in place when another one comes.
- **What a notification left out** while details are hidden is shown after the click in the strip at the top, over the page it is about and in that page's window: everything since the last such click, newest first, a line for each with its time. The strip never grows beyond about ten lines and scrolls instead. A problem that stands there stays above the news. Each line is written when it is shown, so it follows the names when they are hidden or shown. It is news and not the result of an action.
- **All about an update of OmniGraft** stands below the menu, or below the page where the menu shows only pictures: what is going on, one button for the next step (check, cancel the download, install), and the quieter choices as links beside it (**Skip this version**, **Offer it again**). The buttons take each other's place, so a press within a second after a change does nothing, however it is made, and a held key presses only the first. The keyboard goes along, but never to the button that installs and restarts: then it goes to the text, one Tab before. A press installs only the version that stood there: if another one is out by then, it is offered first. How often to look is in Settings.
- **What came of an update of Claude** stands in the group of Claude, and over the list while that is hidden, with the same buttons (`ClaudeUpdateNote`).
- **The bar over other apps** is only for something the person does in another app at that moment, such as dictation. News belongs in a notification.

## What stands where

- The page title is at the top left. What is done with the whole page is at the top right, with at most one button in the accent colour.
- Above the list of accounts stands one quiet line with at most two statements over all apps: which account has most left, and which runs out first (`Strip.cs`). Each is a button that shows the account. It uses only figures of now, so one that would say “As of” takes no part. Joined entries count once, and it is gone when it has nothing to say or a search or filter is on. While it says which has most left, no row has the label “Most left”. Without it the rows have the label again. The panel by the clock has no such line and always has the label.
- A row shows only what helps to choose: name, state, figures, and the one thing done most often. All else is in the details beside it.
- Several accounts are chosen with boxes on the rows, which show only after **Choose several** in the header, Ctrl or Shift. The details pane then says how many there are and what can be done with them (`SeveralPane`). A line that doesn't fit all of them says with how many it is done (“1 of 2”), and one that fits none isn't there. With nothing chosen, all open accounts can be closed or restarted there, also those of hidden apps, as the question names them. Only accounts in sight are chosen: what a search or filter leaves out loses its tick. Where the pane has no room beside the list, a bar below the list says how many there are, and **Actions** opens the pane, so that each tick doesn't cover the list. The bar has one line for the answer, the pane the reasons. Copying either gives the whole answer, and it stays the newest message when the names or the width change. Where both are in sight, only the one in the pane is a message for Ctrl+Shift+C. A sentence of ours in the row of an account goes through `AccountRow.SayOpened`, or it could be replaced while names are hidden, as an account can be called like a word in it.
- In the header of Accounts, **Add account** becomes a plus where its words would be cut off. Its name stays in the tooltip and for a screen reader.
- What goes on with several accounts keeps those it began with, whatever is chosen meanwhile, and nothing else can be started until it is done. The answer stands in the group of its button, counts what was done, and names each account that failed with the reason. It goes when the choice changes. It is read out once, not for each account. If the page isn't in sight at the end, the message above the pages says it. One account that is closed or restarted from its menu or details has the answer in its row, from “Looking for agents at work…” on. Only when that failed and the row has left the list, the message above the pages says it.
- What changes how a figure must be read, such as that it is old or another person's, stays with the figure.
- Limits that several entries share say so beside the figures, in every view, so that nobody adds them up. Entries are joined only when that is certain. What can't be told is said in the details, and in any sum it could make wrong. All of them show the newest reading of any one.
- A search or filter changes only the main window: `ListedAt`, `Limits` and `Badge` are for it. The tray icon, panel, mini window and notifications go by `StandsAt` and the `Panel…` texts.
- The panel by the clock is grouped by app, by tag or not at all (`PanelGroups`). An account stands there once, by its first tag, as figures that stand twice could be added up. Where no heading names the app, each account does. A group by tag has no coloured square, as that stands for an app. Compact leaves out the limits that aren’t the tightest or pinned one, and says them under the mouse and to a screen reader: at the button, or at the limit itself where there is no button to go to (`PanelLimit`). It never leaves out a low or used-up limit, which has its name and reset, also one for a single kind of work, that figures are old, or a problem.
- The result of an action stands beside its control, not in a strip at the top.
- What a check finds is grouped by what it asks of the person: **Needs you**, then **Worth knowing**, and what is fine folded into one line. A finding says what is wrong, what it means and one next step. When the place that its button opens doesn't make it clear, or no button can lead there, the card also says in plain text what to do. What is normal, such as an app that isn't installed, is no alarm.
- What a choice leads to, such as the whole command, stands right below it and changes as the person types. A warning about it stands between the two, with the caution sign. A reason why it can't be saved has no sign.
- Before something outside OmniGraft is changed for good, such as the person's PATH, the question stands where it is needed and names exactly what is added. It has a button of its own, never the one that saves something else. The focus never moves to that button by itself, a held key never presses it, and once a button means something else, the focus goes to the message about what it did.
- A secret is typed into a password box and never shown again: only its name and **Value hidden**.
- An account has tags, and no group beside them, as two names for the same thing would have to be told apart. They stand on one line, as many as fit and then “+2” (`TagChips`). The details name them all, and **Show** narrows the list to one.
- While names are hidden, `HiddenNames` gives every name that is shown: “Claude 2”, the number on the square, no tags, notes or emails. A sentence of ours asks there for the name when it is written (`Name`, `WithApp`, `FullName`) and is never searched for names afterwards. What comes from elsewhere goes through the one that fits: `Own` for a few words a person wrote, `Folder` for a path, `Said` for a message, with another wording for when a name may be left in it. `HiddenNamesTests` walks through every page with names that are hard to find. What is saved, sent or run keeps `RealName`. A dialog whose purpose is the real name, a tag, a folder or a command asks first (`MayShowReal`), and so does a question that removes something for good, which then has the real name. Such a dialog keeps the word, folder or note it is about, also in its answers, but another account has its neutral name there. A short command such as `claude-work` counts as a name wherever it is said, also when the name isn’t in it. A folder that a removed account left is “folder 1 of a removed Claude account”, and keeps that number. A text that stays on screen, or is written after slow work, is kept as the accounts it is about or as what writes it, never as the words (`Say` with a function). An account is found by its key, as two apps can each have a “work”, and one can have had the name of another before. The way back stands in the header of Accounts, only while they are hidden, and is a picture without words where it is narrow.
- When names are hidden or shown, a page writes itself anew in place (`AppPage.NamesChanged`): the choice, the tab and the keyboard stay, and what was typed to search is put aside until they are shown, or cleared in Settings. A tag that is to come back at the start is put aside as well and stays in `settings.json`. Each is only given up for another choice in its own place. Hiding never loses work: an export with its password and a sign-in in the browser write their names anew and go on (`IWritesNames`). So does a window without names, such as the report about a problem and the list of OmniGraft’s own files. Any other window closes, and saves what it saves when it is closed. One that holds something typed or is at work refuses that, and is covered with one sentence, **Show it anyway** and **Close**, until names are shown (`Covered`). Every question box closes (`QuestionBox`), which counts as “No”.
- A list in the person's own order can be dragged, and always has Alt+Up and Alt+Down and two lines in the menu for the same. The handle shows under the mouse. The dragged row fades, and a line in the accent colour shows where it lands: across a list, upright between cards. The line only shows where it can be seen, no line means it stays, and letting go after Escape does nothing. A swipe always scrolls. While the list is sorted by something else, there is no handle, and a sentence beside the choice says why. The menu of pages works the same way, without a handle, as it has no room for one when it shows only pictures: its card in Settings says that it can be dragged. There a page opens when the button is let go, so that a drag never opens one.
- What would disturb other work on the page turns the other buttons off, and the page says what they wait for (“Waits until the space is measured.”). Afterwards the keyboard is back at the button that was pressed, or at the next one if that is gone.
- Things that can't be undone come last in their group, and ask first. The question names what goes, how much it is and what stays, begins at Cancel, and the button says what it does ("Delete 1.4 GB"). Only for erasing everything a word has to be typed as well.
- Two levels of boxes at most: page, then card. Inside a card, lines and space separate things.

## The bar over other apps

- One at a time, at the bottom middle of the main screen, 380 to 460 wide before the text size counts. It is there only while something goes on or has to be read.
- It never takes the keyboard, not even when it is clicked. So what it is needed for, such as cancel and copy, is also in the menu of the icon by the clock, and a screen reader is told what it says.
- From left to right: a picture for the state, the state in a word or a short sentence, one button. Only the microphone being on gets the full disc in the accent colour.
- A message goes away by itself after 8 seconds. What would be lost with it, such as words that couldn't be typed, stays until the person copies or closes it.
- What takes longer than usual says so, says what happens next, and can be cancelled. Escape is taken from other apps only for as long as is usual.

## The rings at the edge

- They are the mini window in another form, never beside it: one switch, one choice of limits, one line in the menu. What both need goes in `MiniLimits`, and a third form would be another value of `MiniForm`.
- One ring for each account, 40 wide, in the order of the list. In it stands the square of the account, and below it the figure. A line parts one app from the next. The ring is the lowest of the limits that the mini window shows.
- A state is told by its form and a sign, and colour only adds to that, as amber and red look alike to many people:

| State | Ring | Below it |
|---|---|---|
| Figures of now | A thick arc in the colour of a limit with enough left, or amber | The figure |
| Low | A thick red arc | The caution sign and the figure, semi-bold |
| Used up | Empty, or full where used is shown | “Used up”, semi-bold |
| Old, whenever the list says “As of” | A thin grey arc | A clock and the figure, grey |
| Unknown | A dashed circle without an arc | “?”, and the details say why |

- Only nothing looks empty and only everything looks full, as with the icons by the clock. The figure keeps to that too: “<1%” or “>99%”, by the one rule in `Wording.Figure`. Unlike there, an old figure keeps its arc, because there is room to say that it is old.
- Details open beside a ring after the mouse has rested on it, or with the keyboard: the name, how old the figures are, every limit with its reset, and which entries share them. They have no mark for even use. They stay open while the mouse goes to them and while figures change, and go with their ring when the list scrolls. When they are higher than the screen, they scroll, with a bar at the side, by the wheel or with Page Up and Page Down. The note in them is a message that can be copied, and they stay while its menu is open (`Messages.MenuIsOpen`).
- It takes no more room than it needs: in the middle of the edge, beside the taskbar. It can slide away to a handle of 12 by 72, and is gone while a program fills that screen. What doesn't fit is counted (“+5”), with the caution sign if one of those is low or used up.
- It never takes the keyboard by itself, not even when it is clicked. **Go to the rings** in the palette and, with **Mini window**, in the menu of the icon by the clock (always, while the palette has no key) gives it the keyboard, and Escape gives it back.

## The icons by the clock

- One icon at first, and at most four. Several each have a letter of their own, the first of the person’s own initials where that is free, which the words under the mouse explain. While names are hidden, an icon has the number of its account, and a letter of its app where that number is taken or there is none. It never has the number of another account.
- A bar has an outline and a ring a thin circle for the whole, so that the part is seen without its colour. Red only adds to that.
- Only nothing looks empty and only everything looks full. Without a figure of now there is no bar or ring at all.
- They are drawn for 16, 20, 24 and 32 pixels, on the colour of the taskbar, which has a light and a dark of its own.

## Sizes

- Space: 4, 8, 12, 16, 24. Pages have 24 at the sides, cards 16 inside, groups 24 between them.
- Text: page title 24, the figures a page is about 24, group heading 16, everything else 14, quiet text 12. All but quiet text and body are semi-bold. No capitals for labels.
- Styles are in `Styles.xaml`: `PageHeader`, `PageTitle`, `GroupHeading`, `Figure`, `PaneHeading`, `Quiet`, `Glyph`, `AppTile`, `ListButton`, `PlainBar`, `UsageBar`. Use them, and those below, before making a new one.
- `TextSize.Scale` is the only size to multiply with: the text size of Windows times the zoom, never above 225 %. A window that stays open calls `TextSize.Follow`, or `GrowingWindow.Follow` when it has a least size, so that it stays on its own screen. A dialog reads it once, and `OpenDialogs` carries a change to those that are open, by their `Root`, from the sizes they had without a zoom. A size that is saved is saved without the zoom.
- What stands at the right of a `SettingLine` is never wider than the line. Several controls there go in a `WrapPanel`.
- A time is written with `Wording` or `ClockTime.Text`, never with a format of its own, so that it follows the chosen clock. A page that keeps such a text writes it again in `TimesChanged`.
- Every page works from 360 to 1600 wide, before the text size counts, and with text at 225 %. Below 760 the menu shows only pictures.

## Shared styles by subject

A page takes one of these files. Some names, such as `Card`, `AppDot`, `Switch` and `Choice`, stand for something else in another file, so don't join two that share a name.

| File | Style or control | When to use it |
|---|---|---|
| `Styles.xaml` | `AppBar` | A share compared with other lines, in the colour of its app, or in the accent colour without one |
| `Ring.cs` | `Ring` | A share of one whole as a circle. `ArcThickness` is for a figure that is old, `IsDashed` for one that isn’t known |
| `Styles.xaml`, `MarkKey.cs` | `MarkKey` | What the mark on the bars below it is. Put it in a `ContentControl`; without one, nothing is shown |
| `SettingStyles.xaml`, `SettingLine.cs` | `SettingCategory`, `SettingCard` | A subject of Settings, and a group of choices in it. The card has a heading and can have a note |
| | `SettingLine` | One choice: a name with its key, a short note, and the control on the right. `Below` is for what needs the full width |
| `OrderBox.xaml` | `OrderBox` | What a menu has: each thing with two arrows and a switch, or the reason why it has none, and **Put back** for the original order. The pages (`PagesBox`) and the menu by the clock (`TrayMenuBox`) are made of it, and `OwnOrder` keeps the order of both |
| | `Switch` (a check box) | A choice that is on or off and counts at once. It also says On or Off |
| | `Choice` | One of a few values, on a settings line. `TokensPage.xaml` has one of its own for its filters |
| `AccountMark.cs` | `AccountMark` | The square of an account, wherever one is shown |
| | `ColourStripe` | One of the colours of accounts, beside its name in a choice |
| `Finding.xaml`, `Finding.cs` | `FoundList`, `FindList` | What fits the words in a box above it: a name, its place, and why it fits when neither says so: the choice, sentence, button or tag with the word, or the other word itself. The keyboard stays in the box, the arrows choose, and Enter goes there when it is let go. A screen reader always hears the chosen line |
| `Messages.cs` | `Messages.IsMessage` | A message can be copied by a right click and with its key (`KeyAction.CopyMessage`). A text with `AutomationProperties.LiveSetting` is one by itself. Read a new one out with `MainWindow.Announce` and nothing else, as that also makes it the newest for the key, or set `Messages.Announces` on a text that changes by a binding. That raises nothing while the text is off screen: a notification says it then, so nothing is heard twice. Mark other errors with it, such as a note in a row, and they become the newest when they change, without being read out. For the note of a `SettingLine` there is `NoteIsMessage`. Look-ups nobody asked for announce only a problem. Something written in two texts, such as a title and what is under it, sets `Messages.Copies` on both and `IsMessage` on the first, so that it is copied as a whole. A list that writes its rows anew gives the answer in a row its age back with `Messages.GiveAge`. Its menu closes by itself when the person clicks or goes on in another program, as windows that never take the keyboard aren’t told of that. What stands in a popup that is open over a window counts as in that window. Never add a copy button for a message. Hiding or showing names goes through `Messages.Rewrite`: what it changes keeps its age and isn’t read out again. What is copied goes through `HiddenNames.Copied` last, whatever stands on screen |
| `CachesDialog.xaml` | `CachesDialog` | The question before files are deleted: what goes, its size, and what is lost with it, each with a box. It starts at Cancel. Its title and text come from a `DeleteQuestion`. A line with `IsOnlyShown` has no box and stands below, under **These stay**, so that a page needs only one line and one button for a long list of small things |
| `TagChips.cs` | `TagChips` | The person's own tags, on one line |
| `SeveralPane.xaml` | `SeveralPane` | What can be done with the accounts chosen in the list, with the answers |
| `Cards.xaml` | `Card` | A group in a dialog, in the panel near the clock or under Subscriptions |
| | `CardRow`, `CardRowLine` | A list whose rows look like one card together |
| | `AppDot` | A small square in the colour of the app, beside its name |
| `UsageStyles.xaml` | `Tabs`, `Tab` | Parts of one page that answer different questions |
| | `Switch` (a list) | The same thing seen in one of a few ways, such as by account or by model |
| | `Card`, `Row` | A part of a tab, and a line in it |
| | `FigurePart` | A big figure (`Figure`) with its name. At most four in a row |
| | `AppDot`, `BudgetBar` | The app in a legend or list, and what is used of the budget |
| | `PlanBar` (`PlanBar.cs`) | A value compared with a mark at 100 %, in the colour of the app. A bar beyond the scale ends in an arrow |
| | `Nothing`, `NothingTitle`, `NothingHint` | A page or tab without content: what is missing, and what to do |
| `Talks.xaml` | `TalkItem`, `TalkHeading`, `TalkTile` | A long list of conversations or sessions, in groups that look like cards |
| | `ButtonWord` | The word on a button in the accent colour, or beside a picture, so that its key works and it fades when the button is off |
| | `MenuArrow` | The arrow on a button that opens a menu |

## Colours

- Windows' own Fluent colours, by name (`DynamicResource`), so that light, dark and high contrast follow the person. No fixed colour in XAML.
- The person can choose one of four accent colours (`AccentColours`) instead of that of Windows. Each has its own shades for light and dark, and a test checks them for reading and against amber, red and the apps. There is no red, orange, yellow, green or pink, as those come too near to a warning or to each other. High contrast always has the colours of Windows. There `AppColours` gives the accent brush the colour of what is chosen, as the accent of Windows can be too dark on black.
- Bars and rings of limits, also those at the edge, use `LimitFineBrush`, `LimitAmberBrush` and `LimitRedBrush`, never the colours of the theme by name, and their empty part `BarTrackBrush`, which can also be seen in high contrast. Many small empty parts side by side, such as the days of the calendar, have `QuietTrackBrush`. A test keeps the colour of a button and the accent of Windows out of high contrast, as either can be as dark as the page. **Colours that are easier to tell apart** changes these and those of the apps. Amber and red then differ in lightness too, and all are at least 3:1 on the page, on a card and on an account that is chosen. Texts, signs and buttons keep the colours of the theme.
- One colour for each app, the same everywhere: `ClaudeBrush`, `ChatGptBrush`, `AntigravityBrush`, with `OnAppBrush` for text on them. They are checked for the common kinds of colour blindness. They are for squares and marks, never for text.
- An account can have a colour of its own, one of six (`AccountMarks`). It is a stripe under the square and never its fill, so that the square still says the app. In high contrast there is no stripe. Each is at least 3:1 on the page and on a card, and a test checks how far each is from the others, in both themes, also as people see them who see little or no red, green or blue. Some are close to the colour of an app, such as violet to that of Antigravity, so the place under the square and the gap between tell them apart, not the hue. That isn’t enough for everybody, so the name and the initials always stand with it. There is no free choice of colours.
- Initials are one or two signs as a person sees them, so that an emoji or a letter with marks is never cut.
- The accent colour is for the chosen place, the main button and plain bars. Amber, red and green only tell a state, always with a word.
- A button that stands in the same place in every row does the same kind of thing in each. What stops or removes something is under **…**.
- A colour never stands alone: a name, a word or a picture says the same.

## Charts

- First the question, then the form. One number is a number, not a chart.
- Columns for days, bars for comparing, one axis, from zero. Parts of a column by app in the fixed order Claude, ChatGPT, Antigravity, with a gap of 2 between them.
- Things compared with each other use one unit and one scale. A mark across a bar is explained in words above the bars, once for each place and only while a mark is on screen: a small picture of it, what it is, and what a bar on the other side of it means (`MarkKey`). Never again in each row. Under the mouse and to a screen reader, each bar says where its own mark is.
- The mark on a limit always has the same words: **even use**. That a limit runs out early is said by the sentence about its pace, not by the mark.
- Say whether more is good or bad where it isn't plain, and that an estimated price is not a bill.
- In a calendar, used days have an outline in the accent colour, and empty ones a quiet one.
- What takes the most of something is a bar for each entry, the largest first, on one scale, with its size at the right end and what it consists of below it. An entry of an app has the colour of the app, all else the accent colour.
- More than one colour needs a legend. Every mark tells its value under the mouse and to a screen reader. Only the highest or the last value is written beside it.

## Keyboard, screen reader and movement

- Everything works with the keyboard. Without a choice of the person, Ctrl+1 to Ctrl+6 open the places of the menu by where they stand in it, Ctrl+Plus, Ctrl+Minus and Ctrl+0 zoom, F5 reads again, Ctrl+F goes to the search of the page, Ctrl+K opens the palette, Ctrl+Shift+C copies the newest message and then the next, Escape clears a search or closes what was opened last.
- People change the keys in the list of keyboard shortcuts itself, never in a second place. A new key is a `KeyAction` in `AppKeys`, with a line in `KeyList`. Only keys that Windows, a text box or a screen reader relies on are fixed, such as Ctrl+A for all, and those of the zoom, and those stand in the list without a button.
- The number of a page follows the menu (`MenuPages.InMenu`), so one that is hidden has none. A key that the person chose for a page stays with it, wherever it stands and also while it is hidden.
- `ZoomKeys` finds plus and minus on every keyboard, also on the row of numbers. A key that already does something in the window goes before it, and the list and the setting then name the number pad.
- Never write a key that can be changed into a text. `KeyTip` puts the one in use under the mouse, into a text and to a screen reader, and `AppKeys.Text` gives it to code. Every text also has to read well without a key.
- While a key is being pressed, what is wrong with it stands below its line, says who has it, and the old one stays. Tab and Esc always lead out. Nothing below moves while the mouse is pressed.
- Nothing takes a key from something else by itself: it says beside its choice what the key does, and the person decides.
- What belongs to a window goes and comes with it, and a question is never behind a window (`WindowFamily`). The mini window and the rings belong to none: they have no owner, and stay when the window is hidden. What stays above our other windows says so with `WindowFamily.KeepOnTop` and its place in `OnTop`: the limits, then dictation, then a question of an agent. It is put back only when one of our windows really lies over it.
- A key for every program is chosen in the group of what it opens (`UsageKeyBox`), and is off until then.
- A key is compared with `KeyList.Of`, never with the letter that is typed, so that it also works with a Russian or Arabic keyboard. Ctrl+Alt is never used inside a window, because it is AltGr.
- What a search led to has a frame in the accent colour for two and a half seconds. It lies over the line, so nothing moves, and it neither fades nor blinks.
- Buttons with only a picture have a name and a tooltip. Titles have their heading level. News is read out once.
- Movement only shows what changed, lasts at most a quarter of a second, and stops when Windows' animations are off.

## Before a visible change is finished

1. It has its place and group above.
2. Look at pictures of it: light and dark, 1180, 860 and 450 wide, and text at 225 %.
3. Go through it with the keyboard alone.
4. Empty, loading, failed, one and very many: each has been looked at.
5. Update this file when a rule or shared style changes.
