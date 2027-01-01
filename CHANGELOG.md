# Changelog

Versions follow [Semantic Versioning](https://semver.org).

## 0.11.0

**Chats with agents**

- **New chat…** on the page Conversations: talk to Claude Code, Codex, Kimi, Grok or Antigravity in OmniGraft itself, with the sign-in and limits of the account you choose. You decide what the agent may do without asking, and answer everything else above the message box.
- Chats are **tabs**, two of them side by side if you like, and come back the next time. **Go on here** takes up an older conversation.
- Write while the agent works: messages wait their turn, and you can change, move or remove them. Add pictures, quote an answer, or go on in a copy.
- Choose the **model and how much it thinks** for each chat.

**Your own agents**

- **Agents and board…** on the page Agents: make an agent with a role, an account, a folder and a model, give it tasks or chat with it.
- A **personal assistant** has a memory that you can read and change. It suggests what to remember or do next, and nothing happens before you agree.
- A **board** holds tasks until you start them, and shows what came of each. A task can work in a copy of the project that Git makes, with a branch of its own.
- **Planned tasks** can also begin after a session is finished, when a limit is full again, or after a file changed.
- A connected assistant can ask **your own agents**, and agents of other accounts may change files if you allow that too. Everything that was asked is listed.
- `omnigraft ask` has `--model` and `--thinking`.

**Terminals in OmniGraft**

- Open an account or PowerShell in a terminal inside OmniGraft, with tabs and two side by side: **Open terminal in OmniGraft** in an account’s menu, or **Agents > Terminals…**.
- Save commands you need often. Choosing one types it, and you send it.
- Pasting several lines asks first, and closing asks while something is still at work.

**Keeping an eye on agents**

- **What it says it did** compares a finished reply with the commands: whether tests, a build, a commit or a push were really run. It stands beside a finished session and in the conversation, and reads English only.
- **Be asked before a helper agent starts** while little of a limit is left, for Claude Code and Codex. Choose the level under **Settings > Agents**, and the accounts with **Choose accounts…**. Without an answer in 30 seconds the helper starts.

**Tools**

- **Ask an assistant…** about a problem that the health check found or a command that is missing. You read and change the text first, then Claude Code, Codex, Antigravity or Grok looks into it in a terminal and asks before it changes anything. It can also be for a server that you reach with ssh.
- **Files of OpenClaw and Hermes:** if one of these assistants is on your PC, **Tools and skills** shows and saves its instructions, memory and skills. The text from before stays in OmniGraft.

## 0.10.0

**Tools and skills**

- **Skills from the internet.** Find skills on GitHub, see all their files and add one. OmniGraft looks for a newer version only when you ask, and shows what would change first.
- **Update a plugin** of Claude or Grok from the list, in accounts that you added.
- **Put several commands together** into a new one, in your order.
- **Save sets of tools, skills and commands** and give them to other accounts. Connected tools that may have a key in them are left out.

**Usage and cost**

- **Speed and savings…** under **More** shows how fast each model replied, and what helpers, Git branches, pull requests and tools cost. Tips show what the same tokens would have cost otherwise.
- **Hours of your own** for a day and a week. OmniGraft tells you when they are used up and stops nothing.
- **Figures of your own** in the details of an account: a limit you guess where none is reported, or what a command of yours prints.
- **Monitoring systems…** writes limits and token counts into a file for Prometheus and similar programs. `omnigraft metrics` prints them.
- The list you can save has new columns at its end: helper, branch, pull request, tools and seconds.
- The first count after this update reads the records of Claude and Codex once more, so it takes longer.

**Conversations**

- **Map of past work…** shows what each project was about. It counts words on your PC and asks no model.
- A connected assistant can **search your past conversations** if you allow it. Keys and passwords are masked, and hidden conversations stay hidden.

**Accounts and agents**

- **A temporary session** runs an app in a terminal without an account, and deletes its sign-in, history and settings when it ends. Start one from **Add account** or with `omnigraft temp claude`.
- **Only on this network:** choose a network or VPN in the **Terminal options…** of an account, and OmniGraft opens it only while that is on.
- See how much **memory and processor** each session and account needs, also with `omnigraft agents --needs`.

## 0.9.0

**Tools and skills**

- **A page for tools and skills** shows the connected tools (MCP servers), skills, commands, helper agents, plugins, hooks, instructions and memory of every account in one list. Add, test, copy or remove them, and switch them on and off. Connected tools of Codex and Grok are only shown.
- **Hooks**, the commands an app runs by itself, can be added from examples.
- **Settings and permissions…** changes the settings and permission rules of Claude Code in fields, says which value counts, and keeps sets of them for other accounts. Settings of Codex are only shown.
- **Antigravity’s command can go on with paid AI credits** after the limit. This is off until you turn it on there.

**API services**

- **Use another AI service** with the commands `claude`, `codex`, `kimi` and `grok`, such as OpenRouter, DeepSeek or Ollama on your own PC. Add it under **Settings > API services**, and choose it in the **Terminal options…** of an account or once with `omnigraft with`. The sign-in stays as it is.
- Test a service, see its credit, choose which model stands for Opus or Sonnet, and **compare models** with one question.
- **Use in the Claude app…** shows how to enter a service in the Claude app itself.

**Projects**

- **A page for your project folders**, with names, colours and groups. Open one in Explorer, a terminal or your editor, or as an account.

**Agents**

- **Planned tasks…** gives an agent a prompt at a time you choose, once or repeatedly, while OmniGraft runs.
- `omnigraft ask` gives an agent one prompt from a script and prints its answer.
- A connected assistant can **control OmniGraft** if you allow it: see open sessions, open and close accounts, and ask an agent of another account.
- **Remote control from your phone…** starts the one of Claude Code or Antigravity on the account you choose.

**Limits elsewhere**

- **On your phone…** shows your limits on devices in your own network, added with a QR code. Off until you turn it on.
- **Other computers…** adds up what all your computers used, through a shared folder or `ssh`. `omnigraft pc` shows it in a terminal.
- Notifications can go to **a web address of your own**, such as n8n, and also say when an agent waits or has finished.

**Also new**

- An account can open **through a proxy** that runs on your PC.
- What is risky explains itself first and asks you to accept it.

## 0.8.1

- **Updates install while you work in a terminal.** An `omnigraft` session that was open held every update back. Now the update goes ahead, the session goes on with the version it began with, and the next one gets the new version. An update still waits for `omnigraft screen` and `omnigraft mcp`.
- **Choose what Antigravity may do without asking.** Under **Terminal options**, an added account can be set to ask before changes, ask before every step, or only read and plan. Until now this was there for the other apps only.
- **Grok Bot’s limit and conversations.** If you use the Grok Bot app, OmniGraft can show its weekly limit and the newest part of each conversation, as the app last saved them on this PC. Add it under **Settings > Accounts and files > Other folders**. It can only be read there.
- **Settings on several PCs can go through S3**, such as Amazon S3, Cloudflare R2, Backblaze B2 or MinIO, besides WebDAV.
- **Accounts from CC Switch and Cockpit Tools** can be brought in by name, also with `omnigraft import other-tools`. You sign in once more for each.
- **One link for the newest installer.** Each release now also has it as `OmniGraft-Setup.exe`, so that a link to it never gets old.

## 0.8.0

**Going on with another account**

- **Share conversations…** in the menu of a Claude, ChatGPT or Kimi account lets several accounts show the same conversations of this PC, so you can go on with another one when a limit is reached. Each keeps files of its own. When two went on differently, the conversation becomes two. The pins of the Claude app and the order of projects of ChatGPT go along.
- **Share setup…** lets an account use the instructions, skills, extensions and settings of another one, and gives it its own back when you stop.
- The line about which account to use next weighs when a limit resets, and **Open** beside it opens that account.
- **Show in the Claude app** brings a conversation of Claude Code back into the app’s list when it is missing there.
- Where you continue a conversation of Claude Code, OmniGraft says when its cached text no longer helps and the next message costs more.

**Your accounts**

- **Your accounts open again after a restart** of Windows, if you turn it on.
- **Removed accounts go to the Recycle Bin**, and **Settings > Storage** or `omnigraft restore` brings one back with its sign-in.
- **Use a folder you have** also takes the folder of Claude Code or Codex. **Move its files…** puts the files of an account on another drive.
- An account can have **a picture**, also on its shortcuts and taskbar button, its name in the window title, and its own refresh interval. A new name now also reaches desktop shortcuts and pinned buttons.
- **A preferred account** of each app opens when you name none.
- Accounts can use **an API key or a setup token** instead of a sign-in. It is kept encrypted.
- **Google Cloud project…** keeps the project a company signs in to Antigravity with.
- **Keep this sign-in as an account…** moves the login of your usual ChatGPT to an added account.
- Accounts of codex-auth, caam, claude-swap and codex-switcher can be brought in too, also with `omnigraft import other-tools`.
- **Open terminal in Linux** starts a command inside Linux on Windows as an account.
- **Settings > Accounts and files > Programs** chooses another copy of an app or command, and the folder of your usual Claude or Codex settings.

**Knowing what is going on**

- OmniGraft says when an account was signed in by somebody else, when two entries are the same account, when one is open twice, and when your usual account changed.
- The details always show whether the app and the command are signed in, and which organisation or workspace it is.
- Accounts that a service blocked or wants verified are marked, with a button to its help page.
- **Other folders** also shows the limits of Codex sign-ins, from what Codex noted there.
- **Usage and chats online…** opens chatgpt.com for a ChatGPT account in a window of OmniGraft.
- **Your public address and speed** in **Settings > Windows and updates**, only when you choose **Look up**.

**Safety**

- **Lock OmniGraft** with a password of its own, Windows Hello or both. It hides the window and protects no files.
- **Login protection** lets only your Windows user read the logins of your accounts.
- **Check for problems** can remove a saved key that overrides an account, with a way back.
- Backups can keep **sign-ins**, encrypted for your Windows user, and put **a second copy** in a folder you choose. A file for another PC can now hold logins of the commands of Claude, Kimi and Grok too.
- **Login file…** shows and changes the login file of ChatGPT, and **Repair command sandbox…** has ChatGPT set up its protected area anew.
- Settings on several PCs can also go through **a WebDAV service**, such as Nextcloud.
- **Storage** can delete the cache of Kimi from npm.

**Fixed**

- The notice about the end of a sign-in to Claude Code said that using it would extend it. It doesn’t, so sign in again before that day.

## 0.7.52

- **Links that open ChatGPT can go to the right account.** Buttons on websites that open ChatGPT, and the way back after connecting a service or paying, always brought up your usual one. OmniGraft can now ask which open account is meant, as it does for Claude and Antigravity. Turn it on under **Settings > Accounts and files > Links from your browser**, or on the **Accounts** page once you have a second ChatGPT account. If Windows then shows a small window, click **OmniGraft** and **Always**.
- **Links that open Claude Code can go to the right account.** They open a new terminal, which always used your usual account. OmniGraft can now ask which account it should use. The folder and the words from the link are there as before, and nothing is sent before you press Enter. It has a switch of its own beside the others.
- **A Grok or Kimi that had just started is recognised.** Now and then OmniGraft looked at one in the instant it started, took it for a part of Windows, and left it out until OmniGraft was restarted.

## 0.7.51

- **Links that open Antigravity can go to the right account.** The end of a sign-in, and buttons on websites that open Antigravity, always brought up your usual one. OmniGraft can now ask which open account is meant, as it does for Claude. Once you have a second Antigravity account, the **Accounts** page offers it. If Windows then shows a small window, click **OmniGraft** and **Always**.
- **Settings > Accounts and files > Links from your browser** now has both switches, for Claude and for Antigravity. Each is off until you turn it on.
- The window you choose for a link now comes to the front. It often stayed behind the browser.

## 0.7.50

- **ChatGPT and Antigravity accounts open again after an update.** An update there closes every open account, just as with Claude, and usually only your main one comes back. OmniGraft now opens the others again and says so on the **Accounts** page. If your main account doesn’t come back after an update of Antigravity, you get an **Open again** button instead, because OmniGraft can’t tell then whether you closed the accounts yourself.
- **A warning before you update.** When an update of ChatGPT or Antigravity waits, at least two of its accounts are open and one is at work, OmniGraft names that account on the **Accounts** page and in one notification. It goes away once the work has finished. You don’t get it while conversations are turned off in the settings.
- **Settings > Accounts and files > Open my accounts again when an update closed them** now counts for all three apps.

## 0.7.49

- **Sign-ins of Claude in the right account, set up in two clicks.** Once you have a second Claude account, the **Accounts** page offers to ask which account a sign-in with Google, a company or an emailed link is for. Windows then shows a small window: click **OmniGraft** and **Always**. Until now you had to find a switch in the settings and then CLAUDE in Default apps.
- **Settings > Accounts and files > Ask which Claude a browser sign-in is for** opens the same window of Windows as soon as you turn it on.

## 0.7.48

- **Update Claude while nothing is at work**, in **Settings > Accounts and files**. An update closes Claude in all your accounts at once, even in the middle of a task in another account. With this on, Claude stops updating itself, and OmniGraft does it once no session of Claude Code or Cowork has been at work in any account for about an hour and nobody has used the PC for 10 minutes. Your accounts open again afterwards. Off at first.
- If there is no such moment for a week, OmniGraft tells you, so that security fixes don’t wait unnoticed.
- After an update of Claude, your accounts open again at once, also while the PC is locked. Until now they waited until you unlocked it.
- **Update Claude only when I ask** now says that a Claude that is already open follows it only after you close and open it again.

## 0.7.47

**Claude**

- **Chats, projects and artifacts online…** in the menu of a Claude account opens claude.ai in a window of OmniGraft. You sign in once for each account, then list, search, share, rename and delete there on the site’s own pages. OmniGraft reads nothing from the page. Google often refuses its sign-in in such a window; going on with your email address works.
- **Look for a newer version** under Claude on the **Accounts** page gets the newest Claude from Anthropic and installs it. It asks first, closes your open accounts without force and opens them again afterwards.
- Accounts that are still open in an older version of Claude or ChatGPT say so, and **Restart…** is for just those.
- **Update Claude only when I ask**, in **Settings > Accounts and files**, stops Claude from updating itself in the middle of a task. Windows asks for an administrator, and security fixes wait too.
- After an update of the older `.exe` version of Claude, your accounts are opened again too.
- **Ask which Claude a browser sign-in is for**, in **Settings > Accounts and files**: a sign-in with Google, a company or an emailed link then reaches the right account. Off at first.
- The details of a Claude account say whose the app’s sign-in and that of Claude Code are. When they are of different people or organizations, they show the limits of both.
- Fixed: a taskbar button of an account could open the shortcut of Claude Graft instead of OmniGraft’s.

**Commands and agents**

- **Sign in to Claude Code…** and **Sign in to agy…** no longer need a terminal. You only see the page in your browser.
- You are told 3 days before your sign-in to Claude Code ends.
- A missing command has a button **Install…**, and OmniGraft says when a newer version of a command is out.
- **Agents** also lists the open sessions of Antigravity’s command `agy`: which work, are done or wait for you. Those of the Antigravity app aren’t listed.

**Limits on your screen and phone**

- **Widgets on the desktop**, in **Settings > Look**: the lowest limits, one account, a single figure or the past of a limit, behind all other windows.
- The panel with rings can also stand at the top or bottom edge, in three sizes, with figures or without.
- **Name the account in front**, in **Settings > Look > By the clock**: the icon’s hint and menu begin with the account whose window you are using. The icon can show that account too.
- **Send limit notifications to a messaging service**, in **Settings > Notifications > More**: ntfy, Telegram, Discord or Slack. Off until you set one up.

**Dictation**

- **Names and words** corrects how names are written, **Spoken shortcuts** types a longer text for a few words, and **Tidy up the words** leaves out “um”.
- **Hands-free**: press the key once to begin and again to end.
- **Type it in English** translates on your PC what you say in another language. It hasn’t been tried yet with a person speaking.
- **Keep what I dictate** saves past dictations on your PC, to copy one again or to see how fast you speak. Off at first.

## 0.7.46

- Fixed: OmniGraft’s check of Antigravity’s limits could open Google’s sign-in page every 10 minutes, for example after a while without internet, although you were still signed in. The check can no longer open anything, except with an `agy` installed through Scoop or Chocolatey. The figures come back by themselves once the connection does.

## 0.7.45

- Fixed: during an update of OmniGraft, the taskbar buttons of open accounts came together under one, then parted and flickered. They now stay as they are.

## 0.7.44

- **Agents** also lists the open sessions of Kimi and Grok: which work, have finished or wait for you, with their last steps and the way to their window. The count in the menu, notifications, dots on the taskbar, keeping the PC awake, warnings about agents and `omnigraft agents` cover them too.
- Answering Kimi and Grok or sending them a message isn’t possible from OmniGraft, because neither app has an official way into an open session. The page says so. That Grok needs a permission shows after about half a minute, as Grok may decide by itself until then.
- Notifications about Kimi can be turned off in **Settings > Notifications**, like those about the other apps.
- **Kimi’s own web page**: **Open web page of Kimi Code** in the menu and the details of a Kimi account that you added starts it and shows it in your browser. **Stop web page…** ends it. It needs Kimi Code 2.7 or newer, and was tried with a stand-in, not with a real Kimi yet.
- The page can be reached only on this PC, and the address given to the browser works once. It doesn’t start while another Kimi runs as this account, as both could renew the sign-in and the account could be signed out.
- The page ends with OmniGraft. Quitting or updating by hand asks first, and an update that installs by itself waits.
- Not for the sign-in you already had: Kimi’s desktop app and editors use it too, and OmniGraft can’t tell whether one of them is open.
- An account with a permission level under **Terminal options**, such as **Only read and plan**, or with `--plan` among its options gets no web page, as the page wouldn’t keep to that. OmniGraft says so and names the way on.
- **Continue a conversation in another app**: an open conversation has a button **Continue in another app…**, such as from Grok to Claude. It shows first what goes along, about how many tokens that is, and what is lost. Then it saves a record in the project’s folder, copies a first message and opens a terminal of the account you chose. You look through it and send it yourself, and the other app gets nothing before that. If a program such as OneDrive keeps the project’s folder the same elsewhere, it copies the record there as soon as it is saved. OmniGraft warns you when the account starts with options that can let it work without asking. It also says when it finds what looks like a key or password in what goes along.
- **Delete and restore conversations of Kimi and Grok**: with their helper agents, and **Show > Deleted** brings them back. One that is open, or where that can’t be told, is left alone. An editor such as VS Code only counts as open when it has Kimi’s extension or OmniGraft can’t tell. A copy that Grok saved at xAI isn’t deleted.
- **Continue a conversation of Kimi or Grok as a copy**: **Resume as a copy**, or `omnigraft resume kimi <name> <id> --copy`. The old one stays as it is.
- **Copy a conversation of Kimi to another account**: the copy has an ID of its own, so the two never mix. Rights given in the session and instructions of an organization stay behind.
- When a restored conversation went on meanwhile, the earlier versions of its files are listed under **Show > Deleted** too, with **Show folder** and **Delete for good**.
- **Files made in a conversation**: an open conversation has a button **Files** that lists what it wrote or changed, by folder, and says which files changed since or aren’t there. Texts, pictures, PDF and Office files open in their own program, which decides what it loads. All others are only shown in their folder. Works for all five apps. Files that a command made or changed can be missing.
- A file on another computer is looked at only after you agree, also when a link leads there. Nothing goes through a link that OmniGraft can’t read.
- **Use a Kimi or Grok folder you already have**: if you made a data folder for a second account yourself, choose it under **Add account > Use a folder you have…**. OmniGraft first shows what is in it, then uses it where it is. It never moves, copies, cleans or deletes the folder, also not when you remove the account. So its conversations can’t be deleted there, or copied from or into it. The command can do it too: `omnigraft add kimi <name> --folder <folder>`.
- **What works with which app**: [one page](docs/what-works.md) shows each feature for all five apps, and why something isn’t possible for one.
- The folder for settings on several PCs can’t be one of an account any more, also not through a link.
- A change to the list of accounts or to a setting no longer waits while OmniGraft or its command reads the file. With several reading at once, it could end with “Another OmniGraft is busy”.
- If the PC loses power while OmniGraft writes the settings for several PCs, the unfinished file no longer stays in the shared folder for good.
- A conversation you copied to another account counted twice in every sum over your accounts. It now counts once: in the total, the columns, models and projects, the calendar, the shared picture, the budget with its warning, in `omnigraft tokens` and in what Claude or Codex look up here. Each account still shows what it holds, and a line says so where the accounts then add up to more than the total. Nothing is counted anew for this.
- **Resets that came early**: the closer look at a limit and `omnigraft limits` say when a limit had room again before its reset was due, with how much was left and when it was due. It goes only by OmniGraft’s own readings, needs the readings before and after to agree, and leaves out a change of plan or person, a raised spending limit and a saved reset that was used. For Claude it adds that a new plan would look the same, as the sign-in on this PC can still name the old one. Antigravity doesn’t name the plan, so nothing is said about it.
- When one percent of a limit seems to buy less or more than before, the figures behind it stand beside it: what it cost before and since then, and how many windows were compared.
- Two new notifications under **Settings > Notifications**, both off: when a limit resets before its time, and when one percent of a limit seems to buy less or more. The second counts your new chats every 6 hours. No service is asked for either.
- **Faults of Kimi and Grok**: the list of accounts, `omnigraft status` and a connected assistant now also show what Moonshot AI and xAI report on their public status pages, `status.moonshot.cn` and `status.x.ai`. As for Claude and ChatGPT, the list asks only while it is on screen and has an account of that app, at most every 10 minutes and without a sign-in. The switch under **Settings > Limits** counts for all of them. Kimi’s titles are in Chinese.
- **Commands…** no longer starts an update of `kimi` or `grok` while a session of it is open, or while Grok’s server in the background would make WinGet or npm fail, and says so beside the button. It goes by the program’s file, so others of the same name don’t count. When Windows doesn’t say what runs, it updates nothing and gives you the line to run. After an update of Kimi it says that a new version is put in place when `kimi` starts next.
- **Settings > Storage** tells conversations, extensions and app files of Kimi and Grok apart. Before, all of it was **Other**. **Storage** deletes nothing in these folders.
- The docs list the plans of Kimi and Grok, with prices and dates from the makers’ public pages.
- In a project of the Claude app, the title of a conversation is what you wrote, and no longer the text that the app puts around it or begins with.
- Fixed: after an update of OmniGraft, the taskbar button of an open account could show OmniGraft’s icon instead of its own.

## 0.7.43

- **Continue stopped sessions**: after a crash, a restart of Windows or a closed terminal, a line under **Agents** says how many sessions were cut off at work. **Continue…** lists them, with those that stopped at a limit and whether there is room again, and opens the ones you choose, each in a terminal, as its account and in its folder. OmniGraft sends nothing: write to it there to go on.
- A session that would go on by itself isn’t opened from there and says why, such as one of Codex with an active goal or waiting messages, one of Claude Code with a goal, or one of Kimi or Grok with a task whose time may have passed. When OmniGraft can’t tell, it isn’t opened either. When tasks that you scheduled inside a session start later, its line says so before you choose it.
- A session is only listed when the app’s own files show both that its work was cut off and that nobody has it open, for Claude Code, Codex, Kimi and Grok. One that went on as a copy is left out. OmniGraft looks again right before it opens one, and asks before it opens one a second time. A stop at a limit is known for Claude Code and Codex. Antigravity isn’t listed, because opening it can go on with the work by itself.
- `omnigraft stopped` lists the same in a terminal, also with `--json`.
- **How long the cached text is kept**: for a session of Claude Code that has finished or waits for you, **Agents** says when its cached text runs out, after which the next message costs more. `omnigraft agents --json` has the time as `cachedUntil`. The records of the other apps don’t say it.
- **Agents** no longer lists a session of Codex as working when it was cut off and another Codex still runs. The list of agents, what agents left running and the stopped sessions now go by one rule for whether a session of Codex is open.
- Grok started as `agent` or `gork`, and Kimi and Grok as WinGet installs them, are now seen as such before a program that was left running can be stopped, a stopped session is opened or an account’s folder is moved. Other programs with these names, such as the older Kimi command, no longer count as Kimi Code or Grok Build.
- **Daily share of a limit**: **Limits in detail** says how much of a weekly or monthly limit you can still use today so that it lasts until the reset, and how much of today’s share is used. It takes that from OmniGraft’s own readings, and says since when it knows.
- **Working days** under **Settings > Limits** leaves out your days off. At first every day counts. The choice goes along to your other PCs with the other choices about limits.
- `omnigraft usage` has a new last column, TODAY, and `--json` has `today` for each limit that is longer than a day.
- Fixed: after an update of OmniGraft, open accounts could share one button in the taskbar, such as Claude and ChatGPT. Each gets its own back a moment after the update.
- Where the command of Kimi or Grok is missing, OmniGraft names it, such as “Kimi Code (command not found)”. It no longer says that Kimi isn’t installed while the Kimi app is open.
- When the Kimi app for Windows is found, OmniGraft says so, and that it can’t open it as an account yet. Accounts here are of Kimi Code, which has its own sign-in.
- Add account has a button that shows how to install the command of Kimi or Grok. Nothing is installed by itself.
- Add account keeps its buttons in view with large text on a small screen.

## 0.7.42

- **A closer look at one limit**, under **Usage and cost > Limits**: choose a limit to see which projects and chats used the most of it since its last reset, what one percent of it buys and how full earlier windows were. Nothing is looked up before you choose one, and no service is asked.
- The shares are of what was counted on this PC, never of the limit, because services don’t say how they count models or what you used elsewhere.
- What one percent buys is an estimate in tokens and list price, with its range and the number of windows it rests on. It takes 5 windows, and says why when it can’t be made. It also says when one percent seems to buy clearly more or less than before. After a change of plan that OmniGraft noticed, it goes only by the windows since then.
- What was surely used with another sign-in is left out, and what can’t be told is said. For Claude, the lists of its windows say whose a chat is, also when several Claude accounts are in use. That can’t be told of what Claude Code itself wrote or of a chat that was deleted in the app, so there is no estimate for the time in which they were used.
- A conversation you copied to another account counts once. If chats of another entry or of a folder you added may have used the limit too, a line says so, and there is no estimate for that time.
- For this, the name of the plan is now kept with each reading in the history of limits on this PC.
- `omnigraft limits` shows the same in a terminal, with `--json` for other programs.
- The first count after this update reads the saved Claude chats once more, to note where each reply was made. Counts of chats that are gone stay.

## 0.7.41

- **Find keys and passwords left in conversations**: **Look for keys and passwords…** above the list of **Conversations** looks through the conversations of Claude, ChatGPT, Antigravity, Kimi and Grok, with helper agents, attached files, long output and what was taken back, for keys, tokens, private keys and passwords. It does so only when you ask and only on this PC. Nothing is sent, and no key is tried out.
- What is found is always masked, and the title of its conversation is shown only as far as it is surely harmless. From each find you get to its place in the conversation, read what to do, and can mark it as harmless. What was found is forgotten when you close the window.
- **Finding nothing is no proof.** Few false alarms count more than finding everything, so only known kinds are found, and what looks like an example is left out. Not found, for example: a password in a sentence or behind `-p`, one in `Authorization: Basic`, an Azure key outside a connection string, an AWS key behind `--aws-secret-access-key`, and anything in pictures.
- **“Nothing found” never hides a gap.** All files in the folders where the apps keep conversations are read, also those that belong to no listed conversation. The result counts each file and folder that couldn’t be read to the end and each link that wasn’t followed. Of a file beside a conversation only the first 64 MB are read. Pictures, sound, films, PDFs and archives are left out without being counted, and so is what lies outside these folders. The search was only tried with made-up conversations, not with real ones.
- `omnigraft secrets` does the same in a terminal, with `--json` for other programs, masked too. It returns 3 when something was found, 4 when nothing was found but not everything was read, and 0 otherwise.

## 0.7.40

- What you are typing in Settings, such as words to warn about or a colour of your own, is no longer lost when OmniGraft refreshes the usage at that moment. Other changes that come from outside don’t write over it either.

## 0.7.39

- **What agents left running**: when a development server or another program that an agent started still runs although the session has ended, a line under **Agents** says so. **Look at them…** shows each with its folder, since when it runs, its memory and its ports, and stops what you choose, after asking. Nothing is stopped by itself.
- **Stop…** is only there for console programs that OmniGraft saw the agent start, when it finds no use of them: the session is over, no agent works in the same folder, nothing is connected to their ports or pipes, no window or terminal tab shows them, and nothing below them would have to stay. Otherwise the reason stands there instead. OmniGraft can’t see every use, so the question says so, names every program that ends, and asks again when more has come in since. When ChatGPT, Antigravity or the Claude app is open, the question says first that OmniGraft can’t see whether it uses the program. What an agent starts while OmniGraft isn’t looking can be missing.
- `omnigraft programs` shows the same in a terminal, also with `--json`, and `omnigraft programs stop <number>` stops one after you agree. Of what a program was started with, only the name of its script is shown.
- A use now and then, by something that doesn’t stay connected, can’t be seen, and neither can agents inside Linux (WSL).

## 0.7.38

- **Several PCs** under **Settings > Backup and reset** keeps your settings the same on them, through a folder that OneDrive, Dropbox, Google Drive or another program of yours keeps the same. It is off at first, and OmniGraft itself sends nothing.
- You choose what goes along and see first what would change, and whether you would be told less. Accounts, sign-ins, emails, conversations, programs and folders never do, nor do hidden names or choices about agents, the internet or updates. Quiet hours, muted apps, apps left out of the list and how often usage is read go along only if you tick them.
- Changes made on two PCs are both kept. When the same choice was changed on both, the later change counts, OmniGraft says so, and you can put back what was here before for 30 days, also after you turn this off.
- What OmniGraft tells you about changes from another PC stays until you dismiss it, also when an update restarts OmniGraft, and is in **Past notifications**. While a dialog is open or something you typed isn’t saved, such changes wait.
- An update that installs by itself waits until a change of yours is noted for your other PCs, and while the page still says what came of something you did there.
- Before `omnigraft settings install-updates on` changes anything, it now says that an update also installs when the window was left behind others for an hour, as it does since 0.7.36.

## 0.7.37

- Nothing looks or works differently. This version changes how OmniGraft keeps its texts inside, so that later versions can build on it.

## 0.7.36

- **A forgotten window no longer holds back updates**: with **Install updates by itself** on, an update now also installs when the window was out of sight behind other windows, or on another virtual desktop, for an hour. OmniGraft comes back behind the same windows, without taking the keyboard, and with the same page, position, search, filters and choice. If you come back to it in the last moment, it opens in front.
- Text that you typed and didn’t save, an open dialog, a message that only this run can show, such as a copy that failed, or anything that a restart would cut off still holds the update back. A window that shows even in part stays as it is, and a screen that is gone or changes begins the hour anew.
- An update that installs by itself also waits, for a day at most, while a notification that offers to open an account is there.
- Leaving **Settings > Storage** in the very moment that its measuring ended could close OmniGraft with an error. That no longer happens.

## 0.7.35

- **Reset calendar**: the tab **Limits** of **Usage and cost** shows when limits reset and plans renew, for all accounts on one time line or as a list by day, for 24 hours, 7 days or 30 days. It says how old a reading is, and which accounts have no known reset and why.
- **Save as calendar file…** there saves the dates and a year of renewals for Outlook, Google Calendar and others. With names hidden, the file has none of them.
- `omnigraft resets` shows the same in a terminal, also with `--json`. It asks no service.
- **One notice when an account can be used again**: OmniGraft tells you once, when every limit that stopped the account has room again, and no longer for each limit. **Open** in the notification opens the account. One that was held back in quiet hours is told only if it is still true: the same person is signed in, nothing is unpaid or stopped, and there is still room. Groups of models of Antigravity are told one by one.
- For Grok, the calendar says when Grok wrote its figures down, and says nothing of a use since then that OmniGraft hasn’t seen. Old figures say nothing about an account that can be used again.

## 0.7.34

- Tokens and cost of Kimi and Grok: what each account used on this PC, by day, model, project and conversation, in the charts, the export, the budget, beside the price of your plan, in `omnigraft tokens` and for assistants. Read only from the numbers that Kimi Code and Grok Build save themselves.
- For Grok, **Usage and cost > Limits** also shows the tokens since its limit last reset, beside what was left when you last used it.
- Prices of the Kimi and Grok models from the makers’ lists. A name that stands for changing models, such as `kimi-for-coding`, has none: type one, or say which model it costs the same as, under **More > Prices and currency**.
- What you really used in Kimi and Grok can be higher. Kimi doesn’t save requests that were stopped or failed, and those whose tokens it only estimated are left out. Grok saves numbers only since version 1.0.14, not for shortening a conversation, and those of a stopped turn only if another one ends before you close it. Where Grok itself marks a count as too low, the sums end in `+`, the budget says “at least”, and the exported file says it in a new last column, `is_at_least`. Where nothing was saved of what was used, OmniGraft says so and never shows zero.
- **Conversations** also lists those of Kimi Code and Grok Build that are on this PC. Read and search them, open their helper agents with the tokens of each, save them as a page, text or picture, and give them names and tags of your own.
- Continue a conversation of Kimi or Grok in a terminal, as the account that holds it and in the folder it belongs to. `omnigraft chat` and links to conversations work with both too, and so does `omnigraft resume`, but only in that folder.
- Of what you sent to Kimi or Grok, only what you typed is shown as yours. Texts of skills and hooks, reminders and scheduled tasks are left out or marked as added by the app.
- OmniGraft only reads what Kimi and Grok keep. It doesn’t copy, delete or pack their conversations, and doesn’t continue them as a copy or in another folder.
- Not tried with real accounts of Kimi and Grok yet. It follows the source their makers publish, and newer versions may save things in another way.
- All prices were compared with the makers’ lists again on 27 December 2026.

## 0.7.33

- The limit of Grok: what is left of the week or month, its reset and the plan, wherever limits are shown. OmniGraft reads it from what Grok has written down itself, so nobody is asked, the sign-in isn’t used, and it works offline.
- Grok’s figures are of when you last used it, and say “As of” with the time. Old ones cause no notification, forecast or icon by the clock. Without any, the account says why and never shows zero.
- A figure shows only when it is certainly of the sign-in that is there now. After another person signs in, close the Grok windows that were open before, open Grok again and use it once. A sign-in without an email address, such as an API key, shows none.
- `omnigraft usage` lists Grok if you have it, and `--json` then gives the time of its figures as `asOf`. `omnigraft check` says of when the figures are when they are not of just now.
- **Tell me about Grok** under **Settings > Notifications** turns its notifications off. It shows only where Grok is.
- Not tried with a real account of Grok yet. The limits of Kimi can’t be read yet, as the only way could end a sign-in that another Kimi uses.

## 0.7.32

- Kimi and Grok: keep several accounts of the commands `kimi` (Kimi Code) and `grok` (Grok Build) side by side. Add one, sign in to it in a terminal, and open it there. Limits, tokens and conversations of the two come later.
- The Kimi or Grok sign-in you already have is in the list by itself. It is used where it is and nothing is copied, as two copies would sign each other out.
- An account of Kimi is signed in at kimi.ai or kimi.com, as you choose.
- Variables such as XAI_API_KEY that would answer for the wrong Kimi or Grok account are left out when one you added starts, and OmniGraft says so.
- The `omnigraft` command, `omnigraft screen`, Tab, short commands and terminal options work with Kimi and Grok. New: `omnigraft login kimi <name> --region global` or `mainland-cn`.
- The files of a Kimi or Grok account can’t be deleted while its command still runs. OmniGraft says so and deletes nothing.
- The health check tells when a variable of Kimi or Grok on this PC changes which account or address their commands use.
- A file with exported accounts of Kimi or Grok needs OmniGraft 0.7.32 or newer on the other PC. An older one asks for an update. Files without them can be read as before.
- A long email in the list of accounts ends with “…” in a narrow window or with large text, and shows in full when you point at it.
- Not tried with real accounts of Kimi and Grok yet. If something doesn’t work, please report it under **Settings > Help and about**.

## 0.7.31

- With **Install updates by itself** on, an update that is ready says what it waits for, such as a window of OmniGraft that is still open behind others, and what you can do: restart now, or close or minimize the window for 5 minutes. It stands below the menu, under the mouse at the icon by the clock, and in the notification that comes after a day.
- When Claude's service doesn't allow a sign-in to read limits for its organization, the account says so in plain words, with what to check, instead of “error 403”. Claude doesn't give the cause, so OmniGraft doesn't guess it.

## 0.7.30

- A version for PCs with an ARM processor, such as a Snapdragon: an installer and a portable copy, with updates of their own. If you have the other one there, install this over it. Accounts and settings stay. Dictation works there too.
- **Get test versions** under **Settings > Windows and updates**: get versions before everyone else. Turn it off at any time: OmniGraft then keeps the version it has until a newer one is out for everybody, and never goes back to an older one.
- OmniGraft needs less processor time, and gives memory back once all its windows are closed, also the panel by the clock.
- **Low-resource mode** under **Settings > Windows and updates > Performance** looks less often in the background and frees the memory of dictation sooner. The line says what then comes a few seconds later.
- **Use graphics acceleration** in the same place: turn it off if a window flickers, stays black or shows wrong colours.
- On a PC with an ARM processor, OmniGraft also finds a `codex` that npm installed for a Node.js made for Intel and AMD.
- `omnigraft settings` also has low-resource mode, graphics acceleration and test versions, and `omnigraft update` also finds test versions once you get them.

## 0.7.29

- `omnigraft settings` lists, shows and changes about 60 settings from a terminal, also in older consoles. An open OmniGraft uses the change at once.
- `omnigraft update` looks for a new version, and `omnigraft update install` has the open OmniGraft install it. It never ends a session in a terminal for that, and installs nothing while something is under way or a dialog is open in the window.
- `omnigraft screen` shows your accounts, their limits and the settings on one full screen in the terminal, for the keyboard: open, close, add, rename, tag, move, read again, change a setting, hide names and update. It says which of them share one account's limits.
- Tab completes the settings and their values.

## 0.7.28

- Colour schemes under Settings > Look: Sea, Forest, Dusk, Sand and Slate, each with a light and a dark look. All windows follow at once.
- Colours of your own for the background and for what stands out. OmniGraft uses the nearest shade on which text can be read, and says which. An accent that looks like a warning leaves the bars of limits blue.
- Theme files: save your colours in a small file, or open one. It holds two colours, and nothing else in such a file is ever used. Opening one can be undone.
- A window background of your choice: same as Windows, see-through, one colour, or a picture of your own. The picture is shown pale or dim so that text can be read. OmniGraft keeps a small copy and never changes your file.
- See-through windows have one colour while transparency effects are off in Windows, the battery saver is on, or over Remote Desktop, and always in Windows 10 and in Windows 11 before version 22H2. The setting says why.
- The example of colours in Settings also shows a button, text, a link and a warning.

## 0.7.27

- Updates that install by themselves no longer wait for a window that you minimized. OmniGraft then comes back minimized, as you left it.

## 0.7.26

- Tab completes `omnigraft` in PowerShell right after installing. The installer adds one line to your PowerShell profile, where PowerShell reads one, and OmniGraft says so. An update doesn't add it: there, one switch under Settings > Windows and updates does.
- The same switch takes the line out again, and so does uninstalling. Nothing else in the profile is changed, and once you took it away, no installation adds it again.

## 0.7.25

- A setup guide on the first start: it finds which apps are installed and signed in, and shows what is still missing, above your accounts. Close it at any time. Settings > How to use OmniGraft shows it again. It also comes after you erased everything.
- Help inside the app: nine short pages with steps under Settings > How to use OmniGraft. F1 opens the one about the page you are on, and you can choose another key.
- A small info button beside settings that need more words, such as Show the pace.
- Warnings where you let agents be answered from OmniGraft and where you choose a program of your own to run.
- Open the demo from Settings, with made-up accounts in a situation you choose, such as an update, an error or no apps. It is a program of its own and never touches your accounts. Its windows say that they are the demo, also the panel by the clock and the mini window.
- Closing the window of the demo ends it. It no longer stays by the clock.

## 0.7.24

- **Stay offline**: one switch under Settings > Windows and updates > Internet stops all that OmniGraft itself asks the internet for. Each place says why nothing is read, and old figures stay. The download of an update goes on once you are online again.
- **Your own proxy** for what OmniGraft reads itself, with exceptions, a name and a password, or no proxy at all. **Test** says beside the button whether the connection works, and which sites were asked without the proxy. The limits of ChatGPT and Antigravity are read by the commands of these apps, which don't use it.
- **Hide the icon by the clock**: OmniGraft then stays in the taskbar when you close its window. The icon comes only for as long as a notification is shown, and **Quit OmniGraft** stands below the switch.
- What works only while OmniGraft runs, such as alerts and daily backups, offers beside its own switch to start OmniGraft with Windows. It asks once for each.
- While your settings can't be read, OmniGraft and the `omnigraft` command connect to nothing until they know whether they may. After a damaged file, that is when you choose it.
- Ctrl+K can cancel dictation and copy the dictated words. While there are words to copy, **Settings > Dictation** has a button for it too.

## 0.7.23

- Updates can install by themselves, when no window of OmniGraft has been open for 5 minutes and nothing would be cut off. OmniGraft then comes back by the clock, without a window. This is off until you turn it on under **Settings > Windows and updates**.
- Each version is tried once by itself. If it can't be installed, a notification says so and it waits for you.
- The notification about a new version has buttons to install it or to be asked again tomorrow, and shows the progress of a download, which can be cancelled. It stays away while the window in front shows the update.
- A small dot on the icon by the clock says that an update waits. Letters and numbers there make room for it.
- `omnigraft` can be typed in every new terminal right after installing. For this the installer adds one folder at the end of your PATH, and OmniGraft says so. Once you take it away, no update or installation adds it again.
- A switch takes the command away or adds it again: **Settings > Windows and updates > Type omnigraft in every terminal**.

## 0.7.22

- Fixed: when Claude refused to report limits, OmniGraft asked again after two minutes, and Claude then said it got too many checks. A refused account is now asked again after 30 minutes, or when you choose **Refresh**.
- Fixed: a request to wait no longer hides why the account was refused, such as **Payment overdue**.
- Fixed: waits no longer grow up to an hour for an account that is refused again and again.
- An overdue payment is recognized in more of Claude's answers, and the log names the short reason of a refusal.

## 0.7.21

- A Claude account whose payment is overdue is marked **Payment overdue**, and says where to pay, instead of "error 403". The mark goes when Claude reports its limits again.
- When Claude refuses a usage check for another reason, the short name of the reason stands beside the error number.

## 0.7.20

- Choose how numbers and prices are written with **Settings > Look > Show numbers as**, such as 1,234.56, 1.234,56 or 1 234,56, whatever Windows has. It holds everywhere in the window at once. Exported files and the command line stay as they are.
- Prices, rates and budgets are read the way numbers are shown. If a number could mean two things, such as 1.234, OmniGraft says so and shows how to type each.
- Choose the font and the space between lines under **Settings > Look > Font and line spacing**, with an example beside them. **Put both back** returns to the original. A backup takes the font, the spacing and the form of numbers along. If a font isn't on the other PC, the original is used and the setting says so.
- Other accounts open while the files of a removed account are deleted, however long that takes.
- After erasing stopped, accounts open again even when another program holds OmniGraft's note about it.
- Signing out of Windows or quitting no longer waits while erasing only looks at everything once more.
- Conversations say why they weren't read while OmniGraft erased, and are read when you come back to the page.
- A missing list of accounts is noticed also when an account was added before OmniGraft looked. Missing tags, initials, colours and choices for the apps' own accounts are noticed too.
- A missing file is said once when OmniGraft starts, also when the daily look noticed it first, and again if it is lost another time. Daily backups go on the next day once there is a list again. The last good backups from before up to four damages stay until you restore one.
- A restore begins a new list when the old one is missing and none of its accounts can come back.
- A backup that wasn't written well never replaces a good one.
- An account that erasing left without its place comes back under a free name when a new one has its name. Its project folders and short command stay with it.
- Settings and kept conversations go back to their place when the last step of erasing can't go on.

## 0.7.19

- Back up your choices and your list of accounts under **Settings > Backup and reset**: to a file, or by itself once a day when something changed. The last seven daily ones are kept in OmniGraft's folder, and you can turn them off. A backup never has sign-ins, passwords or conversations. It is a readable file with the names, tags and notes of your accounts.
- Restore a backup after you see what would change. No account, folder or sign-in is removed, and an account whose folder is still here comes back with it. If your settings or your list of accounts are damaged or gone when OmniGraft starts, it says so and keeps the last good backup. **Undo** takes back the last restore, also after days, and keeps what was counted for accounts that came with it. When your list was damaged and there is nothing to go back to, the window says so before you restore.
- Reset the settings to their beginning, with a list of what changes and an undo. Accounts, sign-ins and conversations stay.
- Erase everything OmniGraft has stored, for a fresh start or before you uninstall. You see by name what goes and have to type a word. Accounts and OmniGraft's own files go into the Recycle Bin, and its entries in Claude Code, Codex and Windows are taken out. The apps' own accounts and files that aren't from OmniGraft stay.
- Erasing starts only when all of it has room in the Recycle Bin beside what is in there, as Windows would delete the oldest things in a full bin for good. If not, OmniGraft says how much is missing. It never empties or enlarges the bin.
- If you quit, sign out of Windows or lose power while it erases, the next start says what went and what stays, and erases nothing more until you ask again. No account that you added can be opened while it erases.

## 0.7.18

- Open **Usage and cost**, **Conversations**, **Agents** or **Subscriptions** in a window of its own: right-click the page in the menu, press Ctrl+Enter on it, or type its name after Ctrl+K. The main window says where the page is and brings it back. Each window remembers its place and size, and those that were open when you quit are open again the next time.
- With more than one screen, choose where the window opens: **Settings > Windows and updates > Window and icon > Screen the window opens on**. If that screen isn't there, the window opens on one that is, and your choice stays.
- Lists of screens now say on which side each one is, also for the rings at the edge.
- A session you stop under **Agents** is gone from the list at once. Before, it could stay for about two seconds.
- Accounts that Claude closed also open again after you unlock the PC when it updated itself more than once meanwhile.
- An update no longer stops with “The omnigraft command is still running in a terminal” when only OmniGraft itself was looking at your open sessions.

## 0.7.17

- When Claude updates itself while your PC is locked, the accounts it closed open again within seconds after you unlock it. Until now they stayed closed until you chose **Open again**, and no notification said so if OmniGraft's window was open.

## 0.7.16

- Let Tab complete `omnigraft` in PowerShell and Git Bash: commands, options, apps, names of accounts and tags. It needs one line in your profile, which you copy under **Settings > Windows and updates > Complete omnigraft with Tab** or get from `omnigraft completion powershell` or `omnigraft completion bash`. OmniGraft doesn't change your profile, and new terminals start no slower: the line loads the rest from the `omnigraft` command at the first Tab. While names are hidden, Tab offers none of them.

## 0.7.15

- Check for problems under **Settings > Help and about**: whether your apps, OmniGraft's files, the disk, saved keys, the internet and the clock are in order. What needs you comes first, each with what it means and one next step. It runs only when you ask and repairs nothing by itself.
- `omnigraft doctor` makes the same check. It asks two status pages and GitHub, without a sign-in, and ends with 1 when something needs you, also without a connection. Names of accounts and the folder of your Windows user show only with `--names`, so you can share the rest.
- Keep a log for problems, and choose how much is written down: nothing, problems, also what you did, or also every usage check. It has no names, emails, folders or conversations, and takes up to 1 MB. It takes the place of the log of usage checks.
- Add the last lines of the log to a problem report. You see them before you share anything.
- OmniGraft no longer warns about saved variables before it opens an extra Claude account that Windows starts. By its documentation the Claude app doesn't use `ANTHROPIC_API_KEY`, `ANTHROPIC_AUTH_TOKEN` or `ANTHROPIC_BASE_URL`, unless it is set up for another provider. It doesn't say so of `CLAUDE_CODE_OAUTH_TOKEN` and `ANTHROPIC_CUSTOM_HEADERS`. **Check for problems** still names all of them, as Claude Code in a terminal does use them.
- Your settings are no longer replaced with the original ones when another program held `settings.json` while OmniGraft started. What you change meanwhile is added to them, and a note above the settings says when to open OmniGraft again. For that time, names and emails are hidden and OmniGraft doesn't check for updates by itself, unless you choose otherwise.

## 0.7.14

- Cancel a download of an update with **Cancel download**. Nothing of it is kept, and the version is offered again in the same place.
- Skip a version with **Skip this version** beside the update button. It isn't offered, downloaded or announced again, and the next one is. **Offer it again** takes that back.
- Choose how often OmniGraft checks for updates under **Settings > Windows and updates**: every 15 minutes as before, once a day, once a week, or only when you ask.
- An update that was found stays on offer after a restart. OmniGraft asks GitHub again before it installs one: what was withdrawn, replaced or damaged since isn't installed, and if another version is out by then, that is offered first.

## 0.7.13

- Choose what the menu of the icon by the clock has, and in what order: **Settings > Look > By the clock > Menu of the icon**. **Show OmniGraft** and **Quit** always stay, and each hidden item says where else it is. **Restart to update** still comes when an update is ready.
- **Put back** returns to the original order, there and under **Pages in the menu**.

## 0.7.12

- Choose the accent colour under **Settings > Look > Theme and colours**: that of Windows, or blue, teal, violet or grey.
- Turn on **Colours that are easier to tell apart** in the same place. Limits, charts and the squares of the apps then differ more, also for people who see little red, green or blue. An example beside it shows how they look.
- Make everything larger or smaller, from 80% to 200%, with **Zoom** in **Settings > Look** or with Ctrl+Plus, Ctrl+Minus and Ctrl+0. It comes on top of the text size of Windows, up to 225% for both together, and windows that are open follow at once.
  Ctrl+0 can no longer be chosen for something else. If you had, that has its original key again, or none if something else has that key by now or the page is hidden. The list of keyboard shortcuts says so.
- Show times in 12 or 24 hours, whatever Windows has, everywhere in OmniGraft. The command line and exported tables keep 24 hours.
- With a high contrast theme of Windows, the empty part of a bar and ring shows again, and so do the days without use in the activity calendar. The chosen page, plain bars and the sign of a working agent stand out.
- If a saved window is smaller than larger text allows, it no longer opens partly off the screen.
- The rings at the edge take no more room than they need. They stood in a panel about twice as wide.
- Choices in Settings are no longer cut off with large text in a narrow window.

## 0.7.11

- Hide the pages of the menu that you don’t use and put the others in your own order: drag a page, press Alt+Up or Alt+Down on it, right-click it, or go to **Settings > Look > Pages in the menu**. Accounts and Settings always stay. A hidden page still opens with Ctrl+K, which says where to show it again.
- Ctrl+1 and the next numbers follow the menu as you arranged it. A key you chose yourself for a page stays with it, also while the page is hidden.
- Group the accounts in the panel by the clock by app, by tag or not at all, and make it roomy or compact, under **Settings > Look > By the clock**.
  Compact shows one limit for each account, and every other one that is low or used up, with the time it comes back. The rest are under the mouse, and the keyboard and a screen reader reach them too.

## 0.7.10

- Show OmniGraft from any program with a key of your choice, and hide it with the same key: **Settings > Windows and updates > Shortcut key to show OmniGraft**. Off until you choose one.
- Change the keyboard shortcuts: open **Keyboard shortcuts** in the same place, click a key and press another. Each can be taken away or set back to the original. If something else has the key, the list says what.
- Keep the window above others, or leave it out of the taskbar, under **Window and icon** in the same place. Without its icon by the clock, the window always has a button in the taskbar.
- Dictation no longer takes a key that already does something in OmniGraft. It says what the key does, and you decide.
- Questions of OmniGraft and of agents stay above its window. What you opened from the window goes away and comes back with it.

## 0.7.9

- Keep your limits at the edge of the screen: **Settings > Look > Show the mini window as** turns the mini window into a slim panel with a ring for each account, at the left or right edge of the screen you choose.
  Rest the mouse on a ring for every limit and its reset; a click shows the account. The panel can slide away, and it is gone while a program fills the screen.
  **Go to the rings** in the menu by the clock and in Ctrl+K reaches it with the keyboard.
- Rings on account cards say "<1%" left or ">99%" used, not 0% or 100%, while a little is still left.

## 0.7.8

- Choose several accounts with **Choose several** above the list, with Ctrl or Shift and a click, or all with Ctrl+A. Open, close or restart them together, refresh their usage, turn their usage checks on or off, change their colour and tags, or remove them from OmniGraft. Removing leaves their files where they are.
- Restart or close the accounts you chose, or all open ones, with one question that names them and says how many agents are at work there. “All open accounts” includes those of hidden apps. An app’s own account stays open.
- Afterwards OmniGraft says with how many it worked, and names each account that failed with the reason. A Claude or Antigravity that doesn’t close is left open and isn’t started again.
- **Restart…** is also in the menu of each account you added, and **Close…** asks the same fuller question there.
- An update of OmniGraft, and quitting it, wait while accounts are closed or restarted. Quitting finishes only the account in hand.
- **Show folder** is there for an app’s own account too.
- Fixed: a change to an account in OmniGraft no longer reaches another one that got its name meanwhile, such as by a command.

## 0.7.7

- Report a problem in **Settings > Help and about**. You see the whole report first: only versions, numbers and yes or no. Copy it, save it, or open an issue on GitHub with it filled in. OmniGraft sends nothing by itself.
- Messages and errors can be copied: right-click one, or press Ctrl+Shift+C for the newest and again for the next. Your Windows user folder is copied as `%USERPROFILE%`, so your user name isn't pasted with it.
- **Settings > Storage** shows how much OmniGraft itself keeps. **Show…** lists it by kind, and you can delete its logs and leftovers there.
- OmniGraft says when Windows blocks its start, with a button to the list where you can allow it.
- **Help and about** also has the version, the source code, the licence and the credits.

## 0.7.6

- Mute the notifications of Claude, ChatGPT or Antigravity. Questions of its agents still open, without a sound.
- Hide details in notifications while others see your screen. A click shows everything that was left out since the last one, with its time.
- Look back at past notifications: at most 200 from the last 30 days, on this PC only and never with a conversation or a question. **Clear list…** deletes all of them.
- **Settings > Notifications** is grouped by question: about limits, which apps, when they come, how they look and sound, past notifications, and more.

## 0.7.5

- Tell accounts apart: give each one of six colours, and initials or an emoji, under **Colour, tags and note** in its menu. The square keeps the colour of the app.
- A line above the list names the account with most left and the one that runs out first. A click shows it.
- Hide names too, for sharing your screen: **Settings > Look > Names and emails** shows both, hides emails, or hides names and emails. Ctrl+Shift+H in the window and **Hide names and emails** in the menu by the clock switch names off and on. If you had emails hidden, only those stay hidden.

## 0.7.4

- Start an account from any terminal with a short command such as `claude-work`: choose the word under **Short command and project folders…** in the account’s menu, or with `omnigraft alias`.
  OmniGraft asks before it adds its folder for these to your PATH, and takes it out with the last short command. `omnigraft` itself can be made known in the same way.
- Tie a project folder to an account: in it and in all folders below, `omnigraft run claude` uses that account when you name none. When the folder was tied to another account before, OmniGraft names it.
  Put `--` before options for the command itself: `omnigraft run codex -- exec "..."`.
- `omnigraft tags`, `note` and `move` set the tags, the note and the place of an account.
- An update waits for short commands that are running, and says which one it is.
- Fixed: saving **Tags and note** no longer overwrites what a command changed meanwhile.

## 0.7.3

- Search the settings: type a word at the top of **Settings**, such as "dark" or "sound", and go straight to the setting.
- Press Ctrl+K to find a page, setting, account or action by typing. **Settings > Windows and updates > Keyboard shortcuts** lists every key.
- Choose whether closing the window keeps OmniGraft running by the clock or quits it, and whether a click on its icon opens the panel or the window.
- Choose whether OmniGraft shows its window or only its icon when Windows starts it.
- The window reopens exactly where you left it, with the same page and the same filter of accounts. It moves only when a screen changed or its title bar can't be reached.
- Starting OmniGraft again while it is just ending now waits and opens it.
- Fixed: a question of Claude Code or Codex could be missed in OmniGraft if answering them there was turned off and on again quickly. They still asked it themselves.

## 0.7.2

- See what takes the space: **Settings > Storage** shows it by account and by kind, and deletes caches that the apps make again by themselves. Sign-ins, conversations and settings stay, and nothing goes while the app is open.
  Folders left from removed accounts are listed too, and can go to the Recycle Bin unless their paths are too long for it.

## 0.7.1

- Choose the terminal OmniGraft opens: Command Prompt, Windows Terminal, PowerShell 7 or Windows PowerShell, under **Settings > Windows and updates**.
- Open a terminal in another folder, with the last five offered again.
- **Terminal options** for each account you added: a folder, options, a permission level and variables, with the whole command shown before you save. They are used when OmniGraft opens the terminal or continues a conversation, and with `omnigraft run` when you give no arguments of your own.
  Values of variables are encrypted and not shown again. An option that can skip permission questions gets a warning.

## 0.7.0

- Drag accounts into your own order, or press Alt+Up and Alt+Down. A line shows where the account will land.
- Give an account several tags, and show only the accounts with one of them. Your groups are now the first tag of each account.
- Claude entries that use the same account now show its limits once, as ChatGPT's do. Or show them at each entry: **Settings > Limits > When entries use the same account**.
  An account's details also say when the Claude app and Claude Code are both signed in. Where OmniGraft can't tell whose a sign-in is, it says so and keeps the entries apart.

## 0.6.1

- Claude Code, the Claude app and Codex can look up your limits, tokens and costs in OmniGraft when you ask them, such as which account has the most left. **Settings > Agents > Asking about your usage** shows how. It is off until you add it there.
  It only reads what was saved last, and the public status pages of the services. The assistant sends what it reads to its maker, with the names of your accounts, which the window lists first, but without IDs, folders or conversations. A name that may come from an email address is sent as a number until you rename the account.
  After an update of OmniGraft, reconnect in Claude Code under `/mcp`, and close and reopen Codex or the Claude app.

## 0.6.0

- The mark on the limit bars is now explained in words above them: on **Accounts**, in the panel by the clock, on **Usage and cost** and in the window of a limit. Screen readers also hear where even use would be on each bar.
- **Plans and budget** and **Limits** say more clearly what their bars, marks and prices mean.
- Set up the status line without a terminal: **Status line in the terminal…** in an account's menu shows the lines to copy and where they go, and says when the account has one already. OmniGraft doesn't change the settings itself.
  It also works in `agy` now when OmniGraft's folder has a space in its name.
- The icon by the clock can show a letter with a bar or a ring instead of the percentage, and you choose which limit it shows. Up to four accounts can have an icon each. **Settings > Look > By the clock** shows how it looks.
  Windows puts new icons behind the arrow beside the clock. Drag them onto the taskbar to keep them in sight. If you turn on several, it may do the same once with the icons of open ChatGPT accounts.
- Choose a sound file of your own for notifications about limits, the budget and new versions: **Settings > Notifications > Sound**. It must be a .wav file, and at most 30 seconds of it are played.
- Notifications about limits can wait while you use OmniGraft. They come when you use another program, or after 5 minutes. It is off at first: **Settings > Notifications > While you use OmniGraft**.
- When a sound file is gone or broken, also one for agents, you now hear Windows' notification sound instead of nothing. Muting stops a sound that is playing.

## 0.5.9

- New: dictate into other programs. Hold a key, speak and let go, and the words are typed where the cursor is. It is off until you turn it on under **Settings > Dictation**.
  It was tried only with English computer voices so far, not with people or a microphone. Other languages can be chosen but are untried.
- Speech is recognised on your PC, with a speech model of 60 MB, or 190 MB for fewer mistakes. OmniGraft gets it from huggingface.co only when you choose **Download**. That site may pass the download on to another server.
  Sound and words are never sent, saved or logged, and the microphone is on only while you hold the key.
- Nothing is typed into a box that is known to be for a password, onto a button, a list or a page that is only for reading, or into a program that runs as administrator. Not every program tells OmniGraft what a box is for, so don't dictate where a password goes.
- Words that couldn't be typed stay in a small bar until you copy or close them. On a slow or busy PC, OmniGraft keeps working and shows the words there when they are ready.
- The words go to the clipboard only if you turn that on. Windows then keeps them out of its clipboard history.
- It needs a processor with AVX2. **Settings > Dictation** says so if yours doesn’t have it.

## 0.5.8

- See when Anthropic or OpenAI reports a fault, so that you know it isn't your account. A line under **Claude** or **ChatGPT** in the list of accounts says what is wrong and since when, with a link to the status page.
- For that, OmniGraft reads the public pages status.claude.com and status.openai.com every 10 minutes, only while the list is on screen and has an account of that app.
  Nothing about you or your accounts is sent. Turn it off under **Settings > Limits > Faults of the services**.
- `omnigraft status` shows the same in a terminal, and with `--json` for other programs. It asks each time you run it, whatever is chosen in Settings.
- Antigravity is left out: Google's public status pages cover only its edition for enterprises.

## 0.5.7

- Keep a small window with your limits on screen while you work in other programs. Turn it on under **Settings > Look > Mini window** or with a right click on the icon by the clock.
  It shows the lowest limit of each account, or those you choose. Move it and make it as big as you like: it comes back in the same place, also when a screen is gone.
  The pin keeps it above other windows, and it never takes the keyboard by itself.
- Choose a shortcut key that shows the limits by the clock from any program and puts them away again: **Settings > Look > Shortcut key for usage**. It is off at first.
  OmniGraft says when another program already uses the keys everywhere, or when they type a sign on your keyboard.

## 0.5.6

- Choose at which levels you are told that a limit is low, for every account and for each, and apart for 5-hour and longer limits. You can have several, such as below 50%, 20% and 5%.
  They are under **Settings > Notifications > Levels…**. Until you choose there, the one level you set before counts for all.
- OmniGraft can also tell you when you use a limit too fast to last until its reset, when at least half of a weekly limit is left on its last day,
  and 2 days before a saved reset of ChatGPT expires. All three are off at first.
- Quiet hours hold notifications back and show them together afterwards, with the time they are from. Nothing makes a sound meanwhile.
- Choose the sound of notifications among those of Windows and play it, or mute every sound of OmniGraft.
- Run a program of your own each time OmniGraft tells you something about a limit. It is off until you choose one, and finds in environment variables what happened.
- A click on a notification that was held back opens the page it is about.

## 0.5.5

- Everything is in one window now, sorted by subject. The menu at the left has **Accounts**, **Usage and cost**, **Conversations**, **Agents**, **Subscriptions** and **Settings**.
  Ctrl+1 to Ctrl+6 open them, in place of the old Alt letters, and F5 reads the page again. In a narrow window the menu shows only pictures.
- Choose an account to see its details beside the list, with everything you can do with it in groups. A right click still opens all of it as a menu.
- The button of an account always opens it or brings it to the front. **Close** is under **…**, so that nobody stops an account by mistake.
- The offer to import accounts from other tools stands below your accounts, and **Not now** hides it until the next start.
- Claude, ChatGPT and Antigravity each have a colour, the same everywhere. The name always stands beside it.
- **Tokens and cost** is now **Usage and cost**, with the tabs **Overview**, **Plans and budget**, **Limits** and **Activity**. The chart splits each column by app.
  **Plans and budget** compares the accounts with their plan prices on one scale, and **Limits** has a bar for what is left beside what you used.
- **Conversations** are grouped by date at first. What you can do with the chosen ones is in a bar at the bottom: open, arrange, copy and save, or delete.
- **Agents** groups the sessions by what they are doing. The menu shows how many wait for you, on every page and also with notifications off.
- **Subscriptions** shows what you pay a month, the next payment, and the next 12 months as columns. Choose a month to see its payments.
- **Settings** has seven categories, and a short explanation where one helps. The smaller windows, such as those for limits, prices and folders, are sorted into groups too.
- The panel near the clock sorts the accounts by app and starts with the tightest limit of each, or the one you pinned.
- A click on a notification about a limit opens **Accounts**, and one about your budget opens **Usage and cost**.
- Fixed: the menus in **Conversations** now follow the text size set in Windows.

## 0.5.4

- See your limits, where they are heading and the cost of the session at the bottom of Claude Code or `agy`. `omnigraft statusline --setup` shows the lines to add to their settings.
  You add them yourself: OmniGraft never edits those files for this. The line asks no service. Before Claude Code's first answer it shows the last limits OmniGraft read, and when.
- `omnigraft usage --watch` keeps the limits open in a terminal and up to date until Ctrl+C. `--every 10` asks an account again only after 10 minutes instead of 5.
- `omnigraft check claude work --least 20` tells a script whether an account has at least 20% left of each general limit. It returns 0 when it has, 3 when it hasn't and 4 when that isn't known.
  `--limit` looks at one limit only, and `--max-age` says how old the figures may be when they can't be read at that moment.
- The app and the command now share the last limits they read of an account. They are kept on this PC without names or emails, and removing the account deletes them.

## 0.5.3

- Sign in to an added ChatGPT account from OmniGraft: choose **Sign in…** in its **…** menu, or **Add and sign in** when you add one. Your browser opens ChatGPT's own page.
  You can copy the link for another browser, use a short code, or cancel at any time. This needs Codex, which the ChatGPT app brings along.
- **Sign in again…** renews the sign-in and keeps the account's name, chats and settings. The old one stays until the new one is finished, and OmniGraft says when it was somebody else who signed in.
- For Claude, **Sign in to Claude Code…** opens a terminal with Claude Code's own sign-in. The Claude app has a sign-in of its own, so open the account for that.

## 0.5.2

- Open claude.ai or chatgpt.com as one of your added accounts: choose it from the account's **…** menu. Your Edge or Chrome opens with a data folder only for that account,
  so you sign in there once and stay signed in, apart from your usual browser. For Antigravity it opens the page of the Google Account.
- `omnigraft web claude work` does the same from a terminal.
- The folder holds a live web sign-in. OmniGraft never reads it and leaves it out of exports. Removing the account with its files deletes it.
- An account imported from another app can now also be removed together with what OmniGraft made for it, once it has such a browser. The other app’s files stay.

## 0.5.1

- **Settings > OmniGraft > Commands…** lists every copy of the commands `claude`, `codex` and `agy` on this PC: its version, how it was installed, and which one Windows and OmniGraft use.
- Update a copy from there. After you agree, a terminal opens and runs the update its maker or package manager offers. OmniGraft never updates by itself.
- With several copies, it says how to remove one. For a command that is missing, it shows its maker's line to install it.
- `omnigraft commands` shows the same list in a terminal, and changes nothing.

## 0.5.0

- When Claude updates itself, it closes all your accounts and comes back only as your main one. OmniGraft now opens the others again, as long as it is running.
  Turn it off under **Settings > Claude**. Work and terminals inside Claude don't come back.
- If your main Claude opened although it was closed before, OmniGraft says so and offers to close it. It asks Claude to close and never forces it.
- The window shows which version of Claude is installed.
- An account that is being removed can't be opened meanwhile.

## 0.4.19

- Fixed: an update of OmniGraft couldn't be installed while Claude was open, if OmniGraft had opened it. Such a Claude held on to OmniGraft's program folder.
  To get this version, quit the Claude accounts that are open once, also from their icons by the clock, and then press **Restart now** in OmniGraft.
- The message about an update that failed says what to do.

## 0.4.18

- When Codex in a terminal asks to run a command or change files, a small window of OmniGraft can show it, and you allow it once or deny it there.
  Codex waits up to 30 seconds for that window and then asks by itself. Off until you turn it on for an account under
  **Settings > Agents > Answer agents here** and trust the entry in Codex. An account that is set to never ask has nothing to show.
- `omnigraft hooks` also lists Codex, and `omnigraft hooks remove` takes its entries out too.

## 0.4.17

- In the **Agents** window you can drop files on a session, paste them or choose them with **Add a file…**. That puts their places into the message, so
  that Codex or Claude Code can read them. Nothing is sent before you send it.
- Fixed: a missing comma in a text about a message whose end isn't known.

## 0.4.16

- The **Agents** window can also send a message to a session of Claude Code that is open in a terminal. Claude reads it at its next step or when its
  turn is over, and the window shows when it has. Off until you turn it on for an account under **Settings > Agents > Answer Claude Code here**.
- A session that may work without asking you for permission gets no message, unless you allowed that in the settings of Claude Code.
- Screen readers now say the name of the box for messages.

## 0.4.15

- OmniGraft now also knows that Codex waits for you when it runs in its background server, as it often does when you start `codex` normally.
  You can send messages to such a session too. When two terminals are open for one project and it can’t tell which of them waits, it says so.
- When you close the terminal while a message still waits, OmniGraft says that Codex’s server starts on it all the same.

## 0.4.14

- Fixed: Codex closed by itself after some seconds in Windows Terminal when the name of its account was long. Its background server can’t
  work in a folder with such a long path, so OmniGraft now starts Codex without it there.
- Known: when you start `codex` normally, it often runs in that background server. OmniGraft then can’t see yet that it waits for you, and
  offers no box for messages. `codex --no-daemon` works without the server.

## 0.4.13

- The **Agents** window can send a message to a session of Codex that is open in a terminal. Codex starts on it when its turn is over. You see
  when it has started, has answered or couldn’t, such as at a usage limit, and can take the message back before that.

## 0.4.12

- OmniGraft now knows when Codex in a terminal waits for a permission or an answer, in the **Agents** window, `omnigraft agents`,
  notifications and dots. It reads the title of the terminal and changes no settings. In the ChatGPT app it can’t be told.
- **Go to its window** also finds the right one when Codex runs in several.
- A wide sketch in a question of Claude Code keeps its lines, and scrolls sideways.

## 0.4.11

- Fixed: checking the limits of Antigravity could interrupt a conversation of its command that waited for your permission,
  or go on with one that had been cut short. OmniGraft now checks only when none is working or waiting, and shows the
  last figures with the reason until then. This holds for **Refresh** too. Once the work is done, it checks within a minute.
- An Antigravity conversation that is open but done doesn’t hold up the check.

## 0.4.10

- **Settings > Agents > Answer Claude Code here** shows what Claude Code asks permission for in a small window, where you
  can allow it once or deny it. Its questions and plans can be answered there too. It is off until you turn it on for an
  account, because it adds one entry to the settings of Claude Code. It also still asks in its own window.
- Every part of a request is shown, with hidden letters named, and **Allow once** works only when you have seen all of it.
- `omnigraft hooks` shows where that entry is, and `omnigraft hooks remove` takes it out everywhere.
- When Claude Code asks several things at once, it doesn’t say which of them you answered there. The window then says so.
- Notifications and dots for Claude Code come after about a second, not after up to four.
- This was tried with Claude Code in a terminal, not inside the Claude app. Codex and Antigravity can't be answered here yet.

## 0.4.9

- **Resume as a copy** in a conversation of Claude or ChatGPT begins a new one with everything so far. The old one stays
  as it is, so this is safe while it is open elsewhere.
- **Resume as** continues a conversation of Claude Code as the account whose Claude app lists it, with that account’s limits.
- OmniGraft asks before it opens a second Claude app that lists the same conversations as one that is open.
- It also asks before resuming a conversation of Claude Code when it can’t tell whether it is open.
- Fixed: the copy OmniGraft kept of a conversation counted as an old one after the conversation was deleted and restored.

## 0.4.8

- **Settings > Export** saves your accounts, with their groups and notes, in a file for another PC. ChatGPT logins go
  along if you want, behind a password. Those accounts then belong to the other PC: don’t use them here any more.
- **Import** beside it adds them there. It also takes the `auth.json` in which Codex keeps a ChatGPT login. You see
  what is in a file before anything is added.
- `omnigraft export` and `omnigraft import` do the same in a terminal.
- A login from Codex Account Switcher is no longer brought when another account here uses it already.

## 0.4.7

- **Organise > Delete** removes conversations of Claude and ChatGPT from the PC, and **Show > Deleted** brings them back.
- **Organise > Copy to another account** copies conversations of Claude or ChatGPT to another account of the same app.
  **Show in ChatGPT again** puts archived or missing ones back in ChatGPT’s list.
- **Organise > Save for another PC** puts conversations in a file, and **Import** adds them on the other PC. What the
  agent was allowed to do without asking isn’t taken along.
- **Import** also opens the file that claude.ai or ChatGPT sends when you ask for your data, so you can read and search
  those chats.
- **Resume in another folder** continues a conversation in a folder you choose, also when its own is gone.
- Claude and Codex folders inside Linux can be added while Linux runs. Once you add one, an older OmniGraft can’t read
  your token settings any more.

## 0.4.6

- **Organise** pins, renames, tags or hides conversations, one or many at a time. The apps’ own records aren’t changed.
- **Version** in a conversation shows it as it was before or after a prompt was edited or taken back.
- Copies of a Claude conversation that hold nothing of their own are left out of the list. **Show > Copies** has them.
- The list says when Claude Code will delete an old conversation, and OmniGraft can keep a copy that you can still read.
  **Settings** can do that by itself.

## 0.4.5

- **Settings > Agents** can tell you when a session of Claude Code or Codex waits for you or has finished, with a sound of
  your choice. It stays quiet while you use that window, and a click on the notification goes there.
- A red or green dot can mark the taskbar button of the window an agent runs in.
- The icon by the clock can name the conversation on screen.
- OmniGraft can warn you when an agent uses a file with passwords or keys, uses words you wrote down, keeps failing,
  fills the disk or costs more than an amount.
- **Stop** in the Agents window ends a session of Claude Code.
- All of these alerts are off until you choose them.

## 0.4.4

- **Agents** lists the open sessions of Claude Code and Codex, shows whether each works, has finished or waits for you,
  and its last steps. **Go to its window** brings forward the terminal or app it runs in. `omnigraft agents` prints the
  same list. Codex doesn’t record when it waits for you, and Antigravity isn’t listed yet.
- **Keep the PC awake** stops the PC from going to sleep while those sessions work, or for some hours.
- Helper agents of Antigravity show in a conversation too.

## 0.4.3

- **Save as** keeps a conversation as a web page or text, or the chosen steps as a picture.
- **Helper agents** of a Claude or ChatGPT conversation open from the step that started them, or from a list with
  the model and tokens of each. After a search, **Search helper agents too** looks through those of Claude.
- Under its title, a conversation shows how much of the model’s working memory it takes, what fills it and when it
  was last shortened.
- A Claude conversation that went on in a new file shows its beginning too. OmniGraft also names other Claude
  conversations that share a part with it, and marks a prompt that was sent again.
- **Copy other** gives you a link to a conversation or step, its ID or its file path. The installed OmniGraft opens such links
  while **Settings > Show conversations** is on, and so does `omnigraft chat <link>`.
- **Tokens and cost** counts Antigravity. Many of its replies don’t name their model, and there are no prices for Gemini.

## 0.4.2

- Antigravity accounts show their email address, like ChatGPT accounts. Limit history from before this version
  doesn't say whose it is, so it no longer shows for them.
- ChatGPT's limits are read with the `codex` that comes with the ChatGPT app, before any other.
- A `codex` installed through npm is found.

## 0.4.1

- ChatGPT's limits show without a separate `codex` command. OmniGraft uses the one that comes with
  the ChatGPT app, also for terminals and for resuming a conversation.
- If a command is missing, OmniGraft says where to get it. Antigravity's limits still need its `agy` command,
  which its app doesn't bring along.

## 0.4.0

- **Conversations** lists the past conversations of Claude Code, Codex and Antigravity on this PC, of every
  account, by project, date or app.
- Search them by title, folder, ID or any words in them. Put words in quotes to find them together.
- Open one to read its replies, commands, file changes and pictures. Jump between your prompts, choose
  what is shown, find words in it and copy steps as text.
- **Resume in a terminal** goes on with a conversation in its folder, as the account that holds it. It asks first
  if the conversation may still be open. **Copy command** gives you the command for PowerShell, and warns you in that case.
- Conversations in the Claude and Codex folders you added under **Tokens and cost** are included.
- These windows only read conversations, only while they are open, and keep no copy.
  To remove the button, turn off **Settings > Show conversations**.

## 0.3.6

- Fixed: Antigravity’s own account says **Signed in** once its limits have been read. Before, it said it couldn’t tell.

## 0.3.5

- Fixed: after an update, OmniGraft could share the taskbar button of an account that was open.

## 0.3.4

- Updates install without a window of their own, whose **OK** button did nothing. OmniGraft closes
  and opens again as the new version, and says so if that didn't work.

## 0.3.3

- OmniGraft notices a new version within about 15 minutes of its release. Before, it could take half a day.

## 0.3.2

- Fixed: the app and `omnigraft usage` now share the rule that an account is read at most
  once a minute, and any wait a service asks for. A script that runs the command twice in a
  minute gets a message instead of figures.
- When a service asks for time without saying how long, OmniGraft waits 5 minutes, then 10, 20,
  40 and 60 while it keeps refusing.
- An expired login no longer uses up the minute in the command, so you can try again as soon
  as you have renewed it.
- See until when a ChatGPT plan is paid, if the sign-in saved on your PC says so. An old date
  is marked as old.
- Choose which sign-in a Claude account's limits are read with: the Claude app's, Claude Code's
  or automatic. The list, the panel near the clock and `omnigraft usage` say when Claude
  Code's sign-in or the one you chose was used.
- `omnigraft usage --json` names the sign-in in `source`.
- Choose your own dates in **Tokens and cost**: a first and a last day, both included.
- Split **Tokens and cost** by chat, then open a chat to see the time, model, tokens and
  estimated price of each reply.
- Put the apps in any order with the arrows in **Settings**. The list, the panel and the menu
  near the clock follow it.
- Pin a limit in **Settings > Choose limits** to keep it at the top of each account. Where an
  account takes one line, the pinned limit is the one shown, unless old figures say that
  another one is low.
- Team, Business and Enterprise accounts are marked as team accounts in the list and the panel
  near the clock, and you can search for them. `omnigraft usage --json` says so in `team`.
- Fixed: if the Claude app has logins for several organisations, OmniGraft reads the limits of
  the one in use. When that login can't be used, it says so and doesn't show another
  organisation's limits.
- See a year of activity in **Tokens and cost**, with a square for each day, your streak now
  and your longest streak. Point at a day, or use the arrow keys, to read its figures.
- Show only some models or projects in **Tokens and cost**: **Filter** narrows the totals, the
  chart, the list, the calendar and the exported file.
- `omnigraft tokens` takes your own dates with `--from` and `--to`, and counts only some models
  or folders with `--model` and `--project`.
- See in **Tokens and cost** how many tokens were used on this PC since each limit last reset,
  with the estimated price.
- Open a limit to see more about it: **Limits in detail** in the **…** menu of an account shows
  what is left and used, when the limit resets, how long it runs, what it covers and your pace.
- See how a limit went over the last 24 hours, or 7, 30 or 90 days: **Limits in detail** draws
  its past with a line at each reset. Save it as a spreadsheet file, clear it, or turn the
  history off in **Settings**.
- Past limits stay on your PC for 90 days, as percentages only. Only those of the person,
  ChatGPT workspace or Claude organisation signed in now are shown, where the sign-in says so.
- **Subscriptions** keeps your own list of plans, with price, next renewal or last day, a note and
  the account it is for. It shows what renews in each of the next 12 months and what your plans
  cost. OmniGraft doesn't check the list with any service.
- Correct what a model costs in **Tokens and cost > More > Prices and currency**, or say that a
  model costs the same as another one. The totals, the exported file and `omnigraft tokens` use
  your prices.
- **Start over** in **Tokens and cost** is now under **More**.
- See costs in another currency, at a rate you type. OmniGraft never looks up a rate, and
  exported files stay in US dollars.
- Make a picture of your usage to share with **More > Make a picture** in **Tokens and cost**, for
  the period on screen or a whole year, with badges. It holds no account names, emails, projects
  or folders, and leaves the price out unless you tick it.
- ChatGPT entries signed in to the same account are read once and show their limits once. The
  others say which one shows them. You can turn this off in **Settings**. Two workspaces of one
  email address stay separate accounts.
- A low, used-up or returned limit of a shared ChatGPT account is told once.
- See in **Tokens and cost** how the estimated API price of the last 30 days compares with what you
  pay for a plan. Type its price in **Subscriptions** and choose its account there.
- Type a budget for the month in **Tokens and cost**, and OmniGraft tells you once when the estimated
  cost of all accounts reaches it. For this it counts new chats about once an hour in the background.
  Without a budget it doesn't.
- Erase all token counts and stop counting with **More > Erase and stop counting** in **Tokens and
  cost**. The chats of Claude Code and Codex are never touched.
- **Tokens and cost** says from which day Claude chats may be missing, because Claude Code deletes
  old ones.
- Count the chats of other `.claude` and `.codex` folders on this PC with **More > Other folders**.
  `omnigraft tokens` and the budget count them too.
- **Tokens and cost** also counts the usual Claude Code and Codex chats when the desktop app isn't
  installed.
- See the limits of Claude sign-ins that other tools keep in folders of their own, such as
  `.claude-work`, with **Settings > Other folders**. OmniGraft only reads there: it never opens, signs
  in to or changes such a folder.
- `omnigraft list --json` has a new field, `limitsOnly`.
- Counting tokens is faster. It uses the processor cores that other programs leave free, up to
  twelve, and lets go of them when those programs need more. Looking for new chats takes less than half
  the time.
- OmniGraft has a new address, `github.com/Wacns-Projects/omnigraft`. Links to the old one still work.

## 0.3.1

- Checking for updates now answers beside the **Check now** button, which becomes
  **Restart now** when an update is ready.
- **What's new**, beside the version, shows the changes of every version. After an update
  it says which version you now have.
- Sort accounts by what is left, the next reset, plan or whether they are open, and show
  only those that are open, running low, have plenty left or need attention.
- Show accounts as a list, one line each or cards, and limits as bars or rings.
- A label marks an account that is running low, used up or resetting soon, and the one with
  the most left. Each app also shows the average over its accounts.
- Hide an app you don't use. Hide, rename and reorder limits, and choose when they turn
  amber and red.
- More limits and figures where the service reports them: Codex limits for code review and
  single models, credits, and money spent on extra usage. It also says when an account has
  no 5-hour limit, when a reset time is unknown, and when two ChatGPT accounts share one
  allowance.
- Refresh one account from its menu, and choose how often limits are read. Accounts that are
  open are read every 3 minutes, which you can turn off. If a service asks OmniGraft to
  wait, it waits.
- The last known limits show as soon as OmniGraft starts.
- An optional log of usage checks, off by default, helps find out why a reading failed.
- Downloads now carry signed proof that GitHub built them from this project. The README says
  how to check it.

## 0.3.0

- **Tokens and cost**: a window that counts the tokens Claude Code and Codex used on this
  PC and estimates what they would cost through the API. See them by day, account, model,
  project or chat, compare with the period before, and see how much came from the cache.
- Save the figures as a spreadsheet file.
- `omnigraft tokens` shows the same in a terminal, or as JSON or CSV.
- The counts are made on your PC, from records already there. Nothing is sent anywhere,
  and no text from a chat is kept.
- Antigravity does not save token counts, so it is not included.

## 0.2.1

- Updates download by themselves, and OmniGraft only asks for a restart to install them.
  On a metered connection it asks first. You can turn this off in Settings.
- Fixed: on a busy PC, OmniGraft could start without showing its window or its icon.

## 0.2.0

- Click the icon near the clock for a small panel with every account's limits. The icon
  can show a percentage instead of the logo, and names the lowest limits when you point
  at it.
- See each Claude and ChatGPT account's plan, and how many saved resets ChatGPT holds.
- See when a limit would run out at your current pace, and a mark on each bar for even use.
- Be told when a limit is used up, and when it is back.
- Put accounts in your own order, give them a group and a note, search them, and turn
  usage checks off for one account.
- A settings window: light or dark theme, limits as left or used, resets as a time or a
  countdown, and hidden email addresses.

## 0.1.4

- **Close** now closes an account completely, after asking, instead of leaving ChatGPT
  running without a window.

## 0.1.3

- Give each open extra ChatGPT account its own icon near the clock, to show or quit it.
- Quit also ends commands that ChatGPT's agent was still running.

## 0.1.2

First version.

- Add, open, close, rename and remove Claude, ChatGPT and Antigravity accounts, each
  with its own data.
- Run `claude`, `codex` and `agy` as an account.
- See how much of each account's limits is left, and be warned when one is low.
- Import profiles from Claude Graft, and accounts from Codex Account Switcher, with
  their logins if you ask for them.
- Share ChatGPT's sandbox setup between accounts, and keep saved logins from it.
- Give each extra account its own taskbar button, icon and Start menu entry.
- Quit an account that keeps running without a window.
- Check for new versions, and install them when you ask.
- Desktop app, `omnigraft` command, installer and portable zip.

Known gap: signing in to an extra account is still being checked. See
[Limits](README.md#limits).
