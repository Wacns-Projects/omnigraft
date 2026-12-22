# Roadmap

What OmniGraft does, what comes next and what is still open. A box is ticked when the feature is released;
the [changelog](CHANGELOG.md) has the details of each version.

The items come from comparing OmniGraft with Claude Graft, Codex Account Switcher and 31 similar apps in December 2026.
[The full comparison](docs/features.md) covers every feature found, including those that don’t fit and why.

The order can change, and there are no dates. To ask for something or vote for it, open an
[issue](https://github.com/wacns/omnigraft/issues).

| Version | Theme | Features |
|---|---|---|
| 0.2 | **In progress:** See everything at a glance | 16 |
| 0.3 | Tokens, cost and history | 34 |
| 0.4 | Chats and working agents | 30 |
| 0.5 | Claude extras | 22 |
| 0.6 | Widgets and smarter alerts | 17 |
| 0.7 | Account care and moving to another PC | 47 |
| 0.8 | The app itself | 42 |
| 0.9 | Tools, providers and remote access | 39 |

Every feature that touches a login or private data reads as little as it can, keeps it on this PC and says so.

## Done

- [x] **Several accounts, each with its own profile**: Add as many accounts as you like, each with a name and its own separate login and data.
- [x] **Remove an account, with or without its files**: Take an account off the list and either keep or delete its login and history.
- [x] **Open an account or bring it forward**: Opens the app as the account you pick from the window or tray, or shows it if it is already open.
- [x] **Several accounts open side by side**: Runs separate copies of the same desktop app at once, each signed in to a different account.
- [x] **Shortcut that opens one account**: Puts a desktop and Start menu shortcut for each account that works without opening OmniGraft first.
- [x] **Own taskbar button for each account**: Each account's windows get their own taskbar button, which can be pinned to reopen that account.
- [x] **Find the apps and commands by itself**: Finds the installed desktop apps and commands, whichever kind of installer was used.
- [x] **Terminal that uses one account**: Opens a terminal where claude, codex or agy runs as the account you chose, with any options you add.
- [x] **Usage bars with reset times**: Shows how much of each account's 5-hour and weekly limits is left and when each one resets.
- [x] **Separate limits per model or model group**: Adds own bars when a service limits models separately, such as Fable in Claude or Gemini and Claude in Antigravity.
- [x] **All accounts on one page**: Lists every account of every app together, each with its limits.
- [x] **Low limit alert**: Notifies when a limit is nearly used up.
- [x] **Usage in the tray menu**: Right-click the tray icon to see each account with what is left, open it or refresh.
- [x] **Open a terminal as a chosen account**: Opens a terminal where the command runs as one account, with several open side by side.
- [x] **Keep running near the clock, one copy only**: Closing the window leaves the app running until you quit, and opening it again brings back the same window, also after sleep.
- [x] **Right-click menu on the tray icon**: A menu near the clock opens accounts, refreshes, checks for updates and quits.
- [x] **Clean uninstall**: Uninstalling removes what the app added to Windows and keeps your accounts.
- [x] **Everything stays on the PC**: The app has no server or account of its own and says plainly what it reads and contacts.
- [x] **Commands to manage accounts**: Add, list, open, rename and remove accounts by typing commands.

## 0.2: See everything at a glance

- [ ] **Groups, tags and notes**: Sort accounts into groups, label them and write a short note on each.
- [ ] **Put accounts in your own order**: Drag accounts, or move them up and down, to set the order.
- [ ] **Search, filter and sort accounts**: Find accounts by name, plan, tag or state, and sort them by what is left or when it resets.
- [ ] **Hide or pause an account without removing it**: Turn an account or a whole app off so it is not checked or shown, and keep its login.
- [ ] **Show who each account belongs to** *(partly there)*: Shows the name or email address each account is signed in with.
- [ ] **Hide emails and names on screen**: Masks account details while you share your screen or take a screenshot.
- [ ] **Used or left, countdown or clock time**: Chooses whether percentages mean used or left, and whether resets show time remaining, the exact time or both.
- [ ] **Pace marker**: Marks where usage should be by now, so it is clear if you are ahead, optionally counting only your working days or usual habits.
- [ ] **Run-out forecast**: Estimates when a limit will run out, or how many full 5-hour windows the week still allows.
- [ ] **See saved limit resets**: Shows how many saved limit resets each account has and when they expire.
- [ ] **Plan name beside each account**: Shows whether an account is Free, Plus, Pro, Max and so on, with plan details.
- [ ] **Alert when a limit is used up or back**: Tells you when a limit runs out and when it has reset, optionally with a small celebration.
- [ ] **Tray panel with bars**: Click the tray icon for a small panel with every account's bars, reset times and buttons, with a choice of size and grouping.
- [ ] **Percentage on the tray icon**: Draws a chosen percentage as the tray icon and names the account when the mouse rests on it.
- [ ] **Settings page with sections and search** *(partly there)*: All choices sit on one page, grouped by subject, with a box to find a setting and room for advanced ones.
- [ ] **Light, dark or system look** *(partly there)*: Follow the Windows setting or keep the app always light or always dark.

## 0.3: Tokens, cost and history

- [ ] **Codex Spark and code review limits**: Adds bars for the extra limits Codex sets on code reviews and special models.
- [ ] **Say plainly when a limit does not exist or is unknown** *(partly there)*: Says that an account has no 5-hour limit, or that a reset time is unknown, instead of showing a zero or nothing.
- [ ] **Total left across all accounts**: Adds up what is left over all accounts of an app, with the number that are running low.
- [ ] **Most urgent account and limit first** *(partly there)*: Makes accounts running low, used up or resetting soon stand out, marks the one with most left, and shows the tightest limit first.
- [ ] **Organisations and shared allowances**: Reads the limits of the organisation in use, marks team accounts, and says when two entries share one allowance.
- [ ] **Limits of accounts kept in other folders** *(partly there)*: Finds sign-ins in other settings folders on the PC and shows their limits too.
- [ ] **Extra usage and credit balances**: Shows money spent beyond the plan and what is left of paid credits.
- [ ] **Choose and order the limits shown**: Hides, pins, renames or reorders limits and apps, such as weekly only.
- [ ] **Colour levels** *(partly there)*: Turns bars amber and then red as a limit fills, with adjustable levels.
- [ ] **Card layouts, detail and gauge styles**: Shows accounts as one line, cards or rings, folds healthy ones away and opens a limit for more detail such as its models.
- [ ] **Automatic refresh and its timing** *(partly there)*: Reads limits in the background as often as chosen, on opening the window, after sleep, or only by hand.
- [ ] **Refresh one account**: Reads the limits of a single account only.
- [ ] **Fresher figures for the account in use**: Reads the account being used more often than the others.
- [ ] **Age of figures, failures and waiting** *(partly there)*: Keeps old figures with their time, explains why a reading failed, and waits when the service asks, with an optional log.
- [ ] **Last figures shown at start**: Shows the last known limits at once when the program starts.
- [ ] **Where limits are read from** *(partly there)*: Reads limits through the official commands or a saved sign-in, tries another when one fails, or lets the person pick.
- [ ] **Limits from the apps' own records or running app**: Uses figures the apps saved on the PC, or asks the running Antigravity app, when the normal reading fails.
- [ ] **Limit history charts**: Charts past limit readings over hours or weeks, with resets marked, and can be exported or cleared.
- [ ] **Subscription end and renewal date**: Shows until when a plan is paid, whether it renews, and marks old information.
- [ ] **Own subscription list**: Keeps typed-in plans, prices and renewal dates with a calendar.
- [ ] **Token totals**: Counts tokens used from the records on the PC, by type, for today, any period or the current limit window.
- [ ] **Tokens and cost by account**: Splits token use and cost by account.
- [ ] **Breakdown by model and project**: Splits tokens and cost by AI model and project folder, with top lists.
- [ ] **Costliest sessions and details per message**: Ranks sessions by use and shows tokens for each message.
- [ ] **The services' own usage breakdowns**: Shows figures the service keeps, such as the weekly share per Claude product or lifetime Codex tokens.
- [ ] **Usage charts and activity calendar**: Charts tokens or cost per hour, day, week or month, and shows a year of activity with streaks.
- [ ] **Periods, filters and comparison**: Chooses dates, models or folders and compares with the period before.
- [ ] **Estimated cost and value of the plan**: Estimates what the counted tokens would cost if paid by use, compares that with the plan price, and can warn at a budget.
- [ ] **Own prices and currency**: Lets the person correct prices, match model names and show another currency.
- [ ] **Cache use and speed**: Shows how much text was reused from the cache, what that saved, and how fast replies came.
- [ ] **Export usage data**: Saves usage figures as a spreadsheet or data file.
- [ ] **Share picture and yearly review**: Makes a picture or recap of usage to share, with badges.
- [ ] **Token counting settings**: Adds other folders or WSL, shows missing data, recounts, keeps totals after chats are deleted, or erases the record.
- [ ] **List usage by account or by Claude**: Shows every account once, or each Claude with all the accounts it uses.

## 0.4: Chats and working agents

- [ ] **Live agent activity in a panel**: Shows which sessions are working, waiting or finished, step by step.
- [ ] **Share chats between accounts**: Two or more accounts show the same local coding conversations, and an account can go back to its own.
- [ ] **Safeguards for shared chats**: Warns before two apps open the same chats, and splits a chat in two if both accounts continued it.
- [ ] **Copy chats from another account**: Finds conversations left in another profile and copies them into the account you choose.
- [ ] **Bring back missing conversations**: Finds conversations that still exist on the PC but vanished from the app's list, and shows them again.
- [ ] **Sync pins and project order**: Accounts that share chats keep the same pinned chats and the same order of projects.
- [ ] **Name of the conversation on screen**: Shows the title of the conversation in front beside the clock.
- [ ] **List of all local conversations**: Shows past coding conversations of every account in one list, grouped by project, date or app.
- [ ] **Search all conversations**: Finds a past conversation by its words, title, folder or ID across all accounts.
- [ ] **Read a conversation**: Opens a past conversation with its replies, commands, file changes and pictures, with an outline, filters and find. Also opens an official claude.ai export.
- [ ] **Follow conversation branches**: Shows the different versions of a conversation after an edit or split, and joins continued parts.
- [ ] **See helper agents inside a conversation**: Shows the smaller agents a conversation started, what each did and what it used.
- [ ] **How full a conversation is**: Shows how much of the model's working memory a conversation uses, what fills it and when it was shortened.
- [ ] **Organise conversations**: Pin, rename, tag, hide, archive or move conversations, one or many at a time.
- [ ] **Delete or restore conversations**: Removes chosen conversations from the PC, or brings deleted ones back.
- [ ] **Resume a conversation in a terminal** *(partly there)*: Continues an old conversation in a terminal as the right account, or copies the command that does it.
- [ ] **Export conversations**: Saves or copies a conversation as text, a web page or a picture, or moves it to another PC.
- [ ] **Keep old conversations longer**: Archives, backs up or compresses conversations, and warns before Claude Code deletes old ones.
- [ ] **Choose where conversations are read from**: Adds other Claude or Codex folders, including those inside Linux on Windows.
- [ ] **Links to a conversation**: Opens a chosen conversation or message from a link or command, and copies its ID or file path.
- [ ] **See which agents are working or waiting**: Lists the running sessions of every account and shows whether each is working, finished or waiting for you.
- [ ] **Go to a session's window** *(partly there)*: One click brings forward the terminal or app where a session runs.
- [ ] **Badges on taskbar buttons**: Puts a red or green dot on an account's taskbar button when it needs you or has finished.
- [ ] **Alert when an agent finishes or needs you**: Shows a notification or plays a chosen sound, and stays quiet when you are already watching.
- [ ] **Approve or deny from outside the app**: Shows an agent's permission requests in a small window where you can allow or deny them.
- [ ] **Answer questions and plans from outside the app**: Shows an agent's questions or finished plan in a small window where you can answer.
- [ ] **Send a message to a running session**: Types a message or drops a file into a session that is already open.
- [ ] **Keep the PC awake while agents work**: Stops the PC from sleeping until running agents have finished.
- [ ] **Alerts for risky or unusual actions**: Notifies you when an agent opens a secrets file, fails or matches a rule you wrote.
- [ ] **Stop runaway agents**: Warns about or stops sessions that repeat failing work, cost too much or fill the disk with logs.

## 0.5: Claude extras

- [ ] **Add an account by signing in through the browser** *(partly there)*: One button opens the browser, waits for you to sign in, and saves the account; you can cancel while it waits.
- [ ] **Other ways to finish a sign-in**: Copy the sign-in link, choose the browser, use a short code, or paste the answer back when the browser does not return.
- [ ] **Sign in again on the same account** *(partly there)*: Renews an expired login, or changes the login on an entry, while keeping its name and files.
- [ ] **Send a browser sign-in to the right Claude window** *(partly there)*: Makes Google, company and link sign-ins return to the extra account that asked, or uses an emailed code to avoid the problem.
- [ ] **Sign in inside a window of our own**: Opens the provider's sign-in page in the account manager's own window.
- [ ] **Own web browser profile for each account**: Gives each account separate browser cookies, history and extensions.
- [ ] **Check for and install Claude Desktop updates**: Shows the installed Claude version and installs a newer one with one button.
- [ ] **Restart open accounts on the new version**: After an update, says which open accounts still run the old version and restarts them after asking.
- [ ] **Update Claude only when I ask**: Stops Claude from updating itself in the middle of a task.
- [ ] **Reopen the right account after an update**: If Claude restarts as your main account after updating, reopens the extra one and offers to close the stray window.
- [ ] **Install and update the commands**: Installs and updates claude, codex and agy, and finds duplicate copies.
- [ ] **Sign in to claude.ai for each account**: Keeps a separate claude.ai sign-in per account, shows its state and lets you choose the organisation.
- [ ] **Open claude.ai as the right account**: Opens a claude.ai page in a window already signed in to the chosen account.
- [ ] **All accounts' artifacts in one list**: Lists and searches the artifacts of every account, and opens them or copies their link.
- [ ] **Share artifacts with people or groups**: Changes who can open an artifact and invites a saved group of people with chosen roles.
- [ ] **Rename, copy, delete or export artifacts**: Manages your own artifacts and saves them as Word, PDF, Markdown or web files.
- [ ] **All accounts' projects in one list**: Lists and filters the claude.ai projects of every account, including the new beta ones.
- [ ] **Search and list claude.ai chats of all accounts**: Shows recent chats and searches the online chats of every account at once, with filters.
- [ ] **Dictate into any app**: Hold a key and speak, and the words are typed where the cursor is.
- [ ] **Offline speech, own words and clean-up**: Recognises speech on the PC, corrects names, adds spoken shortcuts and can tidy or translate the text.
- [ ] **Dictation history**: Keeps past dictations to copy again, with simple statistics.
- [ ] **Copy dictated words to the clipboard**: Leaves the words on the clipboard as well as typing them. Off until you turn it on.

## 0.6: Widgets and smarter alerts

- [ ] **Several alert levels, per account** *(partly there)*: Sets own warning levels for each account and for the 5-hour and weekly limits.
- [ ] **Alerts for using too fast or too little**: Warns when the current pace will use up a limit early, or when much is left shortly before a reset.
- [ ] **Alert before a saved reset or sign-in expires**: Warns ahead of a saved limit reset or an account's sign-in running out.
- [ ] **Alerts by message service or own command**: Sends limit alerts through a messaging service or runs a command the person wrote.
- [ ] **Alert sounds, mute and quiet times**: Chooses and tests sounds, mutes them, and holds alerts for the window in front or during quiet hours.
- [ ] **Tray icon styles and contents**: Chooses bars, rings, numbers, a plain icon or none, and which accounts and limits get one.
- [ ] **Usage of the app in front on the taskbar**: Shows the account you are using, its limits and its chat title beside the clock, or in the tray icon.
- [ ] **Small floating usage window**: Keeps a small always-visible window with chosen limits, which can be pinned and resized.
- [ ] **Edge panel with usage rings**: Shows a slim panel at a chosen screen edge with a ring per account, details on hover, and its own size and look.
- [ ] **Desktop widgets**: Adds system widgets for limits, accounts, history or a single figure.
- [ ] **Shortcut key to show usage**: A key combination opens or refreshes the usage view from anywhere.
- [ ] **Limits in Claude Code's status line**: Shows limits, pace and cost at the bottom of the Claude Code or agy terminal.
- [ ] **Usage in a terminal** *(partly there)*: Prints limits as a table or data, keeps a refreshing view open, or stops a script when a limit is low.
- [ ] **Ask an assistant about your usage**: Lets Claude or Codex look up your usage figures.
- [ ] **Service status**: Shows when Claude, ChatGPT or Google reports a fault, with links to the provider's pages.
- [ ] **Stop scripts when quota is low**: A command that tells your scripts to stop when an account has too little left.
- [ ] **Run your own command on a limit event**: Starts a command you choose when a limit runs low or comes back.

## 0.7: Account care and moving to another PC

- [ ] **Use a profile folder you already have** *(partly there)*: Turn an existing profile folder, with its login, into an account instead of starting empty.
- [ ] **Choose or move where accounts are stored** *(partly there)*: Keep one account, or all of them, in another folder or on another drive.
- [ ] **Rename an account everywhere** *(partly there)*: Give an account another name, and have its shortcuts and pinned buttons follow.
- [ ] **Recycle bin for deleted accounts**: Bring back an account you deleted by mistake.
- [ ] **Notice the same account added twice**: Says when two entries are really the same account and share one allowance.
- [ ] **Tell workspaces of one login apart** *(partly there)*: Keeps personal and team workspaces under one email as separate, clearly marked accounts and warns if the login lands in the wrong one.
- [ ] **Settings of its own for each account**: Give each account its own refresh interval, alerts and other choices.
- [ ] **Share setup between accounts**: Let accounts use the same skills, extensions, instructions, theme and settings, or keep them separate.
- [ ] **List, card and compact views** *(partly there)*: Choose how the accounts are laid out, grouped by app, in cards or in a shorter list.
- [ ] **Act on several accounts at once**: Select many accounts to refresh, tag, turn off or delete them, or clear out those in a certain state.
- [ ] **Icon, colour and initials for each account** *(partly there)*: Pick a colour, picture or initials so accounts are easy to tell apart.
- [ ] **Add an account with an API key or setup token**: Adds an account that uses a paid key or a long-lived token instead of a normal sign-in.
- [ ] **Google Cloud and team accounts for Antigravity**: Signs in to Antigravity with a business account and chooses its Google Cloud project.
- [ ] **Risk warning before signing in** *(partly there)*: Explains what could go wrong and asks you to confirm before a risky sign-in.
- [ ] **Login state and expiry** *(partly there)*: Shows whether each account is signed in, in the app and in the command separately, and warns before the login runs out.
- [ ] **Keep unused logins from expiring**: Renews saved logins in the background so you do not have to sign in again.
- [ ] **Blocked account help and re-check**: Marks accounts the provider has blocked or wants verified, opens its help page, and tests the account again.
- [ ] **Protect saved logins on the PC** *(partly there)*: Encrypts saved logins, or lets only your Windows user read them.
- [ ] **Lock the manager with a password or fingerprint**: Asks for a password or fingerprint before the account list opens.
- [ ] **View and edit the login file**: Shows the ChatGPT login file and lets you change it by hand.
- [ ] **See, stop and restart open accounts** *(partly there)*: Shows which accounts are open or used twice, warns about a wrong login, and closes or restarts one or all.
- [ ] **Account name and icon on the app's own window**: Adds the account name to the window title, so copies differ when you switch with Alt+Tab.
- [ ] **Show which account is in front**: The taskbar area names the account whose window you are using now.
- [ ] **Show the account's folder** *(partly there)*: Opens the account's data folder in File Explorer.
- [ ] **Choose which installed program is used**: Point to a program yourself, or pick between several copies or between Antigravity's app, editor and command.
- [ ] **Choose the settings folder of your usual account** *(partly there)*: Tells the manager that your usual Claude or Codex settings are in another folder.
- [ ] **Starting settings for Antigravity**: Sets the language, layout and permission choices Antigravity starts with.
- [ ] **Repair ChatGPT's Windows sandbox** *(partly there)*: Fixes the protected area Codex uses to run commands on Windows.
- [ ] **Storage use and cleanup**: Shows how much space accounts take and removes caches, leftover folders and forgotten logins.
- [ ] **Short command for each account**: Lets you type something like claude-work to start that account from any terminal.
- [ ] **Choose the terminal and the folder**: Pick Windows Terminal, PowerShell or another terminal, and the project folder it starts in.
- [ ] **Extra start options for an account**: Save options, variables and a permission level for each account, and see the command before it runs.
- [ ] **Tie a project folder to an account**: Always uses the right account when you work in a certain folder.
- [ ] **Make sure the chosen account is really used** *(partly there)*: Finds saved keys and settings in Windows that would override the account, and removes them or refuses to start.
- [ ] **Use an account in Linux on Windows or on a server**: Copies the chosen login into WSL or to another computer over SSH.
- [ ] **Manage accounts from the command line** *(partly there)*: Lists, adds, renames, opens and removes accounts by typing commands.
- [ ] **Default account** *(partly there)*: Shows the login each app uses by itself, and lets you choose which account opens when you name none.
- [ ] **Show which saved account the usual app uses** *(partly there)*: Marks the account your normal app or command is signed in to and notices when it changes.
- [ ] **Add logins already on this PC**: Finds or saves the accounts already signed in to the apps, so you need not sign in again.
- [ ] **Bring accounts from other account managers** *(partly there)*: Adds accounts you already saved in another tool.
- [ ] **Export accounts to a file**: Saves chosen accounts, with their logins, to a file or the clipboard.
- [ ] **Import accounts from a file or pasted token**: Adds accounts from an exported file, a login file or pasted login text.
- [ ] **Back up accounts and move to another PC**: Makes regular copies of the account list and logins, and restores them here or on a new computer.
- [ ] **Back up accounts to the cloud**: Uploads account backups to online storage.
- [ ] **Connection and proxy checks**: Shows your public address, country and connection speed, and tests a proxy.
- [ ] **Limits through a website sign-in**: Reads usage through claude.ai or chatgpt.com with a web session, for figures not available elsewhere.
- [ ] **Suggest the best account to use next**: Shows which account has the most room, or a quota that resets soon, and lets you pick it.

## 0.8: The app itself

- [ ] **Sidebar and choice of visible pages**: Move between pages from a side menu, and hide or reorder the pages, apps and tray items you do not use.
- [ ] **Remember the last view and window position**: The app reopens as you left it, and its window can float on top, be placed on a chosen screen or stay out of the taskbar.
- [ ] **Keyboard shortcuts and command palette** *(partly there)*: Do things inside the app from the keyboard, or press a shortcut and type what you want to do.
- [ ] **Shortcut that opens the app from anywhere**: One key combination shows or hides OmniGraft while you work in another program.
- [ ] **Reset or erase the app's data**: Start again with clean settings, or delete everything the app has stored.
- [ ] **Choose when notifications appear, and see past ones** *(partly there)*: Pick which events notify you, set quiet hours, mute an app, hide details, and look back at a list of earlier alerts.
- [ ] **Colour themes**: Choose accent colours or a ready-made colour scheme, sometimes with your own colours or a theme file.
- [ ] **Window background and custom styling**: Choose a see-through or solid window background, a wallpaper, or your own style rules.
- [ ] **Interface zoom and fonts** *(partly there)*: Make the whole window larger or smaller, or change its font and spacing.
- [ ] **Interface languages**: Show the app in your own language or follow the system language, including right-to-left languages.
- [ ] **Clock and number format** *(partly there)*: Choose a 12 or 24 hour clock and how numbers and currency are written.
- [ ] **Accessibility: screen reader, contrast and motion** *(partly there)*: Works with a screen reader and the keyboard, offers high contrast and colour-blind colours, and stops animations when asked.
- [ ] **Start with Windows** *(partly there)*: The app opens when you sign in to the PC, and says so if Windows has blocked that.
- [ ] **Suggest starting with Windows**: Offers to turn that on when a feature you use stops working while OmniGraft is closed.
- [ ] **Choose to start hidden or with the window** *(partly there)*: Decide whether signing in to Windows opens the window or only the icon near the clock.
- [ ] **Choose what closing and a tray click do**: Decide whether the X hides or quits the app, and what a left click on its icon opens.
- [ ] **Hide the tray icon**: Run the app without its icon near the clock.
- [ ] **Low-resource mode**: Use less memory and background work while hidden, or turn off graphics acceleration if the display misbehaves.
- [ ] **Check for and install app updates** *(partly there)*: The app finds a new version, downloads it with progress, installs it and restarts, with choices such as cancel, skip, how often and test versions.
- [ ] **Update by itself in the background**: New versions install quietly when no window is open, unless you ask it to wait.
- [ ] **Update notification with buttons and icon mark** *(partly there)*: A Windows notification offers Install and shows progress, and a small dot on the icon says an update is waiting.
- [ ] **What's new**: Shows the main changes before or once after an update, with a link to all release notes.
- [ ] **Installer, portable copy and ARM version** *(partly there)*: Install without administrator rights, run from an unpacked folder, or use a version made for ARM PCs.
- [ ] **Install from a package manager**: Install and update the app with one command, on Windows with winget.
- [ ] **First-run setup guide** *(partly there)*: On first start the app finds what is installed and signed in, and walks you through the missing steps.
- [ ] **Help inside the app**: Short how-to pages with steps, small info buttons beside settings, and warnings about risky actions.
- [ ] **About page with links** *(partly there)*: Shows the version, website, release notes, source code and credits.
- [ ] **Report a problem**: Opens a problem report or email already filled in with the app and Windows versions, without private details.
- [ ] **Donate button and reminder**: A link to support the maker, sometimes shown once after an update.
- [ ] **Demo mode and test window** *(partly there)*: Shows made-up accounts and rare situations without touching real ones.
- [ ] **Clear messages you can copy** *(partly there)*: The app says when something worked, failed or is loading, and the error text can be copied.
- [ ] **Log file for problems**: Keeps a local record of what the app did and what failed, with a level of detail and a button to open it.
- [ ] **Report for support** *(partly there)*: Collects the versions and state needed for a problem report in one copy or file.
- [ ] **Health check with suggested fixes** *(partly there)*: Checks installed apps, settings, conflicting saved keys and the internet connection, and suggests how to repair them.
- [ ] **Internet proxy for the app** *(partly there)*: Send the app's own internet traffic through a proxy, for example at work, with exceptions and a test.
- [ ] **Offline switch** *(partly there)*: One switch stops all internet connections the app makes itself.
- [ ] **Back up, restore and export settings**: Saves the app's settings and account list, by hand or automatically, and restores them later or from a file.
- [ ] **Sync settings through your own cloud**: Keeps settings the same on several computers through a cloud folder or storage service you choose.
- [ ] **Commands to show usage** *(partly there)*: See limits, and in some apps tokens and cost, in a terminal, once or continuously.
- [ ] **Commands for settings, checks and updates** *(partly there)*: Change settings, check for problems and update the app from a terminal, also in older consoles.
- [ ] **Help for scripts and typing** *(partly there)*: Output other programs can read, Tab to complete commands and names, and the command ready to type after installing.
- [ ] **Full-screen terminal view**: Manage everything with the keyboard on a screen inside the terminal.

## 0.9: Tools, providers and remote access

- [ ] **Let other programs control accounts**: Other programs or AI agents on the PC can ask for the account list and change accounts.
- [ ] **Use a saved reset by hand**: Spends one saved reset after a clear confirmation.
- [ ] **Start agents from other programs** *(partly there)*: Lets scripts and other programs start an agent and read its result.
- [ ] **Permission presets and rules**: Chooses how much an agent may do without asking, and which tools are allowed or blocked.
- [ ] **Project list**: Keeps your project folders in one list, with names, colours, groups and repair of missing ones.
- [ ] **Open a project in Explorer, editor or terminal**: Opens a project folder in the program you prefer.
- [ ] **Manage connected tools (MCP servers)**: Adds, tests and switches on the extra tools an assistant can use, in one list for all apps and accounts.
- [ ] **Copy missing MCP servers to another account**: Copies the connected tools one account has and another lacks, without changing those already there.
- [ ] **Let an assistant use the tool itself**: Lets Claude or another assistant ask the tool about accounts, usage or sessions, or control it.
- [ ] **Manage skills**: Finds, installs, updates and removes skills, and chooses which app or account uses each.
- [ ] **View installed plugins, hooks and skills**: Shows which add-ons and automatic commands each app has, and can update its official plugins.
- [ ] **Prompt and command library**: Saves prompts and slash commands to reuse, combine and place in each app.
- [ ] **Edit instruction and memory files**: Finds and edits the files that tell an assistant how to work, such as CLAUDE.md and AGENTS.md, and shows its project memory.
- [ ] **Edit hooks**: Sets commands that run by themselves when an agent does something, with ready-made examples.
- [ ] **Edit Claude Code and Codex settings**: Changes the coding tools' settings in forms, shows which value wins and finds mistakes.
- [ ] **Saved sets of settings**: Saves a group of settings, connected tools, skills and prompts, and applies it in one click.
- [ ] **Switch a tool to another provider**: One click changes which AI service Claude Code, Codex or another tool uses, while keeping its other settings and a backup.
- [ ] **Add and organise API providers**: Add any AI service by address, key and extra headers, or pick from ready-made ones, then copy, sort, annotate and reuse it in several apps.
- [ ] **Use a provider for one account or one session only**: Start Claude Code or Codex with a chosen provider just this time, or for one account, without changing anything else.
- [ ] **Run the Claude desktop app on another provider**: Makes Claude Desktop use models from another company, and lets you go back to the official mode.
- [ ] **Keep or set aside the ChatGPT login while using another provider**: Your official Codex login is saved and comes back when you return, or is set aside when Codex blocks sending at its limit.
- [ ] **Import and export provider settings**: Brings in providers already set up in other tools, or writes yours out for use elsewhere.
- [ ] **Add a provider from a web link**: Clicking a special link offers to add a provider or other settings after you confirm.
- [ ] **Test a provider's connection and speed**: Checks that a provider answers, shows the delay and can pick the fastest address.
- [ ] **Balance of API providers and custom services**: Shows the remaining credit or spending at API services, including ones you describe yourself.
- [ ] **Protected storage for API keys**: Keeps API keys encrypted or in Windows' own credential store.
- [ ] **Continue on paid credits when the limit ends**: Lets Antigravity go on with your AI credits after the plan's limit is used up.
- [ ] **Model mapping**: Chooses which real model answers when an app asks for a certain one, such as Sonnet, Opus or a background model.
- [ ] **Choose, fetch and hide models**: Loads a provider's model list and sets which models show, with their context size, including 1M context.
- [ ] **Test and compare accounts or models**: Sends a sample question to check that an account works, or to compare speed and answers.
- [ ] **Risk warning before a risky feature**: Explains the danger to your account and asks you to accept it before turning the feature on.
- [ ] **Schedule a message or task**: Sends a prompt or starts a piece of work at a time you choose, once or repeatedly.
- [ ] **Open an app through a local proxy**: Finds a proxy already on your PC and opens an app, shortcut or command through it.
- [ ] **See usage on your phone**: Shows account limits on a phone or in a phone widget, without control over the PC.
- [ ] **Pair and remove devices**: Links a phone or browser with a QR code, lists linked devices and lets you remove them.
- [ ] **Claude's own Remote Control for a chosen account** *(partly there)*: Starts Claude Code's official remote feature on the account you pick.
- [ ] **See sessions and usage from remote computers**: Reads AI sessions or limits on other machines over a secure connection.
- [ ] **Combine usage from several computers**: Adds up usage from your computers by a hub, a cloud service, direct pairing or a file.
- [ ] **Send events to a web address or n8n**: Tells another service when something happens, such as an agent finishing.

## Undecided

These may break a provider’s terms, or put an account at risk of being limited or closed. They combine or rotate
accounts, send messages by themselves to manage limits, use a subscription outside its own app, or replace the login of
the usual account. None is planned until that is settled, and any that is built will be off by default and carry a warning.

- **Account that has no app window**: Signs in an account only for reading usage or lending it to others, with a login that lasts a year.
- **Switch the usual ChatGPT/Codex account**: One click, a name or the tray changes the account your normal Codex app and command are signed in to.
- **Switch the usual Claude account**: Changes the account your normal Claude Code, or Claude Desktop, is signed in to.
- **Switch the usual Antigravity account**: Changes the account used by the normal Antigravity app, editor, plugin or command, separately or together.
- **Safe switching with confirmation and undo**: Asks first, keeps a copy of the old login, and puts it back if the switch fails.
- **Restart the app after a switch**: Closes and reopens the app, its background service or another chosen program so the new login is used.
- **Switch without restarting the app**: Open sessions move to the new account while they keep running.
- **Suggest the best account to use**: Points out the account with the most left, or the one that resets soonest, and offers to switch to it.
- **Switch automatically when a limit is near**: Moves to another account by itself at a chosen level, with rules, order, exceptions, notices and a history.
- **Share logins with other tools**: Hands your saved logins to other coding tools or proxies such as OpenCode, or keeps them in step.
- **Import accounts in bulk**: Loads many accounts or ready-made login packs at once.
- **Turn a ChatGPT website login into a Codex login**: Takes the login from your browser and builds a file that makes Codex accept it.
- **Own network route for each account**: Sends each account, or the apps you start, through a proxy you choose.
- **Suggest and switch to the best account**: Recommends the account with most left, or soonest to reset, and moves work to it.
- **Read limits with a tiny request**: Sends a one-word message to learn the limits when the normal reading fails.
- **Use saved resets automatically**: Spends saved resets by itself before they expire or when usage is low, and keeps a log.
- **Start a 5-hour window by hand**: Sends one short message so the 5-hour clock starts now.
- **Start windows automatically or on a schedule**: Sends short messages at set times or after a reset to start the next window, with planning, tests and a log.
- **Keep some usage in reserve**: Stops using an account at a chosen level so that some is left.
- **Keep going after a limit is reached**: Moves Codex to another provider or keeps trying when the account is used up.
- **Conversations list in the tray**: A second tray icon lists recent conversations and the account answering each.
- **Continue a conversation on another account**: Hands a running or old conversation to a different account, by hand or when a limit is reached.
- **Choose the account for the next conversation**: Picks once which account will answer the next new conversation in an open app.
- **See which account answers each conversation**: Lists the last day's conversations with the account answering each, filtered by where they run.
- **Chat on a subscription in another app**: Uses a signed-in Claude, ChatGPT or Antigravity plan to answer general chat in a different app.
- **Scheduled prompts across several accounts**: Runs the same or different prompts automatically on many accounts.
- **Turn subscriptions into an API**: Runs a local service that lets other programs use your signed-in accounts, often many together.
- **Use a subscription inside another app**: Lets one company's app or a third-party tool run on another subscription, such as a ChatGPT login in Claude Code.
- **Install or connect to a separate gateway program**: Downloads, updates or links to a proxy such as CLIProxyAPI, here or on another computer, and moves login files to it.
- **Other accounts answer in the Claude app**: When one account nears its limit, other accounts you listed answer in the same Claude Code conversation.
- **Shared accounts for the Claude command and Pi**: Extends the same sharing to Claude Code in a terminal or editor and to the Pi coding agent.
- **Reinstall the Pi add-on**: Puts the add-on back in Pi's folder if something else has changed it.
- **Accounts that only lend their usage**: Signs in an account without its own window, shows its state, and lets you rename or remove it.
- **Rules for which account is used next**: Picks the account by order, turn, priority, free room or soonest reset.
- **Keep a conversation on one account**: A chat stays with the account that started it, unless that account runs out of room.
- **Return to the preferred account**: A conversation that moved to another account goes back to the first choice once that has room again.
- **Keep an account's own allowance out of Claude Code**: Claude Code in that Claude uses only the accounts added to it, and waits when they are all full. Chats stay with the account signed in.
- **Limit which models an account may serve**: Ties certain models or special access to chosen accounts in the pool.
- **Keep part of an account's quota back**: Stops automatic use of an account at a chosen level, such as 90% of the week, so some is left for you.
- **Take an account out of the pool**: Pauses an account so that automatic use and switching skip it.
- **Keep trying an account after its limit**: Continues to send requests from an account whose quota is used up.
- **Rest failing or throttled accounts**: Sets aside an account that keeps failing, then tries it again later.
- **Fall back to the next provider or account**: When a provider or account fails or runs out, the next one in your list answers.
- **See which account answers each conversation**: Lists recent conversations with the account that is answering each one.
- **Choose the account for a conversation**: Moves a running conversation to another account, or picks the account for the next new one.
- **Switch account by itself at a limit**: Changes the signed-in account automatically when the quota falls below a level you set.
- **Rules, trial run and history for automatic switching**: Sets levels, waiting times and accounts for switching, tries it without changes, and records or announces each switch.
- **New sessions pick an account by themselves**: Each new session starts on an account chosen in turn or by balance.
- **Hand a session to another account when limits end**: Another account carries on the same session, with or without asking you first.
- **Start a five-hour window by hand**: A button sends one short message so that the account's five-hour window starts now.
- **Start the next window automatically**: Sends a short message by itself as soon as a limit resets, so the next window begins at once.
- **Start windows at set times**: Sends the short message at chosen times or by a plan around your working hours, with a test and a history.
- **Use saved resets automatically**: Spends a saved reset shortly before it expires or when the quota is low, and keeps a log.
- **Scheduled prompts across several accounts**: Runs the same or different prompts on many accounts by timetable.
- **A different proxy for each account**: Gives every account its own internet route, from a list of proxies.
- **Copy a login to a remote computer**: Sends the chosen account's login to servers you connect to.
- **Dictation through a Claude account**: Hold a key and speak; the words are typed in any app, with hands-free mode, live words and an optional history.

## Won’t build

OmniGraft doesn’t disguise devices, pretend to be an official app or change the official programs.

- **Disguise the device or client**: Gives each account a made-up device identity, region or program name.
- **Skip Antigravity's account check**: Changes the agy program so it no longer checks whether an account is allowed.
- **Fake device identity or location per account**: Gives each account a different device identity, or matches the time zone and language to a proxy's country.
- **Pretend to be an official app**: Changes the identity and wording of requests so that they look as if they came from another program.
- **Alternate hidden route to ChatGPT**: Sends requests through a different, experimental ChatGPT path.
- **Modify the official programs**: Patches the Antigravity command to skip an account check, or Claude Desktop to change a built-in limit.
