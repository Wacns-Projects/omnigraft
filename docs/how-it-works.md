# How OmniGraft works

Each desktop app keeps its sign-in, settings and history in folders on your PC.
OmniGraft starts the same installed app with different folders for each account. It
does not change the apps, and it does not copy sign-ins between accounts.

## Where things are

    %USERPROFILE%\.omnigraft\
      accounts.json                       the list of accounts
      settings.json                       the desktop app's settings
      defaults.json                       the first tag, note and usage choices of the default accounts
      tags.json                           further tags of all accounts, only if you give any
      marks.json                          initials, colours and pictures of accounts, only if you choose any
      pictures\                           small copies of the pictures you chose for accounts
      terminal.json                       the terminal you chose and the last folders, only if you choose one
      starts.json                         terminal options of the accounts, only if you save any. Values of variables are encrypted
      short-commands.json                 the short commands and what was added to your PATH, only if you make one
      short-commands\                     the files of the short commands, and nothing else
      short-commands-old\                 files that were taken away while they ran, until they have ended
      temporary\                          the folders of temporary sessions that run now
      session-programs\                   the omnigraft program under a second name, one for each version that a session still runs from
      harmless.json                       codes of keys you marked as harmless in conversations, only if you mark one. Nobody can tell the key from its code
      removed-keys.json                   keys that you had the health check take out of your Windows variables, encrypted, until you put them back
      preferred.json                      the account of each app that is used when you name none, only if you choose one
      chosen-programs.json                the programs and settings folders you chose yourself, only if you choose one
      lock.json                           how OmniGraft is unlocked, only if you lock it. A password isn’t in it, only what it can be checked with
      projects.json                       which folders are tied to which accounts, only if you tie one
      setting-sets.json                   sets of Claude Code or Codex settings that you kept, only if you did
      tool-sets\                          saved sets of tools, skills and commands, a folder for each, only if you saved one
      skill-origins.json                  where skills from the internet came from, only if you added one
      services.json                       API services, their keys encrypted, only if you added one
      planned.json                        planned tasks and the beginning of their last answer, only if you planned one
      own-agents.json                     your own agents, their last runs and ideas, only if you made one
      assistants\                         what each personal assistant remembers, as a text file you can read
      board.json                          the tasks on your board and the beginning of each answer, only if you added one
      assistant-files\                    the last 10 texts of each file of OpenClaw or Hermes that you changed in OmniGraft, only if you did
      saved-commands.json                 commands you saved for the terminals in OmniGraft, only if you did
      terminal-page\                       what WebView2 keeps for drawing those terminals, and none of what is written in them
      asked.json                          what connected assistants gave to agents, at most 100, only if one did
      own-figures.json                    limits you guessed and commands of your own, only if you added any
      metrics.json                        the folder of the file for monitoring systems, only if you chose one
      computers.json                      where your other computers are, only if you set them up
      phones.json                         devices that may see the limits, with a fingerprint of their key
      project-list.json                   the names, groups and colours you gave project folders, and the editor you chose, only if you did
      subscriptions.json                  the plans, prices and dates you typed in
      limits.json                         the last limits that were read
      open-accounts.json                  which accounts have their app open, only if they should open again after a restart
      shared-chats.json                   which accounts share conversations, and which of those were copied, without any text
      shared-setup.json                   which accounts use the setup of another one, only if you choose that
      setup-before\                       what these accounts had before, until they have their own setup again
      removed.json                        accounts that were removed with their files, to bring them back from the Recycle Bin
      people.json                         short codes that tell whether somebody else has signed in to an account, without a name or an address
      programs.json                       which programs agents started and that still run, without what they were started with
      stopped.json                        which stopped sessions you took off the list, for 7 days
      history\                            past limits of each account, in percent, for 90 days
      notices.jsonl                       the last notifications, for about 30 days and at most 200, unless you turn that off
      dictations.jsonl                    what you dictated, for as long as you chose and at most 1,000, only if you turn that on
      log.txt, log.old.txt                the log for problems, up to 1 MB together, unless you turn it off
      tokens.json                         your own prices, currency, budget, hours and folders, and whether tokens are counted
      web-folder.json                     the address of your storage service for the same settings on several PCs, and the password, encrypted for your Windows account, only if you set one up
      OmniGraft settings\                 a copy of the files there
      sync.json                           the folder for the same settings on several PCs, what each choice was last, and what was told about it until you dismiss it, only if you turn that on
      tokens\                             token counts, without any text
      hooks\                              the settings of Claude Code as they were before OmniGraft's entries, until they are taken out
      backups\                            backups of the settings and the list of accounts, at most seven, the encrypted copy of your sign-ins if you turn that on, what the last restore can undo, and short notes: what a
                                          restart has to finish, an erase that is under way, damaged files, and accounts that an undo took off the list
      checks\                             when each account was last asked for, and for how long it waits
      checks\<app>-<code>.last.json       the last limits and plan read of an account, for the omnigraft command
      wallpaper.jpg                       a small copy of the picture behind the pages, only if you choose one
      speech\                             the speech model for dictation, only after you downloaded it
      profiles\<app>\<name>\data          the desktop app's data
      profiles\<app>\<name>\home          settings and sign-in for the command
      profiles\<app>\<name>\browser       the web browser's data, only after you opened the account's web page
      online\claude                       the same for claude.ai in OmniGraft's window, as the default account of Claude

Set the `OMNIGRAFT_HOME` environment variable to keep all of this somewhere else.

Renaming an account changes its name in the list, not its folder. An account
imported from Claude Graft keeps its data where Claude Graft put it, so both tools
can open it.

A folder added under **Settings > Accounts and files > Other folders** stays where it is too, and only its path is in
`accounts.json`. See [Sign-ins in other folders](#sign-ins-in-other-folders).

OmniGraft uses your user folder and not AppData because Windows gives some apps a
private copy of AppData. If one of those started OmniGraft, the accounts would end
up in that private copy.

## What each app is given

| App | Desktop app | Command |
|---|---|---|
| Claude | `--user-data-dir` | `CLAUDE_CONFIG_DIR` |
| ChatGPT | `--user-data-dir`, `CODEX_ELECTRON_USER_DATA_PATH` and `CODEX_HOME` | `CODEX_HOME` |
| Antigravity | `--user-data-dir`, a home folder of its own and `AGY_CLI_FORCE_FILE_TOKEN_STORAGE=1` | The same home folder and variable |
| Kimi | not opened | `KIMI_CODE_HOME` |
| Grok | not opened | `GROK_HOME` |

### Claude

When Claude is installed as a Windows package, Windows has to start it, and
Windows does not pass environment variables along. The desktop app still gets its
own data folder, but Claude Code inside it may use your usual `.claude` folder.
Claude Code run with `omnigraft run claude <name>` always uses the account's own.

### Antigravity

Antigravity normally keeps one sign-in for the whole PC in Windows Credential
Manager. The variable above makes it use a file instead, so each account can have
its own. OmniGraft reads the email address from either to show whose account it is. It opens only the
entry `gemini:antigravity`, keeps nothing else of it and never changes it.

It also keeps its state under your home folder, so each account needs a home folder
too. OmniGraft links these folders back to your real ones, if you have them:

`.ssh`, `.gnupg`, `.aws`, `.azure`, `.kube`, `.docker`, `.config`, `.cargo`,
`.rustup`, `.nuget`, `.dotnet`, `.m2`, `.gradle`, `go`, `source`, `Desktop`,
`Documents` and `Downloads`

If OneDrive or you moved Desktop or Documents, the link goes to where Windows says
they are now.

Git and npm are pointed at your real `.gitconfig` and `.npmrc`. Anything saved in a
linked folder is saved in the real one.

### Kimi and Grok

OmniGraft knows the commands of Kimi Code (`kimi`) and Grok Build (`grok`), not the desktop apps. An app shows as soon as its command, or an account of it, is there. Where the command is missing, that is what OmniGraft says, and not that the app isn't installed. The Kimi app for Windows is looked for only to say that it was found: in `%LOCALAPPDATA%\Programs\Kimi`, then in Windows' list of installed programs. Its data isn't read.

- **The sign-in you already have** is the account `default`. It is used where it is, in `.kimi-code` or `.grok`, and nothing is copied: each sign-in can be renewed only once, so two copies would sign each other out. For another account, add one and sign in there.
- **Its settings are elsewhere?** Settings, **Accounts and files**, **Settings folder of your default accounts** takes the folder you name, for Claude Code, Codex, Kimi Code and Grok Build. OmniGraft reads the sign-in, limits and conversations there and starts the command with it. It comes before a variable such as `CODEX_HOME`. A command you start yourself, and the window of ChatGPT, still go by the variable in Windows only.
- **Each account you add** has a data folder of its own. Settings, connected tools and sessions in it aren't shared, as they can hold keys.
- **A data folder you made yourself** can be used as an account where it is: **Add account**, choose any app but Antigravity, then **Use a folder you have…**, or `omnigraft add <app> <name> --folder <folder>`. OmniGraft shows what is in it first, by the names of the files, without opening the sign-in.
  Don't use a copy of a folder that you also use elsewhere, or one that a cloud program keeps the same on several PCs: the sign-in can be renewed only once each time, so the copies would sign each other out.
  For Claude and ChatGPT it is the folder of the command, `CLAUDE_CONFIG_DIR` or `CODEX_HOME`. Their windows need another folder, which OmniGraft makes, so you sign in there once more. A folder that you made for the window of Claude (`--user-data-dir`) works as well: then Claude Code gets the new one.
  It never moves, copies, cleans or deletes anything in the folder, also not when you remove the account, erase everything or restore a backup, and a backup or a file for another PC doesn't take it along. So conversations in it can't be deleted or copied to another account, and none can be copied into it. The app itself goes on writing there.
  Refused are the folder the app uses by itself, one that is in the list already under any name, one inside or around another account's, and one on a network, inside Linux or on a drive that can be taken out.
  While its drive is locked or not connected, what was counted stays, and the account isn't taken for signed out. If you later let the app's own variable lead to the folder, it shows only as the account "default", and OmniGraft says so when you use the other name.
- **Signed in or not** is told by the file with the sign-in: `credentials\kimi-code.json` or `auth.json`. No key or token in it is shown, logged or saved elsewhere. For Grok the email address in it is shown, and hidden with **Hide names**. Kimi writes no name.
- **Other programs of the same name** are left out. A community project is also called `grok` and also uses `.grok`. OmniGraft takes a `grok` only where the maker's installer or WinGet puts it, with the files of that installer beside it. A `kimi` from npm or pnpm is found through its package.
- **Conversations** of both can be listed, read, searched, exported and continued, see [Conversations](#conversations).
- **Not there yet:** the limits of Kimi. [What works with which app](what-works.md) lists the rest. Such an account says so where you choose it, and is counted nowhere as zero.
- **Why not the limits of Kimi:** Kimi writes them down nowhere on this PC, and its maker describes no way for other programs to ask its service. Kimi can start a server on this PC that tells them, but the sign-in can be renewed only once each time, and that server renews it by rules that can change with each of Kimi's frequent updates. Another Kimi that is open could then lose its sign-in. Starting it also marks prompts that still wait as failed and clears away unfinished worktrees, and Kimi's guidelines say that a subscription is for interactive use only. This is from Kimi's source of 27 December 2026, version 2.11.1. The web page below is the same server. It starts only when you choose it, for an account of which no other Kimi was found open, and OmniGraft reads no limits from it.
- **Kimi's own web page.** **Open web page of Kimi Code** in the menu and the details of an account runs `kimi web` as that account, without a window, and shows its page in your default browser. It needs Kimi Code 2.7 or newer.
  - **Only on this PC:** it listens on `127.0.0.1`. OmniGraft asks Windows whether that is so and whether the port belongs to the program it started, and ends it otherwise. Each account has a usual port of its own, as a browser keeps what a page remembers by its port. If that one is taken, another is used.
  - **Its token:** Kimi makes a new one for each start and hands it to OmniGraft directly. OmniGraft keeps it in memory only, never in a log, a file or a command line. The browser is given an address that works once, for a minute at most, and leads on to the page. The page then keeps the token in the browser, where it is worth nothing once Kimi has ended.
  - **One Kimi at a time:** on Windows two Kimis of an account don't wait for each other when they renew the sign-in, and the account could then be signed out. So the page doesn't start while a command of Kimi runs as this account, and OmniGraft's window opens no terminal as this account while the page is on. A desktop shortcut, a short command or `omnigraft run` isn't held back, so stop the page before you use one.
  - **Only for accounts you added:** Kimi's desktop app and editors also use the sign-in that was already there, and OmniGraft can't tell whether one of them is open.
  - **Terminal options:** the folder and the variables of the account count for the page too, its other options don't. With a permission level there, such as **Only read and plan**, or with `--plan` among the options, the page doesn't start, as it wouldn't keep to that.
  - **How long it is on:** until you choose **Stop web page...** or OmniGraft ends. Closing the tab in the browser doesn't stop it. Stopping asks Kimi to end, and ends it after 10 seconds if it hasn't, together with the programs it started. One with a window of its own, such as an editor, stays open. If Windows doesn't let OmniGraft end one of them, it says which. What Kimi is still doing there is cut off, and the conversations stay. If its account leaves the list while the page is on, the page is stopped too.
  - **When OmniGraft ends:** quitting, or installing an update by hand, asks first. An update that installs by itself waits, and settings can be put back or reset only once the page has been stopped, as OmniGraft restarts for that. If OmniGraft crashes, or you sign out of Windows, Windows ends Kimi with it. A command that Kimi's agent was running can go on then, as can programs that you opened from the page, such as an editor.
  - **What it sends:** OmniGraft sends nothing. Kimi asks its own service for the list of models as soon as it starts, as it does in a terminal. This is from the same source, and was tried with a stand-in, not with a real Kimi.
- **Going back to an older version** keeps your other accounts: what belongs to Kimi and Grok is in files of its own, whose names begin with `more-`. Without accounts or notes of the two there are no such files, and backups are as before.
- **If one of these files is lost or damaged,** the other accounts and their notes stay, and OmniGraft names the file that it is about. It is written anew with the next change of any account, as `accounts.json` is.

## The commands

**Settings > Accounts and files > Programs** shows which Claude app and which Antigravity app OmniGraft opens, and lets you choose another copy. Its file must have the app's own name, because OmniGraft recognises an open window by that. In **Commands…**, **Use this one** and **Choose a file…** do the same for a command. This counts for what OmniGraft starts: terminals you open yourself use the copy that Windows finds. Limits of ChatGPT are still read with the copy inside its app when there is one, as that one fits the sign-in. A chosen program that is gone counts as not chosen.

**Settings > Windows and updates > Commands…** looks for `claude`, `codex`, `agy`, `kimi` and `grok` in the folders of the `PATH` and in the places their makers install them to.
It tells from a copy's place and files how it was installed, and offers only the update that belongs to that: the command's own, npm's or WinGet's.
The update runs in a terminal that you can read, after a question. OmniGraft removes no copy; it shows the line for that, to copy.
**Install…** for a missing command works the same way: the question shows the line that runs, which is the maker's own, and a terminal runs it with the rights you have. Then OmniGraft looks again and says whether the command is there. A terminal that was open before may not find it yet.
Kimi and Grok aren't updated while a session of them is open on this PC, whichever copy it uses: OmniGraft says so beside the button and starts nothing. It goes by the file that a program was started from, so another program called `kimi` or `agent` is no reason. When Windows doesn't say the file, such as of one that runs as administrator, nothing is updated either, and you get the line to run yourself.
Grok can leave a server running in the background after its last session. Its own update deals with that. WinGet and npm would fail at the file in use, and WinGet could leave you without the command, so there OmniGraft says how to end the server first. For the others, the question says to close open sessions first.
What Kimi's own updater downloads is put in place only when `kimi` starts next, so until then the old version is shown. By their public source of December 2026, neither `kimi upgrade` nor `grok update` renews a sign-in. Both read who is signed in for the maker's own statistics.
**Whether a newer version is out** is asked only while that window is open, for the copies you have, and each address at most once a day (after no answer, once an hour). A copy from npm is compared with what npm has, one from the maker's installer with the small public file that this installer reads itself, as those can differ. For a copy from WinGet or inside an app OmniGraft can't tell, and says nothing. Only the address is sent: no sign-in, and nothing about you, your accounts or your version. What came back is kept in `command-versions.json`. **Stay offline** stops it.
Copies inside WSL, an editor or the apps aren't listed.

## The terminal

**Settings > Windows and updates > Terminal** chooses what OmniGraft opens: the Command Prompt, as long as you choose nothing, or Windows Terminal, PowerShell 7 or
Windows PowerShell if they are on the PC. It counts for **Open terminal as this account**, for signing in to Claude Code and for continuing conversations. If the chosen one
is gone, OmniGraft says so and opens no other. An update of a command always opens in the Command Prompt, because OmniGraft waits for its end, which Windows Terminal doesn't tell.

- **The folder** is your own user folder, or the one you save under **Terminal options…** of the account. **Open terminal in another folder…** takes any other for once and offers
  the last five again. A folder you choose that is gone, on a missing drive, on the network or inside Linux gets a message and no terminal.
- **Terminal options…** also keeps options, variables and a permission level for the account's command, and shows the whole command before you save. They are added when
  OmniGraft opens a terminal, with `omnigraft run <app> <name>` without arguments, and each time a conversation is continued by its ID: here, with **Copy command**, or when you type such a
  command yourself, like `omnigraft run claude <name> -- --resume <id>`. With any other arguments, only yours count. Signing in, reading limits and the desktop app never get them.
  **Key instead of a sign-in** there gives an account that you added a token from `claude setup-token`, an API key of the Claude Console or of xAI, or an access token for Codex. It is encrypted like the other values and goes along with every start of the command, also with arguments of your own, but never to the desktop app. An API key is paid for apart from any plan, and such an account shows no limits.
  The apps' own accounts have no terminal options. A permission level that a newer version set is kept, and the command doesn't start from here until you choose another one or update.
- **What you type goes through no shell.** The terminal's line has only the path of the `omnigraft` command and plain words. That command reads the options from `starts.json` and hands
  each one to `claude`, `codex`, `agy`, `kimi` or `grok` as it is.
- **Permission levels:** OmniGraft offers only ones that ask first or only read, and never writes one into an app's settings. For `agy` it hands them over with `--settings`, which counts for that session only and there replaces the mode and the tool permission of your own settings, also stricter ones. If you type an option that can end the questions or the sandbox, a warning
  stands beside the box. It knows the options the makers describe and can miss a new one.
- **Variables:** a value is encrypted for your Windows account (DPAPI) and isn't shown again, and nothing of this is exported. The command and all it starts can read it. Names that could change
  whose account is used or who pays, such as `ANTHROPIC_API_KEY`, `OPENAI_API_KEY`, `CLAUDE_CONFIG_DIR` or `USERPROFILE`, are refused, and left out if they are put into the file by hand.
  A value has one line and at most 4000 letters. A longer one is refused and not cut.
- **Windows Terminal** gives a new tab its own variables. So an OmniGraft that is started with `OMNIGRAFT_HOME` doesn't open it, as the tab would use your usual accounts.
  The same goes for an app's own account when OmniGraft was started with another `CLAUDE_CONFIG_DIR` or `CODEX_HOME` than the one saved in Windows: the tab would use other files, and
  so perhaps another account, than the one shown.

### In Linux on Windows

**Open terminal in Linux** in the menu of an account, or `omnigraft linux <app> <name>`, starts the command of Claude, Codex, Kimi or Grok that is installed in your usual Linux (WSL), as this account. It gets the account's folder on the Windows side through its variable, such as `CLAUDE_CONFIG_DIR`, so nothing is copied and there is still one login. The command has to be installed in Linux first. Antigravity isn't offered, as its command knows no such variable. While it runs, the account counts as in use.

### A temporary session

**Add account > Start a temporary session…**, or `omnigraft temp <app>`, runs the app's command once in a folder you choose, without an account in OmniGraft. You sign in there, or give the command a key yourself.

- It gets a new folder of its own under `temporary`, as an account has one, with a folder for temporary files in it. When the command ends, OmniGraft ends what it started and that still runs, and deletes this folder: the sign-in, the history, the settings and the temporary files. They don't go to the Recycle Bin.
- Programs with a window of their own go on, such as the browser that was opened for the sign-in. The browser keeps what it always keeps. Until they have ended, the temporary files of the session stay, and go with the next start of OmniGraft or the next temporary session after that.
- **What stays:** everything the session changed in the folder it worked in or elsewhere on your PC, and what the maker of the app keeps on its servers. A sign-in can still be listed there: sign out in the command first if you want it gone.
- When you close the terminal, the same happens. When the PC or OmniGraft is ended in the middle, the folder is deleted within minutes of the next start of OmniGraft, or with the next temporary session.
- It isn't listed under **Accounts**, **Agents** or **Conversations**, its tokens aren't counted, and terminal options, services and proxies of your accounts don't count for it.

### Only on one network

**Terminal options… > Internet > Only on this network** keeps an account to one network, or to a VPN. While that isn't connected, OmniGraft doesn't open the account's app, terminal or web pages, gives it no planned task, and doesn't read its limits. It says so beside the account.

- The list has the networks this PC is connected to now, as Windows calls them, and the VPN programs that are on. For another one, connect to it first.
- A network is told by the number that Windows gave it, so another one of the same name doesn't count. A VPN is told by the name of its adapter.
- An app that is open already stays open when the network goes, and what you start without OmniGraft isn't held back. So this guards against a mistake and is no lock.
- While Windows doesn't say which networks are on, the account isn't opened either.

## Short commands and project folders

Both are under **…**, **Short command and project folders…** of an account, and in the command as `omnigraft alias` and `omnigraft project`. Neither changes what plain `claude`, `codex`, `agy`, `kimi` or `grok` do.

- **A short command** such as `claude-work` starts the account's command from any terminal and hands on everything behind it, `--help` included, as `omnigraft run <app> <name>` does.
  The exit code comes back. OmniGraft never makes one by itself. What you saved under **Terminal options…** is added in the same cases as with `omnigraft run`: without arguments, and when a conversation is continued by its ID.
- **The file** is the `omnigraft` program under a second name (a hard link), in `short-commands` in OmniGraft's folder. Explorer shows its full size, but it takes no space of its own. A script can't do
  the same: the Command Prompt reads what is behind the name of a script a second time, so a `&` or `%` in it could start something else, and Windows PowerShell runs no scripts until you allow it.
  OmniGraft and its folder have to be on the same drive, formatted with NTFS.
- **The word** has small letters, digits and at least one hyphen. Words of Git, PowerShell's own way of naming commands, names of the makers' tools, everything that your PATH finds already and the word of
  another account are refused. A program of the same name that later comes to a folder behind OmniGraft's in the PATH changes nothing. One in a folder before it would start instead, and OmniGraft says so.
- **Your PATH** is the list of folders that terminals search. OmniGraft changes it in two cases: the installer adds the folder for `omnigraft` itself, as below, and otherwise only you do, with the exact folder before you. It adds that folder at the end, leaves the rest as it is, and takes out only
  what it added, once the last short command goes or OmniGraft is uninstalled. When `short-commands.json` was moved aside, nothing says any more who added the folder, so an entry of exactly this folder counts as OmniGraft's. An OmniGraft that is started with `OMNIGRAFT_HOME` never changes it, with one exception: uninstalling it also takes out what its own installer put into the usual folder before you set that variable. If you want to move that folder, turn off **Type omnigraft in every terminal** first. Otherwise its entry stays in your PATH and leads nowhere. Words of another copy stay.
- **Renaming** an account keeps its word. **Removing** it takes the file away, also while the command runs. What runs goes on, and its file waits in `short-commands-old`, where no terminal looks, until it has ended. OmniGraft
  deletes it a few minutes later, or when it starts the next time. After an update, OmniGraft renews all files when it starts. A file in that folder that OmniGraft didn't make is never changed or deleted.
- **An account that is only missing from the list**, as when `accounts.json` was moved aside to repair it, keeps its word. Until it is back, the word starts nothing and says so. `omnigraft alias <word> --remove` takes away one that nobody needs any more.
- **An update** of OmniGraft goes ahead while short commands run, and while a session does that OmniGraft opened or that you started with `omnigraft run`, `resume`, `login` or `linux`. The session goes on with the version it began with, and the next one gets the new version.
  For that, sessions run from the `omnigraft` program under a second name (a hard link) in `session-programs`, which takes no space of its own until the next update. OmniGraft deletes the one of an earlier version a few minutes after its last session ended.
  An update still waits for the other commands, such as `omnigraft screen` and `omnigraft mcp`, for one that was started by the full path of the installed `omnigraft.exe`, and for all of them when `%USERPROFILE%\.omnigraft` is on another drive than OmniGraft or on one without hard links.
- **Uninstalling** leaves only the files of what runs at that moment, and the next installation deletes them. A command counts as running also when Windows says nothing about it, as for one in a terminal that runs as administrator. When another copy of OmniGraft with the same accounts made the words from its own program and is still there, they stay with it.
- **`omnigraft` itself** is made known by the installer, with a file beside those of the short commands and their folder in your PATH. It doesn't ask, so OmniGraft says it when it first opens, with the place to undo it. It does nothing when there are short commands already,
  when terminals find another `omnigraft`, or with `OMNIGRAFT_HOME`. An update never does it. **Settings > Windows and updates > Type omnigraft in every terminal** turns it on and off, and so do `omnigraft alias omnigraft` and `omnigraft alias omnigraft --remove`.
  Once you took it away, no installation adds it again, also after uninstalling, for as long as OmniGraft's own folder is kept, and also when the folder stayed in your PATH for another short command. It counts as a short command, so the folder leaves the PATH with the last of them all. When another `omnigraft` comes first in the PATH, both say so.
- **A project folder** is tied to one account for each app, for itself and all below it. The nearest one above counts. Capital letters and links make no difference. When a folder was tied through a link that is gone or leads elsewhere now, `omnigraft run` starts nothing in the folder it led to and says so. It has to be on a drive of this PC. When a folder was tied to another account before, OmniGraft names that one. Nothing is written into it.
- **It counts for `omnigraft run <app>` without a name**, also when options follow, as in `omnigraft run claude --resume`. A word would be taken for a name, so put `--` before it: `omnigraft run codex -- exec "explain this project"`. One line on the error stream says which account is used and why. A name you give always wins. Without a
  tied folder, or when its account isn't in the list any more, nothing starts and a message says what to do. OmniGraft never takes another account instead.
- **An account you prefer** is used by `omnigraft run <app>` and `omnigraft open <app>` when you name none and, for `run`, no folder above is tied. Choose it in the same window or with `omnigraft prefer <app> <name>`. When it is removed, nothing starts until you choose another.
- **Open terminal in another folder…** offers the account's own project folders first, and says when one of the last folders is tied to another account. It still opens as the account you chose.
  Continuing a conversation, signing in and opening an app don't look at project folders, because there the account is chosen already.

## A browser for each account

**Open claude.ai as this account** under **…** starts your installed Edge or Chrome with a data folder only for that account. You sign in there once yourself.
The app keeps its own sign-in, so signing in or out in one doesn't change the other.

- The folder holds a live web sign-in. Whoever can use your Windows account can open the page as that account.
- OmniGraft never reads what the browser keeps there, and leaves the folder out of exports. Removing the account together with its files deletes it.
- In a new folder OmniGraft writes one small file, `Local State`, before the browser's first start. It says that your Windows account has a password.
  Without it the browser would try an empty one to find out. Windows counts that as a failed sign-in, and some PCs lock you out after a few.
- The default account has no such browser, because your usual one is for it.

### Your chats, projects and artifacts in OmniGraft

**Chats, projects and artifacts online…** under **…** beside an account of Claude opens claude.ai in a window of OmniGraft, with buttons for its pages. They are the site's own pages, so you search, rename, share, publish and delete there as in a browser.

- **You sign in there once for each account**, on the site's own page. This sign-in is apart from those of the app, of Claude Code and of the account's own browser. Google often refuses its sign-in in windows like this one; going on with your email address works.
- **OmniGraft doesn't look into the page.** It runs nothing in it, reads nothing from it, and makes no requests of its own to claude.ai. It only knows the address, to show whose page it is. So it can't tell whether you are signed in, and can't put the artifacts of several accounts into one list.
- **The sign-in is a live one.** It is in `browser\inside` in the account's folder, or in `online\claude` for the default account. Whoever can use your Windows account can open these pages. It is left out of exports, and goes when you remove the account together with its files or erase everything.
- Links that lead elsewhere open in your usual browser. **Open in browser** shows the same page in the account's own browser.
- For ChatGPT it is **Usage and chats online…**, with the pages of chatgpt.com about usage and your chats. There you see figures that Codex itself doesn't tell. OmniGraft shows the page and copies no figure from it.
- It needs Microsoft's WebView2, which is part of Windows 11. It uses the proxy that you chose for OmniGraft, and doesn't open while **Stay offline** is on. A page that is open already goes on.

## Signing in from OmniGraft

**ChatGPT.** **Sign in…** under **…** beside an added account asks Codex's own app server for a sign-in (`account/login/start`, which OpenAI documents), with the
account's folder. Codex gives a link to ChatGPT's page, or a page and a short code. Codex talks to ChatGPT and saves the login. OmniGraft never sees your password.

- Only `https` pages of `chatgpt.com` and `openai.com` are opened. The link and the code are never logged or saved. If you copy one, it is kept out of the clipboard's history.
- Nothing else can use the account's login meanwhile, and the ChatGPT window of the account has to be closed first.
- The same goes for the background server that Codex can start from a terminal, because it could write the old login back. OmniGraft names the command that ends it.
- The old login stays until the new one is finished, also when you cancel. Afterwards OmniGraft compares the account and the email address with those before, and
  says when they differ. If one of them isn't known, it says nothing about that.
- Codes may have to be allowed first in ChatGPT's security settings, or by the admin of a workspace.

**Claude and Antigravity.** **Sign in to Claude Code…** and **Sign in to agy…** run the command's own sign-in, `claude auth login` or `agy login`, without a terminal. You sign in on the maker's page in your browser, and the command saves the login itself. OmniGraft sees neither your password nor the login, and says how it ended.

- Claude Code opens the page by itself. For Antigravity, OmniGraft opens it in your usual browser, only when it is a page of `accounts.google.com`.
- **Use a terminal instead** runs the same command in a terminal, for when the browser doesn't come back and shows a code to paste. OmniGraft can't see how that ends.
- The apps have a sign-in of their own: open the account and sign in there.

**Kimi and Grok.** **Sign in…** opens a terminal with `omnigraft login`, which runs `kimi login` or `grok login --device-auth`. The list shows by itself when that is done.
An account of Kimi belongs to kimi.ai or kimi.com. The window says which one is used and lets you change it, because Kimi would only guess in a new folder. In a terminal it is `omnigraft login kimi <name> --region global` or `mainland-cn`.

## Environment variables

These are removed when OmniGraft starts an extra account, or a desktop app, because
they could answer for the wrong account. This does not cover a desktop app that
Windows itself has to start, which is Claude installed as a Windows package and the
`default` ChatGPT. Those get the variables saved for your PC. By
[its documentation](https://code.claude.com/docs/en/authentication) the Claude app
doesn't use `ANTHROPIC_API_KEY`, `ANTHROPIC_AUTH_TOKEN` or `ANTHROPIC_BASE_URL`, unless
it is set up for another provider. It says nothing of `CLAUDE_CODE_OAUTH_TOKEN` and
`ANTHROPIC_CUSTOM_HEADERS`.
[Checking for problems](#checking-for-problems) names what is saved.

- Variables that begin with `ANTHROPIC_`, `OPENAI_`, `GEMINI_`, `GOOGLE_GEMINI_`,
  `CLAUDE_`, `CODEX_`, `AGY_`, `ANTIGRAVITY_` or `JETSKI_`, and `KIMI_`, `GROK_` or `XAI_` for an account of
  Kimi or Grok. These hold API keys, but
  also settings such as a chosen model or server address. Those that say where Git
  Bash or a network certificate is are kept
- `GOOGLE_API_KEY`, `GOOGLE_APPLICATION_CREDENTIALS`, `CLAUDECODE` and
  `ELECTRON_RUN_AS_NODE`

`omnigraft run <app> default` passes your environment on, API keys included, the same
as running the command yourself. Only variables that lead into another OmniGraft
account are removed. If you set `CODEX_HOME` or `CLAUDE_CONFIG_DIR` yourself, sign-in
and usage for `default` are read from that folder too.

## Which accounts are open

OmniGraft looks at the running Claude, ChatGPT and Antigravity programs and compares
the data folder each was started with. A match on the program name alone is not
enough, so it does not mistake one account for another. The `default` account has no
folder to compare, so it is the program started without one. Scripts that an app's
agent runs with the app's own program are left out.

Closing an account asks its window to close, the same as the X button. Some apps
keep running without a window when you do that, so OmniGraft then stops them, after
asking you first. `omnigraft close` only asks, unless you add `--quit`. Stopping
works the way Windows does it when you sign out: the app is told to save, gets a few
seconds, and is then stopped.

**Restart…** and **Close…** ask the same question for one account, for several and for all of them, and only once. All of them are also those of apps that you hide in Settings. The question names the accounts, or counts them for each app while names are hidden. It says
how many agents are at work or wait for an answer there, if that can be told within three seconds, and which open accounts stay open because they are an app's own account: the window closes and restarts only accounts you added.
Your yes also covers stopping an app that keeps running without a window. A ChatGPT that doesn't answer within 10 seconds is stopped by force, which the question says when one is among them. A Claude or Antigravity whose window stays, such as one that asks you something, is left open.
It is never started again, and OmniGraft says so. Before an account is started again, OmniGraft asks Windows up to five times, a second apart, whether it has really ended.
An account that you closed yourself before its turn came stays closed, and OmniGraft says that too.

If you quit OmniGraft meanwhile, it first finishes with the account in hand, so that none stays closed that was to be restarted. It leaves the others as they are.
An update of OmniGraft waits until all of them are done, and says so beside its button.
What came of it can be copied like every message, with the reason for each account that failed, also from the bar that has room for the first line only.

ChatGPT gives its icon near the clock a fixed ID, so Windows shows that icon for only
one copy, and the others have none. While OmniGraft runs, it adds an icon of its own
for each open extra ChatGPT account.

## Updates of the apps

### Updates of Claude

All accounts use the same Claude program. When Claude updates itself, Windows closes every open account, and only your main one comes back.
OmniGraft remembers which accounts are open. When one ends, it looks in Windows' log of app installs for an update of Claude at that moment.
It opens an account again only if it finds one and the new version is installed. After an ordinary quit, a sign-out or a failed update it opens nothing.
From that log it uses only the time, the kind of entry and whether it is about Claude. Nothing of it is kept or shown.

- It waits 10 seconds, and up to 90 when Claude or Claude Graft may open an account by itself.
- It does so on a locked PC too. OmniGraft tells you once you have unlocked it, and tries once more what didn't open.
- When an account that wasn't open before lists the same conversations, it opens nothing and offers **Open again** instead.
- What came of it stands under the heading of Claude, or over the list while Claude is hidden.
- If your main account opened although it was closed before, you can close it there. Claude is asked to close and never ended by force.
- The older `.exe` install of Claude is different: an update there ends only the account in which you chose to restart, and then opens your main Claude. OmniGraft reads in the log that Claude's updater keeps in `%LOCALAPPDATA%\AnthropicClaude` whether it waited for just that program, and opens the account again. The other accounts go on in the old version, see below.
- It works only while OmniGraft is running. Work and terminals inside Claude don't come back.
- Turn it off for all three apps under **Settings > Accounts and files**.

The version under the Claude heading comes from Windows' list of installed apps. OmniGraft asks no server for it.

### Updates of ChatGPT and Antigravity

They close every open account too, once somebody chooses the update inside one of them.

- **ChatGPT** is installed by Windows, so OmniGraft finds it in the same log as Claude. It waits 30 seconds, or up to 90 for your main account, and then opens what is still closed.
- **Antigravity** has an installer of its own that Windows doesn't write down. OmniGraft sees that accounts ended together and that the program was replaced by a newer version within three minutes. It opens the others once the installer has ended and your main account is back. If that one doesn't come back, the installer may have run because you quit the app, so OmniGraft only offers **Open again**, also when you opened that account from OmniGraft. It can't tell when you open it from the Start menu within that time.
- **Before an update**, OmniGraft looks once a minute whether a newer version lies ready on this PC. If so, and at least two accounts of the app are open, it looks whether a session in one of them is at work or waits for you. It then names that account under the heading of the app, and tells you once for each version while OmniGraft runs. It doesn't look while conversations are turned off in the settings. It can't stop the update, and it can't see work that the app hasn't written down.

It asks no server for any of this.

### Install a newer Claude

**Look for a newer version** under Claude on the **Accounts** page asks Anthropic which version is the newest, only when you choose it or have turned on [updates while nothing is at work](#update-claude-while-nothing-is-at-work). If there is a newer one, OmniGraft asks before it does anything, and names the accounts that will be closed.

- **It downloads first**, from `downloads.claude.ai`, while you go on working. **Stop** ends that and deletes the file. OmniGraft goes on only when the package has the name and publisher of the Claude you have and the version that was offered. Windows checks its signature.
- **Then each open account is asked to close.** None is stopped by force. If one stays open, for example because it asks you something, nothing is installed. A message that you haven't sent can be lost, and what runs in the app stops.
- **Afterwards the same accounts are opened again**, also when the installation failed.
- Windows can ask for an administrator. If it refuses, OmniGraft says why.
- The older `.exe` version is updated by WinGet in a terminal that you see.

### Update Claude only when you ask

**Settings > Accounts and files > Update Claude only when I ask** is off at first. **Stop its updates…** uses the setting that Anthropic documents for organisations, [`disableAutoUpdates`](https://support.claude.com/en/articles/12622667-enterprise-configuration-for-claude-desktop).

- **Security fixes wait too.** Turn it on only if you update Claude yourself from time to time, with **Look for a newer version** on the **Accounts** page.
- **Windows asks for an administrator**, because nobody else may write there. OmniGraft asks you first and shows what it adds: the value `disableAutoUpdates` = 1 in `HKEY_CURRENT_USER\Software\Policies\Claude`. That is for your Windows account only, and for all your accounts of Claude in it.
- **Nothing of anybody else is changed.** If your organisation or another program has set anything for Claude, for you or for the whole PC, OmniGraft writes nothing and says so. If the PC gets such settings later, they count and yours doesn't, as Claude then looks at nothing else.
- **Let it update again…** takes away just this value, and the place for it if OmniGraft made it. OmniGraft remembers that in `claude-updates.json` on this PC. Neither a backup nor the file for another PC has it.
- **Claude reads it when it starts.** One that is open goes on updating itself until you close and open it again.
- By Anthropic's description, a Claude with any setting of this kind doesn't offer its choice of early versions.
- **Before you erase everything or uninstall OmniGraft**, let Claude update again. Erasing refuses until then. The uninstaller doesn't look, and the value would stay. An administrator can also take it away with the registry editor.
- It is about Claude for Windows. The command `claude` has its own updates.

### Update Claude while nothing is at work

All accounts share one installed Claude. When it updates itself, it looks only at its own sessions, and Windows then closes every account, also one that is in the middle of a task.
**Settings > Accounts and files > Update Claude while nothing is at work** lets OmniGraft choose the moment instead. It is off at first, and stops Claude's own updates first, as above.

- **Every 6 hours** OmniGraft asks Anthropic for the newest version and downloads it, but not on a metered connection or while **Stay offline** is on.
- **It installs only at a quiet moment**: nobody has used the keyboard or mouse for 10 minutes, and no session is at work in any account. It looks three times, a minute apart, and once more before each account is closed.
- **What counts as work**: a session of Claude Code, in the app or a terminal, that works, waits for an answer or did something in the last 65 minutes, and a task of Cowork that wrote something in that time. What can't be read counts as work too, and so does an open Claude that isn't in your list.
- **What it can't see**: a chat that is still being answered, and a message that you haven't sent. A session that was open but silent is closed, and you go on with it by hand.
- **Nothing is forced or asked.** If an account doesn't close, or work begins, nothing is installed, what was closed opens again, and OmniGraft tries later. If Windows wants an administrator, it says so and leaves that version to **Look for a newer version**.
- **After a week** without a quiet moment it tells you, so that security fixes don't wait unnoticed.
- It works only while OmniGraft is running, and not with the older `.exe` version.

### Accounts that still run an older version

An app that is open during an update can go on in its old version until it is closed. OmniGraft compares the folder an open account was started from with the installed version.
If it is older, the account says so in the list and in its details, and a line under the heading of the app names all of them, with **Restart…** for just these.

- It asks first and names them. Each app is only asked to close. One that doesn't close stays open as it is, and isn't started again. None is stopped by force.
- The app's own account can't be closed by OmniGraft, so you close and open it in its own window.
- This works for Claude and ChatGPT. The installer of Antigravity puts a new version into the same folder, so there OmniGraft can't tell and says nothing.

## Updates of OmniGraft

The installed app looks at the releases on GitHub. The portable copy doesn't update itself, and neither offers nor skips a version, as it shares its settings with the installed one.

- **How often** is up to you, under **Settings > Windows and updates > Check for updates**. Without a choice, it checks at each start and every 12 hours, and looks every 15 minutes at one small file that names the newest version.
  **Once a day** and **Once a week** count from the last answer, also over a restart, and ask nothing in between. A check without an answer is tried again after 15 minutes.
  A time in `settings.json` that is still to come, as after a wrong clock, doesn't count. **Only when I ask** leaves it to the button.
  A version that was found and is neither installed nor skipped is offered again at each start, whatever you chose, and nobody is asked for that.
- **If your settings can't be read when OmniGraft starts**, or the file is damaged, it doesn't know what you chose. It then checks for updates only when you ask, and downloads none by itself, until you choose otherwise or open it again. This is not saved.
- **Before every install OmniGraft asks GitHub anew**, when you choose **Install and restart** or **Restart now**, because the version can be withdrawn, replaced or have a successor since the last check. What is there already isn't downloaded again.
  If another version is out by then, nothing is installed: it is offered in place of the first, with its own **What's new** and **Skip this version**, and waits for you to choose it. The same version with other contents is downloaded again and installed.
  Without an answer from GitHub, a download that is there and fits the last answer since OmniGraft started is still installed.
- **Cancel download** stops it at once and deletes the part that was there. The version is offered again in the same place, and OmniGraft doesn't begin that download again by itself until it is restarted.
- **A download only counts when it is whole**: its checksum must fit what the release has now. That is looked at after each check, also the one before it is installed. One that was cut off, damaged, withdrawn or published again with other contents is deleted.
- **The buttons take each other's place**, so for one second after a change a press there does nothing. A double click on **Cancel download** therefore can't install. The keyboard is never moved to the button that installs, but to the text beside it, one Tab before.
- **Skip this version** leaves that one version alone: it isn't offered, downloaded or told of again, and the next one is. If it was downloaded already and waited for the restart, the download is deleted. Below the menu it then says which version you skipped, with **Offer it again**.
  A check by hand says that the version is out and that you skipped it.
- **Nothing is installed by itself** unless you turn on **Settings > Windows and updates > Install updates by itself**. Otherwise that happens when you choose **Restart now**, **Install and restart**, or the button in the notification. The choice stays on this PC: a backup of your settings doesn't take it along.
- **When it installs by itself**, it waits until no window of OmniGraft has been open for 5 minutes, also none of a page or a dialog, or its window was left behind others for an hour (see below), and until nothing is going on: a command or short command in a terminal, another program from OmniGraft's folder (such as the demo, or an OmniGraft with a folder of its own), a session or app that uses OmniGraft's small programs for messages or questions about usage, for as long as it is open, a sign-in, an account being opened, usage being read,
  a message or file for a session, a question that waits for an answer, a dictation or its words, a backup, a restore, an erase, a search in conversations, an update of Claude, a program of an agent being stopped, a web page of Kimi that is on, or a PC that is kept awake for some hours. The mini window and the rings at the edge only count while the mouse or the keyboard is on them, and are there again afterwards. It looks again every 15 minutes.
  What a notification left out while details are hidden can name a conversation, so it isn't saved, and the installation waits until you click on it or open OmniGraft, for a day at most, however much more comes. The dots of agents that have finished are kept over the restart. For that, the settings note which sessions they are, without their titles, until the next start.
  It asks GitHub first, as with every install, and without an answer it installs nothing. Then OmniGraft comes back by the clock, without a window. Its main window doesn't count as open while it is minimized. If its button was in the taskbar, it is there again afterwards, still minimized. Nothing pops up, but **Past notifications** has a line about it.
  Until then, the text below the menu says what it waits for and what ends that: a window that is open, also behind others, a PC that is kept awake, a web page of Kimi that is on, other work that has gone on for more than a minute, or a terminal or session that was in the way at the last try. The icon by the clock says it under the mouse, and so does the notification that comes after a day. A window behind others counts as open for the first hour.
- **A window that was left behind others** doesn't hold the update back for ever. When OmniGraft looks once a minute and finds it 60 times in a row not in use and with nothing of it to be seen, it installs as above. It has to be wholly covered by windows of other programs, or be on another virtual desktop. One that Windows calls see-through doesn't cover anything; it doesn't say so of all, such as a terminal with a clear background.
  An hour, because somebody who works beside it looks at it again within that time, and a covered window says less than a closed one. Time in which the PC sleeps doesn't count, and one look at the window begins the hour anew. So does a screen that is gone, comes or changes, as Windows moves windows about then. A window that shows even in part stays as it is, and so does one that you keep above others.
  Afterwards the window is there again behind the same windows, on its virtual desktop too, with the same place, size, page, position in the page, search, filters and chosen account or conversation. The calendar of resets keeps its period, its form and the account you chose in it. It doesn't take the keyboard and doesn't flash. A list that shows other things meanwhile, such as new conversations, keeps the row that was at the top. A page that you hadn't opened gets its part when you open it.
  It still waits while something in the window would be lost: text that you typed and didn't save, an open dialog or list, a page in a window of its own, several chosen rows, colours that you can still put back, or a search in conversations that you stopped or let go on in helper agents.
  Every message counts too, on any page, as only this run of OmniGraft knows what came of something: a copy that failed, a health check, a backup, a message to a session, settings that were put back or are no longer kept the same on several PCs. Only what a new start finds out again by itself doesn't, such as when usage was read. A notification that offers to open an account is waited for too, for a day at most, as Windows takes it away with OmniGraft. What the same settings on several PCs told doesn't hold it back: it is there again after the restart, until you dismiss it. A change of yours that OmniGraft couldn't note for your other PCs yet holds back every update that installs by itself. While there is such a thing, the icon by the clock doesn't say that being out of sight is enough.
  What the new version has to know for that is in one small file in the folder for temporary files, encrypted for your Windows account. It holds what you searched for and chose on each page, how far down you were, and the numbers that Windows gave the windows above it, never the text of a conversation. OmniGraft deletes it at its next start, before it uses it, and ignores one that is damaged; the window then opens behind all others.
  If you open OmniGraft while it is being installed, that start ends at once, and the window comes as soon as the new version runs. If you go back to the window in the last moment, it comes back in front. Click or scroll while a page still loads, and it only stops moving to where you were; what you searched for and filtered comes back, unless you chose something else there already.
- **The shortcuts of your accounts are only for reading while an update is installed.** The updater would otherwise give each of them OmniGraft's icon and its name for Windows, and Windows would put the windows of open accounts under one button of the taskbar.
  The new version sets this just before the updater turns to the shortcuts, on the desktop, in the Start menu and among the pinned ones, and takes it back when it starts. If you run the installer by hand over an installed OmniGraft, nothing asks it to. It then repairs the shortcuts and the buttons at its next start, and these flicker for a moment.
- **Each version is tried once.** That is written down before it begins, and when it can't be, nothing is installed. If it fails, a notification says so and the version waits for you. The next version is tried again.
- **A notification with buttons** comes unless the window in front shows the update already. It installs with one click, and downloads first where that is still to be done, with its progress and **Cancel download**, which holds for everything up to the installation itself. **Later** asks again after a day, also when OmniGraft was closed meanwhile, and only about that version. It installs only the version that it names: if another one is out by then, or none, the window opens and says so.
  While details are hidden, or when Windows can't show buttons, it is a plain notification as before. The quiet hours hold it back like others. The portable copy can't update itself, so it isn't told of updates.
- **Get test versions** in the same place offers versions that aren't out for everybody yet. They are marked as pre-releases on GitHub, and OmniGraft leaves those out for everyone who didn't choose them. For those who did, it asks for the whole list every hour, as the small file only names versions for everybody. With one of the other choices under **Check for updates**, that choice counts.
  Turned off, a test version that is offered or downloaded is dropped, and a running download stops. One that is installed stays until a newer version is out for everybody. OmniGraft never goes back to an older version, as that one could misread or lose settings that a newer one saved. Test versions and normal ones share their numbers, so the next normal version is always higher.
  **Settings > Help and about** says whether the version you have is a test version. The choice stays on this PC: a backup of your settings doesn't take it along.
- **PCs with an ARM processor** have an installer and updates of their own. A copy only ever gets updates for the processor it was made for, and passes over a version that came out without files for it. To change from the one for Intel and AMD, which also runs there, install the one for ARM over it. Accounts and settings stay.
- **The dot at the icon** by the clock stands there for as long as a version waits, at the first icon only. The words under the mouse say which. The letter or number makes room for it and is never covered.

### How downloads are counted

The number of downloads at the top of the README comes from GitHub, which counts how often each file of a
release was fetched. OmniGraft itself sends nothing for it, so nobody can tell who uses the app or how often.
Once a day, `tools/downloads.py` adds up the installers and the portable copies of all versions, and leaves out:

- our own tests, which install the version before to try the update,
- whatever fetches every file of a release, such as robots. These also fetch the list of checksums, which people hardly ever do,
- updates and checks for them, as one PC makes many of them.

One person who installs two versions counts twice, so it isn't the number of people. The figures of each version are in
[`details.json`](https://github.com/Wacns-Projects/omnigraft/blob/numbers/details.json) on the branch `numbers`.

## Memory and processor use

10 to 20 seconds after its last window is closed or minimized, OmniGraft gives back memory that it no longer needs. The panel and the menu by the clock count as windows here. While you dictate, that waits.

Two switches are under **Settings > Windows and updates > Performance**. Both stay on this PC: a backup of your settings doesn't take them along.

- **Low-resource mode** looks less often at what goes on: every 12 seconds instead of 4 at the agents, every 15 seconds instead of 5 at which accounts are open, and every minute instead of 20 seconds while only the icons by the clock show them.
  So news of an agent can come up to 12 seconds later. Changes that Claude Code notes in its list of sessions are still seen each second. Questions from agents, reading limits, alerts about them, backups and the shortcut keys keep their times. The speech model leaves memory after 30 seconds, so the next dictation has to load it again, which takes a few seconds.
- **Use graphics acceleration** is on at first. Turned off, the processor draws the windows, which helps when a graphics card or its driver shows them wrong. It counts at once.
  If you can't read the window at all, run `omnigraft settings no-graphics-card on` in a terminal. It counts at once there too.

## ChatGPT's sandbox

ChatGPT can run commands as two restricted Windows users, `CodexSandboxOffline` and
`CodexSandboxOnline`. There is one pair for the whole PC. Setting them up needs
administrator permission and gives them new passwords, which are saved only in the
profile that asked. The other profiles' saved passwords then stop working.

**Keep this sign-in as an account…**, in the menu of your usual ChatGPT, moves its login to a new account, so that it stays when somebody else signs in there. ChatGPT and Codex have to be closed. The login isn't copied, because each can be renewed only once and two copies would sign each other out: your usual ChatGPT is signed out afterwards. This is the only time OmniGraft deletes a file in its folder.

Each time an extra ChatGPT account opens, OmniGraft copies the latest setup into it
from your usual ChatGPT or another extra account. It never changes the usual one.

ChatGPT also lets those two users read most folders in your home folder. OmniGraft
refuses them its own folder, except the parts of a ChatGPT profile that commands need.
They can't read the saved logins.

**Repair command sandbox…** in the menu of a ChatGPT account helps when Codex can't run commands because of these passwords. It renames the setup files in that account, with `.before-repair` at the end, so that ChatGPT sets the protected area up anew the next time it needs it. Windows then asks for administrator permission once. ChatGPT has to be closed.

**Login file…** shows the `auth.json` of a ChatGPT account and lets you change it. ChatGPT has to be closed, and only text that has the form of a sign-in is saved. Whoever sees this file can use the account, so it isn't shown while names are hidden, and never written to the log.

## Usage

- **Claude:** reads the access token the app or command saved, and asks
  `api.anthropic.com`. If the token has expired, open that Claude once to renew it.
  OmniGraft does not renew it, because each refresh token works once and using it
  would sign Claude out. The app and Claude Code each have a sign-in, and they can belong to
  different people. OmniGraft uses the app's, and Claude Code's if the app has none that is
  still valid. Under **…**, **Colour, tags and note**, you can choose one of them, and only that one
  is then used. The list, the panel near the clock and `omnigraft usage` say so when the limits
  were read with Claude Code's sign-in, or with the one you chose.

  The app can keep logins for several organisations. OmniGraft uses the login of the one that
  was in use last, by the app's own `plan-usage-history.json`. If that login has expired or
  can't be used to read limits, OmniGraft doesn't use another organisation's instead. If the
  file is missing, or names an organisation that none of the logins is for, it uses the login
  that lasts longest. When you change to another organisation, the limits of the one before are
  no longer shown, and notifications start afresh. To notice that, OmniGraft saves a short code
  made from the organisation's ID, never the ID itself.

  Each reading sends one request, even when Claude refuses the sign-in. The next reading,
  a minute later at the earliest, then uses the other one, unless you chose. OmniGraft
  remembers a refusal only while it runs, so `omnigraft usage` always starts with the app's
  sign-in unless you chose the other. The choice counts for the command too.
  When an answer of Claude, ChatGPT or Antigravity says that the account is blocked, or that Google wants it verified first, the list marks it with **Blocked** or **Verify first**. Its details then have **Help page**, which opens the service's own page about that. OmniGraft knows this only from words seen in public reports, so a service that words it differently gets the usual message.
  When Claude answers that the payment is overdue (`subscription_past_due`, or words that say so), the account says so. When it answers that
  the sign-in isn't allowed for its organization (`oauth_not_allowed_for_organization`, or the sentence that says so), the account says that, and what to check:
  whether the plan is active, and in a team whether you have a seat and may use Claude Code. Claude doesn't give the cause, so OmniGraft names none. Of any
  other refusal with error 402 or 403 only the short code is shown and written to the log, never its sentence. A refused
  account is asked again by itself after 30 minutes, not sooner, and at once when you choose **Refresh**. The reason stays
  in view when Claude also asks for a wait.
- **ChatGPT:** starts `codex app-server` as the account and asks it. It uses
  the newest `codex` that the ChatGPT app keeps in `%LOCALAPPDATA%\OpenAI\Codex\bin`, then the one inside the app, then
  one you installed. Without the app, the one you installed goes first. Terminals and `omnigraft run` prefer the one you installed. Until when a plan is
  paid comes from the saved sign-in instead, if it says so. That date can be old:
  once it has passed, or ChatGPT last checked it more than a week ago, OmniGraft says when
  that was. It never says that a plan has ended.
- **Grok:** reads the last answer about the limit that Grok itself has written into its log, `logs\unified.jsonl` in the account's data folder. Grok adds one
  after each message. Nobody is asked, Grok isn't started and the sign-in isn't used, so this works offline too. The weekly or monthly limit, its reset and the plan are shown.
  - The figures are as old as the last use of Grok in this account on this PC, and say so: "As of" with the time, also in `omnigraft usage`, where `--json` has it as `asOf`. What you use elsewhere shows after the next message here.
  - The log doesn't say whose an answer is, and its time proves nothing: a Grok that was open before somebody else signed in goes on with the sign-in it has. But Grok names every key it reads, writes or takes over, by its last 12 characters. So an answer counts only when all keys that any Grok named here, from the start of the one that answered up to its answer, are the key in `auth.json` or one that it was renewed from. A renewal counts only when Grok asked for it with the old key and didn't find another key instead. Renewing the sign-in therefore keeps the figures.
  - Whatever can't be decided shows no figure: the start of that Grok is no longer in the log, its key came from a variable, or something else changed the file. OmniGraft then says what to do: close every Grok that is open in this account, open it again and use it once. The parts of keys are only compared, and never shown, logged or saved.
  - A sign-in without an email address, such as an API key, shows no figures: nothing would tell OmniGraft when somebody else signs in. Its tokens are still counted.
  - When Grok doesn't say how much is used, or the limit has reset since, OmniGraft says that and shows no figure. Old figures never cause a notification, a forecast up to now or an icon by the clock. The amounts of money in the log aren't shown, as their meaning isn't certain.
  - This is from the source that Grok's maker published on 29 September 2026. Later versions could write it differently: then nothing is shown.
- **Antigravity:** runs `agy` with its `/usage` command as the account. For an extra
  account this waits until a saved sign-in is found or you choose Refresh, because
  `agy` could otherwise start a sign-in. A version of `agy` too old to know the
  command answers it as a question, which uses a little quota, so OmniGraft does not
  ask it again until it is updated or OmniGraft is restarted.
  When `agy` can't renew its saved sign-in, for example without internet, it opens the browser to sign in anew. From 0.7.46
  Windows refuses every program that `agy` wants to start during this check, so no page opens. OmniGraft says that the sign-in couldn't be
  used and asks again at the next check. A copy of `agy` from Scoop or Chocolatey is left out of this, because there a small program has to start the real one.
  Starting `agy`, even only for this, can take back a permission that a conversation in the same home folder waits for, or
  go on with one that was cut short. That was seen with version 1.5.20. So OmniGraft first looks in `.gemini/antigravity-cli`,
  at the state in `conversation_summaries.db` and at the state of each step in `conversations`, and doesn't start `agy` while
  one is working or waiting, or when it can't tell. It reads only those states, never text. A conversation that was cut short
  stops the check until you go on with it. The Antigravity app is not looked at, as it hasn't been tried.

Limits are read every 10 minutes and when you open the window, or as you choose in
**Settings**. Accounts that are open are read every 3 minutes, unless you turn that off. An account can
have an interval of its own under **⋯ > Colour, tags and note… > Refresh it**, which then also holds while it is open. An
account is never read more than once a minute, and when a service asks OmniGraft to wait, it
does. The app, `omnigraft usage` and `omnigraft check` share this rule: if one of them has just read an account,
the other leaves it alone and says when to try again. If the service doesn't say how long to
wait, it is 5 minutes, and then 10, 20, 40 and 60 while it keeps asking for that. A small file for
each account in `checks` holds the time, how long to wait, how often in a row the service
asked for that, a code for the entry whose sign-in was used and whether it got an answer. Claude's access tokens have such a file too, because another tool can copy a
sign-in from one folder to another, and it must still be read only once a minute. Its name is a short code made from the token, which
can't be turned back into it, and it is deleted after a day or so. When nothing could be asked, for example because the login
has expired, the command can try again at once.

Several ChatGPT entries can be signed in to the same account. OmniGraft sees that in the saved
sign-ins, before anything is read: the account's ID and the email address must both be the same.
Two workspaces of one email address are therefore two accounts. The details of a ChatGPT account name
the plan of its workspace and the end of its ID, to tell them apart; the sign-in holds no name of it. An account is read once, and the
answer is used for every entry signed in to it. They share the minute and any wait, in the app and in
`omnigraft usage`, also after a restart, by a file in `checks` that is named by a code made from
the ID and the address. If one entry's sign-in brings no answer, the next reading uses another
one's. A limit that runs low is told once. What was told is remembered in `settings.json` under the
same code. The list shows the limits at one of the entries, one that fits the search and filter if there
is one, and the others say which one that is. The tray icon, the panel, the mini window and notifications always go by the first of
them in your order, whatever you search for or filter in the window. **Settings** can show them at each entry instead. Tokens are
still counted for each entry. An entry with its checks off isn't read, used or compared, but the minute
and a wait hold for it too. Entries of Antigravity, Kimi and Grok that are signed in with
the same email address are named as the same account, but nothing proves that they share their limits, so each is read and listed.

Claude entries are joined only when it is certain, from what is saved on this PC. No request is sent for it.

- **The Claude app's sign-in:** some versions of the app save the IDs of the account and of the organisation with it.
  Both must be the same, as each person in a team has limits of their own. The organisation alone isn't enough.
- **Claude Code's sign-in** names nobody. It is the same only if it has the very same access token, as after another
  tool copied it. That ends when one of the two is renewed. A file beside it says who signed in last. By that, OmniGraft
  names the entries with the same account, but doesn't join their limits.

What counts is the sign-in an entry's limits were read with, not the other one it may have. Entries that can't be matched stay
apart, and the details say that OmniGraft can't tell. The average over all entries then says so too, and
counts what is known to be one allowance once. Each entry of Claude is still read by itself, keeps its own notifications and levels, and says when its own check fails.
All joined entries show the newest reading of any of them, with its time, also when another one's check has failed since. **Limits in detail** then draws what each of them has read, but readings with Claude Code's sign-in only at the entry that made them, as nothing says whose they were. The same goes for readings from before 0.7.0, which name only the organisation.
When a reading comes in, OmniGraft looks at the saved sign-ins of the other joined entries again. Once one is of another account, they part, and figures that are certainly of the account before are taken away. `omnigraft usage` lists each.
An entry with its checks off isn't compared.

**Somebody else signed in.** OmniGraft remembers who was signed in at each entry, also at the apps' own ones, and says so when that changes from inside the app or in a terminal.
If it is right, choose **That's right** in the details of the account. Otherwise sign in again. A sign-in through OmniGraft needs no such answer.
`people.json` keeps only a short code for each, which can't be turned back into a name or an address. Sign-ins that don't say whose they are can't be compared.
When two entries of one account are open at the same time, both say so, as they use up the same limits.

A Claude entry can have two sign-ins, one of the app and one of Claude Code. The limits of only one are read. The details name the other one, and the
entry whose limits it uses if that is certain. With **Settings > Limits > When entries use the same account** set to
**Show them at each entry**, the list says it too. To compare after a restart, `limits.json` keeps two short codes for each Claude entry, made from
the IDs and from the access token its limits were read with. They can't be turned back into them.

Under **…**, **Limits in detail** shows everything known about one limit. What it covers is the name
the service gives: a model for Claude, a model or kind of work for ChatGPT, and a group of models for
Antigravity. Services don't say whether use of a model with a limit of its own also counts towards the
general limits, so OmniGraft doesn't either. The pace goes by the time of the last reading, and is
left out when the figures are from an earlier run or the last reading failed.

For a limit that is longer than a day, **Today** says how much of it can still be used today so that it lasts until the reset. What was left when today began is shared
among the working days until then, and what is used of today's share already is taken off. All figures are percent of the whole limit.

- **Working days** are chosen under **Settings > Limits**. At first every day is one, as weekends differ between countries. The pace and its mark always count every day, and the line says so once there is a day off.
- A day runs from midnight to midnight on the clock of this PC. One on which the clock changes is one day like the others. The day of the reset, and the day on which the limit began, count only with their part.
- On a day off it says what each whole working day until the reset can use. When no other working day comes before the reset, all that is left is for today.
- What was used earlier today comes only from the saved readings of the same person and sign-in, all entries of one account together. If something was used between the last reading of yesterday and the first of today,
  nothing tells on which of the days, so it counts from the first reading of today and says since when. The same goes for a limit of which more is left all at once without a reset that was due, as with a larger plan. Without the history, it can only count from the last reading.
- A limit that began today was full then, so all that is gone was used today, also without the history. From midnight to the first reading of the day, it says that nothing was read today.
- Nothing is said about today when the figures are old, or when the service doesn't say when the limit resets. All figures are old after 65 minutes. Those that Grok wrote down itself are old after 15 minutes already, or 2 minutes after the next refresh was due if that is later.
- `omnigraft usage` has the same in the column TODAY, by the same rule and the same working days, and `--json` has it as `today` for each limit that is longer than a day. `since` there means that what was used before that time isn't known, and `laterPercentPerDay` is for a whole working day. `omnigraft usage --watch` doesn't have the column.
  The command looks only at the readings of the entry itself, so it can know less than the window when two entries of Claude are one account.

The same window draws the past of a limit over 24 hours, or 7, 30 or 90 days. OmniGraft adds to it
each time it reads an account, and never reads one for it. `omnigraft usage` adds nothing. Each account
has a file in `history` with a line for each limit: the time, the limit's name, the percentage left, when
it resets, which sign-in was used, from 0.7.42 the name of the plan and whether it is a limit beside the general ones, from 0.7.44 also how many saved resets of ChatGPT there were, and a short code of the person, and of their ChatGPT
workspace, or of the Claude organisation, and from 0.7.0 one of the Claude account. No email address, name
or money is in it. A limit that didn't change gets a line about once an hour and with the first reading of each day, so a longer gap means that nothing
was read. A reset is marked at the time the service gave, or at the first reading with clearly more left
when it came early.

Only the past of the person, workspace or organisation signed in now is shown and exported, and the two
sign-ins of a Claude account are kept apart. If ChatGPT doesn't name the workspace, OmniGraft goes by the
saved sign-in, and by the email address alone if that doesn't name one either. Claude Code and some older sign-ins don't say whose they are. Their past
is erased when OmniGraft looks and finds the account signed out. Of Claude's two sign-ins, each has its own
past erased when it is missing, even if the other one is still there. OmniGraft can't see a sign-out of Antigravity, or one that is followed by another sign-in before
it looks again. If somebody else signs in then and the sign-in doesn't say whose it is, their limits are mixed with the earlier ones, so the
window says to clear the history. **Clear history**
erases an account's file, whoever the readings are of. Removing an account does too, and **Settings** can
turn the history off, which keeps what is there. Lines older than 90 days are
never shown or exported. They are removed once a day while OmniGraft runs, also with the history or an
account's checks turned off.

If `codex` or `agy` takes too long, OmniGraft stops waiting but gives it a minute to
finish, so that a sign-in it is renewing is not lost.

### Notifications about limits

**Settings > Notifications** has all choices. OmniGraft tells you something only after it has read an account, and once for each limit until its reset.

- **Levels:** the level in Settings counts for every limit, unless you choose others under **Levels…**. The choice for an account goes before the one for every account.
  When several entries use one account, the levels of one of them count, and **Levels…** says which.
  5-hour limits and those of a day or longer have levels of their own. With several, a fall past two at once is told once. With **Never**, nothing is told about that limit.
- **An account can be used again** is told once, when every limit that stopped it has room again, and not for each of them. While the weekly limit is still used up, a new 5-hour window says nothing.
  Only a reading tells it, never the clock, and old figures of Grok don't. As Grok writes its figures down only while it is used, you hear of Grok only after you used it again. A limit for one kind of work, such as a single model, stops no account: its return is told as "limit is back". What is still used up is named.
  Antigravity has limits for groups of models, so each group that has room again is told by itself, also while another one is used up.
  **Open** in the notification opens the account like the button in the list. It is left out while details are hidden, for accounts of which OmniGraft only shows the limits, and after quiet hours when several things are told together.
  When Windows can't show buttons, as in a copy without an entry in the Start menu, it is a plain notification without **Open**.
  One that was held back is only told while it is still true. When its time comes, the account must be signed in by the same person, as far as the sign-in names one, with nothing unpaid, refused or stopped, and its last figures must show room.
  Otherwise it isn't told and only stays in the past notifications. After a start it waits until OmniGraft has looked at the sign-in. **Open** follows the same rule, and the notification goes when it isn't true any more.
- **Too fast** means that, at the pace since the window began, the limit would run out well before its reset. Nothing is said in the first tenth of a window or while more than 80% is left.
  **Much left** means at least half of a weekly or longer limit on its last day. **A saved reset of ChatGPT** is told 2 days before it expires.
- **When a sign-in to Claude Code ends** is told 3 days before, once for each date, and stands in the details of the account until you sign in again. Claude Code writes that date beside its sign-in and moves it on when it renews one that is used. OmniGraft only reads the date and renews nothing. The apps and the other commands don't say when theirs ends.
- **Which apps** may tell you something: notifications can be turned off for Claude, ChatGPT or Antigravity, and for Kimi and Grok if they are on this PC. That mutes the app and goes before all other choices, also the levels of its accounts, which stay as they are for later.
  Nothing is shown or heard about its limits, its agents and the warnings about them, or updates that closed it, and nothing comes afterwards. While the list of past notifications is on, what you missed is in it. While it is off, that is lost.
  What was held back before the app was muted isn't told either, unless the app is on again by then. In the past notifications it keeps the reason why it was held back. The window with a question of an agent still opens, without a sound,
  dots on the taskbar and the count beside **Agents** stay, and a program of your own still runs. An account whose usage checks are paused isn't read, so nothing is told about its limits either way.
- **Hide details in notifications** is for sharing your screen: each then says only that there is news about an account, an agent, your usage or OmniGraft. A click opens OmniGraft on the page about it, with what was left out at the top, also when the list is off.
  All these notifications look alike, so a click shows everything that was left out since the last such click: the newest first, each with its title and time, at most the last 20, and how many came before them.
  They name accounts as they are called at that moment, so with names hidden it says "Claude 2" there too.
  For an agent it opens the page **Agents** and not the window of the session. What was left out is only in memory until then. OmniGraft's windows, the panel by the clock and a program of your own still have the details.
- **Past notifications** lists what was shown or held back, and why, newest first. Choosing one leads to the account, the page or the session, or says that it is gone. The list is in `notices.jsonl`: the time, the app, the limit, what was said and a mark of the account.
  The mark is a hash of the account's folder and of when it was added. Neither the name nor the folder is in the file, so the list shows the name an account has now, and "An account that was removed" when it isn't there any more.
  For agents it has only a sentence such as "Claude waits for you", and which session it was is known until OmniGraft quits. Then OmniGraft looks whether that session is still open, with the same process, and goes only to a window that is surely its own. The title of a conversation, a question and the text of a warning are never in the file. What OmniGraft tells about changes from [another PC](#the-same-settings-on-several-pcs) is listed too, with the names of the settings. Answers to something you just did aren't listed.
  A damaged line is left out, and what a newer version wrote stays. Turning the list off keeps what is there until it is 30 days old or you clear it. **Clear list…** deletes all that was in the file when it asked you, also what the list leaves out because of its date, and nothing that has come since.
  The clock of a PC can be wrong. So one that seems to be from the future is left out of the list and stays in the file, and one of more than 30 days leaves the list at once and the file a week later, if the clock still says the same then. Only a clock that is wrong for a week or longer can cost something.
  The list is written in the background, and a notification never waits for it. When OmniGraft quits, it finishes that, for 3 seconds at most.
- **When a limit resets before its time** and **when one percent of a limit seems to buy less or more** are told only if you turn that on, each once. The first goes by the readings since OmniGraft started, and waits for the next one to say the same, so a reset that came while OmniGraft was closed isn't told. Antigravity doesn't name the plan, and Claude Code's sign-in doesn't say whose it is, so nothing is told about those.
  For the second, OmniGraft counts new chats and compares every 6 hours, only from files on this PC. It keeps silent unless every reading that is compared names the same plan, and nothing else on this PC may have used the limit in that time. Limits for some models only, such as those of Antigravity, aren't compared. Both follow the same rules as the [closer look at a limit](#tokens-and-cost), and ask no service for anything.
- **In quiet hours** nothing makes a sound. They hold back notifications about limits, the budget, agents and new versions. Afterwards they come together, with the time each is from. They wait in `settings.json`, where the names of
  your accounts are in their text, so they come after a restart too. Those about agents can name a conversation and are never saved, so they are lost when OmniGraft quits. Answers to something you just did are shown at once, without a sound.
- **While you use OmniGraft**, notifications about limits can wait too, if you turn that on. They come once you use another program, or after 5 minutes, and are saved in the same way. The windows of pages and the panel by the clock count as OmniGraft too.
- **A sound file of your own** must be a `.wav` file with PCM, floating point or ADPCM sound, of at most 50 MB. OmniGraft keeps its path and no copy. At most 30 seconds of it are played. If it can't be played, you hear Windows' notification sound instead.
- **A program of your own** is started directly, without a shell and with your rights, also in quiet hours. Several events start it one after another, but the next one waits no longer than a minute. It must be an `.exe` with its whole path. For a script, choose the program that runs it.
  It can be chosen only in the window. It finds what happened in `OMNIGRAFT_EVENT` (`low`, `used-up`, `back`, `too-fast`, `much-left`, `reset-expires`, `early-reset`, `worth-change` or `test`), `OMNIGRAFT_APP`, `OMNIGRAFT_ACCOUNT`,
  `OMNIGRAFT_LIMIT`, `OMNIGRAFT_LEFT`, `OMNIGRAFT_RESETS` and `OMNIGRAFT_EXPIRES`. One that isn't known is missing. In names, any sign that a shell could take for a command becomes `_`.
  `back` comes once for each limit, at the moment when the account can be used again.
  It must end by itself: OmniGraft waits a minute for its exit code and never ends it, and a console program has no window to close. How it went stands beside **Program…** in Settings.
  Events that still wait for their turn when you quit OmniGraft are not handed over later.

### The mini window and the shortcut keys

The **mini window** shows figures that were read anyway and never asks a service itself. Without a choice, it shows the lowest limit of each account and leaves out limits for one kind of work
if there are others. Its place, size and limits are in `settings.json`. When the screen it was on is gone, it moves to the nearest one and goes back once the screen is there again. The time of a reset
stands beside a limit when the window is wide enough, and otherwise under the mouse.

Instead of a small window, it can be a **slim panel with rings** at the left, right, top or bottom edge of a screen (**Settings > Look > Show the mini window as**). The rings come in three sizes, with figures or without; without them, a sign on the ring says that a limit is low or used up, or a figure is old. There is only one of the two at a time, and both show the same accounts and limits.
Each account has a ring for the lowest of its limits there. The details beside it have all of its limits, and a click shows the account in OmniGraft.
While names are hidden, the rings and their details say "Claude 2" too, also when they are open at that moment. The note in the details, such as why there are no limits, can be copied like every message. The menu for that closes when you click elsewhere: while it is open, OmniGraft asks Windows whether a mouse button was pressed and which window is in front, and nothing more.

- **It never takes the keyboard by itself.** It isn't in the taskbar or in Alt+Tab. **Go to the rings** in the Ctrl+K list and in the menu of the icon by the clock gives it the keyboard, and Escape gives it back. If you hide **Mini window** from that menu, **Go to the rings** goes with it, unless you took the key of the list away.
- **It can slide away** with the arrow at its end. A small handle stays at the edge, and the panel comes back while the mouse rests on it. Without animations in Windows, it comes and goes at once.
- **It is gone while a program fills its screen,** such as a film, a game or a presentation. To see that, OmniGraft asks Windows once a second for the place and kind of the windows on screen, but not for their titles or what they show.
  A small window that stays on top doesn’t bring it back. An ordinary window in front of the film does, also one of OmniGraft, as you work there then.
- **The chosen screen** is kept in `settings.json` by the path that Windows gives the monitor, so it is found again when you move it or plug it in again, and with a place on it in case that path is another one then. While it is gone, the panel stands on the nearest one. The main screen is kept as “the main one”, whichever that is.
- The panel stands beside a taskbar at the same edge. When there isn't room for all accounts, it scrolls and says how many more there are.

**Widgets** stand on the desktop behind all other windows (**Settings > Look > Widgets on the desktop**). There is none until you add one, and there can be 20: the lowest limit of each account, all limits of one account, one limit as a large figure, or the past of one limit as a chart.

- They show what was read anyway. They aren't in the taskbar or in Alt+Tab, and never take the keyboard. A click shows the account in OmniGraft.
- Drag one to move it, or put it beside a corner in the dialog, which also works with the keyboard. It remembers its place on each screen by the path that Windows gives the monitor. While that screen is gone, it stands on the main one.
- They are part of OmniGraft, not of Windows' own widget board, which takes only apps from a package. **Win+D** puts the desktop above them.
- Which ones there are is kept in `settings.json` for this PC only. They aren't in a backup and aren't kept the same on several PCs.

There are two **shortcut keys** for every program, both off until you choose one: one shows your usage (**Settings > Look**), the other shows OmniGraft's window and hides it again when it is in front (**Settings > Windows and updates**). The second never ends OmniGraft, whatever closing the window does.
If a dialog or a question is open, the window is minimized with it instead, so that nothing in it is lost, and comes back with it. The list of an agent’s helpers is hidden and shown with the window. Pressed in the box where it was just chosen, the key already works.

OmniGraft asks Windows for just that combination and sees no other key. It needs two of Ctrl, Alt and Shift with a letter, digit, F key, arrow or a few others. When another
program has the combination, OmniGraft says so. If that happens at the start, it tries again every minute. Ctrl and Alt together are the same as AltGr, so a combination that types a sign on one of your keyboards isn't taken.
Windows only knows those that are meant for every program: one that a program uses only in its own window, such as Ctrl+Shift+T in a browser, no longer works there. A combination that OmniGraft uses itself is refused too, and the text beside the box says for what.

### The window, its icon and the keyboard

`settings.json` keeps the window's place and size, whether it filled the screen, the page that was open and which accounts were listed. It is saved when the window is closed or OmniGraft quits.
What you typed in a search is never saved, except for the moment of [an update while the window is behind others](#updates-of-omnigraft), and a tag that no account has any more is forgotten. The window opens exactly where it was, also across two screens. Only when one of its screens is gone or has another size, place or scale now,
or its title bar can’t be reached, does it move: to the screen that had most of it or the nearest one, beside the taskbar and no bigger than the free part.

With more than one screen, **Screen the window opens on** (**Settings > Windows and updates > Window and icon**) has it open on the main screen or on one you choose: in its middle, or where it was if that is on this screen. That counts each time the window opens after it was closed or hidden; a minimized one comes back where it was.
The choice is kept as for the rings above. While that screen is gone, the window opens on one that is there.

**Usage and cost**, **Conversations**, **Agents**, **Subscriptions**, **Tools and skills** and **Projects** can each be opened **in a window of their own**: right-click the page in the menu, press Ctrl+Enter on it, or type its name after Ctrl+K. The page itself moves there, so nothing is read twice, and the main window says where it is.
Closing its window brings the page back. These windows stay open when you close the main one to the clock, and close when OmniGraft quits. `settings.json` keeps their places and which were open, and those come back once the main window is shown. If your settings couldn't be read at the start, none of that is saved until you open OmniGraft again.
Messages of OmniGraft also show there while you use that window. While a dialog is open, a notification you click shows its page once the dialog is closed.

Under **Settings > Windows and updates** you choose what happens when you close the window, what a click on the icon opens, and whether the window opens when Windows starts OmniGraft.
Without a choice, closing keeps OmniGraft running by the clock, a click opens the panel, and a start by Windows shows only the icon. **Open my accounts again after a restart** opens those of Claude, ChatGPT and Antigravity that were open when Windows restarted, shut down or signed you out, one after another. It works only when Windows starts OmniGraft, and only for what OmniGraft saw, so quitting it yourself forgets them. Nothing is asked: an account that would need an answer stays closed, and OmniGraft says so. Work and terminals inside the apps don’t come back. **Quit OmniGraft** does the same as **Quit** in the menu of the icon. While accounts are closed or restarted, quitting waits for the one in hand; until then the window stays, and your key still hides and shows it. While an update is being prepared, quitting only hides the window, because the update ends OmniGraft itself. If the update fails, the window comes back and says why.
Starting OmniGraft yourself always shows the window. If it is just ending at that moment, the new start waits up to eight seconds for that and then opens normally, so that there are never two.

**Show the icon by the clock** can be turned off there. OmniGraft runs on, but closing the window then only minimizes it: its button stays in the taskbar, also after a start by Windows, and opening OmniGraft again shows it as always. The choices about the icon and **Leave the window out of the taskbar** wait until it is back. **Quit OmniGraft**, which is otherwise in the menu of the icon, then stands below the switch. The name of the conversation on screen shows only in the panel then, so it needs the shortcut key for usage. If you chose that closing the window quits OmniGraft, it still does.
Windows shows notifications only for an icon, so it comes for as long as one is shown. The extra icons of open ChatGPT accounts have nothing to do with this and stay. If you chose a key for the panel, it still opens it.

If Windows doesn't have the icon, such as while Explorer isn't running, closing puts the window in the taskbar instead of hiding it. A window that is already hidden comes to the taskbar after one to two minutes.

Two more choices there are off at first. **Keep the window above others** counts for conversations in a window of their own too. An app that you open from OmniGraft comes up behind them. OmniGraft’s own questions come above them, and an agent’s question stays on top whichever window you use. The rings, the mini window while it is kept above others, and the bar of the dictation stay above it too.
**Leave the window out of the taskbar** works only while the icon by the clock is there, as that is then the way back; without it, the window returns to the taskbar. Minimizing hides the window then. While a dialog is open, the icon also brings back both.

The **search in Settings** (Ctrl+F) looks through names, explanations, choices and a few other words, such as “autostart”. **Ctrl+K** opens a list of pages, settings, accounts and actions to type in. Both work only inside the window
and read nothing new: the line that searches your conversations just takes your words to that page. Keys count by Windows' name for them, so they stay the same with a layout that types other letters. The keys that work now are listed under **Keyboard shortcuts**.

You can **change the keys** in that list: click one and press another, choose **No key**, or go back to the original, for one or for all. Ctrl or Ctrl+Shift with a letter or digit works, and so do F keys, alone or with Ctrl or Shift.
Keys that Windows, text boxes and screen readers rely on can't be taken, such as Tab, Enter, Esc, the arrows, F1 for anything but the help, everything with Alt, and Ctrl+C or Ctrl+V. Nor can Ctrl+Plus, Ctrl+Minus and Ctrl+0, which zoom. No two actions share a key: the list says which one has it, and nothing changes.
Only what you changed is saved, in `settings.json`. A key you chose goes before the original key of something else, such as when another page joins the menu. This page names the original keys.

Enter counts when you let it go, so holding it never answers a question that opens. Before something is done with an account, the list of accounts is read again. If the account is gone or has another name, nothing is done and the list says so. Quitting OmniGraft from there asks first.

### The setup guide and the help

On the very first start, a **setup guide** stands above the accounts. It has a step for each app that is there: installed, and signed in or not. Of the sign-in it reads only whether there is one. The next step has a button, such as one that opens the app, and the guide follows by itself when you come back. When only Claude Code is signed in and the Claude app isn't, the step for Claude says so and stays open.
What it can't tell, it says, and doesn't count. **Close** takes it away for good. **Settings > How to use OmniGraft > Show guide** brings it back. First start means that OmniGraft's folder isn't there, is empty, or holds only what the installer put there for [typing `omnigraft`](#the-commands), so the guide doesn't come up by itself after an update. It does after **Erase everything**, unless files that OmniGraft doesn't know are left there: the files `.lock` and `.opening.lock` and an empty `backups` folder don't count. `settings.json` keeps whether it is open.

**Settings > How to use OmniGraft** also has short pages with steps, and a button to the place they are about. **F1** opens the one that fits the page you are on, unless you chose another key. The search in Settings and **Ctrl+K** find them too. The two about conversations are gone while **Show conversations** is off. A small **i** beside a setting explains it in place. Nothing of this needs the internet.

### The demo

**Settings > How to use OmniGraft > Open demo** starts OmniGraft a second time, as a program of its own with made-up accounts. It never reads or writes your accounts, settings or files, and asks no service. Every page says that it is the demo. So do its icon by the clock, the panel it opens, the mini window and the details of the rings.
Choose first what you want to see: everyday use, the first start, a PC without the apps, many accounts, a used-up limit, an overdue payment, a blocked account, an update of OmniGraft, accounts closed by an update of Claude, faults of the services, or a list or settings that can't be read. For another one, open the demo again; the one that is open closes. It also closes when OmniGraft quits or updates, even with a dialog open. One that doesn't answer within 2 seconds is stopped.

In a terminal, `OmniGraft.exe --demo` does the same, with `--scene` and one of `everyday`, `first`, `no-apps`, `many`, `used-up`, `unpaid`, `blocked`, `update`, `claude-closed`, `fault`, `list-lost` or `settings-lost`.

### Pages in the menu

You can put the pages in your own order and hide those you don't use, under **Settings > Look > Pages in the menu**, or in the menu itself: drag a page, press **Alt+Up** or **Alt+Down** on it, or right-click it. With a finger, use Settings. When the menu is higher than the window, it scrolls while you hold the page at its top or bottom.
**Accounts** and **Settings** can be moved but not hidden. Ctrl+1 and the next numbers count the pages as they stand in the menu, so they change with it, and a hidden page has none. A key you chose yourself for a page stays with it when it moves, and still opens it while it is hidden. **No key** counts for a hidden page too: shown again, it has no number until you go back to the original. The list under **Keyboard shortcuts** has the pages in the same order, those that are hidden last.

A hidden page still works and loses nothing. **Ctrl+K** finds it and says where to show it again, and links and notifications open it as before. While it is open, it stands at the end of the menu. If you take the key of that list away, give a page a key of its own or show it again in Settings.
**Settings > Conversations > Show conversations** is something else: turned off, **Conversations** and **Agents** are gone everywhere. When you turn it on again, both are back where they were, and one you had hidden stays hidden.

The order and the hidden pages are in `settings.json`. A page that a later version adds appears after the one it follows originally.

### Menu of the icon

A right-click on the icon by the clock opens a menu. Under **Settings > Look > By the clock > Menu of the icon** you choose what it has and in what order, in the same way as the pages. This only shows or hides a line there and turns nothing else on or off. **Put back** returns to the original order, and what you had hidden stays hidden.

- **Always there:** **Show OmniGraft** and **Quit**. They can be moved but not hidden.
- **There when needed, whatever you hide:** **Restart to update** once an update is ready, a line when the account list can’t be read, and cancel and copy for the dictation. **Go to the rings** belongs to **Mini window**, but stays while the Ctrl+K list has no key, as nothing else leads there with the keyboard then.
- **What you hide is still in OmniGraft:** the accounts and **Refresh** in the window, **Check for updates** at its bottom, **Mini window** and **Hide names and emails** under **Settings > Look**, and **Start with Windows** under **Settings > Windows and updates**.

The order and what is hidden are in `settings.json`. A line that a later version adds appears after the one it follows originally.

### The account in front

**Settings > Look > By the clock > Name the account in front** puts the account whose window you are using, and what it has left, in the first line of the icon's hint and in its menu. The icon itself can show that account too: choose **The account in front** as what the icon shows. Both are off at first.

While one of them is on, OmniGraft asks Windows about once a second which window is in front. Only for a window of Claude, ChatGPT or Antigravity does it look which account that app was started for. It doesn't read titles or contents, and keeps nothing. A session in a terminal counts too while **Settings > Agents > Name the conversation on screen at the icon by the clock** is on. When another program comes in front, the last account stays, as “Last in front”.

### The panel by the clock

Under **Settings > Look > By the clock** you choose what the accounts in the panel stand under, and its size. This changes only the panel, and a search or **Show** in the window changes nothing in it.

- **By app** has the order of your apps. **By tag** has the tags in alphabetical order, with each account once, under its first tag, and those without one at the end. While names are hidden, or as long as no account has a tag, it is by app. **Nothing** is one list. Where the app isn't the heading, it stands at each account.
- **Roomy** shows every limit. **Compact** shows one for each account: the one you pinned, or else the one with least left. When it is low, the time it comes back is there too. Every other limit that is low or used up stands below it, with the time it comes back, and one for a single model too. The rest and the plan are left out. All limits are under the mouse, and the keyboard and a screen reader get them at the button, or at the limit where there is no button.
  That figures are old and why a check failed are always shown.

### Colours, size, font, numbers and clock

All of this is under **Settings > Look**, counts at once in every window, and is kept in `settings.json`.

- **Colour scheme**: the original, one of five that are ready-made (Sea, Forest, Dusk, Sand, Slate), or your own colours. A scheme colours the background, menus and small windows, and has an accent colour of its own. The colours of apps, accounts, warnings and limits stay as they are, except that a few are slightly stronger over a picture or what shines through, so that they can still be seen.
- **Your own background** and **Your own accent colour** are each written as `#` and six digits or letters from A to F, or picked with **Choose…**. Both the light and the dark look use the nearest shade on which every text reaches a contrast of 4.5:1, and the line says which. The first time, they begin with the colours you had, and look the same until you change one. If the accent was that of Windows, it stays so until you choose one. With an accent that is close to the amber or red of a low limit, bars with enough left are blue instead. The line also says when it is close to the colour of an app.
- **Theme file**: saves the two colours of a scheme in a small file that ends in `.omnigraft-theme`, and opens one. Opening one replaces your own colours, and **Put the colours of before back** undoes that until you choose something else. It is a JSON file with `format`, `version`, `background` and `accent`. OmniGraft reads at most 64 KB, takes only these two colours after checking them, and uses nothing else in it: no path, no picture and no style rules, which could hide a warning or run something.
- **Window background**: *Same as Windows* is what Windows 11 gives every app (Mica). *See-through* (Acrylic) shows a little of what is behind the window, *One colour* nothing, and *Your own picture* a PNG, JPEG or BMP of up to 50 MB and 64 megapixels. A file that was cut off, such as by a download that stopped, is refused, and the picture of before stays. The panel by the clock, the mini window and other small windows always have one colour.
  With the first two, windows have one colour while transparency effects are off in Windows, while the battery saver is on and over Remote Desktop, and always in Windows 10 and in Windows 11 before version 22H2. The line says why.
  Of a picture, OmniGraft keeps a smaller copy as `wallpaper.jpg` in its own folder, without anything else that was in the file, such as where a photo was taken. Your file isn't changed or needed again. The picture is shown pale in the light look and dim in the dark one, so that text on it can be read. **Remove…** asks first and then deletes the copy. Choosing another background only hides the picture. A backup never holds the picture or says that one was chosen, and a reset leaves the copy where it is.
- **Accent colour**, with the original scheme: that of Windows, or blue, teal, violet or grey. Each has other shades for light and dark that were checked by calculation for reading.
- **Colours that are easier to tell apart** changes the bars and rings of limits and the colours of the apps in charts and squares. They were calculated for people who see little red, green or blue. The example below the switch draws limits the way you chose in Settings, Limits. The icons by the clock, texts, and the colours you give accounts stay as they are. When a high contrast theme of Windows is on, its colours are used everywhere, and schemes, own colours, backgrounds and both of these choices wait. Marks and plain bars then have its colour for what is chosen.
- **Zoom** goes from 80% to 200% and multiplies the text size of Windows. Both together go up to 225%, so with large text in Windows there are fewer steps. **Ctrl+Plus**, **Ctrl+Minus** and **Ctrl+0** do the same in the main window and in that of a conversation. On a French or Czech keyboard, minus or plus is on the row of numbers. In the main window it zooms only while its key does nothing else there, and at first the number opens a page of the menu. The sign of the number pad always works, and in a conversation both do. The setting and the list of keys say it on such a keyboard. Dialogs and questions that are open grow and shrink too. A window that has to grow stays inside the screen it is on, and the mini window keeps the size you gave it, larger or smaller with the zoom.
- **Show times in** 12 or 24 hours, or as Windows has it. It counts for everything OmniGraft shows: pages, notifications, the icons by the clock and pictures to share. Pages and conversations that are open follow at once. A notification that Windows already shows keeps its times. The command line, exported tables, logs and file names always have 24 hours, so that programs can read them.
- **Show numbers as** has four forms, such as 1,234.56 or 1.234,56, or that of Windows. It counts for every number and price OmniGraft shows, and pages that are open follow at once. Dates stay as Windows writes them. The command line, exported tables and saved conversations stay as they were.
  Prices, rates and budgets are read in the form that is shown. With 1,234.56, a typed `1,234` could be a thousand or a little more than one, so OmniGraft doesn't guess: it says how to type each and saves nothing. A budget you typed but didn't save is written in the new form when you choose another one. If it couldn't be read before, it isn't read in the new form either, and you are asked to type it again.
- **Font** offers the original, a few that suit most people, and the others on this PC that have all letters and numbers. Symbols, very wide fonts and damaged ones are left out. A font with wider letters is made a little smaller, so that what fitted still fits. If the font is removed from the PC, or a backup brings one that isn't there, the original is used until it is. The line of the setting says so. Code, icons and the picture of your usage to share keep their own font, and so does the menu of the icon by the clock, which Windows draws.
- **Line spacing** is normal, wide (20% more) or extra wide (40% more). Lines are equally high in every font. **Put both back** returns font and spacing to the original.

### Languages

OmniGraft is in English. It can already show texts in another language and from right to left, but offers none until enough is translated.
A language is a file of texts inside the app that can't run anything, and a text that is missing in it is shown in English. The choice will stand first under **Settings > Look** and is kept as `Language` in `settings.json`.
[languages.md](languages.md) has how to translate, how to try a file with the demo, and what is left to do.

### Copying a message

Messages and errors in a window, such as why something failed, can be copied: right-click one, or press **Ctrl+Shift+C**, or the key you chose instead, for the newest one and again for the next. The newest is the last answer to something you did or the last new error, as long as it still stands there. What OmniGraft looks up by itself without a problem doesn't count. After two minutes, or when there is a new message, the key begins at the newest again. A right click on the line of an account or a conversation opens its own menu instead, so use the key there. In the list of past notifications, a title and what stands under it are copied together.

What is copied has `%USERPROFILE%` in place of your user folder, so that your Windows user name isn't pasted with it. Other names, such as that of an account's folder, stay, so look at the text before you share it. While names are hidden, a copied message has the neutral names of accounts and no email addresses, also when it was there before or stands in a window you opened with its real names.

### When Windows blocks the start

Windows' own list of startup apps can turn OmniGraft off, and then **Start with Windows** alone does nothing. OmniGraft reads that from `StartupApproved\Run` in the registry of your user and says so below the switch, with a button to the list. It never changes that value.
Microsoft doesn't describe the value. OmniGraft says something only when it is the one that Windows is known to write when an entry is turned off.

### Offers to start with Windows

Some things work only while OmniGraft runs: alerts about limits, news from agents, daily backups, copies of conversations and dictation. While one of them is on and **Start with Windows** is off, its line in Settings offers to turn that on. Each asks until you answer, and never again after **No, thanks**. Turning **Start with Windows** off yourself also counts as an answer for what is on then. The answers are in `settings.json`.

### Limit notifications to a messaging service

**Settings > Notifications > More > Send limit notifications to a messaging service** sends each notification about a limit also to your phone or a channel. It is off until you set it up, and works while OmniGraft runs.

| Service | What it needs |
|---|---|
| **ntfy** | A topic that you make up, and `https://ntfy.sh` or a server of your own. Whoever knows the topic can read along, so make it hard to guess. A topic that needs a sign-in doesn't work |
| **Telegram** | The token of a bot of your own, from BotFather, and the number of the chat. Write to the bot once first |
| **Discord**, **Slack** | The address of an incoming webhook of a channel |
| **Your own web address** | Any address that takes a POST, such as a webhook of n8n. It gets JSON with `source`, `event` (`limit`, `agent` or `test`), `title`, `text` and the time. `http` works too, for one at home |

- **What is sent:** the title and the text of the notification, such as “Claude usage is low” and “work: 5-hour limit, 9% left. Resets 13:00.” Nothing else: no sign-in and no conversation. An account has the name that you see in OmniGraft, which is an email address if you named it so. The dialog shows it before you save, and **Send a test** sends a made-up one.
- **Agents:** if you choose so, it also hears that an agent waits or has finished, with the app and the account. The title of the conversation and the question stay on this PC.
- **When:** when the notification is shown on this PC. In quiet hours nothing is sent, and what was held back goes out when it is shown. Apps that you muted aren't sent. **Stay offline** stops all of it, and what couldn't be sent isn't sent later.
- **With hidden names** it says “Claude 2” there too, and with **Hide details in notifications** only that there is news about an account.
- **What the service gets:** besides the message, your IP address, as with any connection. It can keep the message, and so can everybody in the chat or channel.
- **The topic, token or webhook** is encrypted for your Windows account, together with the service and server it is for. It isn't shown again, and is in no backup, message or log. The connection is encrypted (`https`), except to a web address of your own that begins with `http`, and OmniGraft never follows a service to another address.

### Staying offline and the proxy

**Settings > Windows and updates > Internet** has one switch and one proxy for everything that OmniGraft itself asks the internet for:

| What | Where |
|---|---|
| Limits and usage of Claude | `api.anthropic.com` |
| Limits and usage of ChatGPT and Antigravity | nowhere itself: it starts `codex` and `agy`, which ask their services |
| The limit of Grok | nowhere: it is in a file that Grok has written |
| Faults of the services | `status.claude.com`, `status.openai.com`, `status.moonshot.cn`, `status.x.ai` |
| Updates of OmniGraft | `github.com`, `api.github.com` and where GitHub hands downloads on to |
| Newer versions of the commands | `registry.npmjs.org`, `downloads.claude.ai`, `releases.openai.com`, `antigravity-cli-auto-updater-974169037036.us-central1.run.app`, `code.kimi.ai`, `x.ai` |
| A newer Claude, only when you look for one | `claude.ai`, `downloads.claude.ai` |
| Your pages of claude.ai, only while their window is open | `claude.ai` and whatever that site uses, as in a browser |
| The speech model | `huggingface.co` and where it hands the download on to |
| Limit notifications to a messaging service, only the one you set up | `ntfy.sh` or your own ntfy server, `api.telegram.org`, `discord.com`, `hooks.slack.com` or your own web address |
| An API service, only when you test it, ask for its credit or compare models | the addresses you gave it, with its own key |
| Your other computers, only those you named | through Windows’ own `ssh`, as you set it up |
| The settings that your PCs share, only if you set up a storage service | the address you gave |
| Your public address and the speed, only when you choose **Look up** | `speed.cloudflare.com` |
| The test of a connected tool, only when you choose **Test** | the address in its settings, with the keys that are there |
| Skills from the internet, only when you look for one, look inside it or ask for a newer version | `api.github.com`, `raw.githubusercontent.com` |
| The health check and the test of the connection | `status.claude.com`, `status.openai.com`, `github.com` |

Prices, exchange rates and figures of the past need no internet. OmniGraft can send to a webhook that you give it, and receives none.

- **Stay offline** stops all of it, also `codex` and `agy` when OmniGraft starts them to read limits, a download that is under way, and the `omnigraft` command. Old figures stay with their age, and what waits says why. Nothing counts as a failure. What you start yourself still connects: accounts, sign-ins, terminals, the browser, answers to agents, and installing or updating a command. A version that is already downloaded can still be installed until you close OmniGraft; after that it has to be found on GitHub again. A download of an update that the switch stopped goes on once OmniGraft is online again, unless you cancel it, skip that version, or choose meanwhile that nothing is looked for or downloaded by itself. If you had chosen to install it, it is only downloaded then, and waits for you to restart, unless updates install by themselves. Nothing is [installed by itself](#updates-of-omnigraft) while offline, and no notification offers a version that would have to be downloaded first.
- **If your settings can't be read when OmniGraft starts**, nobody knows whether it may connect, so it doesn't. It looks at the file again and goes on as you chose as soon as it can be read. A file that is gone for a moment then says nothing either. If the file is damaged, OmniGraft and the `omnigraft` command stay offline until you turn the switch off, also after a new start: the new file then has `"Offline": null`, which stands for not chosen. No backup or reset makes a choice of that, and a restore only when **Stay offline** was on in the backup.
- **Proxy: Same as Windows** is how it is without a choice, and includes the variables `HTTPS_PROXY` and `ALL_PROXY`. **No proxy** goes past both. **My own** takes an address with a port, for `http://` or `socks5://`, and names of sites that are reached without it; `*.example.com` stands for all below it. While your own proxy can't be used as it is set, nothing is read: OmniGraft never goes past it by itself.
- **What doesn't use it:** `codex` and `agy`, which have proxy settings of their own, and all that you open.
- **The password** of a proxy is encrypted for your Windows account together with the address and the name, so it can't be sent to another proxy by changing the file. It is never shown again, and is in no backup, log or command line. The undo of a restore or a reset doesn't keep it either: type it again then, or remove it. The same goes for one that can't be read on this PC. With an `http://` proxy, the way from this PC to the proxy isn't encrypted, so whoever can listen on your network could read the name and the password.
- **Test** asks the three pages of the health check once each, without a sign-in, and says beside the button what came of it. With your own proxy it also says which sites were asked through it and which without, so that an exception that answers doesn't look like a proxy that works. Whoever changes the proxy or the switch during a test can start a new one at once.

A backup has **Stay offline**, but never the proxy. Neither a restore, an undo nor a reset turns **Stay offline** off.

### Checking for problems

**Settings > Help and about > Check for problems** looks for what keeps OmniGraft or your accounts from working. `omnigraft doctor` makes the same check and says the same, except that it has a short code for an account and only the name of a file, unless you add `--names`. It runs only when you start it, and by itself it repairs nothing: each finding has one next step, such as a button to a page of Windows.

- **Apps:** which apps and commands are there. One that is missing needs you only if you added accounts of it. If only its command is there, that is worth knowing then. A `codex` that a removed ChatGPT app left behind doesn't count.
- **OmniGraft's files:** whether the list of accounts, the settings, the terminal options and the other lists can be read, and if not, whether they are damaged, in use or closed to you.
- **The disk:** whether less than 1 GB, or less than 200 MB, is free where OmniGraft keeps its files.
- **Saved keys:** what stands in for a sign-in or changes where requests go, set for you, for everybody on the PC or only for this start of OmniGraft. It uses the names only, and leaves out those with nothing in them.
  - Claude Code: `ANTHROPIC_AUTH_TOKEN`, `ANTHROPIC_API_KEY`, `CLAUDE_CODE_OAUTH_TOKEN`, `ANTHROPIC_PROFILE`, `ANTHROPIC_FEDERATION_RULE_ID` together with `ANTHROPIC_ORGANIZATION_ID`, `ANTHROPIC_BASE_URL` and `ANTHROPIC_CUSTOM_HEADERS`. Also the switches for a cloud provider that aren't off: `CLAUDE_CODE_USE_BEDROCK`, `_VERTEX`, `_FOUNDRY`, `_ANTHROPIC_AWS`, `_ANTHROPIC_GOOGLE_CLOUD` and `_MANTLE`. What a company usually sets up is named, and you aren't told to delete it.
  - Codex: `CODEX_API_KEY`, which counts in runs that ask nothing, such as `codex exec`, and `CODEX_ACCESS_TOKEN`. Codex doesn't sign in with `OPENAI_API_KEY`, so that one isn't mentioned.
  - The same names and an `apiKeyHelper` in the settings of Claude Code: the `settings.json` of each account, and [those of an organisation](https://code.claude.com/docs/en/managed-settings) in `remote-settings.json`, in Program Files and in the registry. Settings inside a project aren't looked at. Accounts inside Linux are left out, as looking would start it.
- **The internet:** it asks the addresses that OmniGraft also uses for [faults](#faults-of-the-services) and updates, on `status.claude.com`, `status.openai.com` and `github.com`, once each and without a sign-in. This also happens when you turned those off. The servers of your accounts aren't asked. While OmniGraft [stays offline](#staying-offline-and-the-proxy), none is asked, and the text with the check says so. A proxy is mentioned, never its address: your own, or that of the environment variable `HTTPS_PROXY` or `ALL_PROXY` if one is set, as Windows' own setting doesn't count then. With only `HTTP_PROXY`, OmniGraft uses no proxy, and says so without a connection. An answer that OmniGraft can't use, such as the page of a network that blocks the site, is worth knowing, but shows that there is a connection.
- **The clock:** whether it is more than 5 minutes off, by the time in those answers.
- **Saved logins:** whether other Windows users of this PC can read the folder of an account, as on a second drive. In your own user folder Windows sees to that itself.
- **The start with Windows:** whether Windows blocks it.

Two findings have a button that changes something, after a question:

- **Remove…** takes a key out of your own Windows variables. Its value waits in `removed-keys.json`, encrypted for your Windows user, and **Put back** under **Removed keys** brings it back. Variables for everybody on the PC, and those a company sets up, have no such button.
- **Protect…** leaves the folders of those accounts to your Windows user, the system and administrators. Rights that you gave to a single other user for that very folder stay, and so do those of ChatGPT's sandbox, except for the login itself. To undo it, change the rights in the folder's properties in Windows.

**Ask an assistant…** beside a finding opens a terminal with Claude Code, Codex, Antigravity or Grok, which gets a text about it. The same is there for a missing command under **Commands**, also for a server that you reach with ssh.

- **You see the text first** and can change it. Your user folder and email addresses are taken out of what OmniGraft proposes. Once you open the terminal, it goes to the company behind the assistant, or to the API service of the account, and uses the limits of the account.
- **It asks before changes:** OmniGraft starts the app with the level that asks, and without the terminal options you saved. What you allowed for good in the app itself still counts, and reading needs no question. Findings about keys, sign-ins, variables and the proxy have no such button, as the assistant could read the value.
- Kimi isn't offered, because it has no level that asks first.

The checks run beside each other. One that takes over 15 seconds is given up, and the others are shown. `omnigraft doctor` ends with 1 when something needs you, also without a connection.

### The log for problems

OmniGraft writes down what went wrong in `log.txt`. **Settings > Help and about > Write down in a log** chooses how much: nothing, problems, also what you did (such as opening or adding an account, and updates), or also every usage check. If `settings.json` is there but can't be read, nothing is written down. OmniGraft replaces that file only if it is damaged. If it was in use or closed to you at the start, OmniGraft uses the original settings, hides names and emails, and says so above the settings. It also doesn't look for updates or download them until you ask or choose so. What you change is then added to your own ones as soon as the file can be read, and the rest of the file stays. Your own settings count again after you quit OmniGraft and open it again. The command goes by the same choice and writes only problems and its health checks.

A line holds the time, whether the app or the command wrote it, what happened, the app it was about, a short code for the account, and for an error its kind, its number and the names of the parts of OmniGraft's code it came from. It never holds the text of an error, as that can have a folder or a name in it. So there are no names, emails, folders, sign-ins or conversations in the log.

What goes wrong in the same way again and again is one line with how often and since when. The time in front of it is that of the last one. Usage checks that worked are each a line of their own.

At 500 KB the file becomes `log.old.txt`, in place of the one before. If that one can't be written, only the newest 250 KB stay. What can't be written, for example on a full disk, is left out without a message. If you kept the log of usage checks from before, everything is written down as you had it, and `usage-log.txt`, which does have names of accounts in it, stays until you delete it under **Settings > Storage**.

### Reporting a problem

**Settings > Help and about > Report a problem** shows a report before you share it. It is built only from a fixed list of versions, numbers and yes or no:

- OmniGraft's version and whether the setup installed it, the first three numbers of Windows' version and the kind of processor. Programs don't get the fourth number from Windows.
- For each app: whether the app and the command are there, their versions, an update that waits, how many accounts there are and for how many the last usage check failed. When the list of accounts can't be read, it says "not known".
- Whether the list of accounts can be read, which browser is used for accounts on the web, and whether OmniGraft starts with Windows.

**Add the last lines of the log** puts up to 20 of them at the end, and you see them before you share anything. Lines that OmniGraft didn't write itself are left out.

No other text from a file, a folder, a notification or a service gets in, so there are no names, emails, paths, sign-ins or conversations in it. Of a version only its numbers are taken.
You can copy the report, save it, or open a new issue on GitHub in your browser with the report filled in. The report is then in the address of that page, so GitHub gets it when the page opens, and everybody can read it once you post it. OmniGraft itself sends nothing. If the address would be over 2,000 characters, the report is left out, OmniGraft says so, and you paste it. If the page doesn't open, copy the report and paste it into a new issue yourself.

### Faults of the services

These makers have a public page that tells of faults. OmniGraft reads it and shows what isn't over under the name of the app in the list of accounts.

| App | Maker | What is read |
|---|---|---|
| Claude | Anthropic | `https://status.claude.com/api/v2/incidents/unresolved.json` |
| ChatGPT | OpenAI | `https://status.openai.com/api/v2/incidents.json` |
| Kimi | Moonshot AI | `https://status.moonshot.cn/api/v2/incidents/unresolved.json` |
| Grok | xAI | `https://status.x.ai/feed.xml` |

- **When:** at most every 10 minutes, only while the list is on screen, and only for an app that has an account in it. Without a connection it tries again a minute later.
- **What is sent:** a plain request with the name OmniGraft and no sign-in, cookie or anything about you or your accounts. As with any page, the maker sees your IP address.
- **What is shown:** the gravest fault, since when, and how many more there are. Left out are planned maintenance and faults only in Claude at other companies, for governments, in the Claude Console or in the API.
  OpenAI's answer doesn't name the parts, so faults of its API are shown too. The title says what is affected.
  An answer older than 30 minutes is taken away. A page that can't be read is not mentioned.
- **Kimi:** faults only in the open API and the site for developers are left out. Those of the Kimi chat, such as its search or file uploads, are shown too, as it isn't known which of them the command uses. The page doesn't say whether it covers kimi.ai, kimi.com or both, so a fault of one can be shown for an account of the other, or be missing. The maker writes the titles in Chinese, and OmniGraft shows them as they are.
- **Grok:** the feed has all faults of the past months, one entry for each part. OmniGraft shows one unless its entry says that it is over or planned. Left out are faults only in the API, Grok Bot, the phone apps, images, voice, Origin, and what of Grok Build runs outside the terminal. `outage` counts as major, `disruption` as minor. When this was built, on 28 December 2026, no fault was open there, so how an open one looks wasn't seen.
- **The link** always opens the maker's own status page in your browser, never an address from the answer.
- **Turn it off** under **Settings > Limits > Faults of the services**. It is on at first. `omnigraft status` asks only when you run it, whatever is chosen there.

Google's public status pages cover only the edition of Antigravity for enterprises, so there is nothing to show for it.

### Completing commands with Tab

In PowerShell and in Git Bash, Tab can fill in the commands of `omnigraft`, their options, the apps, the names of accounts that fit the app before them, tags, and the settings with their values. The Command Prompt can't do that.

It needs one line in your profile, the file the shell reads when it starts. The line ends in `# OmniGraft` and stays the same after an update.

**In PowerShell** the installer adds it, and OmniGraft says so when it first opens. An update never adds it. **Settings > Windows and updates > Complete omnigraft with Tab** turns it on and off.

- **Where:** at the end of `Microsoft.PowerShell_profile.ps1` in `Documents\PowerShell` for PowerShell 7, and in `Documents\WindowsPowerShell` for Windows PowerShell 5.1. The file is made if there is none. Everything else in it stays, letter for letter. A line that you added yourself counts as well, also in `profile.ps1`.
- **Only where PowerShell reads a profile:** version 5.1 doesn't on most PCs, as Windows doesn't let it run scripts, and would show an error in each new window. OmniGraft adds nothing there and never changes what may run. The same goes for rules of an administrator, a Documents folder on another PC, and a profile that is signed, read-only or can't be read. A line in a signed profile also stays when you turn this off, as taking it out would break the signature. While text after the line moves up, a copy of the profile lies beside it with `.before-omnigraft` at the end of its name, and it is only left there if the PC goes off in that moment.
- **Not** with `OMNIGRAFT_HOME`, or when the installer didn't make `omnigraft` known to terminals.
- **Taking it out:** the switch and uninstalling remove the line. A profile with nothing else in it is deleted. Once you took the line away, no installation adds it again for as long as OmniGraft's own folder is kept. When terminals still find another `omnigraft` after uninstalling, the line stays for that one.

**In Git Bash**, or to do it by hand, these print the line and the steps to put it there:

    omnigraft completion powershell
    omnigraft completion bash


- **What the line does:** the first time you press Tab behind `omnigraft` in a window, it runs the `omnigraft` command of this PC, takes the function that completes the words from it, and uses that in this window from then on. So an update of OmniGraft also updates it, from the next window on.
  Nothing comes from the internet and no file is written. The function comes as readable text: `omnigraft complete powershell load 1` shows it. If `omnigraft` is missing, fails or answers something else, the line does nothing, and the next Tab asks again.
  On a PC whose administrator allows PowerShell only its constrained language, the line does nothing, and Tab offers files as it does without the line.
  Only a program called `omnigraft` is asked: where it is just a function or an alias of your own, Tab completes nothing.
- **Terminals have to find `omnigraft`** first: see [Short commands and project folders](#short-commands-and-project-folders). If they find another one, Tab asks that one, and Settings says so.
- **In PowerShell** this opens your profile and makes its folder if there is none: `md (Split-Path $PROFILE) -Force; notepad $PROFILE`. Windows PowerShell 5.1 and PowerShell 7 each have a profile of their own.
- **In Git Bash** it is the file `.bashrc` in your home folder: `notepad ~/.bashrc`. A new window reads it only through `.bash_profile`, `.bash_login` or `.profile`, the first of these that is there. Git Bash makes one that does if there is none. If yours is older and Tab does nothing, add `test -f ~/.bashrc && . ~/.bashrc` to it.
- **Windows PowerShell 5.1 may refuse the profile.** PowerShell 7 needs nothing more. Version 5.1 reads a profile only when scripts are allowed, which they aren't at first on Windows, and then shows an error in each new window once there is a profile.
  `Set-ExecutionPolicy -Scope CurrentUser RemoteSigned` allows you, and nobody else on this PC, to run scripts made on it, and downloaded ones only when they are signed. `Set-ExecutionPolicy -Scope CurrentUser Undefined` undoes that.
  It is your choice, and OmniGraft never changes it.
- **Version 5.1 also doesn't ask** for options after only `-` or `--`: type one more letter, such as `--j`, or press Tab after a space, where options are offered too.
- **It costs nothing until you press Tab.** A new terminal, also one that an agent opens, starts no program for the line. Each Tab behind `omnigraft` starts it once, and the first one twice.
  It then reads only the lists of accounts and tags and whether names are hidden, and, after `omnigraft import`, the names of the files in the current folder. It asks no service and writes nothing. If a file is in use or can't be read, Tab offers less and says nothing.
- **What you typed stays when nothing fits.** Tab completes only at the end of a word. Within one, behind a closing quote in Git Bash, or in a text with tabs or line breaks, it leaves the line alone. Where PowerShell would replace nothing, it takes no empty answer, so one space is added: between words, after a comma, and after the colon in `-name:value`. `omnigraft` has no option of that last kind.
- **A tag is put in as one plain word**, whatever is in it, so that a `$`, a quote or a `;` can't start anything. Left out are tags with signs that can't be seen or that begin with `-`. PowerShell also leaves out those with a `"` or with a `\` at the end, as
  Windows PowerShell hands them on changed. Git Bash leaves out those with a `/` that it could take for a path, such as `/client`, because it would hand on a Windows path instead, and after an open quote those that would need another one.
  Names of accounts have only letters, digits, `-` and `_`.
- **Options that the command would refuse** together with what is there already aren't offered. Nor is an app with which the command can't do anything yet, such as Kimi behind `omnigraft usage`.
- **Files and folders** are completed by the shell itself, where a command takes one. After `omnigraft import`, files of the current folder stand beside `claude-graft` and `codex-switcher`. What follows an account in `omnigraft run` belongs to `claude`, `codex` or `agy`, so only files are offered there.
  Conversations, models and limits aren't offered. Short commands such as `claude-work` aren't completed, as every word behind them belongs to those commands too.
- **While names are hidden** in OmniGraft, Tab offers no name but `default`, and no tags.

### Limits in a terminal and in scripts

Each time the app or the `omnigraft` command has read an account, it saves the answer in `checks\<app>-<code>.last.json`. So the command can show limits without
asking again. The file holds the time, the plan, the limits with what is left and when they reset, which sign-in was used, and short codes of the person and the sign-in.
No email address, name of yours or token is in it. The answer isn't used when somebody else is signed in now, or when nobody can tell who is.
Entries signed in to the same ChatGPT account share the file. Removing an account deletes it.

- **`omnigraft usage --watch`** looks once a minute at what is saved, and asks a service only when that is older than 5 minutes, or than `--every` says.
  An account whose checks you turn off while it is open isn't asked any more. In a file or a pipe it writes a new table when something changed.
- **`omnigraft check claude work --least 20`** tries to read the account. If it can't, it uses the saved answer when that is no older than 10 minutes, or than `--max-age` says.
  It returns 0 when every limit has that much left, 3 when one has less or the service has stopped the account, and 4 when that isn't known. A limit that has reset since it was read,
  or that came without a figure, counts as not known. Limits for one model or kind of work are left out for Claude and ChatGPT. For Antigravity every limit counts,
  because each is for a group of models. `--limit` looks at one only, by its name in `omnigraft usage`.
- **`omnigraft resets`** lists the next reset of each limit and the next renewal of each plan, the soonest first. It takes them from the saved answers and your list of subscriptions, says when each limit was read, and asks no service.
  An account without a known reset is named with the reason. When your list of subscriptions can't be read, it says that renewals are missing and shows the limits all the same. `--json` is for other programs.
- **`omnigraft statusline`** is run by [Claude Code](https://code.claude.com/docs/en/statusline) or [`agy`](https://antigravity.google/docs/cli/statusline) for the line at the bottom of the terminal.
  They hand it the limits and the cost of the session, and it asks no service. Before its first answer Claude Code has no limits to hand over. Then the line shows
  the saved ones with the time they were read, and says when they were read with the Claude app's sign-in, which can be somebody else's.
  Claude Code doesn't hand over limits for a single model.

**Status line in the terminal…** in an account's menu, and `omnigraft statusline --setup`, show the lines to add and the settings file of each account.
The window also reads that file to say whether a status line is there already. OmniGraft never edits those files for this, so take the lines out yourself
before you remove OmniGraft. `agy` hands its command to `cmd`, where quotes can get lost. So for a folder with a space or another unusual sign in its path,
the line goes to the folder with `cd` first. That doesn't work for such a folder on the network. Codex has no documented way to run a program for its line,
so for a ChatGPT account the window shows how to turn on Codex's own limits.

### Settings and updates in a terminal

- **`omnigraft settings`** lists about 60 choices of the Settings page in the same groups, `omnigraft settings theme` shows one with what it can be, and `omnigraft settings theme dark` changes it. `--json` is for other programs.
  Only what is a choice between a few values is there. Lists and orders, levels for each account, sounds, fonts, zoom, screens, keys, dictation, a proxy of your own, starting with Windows and programs of your own are chosen in the window. What OmniGraft only remembers for itself can't be set.
- **While OmniGraft is open, its window makes the change**, with the same checks and at once, as it would otherwise write its own settings over it. The command asks it through a pipe that only programs of your own Windows account can open, and sends nothing before it has seen that the pipe is yours.
  This also works over SSH and in a terminal that runs as administrator. If the window doesn't answer, nothing is changed. If OmniGraft itself runs as administrator, a normal terminal can't reach it, and the command says so.
- **While it is closed, the command changes that one line of `settings.json`** and leaves everything else as it is, also what a newer version wrote there. A window that starts at that moment waits until this is done.
- **A damaged file, or one that another program holds, is never written to.** The command says so and changes nothing. The same goes when there is no settings file but there are backups, as the file can be lost: OmniGraft then offers to go back to one when you open it.
- **Three choices ask first**: keeping old conversations, installing updates by itself, and getting test versions. A script needs `--yes` for these.
- **`omnigraft update`** asks GitHub for the newest version, also among the test versions if you get those. **`omnigraft update install`** has the open OmniGraft install it, because the command itself runs from the folder that is replaced. So OmniGraft has to be open, and has to come from the installer.
  The command ends at once, and OmniGraft waits for that. It ends no other program for it: while another program of OmniGraft is at work in that folder, such as `omnigraft screen`, it says so and installs nothing. Sessions in terminals run from another folder and go on.
  It also installs nothing while the window is in the middle of something that a restart would cut off, such as a sign-in, a dictation, a message or a backup, or while a dialog or a window such as Settings is open. If that begins only after the command has ended, the window says why there was no update.
  A version you skipped is only installed after **Offer it again** in the window. **Stay offline** stops both commands.

### The full-screen view

`omnigraft screen` shows your accounts, what they have left and the settings on one screen in the terminal, for the keyboard. The keys stand in the last lines, and `?` shows all.

- **Limits** are read as with `omnigraft usage --watch`: what was saved is used first, and an account is asked again after 5 minutes. **R** asks sooner, but never within a minute, and not before the time a service named.
  `!` stands behind a limit that runs low and `!!` where little is left, by the two levels in Settings. A `*` says that the figures are old or were read with another sign-in, and the details say which.
  A `=` stands behind entries that certainly use the same account, and the details name the others: their limits count once.
- **Kimi** has no limits that OmniGraft can read yet, so its lines say that, and nothing is asked. Kimi and Grok have no window either: **O**, **C** and **W** say which command to use instead.
- **The same rules as for the commands** count for everything it does, and the same warnings come first. Closing an app is asked about.
- **Hide names and emails** counts here too: accounts are then called "Claude 2" as in the window, and emails, tags, notes and messages with a name in them are gone. **H** hides names at once. The numbers can differ from those in the window after an account was removed.
  While the settings can't be read, names are hidden. What needs a name typed waits until names are shown.
- **After it ends, the terminal is as before**, also with Ctrl+C or after an error. What you started is still finished, and a check that is under way can take up to a minute, because a sign-in may just be renewed. Ctrl+C again ends it at once.
- **It needs a terminal** of at least 60 by 16 characters. In a smaller one only **Q** and Esc do anything, and both end it. The terminal has to be one that obeys the usual codes, as Windows Terminal and the console of Windows 10 and 11 do. In a file, a pipe or an older console it says which commands to use instead.
  Colours follow the terminal, and there are none with the variable `NO_COLOR`.
- **With a screen reader**, use `omnigraft list`, `omnigraft usage` and `omnigraft settings`: they say the same line by line, and nothing on the screen changes by itself.
- **Not in it:** running a command as an account, signing in to a command, continuing a conversation, removing, importing and exporting accounts, short commands, project folders, sessions, tokens and the health check. These need the terminal for themselves or more words, and have commands of their own.

### Asking Claude or Codex about your usage

Claude Code, the Claude app or Codex can look up your figures in OmniGraft when you ask, such as "which account has the most left?". They run `omnigraft mcp`, which speaks the
[Model Context Protocol](https://modelcontextprotocol.io/specification/2026-07-28) over its input and output. It opens no window and no port, and ends when they close its input, or when OmniGraft is updated or removed.
It is off until you add it. **Settings > Agents > Asking about your usage** and `omnigraft mcp --setup` show the line for [Claude Code](https://code.claude.com/docs/en/mcp) and
[Codex](https://learn.chatgpt.com/docs/extend/mcp) and the text for the [Claude app](https://modelcontextprotocol.io/docs/develop/connect-local-servers). OmniGraft never edits their settings for it.
Each account has settings of its own, so add it where you want to ask. If you moved OmniGraft's folder or the usual one of Claude Code or Codex with
`OMNIGRAFT_HOME`, `CLAUDE_CONFIG_DIR` or `CODEX_HOME`, the line names those folders too, so that the right accounts are found.

**An assistant sends what it reads to its maker**: Anthropic for Claude, OpenAI for Codex. That holds for all your accounts, also those of the other maker.

| It can look up | From |
|---|---|
| `get_limits`: what is left of each limit, when it resets, the plan | The newest reading that the app or the command saved, with its time |
| `get_tokens`: tokens and estimated cost of today, 7 days, 30 days or everything, by account, app, model or day | The last count, with its time for each account |
| `get_service_faults`: faults that Anthropic, OpenAI, Moonshot AI and xAI report | Their public status pages, those for Kimi and Grok only if you have them or the assistant names them, at most every 10 minutes for each session, and not when you turned that off in **Settings** |

- **Kimi and Grok:** it is told that the limits of Kimi can't be read yet, so that it doesn't take them for used up, and that those of Grok get newer only when Grok is used.
- **What it gets:** names of accounts and of folders you added to the counts, plans, percentages, times, models and sums. The window and `omnigraft mcp --setup` list the names as they are sent.
- **Names:** one that you typed is sent as it is, so rename the account if it says too much. One that OmniGraft made from an email address, or from the part before the @, is sent as a number,
  such as "account 2", until you rename the account. For accounts imported before 0.6.1 this wasn't noted, so every name that could come from an address is a number too. The name of a folder is one as well, until you change it.
- **What it never gets** without the second switch below: your accounts' email addresses and IDs, folders and names of projects, conversations and their titles, your groups and notes, or anything of a sign-in. A model whose name could be a path or an address is "another model".
- **If you allow it**, a switch in the same window lets a connected assistant do more, after a warning: `get_sessions` lists the open sessions and whether they wait, without titles or folders. `open_account` and `close_account` open and close an account, `prefer_account` chooses the preferred one, and `ask_agent` gives an agent of an account one prompt, which can only read. Kimi is left out there, as it can't be told to only read. Turning the switch off counts at once.
- **If you allow it**, a second switch lets a connected assistant search past work, after a warning of its own: `search_past_work` finds the newest conversations of all apps and accounts that have your words, `read_past_work` reads one of them, and
  `past_topics` lists the projects with the words that come up most. It gets what you and the assistants wrote, titles, names of project folders, accounts and times. It gets neither what commands printed nor the files that were changed, and known kinds of keys and passwords are hidden.
  Conversations you hid in OmniGraft are left out. The files are read for each question, and nothing is saved for it. An agent that was asked through OmniGraft never gets this.
- **What it can't do without that:** open, switch, sign in, change or run anything. It asks no service about your accounts and never uses a sign-in to do so. It does look at the accounts' saved sign-ins on this PC, to tell whether the last reading
  is still about whoever is signed in, and whether a name comes from an email address. Sign-ins in folders you added only for their tokens are never opened.
- **When it isn't certain:** some sign-ins don't say whose they are, such as Claude Code's own. Their figures are given with the remark that they may be of another sign-in. Figures that are surely of somebody else are left out.
  A cost without a known price is left out too, and a sum with such a part is called "at least", as is one with a count that Grok marked as too low.
- **After an update of OmniGraft**, sessions that were open can't look anything up any more. In Claude Code, open `/mcp` and choose **Reconnect**. Close Codex or the Claude app and open it again.
- **Newer figures:** choose **Refresh** in OmniGraft for limits, and open **Usage and cost** for tokens. An assistant can't cause a reading, so asking it often costs your accounts nothing here.
- **To take it out:** `claude mcp remove omnigraft --scope user`, `codex mcp remove omnigraft`, or delete the part `omnigraft` in the Claude app's file. For another account, use its own terminal,
  or `omnigraft run claude work mcp remove omnigraft --scope user`. Do it everywhere before you remove OmniGraft.

### Sign-ins in other folders

Some tools keep a Claude sign-in in a folder of their own, such as `.claude-work`. **Settings > Accounts and files > Other folders**
finds folders in your user folder whose names begin with `.claude`, and you can choose any other one.
OmniGraft goes by the files in it: `.credentials.json` of Claude Code, or `config.json` and `Local State` of the Claude app.
An added folder shows in the list as "Limits only, from another folder", and `omnigraft usage` and `omnigraft list` show it too.
Its chats count under **Usage and cost**, like those of any account.

Folders of Codex, such as `.codex-work` with an `auth.json` in it, can be added too. OmniGraft asks nobody about those: Codex could renew the sign-in then, which signs out whoever else has a copy of it.
It reads the limits that Codex wrote into the newest conversations there each time it was used, and says from when they are.

**The Grok Bot app** is found too, by its folder `%APPDATA%\Grok Bot`, and shows as an account of its own beside Grok Build. It keeps its state in files whose names are keys in Base32.
OmniGraft goes by the names and opens only four kinds: who is signed in (an ID, no name), the weekly limit, the list of bots, and the conversations with them. It never opens the ones with secrets, drafts or cookies, and asks nobody.
The limit is the one the app saw when it last looked, and shows with its age. After a reset, or while a team is chosen there, none is shown. Of each conversation the app keeps about the last 200 entries on this PC, so older parts are missing,
and it can only be read here. Where the app asked for a secret, only the label shows. No tokens are counted, as the app writes none down. All of this is from what other public tools describe, and was tried with made-up files only.

OmniGraft only reads there. It has no Open button, terminal, shortcut or Start menu entry for such an account, doesn't look
whether it is open, and never signs in there. The `open`, `close`, `run`, `login` and `shortcut` commands refuse
it, and so do `remove --delete-data` and `remove --for-good`. Removing it takes it off the list, with its past limits and token counts, and leaves the folder as it is.
If you added the same folder under **Usage and cost** too, its counts stay. When the sign-in has expired, use the
tool the folder belongs to once.

Only folders on this PC are taken, as for counting chats. Refused are a folder that is the same as, inside or around one
in the list or OmniGraft's own, and one with the same access token as a Claude account in the list.
Two separate sign-ins to one Claude account can't always be recognised as one, so don't add both: each would be read once a minute.
If another tool later copies one sign-in into two of the folders, it is still read only once a minute, and a wait Claude asked for holds for both.
If your usual Claude Code is later set to use the folder, the entry is left out of the list for as long as that lasts.
If the folder can't be found, such as on a drive that isn't connected, the last limits and counts stay.
ChatGPT and Antigravity sign-ins can't be added, because their commands would run in the folder and could change it.

### Both sign-ins of a Claude account

The Claude app and Claude Code sign in apart, so one account in the list can hold two people. Its details say of each whether it is
signed in, whose it is as far as files on this PC tell, and for how many organizations the app has a sign-in.

- **Whose Claude Code is** comes from `oauthAccount` in its file `.claude.json`: the email address, the name of the organization and two IDs.
  That file can hold other private things. OmniGraft keeps nothing else of it, and saves, logs and sends nothing of it.
  Claude Code writes the entry when somebody signs in, so after a sign-in was copied by another tool it can be out of date.
- **Whose the app is** stands nowhere as a name. OmniGraft compares the IDs in its saved sign-in, as marks that can't be turned back, with what Claude Code of any
  account in your list says. Only then it can show an email address or an organization. It never reads the cookies of the app, so it can't tell when the app has a sign-in saved but its page asks for a new one.
- **Which organization the app uses** you choose in Claude's own menu. OmniGraft can't switch it, as that takes private requests to claude.ai.
- **Limits of both:** when the two are surely of different people or organizations, the details show the limits of both. This is a second question to
  the same address of Claude, `api.anthropic.com/api/oauth/usage`, with the other saved access token, right after the first was answered. Each of the two is asked at most once a minute. When Claude
  asks to wait, both wait. A token that has expired isn't used, and none is ever renewed. When another account in the list is read with that sign-in already,
  its figures are shown and nothing is asked. The second limits are not saved, and don't count for notifications, sums, the history or the icon.

### Links from your browser

Signing in to the Claude app with Google, a company or an emailed link ends in the browser, which hands a `claude:` link to Windows.
Windows gives it to one program, normally your usual Claude, whichever window asked. With **Settings > Accounts and files > Ask which Claude a browser sign-in is for**
OmniGraft can stand in between. **Ask which ChatGPT a link is for** and **Ask which Antigravity a link is for**, beside it, do the same for those two, and **Ask which account a Claude Code link is for** for its terminal, as told below. All are off at first. Once you have a second Claude account, a card below the accounts offers it. **No, thanks** there, or turning the switch off, ends the offer for good. The others are offered in the same way, one at a time.
Nothing is offered for Claude while Claude Graft has its links.

- **Turning it on** only offers OmniGraft to Windows, for your user: `Software\Classes\OmniGraft.ClaudeLink`, `Software\OmniGraft\Capabilities` and a line in `Software\RegisteredApplications`, all in
  `HKEY_CURRENT_USER`. Which program opens the links is your choice alone, and Windows protects it. Windows asks for it in a small window: click **OmniGraft**, then **Always**. For that, OmniGraft opens a `claude:` link of its own that leads nowhere, and removes the note of Windows that it has shown OmniGraft before
  (its own entry in `ApplicationAssociationToasts`). If no window comes, choose OmniGraft for CLAUDE in **Default apps**, which a button opens. OmniGraft reads the choice to show it, and never writes it or what Claude has registered.
- **What happens with a link:** Windows starts a short OmniGraft of its own with it. A link that isn't an answer to a window goes on to your usual Claude. So does every link while no other account is open, or when that can't be told.
  Otherwise it asks which Claude you started in, with nothing chosen. That account's Claude is then started with the link, and an open window takes it over. If that window was closed meanwhile, or you cancel, nothing is passed on.
- **What stays secret:** such a link can hold a code that works once. It is never saved, logged, shown or given to the open OmniGraft. Like with any program, Windows has it in the command line of the programs it starts while they run.
- **Taking it back:** the switch and uninstalling remove all three entries. If you had chosen OmniGraft in Windows, Windows may ask once what opens the links. Choose Claude then.
- **For Antigravity:** its entry is `Software\Classes\OmniGraft.AntigravityLink`, beside the other in the same `Capabilities`, and its place in Default apps is ANTIGRAVITY. In a trial on Windows Server 2025, Windows gave OmniGraft these links as soon as it was offered, without a window. If Windows does ask, the steps are the same as for Claude. Its `antigravity:` links are few: the page after a sign-in
  brings the app to the front with one, and a website can open the app with a prompt filled in. The sign-in itself doesn't need the link, as the browser answers the window that asked directly. So every such link is asked about while an extra account of Antigravity is open, and otherwise goes on to your usual one.
- **For ChatGPT:** its entry is `Software\Classes\OmniGraft.ChatGPTLink`, and its place in Default apps is CODEX, as its links begin with `codex:`. They open a new conversation with a prompt from a website, a conversation, a plugin, or the settings after connecting a service or paying.
  Nothing in one says which account it is for, so each is asked about while an extra account of ChatGPT is open, and otherwise goes on to your usual one. OmniGraft passes one on behind `--single-argument`, as ChatGPT tells Windows to do it. In a trial on Windows Server 2025, Windows asked what opens these links, with OmniGraft marked as new.
- **For Claude Code:** its `claude-cli:` links [open a new terminal](https://code.claude.com/docs/en/deep-links), in a folder or a copy of a repository and with a prompt filled in, or with the line that installs a plugin. No window has to be open for that, so OmniGraft asks as soon as you have an extra account of Claude.
  Its entry is `Software\Classes\OmniGraft.ClaudeCodeLink`, and its place in Default apps is CLAUDE-CLI. For your usual account, OmniGraft hands the link to Claude Code as Windows would.
  For an extra one, Claude Code would choose the terminal itself, and it depends on that terminal whether it learns of the account. So OmniGraft opens the terminal you chose in Settings, with `omnigraft run`, and tells Claude Code the prompt and that it is from a link. Claude Code then says so below the prompt, and sends nothing before you press Enter.
  The options you saved for an account aren't used, so that a website can't start it with them. A repository opens where that account last used it, or else your usual one. The two options for this aren't in Anthropic's documents and were read in Claude Code 2.1.334, so a later version could change them. What OmniGraft doesn't know in a link goes to your usual account.
- **Not sorted:** Grok has no such links. The Kimi app has some, but OmniGraft keeps accounts of Kimi's command and not of its app.
- **Wrong choice:** the link of Google's sign-in is made for one window, so another may refuse it. One from an email could sign the wrong account in, so choose only the window you came from.

OmniGraft has no sign-in of its own for the Claude app or Claude Code. [Anthropic doesn't allow](https://code.claude.com/docs/en/legal-and-compliance) other programs to offer that sign-in, and
[Google blocks it](https://developers.googleblog.com/2021/06/upcoming-security-changes-to-googles-oauth-2.0-authorization-endpoint.html) inside other programs' windows. [The window for claude.ai](#your-chats-projects-and-artifacts-in-omnigraft) shows the site itself, and its sign-in is used for nothing else.

## Order and tags

The accounts of each app stand in your own order, with the app's own account always first. Change it by dragging an
account, with **Alt+Up** and **Alt+Down**, or with **Move up** and **Move down** under **…**. The tray menu, the panel near the clock and
the mini window follow it.

- Accounts can only be moved among those of the same app, and only while **Sort by** says **My own order**. Another sorting
  leaves your order as it was, for when you go back to it.
- While a search or **Show** leaves some accounts out, an account lands right beside the one you see there. Those left out keep their order.
- While you drag, a line shows where the account will land. Without a line, it stays where it is. Only places you can see count: hold the
  account at the upper or lower edge to scroll the list. **Escape** cancels, and letting go afterwards does nothing.
- With a finger, a swipe scrolls the list. Neither a finger nor a pen drags an account: use **Move up** and **Move down** there.
- While the menu of an account is open, Alt+Up and Alt+Down move that account.
- When several ChatGPT entries use the same account, the first of them in your own order decides which levels for notifications count.

An account can have up to 20 tags of 40 characters each, under **…**, **Colour, tags and note**. The list shows as many as there is
room for and how many more there are, and the account's details show all. **Show** has each tag, to see only the accounts with it, and the search finds them too. Tags
don't change the order.

Commas separate tags as you type them. A tag that one of your accounts has already is taken whole, also with a comma or a # in it. Capital and small
letters count as the same.

Before 0.7, an account had one group. It is now the first tag. It is still saved where it was, in `accounts.json` and
`defaults.json`, and the other tags are in `tags.json`. So an older version of OmniGraft shows the first tag as the group, and leaves the others alone. If
`tags.json` can't be read, the accounts are still there, and **Colour, tags and note** says so beside the tags, which can't be changed until the file is fixed or moved aside.
Everything else there can be saved. If either file can't be written, both stay as they were.

`omnigraft tags`, `omnigraft note` and `omnigraft move` do the same from the command line, with the same limits. A tag or note that is too long is refused there and not cut. Every change starts from what is saved at that
moment, and the window saves only what you changed in it, so a command and the window can change an account at the same time. If both changed the same note, the window says so and saves nothing until you press **Save** again. If the name belongs to another account by then, nothing is changed.

## Several accounts at once

**Choose several** above the list of accounts shows a box on each one. **Ctrl** with a click does the same, **Shift** with a click takes all up to there, and **Ctrl+A** takes
all in the list. With the keyboard at an account, **Ctrl+Space** ticks it, **Shift+Space** takes all up to it, and **Shift+Up** and **Shift+Down** add the next one. **Escape** ends it.

- You can refresh their limits, turn usage checks on or off, add and take away tags, choose a colour, open, restart, close or remove them. Where not all can do something, it says how many can.
- Only accounts you can see are chosen. So choose a tag or a state under **Show** first and press Ctrl+A to take all of those.
- They are worked through one after another. The rule of at most one reading a minute for each account stays, so one that was just read says so. Entries that use the same ChatGPT account are read once, and all of them count.
- Removing several leaves all their files where they are, and leaves out open ones and the apps' own accounts. To delete files too, remove accounts one by one.
- If one fails, the others go on, and the answer names it with the reason.

## Telling accounts apart

The colour of an account's square is its app. Under **…**, **Colour, tags and note**, you can give the account one or two signs of its own, such as
initials or an emoji, and one of six colours, which is a stripe under the square. The square is the same everywhere in OmniGraft. An icon by the clock
that stands for one account uses the first of your initials where it can. In a high contrast theme of Windows there is no stripe.

A **picture** can stand in the square in place of the signs. OmniGraft cuts out its middle and keeps a small copy, so you can move or delete the file you chose. The square then has a frame in the colour of its app. While names are hidden, the picture is too.

All of it is saved in `marks.json`, and the copies in `pictures`, so an older version of OmniGraft leaves them alone. Backups and files with accounts have the signs and the colour but not the picture.

Desktop shortcuts, entries in the Start menu and taskbar buttons have the icon of the app with a small circle on it: the picture, your signs or the first letter of the name, in the colour you chose. When you rename an account, its shortcuts and pinned buttons open it as before, and those on the desktop get the new name. A shortcut that you called something else keeps that name, and so does the file behind a pinned button.

**Name the account in the title**, under **Settings > Windows and updates**, puts the name behind the title of the app's own window, such as "Claude (work)", and gives the window the account's icon, for Alt+Tab. An app writes its title anew now and then, so the name can be missing for some seconds. Your usual accounts keep their title, and all windows get it back when you turn this off, hide names or quit OmniGraft.

The line above the list says which account to use next, over all apps, and which one runs out first at the pace of now. A click shows that account, and **Open** beside it opens it.
**Use first** names one whose weekly or longer limit still has at least 20% and resets within a day, as that would be lost. Else **Most left** names the one with the most left. When all are used up, **Back first** names the one that can be used again first, and when.
It uses only current figures, counts entries that use the same account once, and is gone when there is nothing to compare, or while you search or filter.
The label **Most left** is in the list then.
**Runs out first** is also gone when you turn off the pace under **Settings > Limits**.

## Hiding names

**Settings > Look > Names and emails** is for sharing your screen. It has three choices: show both, hide only email addresses, or hide names and
email addresses. **Ctrl+Shift+H** in the main window, unless you chose another key, or the command in the list that **Ctrl+K** opens, hides names, and pressed again goes back to the choice you had. In any other window, use
**Hide names and emails** in the menu of the icon by the clock, which does the same. If you hid that line from the menu, the key, the list and Settings are left.

If your settings can't be read when OmniGraft starts, it can't know your choice, so names and emails are hidden. This is not saved. You can show them by hand; the first time, emails stay hidden until you choose
**Show names and emails** in Settings. Otherwise your own choice counts again after you quit OmniGraft and open it again. If the file was damaged, that is the original one, which shows both.

With names hidden:

- Every account gets a neutral name, such as "Claude 2", and keeps it until OmniGraft is closed. The app's own account stays "Default".
- Your initials, tags, notes and email addresses are gone too. The colour of an account stays. Several icons by the clock have those numbers, or a letter of the app where two would be the same.
- Names are also taken out of messages, notifications, the texts of the icons by the clock, paths of folders, and the titles and tags of conversations.
  When a name is an ordinary word, that word is replaced in titles and copied messages too. A message that may still have a name in it is replaced by a shorter one.
- What you typed to search, and the tag you chose above the accounts, are put aside and come back with the names. What you search for or choose meanwhile stays instead. The tag also comes back after a restart. The search in Settings is cleared.
- A real name, a tag or the name of a leftover folder finds nothing in the list that Ctrl+K opens or in the search of Settings.
- Folders of removed accounts are called "folder 1 of a removed Claude account" in **Settings > Storage**. Before one is deleted, OmniGraft asks and then shows its real name. **Open folder** opens Explorer, which shows it as well.
- Open dialogs, questions and conversations are closed. A question counts as "No". A dialog in which you typed something, or that is still at work, is
  covered instead and comes back with the names, or when you choose **Show it anyway**. An export stays open with its password, and a sign-in in the
  browser goes on. The report about a problem and the list of OmniGraft's own files stay too, as no account is named in them. Windows that need the real name, such as **Rename**, ask first. So does whatever removes something, so that you can
  see what it is. **Short command and project folders** asks too, as a word such as `claude-work` says whose it is. Another account that a folder is or was tied to has its neutral name there.
- The list of past notifications stays open and writes its lines anew, as does the strip after a click on a notification without details. The file of the list
  never has a name, whether names are hidden or not.
- When an update waits for a short command that is running, OmniGraft says "A short command" and not which one.
- Tab behind `omnigraft` in a terminal offers no names and no tags.
- **What stays readable:** what is said in a conversation, what an agent did or asks you to allow, a name inside a longer word of a title, an account called
  "a" or "i" in a title, files you save or export, what `omnigraft` prints on the command line (except in `omnigraft screen`, which hides names too), what your own command for limits is told, and the
  windows, shortcuts and taskbar buttons of the apps. A notification that Windows shows already stays as it is.

If you had email addresses hidden before there were three choices, still only those are hidden. Version 0.7.4 and older know only that choice, so they show
names again.

## Locking OmniGraft

**Settings > Accounts and files > Lock** asks who you are before anybody sees your accounts here. It is off at first.

- **Unlock with Windows Hello** takes your fingerprint, your face or the PIN of Windows. Windows asks, and OmniGraft only hears yes or no. It is tried once when you turn it on.
- **Unlock with a password** takes one that is only for OmniGraft. `lock.json` has a salted code that it can be checked with, never the password. With both on, either opens it. After three wrong ones each try takes longer.
- It is locked when it starts, with **Lock now**, and after the time without use that you choose.
- Every window of OmniGraft is covered then, also those that open meanwhile, and their titles say nothing. What is under a cover goes on, and nothing typed is lost. The menu of the icon by the clock names no accounts.
- **What it doesn't do:** it protects no files, and whoever uses your Windows account can read them. The `omnigraft` command, shortcuts of accounts, notifications, widgets, the mini window and the icons by the clock work as before. For a PC that others use, lock Windows with Win+L.
- **If you forgot the password,** quit OmniGraft and delete `lock.json` in its folder. A damaged file locks nobody out either.
- The lock isn't saved with your settings and doesn't go to other PCs.

## The same setup for several accounts

**…** > **Share setup** lets an added account use the instructions, skills, extensions (MCP servers) and settings of another account of the same app. Before each opening, OmniGraft copies what changed there. It never writes to the account it comes from, and never to the app's usual account. If that account is removed, the setup stays as it is until you choose to have its own back.

- What the account had before is kept in `setup-before` and comes back with **Use its own setup again**.
- In settings files, only choices are taken. Variables, API keys, helpers that hand one out, hooks, the status line and whatever loosens what an agent has to ask for stay each account's own.
- For ChatGPT, only `AGENTS.md`, `skills` and `prompts`: its settings stand in one file with the folders it trusts, which OmniGraft doesn't write. For Antigravity also the language, the layout and the keys of its editor. A settings file with remarks in it is left alone.

## Tools and skills

**Tools and skills** lists what the assistants of all accounts work with: connected tools (MCP servers), skills, commands, helper agents, plugins, hooks, instructions and memory. What several accounts have is one line, and the accounts are beside it. OmniGraft reads the files of the apps for this and starts nothing. It shows the names of the keys that a tool is given and never their values. Of a command that a hook runs, only the program is shown, and of an address only the site.

| App | What OmniGraft can change in an account that you added |
|---|---|
| Claude, Antigravity, Kimi | Add, copy and remove connected tools. Switch them on and off for Antigravity and Kimi; Claude Code has no switch for it in a file |
| ChatGPT, Grok | Their connected tools stand in `config.toml` with all other settings, which OmniGraft reads and doesn't write |
| Claude, ChatGPT, Antigravity, Grok | Add, copy and remove hooks. Switch them on and off for Antigravity. Kimi has its own in `config.toml`, which is only read |
| All five | Add, copy and remove skills, helper agents and, except for Kimi, commands. Switch skills on and off for Claude and Antigravity |

- **Accounts of the apps themselves are only read**, and so are folders that all accounts share, such as `.agents\skills`. You can copy from them. **Edit** opens a text in Notepad, also one of theirs, as it is your own file.
- **A change waits until the account is closed**, as its app would write over it. An account that uses the setup of another one is changed there.
- **Copying never replaces anything.** A tool or skill with the same name stays as it is. What may have a key in it is ticked only by you. Between different apps, a connected tool is written in the words of the other app. If one of its settings has no word there, nothing is copied and OmniGraft names the setting.
- **Add > Tool, skill, command or hook…** takes a connected tool as its maker gives it: a command, an address, or the lines in `{ }` for Claude. Keys are written into the app's own file as plain text, because the app looks for them there. A skill is copied from a folder with a `SKILL.md`.
- **Add > Skill from the internet…** looks for skills on GitHub: by words, by `owner/name`, or by the address of a repository or a folder in it. There is no sign-in, and GitHub gets only what you typed. Without a sign-in it answers about 60 questions in an hour.
  - **You see it before it is added:** the `SKILL.md` and all other files. Those that can run as a program are marked. All of them come from the same commit, and each is compared with the code that GitHub lists for it.
  - **Not added** is a skill with a link in it, with names that don't work on Windows, or with more than 300 files or 20 MB.
  - **Look for a newer version** asks GitHub only when you choose it, and shows line for line what would change. What you changed yourself stays, and the version before goes to the Recycle Bin. OmniGraft notes where each skill came from in `skill-origins.json`. A skill that came in another way has no such note, so it has no such button.
- **Add > Several commands as one…** writes a new command that does others of the same app one after another, in your order. What stands at the top of them, such as the tools that one may use without asking, isn't taken over, and OmniGraft names it.
- **Add > Saved sets…** keeps copies of connected tools, skills, commands and helper agents under a name, to give them to other accounts.
  - **No keys:** a connected tool is saved only when its settings have no room for a key. All others are left out and named. Texts and skills are copied as they are, so don't save one in which you wrote a key.
  - **Skills fit every app**, commands and helper agents only the app they are from. ChatGPT and Grok get no connected tools, as OmniGraft doesn't write their `config.toml`.
  - Nothing of the same name is replaced. The sets are in `tool-sets`, and in no backup or sync.
- **Update…** of a plugin runs the app's own command with the account: for Claude `claude plugin marketplace update` and `claude plugin update`, for Grok `grok plugin update`. It asks you first, as a plugin can bring programs along. It also works while the account is open, as the app’s own command makes the change, and counts from the next session. If the command has a question of its own, it ends without a change, and you can answer it in a terminal. Codex, Kimi and Antigravity have no command for this that OmniGraft could use.
- **Removing:** files and folders go to the Recycle Bin. A connected tool can be put back while the page is open and no other change was made.
- **Files of OpenClaw and Hermes:** if the folder of one of them is on the PC, a line above the list opens its texts: instructions, character, memory, notes of each day and skills. OmniGraft opens only files with the names it knows, follows no links, and never opens sign-ins, `.env` files or conversations. Of `openclaw.json` it reads one thing, the place of the workspace.
  - **Saving** first looks whether the file is still the one you saw. If the assistant changed it meanwhile, nothing is saved and both texts are shown. The text from before goes to `assistant-files`, and the last 10 of each file are kept.
  - **Hermes** takes only so many letters into its memory. OmniGraft counts them and waits while Hermes itself saves. A limit that you changed in its `config.yaml` isn't known.
- **A hook** is a command that the app runs by itself, for example when the assistant has answered. It runs with your rights and without a question, so add only a command you know. OmniGraft writes it and never runs it. There are examples to start from. Codex runs a new hook only once you have trusted it with `/hooks`, and OmniGraft doesn't do that for you. The hooks that OmniGraft made for itself are switched in **Settings**.
- **Test** starts a connected tool with your rights, or calls its address with its keys, as the app does in each session. It asks what the tool offers and ends it again after a minute at most. OmniGraft uses none of what is offered.

## Settings and permissions of the coding tools

**…** > **Settings and permissions…** of an account shows what Claude Code or Codex reads from its own settings file, as fields with plain names.

- **Claude Code:** in an account that you added, OmniGraft writes `settings.json`. It changes only the fields that you changed and keeps everything else in the file. The account has to be closed. The app's own account is only read.
- **Codex:** only read, as `config.toml` also holds what Codex trusts. **Open the file** has it in Notepad.
- **Which value counts:** **Choose…** takes the folder of a project. If its own files, or those of your organisation, set the same thing, this stands beside the field. OmniGraft doesn't write those files.
- **Antigravity:** one choice, for its command in an account that you added: go on with your paid AI credits when the limit of the plan is used up (`useG1Credits`). It is off unless you turn it on, and OmniGraft warns before you save.
- **Permission rules** say which tools Claude may use never, only after asking you, or without asking. There are ready-made ones, such as never reading files with keys. Such a rule is for Claude Code's own tools and those programs that it knows. It is no lock against a program that reads the file in another way.
- **Saved sets** keep the fields and rules under a name in `.omnigraft\setting-sets.json`, for other accounts of the same app. Choosing one only fills in the fields.
- **What looks wrong** in the file is named at the top, such as a value the app doesn't know or a rule that isn't one.

## API services

An API service is an AI service that you pay by use with a key, such as OpenRouter or DeepSeek, or one on your own PC, such as Ollama. **Settings > API services** keeps them, and the command of an account can use one in place of its sign-in.

- **Add one** from the ready-made list, by its address, or from a file: the `settings.json` of Claude Code, the `config.toml` of Codex or an export of OmniGraft. A link that begins with `omnigraft:` can offer one too. You see it first, and it never has a key.
- **Use it** with **Terminal options… > Who answers** of an account, with `omnigraft service`, or for one session with `omnigraft with`. It works for the commands of Claude, ChatGPT, Kimi and Grok, depending on the addresses it has. The command gets the address, key and models as variables or options at its start. No settings file of the app is changed, and the sign-in stays as it is.
- **Models:** the names that Claude Code uses (Opus, Sonnet, Haiku) can each stand for a model of the service. **Test** fetches its list.
- **Test, credit, fastest address and Compare…** ask the service itself. A comparison is paid for like any other question.
- **In the Claude app:** **More > Use in the Claude app…** shows the steps in the Claude app’s own window and the values for it. OmniGraft changes nothing there, as it would count for every window of the Claude app.
- **The key** is encrypted for your Windows account in `services.json`. It is in no backup, export, link or log.

## Projects

**Projects** lists every folder that an assistant of any account worked in, together with folders you tied to an account and those you added yourself. Copies of a project that agents work in (`.claude\worktrees`) count for the project. While conversations are turned off in **Settings**, OmniGraft doesn't read them for this either, and only tied and added folders are listed.

- **Open in …** starts your editor with the folder. OmniGraft looks for well-known editors, such as Visual Studio Code, Cursor, Visual Studio and those of JetBrains, in the places they install themselves to. **Another program…** takes any `.exe`. The choice counts for all folders.
- **Show in Explorer** opens the folder, and **Open terminal** beside an account opens a terminal in it as that account.
- **Tie to this account** is the same as `omnigraft project`: `omnigraft run` then uses this account in the folder when you name none.
- **Name and group…** changes only how the folder stands in this list, with a colour if you like. Nothing is written into the folder, and it isn't renamed. **Hide from the list** deletes nothing either; **Show: Hidden** has it again.
- **A folder that isn't found** was moved, renamed or deleted, or its drive isn't connected. **Choose where it is now…** gives its name, group and tied accounts to the new folder and counts its conversations there. The conversations themselves aren't changed, so the app may still look for them under the old folder.

## Where the files of an account are

**…** > **Move its files** moves the files of an added account, with sign-in and conversations, to `OmniGraft accounts` in a folder you choose on a drive that is built in, and leaves a link (a junction) at the old place. The files are copied and compared first, and the old ones are deleted last. The account has to be closed, and can't be opened from OmniGraft until it is done. If something writes into its files meanwhile, nothing is moved. Other Windows users of the PC get no right to read the new folder. **Move its files back** ends it, and is needed before the account can be removed together with its files.

## Moving accounts in a file

**Settings > Accounts and files > Export** and `omnigraft export` save accounts in a file that ends with `.omnigraft-accounts`.

- It is a text file (JSON) with the app, name, tags, note, initials, colour, order and which Claude sign-in is read. No folders, email addresses, limits, subscriptions or conversations are in it. The apps' own accounts and folders
  of other tools aren't either. An OmniGraft before 0.7.32 refuses a file with an account of Kimi or Grok and asks for an update. Any other file it reads as before.
- **ChatGPT logins** go along only if you ask, and then the whole file is encrypted, names too: AES-256-GCM, with a key
  made from the password by PBKDF2-SHA256 in 600,000 rounds. The password can't be recovered.
- **Sign-ins of the commands `claude`, `kimi` and `grok`** go along the same way since 0.8: only the part of the file that is
  the sign-in, and for Kimi and Grok only one of the maker's own service. An older OmniGraft asks for an update then. The sign-in
  of the Claude app and that of Antigravity can't: Windows ties them to your Windows user. If an app asks you to sign in on the other PC anyway, do so there.
- **It is a move and no backup.** OpenAI replaces a login each time it is renewed, so of two copies one stops working.
  Codex renews it by itself, even when only limits are read. OmniGraft therefore stops checking such an account when it is
  exported, and waits up to 95 seconds for a check that is running to end. An account that is open, or used by `omnigraft run`, can't be exported
  with its login. OmniGraft can't notice a `codex` you started in another way, or whether another PC still uses the login.
  An account whose login another one here uses too goes without it. Signing out in one place can end it in the other.

**Import** beside it and `omnigraft import <file>` take such a file, or the `auth.json` in which Codex keeps a ChatGPT login.

- Everything in the file is checked first, and you see it before anything is added. All chosen accounts are added or none.
- Nothing in the file is taken for a folder, program or server. A login is written anew from only the parts Codex needs, and
  one made for another service than OpenAI's own sign-in is refused. So are API keys and access tokens.
- A login that another account here uses already isn't added again. OmniGraft never opens sign-ins in folders added under **Other folders**, so
  it can't tell when one there is the same. An account that is in the list without its login gets it
  back, and one that comes back after it was moved away gets the newer login in place of the old copy that stopped working.
  Older logins don't say whether they are the same one. Then it isn't ticked, and the window says that the login here would be lost. For Claude and Antigravity, OmniGraft doesn't check here whether two entries are the same account.
- The email address is what the file says; OmniGraft can't check it. Import only files you made.
- An imported login's limits are checked only once you say that you don't use it anywhere else, by the tick in the window or later
  under **…**, **Colour, tags and note**, by **Check this account's usage**. That is also when you see whether it still works. ChatGPT may still ask you to sign in.
- Delete the file afterwards. The Recycle Bin, backups and cloud folders can keep copies of it.
- If the PC loses power during an import, an account can be listed without its login. Import the file again to add it.

### From other account tools

Above the list of accounts, OmniGraft offers what other tools for several accounts saved: Claude Graft, Codex Account Switcher, codex-auth, caam, claude-swap, codex-switcher, CC Switch and Cockpit Tools. The last two come by name only, so you sign in once more: CC Switch keeps no login with its cards, and Cockpit Tools encrypts them. `omnigraft import` with `claude-graft`, `codex-switcher` (for Codex Account Switcher) or `other-tools` does the same.

- OmniGraft only reads the lists of these tools, and changes nothing of theirs. The account a tool uses right now is left out, because it is the default account here.
- **Logins** can come along from Codex Account Switcher, codex-auth and caam, for ChatGPT, if you say so. Stop using the tool for them afterwards: each login can be renewed only once, so two that use it sign each other out. The others are added by name, and you sign in once.
- A login that an account here has already isn't offered, nor is a key.
- The places and forms are from the public sources of these tools of 31 December 2026, and were tried with made-up files only.

### Google Cloud project for Antigravity

**Google Cloud project…** under **…** beside an Antigravity account you added keeps the ID and location of the project that a company or team signs in with. OmniGraft writes `gcp` into the settings of the `agy` command of that account and touches nothing else there. The command offers it at the next sign-in, which you do yourself in a terminal: **Continue with Google**, then **Other billing options**. The Antigravity app asks for the project in its own settings. This is from Google's description and wasn't tried with a company account.

### Logins you seldom use

- **ChatGPT:** Codex renews a login when it is asked something shortly before its key runs out. OmniGraft's usage check asks it, so accounts whose limits are checked stay signed in, also when you don't open them. That stops with checks turned off for the account.
- **Claude:** a sign-in of Claude Code has a fixed end, and using it doesn't extend it. OmniGraft can't either. It tells you three days before, and in the details of the account.
- **Others:** neither maker says how long a sign-in lasts.

## Storage

**Settings > Storage** measures the folders of all accounts, also of the default ones, and OmniGraft's own folder.

- It starts when you open it, and stops when you leave it or choose **Stop**. When you come back, it starts again if it hadn't finished, or if accounts were added, removed or changed since.
- Only one thing runs at a time: measuring, choosing and deleting caches or OmniGraft's own files, or deleting a folder. The other buttons are off meanwhile, and the page says why.
- Measuring runs in Windows' background mode, so other programs get the disk first.
- Every file counts once, by its size on the disk, also one with several names (hard links). What OmniGraft doesn't know is shown as **Other**.
- Links and mount points are never followed. Folders inside Linux and on other computers aren't looked at, as that could start Linux or wait for a network.

### Caches

Only caches that Chromium makes again by itself. Claude, ChatGPT, Antigravity, Edge and Chrome are all built on it.
OmniGraft looks for them only in a data folder with Chromium's `Local State` file, and only in these places:

| Folder | Where | What it is | Source |
|---|---|---|---|
| `Cache` | Profile, partition | Parts of web pages | `chrome/common/chrome_constants.h` in Chromium |
| `Shared Dictionary` | Profile, partition | Dictionaries that compress web pages | `content/browser/storage_partition_impl.cc` in Chromium, `clearSharedDictionaryCache` in Electron |
| `Code Cache` | Profile, partition | Scripts, prepared to start faster | The same file, and `setCodeCachePath` in Electron |
| `GPUCache`, `DawnWebGPUCache`, `DawnGraphiteCache` | Profile, partition | Prepared graphics | `gpu/ipc/common/gpu_disk_cache_type.cc` in Chromium |
| `ShaderCache`, `GrShaderCache`, `GraphiteDawnCache` | Data folder | Prepared graphics | `chrome/browser/chrome_content_browser_client.cc` in Chromium, `shell/browser/electron_browser_client.cc` in Electron |

A profile is the data folder itself, `Default` or `Profile 1` and so on. A partition is a folder in its `Partitions`.

- Nothing goes while the app, or the account's own browser, is open. Every installed copy of the app counts. When Windows can't say what is open, for example because the app was started as administrator, nothing goes either.
- Each cache is renamed first, which Windows refuses while a file in it is in use. So a cache in use stays whole.
- Right before a cache is emptied, and again for each folder in it, OmniGraft checks that the folder is still in its place and no link leads elsewhere. If not, it stops, gives the caches that aren't emptied their names back, and says so.
- The account is looked up again first. If it was removed or changed since the measuring, nothing is deleted.
- Caches are deleted for good. The next start of the app takes longer.
- Nothing in the folders of Claude Code, Codex and `agy` is deleted: their caches are tiny, not documented, or beside things you added.
- Nothing in those of Kimi and Grok is deleted either. Their conversations, extensions and app files are told apart by the names that the makers describe. Sign-ins, settings, memory, worktrees, which can hold work of yours, and all that isn't known count as **Other**. Grok clears old downloads of itself away. Kimi from npm keeps a cache in `%LOCALAPPDATA%\kimi-code\compile`, which all accounts share. Its maker says it can be deleted at any time, so it is measured with the account `default` and deleted with its caches.
- Folders of other tools that are only read for their limits are measured, but never cleaned.

### Removed accounts in the Recycle Bin

**Remove… > Put its files into the Recycle Bin** takes an account off the list and moves its folder there, whole or not at all. The sign-in is in it, so whoever uses this PC as you can use it until you empty the bin.

- **Settings > Storage > Bring back**, or `omnigraft restore`, puts the folder back with its sign-in, and the account into the list with its name, tags, note and place. If there is another account of that name by now, it gets a number.
- Past limits, short commands and terminal options are forgotten when it goes and don't come back. Tokens are counted again. Kept and deleted conversations go into the bin as things of their own, and stay there.
- In the bin the name of the folder ends in `.1`, or another number. When you restore it in Explorer, it can still be brought back here.
- OmniGraft changes nothing when the bin can't take the folder, such as when it has no room left, is turned off, or a path is longer than 240 characters. Only then the window offers to delete the files for good. The command does that with `remove --for-good`.

### Folders of removed accounts

An account that was removed without its files leaves a folder. The page lists those that nothing uses, and says when a sign-in is still in one. They are named by the folder, as an account keeps its folder when you rename it. In use are the folders of all accounts, those of the apps' own accounts, added folders, and where `CLAUDE_CONFIG_DIR`, `CODEX_HOME` and `CODEX_ELECTRON_USER_DATA_PATH` lead, for OmniGraft itself or as saved in Windows. This is checked again right before one is deleted.

- **Delete…** puts the folder into the Recycle Bin, or leaves it as it was. In the bin its name ends in `.1`. When you put it back from there, restoring a backup finds it under that name too. Links to your own folders, which accounts of Antigravity have, are taken out first, and what they lead to stays.
- One with paths too long for the Recycle Bin (over 240 characters) can't be deleted here. Open the folder to do it yourself.
- When it can't be told which folders are in use, none is listed. That is so when the list of accounts is missing or can't be read, when one of these variables holds no full path, or when an account or OmniGraft's own folder is on a network.

### OmniGraft's own files

At the end of the page, one line says how much OmniGraft keeps in its own folder and how much of it can be deleted. **Show…** opens the list by kind. Only two kinds can be chosen and deleted there, and none is chosen at first:

- **Logs**: `log.txt` and `log.old.txt`, and `usage-log.txt` and `usage-log.old.txt` from earlier versions.
- **Leftovers**: files that OmniGraft was writing when it or the PC stopped. They end in 32 letters and digits and `.tmp`, are at least a day old, and are in the folder itself, `tokens`, `history` or `checks`.

They are deleted for good. Links are not followed, and a file in use stays. Kept, deleted and exported conversations, counted tokens, accounts, settings and their backups are only shown, because they can be the only copy. The past notifications are only shown as well: **Settings > Notifications** has **Show…** and **Clear list…** for them. So is every file that OmniGraft doesn't know, and every folder of an account that can't be matched to the list of accounts, for example because that list can't be read.
Afterwards the page shows what is still there, not what was measured before.

## Backup and reset

**Settings > Backup and reset** saves the choices and the list of accounts, puts them back, and starts again.

### What is in a backup

A backup is one readable file that ends in `.omnigraft-backup`. It holds the choices in Settings and, for each account, its name, app, tags, note, initials, colour, pause and which sign-in its limits are read with. Names and notes can hold emails, and whoever has the file can read them.

It never holds sign-ins, passwords, tokens, cookies or conversations, and no path of this PC. Not in it either: start options, short commands, project folders, subscriptions, prices, past limits, the terminal, the start with Windows, the proxy, answering agents, where the windows were and which pages have one of their own, which version of OmniGraft was found or skipped and when it last looked, and choices that name a program, a sound file, a picture or a screen. After a restore, those are as they are on this PC. To take ChatGPT logins along, use [a file with accounts](#moving-accounts-in-a-file).

**Keep a copy in a second folder** copies each daily backup to `OmniGraft backups\<name of the PC>` in a folder you choose, such as one that OneDrive or Google Drive uploads, and keeps the last seven there too. OmniGraft itself uploads nothing.

**Back up sign-ins too** is off at first. It keeps the sign-in files of ChatGPT and of the commands `claude`, `kimi` and `grok` in `backups\sign-ins.bin`, encrypted by Windows for your user. Nobody else can open it, on no other PC, so it isn't copied to the second folder. A damaged copy is set aside as `sign-ins found damaged.bin`. **Put back lost sign-ins** writes one only where the file is gone, and one of ChatGPT only while no other account has it: apps renew a sign-in, and an old copy could end the newer one. Turning it off deletes the file.

**Back up by itself** is on at first. Once a day, when something changed, OmniGraft writes one into `backups`, and keeps the last seven. One with a date that is still to come was made while the clock was wrong: it stops no new ones, and is the first to go.

None is made when any part can't be read or is missing: the settings, or the list of accounts with its tags, notes, initials and colours. So a damaged file never replaces a good backup. When one was found damaged or missing, none is made that day, and the last backup from before stays, also beside seven newer ones, until you restore something. When another file is damaged after a newer backup, the newest one from before that stays too, and so do up to three from before earlier damages. A newer backup counts only if it has what is damaged now: choices of your own for the settings, accounts you added for the list. **Restore a backup** offers the newest of these first. OmniGraft looks for this at each start, before it writes anything. So it also says when the settings are gone although a backup has other choices than the original ones, or when the list of accounts, its tags, its initials and colours, or what you chose for the apps' own accounts are gone although a backup has them, or the folders of accounts are there. When you add an account while the list is missing, OmniGraft notes that and says it at the next start or the next daily backup. A start says a missing file once, also when the daily look noticed it before, and once more if the file came back and is lost again. If you restore nothing, the daily backups go on the next day without it, as soon as there is a list again or no folder of an account is left. Each backup is read again before it takes its name, so one that wasn't written well never replaces a good one. A copy of settings that are damaged when OmniGraft starts is kept as `settings.damaged.json`, and it says so. While your own settings [can't be read](#hiding-names), no backup is made by itself, as nobody knows whether you want any. What OmniGraft uses in their place is never in a backup, and a restore and its undo go by your own file.

### Restoring

The window first shows what would change, and nothing is changed until you press **Restore and restart**. You can take only the settings or only the accounts.

- An account that is here gets its name, tags and note back. One that isn't in the backup stays. Nothing removes an account, a folder or a sign-in.
- An account that was removed, but whose folder is still here, comes back with it. OmniGraft takes only the folder that it made for just that account, also when it was put back from the Recycle Bin, where `work` is called `work.1`. It gets its name back then, or one like `work-2` when another folder has that by now. If there is a sign-in in it, the account comes back paused, as that login may be in use on another PC by now.
- When the list of accounts is missing and none of the lost ones can come back, such as those of other tools, a restore of the accounts still begins a new list.
- When the list of accounts here is damaged or missing, folders of accounts that the backup doesn't know are listed again too, under the name of their folder and paused. The window and the result say which and how many.
- Any other account is added with an empty folder and needs a sign-in, as on another PC. One whose folder belongs to another tool is left out.
- A pause here is never ended, for the same reason. Nor does an undo end one.
- The order of the accounts goes back too, and has a line of its own.
- Choices about an account that only comes with the accounts are listed only while **Accounts** is ticked.
- The font, the space between lines and the form of numbers come along and hold in every window from the start. A font that isn't on this PC is marked in the list of changes, and the original takes its place until it is there.
- Choices for an account that the backup doesn't know stay. When none of the accounts that such a choice of the backup names is here, it stays as it is. The window says how many of yours go.
- Names and emails that are hidden stay hidden, also when they are hidden only because your settings couldn't be read.
- A file from a newer OmniGraft is refused with a request to update. In one from an older OmniGraft, whatever is missing stays as it is here. Every value is checked, whoever made the file, and a wrong one also leaves that choice as it is here.
- Damaged files are kept with `damaged` in the name, such as `accounts.damaged.json`, and the result names them. A file that only can't be opened, such as one that another program holds, isn't taken for damaged: then nothing is changed.

OmniGraft notes down what is to be done in `backups\next.json`, closes and opens again, and does it before it reads anything. If it is cut off, the next start goes on. What was there before is in `backups\undo.json`, so the last restore or reset can be undone. The undo first shows what it would change, with everything you changed since. It takes accounts that came with the restore off the list, and deletes their folders only if they are still empty and nothing was counted or saved for the account. Counted tokens, past limits, start options and the short command stay, and return with the account when the backup is restored again. An account you removed since doesn't come back. Without a list or settings that could be read before, there is nothing to go back to: the window says so before the restore, and no undo is offered. When only the tags or marks were damaged, the undo leaves those as they are.

OmniGraft doesn't close for this while it works on several accounts, measures the storage, downloads a speech model, writes what you dictate or prepares an update. The buttons say what they wait for.

### The same settings on several PCs

**Settings > Backup and reset > Several PCs** keeps choices the same through a folder that a program of yours, such as OneDrive, Dropbox or Google Drive, keeps the same on your PCs. It is off at first. Choose the same folder on each PC. OmniGraft only reads and writes files there and sends nothing itself. Your cloud program does that, and its maker's rules hold for these files as for your others.

You choose which groups go along: colours, font and times, lists and menus, limits, and notifications. Two groups aren't ticked at first: what often differs between PCs, such as zoom, the mini window and keyboard shortcuts, and quiet hours with muted apps and sounds, as these also hold back warnings about agents. The first of these can also show or read more on another PC, such as an app that is hidden there or the mini window, or make it tell you less, as no limit is read of an app that is left out of the list, and one that is read less often is told later. The window shows what would change on this PC, whether you would be told less, and what goes into its file, before anything does. When a change from another PC in one of these two groups makes this one tell you less later, it says so.

These never go along, and are never taken from the folder, whatever a file there says: accounts and choices about one account, sign-ins, emails, conversations, programs, sound files, pictures, folders, screens and the places of windows, the proxy and staying offline, updates, hidden names and details, prices and budgets, the language, which warnings about agents you want and other choices about them, dictation, the history, the log, and shortcut keys that work in every program. A new choice of a later version stays out too until it was looked at for this.

- In the folder, OmniGraft makes one called `OmniGraft settings`. Each PC writes only its own file there, `pc-` with a made-up number, so two PCs never write the same one. The files are readable and have the choices, when each was made and the made-up numbers. Copies that a cloud program makes, such as “(conflict)”, are left alone.
- **Use a storage service…** does the same without a cloud program, with any service that speaks WebDAV, such as Nextcloud or ownCloud, or S3, such as Amazon, Cloudflare R2, Backblaze B2 or MinIO. It takes `https` only, asks the service before anything is saved, leaves the one you use now alone until you choose the new one, and makes the folder there if only that one is missing. S3 has no folders, and OmniGraft never makes a bucket. With S3 each request is signed with the secret access key (AWS Signature Version 4), and the secret itself is never sent. OmniGraft lists the folder every minute, fetches only the `pc-` files that changed, writes its own one and leaves everything else there alone. The password is encrypted for your Windows account and bound to this address and name, with S3 also to the region. Redirects aren't followed. **Remove** deletes this PC's file there and forgets the address.
- It looks there at the start, every minute, soon after a change, and with **Look now**. What comes counts at once, without a restart. While a dialog of OmniGraft is open, or something you typed in one of its windows isn't saved yet, also in one that is closed to the clock, what comes waits, and the page says so. What you changed here goes along meanwhile.
- What you change in OmniGraft, or with `omnigraft settings`, counts from that moment, also when OmniGraft ends right after or the folder can't be reached. Nothing else is taken for a change of yours. If the settings of this PC differ in another way, such as after somebody edited or lost `settings.json`, what your PCs share counts again. OmniGraft says so, and you can put back what was here, but not a sound or picture of your own, which you choose again.
- Changes of different choices on two PCs are both kept. When the same choice was changed on both, the later change counts, and the PC whose change didn't says so. Whatever OmniGraft tells you about this stays above the page until you dismiss it, also over a restart, and is in **Past notifications**. A change made after another one arrived always counts as the later one, whatever the clocks say. Only for changes made without knowing of each other does the clock decide.
- What comes is saved together with the note about it, or not at all. When that fails, everything stays as it was, and OmniGraft tries again every minute.
- **Changes from another PC** lists what came, and puts back what was here before. That is a change like any other, so the other PCs get it too. The list keeps each for 30 days on which OmniGraft ran, also when you turn this off, leave a group out or choose another folder. When a choice joins again and another value comes, the list has what was here just before that.
- A PC that joins takes what the folder has, and adds what you chose there and no other PC has. Its original choices replace nothing.
- A PC joins only when it can read the files of all the others. One that your cloud program hasn't brought yet is waited for. For one that stays damaged, or is from a newer OmniGraft, **Go on without what can’t be read** joins all the same. What you chose on this PC then takes the place of what was chosen there, if that file can be read again one day.
- Later, a file that isn't whole, too large or damaged is left out until it can be read. When the folder is missing, it isn't made: your changes are kept and go along once it is back. In a folder that can't be written to, changes of others still arrive.
- Everything in a file is checked before it is used or shown. One wrong value costs only itself. Texts can have 100 characters, names of limits 30, and none can have control signs or signs that turn the direction of text. Lists can have 300 lines. A choice of yours that is longer stays on this PC, and OmniGraft names it.
- A change with a time more than two days ahead of this PC's clock doesn't count until then, so a wrong clock or a made-up file can't hold a choice for ever. OmniGraft says so. Once the clock of that PC is right, its changes count from then. While the clock of a PC is before December 2026, it exchanges nothing.
- A value that only a newer OmniGraft knows stays in the file of that PC, and the choice here stays as it is.
- A reset, a restored backup and the undo of either are for this PC alone, so they turn this off there, and the other PCs keep theirs. OmniGraft says so before and after, and an undo doesn't turn it on again. While your settings couldn't be read, nothing is taken or sent. What you change in a list then, such as hiding a page, is added to the list you have, here and on the other PCs, and not to the original one.
- **Turn off** leaves the settings as they are, and offers to remove this PC's file from the folder. If you choose another folder instead, the file in the old one stays, and the window says so. A file also stays after a reset, so “1 other PC has a file there” can mean one where this is off by now. Erasing everything leaves the file in your cloud folder too, and says where it is: turn this off and remove it first.

It isn't in `omnigraft settings`, as it needs a folder and a look at what would change.

### Starting again

**Reset settings** shows each choice that goes back to its beginning. Accounts, subscriptions, prices, start options and short commands stay, and so do the terminal, the start with Windows and answering agents, which are not kept with the choices.

**Erase everything OmniGraft has stored** puts these into the Recycle Bin:

- the folders of the accounts you added, with their sign-ins and conversations, and folders left from removed accounts,
- what OmniGraft keeps for an imported account: the command's sign-in and conversations, and the account's own browser. The other tool's own folder stays,
- OmniGraft's own files, also kept, deleted and exported conversations, and the backups in its folder.

The accounts go first. Then its entries in the settings of Claude Code and Codex, the short commands and the start with Windows are taken out, and its own files go last. Nothing is deleted for good: counted tokens, past limits and start options go into the Recycle Bin with the other files. The apps' own default accounts, the folders of other tools, backups you saved elsewhere, links, and files in the folder that OmniGraft doesn't know all stay. That goes for its subfolders too: only files with names as OmniGraft gives them are taken from `history`, `exports` and the others, and the window counts the rest among what stays. So do desktop shortcuts you made and lines you copied into the settings of other programs, such as a status line: delete those yourself.

Before anything goes, OmniGraft looks at all of it, and refuses:

- while one of the accounts or one of their conversations is open, or when that can't be told,
- while a command line of Claude, Codex, Antigravity, Kimi or Grok runs as one of them. It is told by the folder that its variables lead to, which OmniGraft reads from running programs called `claude`, `codex`, `agy`, `kimi`, `grok`, `agent`, `gork`, `agent-host`, `node` or `bun`. Others have programs called `kimi`, `grok` or `agent` too, so [the file decides](#what-agents-left-running) for these. Nothing else in them is kept or shown. When one of them runs as administrator, Windows doesn't let OmniGraft look, so it is refused too. Commands inside Linux (WSL) aren't seen,
- when all of it together has no room in the Recycle Bin of its drive, beside what is in there. Windows would delete the oldest things in the bin for good. OmniGraft says how much is missing and never empties or enlarges the bin. It also refuses when Windows doesn't say how large the bin may be,
- when a folder or one of its own files couldn't go into the Recycle Bin, or is used by something else,
- when its entry in a settings file of Claude Code or Codex can't be taken out.

You see the accounts by name and have to type a word. An agent of Antigravity can have saved a project in the home folder of its account: such files are named with their number and size, so that you can copy them first. Meanwhile OmniGraft opens no account that you added, neither in its window nor by a shortcut or the `omnigraft` command. If OmniGraft can't delete its note about erasing afterwards, as another program holds it, its window opens accounts anyway. It reads no usage, waits for a check that is under way, and stops reading conversations and counting tokens. Each account leaves the window as it goes. One that an update of Claude closed opens again when erasing has stopped, if it is still in the list.

When `OMNIGRAFT_HOME` leads to a folder that you chose, another program can keep files with the same names in it. The window then names OmniGraft's own files there, so that you can look first.

Before and after each account OmniGraft looks whether everything that was in the bin is still there, and stops if not. Whether an account is in use is looked at again right before it goes. If a folder can't be moved, its account stays in the list with everything that belongs to it, and the message says what went before that and what stays. If a program even keeps the folder from getting its own name back, the account is missing from the list until you quit OmniGraft and open it again, which puts it back. If you added one with the same name meanwhile, it comes back as `work-2`, and OmniGraft says so. Its project folders and short command stay with it, but its start options have to be set again. OmniGraft can't undo an erase. Until the Recycle Bin is emptied, Windows can put the folders back. They are called `work.1` instead of `work` then, and a backup you restore finds them under both names.

If you quit OmniGraft or sign out of Windows meanwhile, the account in hand is finished and no other one follows. While OmniGraft only looks at everything once more before the first account, nothing is waited for and nothing is erased. An update of OmniGraft that you ask for meanwhile waits until erasing is over, and says so. After an erase that worked, OmniGraft starts again first and then offers the update anew. Each step is noted in `backups\erasing.json` before it is done. After a power cut, the next start puts the account in hand back in the list if its folder is still there. It says what went and what stays, and erases nothing more until you choose it again.

## Subscriptions

**Subscriptions** is a list you type in yourself: a name, a price, whether it is paid each month or
year, the next renewal or last day, and a note. Nothing in it is read from a service or checked with
one. From these dates it shows what is paid in each of the next 12 months. Choose a month to see what renews or ends in it. The totals
cover only plans that renew. Each currency has its own, because OmniGraft knows no exchange rates.

A plan that renews on the 31st does so on the last day of a shorter month, and on the 31st again after
that. If you choose an account for a plan, its line in the account list says "In your own list", so it
can't be mistaken for what ChatGPT says about until when a plan is paid. The two can differ. A plan
that has ended shows only on this page. Removing an account keeps the plan in the list, without
the account.

### Plans of Kimi and Grok

What the makers' public pages say, to help you fill in the list. OmniGraft doesn't use these prices anywhere, and they can have changed since.

| Kimi in mainland China | Each month | Each year |
|---|---|---|
| Go, without Kimi Code | ¥49 | ¥468 |
| Plus | ¥99 | ¥948 |
| Pro | ¥199 | ¥1,908 |
| Max | ¥699 | ¥6,708 |
| Ultra | ¥1,399 | ¥13,428 |

From [Kimi's help](https://www.kimi.com/en/help/membership/membership-pricing), which gives the prices as of 19 October 2026, for plans that renew by themselves. Read on 28 December 2026. Andante, Moderato, Allegretto and Allegro are older plans that go on for those who have them.

| Kimi outside mainland China (kimi.ai) | Each month | Each year |
|---|---|---|
| Plus | $19 | $180 |
| Pro | $39 | $372 |
| Max | $99 | $948 |
| Ultra | $199 | $1,908 |

From [the help of kimi.ai](https://www.kimi.ai/help/membership/membership-pricing), which gives the prices as of 19 October 2026. Read on 28 December 2026. Moderato, Allegretto, Allegro and Vivace are its older plans.

| Grok, as “The X Subscription” | Each month | Each year |
|---|---|---|
| Free | $0 | $0 |
| Plus | $8 | $80 |
| Premium | $30 | $300 |
| Super | $100 | $1,000 |
| Ultra | $200 | $2,000 |

From [xAI's documentation](https://docs.grok.com/x-subscription/pricing), read on 28 December 2026, without tax. Teams pay the monthly price of Premium, Super or Ultra for each seat. The older plans of SuperGrok, Grok Build and X Premium go on for those who have them, and aren't sold any more.

## Usage and cost

OmniGraft counts tokens from the records the tools already keep:

- **Claude:** `projects` in each account's `.claude` folder, and the records of the agents
  that the desktop app runs. A reply is saved several times, and is counted once. Tokens
  used by an advisor model are added, because the total beside them leaves them out.
- **ChatGPT:** `sessions` and `archived_sessions` in each account's Codex folder,
  compressed ones too.
- **Antigravity:** the texts under `brain`, in `.gemini` of each account's home folder, where they name the tokens. The
  folder of a chat comes from `conversation_summaries.db`. Many replies don't name their model and are listed as unknown, and OmniGraft has no
  prices for Gemini, so these tokens have no cost unless you type a price.
- **Kimi:** the files `wire.jsonl` under `sessions`, in `.kimi-code` or the account's folder. Kimi Code writes down each request that finished, also those that shorten
  a conversation, and each helper has a file of its own. A request that you stop or that fails isn't in it, so its tokens are missing here. Now and then the service names no number, and Kimi estimates it from the length of the text. Such requests are left out.
- **Grok:** the files `usage.json` under `sessions`, in `.grok` or the account's folder. Grok Build saves them since version 1.0.14, for each turn and model, so older
  sessions aren't in the counts. Nor is what shortening a conversation used, as Grok doesn't write that down. What helpers used is in the turns of the session that started them, so their own
  files are passed over. Grok writes the file only when a turn ends. If you stop a turn, its tokens come with the next turn that ends before you close Grok, and otherwise they are missing. The same goes
  for a helper that ends after the last turn. Where Grok itself marks a turn as too low, the sums with it end in `+`, and the budget and the comparison with your plans say "at least". Where Grok or Kimi was used and saved no counts at all,
  the line of a limit says that its tokens aren't recorded, and nothing is compared with a plan. A turn can have many requests, and the price of one depends on its size: OmniGraft gives each an equal share of the turn.

A session of Kimi or Grok that continues a copy of another begins with that one's counts, and they count once. Both formats were read in the makers' public source, Kimi Code 2.11.1 and Grok Build 1.0.45,
and tried only with made-up files.

The usual folders of Claude Code and Codex count as the default accounts, also when the desktop app isn't installed.

With **More > Other folders** you can add `.claude` and `.codex` folders that belong to no account here, such as
those of an old PC. They are counted like an account, also by `omnigraft tokens` and for the budget, but
are in no list of accounts, and nothing opens them or reads their limits. (To show limits, add the folder under **Settings > Accounts and files** instead.) Only their chats, and how long Claude Code keeps those, are read, never a sign-in.
OmniGraft takes only folders on this PC. A network drive or another path that begins with `\\` is
refused before anything is read. A folder inside Linux on Windows (WSL) works while that Linux runs, such as `\\wsl$\Ubuntu\home\me\.claude`.
Looking into it would start Linux, so OmniGraft first asks Windows with `wsl --list --running`, which starts nothing, and else shows the last counts.
Linux could still stop in the few seconds after that. At most four files in it are read at a time, and sessions open there aren't shown under **Agents**. A link is followed to the real folder first. A folder that is the same
as, inside or around one that is counted already is refused too, and is left out later if an account begins to use it.
If the folder has the same chats as an account, each shows what it holds, and a sum over both counts each reply once. If a folder can't be found, such as on a drive that isn't
connected, the window says so and its last counts stay. Removing it from the list deletes its counts and leaves the
folder as it is. If a folder and an account have the same name, `omnigraft tokens` with that name counts both, each on a line of its own.
The list is kept in `tokens.json`.

The first count reads everything, which can take a minute if there are many gigabytes. It uses the processor cores that
other programs leave free, up to twelve. It looks five times a second how many that is, and gives cores back when
your programs need more. On a busy PC it goes on with up to four.
After that only new records are read. Records are read when you open **Usage and cost** or choose
**Count new chats** there (F5), when a limit resets while it is open, when you run `omnigraft tokens` and, only if you
type a budget, in the background as told below. The counts are kept in `tokens` in OmniGraft's
folder, so they stay when a tool deletes its old chats. They hold times, model names,
project folders, numbers and, for Claude, whether the app or Claude Code made a reply. **More > Start over** forgets them and counts again, and removing an
account removes its counts.

Claude Code deletes chats that were not used for 30 days, or for as long as
`cleanupPeriodDays` in its settings says. Chats deleted before OmniGraft counted them are
missing, so the window compares two periods only when it knows that both are complete. When the
chosen period begins earlier than that, the window says from which day chats may be missing.

**More > Erase and stop counting** asks first, then deletes all counts in `tokens`, also those of
accounts you removed. A count that is running stops. If a file can't be deleted, or OmniGraft is closed before
it is done, the window deletes the rest when you next open it, or says what is left. Nothing is counted after that, by the window, in the background or by
`omnigraft tokens`, until you choose **Turn on counting** in the window. Then the chats that are still on this PC
are counted again. Those that Claude Code deleted meanwhile are gone from the totals for good. The chats
themselves are never touched, and your prices, currency, budget and list of folders stay.

Each account and each chat shows what it holds. A conversation that you copied to another account, or that also lies in a folder you added, has the same replies twice. Every sum over
several accounts counts such a reply once: the total, the columns, models and projects, the calendar, the shared picture, the budget with its warning, and the same sums of `omnigraft tokens`. Where accounts or chats then
add up to more than the total, a line below them says so. The exported file lists every reply of every account, so a copied one is in it twice. For this, nothing is counted again: the marks of the replies are saved already.

Your own dates include both the first and the last day, and are compared with as many days
before them. Days still to come don't count.

**Filter** in **Overview** narrows all figures, the calendar and the exported file to the models and projects
you tick. The lists hold everything the chosen accounts ever used, and what another account
used leaves the filter when you change the account. A filter is not saved, so
the window always opens with everything. In the command, `--model` takes a name as `--by-model`
shows it, and `--project` takes a folder's name or full path. A folder's name counts every folder
of that name.

**When limits reset and plans renew**, in the tab **Limits**, has a line for each account with its coming resets and the renewals from **Subscriptions**, for 24 hours, 7 days or 30 days, or a list by day with the same dates.
The filters of the tab don't change it. While counting is off, it stands on the page itself. It asks no service: a reset is the time that the service gave at the last reading. Only the next one of a limit is shown,
because a limit of a few hours begins again when the account is next used, and the one after a weekly reset isn't known before that either. A sign that is empty inside comes from an older reading, and its text says from when.
Accounts without a known reset are named below with the reason, which `omnigraft resets` gives in the same words. Grok writes its figures down only while you use it, so its date is as of its last use before OmniGraft looked, and after its reset the account has none until you use it again and OmniGraft looks again. After somebody else signed in, the reason says that the last reading is of another sign-in. A sign-in of Grok without an email address never has one. Limits you hid, and apps you hid, are left out.

**Save as calendar file…** writes the same dates, and the renewals of the next 12 months, to an `.ics` file where you choose. Resets have their exact time in UTC, so your calendar shows them right in every time zone and in summer time. Renewals last the whole day.
Names are as they are shown at that moment, so with names hidden the file says "Claude 2" too. Each entry has a mark that stays the same in every later file. A calendar that follows the standard then changes the entry and adds no second one. Some calendars may not follow it.
The mark is made with a random number from `settings.json` and says nothing about the account. The file isn't updated by itself, and nothing is sent anywhere.

**What was used since each limit last reset**, in the tab **Limits**, counts from the start of each limit's current window, whatever
period is chosen, and follows the chosen account and filter. The start is the reset time the service
last reported, less the length of the window. A limit is left out when either is unknown, when its
reset has passed and it was not read again, when you hid it, or when it covers only one kind of work.
Opening **Usage and cost** never reads a limit. If a limit has reset since the last count, new
records are counted by themselves while it is open. The bar of each limit shows what is left, or used, as OmniGraft last read it, and says "as of" with the time when that is old.
For Grok that is when you last used it there, while its tokens are counted up to now. Once its reset has passed, it has no line until you use Grok again. It says
"Not known" where that window was never read. The tokens are not turned into a share of the
limit: the limit also counts use on other devices and in the apps, and Claude Code inside an extra
Claude window may be counted under Default. They can also be another person's: the chat records don't
say who was signed in, so everyone who used the account on this PC since then is counted. A Claude
limit can be read with the app's sign-in, while most of the tokens are Claude Code's, which may be
signed in as somebody else.

**A closer look at one limit**, the card below them, stays empty until you choose a limit in it. `omnigraft limits`
gives the same in a terminal, and with `--json` for other programs. Both go only by what was read and counted already,
and ask no service. The card has three parts:

- **What used it since the last reset**: the projects or chats with the largest shares, by the estimated API price, or by tokens if a
  model has no known price. They are shares of what was counted on this PC, never of the limit. The filter doesn't count here. Entries
  that share the limit for certain are counted together, and a conversation that was copied to another account counts once. What was used while somebody else was surely signed in is left out, with
  its number of tokens. What can be of somebody else is counted, and a line says so. Chats of another entry or an added folder that may have used the limit too aren't counted, and a line says that. If the app itself marked a count as too low, it has a "+", and
  `isAtLeast` in the JSON. If an app was used but saved no counts, that is said in place of a zero.
- **What one percent buys**: how many tokens were counted here for each percent that the limit fell, and what they cost by list price.
  Each window gives one figure, if at least 10% was used in it while OmniGraft ran. The one shown is the middle one, and the range leaves out
  the lowest and the highest tenth. It takes 5 such windows. A window in which the limit fell while nothing was counted here
  is left out. Use elsewhere at the same time as here can't be noticed, and makes the figure too low. There is no estimate when that
  happened often, when the windows differ too much, when the limit is for some models only, when the app doesn't save all counts, or when it can't be told
  whose the readings or the tokens are. Time in which another limit of the account was used up isn't measured, because extra usage or credits may have paid then.
- It says that one percent seems to buy more or less than before only when every window since then lies on one side
  of the up to 12 before, the middle differs by about 30% or more, chance would hardly do that, and the mix of models was alike. The service or your plan can have changed, but steady
  use elsewhere would look the same, so it is never said for certain. A small or slow change isn't noticed.
  Beside it stand the figures it goes by: what one percent cost by list price in the middle window before and since then, and how many windows were compared. Your plan is named as a possible cause unless every reading compared names the same one. For Claude it always is, as the plan is only what the sign-in on this PC says, and that can be older than a new plan.
- **How full earlier windows were**: a column for each of the latest 30 windows in the limit history, which goes back 90 days. If the last
  reading was long before the reset, the window may have been fuller, and it says "at least". Windows that ended early or had no use are left out. While
  the limit history is turned off, nothing is added, so that after 90 days there is nothing to look back at.
  Below the columns stands how many resets **came before their time**, with when the last one was seen, how much was left before it and when it was due. OmniGraft calls it that only when at least 10% came back, to 90% or more, at least an hour before the reset was due,
  when a new window began, and when the reading before and the one after agree, as a service can send one odd answer. More left until the same time as before doesn't count, and neither does a spending limit, as somebody may only have raised it. All readings must be of the same person and sign-in and name the same plan, so nothing is found in readings from before 0.7.42 or of Antigravity, which don't name the plan, or in those of Claude Code's sign-in.
  Claude's plan is only what the sign-in on this PC says, so the line adds that a new plan would look the same. When ChatGPT's number of saved resets went down, you used one or it ran out, and it doesn't count.
  Where that number isn't known, the line says that using a saved reset would look the same. No list of resets is fetched from anywhere.

Whose the tokens and readings are is settled by one rule for the window and the command. Each saved reading has a mark of who was signed in. For
ChatGPT and the others, the time up to 3 hours after a reading was that person's, and so was the time between two readings of one person that lie at most 3 hours
apart. Before the first reading, between two people and in longer gaps, nobody knows.
Other entries of the app are looked at in the same way, also those whose checks are off or that have changed hands. What was used there while the same account was surely signed in counts too,
and what nobody knows gives no estimate for that time. If somebody else was signed in there both before and after a longer gap, the time between counts as theirs. The same goes for the time after the last
reading while somebody else is still signed in. An email address alone doesn't say that two entries have the same limit. An entry whose limits were never read counts as
somebody else's when it is signed in as somebody else, or with an API key, which has no limits. In a folder you added, nobody knows who was signed in.

A copied conversation has the same replies at both entries, and nothing says where they were made. So each reply counts once, and when the two entries belong to different people it isn't known whose it is.
If a folder you added has the same replies as an account, the account's count.

A Claude reading has such a mark only when it was read with the app's sign-in. Whose the tokens are is settled chat by chat. Each Claude window lists the chats of its Code tab and its agents in its own data
folder, in `claude-code-sessions` and `local-agent-mode-sessions`, inside a folder for each account and organisation. OmniGraft reads these lists for
every Claude entry, also for one that is paused or signed out, and takes only the chat's ID, whose folder it is in, and whether it was taken over from elsewhere. The chat's record says for each reply whether the app or Claude Code
made it. What the lists settle doesn't depend on who is signed in now, or on where the record lies:

| The reply | Whose it is |
|---|---|
| Made in the app, and all lists that have the chat are of the sign-in the limit was read with | This one's, also when the record lies in another entry's folder, as those of an extra window's Code tab do |
| Made in the app, and listed only for another sign-in | Somebody else's. It is left out |
| Listed for several sign-ins, taken over from elsewhere, or in a folder that names no account | Not known |
| Made in the app, and in no list, such as after the chat was deleted or its entry removed | Not known |
| Any, while a folder of these lists can't be read, or a file in it that was never read before is held by another program | Not known |
| Made by Claude Code, or the record doesn't say where | Not known. Its sign-in names nobody, and nothing says who was signed in then |
| Counted by an OmniGraft before 0.7.42, when the record is gone | Not known. Records that are still there are read once more |

What isn't known is counted when it lies in the entry's own folder, with a line that says so. An estimate leaves out the time between two readings in which such a reply was made at any Claude entry, as it may have used this limit too. So it needs enough windows without them.
If two people used the same chat, and one of them deleted it in the app or their entry was removed, nothing is left that says so. It then counts as the other one's.
Limits read with Claude Code's sign-in never have an estimate, and their earlier windows may be of more than one person.

If your plan changed, the estimate goes only by the windows since then. OmniGraft notes the plan with each reading from 0.7.42 on, so an earlier change isn't noticed.
Earlier windows are shown for every plan.

After its reset, a chosen limit stays chosen. What used it comes back with the next reading, and the rest stays, also when no other limit runs or the service can't be asked.

If the folder of an entry can't be found, such as in a Linux that doesn't run, there is no estimate until it is back, because what was used there since the last count is missing. An added folder that can't be found
is used as it was counted last. If it was still in use then, only the time until that count is measured. One in use, whose older chats may have been deleted before they were first counted, takes the windows before that time away. A folder that wasn't used since then takes none. `omnigraft limits` returns 1 when something of every account asked for couldn't be read.

**Your use compared with your plans**, in the tab **Plans and budget**, sets the estimated API price of each account's last 30 days beside what its
plan costs a month. The price is the one you typed under **Subscriptions**, for a plan with that account
chosen and that has not ended. A yearly price is divided by 12, and several plans of one account
are added up. The card follows the chosen account, but not the period or the filter, because a plan is paid by the month and
for every model. Different currencies are never added up: a plan is compared only if its price is in US dollars or
in the currency you show costs in, at the rate you typed. It says "at least" when a model has no known
price, chats may be missing or Grok marked a count as too low. Every account is given in percent of its plan price, with a bar on the same scale. The mark is the price itself, as the line above the bars says, and a bar beyond 300% ends in an arrow. Use on other devices and in the apps' own chats is not counted.

**Budget for this month**, in the same tab, is one amount for all accounts, models and projects, from the 1st of the calendar month by
your PC's clock. It is off until you type an amount, and an empty box takes it away. The estimated API price is
compared with it, which is not a bill, and reaching it stops nothing. With **Tell me when the budget is
reached** ticked, as it is at first, OmniGraft counts new chats in the background about once an hour while it runs. This
reads only the chat records on this PC, never a limit. You are told once a month, and once more if you change
the amount. After that it doesn't count in the background again until the next month. Without a budget, or with the
box not ticked, nothing is counted in the background. The amount is in the currency you show costs in. If you
change the currency later, a budget in the old one is still compared if that was US dollars. Otherwise there is
no rate for it, so type it again. It is kept in `tokens.json`.

The calendar in the tab **Activity** shows the 53 weeks up to today, whatever period is chosen, and follows the chosen
account and filter. A streak is days in a row with at least one reply, by your PC's clock, and it still counts
as going on until a day has passed without any. The four strengths of colour are quarters of the
days with use, by price or by tokens. If chats may be missing from part of the year, the window
says from when it is complete. All of it is worked out from the counts above, so nothing more is
read or saved.

**More > Make a picture** draws the period on screen, or a calendar year, as a picture of 1200 by 675
in the light or dark look in use. It follows the chosen account and filter, and says so without
naming them. The price is left out unless you tick it, and model names and badges can be left out
too. Only models of the built-in price list are named, because another name could hold an account
number or a path; those are counted under "others". The badges come from the same counts and are not
kept: 1, 10 or 100 million or 1 billion tokens, 7, 30 or 100 days in a row, 100 active days, at least
90% reused from cache, and 5 or more models. If chats may be missing or some
records couldn't be read, the picture says so.
OmniGraft keeps no copy: it goes only to the file you choose or to the clipboard.

Under **Chats**, **Overview** can open a chat and list its replies with the time, model and
tokens of each. A chat is named by its project and time, because its text is never kept.
Its agents' replies are included, and what an advisor model used has a line of its own.
Older versions of Codex saved only a running total, so one line there can stand for several
replies.

A Git worktree in `.claude\worktrees` counts towards its project.

The cost uses the public API list prices, which are part of OmniGraft and carry their
date. It includes the higher prices for long prompts and fast mode. A model that isn't in
the list gets no price, and the total then ends in `+`. Kimi Code has names such as `kimi-for-coding` that stand for another model
from time to time, and they get none either.

With **More > Prices and currency** you can type your own price for a model, or say that a name costs the
same as a model in the list. OmniGraft never guesses this from a similar name. An own price comes
before the list, and the rules for long prompts and fast mode stay those of the list. A date or
`[1m]` at the end of a model's name makes no difference. Changes are kept in `tokens.json`, and
the window, the exported file and `omnigraft tokens` all use them. If that file can't be read, it is never
replaced: the window says so, uses list prices in US dollars and counts nothing new, and the command stops.

Costs can be shown in another currency, in the window and in the table of `omnigraft tokens`. You type
what 1 US dollar is in it, and OmniGraft never looks up a rate. The same rate is used for all
days, also for past ones. Everything is still worked out in US dollars, and prices are typed in
them. The exported file, `--csv` and `--json` stay in US dollars too, as `cost_usd` and `costUsd` say.

The exported file and `--csv` have a line for each reply. The column `is_at_least` says `yes` where the app itself marked the count as too low, so that
what it really used is at least that. `--json` says the same of a sum as `isAtLeast`. The last columns, `helper`, `branch`, `pull_request`, `tools` and `seconds`, have what the record says about the reply, and are empty where it says nothing.

### Speed and savings

**Usage and cost > More > Speed and savings…** goes by the period, accounts, models and projects that are chosen on the page. Everything is worked out on this PC from the counted records. No model is asked, and nothing about the quality of answers is said.

- **Speed** is the time from your message, or from the result of a tool, to the end of the reply, so it includes the wait until it began. It is that of the reply in the middle, of at least 20. Claude Code records the times it needs. Codex does in newer versions, which write a record of each reply, and older ones don't. Antigravity, Kimi and Grok aren't timed.
- **Where it went:** helpers, Git branches, pull requests and tools. Claude Code records all four, Codex helpers, tools and the branch at the start of a conversation. What a record doesn't say stands as **Not recorded**. Claude Code notes a pull request when it is opened or updated: what a conversation used since the one before counts for it, and what comes after the last one counts for the last one. A reply that used several tools is shared equally between them, and all tools of a connected server are one line.
- **What could cost less** compares list prices, or your own, for the same tokens: fast mode, the model of helpers, the model you use most, text that Claude stored again after a break of more than 5 minutes, and replies with more than 200,000 tokens before them. Only what makes up at least 5 % of the price is shown. **Settings…** opens **Settings and permissions…** of the account with most of it, where nothing changes until you save.
- For this, OmniGraft keeps with each count the name of the helper, branch and tools and the time it took, but none of the text. The first count after the update to 0.10 reads the records of Claude and Codex once more. Counts of conversations that are gone stay, without these details.

### Your own hours

Under **Usage and cost > Plans and budget** you can set hours for a day and a week. OmniGraft tells you once when they are used up, and stops nothing. The hours are the time between replies of all accounts together, without breaks of more than 15 minutes, so two accounts at once count once. While hours are set and not used up, new chats are counted every 15 minutes. The week begins on the day that Windows is set to. They are kept in `tokens.json`.

### Own figures of an account

**Own figures…** under **Limits** in the details of an account has two things that the app itself doesn't tell. They are shown in those details only: not in the icon, the panel, notifications, on a phone or to an assistant.

- **A limit you guess**, for an account that shows none: a number of tokens in the last 5 hours, 24 hours, 7 days or 30 days. OmniGraft compares it with the tokens it counted on this PC and always calls it a guess.
- **A command of your own** whose figures stand with the limits. It runs through `cmd` without a window every 10 minutes while OmniGraft runs, with your rights. After 10 seconds it is ended with all it started. Up to 4 lines such as `Credits: 42 %` are shown, and everything else it prints is passed over and not kept.

Before a command is saved, OmniGraft shows it and asks. The permission counts for exactly this command, account, Windows user and PC. `own-figures.json` is in no backup, sync or link, and if it is copied to another PC, or changed by hand, the command doesn't run until you save it there yourself.

### Monitoring systems

**Usage and cost > More > Monitoring systems…** writes `omnigraft.prom` into a folder you choose every 10 minutes while OmniGraft runs, in the text format of Prometheus, as its textfile collector reads it. It is off until you choose a folder. Leave the folder empty and save to turn it off, which deletes the file too, and so does erasing everything. A file of this name that isn't from OmniGraft is never replaced.

It has what is left of each limit from 0 to 1, when it resets and when it was read, and the tokens and estimated cost of 30 days, with the app, the name of the account and of the limit. It has no email address, folder, conversation or name of the PC. `omnigraft metrics` prints the same.

### Your other computers

**Usage and cost > More > Other computers…** adds up the last 30 days of all your computers and shows their limits. Tokens add up, and limits don't, as they belong to the account wherever you use it.

- **A shared folder**, such as in OneDrive or on a network drive: each computer writes its own file `omnigraft-usage-<name of the PC>.json` there every 10 minutes while OmniGraft runs, and reads those of the others. It holds the names of accounts, plans, limits, token counts and costs.
- **ssh:** OmniGraft runs `omnigraft pc --json` on the computers you name, with Windows' own `ssh`. It has to work without a password. Nothing is asked while you are offline by choice.
- `omnigraft pc --others` shows the same in a terminal.

### On your phone

**Usage and cost > More > On your phone…** shows the limits in the browser of a phone, tablet or other computer in the same network. It is off until you accept its warning.

- **Add a device** by pointing its camera at the code, or with the link below it. The link adds one device and works for ten minutes. The list below shows each device and removes it.
- The page shows names of accounts, plans and limits as OmniGraft last read them, and renews itself every minute. It can change nothing and causes no reading.
- It works while OmniGraft runs, on port 41830. Windows can ask whether to allow this in private networks. Other networks get no answer.
- The page isn't encrypted, so use it only at home.

## Conversations

**Conversations** lists past conversations from the records the tools already keep:

- **Claude:** `projects` in each account's `.claude` folder, and the records of the agents that the desktop app runs, in
  the account's data folder. Titles you see in the Claude app come from its own list there. In a project of the app, it puts text of its own around what you wrote, such as `<wake …>`. Your words are the prompt and the title, and the rest is a note
  named **Added by the app**. So is the sentence with which the app goes on after a limit has reset.
- **ChatGPT:** `sessions` and `archived_sessions` in each account's Codex folder, compressed ones too. Titles come from Codex's
  database `state_5.sqlite` and its file `session_index.jsonl`. Codex can import Claude chats. A copy is left out of the list and counted above it
  as long as the original is still there and the copy wasn't continued in Codex.
- **Antigravity:** `conversation_summaries.db` and the texts under `brain`, in `.gemini` of each account's home folder.
- **Kimi:** `sessions` in each account's `.kimi-code` folder. Each session has its title, folder and times in `state.json` and what was said in `agents\main\wire.jsonl`.
- **Grok:** `sessions` in each account's `.grok` folder, with `summary.json` and `updates.jsonl` for each session. Sessions that Grok hides itself aren't listed.

What is known of the last two comes from the public source of Kimi Code 2.11.1 and Grok Build 1.0.45. Newer versions of Grok say in their documentation that they save and continue sessions, but not in which files. If they changed
them, such a session is missing here or counted as one that couldn't be read. OmniGraft can delete, restore and continue their conversations, and copy those of Kimi to another account. It can't take them to another PC.
Both apps put texts of their own into what a person sent. Only what was typed stands there as a prompt, in the title, in a search and in a saved copy too. Of Kimi, the text of a skill, what a hook added and notes about files are left out. Of Grok,
such a text is a note named **Added by the app**: the text of a skill, a reminder, a scheduled task, or news of a background task. Grok doesn't mark what another agent sent while it was working, so that still looks like a prompt.
A session that is archived in Kimi says so in the list. Whether Kimi continues one isn't known, and it says so itself in the terminal if not.

Folders added under **Usage and cost > More > Other folders** are included. Helper agents that a conversation started aren’t in the list, but open from that conversation.
Their records can be far larger than the conversations, so a search reads them only when you press **Search helper agents too**. That works for those of Claude.

Every file is opened only for reading, so a tool can go on writing to it. For the list, it reads only as much of a
file as it needs for the title, folder and times: usually the beginning and end of a Claude chat, or all of a small one, and at
most the beginning of the others. Databases are read without locking or changing them. A search reads the files themselves each time, on several threads, because OmniGraft
keeps no index. All words must be in the same step, in any order. Words in quotes must stand together. A changed file is found by its path too.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/reader-dark.png">
  <img src="images/reader-light.png" width="600" alt="An example conversation, with a prompt, a picture, a reply and a command with its result">
</picture>

Each conversation opens in a window of its own. All of its text is shown as plain text: nothing in it can become a link, load
anything or run. Pictures are shown only if they are saved in the conversation. **Copy steps** puts the chosen steps on the Windows clipboard.

All five tools can start **helper agents**, and keep a record of each one’s work. The step that started one has a button to read it, and
**Helper agents** at the top lists all of a conversation, with the model and tokens of each. Claude’s are in the folder `subagents` beside the conversation,
also those of a workflow. Codex’s are among its other records, and are found by the step that started them. Codex saves the task it gave a helper agent encrypted, so only its work can be shown.
The tokens are counted while the list is open and aren’t saved. Those of a helper agent of Grok are in its own session, since version 1.0.14 of Grok, and what it took over from another session isn't in them. A helper agent can’t be continued or linked to by itself. Those of Antigravity
are the conversations that its list names as part of another one. The list doesn’t say which step started them, so they only show under **Helper agents**.
Kimi keeps those of a session beside it under `agents`, and Grok keeps each as a session of its own. Both note in the conversation when one was started, and that note has the button.

**Files** at the top lists what the conversation **wrote or changed**, once each and by folder, with the time and what became of it: not changed since, changed since, or not there. A conversation without any has no such button.

- It has what the record names as a change that was done. A change that failed, was refused or was never answered isn't in it, and neither is a file that the conversation only read or deleted again. A file that was made or changed by a command in a terminal can be missing. Those of helper agents are in their own conversations. What the tool of an MCP server wrote isn’t listed, as that can be anywhere. When an earlier part wasn’t found or a part was too large to read, the list says that files can be missing. An export from claude.ai or chatgpt.com names no files on your PC.
- **Open** opens the file in its own program, which decides what it loads. That is only for texts, pictures, PDF and Office files without macros (`.txt`, `.md`, `.log`, `.csv`, `.tsv`, `.json`, `.yaml`, `.toml`, `.png`, `.jpg`, `.gif`, `.bmp`, `.webp`, `.tif`, `.pdf`, `.docx`, `.xlsx`, `.pptx`). Everything else, such as programs, scripts, shortcuts, web pages and program code, is only shown in its folder with **Show in folder**.
- Paths are looked for on this PC, also for a conversation from another one. Its files are then usually not there.
- A record can name any path. One that isn't complete or has something odd in it, such as the name of a device or hidden signs, is listed and otherwise left alone. For a file on another computer, or behind a link that leads to one, nothing is asked of that computer until you choose a button and agree, as Windows may sign in there with your name. A Linux that isn’t running isn’t started.
- Each link on the way is read before anything goes through it. One that can’t be read, is of a kind that OmniGraft doesn’t know, or is a symbolic link on another computer or in Linux counts as not known, and the file behind it is neither looked at nor opened. Files in OneDrive aren’t links.
- Two signs that nobody sees, the joiners of some languages and emoji, can be in the name of a file or folder and stay there. In the name of another computer they make the path unusable.
- The files are looked at while the list is open, and nothing is saved. “Changed since” goes by the time of the file, so an older copy that was put back can count as unchanged.

When Claude Code shortens a conversation it can go on in a **new file**. The reader finds the file before it by the line both have, in the same project, and shows its part first.
If that file is gone, it says so. A search over all conversations finds such a part under its own conversation. Workflow agents of an earlier part are only listed there too. Under **Shares a part with** are other
conversations of the account that hold the same first message, such as after a split. The records don’t say which came first, and all of them stay in the list. A prompt that was edited or repeated is shown
where it was sent, with a button to the earlier version. **Version** then shows one version alone: the latest,
or what was there before a prompt was sent again or taken back. For ChatGPT, the records from before a conversation was taken back are named too, and can be read. The records of Antigravity
don’t tell versions apart, and name no other conversations. Kimi and Grok note when something was taken back, and **Version** shows it where the note can be matched to a prompt.

Under the title stands how much of the model’s **working memory** the conversation takes, about how much of it was there at the start or right after the last shortening,
how much the model wrote and how much came in since, and when it was last shortened. This comes from the token counts of each reply, not from the length of the
texts. If a conversation shrank without its record saying why, only the size is shown. Codex records how much fits. Claude Code doesn’t, so OmniGraft uses the usual sizes of its models,
and can’t see if you made it smaller. For models it doesn’t know, and for Antigravity, Kimi and Grok, it doesn’t say how much fits. Grok notes only the size.

**Save as** writes a file where you choose: a web page or text of the conversation, or a picture of the chosen steps. Untick
a kind of step under **Show** to leave it out. Page and text hold the whole text of all other steps, also what is folded in the window. They start
with the title, account name, folder and dates, and say what was left out. The web page is one file that loads nothing and runs nothing. Text has no pictures. A conversation can hold passwords or keys, so look through a file before you share it.

**Copy other** copies a link to the conversation or to the chosen step, its ID, or the path of its file. A link looks like
`omnigraft://claude/<id>` and holds only the app, the ID and where the step is: no text, account or path. It opens the conversation in
OmniGraft on a PC that has it. Links can come from anywhere, so one only ever shows a conversation. It can't run, change or send anything, and
OmniGraft refuses everything that isn't exactly in this form.

Windows opens these links with the installed OmniGraft while **Settings > Conversations > Show conversations** is on. The entry is
`HKEY_CURRENT_USER\Software\Classes\omnigraft`, and it is removed when you turn that off or uninstall OmniGraft. An unpacked copy doesn't add it. There,
use `omnigraft chat <link>` or `omnigraft chat <app> <id>`. If OmniGraft is open already, the link is handed to it through a
pipe that only programs of your Windows user can use.

**Resume in a terminal** starts the tool's own command as the account whose folder holds the conversation. From then on, the tool
writes to the conversation and uses that account's limits. **Copy command** gives you the same for PowerShell:

| Tool | Command |
|---|---|
| Claude | `omnigraft run claude <name> -- --resume <id>` |
| ChatGPT | `omnigraft run chatgpt <name> -- resume <id>` |
| Antigravity | `omnigraft run antigravity <name> -- --conversation <id>` |
| Kimi | `omnigraft run kimi <name> -- --session <id>` |
| Grok | `omnigraft run grok <name> -- --resume <id>` |

- The terminal opens in the conversation's folder. If an agent worked in its own copy of a project and that copy is gone, a Claude
  chat goes on in the project itself. If there is no folder left, or it is on another PC, the button is off and the window says why.
- Two Claude apps can list the same conversations. Before OmniGraft opens one while the other is open, it asks each time, also from a
  shortcut. `omnigraft open` only says it. OmniGraft sees which conversations an app lists, not which one is on its screen.
- **Resume as a copy** begins a new conversation with what was said so far, so it is safe while the conversation is open elsewhere. Kimi is the exception: it makes a copy only when the conversation is closed everywhere, and says so in the terminal.
  It starts `claude --resume <path> --fork-session`, `codex fork <id>` or `grok --resume <id> --fork-session`, for which the command is
  `omnigraft resume <app> <name> <id> --copy`. For Kimi, that runs `kimi fork <id>`, which makes the copy and says its ID, and then opens it with `kimi --session`. Antigravity's command can't do it. The copy is an ordinary conversation of the
  same account, with an ID of its own.
- **Resume in another folder…** opens the terminal in a folder you choose, for Claude and ChatGPT. Antigravity's command can't do that, Kimi refuses a session of another folder, and Grok isn't known to take one. For Kimi and Grok, `omnigraft resume` says which folder the conversation belongs to when it is typed in another one, or that no folder is recorded. For Antigravity it starts in the folder you are in.
  Claude Code finds a conversation by its ID only in the folder it is kept under. For any other folder, the command is
  `omnigraft resume claude <name> <id>`, which looks up the record and hands its path to Claude Code. The record stays with
  its old project. To move it, type `/cd` and the folder in Claude Code. Codex may ask which folder to use.
- It is off too for archived ChatGPT chats, the Claude app's own agents, added folders and accounts that only show limits.
- **Resume in a terminal** asks first if the conversation may still be open, and **Copy command** warns you, because parts of it can be lost when two programs write to it. Claude Code
  says which conversations are open, in `sessions` in the folder of the account it runs as, so OmniGraft looks there in every account. For ChatGPT and Antigravity, OmniGraft asks while that account's
  app is open. For all but Claude, it asks for five minutes after a change, and after you resumed the conversation from here.
- If another account's Claude app lists the conversation, the window says so, because the limits of the account that holds it are used.
  **Resume as** beside it goes on as the account that lists it, with its limits. The command is
  `omnigraft resume claude <holder> <id> --as <name>`. Claude Code then runs in that account's folder and gets the path of the record,
  so it adds to the record where it is: the tokens still count for the account that holds it. Claude Code may keep what it needs to
  rewind files in the other account's folder, where OmniGraft doesn't look when it copies or deletes the conversation.

### Continue in another app

**Continue in another app…** hands a conversation to an account of another app, such as from Grok to Claude, where it begins as a new one. The old one stays as it is.
Conversations from an opened export can be handed over too, to any app. The work of a helper agent can't.

- **What goes along**: your prompts and the replies, of the latest version, with their times. Commands you typed, such as `/feature …`, count as prompts. The conversation is read
  again when you open the window, which shows the text that is written, up to its first 200,000 characters. For a long
  conversation you can take only the last 20 or 5 prompts with what followed.
- **What is lost**: commands with their results, file changes, pictures, thinking, notes of the app and other versions. The window counts them. Open tasks, tools, permissions and what the app
  remembers don't go along either. The files of the project are there as they are now.
- **How long it is**: a rough number of tokens, one for every four bytes. They count toward the limits of the other account. Over 100,000 there is a warning.
- **Save and open a terminal** then does three things, one after the other. If one fails, OmniGraft stops, says what is done already, and you can try again.
  1. It saves the record as `.handed-over\<app>-<date>-<random>.md` in the folder of the project. The name says nothing about the conversation. A `.gitignore` in that folder keeps
     it out of your commits. A folder of that name that isn't from OmniGraft, or that is a link, is left alone, and nothing is written when the folder of the project leads to another PC.
  2. It copies a first message of one line, which asks the other app to read the record, say where the work stood, and wait.
  3. It opens a terminal of the account in that folder, as **Open terminal as this account** does. The command line has no word of the conversation in it.
- **You send it.** Paste the message and press Enter. Until then the other app gets nothing, and no limits are used. But if a program such as OneDrive or Dropbox keeps the folder of the project the same
  elsewhere, it copies the record there as soon as it is saved. OmniGraft can't tell, so the window says it each time.
- A conversation can repeat what web pages and other people wrote. So the record says that it is no list of orders, and each of its lines begins with `>`, so that nothing in it can pass
  for words of OmniGraft. Signs that nobody sees are left out, but for single ones that emojis and some languages need. If the account starts with options that can let it work without asking, the window warns you. This lowers the risk that an agent follows such words, and can't rule it out.
- The record can hold passwords, keys and private things, so look through it first. The window says how many keys and passwords of known kinds it found in what goes along, without those
  you marked as harmless. Finding none is no proof. The record stays in the project until you delete it, also when you remove the account. If you then choose to hand over less, or in another
  folder, a new record is made, and the window says where the earlier one still is.
- OmniGraft never writes into the conversations of another app, as their formats can change with any version. Whether each app reads a file that Git leaves out wasn't tried. If one doesn't,
  open the file and paste its text.

Reading and searching save nothing from a conversation, except a file you ask for with **Save as**, copies you ask for with **Keep a copy** and the record you hand to another app. `settings.json` keeps only how the list is grouped and whether **Settings > Conversations > Show conversations** is on.
When it is off, **Conversations** and **Agents** are gone from the menu and open conversations close.

### Keys and passwords left in conversations

**Look for keys and passwords…** above the list, and `omnigraft secrets`, look through your conversations for secrets that were pasted
or printed there. It happens only when you ask, and only on this PC: nothing is sent, and no key is tried out with a service, so OmniGraft can't
say whether one still works. It covers the conversations of every account, also in added folders, opened exports and kept copies, but not deleted
conversations. With each it reads its helper agents, what a ChatGPT conversation had before it was taken back, and what is saved with it but not shown: attached files, texts that hooks and skills added, what was there before it was shortened, and
long output that the app keeps in files of its own. For Kimi and Grok that is all text in the folder of the session, such as the output of each command, plans, and the files that Grok keeps to undo a change. A reply that Grok saved in pieces is read as one. Such a find opens at the nearest step before it. **Stop** ends it, and what was found until then stays, without the titles of conversations that weren't read whole.

All files in the folders where the apps keep conversations are read, also of an account whose list is empty, of sessions that Kimi or Grok don't list, and those that belong to no conversation, such as Claude's notes about a project.
**Show file** then shows such a file in its folder. Text is found in any file, also in UTF-16 and between empty bytes.

"Nothing found" is only said together with what wasn't read. The result counts each file that couldn't be read to the end, each folder that couldn't be opened, each conversation whose record is missing or damaged, and each link that leads out of these folders, as OmniGraft never follows one.
It names accounts whose folder isn't there now. A damaged line in a conversation is searched as plain text, and the conversation still counts as not read to the end. The same goes for what is behind the first 64 MB of a file beside a conversation.
Not read, and not counted: pictures, sound, films, PDFs and archives, which are known by their beginning, pictures inside a conversation, and what is kept outside these folders: files that a conversation merely names, output of Kimi outside its session, and conversations that Antigravity keeps only encrypted and doesn't list.
In the folders where the Claude app's own agents work, only their conversations are read. The search was only tried with made-up conversations.

It knows these kinds:

- **Keys and tokens by their beginning**, as their makers describe them: Anthropic, OpenAI, OpenRouter, xAI, Hugging Face, Google, GitHub, GitLab, npm,
  PyPI, Stripe (live keys), Slack, Cloudflare, Vercel, Sentry, HashiCorp Vault and SendGrid, and those that begin with `sk-`, as several AI services have them. Webhook addresses of Slack and Discord, and tokens of Telegram bots.
- **Azure** keys in a connection string, and **AWS** secret keys behind their name or close to their ID.
- **Private keys**, sign-in tokens (JWT) that haven't expired, and passwords in addresses such as those of databases.
- **Passwords and keys that are named as such**: something with `password`, `passwd`, `passphrase` or `pwd`, and with `api_key`, `secret`, `secret_key`, `access_token`, `auth_token`, `refresh_token`, `bot_token`, `private_token`, `storage_key` or `Bearer`.

They are found in lines of `.env` files, JSON (also inside other text), YAML, headers, command lines and addresses. These forms are **not** found: a password in a sentence or behind a short option such as `-p`, one in `Authorization: Basic`,
an Azure key outside a connection string, and an AWS key behind an option such as `--aws-secret-access-key`.

Few false alarms count more here than finding everything. So it leaves out placeholders, examples, test keys, code, passwords without a digit or with fewer than
8 characters, and addresses on this PC. **Finding nothing is no proof that there is nothing.**

A find is always masked: its kind, at most a few characters after the usual beginning, and where, when and how often it is there. Passwords show nothing at all.
The title of its conversation is shown only as far as it is surely harmless: all that follows the word password is hidden, also when it is no find, and so is all that looks like a key. When hardly anything would be left, the folder stands there instead.
The same secret in several conversations is one group. **Open conversation** leads to the place. The conversation itself is shown there as it is saved, with the secret in it.

What to do, in this order: get a new key from its maker and put it where the old one was used, then have the old one withdrawn there. Deleting the conversation
doesn't make the key safe again, as it was sent to the maker of the app with the conversation. OmniGraft doesn't change the text in the files of the apps.

What was found is forgotten when you close the window. Only **Mark as harmless** saves something, so that the same key isn't shown each time: a code in `harmless.json`,
made with a random key that Windows keeps for your user. Nobody can tell the secret from it, or try out passwords against it without that key. These codes aren't in a backup.
If the file can't be read, such as one from another PC, everything is shown and the file is left as it is. Move it aside to mark anew.

`omnigraft secrets [<app> [<name>]]` shows the same as text, and with `--json` for other programs, masked too. It returns 0 when nothing was found, 3 when something was, and 4 when
nothing was found but not everything was read. The JSON has the files and folders that couldn't be read in `unread`, links in `linksNotFollowed`, and accounts whose folder is gone in `foldersNotFound`. `conversation` is null for a file that belongs to none.

**Arrange**, in the bar below the list, pins, renames, tags or hides the chosen conversations. This is kept in `conversations.json` in OmniGraft's folder, by app and ID, so copies of a conversation in two
accounts share it. The apps' own records aren't changed, so the apps still show their own titles. Hidden conversations are still in the search, which says how many it left out; choose **Hidden**
under **Show** to see them. A file that can't be read is never written over.

When all messages of a Claude conversation are also in another one of the account, such as after it was split off and never used, it is a **copy** and left out of the list, which says how many there are.
**Show > Copies** has them. One you pinned, named or tagged always stays in the list. No record is deleted.

Claude Code deletes conversations that were not used for 30 days, or as long as `cleanupPeriodDays` in its settings says. It does so when it starts.
It keeps those that were begun or last continued in the Claude app, unless `desktopSessionCleanupPeriodDays` is set. In the last week before that, the list says when, and a button
above it keeps copies. **Copy and save > Keep a copy** does the same for any Claude or ChatGPT conversation. Antigravity's can't be kept this way.

- Copies are plain text in `kept` in OmniGraft's folder, with the helper agents and long results of a conversation. Windows stores them compressed where the disk can. The originals and the settings of Claude Code aren't changed for this.
- When the original is gone, the copy takes its place in the list. It can be read and searched, but not continued. It isn't counted under **Usage and cost** again.
- A conversation that went on after it was copied needs a new copy, which replaces the old one.
- **Settings > Conversations > Keep copies of conversations before Claude Code deletes them** is off at first. When it is on, OmniGraft looks every six hours while it runs and copies what is deleted within ten days, except the copies described above.
- **Delete > Delete the kept copy** moves it to the Recycle Bin. Removing an account with its files moves its copies there too, or deletes them for good when you chose that for the files. If you keep its files, its copies stay too.
- No copy is made when less than 1 GB would be left on the disk.

**Delete** removes conversations of Claude, ChatGPT, Kimi and Grok from the PC, and **Show > Deleted** can restore them. OmniGraft can't do this for Antigravity yet; delete those in its app.

- First everything is copied to `deleted` in OmniGraft's folder and compared: the record, its helper agents, long results, the earlier versions of files Claude Code saved, and the entry in the Claude app's list. Then all of it is held so that no program can change it, compared again, and removed. If one file can't be removed, the others are put back.
- A conversation that is open in Claude Code, or listed by a Claude app that is open, is refused. So is one where that can't be told, and one with a link to another folder in it.
- Codex has a list of its conversations in a database, so its own program (`codex app-server`) deletes them there, with their helper agents, after OmniGraft copied and compared them. It starts with the account's sign-in, as it does for the limits, and may connect to its service. To restore one, OmniGraft puts the files back and has Codex read them and take the name again. Close ChatGPT for that account first. A conversation that is open in Codex is refused, and so is one that another conversation goes on from.
- This was tried with made-up conversations and Codex 0.163 and 0.179.
- Restoring never writes over another file. Restored files of Claude get the present time, so that Claude Code doesn't delete them as old. When the PC stops in the middle, **Show > Deleted** says so, and you can restore the conversation or finish deleting it. One that you continued since keeps what is new, and gets back only what is missing. When a file was written anew since, the deleted one stays in OmniGraft's folder under `deleted`, and OmniGraft says where. **Show > Deleted** lists it as well, with **Show folder** and **Delete for good**, and like everything deleted it stays until you choose that.
- **Kimi and Grok:** what belongs to a conversation is its folder under `sessions`, and with Grok also the sessions of its helper agents, except one that another session names too, also in its record as a copy made by Grok does. All other places that name a session, such as Kimi's `session_index.jsonl` and Grok's search index, are made anew by the app from these folders, so OmniGraft leaves them alone.
  - It has to be certain that the conversation is closed: before anything is copied, after that, and once more when no program can write to it any more. Otherwise nothing is removed. These apps note open sessions in `locks\sessions` and `active_sessions.json`, but not all of them, and a note can be left behind. So a note of a program that runs says that it is open, and only that no program runs which could have it open says that it is closed. For Kimi, those are its command, also in Node, Kimi Code Desktop, and editors such as VS Code, as Kimi's extension runs inside them. For VS Code, its Insiders version, Cursor, Windsurf and VSCodium, OmniGraft reads the names in their folder of extensions, and only one of Kimi counts. When it can't read that folder or the editor was started with another one, and for the other editors, the editor counts. For Grok, they are its command under any of its names, also in an editor, and its server, which `grok leader kill` ends. OmniGraft names the programs to close. It can't know Kimi's extension in an editor that it doesn't know, unless Kimi noted the session.
  - Grok can have saved a conversation at xAI too. OmniGraft can't delete that copy, and Grok may list it again.
  - Restored files of Grok get the present time, as Grok can be set to delete old ones. When a folder with the same ID is in another project by then, nothing is put back.
- This is no secure erase. The prompts you typed stay in Claude Code's `history.jsonl` and in the lists that Codex, Kimi and Grok keep of them, what it noted in a project's memory stays, and deleted conversations take up room until you choose **Delete for good**, which moves them to the Recycle Bin. When the bin can't take one, it stays.
- Removing an account with its files moves its deleted conversations to the Recycle Bin.

**Copy and save > Copy to another account** copies conversations of Claude, ChatGPT or Kimi into another account of the same app.

- The original is only read. The copy is compared with it, and nothing that is there already is written over. From then on they are two conversations.
- Whoever goes on with the copy sends its text to that account. **Usage and cost** shows what was used before the copy at both accounts, as each of them holds it. A sum over several accounts, the budget and the closer look at one limit count each reply once.
- An open conversation is refused, and so is one of ChatGPT that begins in another conversation.
- Newer versions of Codex can mark a conversation with the ChatGPT account that made it, and then list it only there. Such a one isn't copied to an account with another sign-in, on this PC or from a file.
- What a Claude conversation began with, before Claude Code shortened it, is copied too.
- Claude Code finds the copy with `claude --resume`. The Claude app doesn't list it.
- Codex's own program puts the copy in ChatGPT's list.
- **Kimi:** the copy gets an ID of its own, as with `kimi fork`: in the name of its folder, in `state.json` with the paths of its agents, and with a line in each record that says it is a copy. Goals and logs stay behind. So do the rights that you gave in the session, so that the copy asks again before it acts, and what the other account's organization told Kimi, which is also in the prompt that Kimi saved for each agent. Kimi asks for such instructions only when a session begins, so those of the new account's organization don't apply to the copy. If OmniGraft doesn't know a line of the record, or can't surely take the instructions out, it doesn't copy the conversation. The ID is made from that of the original, so a second copy to the same account is noticed.
  It has to be closed, as for deleting. A session that another version of Kimi saved, that ran on another PC, or that Kimi keeps under another project than its folder is refused, as Kimi might not find the copy.
- **Grok:** not offered. Grok writes the ID of a session into many files, and can save the session at xAI under it.

### Sharing conversations between accounts

**Accounts > ⋯ > Share conversations…**, or `omnigraft share <app> <name> <other>`, lets accounts of Claude, ChatGPT or Kimi show the same conversations of this PC. That is for one you want to go on with when an account reached its limit.

- **Each account keeps files of its own.** OmniGraft copies what one of them lacks, and adds what was said since. It makes no links between the folders, so removing an account takes nothing from the others.
- **When:** at once when you begin, before one of them opens from OmniGraft or with `omnigraft run`, after its app closed while OmniGraft runs, and whenever you choose **Bring in step now**. A conversation that is open somewhere waits.
- **Nothing that is there is changed.** To a record, something is only added at its end. The one exception is a split.
- **Splitting:** when two accounts went on with the same conversation differently, what was said in the added account becomes a conversation of its own, with the name of the account behind its title, in both. The other one keeps its place. Your usual account's own record is never rewritten.
- **Deleting isn't shared.** A conversation you delete in one account stays in the others and doesn't come back to that one.
- **Going back:** **Stop sharing** moves what came from the others, and what this account didn't go on with, to Deleted, where you can restore it. Everything else stays. With **Keep** nothing moves.
- **The Claude app** has a list of its own for each account. OmniGraft writes to it only while that app is closed, and only once its Code tab was used. A conversation that worked in the app's own folder isn't listed elsewhere, and neither are those of Cowork.
- **Pins and the order of projects:** the pins of the Claude app go along with its list. For ChatGPT, the order of projects of the account that changed it last counts for all of them, and it is written only while ChatGPT is closed.
- **Kimi** gives each copy an ID of its own. It is made anew when the first one goes on, for as long as nobody went on with the copy. The one before goes to Deleted.
- **Grok and Antigravity** can't share: they save their conversations in a form that nobody but them can copy safely.
- A conversation that newer versions of Codex tied to one ChatGPT account can't be shown in another, and is counted as waiting.
- **Usage and cost** shows shared replies at each account that holds them. Every sum counts them once.

**Copy and save > Save for another PC** puts conversations of Claude or ChatGPT, not of Kimi or Grok, into one file, and **Import > Add conversations from another PC** there adds them to an account you choose.

- The file ends in `.omnigraft-chats` and is a ZIP. It has everything that was said and done, which can include passwords or keys, and it isn't encrypted.
- What the agent was allowed to do without asking is left out when the file is made and again when it is added, and so are notes the tools keep for themselves and, for Claude, the sign-in's owner. A ChatGPT conversation made by a newer Codex keeps the IDs of the ChatGPT user and account that made it, because Codex lists it only for them. A conversation of Codex starts again with read-only access and asks before anything else, whatever it could do before. Earlier versions of files aren't in it, so Claude Code can't rewind files there.
- OmniGraft takes no path from the file. Each name has to look exactly like one Claude Code or Codex uses, each file has to match its checksum, and nothing that is there already is written over. A file that would grow far more than conversations do is refused.
- A conversation that is in several of the accounts you save from is taken from where it was used last.
- Only add files from people you trust. A conversation can have instructions in it that the AI follows when you go on with it.
- The folder of the project may not be on that PC. **Resume in another folder** lets you choose one.

**Copy and save > Show in the Claude app** puts a conversation of Claude Code back into the list of the Claude app when it is missing there. The app has to be closed, and its Code tab must have been used before. OmniGraft only adds an entry to the list, or takes back that one was archived. The conversation itself isn't touched. The form of that list isn't described by its maker, so a new version of the app could need another one.

**Copy and save > Show in ChatGPT again** is there for conversations that are archived or that say **not in ChatGPT's list**. Codex's own program puts them back in it.

**Import > Open an export** in **Conversations** opens the file claude.ai or chatgpt.com sends when you ask for your data (in their settings): the ZIP, or the `conversations.json` in it. Several parts of one export can be opened at once.

- Only `conversations.json` and `conversations-000.json` and so on are read, never the files with your name, email and sign-ins. Nothing is sent, and your file isn't changed.
- OmniGraft writes each conversation as plain text to `exports` in its own folder, so your file isn't needed any more. The conversations can be read and searched, but not continued.
- When a prompt was edited or an answer asked for again, all versions are there, and the one used last comes last. Conversations that can't be read are counted, and the others are opened. Uploaded files and pictures are only named.
- A newer export doesn't replace an older one. **Import > Remove** moves OmniGraft's copy of one to the Recycle Bin.
- Neither service describes the format. OmniGraft was tested with made-up files that follow public descriptions of it, and names parts it doesn't know.
- Of a ChatGPT export, what the app tells the model about you and the day is left out.

## Agents

**Agents** lists the sessions of Claude Code, Codex, Antigravity, Kimi and Grok that are open now, grouped by what they do, with those that wait for you first. It only reads files the tools write by
themselves and the title of Codex's terminal, changes no setting of theirs, sends nothing unless you write a message, and saves nothing of the sessions but [which programs they started](#what-agents-left-running) and [which stopped ones you took off the list](#sessions-that-stopped-in-the-middle). It looks again every two seconds while it is open.
The menu shows on every page how many wait for you, also when notifications are off. For that OmniGraft looks about every 12 seconds while its window is visible, and not when it is hidden or minimised, when conversations are turned off, or when you hid **Agents** from the menu. Notifications about agents come all the same.

- **Claude Code** keeps a small file for each session in `sessions`, in the `.claude` folder of each account. It says whether the session works, has finished
  or waits, and for what. OmniGraft checks that its program still runs, because a file can be left behind. A command that still runs in the
  background counts as working. A version that writes no state is listed as "State unknown".
- **Codex** has no such file. While a `codex` program runs, the beginning and end of the last turn in each record of the last day tell whether it works. The records
  don't say when Codex waits for you, but the title it gives its terminal then begins with `[ ! ] Action Required`. OmniGraft asks Windows which program has the session's file in
  `thread-writer-locks` open, without opening it, and looks at the title of that one's console. It uses nothing else from there and saves no title. A small process of OmniGraft
  (`omnigraft consoles`) does it, because Windows ends every program that is in a console when that is closed. It ends when it isn't used for a minute.
  Without such a title, Codex can still be waiting: for an answer to a plan or to a question left open at the end of a turn, in the ChatGPT app, with a title you changed in Codex's settings,
  or when Codex runs as administrator. It then counts as before. This was tried with Codex 0.163 in Windows Terminal, and with `codex --no-daemon` also in the older console window. A finished one stays in the list for an hour, or for as long as it asks. One that has written
  nothing for an hour in the middle of a turn is listed as "State unknown", because it may have been closed. One in the middle of a turn whose file in `thread-writer-locks` nobody has open was cut off. After 5 minutes without a word it isn't listed here any more, but [under the stopped ones](#sessions-that-stopped-in-the-middle).
- **Codex's background server:** Codex 0.163 starts one by itself when you run `codex` in Windows Terminal, and it runs the sessions of all terminals of that account. It has no title. OmniGraft then
  asks Windows which other programs have the account's `queue_1.sqlite` open, which are its terminals, and reads their titles. The server's own number is in the account's `app-server-daemon` folder. The project in the title, and the name of the conversation once it has one, tell which session each
  shows. When neither does, such as with two for one project and conversations without names, it shows all sessions at work there as waiting and says that it can be another one. A session stays in the list for a while after its
  terminal was closed, because the server keeps it. OmniGraft never connects to that server: Codex would from then on name OmniGraft in its own requests to OpenAI.
- **Kimi** notes in `locks\sessions` which program has a session open, from opening until closing, and a session is listed only while that program certainly runs. The session's record says when a turn begins and ends, and what Kimi asked and hasn't been answered: a permission or a question. What a helper agent asks is in the helper's own record, which is read too.
  A session isn't listed when that note is missing, such as with `KIMI_CODE_SESSION_LOCK` set or an older version, or when it names another PC. When Kimi notes that the next turn follows by itself, the session counts as working for 30 seconds more.
  A turn can end while something goes on in the background. While that is a helper agent, the session counts as working and isn't told as finished. With only a command it counts like one of Claude Code: as working in the list, and as finished for notifications.
- **Grok** lists the sessions it has on a screen in `active_sessions.json`, each with its program. `events.jsonl` beside the conversation says when a turn begins and ends. Grok notes a permission before it knows whether it has to ask you, and its automatic mode has 30 seconds to decide. So such a session counts as waiting only after 35 seconds. That goes for always-approve too, where a hook or a rule can still make Grok ask. If you gave the automatic mode longer in Grok's settings, it can show as waiting too early.
  A question or a plan to approve counts as waiting while the tool that asks it runs. What a helper agent of Grok asks isn't known, as helpers have sessions of their own that aren't in that list.
- For both, a turn that began before the program that has the session open now is listed as "State unknown", as that program didn't begin it. Grok can run its turns in a program behind the terminals (`--leader`), so a turn that goes on after you opened the session in a new terminal counts as working from its next step on. All this comes from the public source of Kimi Code 2.11.1 and Grok Build 1.0.45 and hasn't been tried with the apps themselves yet.
- **Antigravity:** its command `agy` keeps a file for each open conversation in `.gemini\antigravity-cli\presence` and holds a lock on it until it ends. OmniGraft tries to read the first byte, which fails while the lock is there, and locks nothing itself. The conversation's record, `transcript.jsonl`, says when you asked something and when the last answer came: an answer that asks for no tool, or a step that was stopped or refused, ends the turn.
  That it waits for a permission is only in the log of that program, `cli-….log` in `log`. OmniGraft takes four kinds of line from there: that the program began, that it asks for a permission, that it was answered, and that a conversation was stopped. The log doesn't say which conversation asks. So nobody is said to wait while one program has several conversations at work, or when two programs began in the same second and share a log.
  One that has written nothing for an hour in the middle of a turn is listed as "State unknown". The conversations of the Antigravity app aren't listed, because it keeps no such file. This was tried with `agy` 1.5.20.

**Keep the PC awake** asks Windows not to go to sleep by itself: for some hours, or while a session works. OmniGraft then looks every 15 seconds, also when the window
is closed, and stays on after a restart if you chose **While agents work**. A session that waits for you doesn't keep the PC awake, unless it is one of Codex in the middle of a turn, which may go on working meanwhile, or one of Kimi of which only a helper agent asks (for an hour at most, if it writes nothing). Nor does one that has written nothing for
three hours, because it may be stuck. The screen can still turn off, closing the lid or choosing Sleep still works, and on battery Windows may sleep anyway. No power
setting is changed, and Windows ends the request when OmniGraft closes. `powercfg /requests`, run as administrator, lists it.

**Go to its window** looks for the terminal that shows the session, or else for the nearest program above it that has a window, such as the Claude app. A tab inside
a terminal can't be chosen from outside. For Codex it is the terminal of the program that has the session open. When that isn't known, the window is only found when all `codex` programs are in the same one. For a session on Kimi's web page there is no window to find.
**Stop** ends the program of a session, for Claude Code, and for Kimi in a terminal that has only that session. A program of Codex, Antigravity or Grok can have several sessions, so those are closed in their own window.
**What a session needs:** beside the chosen session stands how much memory and what share of the processor its program and everything it started need now, and below it the same for all open sessions of its account. The page **Accounts** has it for an open app.
OmniGraft adds this up from Windows' own list of programs, and saves none of it. Memory is what the programs have for themselves, as in Task Manager, and the share is of all processors together. One program of Codex, Antigravity or Grok can have several sessions. They can't be told apart then, and the line says for how many it is.
A session that another session started counts for itself. What went on running after the program that started it had ended isn't in it.
`omnigraft agents --needs` prints it too.

`omnigraft agents` prints the same list. **Agents** is gone when **Settings > Conversations > Show conversations** is off.

**Messages and answers to Kimi and Grok** can't be sent from here, and the window says so for such a session. Neither app has an official way into a session that is open, and none is known for Antigravity: Kimi refuses a second program while one has the session, its web page needs a sign-in of its own, and its hooks can only watch a permission being asked. Grok would take a message only as a second program that writes to the same conversation, and a hook that answers would need a change in Grok's settings and be called before every tool, not when Grok asks.

### Messages to Codex

For a session of Codex that is open in a terminal, **Agents** has a box for a message. OmniGraft hands it over with Codex's own command, `codex queue`, run with the program and
the account of that session. Nothing is typed into another window. Codex takes the message as the next prompt when its turn is over, so it uses the account's limits and can do what the
session may do. After Esc in Codex it waits until you have written something there yourself.

- **Where the text goes:** to Codex, and from there to OpenAI like anything else you write to it. It is kept in Codex's list `queue_1.sqlite` until it is taken, and while the command runs, about a
  second, other programs of yours can see it. OmniGraft doesn't save it, and forgets it when it closes.
- **What is asked of the account:** `codex queue` itself asks OpenAI for the list of models and checks the account, as Codex does whenever it begins.
- **What became of it** is read from that list and from the conversation's record: whether it still waits, or Codex started, answered, was stopped or couldn't. At a usage limit
  Codex drops the message, so OmniGraft puts it back into the box. It does the same when the message is in neither for 30 seconds.
- **One at a time:** the next message can be sent when Codex has taken the last one. When the session is closed first, Codex keeps the message and starts on it when the conversation is opened again.
  The session stays in the window for as long as a message waits or something you wrote is in its box.
  In Codex's background server it doesn't wait for that: the server starts on it when the turn is over, also without a terminal, and the window says so.
- **Take back** asks Codex to remove a message that still waits, through its app server, also after the session was closed.
- **When there is no box:** in the ChatGPT app, or when no terminal is known to show the session, such as with two for one project in the background server whose conversations have no names yet, or with a title you changed so that it doesn't end with the project. When Codex has other conversations open there too, such as after `/new`, OmniGraft asks first, because
  Codex would start on it without showing it. When Codex ended with a plan, nothing can be sent until you have gone on there, also after a "no" to it.

This was tried with Codex 0.163 and a made-up server, not with a signed-in account.

### Files in messages

Drop files on a session under **Agents**, paste files you copied, or use **Add a file…**. Only the place of each file goes into the message, such as `"C:\my files\plan.pdf"`, and nothing is sent until you send it.
OmniGraft doesn't open the files. Codex or Claude Code reads them itself, and may ask for permission first or refuse, such as for a file outside the project.
When OmniGraft runs as administrator, Windows doesn't let you drop files from other programs on it. Pasting and the button still work.

### Messages to Claude Code

Off until you turn it on for an account under **Settings > Agents > Answer agents here**. **Agents** then has the same box for its sessions that are open in a terminal.

- **What is changed:** one entry (a `SessionStart` hook) is added to `settings.json` in the `.claude` folder of that account, after you saw it, and is taken out like the one for answering, described below.
- **What it does:** with each session that opens in a terminal, Claude Code starts a small program of OmniGraft, which stays until the session ends and needs about 35 MB of memory. It hands your text to the inbox that
  Claude Code has for messages of other sessions. The key of that inbox never leaves this program, not even to OmniGraft's window. It ends at once in scripts (`claude -p`) and in the Claude app, whose sessions have no box.
- **What Claude sees:** the text, with the note that another Claude session sent it. Claude reads it at its next step or when the turn is over. It may act on it with the permissions the session has, but it can't answer a question, a plan or a
  permission. It uses the account's limits, and goes to Anthropic like anything else you write there. OmniGraft doesn't save it, and forgets it when it closes. Claude Code keeps it in the conversation.
- **What became of it** is read from the conversation's record, because Claude Code gives no answer. When the session ends before Claude read it, it goes back into the box. It can't be taken back before that. When nothing shows for ten seconds, or the terminal shows another conversation meanwhile, the window says so. OmniGraft never sends anything again by itself.
- **When nothing is sent:** to a session that may work without asking you for permission (`bypassPermissions`), or when OmniGraft can't be sure, such as with `--settings` or `--agent`. If you want it all the same, set `crossSessionInbound` to `"accept"` in
  `settings.json` of the account. Any other word there, or in the settings of the project or your organisation, keeps messages out. Nothing is sent either to a conversation that is open in two terminals, or when only one of Claude Code and OmniGraft runs as administrator.
- **Which sessions:** those that began after you turned it on. After an update of OmniGraft, sessions that were open can be reached again once you closed and resumed them. Updating and uninstalling end the small programs, and never the sessions.

This was tried with Claude Code 2.1.334 and a made-up server, not with a signed-in account.

### Alerts from agents

All of these are off until you choose them under **Settings > Agents**. While one is on, OmniGraft looks at the same files every four seconds, also when its window is
closed, and at once when the time of one of Claude Code's small files changed, which it looks for every second. How things are at the first look isn't told, only what changes after it.

- **Notifications** say that a session waits for you or has finished, but not while you are using its window: it is in front, and something was typed or clicked within the
  last two minutes. For a window with several sessions you are told all the same, because nothing says which of them you see. A click on one goes to that window. They show the title of the conversation, unless details are hidden
  under **Settings > Notifications**. An app that is muted there tells nothing.
  When Claude Code can be answered in OmniGraft, you get that window and not a notification too.
- **Dots on the taskbar**: red while a session waits, green when one has finished and you haven't been at its window since. The dot is on the window the session runs in. A
  program can have only one, so an app that sets its own can replace it. They are taken away when OmniGraft closes.
- **The conversation on screen** shows when the mouse is on the icon by the clock, and in the panel that opens from it. While the icon is hidden, only the panel shows it, which the shortcut key for usage opens. Nothing records which of several
  conversations a window shows, so it is the one that was used last there.
- **Warnings** are about what a session did since the last look, and come afterwards: nothing is prevented or stopped by itself. OmniGraft can warn when a shell command, a file it read or one it changed
  names a file that usually holds passwords or keys (such as `.env`, `id_rsa`, `credentials.json`), or has words you wrote down; when 5 commands in a row failed or it stopped with an
  error; when its record grew by 500 MB within an hour or the disk has less than 2 GB left; and when its tokens within an hour are worth more than an amount, at API prices.
  A notification names the file, word or number and never the whole command. A file, a word and the size are told once in a conversation. The others can come again, the cost once an hour at most. What helper agents do isn't looked at.

**Stop** under **Agents** ends a session of Claude Code, or of Kimi in a terminal that has only that session, and the commands it runs, after asking. What it was doing can be left half done, and the conversation stays.
OmniGraft checks that the program is still the same one. It isn't there for Codex and Grok, because one program of them can have several sessions.

### What agents left running

An agent can start a development server or a watcher and end without it. While something of that kind still runs, a line above the sessions says how much, and **Look at them…**
shows for each the program and its script, the folder and conversation it was for, since when it runs, its memory and the ports it listens on. `omnigraft programs` shows the same without the conversation, of which `--json` has the ID.

- **What proves that it is an agent's:** Windows doesn't say who started a program once the one in between has ended. So at every look at the sessions that OmniGraft takes anyway, it notes
  which programs are below a Claude Code, Codex, Antigravity, Kimi or Grok command: a parent counts only while it runs, and by its number and its start together, as Windows gives numbers again.
  Kimi and Grok run under several names, such as `agent`, `gork` or that of the file WinGet downloaded, and other programs have the same ones. So the file each was started from decides, and is looked at once for each program. When Windows doesn't say
  the file, it isn't listed as an agent, but nothing is stopped below it or beside it, as it may be one.
  For Claude Code, the command must be the one that the file of a session names. There is no extra timer, and nothing is noted while OmniGraft doesn't look, such as with a hidden window and notifications about agents off.
- **Unsure:** when the parent had ended up to 30 seconds before OmniGraft first saw a program, it is listed with that reason and can't be stopped. After a longer gap it isn't listed at all.
- **When it is left:** when no agent above it runs any more. What the ChatGPT app or Codex's background server started isn't listed while those run, as it can belong to any of their conversations.
- **What can be stopped:** OmniGraft can't see every use of a program. **Stop…** is there only when it looked at all of this and found nothing, and otherwise the first thing it found, or couldn't tell, stands in its place:
  - All that would end was seen while the agent, and everything between it and the agent, still ran. What a program that stays in the background starts later can be for you.
  - All of it is made for a console. A program made for windows can sit beside the clock or listen for keys, so it is never stopped here, also not a browser without a window.
  - Nothing below it would have to stay open. Node, `dotnet run` and others have Windows end what they started together with them, so nothing could be promised to stay. A program whose own starter has ended, and that may belong to it, counts too.
  - The agent's session is over. For Claude Code, none of the conversations that its command had is open. For Codex, a session counts as open unless its file in `thread-writer-locks` is there, nobody has it open and nothing was written in it for 5 minutes. Codex's list leaves out quiet sessions, and the others have none, so for those no
    command, app or server of theirs may run for the same account or folder.
  - No agent works in the same folder, in one above it or in one inside it. A command that was started with more than its name can work anywhere, so it counts as near until its session names a folder.
    Agents inside Linux (WSL) aren't seen here.
  - An app that is merely open, such as ChatGPT, Antigravity, the Claude app or a server of Codex, doesn't say where it works. That is a doubt and no sign of use, so for this alone **Stop…** stays, and the question begins with it: “ChatGPT is open. OmniGraft can’t see whether it uses this.”
  - Nothing else is connected to its ports, by Windows' own table, or to its pipes. That also counts for a server that takes no new clients but still serves one. A connection is only taken for one that the program made itself when that is sure from the ports at both ends. When Windows itself may hold a port for it (`http.sys`), who is connected can't be told. A browser that asks again and again without staying connected can be missed.
  - It has no window and never had one, and no console that a window or the tab of a terminal shows. What an agent left in a tab that is still open is closed there.
  - It isn't a part of Windows, a program of somebody else or with higher rights, or a shell that waits for what you type, and neither an agent nor OmniGraft runs below it.
- **What is kept:** `programs.json` in OmniGraft's folder has the name, number and start of each such program, whether it was seen in time and had a window, the numbers and starts of those between it and the agent, and of each agent above it the app, its number and start, the folder of
  its account, which has the account's name in it, and the numbers and folders of its sessions. So a restart doesn't forget them. A program that has ended is taken out. What a program was started with can hold a password,
  so it is only looked at to find the name of the script, and is neither shown nor kept. The ports come from Windows' own list, and nothing connects to them.
- **Stop…** asks first, names every program that ends, and says what was looked at and that what isn't saved in them is lost. **Cancel** is chosen already. Then OmniGraft looks at everything again. When another one would end too by now, or another app was opened, it asks again. It holds on to exactly those programs, asks those with a window to close,
  and after at most three seconds ends them. One that is started in that moment is left alone and named.

In a terminal, `omnigraft programs stop <number>` takes only a number of that list and asks the same, and `--json` names the open apps in `mayBeUsedBy`. Where nobody can answer, such as in a script, it stops nothing.

### Sessions that stopped in the middle

After a crash, a restart of Windows or a closed terminal, a line above the sessions says how many were cut off at work, and **Continue…** lists them with their account, project and the time of the stop. Those that stopped at a limit are in the same list,
with whether there is room again as far as the last figures say. While a limit for a single model is used up, that one is named instead, as it can be what stopped the session. Nothing is chosen at first. Each one you choose opens in a terminal of its own, as its account and in its folder. OmniGraft only opens it and sends nothing: write to it there to go on.
When its own copy of the project is gone, it opens in the project, and the line says so.
`omnigraft stopped` lists the same in a terminal, also with `--json`, and `omnigraft resume` continues one.

- **When one is listed:** two things have to be certain. Its record has a turn that began and never ended, and the app's own marks say that nobody has it open. Where one of them can't be told, it isn't listed. Only what stopped in the last 7 days is listed.
- **Not listed:** a session that finished its answer, that you stopped with Esc, or that ended with another error. One that has a copy with all of its messages, that went on as a copy in another account, or that Codex went on with as a copy of its own is left out. So is one whose copy in another account may be open. The work of helper agents, archived conversations and those inside Linux (WSL) aren't listed either.
- **Claude Code:** the turn is open when the last message, or the result of a tool, has no answer. Its `sessions` folder names what is open, also for other accounts, and what was between two turns when it ended. A version without that folder can't be told, and neither can anything while a Claude Code that ran at the time of the last line isn't named there, as it may be at work on it. A stop at a limit is marked in the record.
- **Codex:** its record has a line for the start and the end of each turn, with the limit when that ended it. It holds a file in `thread-writer-locks` for each open conversation. Where that file is missing, no Codex may run at all. An older Codex makes no such file and leaves that of a newer one there, so a session whose record was written in the last 5 minutes isn’t listed while a Codex runs that began before that. An older one in the middle of work that writes nothing for longer can’t be told from one that was cut off. The list of agents and [what they left running](#what-agents-left-running) go by the same rule, so none of them calls a session open that another calls closed.
- **Kimi:** its record has the start and the end too, and a file in `locks\sessions` names the program that has a session open. Without that file, no Kimi may run at all, and with it none that began before a last line of the last 5 minutes, as the file can be turned off for one terminal. A file that names another PC, or no program, tells nothing. A stop at a limit is saved like any other error, so it isn't listed.
- **Grok:** a turn in `events.jsonl` that started and has no end was lost, which is Grok's own rule. `active_sessions.json` names the program that had it open. Without an entry there, no Grok may have run at the time of the last line. Why a turn ended with an error isn't saved, so a stop at a limit isn't listed.
- **Antigravity** is left out: starting `agy` can go on by itself with a conversation that was cut short, so nothing could only be opened.
- **None opens twice:** right before the terminals open, OmniGraft looks at each chosen one again in the same way. One that went on, was archived or was opened elsewhere since stays closed and says so, and so does one that would now do something else than its line said. One that OmniGraft opened isn't counted or chosen with the others any more until something new is in it. For Codex, Kimi and Grok, a line in the first 2 minutes of one that was cut off counts as the app’s own. It stays in the list with the time, and opening it again asks first. While all in the list were opened already, the line on **Agents** says that, and the list can still be opened. OmniGraft remembers that until it is closed.
- **What would go on by itself isn't opened from here.** The reason stands in place of its box. When OmniGraft can't read what tells it, such as settings that another program holds, it counts as if it would. From **Conversations** you can still continue it.
  - Claude Code goes on with work that was cut off when `CLAUDE_CODE_RESUME_INTERRUPTED_TURN` is set in the settings of the account, of the project or of an organisation, in what the account's terminal options name with `--settings`, or, for the usual account, in Windows. A goal set with `/goal` comes back with the session, and its record doesn't clearly say whether it has ended, so such a session isn't opened either.
  - Codex goes on at once with a goal that is active and sends what waits in the queue of the conversation. The first Codex to open can also start its background server, which takes up again all it had open when it ended. So while one of those would go on, no session of that account is opened from here, and the reason says how many would. OmniGraft reads this from `goals_1.sqlite`, `queue_1.sqlite` and `app-server-daemon\loaded-threads.json` in the account's folder, and never changes a goal. With such a list under another number, or with `--remote` or `--cloud` in the terminal options, it can't tell.
  - Kimi and Grok start a task whose time has passed as soon as the session opens. A session of Grok with a task is only opened from here when each of its tasks is certain to be ahead. In Kimi's record the next time isn't worked out, so any task that is left counts as due.
  - The project's own tasks for Claude Code (`.claude\scheduled_tasks.json`) count as due too, as nothing says what happens to one whose time has passed.
  - Terminal options of the account that may hold a message would send it. Only a word behind an option that is known to take a value counts as no message.
- **What starts later stands beside it.** Tasks that you scheduled inside a session of Claude Code come back when it opens and start by themselves at their next time, and so do those of Grok whose time is still ahead. The line says how many, before you choose. Goals in Kimi and Grok are paused when a session is opened again.
- **Don't list** takes one off the list until it stops again. `stopped.json` in OmniGraft's folder keeps the app, the account's folder, the ID and the time for that, for 7 days. The folders of the apps are only read.

### How long the cached text is kept

The services keep the text of a conversation for a while, and a message within that time costs less. For a session of Claude Code that has finished or waits for you, **Agents** says below the buttons of the chosen session when that time runs out.

- **Where it is from:** each reply in Claude Code's record says how much was cached and whether for five minutes or an hour, and every reply that uses it begins the time anew. So the end is that long after the last reply was asked for. The service begins to count a little later, so the text can be kept a little longer than shown, never shorter by this. With both kinds in one reply, the shorter one counts. It is what the record says, and the service can still drop it earlier.
- **When nothing is shown:** while the session works, when the record doesn't say it, and after the conversation was made shorter or `/model` was used, until the next reply. Helper agents have a cache of their own, which doesn't count.
- **Other apps:** Codex can ask for a time but doesn't write it down, Kimi asks its service for an estimate, and Grok and Antigravity record nothing about it. So nothing is shown for them.

In **Conversations**, the text beside **Resume in a terminal** says the same for a conversation of Claude Code: until when its cached text helps, that it has run out, or that another account can't use it, so that the next message costs more.

### Answering Claude Code from outside

Off until you turn it on for an account under **Settings > Agents > Answer agents here**. When Claude Code then asks for permission, has a question or shows a plan, a small window shows it.
It is on top of the others, and takes the keyboard from none.

- **What is changed:** one entry (a `PermissionRequest` hook) is added to `settings.json` in the `.claude` folder of that account, after you saw it. Nothing else in the file changes, and turning this off, removing the account or
  uninstalling the installed copy takes the entry out again. Before you delete the folder of a portable copy, turn it off yourself. The settings as they were, with any keys in them, are kept in
  `hooks` in OmniGraft's folder until then. `omnigraft hooks` lists where it is, and `omnigraft hooks remove` takes it out everywhere. The entry starts `omnigraft.exe` from OmniGraft's own folder. A copy of
  OmniGraft that other users of the PC could change is refused.
- **What it does:** the command hands what Claude Code asks to the running OmniGraft, on this PC only, and gives your answer back. What is asked and answered is not saved or sent anywhere. While OmniGraft is closed it says nothing, and Claude Code
  asks as always. It does that in its own window all the time, and the first answer counts.
- **When it asks here:** only while Claude Code's own record says that this session waits, and not while you are using its window. The window closes when you answered elsewhere. When a session asked several things at once,
  Claude Code doesn't say which of them you answered, so the window can stay and says so. Sessions without a
  window of their own (`claude -p`) and the modes that ask nothing are left alone.
- **What you see:** every part of the request. Letters that can't be seen or that turn text around are named, such as `⟨U+202E⟩`, and long gaps are folded. **Allow once** works after a second, and only when all of it was
  on screen. Something too long to show can't be allowed here. OmniGraft never allows for more than once, and never changes what is asked for.
- **Plans** are compared with their file once more when you approve. If somebody changed it meanwhile, Claude Code asks by itself.
- In the usual profile, the Claude app keeps the sessions of all its accounts together, so the window can't say which account asks.
- Any program that runs as you could fake a question or an answer, as it could change the settings itself.

It was tried with Claude Code 2.1.334 in a terminal, and not inside the Claude app.

### Answering Codex from outside

Off until you turn it on for an account under **Settings > Agents > Answer agents here**. When Codex in a terminal then asks to run a command or change files, the same small window shows it. Its questions, plans, network access and
other tools can only be answered in Codex.

- **What is changed:** one entry (a `PermissionRequest` hook) is added to `hooks.json` in the account's folder of Codex, after you saw it, and is taken out like the one of Claude Code. `config.toml` is never changed.
- **Codex skips the entry until you trust it**, with `/hooks` in Codex. OmniGraft only reads whether you did, and never does it for you.
- **What it does:** Codex waits up to 30 seconds for the window. When it closes without an answer, or OmniGraft is closed, Codex asks by itself as always. Unlike Claude Code it doesn't ask in both places at once. What is asked and answered
  isn't saved or sent anywhere.
- **When it asks here:** only for a session that a terminal shows, when its record has that very command or patch open, and not while you are using its window. When an automatic reviewer decides in the session, nothing is shown, because an
  answer from here would skip it. This is looked at once more right before your answer goes out. When the terminal is closed, the window goes too,
  because Codex's server can go on without it. It also needs **Settings > Conversations > Show conversations**, because OmniGraft otherwise doesn't look which session asks.
- **What Codex doesn't say:** the folder, the shell, and whether a command runs outside the sandbox, with network access or with more folders. The window says so. Assume that it does, or answer in Codex, which can say more.
- **Which session a terminal shows** is told from its title. While conversations of one project have no names, they look the same there, so nothing is shown
  when more than one can be meant, when the terminal was opened during the turn, or when a helper asks after the turn has ended. `/rename` in Codex gives a
  conversation a name. Nothing is shown either when you changed the title so that it no longer shows that Codex is working.
- **An account that is set to never ask** (`approval_policy = "never"`) has nothing to show.
- After you turn it off, sessions that are open still call OmniGraft until a new conversation begins, and get no answer. An entry of your own behind OmniGraft's in
  the same group moves up then, and Codex asks you to review that one again.
- A command that Codex ran without asking could send its own text as a question. Your answer would reach only that command and allow nothing.

It was tried with Codex 0.163.0 in console windows, with and without its background server, and with a made-up server for the answers of the model. It wasn't tried
with a signed-in account, in Windows Terminal or next to the ChatGPT app.

### Planned tasks

**Agents > Planned tasks…** gives the agent of an account a prompt at a time you choose, once, each day, on weekdays or each week. It runs the app's own command without a window, in the folder you chose.

- It works only while OmniGraft runs and the PC is awake. A task that is long past when OmniGraft comes back is left out and says so.
- The agent only reads unless you allow changes. Claude Code then has only its tools for reading, without connected tools and without what the settings of the folder allow or run. Hooks in the settings of the account itself still run. Kimi has no such mode, and the window says so.
- It is stopped after the time you set. The beginning of the answer is kept in `planned.json`, and the whole conversation is in the app.
- An update that installs by itself waits for a task that runs or is about to.
- `omnigraft ask <app> <name>` does the same at once, for scripts. The prompt comes from `--text` or the input, and `--json` also gives the ID of the conversation.

- **Begins** can also be something that happens: a session is finished, the first limit of the account is full again, or a file changed and was then left alone for a few seconds. OmniGraft looks about every 15 seconds. There is at least a quarter of an hour between two runs and a most for each day that you choose. Sessions that OmniGraft itself began don't count, so one task can't set off the next without end.

### Chats with agents

**Conversations > New chat…** opens a window in which you talk to Claude Code, Codex, Kimi, Grok or Antigravity. OmniGraft starts the app's own command without a window and talks to it the way its maker provides for other programs: the streaming JSON of Claude Code, the app server of Codex, and the Agent Client Protocol of the other three. The sign-in, the limits and the place of the conversation are those of the account, and the conversation is in the app's own list too.

- Nothing starts before **Start**, and nothing is sent before your first message.
- You choose what the agent may do without asking: nothing that changes or runs something, changing files in the folder, or only reading. Every other question stands above the message box with all it is about. Its buttons work after a second, and only once you have seen everything. A question that is too long to show, or that OmniGraft doesn't understand, can only be refused.
- Claude Code takes along hooks, servers and instructions of the folder only if you say that you trust it.
- Messages that you send while the agent works wait their turn. You can change, move or remove them. After an error or a stop they wait until you say so.
- A question can be answered a second after you can see it, and only while the window is in front.
- Grok begins each chat in its asking mode, also when its own settings or those of the project say that it asks for nothing. Single rules in those settings still count, and it never asks before it only reads. Another app that says it asks for nothing, and can't be told otherwise, isn't started.
- Model and thinking level are those that the command itself offers.
- At most 12 chats are open, two of them side by side. What was open comes back with the window, and no command starts before you write again.
- Closing the window stops what is at work, after asking. An update of OmniGraft waits for it.
- Pasted pictures are kept in the temporary folder of Windows until OmniGraft starts the next time.
- **Go on here** in a conversation takes it up in this window. If it seems to be open elsewhere, OmniGraft asks first.

Allow, refuse, stop, changing the model and taking a conversation up again were tried with the real commands of Claude Code, Codex and Kimi and a made-up server for the answers. Grok and Antigravity were tried only up to their sign-in.

### Your own agents and the board

**Agents > Agents and board…** has three parts.

- **Board:** a task has a text, a folder and who does it. It starts when you press **Start**, runs the app's own command without a window as planned tasks do, and then waits under **To look at**. Two tasks never work in the same folder at once if one of them may change files.
- **In a copy of its own** asks Git for a folder beside the project (`<project>-copies`) with a branch `omnigraft/<name>`. What isn't committed in the project isn't in it. Nothing is merged for you. **Remove the copy…** leaves the branch, and Git refuses while something in the copy isn't committed. What Git leaves out, such as built files, goes with the folder, so OmniGraft names it before you agree.
- **Your agents:** an account with a role, a folder, a model and how free it is. The role goes along as text before each task, because only some apps have a setting for it.
- A **personal assistant** also gets what it remembers, a text that you can read and change. It can suggest something to remember or to do, at most five each time. Nothing is remembered or done before you agree, and it never starts by itself.
- **Asked by assistants** lists what a connected assistant gave to an agent of another account, and what came of it. It can also ask your own agents, but sees no personal assistant. Agents that are asked only read, unless you turn on **Let agents that are asked change files** too. An agent that was asked can't ask another one.

### Terminals in OmniGraft

- A terminal runs through ConPTY, the part of Windows that is made for it, with the same command and folder as **Open terminal as this account**. It is drawn by [xterm.js](https://xtermjs.org/) in Microsoft’s WebView2. That page comes with OmniGraft and may load nothing from the internet.
- What a program writes can’t reach your clipboard. Links open only after a question, and only web addresses. Control characters are taken out of what you paste, and several lines ask first unless the program of an account says that it can handle them. PowerShell always asks.
- Saved commands are typed and never sent. OmniGraft keeps nothing of what is written in a terminal.
- Closing a tab or the window ends the programs in it, and asks first while an agent or another program is at work. Saved conversations stay. Updates that install themselves wait until no terminal is open.

### What an agent says it did, and helpers on a low limit

- **What it says it did** reads only the saved conversation: the last reply, and the commands since your last message. For tests, a build, a commit and a push it says *Ran*, *Failed* or *Not seen in the commands*, and leads to the step. It knows English only and says nothing when it isn't sure. It can't tell whether a statement is true.
- **Before a helper agent starts:** for the accounts you tick, an entry in the hooks of Claude Code (`settings.json`) or Codex (`hooks.json`, which Codex asks you to trust once) tells OmniGraft that a helper is about to start. OmniGraft uses the figures it read last and asks no service. Below your level it asks you. **Hold it back** refuses the helper and tells the agent why. Everything else leaves the decision to the app, so this never allows anything by itself.
- Without an answer in 30 seconds the helper starts, as it does when OmniGraft is closed, or when the figures are unknown or older than six hours. It also starts at once while another question of OmniGraft is open. Your answer counts for that session for ten minutes.

It wasn't tried with a real Claude Code or Codex. Codex has several tools that start helpers, and it may not ask for each of them.

### Remote control and proxy

- **… > Remote control from your phone…** of a Claude or Antigravity account starts the app's own remote control in a terminal, in the folder you choose. The connection goes through Anthropic or Google, not through OmniGraft. For Claude, close the terminal to end it. Antigravity goes on in the background until you type `agy remote-control stop` in a terminal of this account.
- **Terminal options… > Internet** gives the app and the command of an account a proxy, such as one that runs on this PC. **Find** asks the usual ports of this PC. It counts from the next start on.

## Dictation

Off until you turn it on under **Settings > Dictation**. It is new: it was tried only with English computer voices, not with people or a microphone.

- **Speech model:** Whisper by OpenAI, in the form of whisper.cpp. **Download** gets one file of 60 MB (fast) or 190 MB (accurate) from `huggingface.co`.
  On a metered connection it asks again. The file is kept only if its checksum is the expected one when it has been downloaded. **Remove** deletes it. That site may hand the download on to another server of its own choice. OmniGraft connects there for nothing else.
- **Key:** Windows tells OmniGraft when the chosen key is pressed, F9 at first. Escape cancels while it listens and writes. Before it types, OmniGraft looks whether Shift, Ctrl, Alt or the Windows key is still
  held, and waits for that. It sees no other key. It is always one key alone, so it can’t be the same as the shortcut key for usage, which needs two of Ctrl, Alt and Shift. Other programs don't get the
  chosen key while dictation is ready. When dictation is off or has no model, they do.
  With **Hands-free**, you press the key once to begin and again to end, instead of holding it.
  If you gave the key to something in OmniGraft's window, dictation doesn't take it. **Settings > Dictation** then says what the key does, and you choose another one or give it to dictation. If another program has it too, nothing changes and the text says so. As soon as the key is free, dictation uses it.
- **Microphone:** the one chosen in Windows, open only while you dictate and for 2 minutes at most.
- **Recognising:** on this PC, with the processor, which needs AVX2 unless it is an ARM one. The model leaves memory after 5 minutes without use, or after 30 seconds in low-resource mode. Sound is never written to a file, and the words only if you turn on **Keep what I dictate**. Neither gets into a log.
- **Type it in English** translates what you say in another language, with the same model on this PC. It hasn't been tried yet with a person speaking.
- **Your words:** all of this is done on this PC by plain rules, without a model or a service, before anything is typed. The three work in this order.
  - **Tidy up the words**, off at first, leaves out sounds such as “um” and “uh”, corrects spaces, and gives the first word a capital. It knows such sounds for English, German, French, Dutch, Spanish and Italian. What may be a word stays, such as “um” in German or “UM” as a name.
  - **Names and words** has one on each line. `OmniGraft` corrects the capitals, also when it was heard as “omni graft”. `cloud code = Claude Code` puts the right side in place of what was heard. Only whole words count, nothing is guessed, and what was put in isn't looked at again.
  - **Spoken shortcuts** has lines such as `my address = 12 Example Street`. Say the left side and the right side is typed. Said alone, it is typed without the full stop that the speech model adds. A shortcut is always one line, as a line break would send a message or run a command.
  - The lists are part of your settings, and so also of a backup of them. While names are hidden, they are out of sight and still work.
- **Past dictations:** nothing is kept until you turn on **Keep what I dictate**. Then the words are written to `dictations.jsonl` as plain text, which only your Windows user may read, and so may every program that runs as that user. They are kept for 7, 30 or 90 days or a year, as you choose, and at most 1,000.
  Older ones are deleted at the start and every hour, also after you turned it off. The list has the words, the time spoken and the words a minute. There you copy one again, or delete one or all. Words in writing without spaces, such as Japanese, aren't counted.
  Nothing is kept of what you speak into a box that is for a password at any moment while OmniGraft types, or whose program doesn't say in time what it is. A program that says it wrongly can't be recognised, and a password asked for in a terminal never is. The list isn't part of a backup, the same settings on several PCs, the report of a problem or the log. **Erase everything** deletes it.
- **Typing:** the words are typed as signs into the box that had the keyboard when you pressed the key. OmniGraft types nothing into a box known to be for a password, onto a button, an entry of a list or a page or box that is only for reading, or into a
  window with more rights, such as one that runs as administrator. If you went somewhere else, it stops as far as it can tell. Words that weren't typed are shown to copy.
  Not every program tells what has the keyboard. One that doesn't say that it has no box for text still gets the letters, and may take them as its shortcuts.
- **A slow or busy PC:** after 30 seconds and twice the length of what you said, OmniGraft goes on, but shows the words to copy when they are ready. You may be somewhere else by then.
- **Clipboard:** untouched, unless you copy the words or turn on **Also leave the words on the clipboard**. Windows then keeps them out of its clipboard history.

A small bar at the bottom of the main screen says what goes on. It never takes the keyboard. Cancel and copy are also in the menu of the icon by the clock. While there are words to copy, **Settings > Dictation** has a button for it too, also without the icon.

## Safety

- The `default` account cannot be renamed or removed.
- Removing an account keeps its files unless you ask to delete them, and is refused
  while the account is open. If a file is in use, nothing is deleted.
- Deleting never follows a link out of the account's folder, and never touches a
  folder that belongs to another tool.
- A folder added only for its limits is never opened, changed or deleted.
- Of its own files, OmniGraft deletes only logs and leftovers in Settings, and asks first. Everything goes only with
  **Erase everything**, into the Recycle Bin. See [Starting again](#starting-again).
- If `accounts.json` cannot be read, OmniGraft changes nothing until it is fixed. The same holds
  for `subscriptions.json` and the list in it.
