# OmniGraft

**Your work and personal AI accounts, open side by side on Windows.**

One Claude or ChatGPT account from work, and one of your own? OmniGraft opens both side by side on one PC. Each has its own
window, its own sign-in and its own taskbar button, so you don't sign out and in to change account.
Free and open source, with no server and no analytics.

### [Download for Windows](https://github.com/Wacns-Projects/omnigraft/releases/latest)

Windows 10 or 11, 64-bit. Choose the file that ends in `win-x64-Setup.exe`, or `win-arm64-Setup.exe` for a PC with an ARM processor. It isn't code-signed, so [Windows warns about it](#install).

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/both-open-dark.png">
  <img src="docs/images/both-open-light.png" width="800" alt="Work and personal, both open: two example Claude accounts, the one you already use and the one you add, each marked as open">
</picture>

**Your second account in three steps**

1. [Install OmniGraft](#install) and choose **Add account**.
2. Pick the app and give the account a name, such as `work`.
3. Open it and sign in. For Claude, use your email address and the code it emails you, not Google or company sign-in.

Signed in with the emailed code, the new account leaves the one you already use as it is. Antigravity, Kimi and Grok are there too, but
signing in to extra accounts of them [isn't fully tested yet](#project-status).

**What you get**

- **Several accounts at once.** Open the normal desktop apps, or the `claude`, `codex`, `agy`, `kimi` and `grok` commands, as the account you choose. Of Kimi and Grok, only the command.
- **One place for your services.** Search the past conversations of Claude, ChatGPT, Antigravity, Kimi and Grok, and see what the tokens would cost. Also see which sessions wait for you.
- **Nothing goes to us.** You need no OmniGraft account. [Privacy](#privacy) lists what it reads and what it connects to.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/window-dark.png">
  <img src="docs/images/window-light.png" alt="The OmniGraft window, with its menu at the left and a list of example accounts, grouped by app, with what each has left">
</picture>

> [!IMPORTANT]
> OmniGraft is an [early version](#project-status), so read [Limits](#limits) before you add an account. It is unofficial:
> not affiliated with or endorsed by Anthropic, OpenAI, Google, Moonshot AI or xAI. Use it only with accounts that are yours, and follow each
> provider's terms.

[Install](#install) · [Quick start](#quick-start) · [Questions](#questions-people-ask-first) · [Limits](#limits) · [Privacy](#privacy) ·
[Roadmap](ROADMAP.md) · [Troubleshooting](docs/troubleshooting.md)

[![CI](https://github.com/Wacns-Projects/omnigraft/actions/workflows/ci.yml/badge.svg)](https://github.com/Wacns-Projects/omnigraft/actions/workflows/ci.yml)
[![Latest release](https://img.shields.io/github/v/release/Wacns-Projects/omnigraft)](https://github.com/Wacns-Projects/omnigraft/releases/latest)
[![Downloads by people](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2FWacns-Projects%2Fomnigraft%2Fnumbers%2Fdownloads.json)](docs/how-it-works.md#how-downloads-are-counted)
[![Stars](https://img.shields.io/github/stars/Wacns-Projects/omnigraft?style=flat&label=stars&color=blue)](https://github.com/Wacns-Projects/omnigraft/stargazers)
[![Licence: MIT](https://img.shields.io/badge/licence-MIT-blue)](LICENSE)

## Questions people ask first

**Can I use two Claude accounts at the same time on Windows?**
Yes. OmniGraft opens the normal Claude app once for each account, so both can be open at once. The same goes for ChatGPT.
An update of either app closes its open accounts. OmniGraft opens them again if it is running.

**Does it change the account I already use?**
No. It is listed as `default`, and OmniGraft doesn't move, change or remove it. Only take care with links from the browser: a
sign-in with Google, a company or an emailed link can end in your usual Claude. [Limits](#limits) says how to avoid that.

**Is it official?**
No. It has no connection with Anthropic, OpenAI, Google, Moonshot AI or xAI.

**Does it switch accounts when I reach a limit?**
No. A conversation stays with the account it started in, unless you copy it or continue it as another account yourself.

**Is there anything I should know about Claude's rules?**
Yes. To show what is left of your limits, OmniGraft uses the sign-in that Claude saved on your PC. Anthropic's rules don't clearly
allow this. You can turn it off for each account, as [Limits](#limits) explains.

**Why does Windows warn about the installer?**
It isn't code-signed. [Install](#install) shows how to check that the file is the one GitHub built from this source.

**How do I tell you that something went wrong?**
Ask in the [discussions](https://github.com/Wacns-Projects/omnigraft/discussions) or
[open an issue](https://github.com/Wacns-Projects/omnigraft/issues). It helps most to know whether your second account was still signed in the next day.

## Project status

OmniGraft is an early version. Its maker has signed in to extra accounts of Claude and ChatGPT, and the
usual accounts stayed signed in. For Antigravity that is still being tested. Few other people have tried
OmniGraft yet, so please read [Limits](#limits) first. For Claude, use the emailed code.
Kimi and Grok were not tried with real accounts yet, only with made-up ones.

| App | Two windows side by side | Signing in to an extra account |
|---|---|---|
| ChatGPT 26.1215 | Tested | Tested |
| Antigravity 2.36.0 | Tested | Being tested |
| Claude | Tested | Tested |
| Kimi Code and Grok Build | Only commands in a terminal | Not tested with a real account yet |

## Install

You need Windows 10 or 11, 64-bit, or Windows 11 on ARM, and at least one of Claude, ChatGPT, Antigravity, Kimi Code
or Grok Build.

1. Download `OmniGraft-<version>-win-x64-Setup.exe` from the
   [latest release](https://github.com/Wacns-Projects/omnigraft/releases/latest).
   For a PC with an ARM processor, such as a Snapdragon, take `OmniGraft-<version>-win-arm64-Setup.exe`.
2. Run it. It installs for your Windows account only and needs no administrator rights.

The installer is not code-signed, so Windows SmartScreen warns about it. Before you choose
**More info** and **Run anyway**, you can compare the download with `SHA256SUMS.txt` from
the same release:

```powershell
Get-FileHash .\OmniGraft-*Setup.exe -Algorithm SHA256
```

From 0.3.1, the [GitHub CLI](https://cli.github.com) can also prove that a file was built by this
project on GitHub:

```powershell
gh attestation verify (Get-Item .\OmniGraft-*Setup.exe) --repo Wacns-Projects/omnigraft
```

For 0.3.1, which was built before the project moved here, write `--owner wacns` instead of
`--repo Wacns-Projects/omnigraft`.

Prefer not to install? Download the portable zip, unpack the whole folder and run
`OmniGraft.exe`. The portable copy does not update itself.

### Updates

The installed app checks GitHub when it starts and looks for a new version every 15 minutes.
It downloads one by itself and installs it when you choose **Restart now**. On a metered
connection it asks before downloading. You can cancel a download or skip a version beside the button,
and choose in **Settings** how often it looks, or that it only does when you ask. Your accounts are kept.

Unless the window in front shows it already, a notification offers to install it, and the icon by the clock has a small dot.
In **Settings > Windows and updates** you can also turn on **Install updates by itself**. It is off at first.
It then installs when OmniGraft has been closed or minimized for 5 minutes, or left out of sight behind other windows for an hour, and nothing runs that it would cut off. It comes back the same way, without coming to the front.

If an `omnigraft` command is running in a terminal, finish it before you update.

## Quick start

1. Open OmniGraft from Start.
2. Choose **Add account**, pick the app and give the account a name, such as `work`.
3. Open it, and sign in inside the window that appears. **For Claude, use your email address
   and the code it emails you**, not Google or company sign-in. [Limits](#limits) says why.
   For ChatGPT you can also choose **Add and sign in**, which uses your browser.

### The `omnigraft` command

After installing, open a new terminal and type `omnigraft`. For this the installer adds one folder,
`%USERPROFILE%\.omnigraft\short-commands`, at the end of your own PATH. OmniGraft says so the first time
it opens. To take it out, turn off **Type omnigraft in every terminal** in **Settings > Windows and
updates**, or run `omnigraft alias omnigraft --remove`. No update or later installation adds it again.
It changes nothing when you already have short commands or another `omnigraft`.

The installer also adds one line to your PowerShell profile, where PowerShell reads one, so that Tab completes `omnigraft`. A second
switch there, **Complete omnigraft with Tab**, takes it out.

The portable copy adds nothing by itself. The same switch does it, or use the program directly:

- Installed: `%LOCALAPPDATA%\OmniGraft\current\cli\omnigraft.exe`
- Portable: `cli\omnigraft.exe` in the unpacked folder

To give an account a short command such as `claude-work`, or tie project folders to it, open **…** at
the account and choose **Short command and project folders…**.

```powershell
omnigraft add chatgpt work
omnigraft open chatgpt work
omnigraft run chatgpt work -- exec "explain this project"
omnigraft usage
```

The apps are called `claude`, `chatgpt`, `antigravity`, `kimi` and `grok`. A name can have up to 40
letters, digits, `-` and `_`.

| Command | What it does |
|---|---|
| `omnigraft list` | Shows every account, and which are open and signed in |
| `omnigraft add kimi side --folder D:\kimi` | Uses a data folder of Kimi or Grok that you made yourself as an account, where it is |
| `omnigraft login claude work` | Signs the `claude`, `codex`, `kimi` or `grok` command in to an account |
| `omnigraft close chatgpt work` | Asks the app to close. Add `--quit` to stop it for good |
| `omnigraft usage --watch` | Keeps the limits open in the terminal and up to date until Ctrl+C |
| `omnigraft limits claude work` | Shows which projects used each limit since its last reset, what one percent of it buys and how full earlier windows were. Asks no service. Add `--json` for other programs |
| `omnigraft resets` | Shows when limits reset and plans renew next, from what was last read |
| `omnigraft screen` | Accounts, limits and settings on one full screen in the terminal, for the keyboard |
| `omnigraft settings` | Shows the settings that can be changed here. `omnigraft settings theme dark` changes one, also while OmniGraft is open |
| `omnigraft update` | Looks for a new version. `omnigraft update install` has the open OmniGraft install it |
| `omnigraft check claude work --least 20` | For scripts: returns 0 when at least 20% of each general limit is left, 3 when it is less and 4 when that isn't known |
| `omnigraft statusline --setup` | Shows the lines to add to the settings of Claude Code or `agy`, to see your limits at the bottom of their terminal |
| `omnigraft mcp --setup` | Shows how Claude or Codex can look up your limits, tokens and costs when you ask them, and control OmniGraft if you allow it |
| `omnigraft service` | Shows the API services you added. `omnigraft service claude work openrouter` lets the command of an account use one instead of its sign-in, and `--off` goes back |
| `omnigraft with <service> <app> [<name>]` | The same as `run`, with that service for this one session |
| `omnigraft ask claude work --text "…"` | Gives the agent of an account one prompt without a window and prints its answer. It only reads, unless you add `--edit`. `--model` and `--thinking` choose how it answers. Add `--json` for other programs |
| `omnigraft tokens --week --by-model` | Counts tokens and their estimated cost. Add `--json` or `--csv` for other programs, or `--csv --out tokens.csv` for a spreadsheet file. Use `--out` instead of `>` in PowerShell, which can lose letters of other alphabets |
| `omnigraft tokens --from 2026-12-01 --to 2026-12-15 --project web-shop` | Counts only those days, both included, and that folder. `--model` counts one model. Repeat `--model` or `--project` for more than one |
| `omnigraft metrics` | Prints limits and token counts in the form that Prometheus and similar programs read |
| `omnigraft share <app> <name> <other>` | Lets two accounts of Claude, ChatGPT or Kimi show the same conversations of this PC, for going on with the other one. Alone, it lists which do, and `omnigraft unshare` ends it |
| `omnigraft linux <app> <name>` | Runs the command of Claude, Codex, Kimi or Grok inside Linux on Windows (WSL) as this account |
| `omnigraft resume <app> <name> <id>` | Continues a conversation in the folder you are in, as the account that holds it. Kimi and Grok do it only in the folder it belongs to. With `--copy`, as a new one, except in Antigravity, and for Claude with `--as <name>` as another account |
| `omnigraft programs` | Shows the programs that agents started and that still run although the session has ended. `omnigraft programs stop <number>` stops one after you agree. Add `--json` to the list for other programs |
| `omnigraft pc` | Shows what this PC used in 30 days and its limits. With `--others`, also your other computers from the window. `--json` is what another computer reads through `ssh` |
| `omnigraft stopped` | Shows the sessions that were cut off at work or stopped at a limit, and are open nowhere now. `omnigraft resume` continues one. Add `--json` for other programs |
| `omnigraft secrets` | Looks for keys and passwords left in conversations, on this PC alone, and shows them masked. Add `--json` for other programs. Returns 3 when it found something |
| `omnigraft agents` | Shows which sessions are working, have finished or wait for you. Add `--needs` for the memory and processor each needs, and `--json` for other programs |
| `omnigraft temp <app>` | Runs the app's command once in this folder without an account. Its sign-in, history and settings are deleted when it ends |
| `omnigraft hooks` | Shows for which accounts Claude Code or Codex can be answered in OmniGraft, or Claude Code sent messages. `omnigraft hooks remove` takes the entries for that out of their settings everywhere |
| `omnigraft web claude work artifacts` | Opens claude.ai in a browser only for that account, here at its artifacts. `chats`, `projects` and `usage` work too |
| `omnigraft shortcut chatgpt work` | Puts a shortcut on your desktop |
| `omnigraft rename chatgpt work client` | Renames an account |
| `omnigraft remove chatgpt work` | Takes an account off the list and keeps its files |
| `omnigraft import claude-graft` | Adds the profiles you made in Claude Graft |
| `omnigraft import codex-switcher` | Adds the accounts in Codex Account Switcher by name. `--with-logins` brings their logins too; stop using the Switcher for those accounts afterwards |
| `omnigraft import other-tools` | The same for codex-auth, caam, claude-swap, codex-switcher, CC Switch and Cockpit Tools. `--with-logins` brings the ChatGPT logins that codex-auth and caam keep |
| `omnigraft export my-accounts` | Saves your accounts in a file for another PC. `--with-logins` takes ChatGPT logins along behind a password; stop using those accounts here afterwards |
| `omnigraft import my-accounts.omnigraft-accounts` | Shows what is in such a file, or in the `auth.json` of Codex, and adds it after asking |
| `omnigraft commands` | Lists every copy of `claude`, `codex`, `agy`, `kimi` and `grok`, and how to update or remove it. Changes nothing. Add `--json` for other programs |
| `omnigraft status` | Shows whether Anthropic, OpenAI, Moonshot AI (Kimi) or xAI (Grok) reports a fault. Add `--json` for other programs |
| `omnigraft doctor [--names]` | Checks what is installed, looks for problems and says what to do about them. Names of accounts and your user folder show only with `--names` |
| `omnigraft completion powershell` | Prints the line for your profile that lets Tab complete commands, options and accounts |
| `omnigraft help` | Shows every command and option |

## Features

**Accounts**
- Open the desktop apps as any of your accounts, with several open at once.
- Run the `claude`, `codex`, `agy`, `kimi` and `grok` commands as an account you choose.
- Give each extra account its own taskbar button, icon, Start menu entry and desktop shortcut.
- Give accounts tags and notes, drag them into your own order and search.
- Choose several accounts to open, close, restart, refresh, tag or remove them together.
- Keep your own list of plans with their prices and renewal dates, and see the next 12 months.
- Bring in profiles from Claude Graft and accounts from Codex Account Switcher.
- Move accounts to another PC in a file, with ChatGPT logins behind a password if you want them.
- Start Claude Code's or Antigravity's own remote control on an account you choose.
- Open an account through a proxy that runs on your PC, or only while a network or VPN you chose is on.
- Run an app once in a temporary session that deletes its sign-in and history when it ends.

**Tools, projects and API services**
- See the connected tools (MCP servers), skills, commands, plugins and hooks of every account in one list, and add, test, copy or remove them.
- Find skills on GitHub, see all their files before you add one, and keep sets of tools, skills and commands for other accounts.
- Edit the instructions and memory files of an account, and the settings and permission rules of Claude Code.
- Keep your project folders in one list with names, colours and groups, and open them in Explorer, a terminal or your editor.
- Let the commands `claude`, `codex`, `kimi` and `grok` of an account use an API service such as OpenRouter, DeepSeek or Ollama, and go back to the sign-in at any time.

**Usage**
- See what is left of each limit and when it resets, where the service reports it.
- See each account's plan, and when a limit would run out at your current pace.
- Open a limit to see more about it, such as how long it runs and what it covers.
- Sort and filter accounts, and show them as a list, single lines or cards.
- See how each limit went over the last hours, days or weeks, with its resets, and save it as a
  spreadsheet file.
- Choose which apps and limits to show and in what order, keep some limits at the top, and choose how
  often they are read.
- See credits and extra spending, where Claude or ChatGPT reports them.
- Show the limits of Claude sign-ins that other tools keep in folders of their own, without changing them.
- Check every limit from a small panel near the clock, also with a shortcut key of your choice, or keep a small window with them on screen.
- Keep the limits open in a terminal, show them at the bottom of Claude Code or `agy`, and let a script ask whether enough is left.
- See when the maker of Claude, ChatGPT, Kimi or Grok reports a fault, with a link to its status page.
- See when limits reset and plans renew on one time line, and save the dates as a calendar file.
- Be told when a limit is low or used up, at levels you choose for each account, when you use it too fast, or once an account can be used again.
- Hold notifications back in quiet hours, choose their sound, or run a program of your own.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/panel-dark.png">
  <img src="docs/images/panel-light.png" width="470" alt="The panel near the clock, with the example accounts sorted by app and what is left of each limit">
</picture>

**Usage and cost**
- Count the tokens Claude Code, Codex, Antigravity, Kimi Code and Grok Build used on this PC, by day, account, model, project or chat,
  and open a chat to see each reply.
- Count the chats of other `.claude` and `.codex` folders on the PC too, such as those of an old one.
- Add up what all your computers used, and see the limits on your phone in your own network. Both are off until you set them up.
- See the tokens used since each limit last reset. Look closer at one limit: which projects used it, what one percent of it buys, and how full it was before.
- Compare the estimated cost of the last 30 days with the plan prices you typed in.
- Type a budget for the month or hours for a day and a week, and be told when they are used up.
- See which models, helpers, branches and tools cost the most, how fast models reply, and what could cost less.
- See a year of activity at a glance, with your streaks of days in a row.
- Look at today, the last 7 or 30 days, all time or your own dates, and at only some
  models or projects.
- See what they would cost through the API, how much came from the cache and how that
  compares with the period before. Correct a price, match a model's name
  or show costs in another currency at a rate you type.
- Save the figures as a spreadsheet file.
- Erase all counts and stop counting whenever you like.
- Make a picture of a period or a year to share, without names, emails or projects.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/tokens-dark.png">
  <img src="docs/images/tokens-light.png" width="800" alt="The page Usage and cost with example figures: the estimated price, tokens and budget, a chart of the days split by app, and where the use went">
</picture>

**Updates of Claude**
- See which version of Claude is installed.
- Have your accounts opened again when Claude updated itself and closed them.
- Install a newer Claude with one button, which closes your accounts and opens them again, or stop Claude from updating itself.

**The commands**
- Find every copy of `claude`, `codex`, `agy`, `kimi` and `grok` on the PC, see which one Windows uses, and update it in a terminal.
- Install one that is missing, and see when a newer version is out.

**The web**
- Open claude.ai or chatgpt.com as one of your added accounts, in your Edge or Chrome with a profile only for it.
- See the chats, projects and artifacts of each Claude account on claude.ai in OmniGraft's own window.

**Conversations**
- List the past conversations of Claude Code, Codex, Antigravity, Kimi Code and Grok Build on this PC in one list, by date, project or app.
- Search their titles, folders and text across all accounts, and open one at the place that was found.
- Read one with its replies, commands, file changes and pictures, jump between your prompts and find words in it.
- Resume a conversation in a terminal as the account whose folder holds it, also in another folder, or copy the command that does it.
- Copy a link to a conversation or to one step in it, which opens it in OmniGraft again. `omnigraft chat` does the same from a terminal.
- See which sessions of Claude Code, Codex, Kimi and Grok are working, have finished or wait for you, with their last steps, and go to their window.
- Keep the PC from going to sleep while they work, or for some hours.
- Be told when one waits for you, has finished or does something risky.
- Save a conversation as a web page or text, chosen steps as a picture, or copy steps as text.
- Delete conversations of Claude, ChatGPT, Kimi and Grok from this PC, and bring them back.
  Apart from that, OmniGraft never changes a conversation.
- Copy a conversation to another account of the same app, or take it to another PC in a file.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/conversations-dark.png">
  <img src="docs/images/conversations-light.png" width="800" alt="The page Conversations, listing example conversations by date, each with its account and time">
</picture>

**Working agents**
- See which sessions of Claude Code, Codex, Kimi and Grok work, have finished or wait for you, and go to their window.
- Be told when one waits or finishes, or does something you want to know of, such as opening a file with keys.
- Allow, deny or answer what Claude Code asks in a small window, without going to its own. Off until you turn it on.
- Send a message to a session of Codex or Claude Code that is open in a terminal. Drop a file on the session to hand it over. For Claude Code all of this is off until you turn it on.
- Chat with Claude Code, Codex, Kimi, Grok or Antigravity in OmniGraft itself, in tabs or two side by side.
- See whether the commands of an agent show what it says it did, and be asked before it starts helpers on a low limit.
- Work in terminals inside OmniGraft, in tabs or two side by side, with saved commands.
- Let an assistant look into a problem or a missing command, in a terminal where it asks before changes.
- Read and change the instructions and memory of OpenClaw and Hermes.
- Make agents of your own with a role, and a board with tasks for them. Each can work in a copy of the project.
- Give an agent a prompt at a time you choose, once or repeatedly, or after something happens.
- Keep the PC awake while they work.

**Dictation** (new, off until you turn it on)
- Hold a key, speak and let go, and the words are typed where the cursor is. Speech is recognised on your PC, after you download a speech model once.
  It was tried only with English computer voices so far, not with people or a microphone.

The account you already use in each app is listed as `default`. OmniGraft can open it, but
does not move, change or remove it. Only if you choose to answer Claude Code in OmniGraft for that account too, or to
send messages to its sessions, an entry for each is added to its settings, after asking.

## What each account keeps to itself

| App | Desktop app | Command | Still shared |
|---|---|---|---|
| Claude | Its data folder, which holds the sign-in | Its settings folder. The command has a sign-in of its own | Claude Code inside the desktop app may use your usual `.claude` folder |
| ChatGPT | Its data folder and its Codex folder | The same Codex folder as the desktop app | Your project folders |
| Antigravity | Its data folder, a home folder and a sign-in file | The same home folder and sign-in file | `.ssh`, git and npm settings, cloud and build tool folders, Desktop, Documents and Downloads |
| Kimi | Not opened by OmniGraft | Its data folder, which holds the sign-in | Your project folders |
| Grok | Not opened by OmniGraft | Its data folder, which holds the sign-in | Your project folders |

API keys set in your environment, such as `ANTHROPIC_API_KEY`, are not passed to
extra accounts, because some of them would be used instead of the account you chose.
The exception is Claude installed as a Windows package: Windows starts it with the
variables saved for your PC. By [its documentation](https://code.claude.com/docs/en/authentication)
the Claude app signs in with your account and doesn't use a saved `ANTHROPIC_API_KEY`
or `ANTHROPIC_AUTH_TOKEN`, unless it is set up for another provider.
**Settings > Help and about > Check for problems** names what is saved.

[How it works](docs/how-it-works.md) has the details.

## Limits

- **Not everything works with every app.** [What works with which app](docs/what-works.md) lists each feature for all five, with the reasons.
- **Kimi and Grok are new here.** OmniGraft opens their commands as an account, signs them in, counts their tokens and
  shows their conversations. It shows the limit of Grok as of when you last used it. It can't show the limits of Kimi yet,
  and doesn't open their desktop apps. Kimi's own web page opens only for accounts you added, not for the sign-in you already had. It was not tried with real accounts of the two yet.
- **Links from the browser go to your usual account at first.** Signing in to Claude with Google, a company or an emailed
  link ends in your browser, and Windows hands the answer to your usual Claude. An extra account then stays signed out, and
  your usual one may change account. Links that open ChatGPT, Antigravity or Claude Code use your usual
  one too. Turn on **Settings > Accounts and files > Links from your browser**, and OmniGraft asks which account is
  meant. Each has a switch of its own.
- **Antigravity accounts use a home folder of their own.** It links back to `.ssh`
  and similar folders. A tool that keeps its settings somewhere else in your home
  folder will not find them there.
- **Accounts are kept apart, not locked away.** Programs you run as one account can
  still read files belonging to another.
- **ChatGPT sets up a sandbox for the whole PC.** It asks for administrator permission
  to run OpenAI's `codex-windows-sandbox-setup.exe`. OmniGraft shares one setup between
  your ChatGPT accounts so it should ask only once. If it asks again for an extra
  account, choose **No**: each new setup changes passwords the other accounts rely on.
- **No automatic switching.** A conversation stays with the account it started in,
  even when that account reaches its limit.
- **Reading Claude's limits may not fit Anthropic's rules.** OmniGraft uses the sign-in that Claude saved on your PC and sends it
  only to Anthropic. [Anthropic's rules](https://code.claude.com/docs/en/legal-and-compliance) say such sign-ins are for its own apps, and don't
  clearly allow this. Decide for yourself: to stop it for an account, untick **Check this account’s usage**
  under **…**, **Colour, tags and note…**.
- **Usage can be unavailable.** Antigravity needs the `agy` command, which
  its app doesn't include ([get it from Google](https://antigravity.google/download)). ChatGPT needs `codex`,
  which comes with its app. A service can also change how it reports usage.
- **The cost is an estimate.** It uses the API list prices known when your version was
  made, unless you typed your own, and is not what your plan charges. It knows no prices for Gemini, and Antigravity often doesn't record which model answered.
- **Only conversations on this PC.** Chats on claude.ai and chatgpt.com aren't stored here, so they aren't listed.
  They can be read from the file those sites send when you ask for your data (**Conversations > Import**).
  Helper agents open from the conversation that started them. The list leaves them out, and a button searches those of Claude too.
- **App updates can break this.** OmniGraft depends on how each app stores its data.
- **Windows only.** There is no macOS or Linux version.

## Privacy

- OmniGraft has no server, no analytics and no account of its own.
- Your account list, settings and extra accounts are kept in
  `%USERPROFILE%\.omnigraft` on your PC. Outside it, OmniGraft adds only a
  Start menu entry for each extra account it can open, the desktop shortcuts you ask for and, if you
  turn it on, an entry to start with Windows.
  Velopack, which installs it, may also keep a log in `%LOCALAPPDATA%\velopack`.
- It reads the email address in the saved sign-ins of ChatGPT, Antigravity and Grok, and until when a ChatGPT
  plan is paid if it says so, to show them in the list. It does not send them anywhere. The sign-in of your usual
  Antigravity is one entry in Windows Credential Manager, and OmniGraft reads only that one. For Claude it shows
  only whether the account is signed in, where it can tell.
- The apps save their sign-ins in each account's folder there, and your tags and notes
  are plain text. Treat the `.omnigraft` folder as private, and do not share or upload it.
- Once a day, when something changed, OmniGraft saves a backup in `.omnigraft\backups` and keeps the last seven. This is on at first. A backup is a
  readable file with your choices in Settings and the names, tags and notes of your accounts, which can hold emails. It never has sign-ins, passwords or
  conversations, and is sent nowhere. Turn it off under **Settings > Backup and reset > Back up by itself**, and delete the files there if you don't want them.
- **Settings > Backup and reset > Several PCs** is off at first. If you turn it on, OmniGraft puts a readable file with some of your choices into the folder you choose,
  and your own cloud program sends it on. Accounts, sign-ins, emails and conversations are never in it. OmniGraft shows first what goes into it.
- A file you export has the names, tags and notes of your accounts, and anyone who has it can read them. ChatGPT
  logins go into it only if you ask, and then the whole file is encrypted with your password. OmniGraft sends the file
  nowhere and doesn't keep the password.
- If you choose a program of your own under **Settings > Notifications**, OmniGraft starts it each time it tells you something about a limit,
  and hands it the name of the account and the figures. What it does with them is up to that program.
- If you set up a messaging service there, each notification about a limit also goes to it, with the name you gave the account: `ntfy.sh` or your own ntfy server,
  `api.telegram.org`, `discord.com`, `hooks.slack.com` or a web address of your own. If you choose so, it also hears when an agent waits or has finished, without its conversation. It is off until you set one up.
- An API service that you add gets its own key and what you write to it, and nothing of your accounts. Your key is encrypted for your Windows account.
- If you turn on **On your phone…** under **Usage and cost > More**, OmniGraft shows a page with names, plans and limits to the devices you add in your own network. The page isn't encrypted and can change nothing.
- If you set up **Other computers…** there, each of them writes a file with the names of its accounts, limits and token counts into the folder you share, or gives the same through `ssh`.
- **Settings > Windows and updates > Stay offline** stops every connection below that OmniGraft makes itself, and the reading of limits. There you can also choose a
  proxy. Its password is encrypted for your Windows account and is in no backup.
- To check for updates, the installed app asks GitHub for this project's releases. As
  with any download, GitHub sees your IP address. Nothing about you or your accounts is
  added, and you can turn the check off.
- To show faults of the services, it reads the public pages `status.claude.com`, `status.openai.com`, `status.moonshot.cn` (Kimi) and `status.x.ai` (Grok), at most every 10 minutes and only while
  the list of accounts is on screen and has an account of that app. No sign-in and nothing about you or your accounts is sent; as with any page, its
  maker sees your IP address. This is on at first. Turn it off under **Settings > Limits > Faults of the services**.
  The health check asks the first two pages and GitHub once each time you start it, to see whether the internet works.
  `omnigraft status` also reads them, each time you run it, whatever is chosen there.
- **Look for a newer version** of Claude asks `claude.ai` and downloads from `downloads.claude.ai`, only when you choose it, or every 6 hours if you turned on **Update Claude while nothing is at work**. **Chats, projects and artifacts online…** shows claude.ai itself
  in a window, where you sign in once for each account. OmniGraft reads nothing from that page.
- While **Settings > Windows and updates > Commands…** is open, it asks the makers of the commands you have which version is out, at most once a day each.
- **Dictation** is off until you turn it on. It needs a speech model, a file of 60 or 190 MB, which OmniGraft downloads from
  `huggingface.co` only when you choose **Download**. That site, and any server it hands the download on to, sees your IP address, as with any download, and nothing about you or your
  accounts is added. The microphone is on only while you dictate. Sound and words stay on this PC: they are never sent or logged, and the words
  are saved only if you turn on **Keep what I dictate**. The words are typed into the program in front, and go to the clipboard only if you ask.
- To count tokens, it reads the records that Claude Code, Codex, Antigravity, Kimi Code and Grok Build keep on this PC.
  It saves only times, model names, project folders and numbers, never text from a chat,
  in `.omnigraft\tokens`. It looks in the folders of your accounts and in those you add under **Usage and cost > More > Other folders**, only
  on this PC, and changes nothing in them. This happens when you open **Usage and cost**, when a limit resets while
  it is open and when you run `omnigraft tokens`. If you type a budget for the month, it also happens in
  the background about once an hour, until the budget is reached or you turn its warning off. Nothing is sent anywhere. **Usage and cost > More > Erase and stop counting** deletes
  the counts, and OmniGraft then counts nothing until you turn it on again.
  Prices, the exchange rate, the budget you type and the folders you add are kept in `.omnigraft\tokens.json`.
- **Conversations** reads the titles, folders and text of the conversations that Claude Code, Codex, Antigravity, Kimi Code and Grok Build keep on this PC.
  It reads them when you open that page, **Agents** or a conversation, while **Keep the PC awake** waits for agents, and for the alerts, answers and copies you turn on in **Settings**. It reads only on this PC, and changes nothing unless you ask. No list, search or text of them is saved or
  written in a log, unless you save a conversation yourself with **Save as** or hand it over with **Continue in another app**; only how the list is grouped is remembered. There is one exception, for the moment of an update that installs by itself while
  the window is out of sight behind others: what you searched for and chose on each page is then kept in a small file on this PC, encrypted for your Windows account. It never has the text of a conversation,
  and OmniGraft deletes it as it starts again ([more](docs/how-it-works.md#updates-of-omnigraft)). What you copy goes to the Windows clipboard, whose
  history may keep it. Turn off **Settings > Conversations > Show conversations** to take **Conversations** and **Agents** out of the menu and close open conversations.
  **Usage and cost** still reads the same files for its counts, as described above.
  **Look for keys and passwords…** there, and `omnigraft secrets`, read all of them only when you ask. What is found is shown masked, sent nowhere and forgotten when you close the window.
  If you mark one as harmless, a code from which nobody can tell the key is kept in `.omnigraft\harmless.json`.
  While this is on, the installed app also tells Windows, for your user only, that it opens `omnigraft://` links. A link only shows a conversation that is
  on this PC.
  **Resume in a terminal** starts the tool's own command, which works with its service as usual and adds to the conversation.
- The subscriptions you type in are kept as plain text in `.omnigraft\subscriptions.json`: names, prices,
  dates, notes and the account each is for. Nothing in it is read from a service or sent anywhere.
- The names, groups and colours you give project folders, and the editor you choose, are kept as plain text in
  `.omnigraft\project-list.json`. Nothing is written into the folders.
- A picture of your usage holds no account names, emails, projects or folders. It is saved only
  where you choose, or copied to the clipboard, and OmniGraft sends it nowhere.
- If you connect Claude or Codex to OmniGraft, they send the figures they look up to their makers. It is off until you
  add it there.
- While agents work, OmniGraft notes which programs they started, in `.omnigraft\programs.json`: the program's name, number and
  start, those of the programs between it and the agent, and of the agent the app, number and start, the folder of its account, which has the account's name in it, and the folders and numbers of its sessions. What a program was started with isn't kept, and a program that has ended is taken out.
- When you take a stopped session off the list, `.omnigraft\stopped.json` keeps its app, the folder of its account, its ID and the time for 7 days.
- The last limits, plans and credits it read are kept in `.omnigraft\limits.json`, so they show at
  the next start. Past limits are kept for 90 days in `.omnigraft\history`, to draw them, and older ones are
  removed once a day while OmniGraft runs. A line holds the time,
  the limit's name, the percentage left, when it resets, which sign-in was used, the name of the plan and a short code
  that tells people, workspaces and organisations apart without naming them. You can clear them for each account,
  turn this off in **Settings**, or remove that folder to erase them all. A log of problems, without names, emails or folders, is in `.omnigraft\log.txt`, and you can turn it off. `.omnigraft\checks` holds
  when each account was last asked for, how long it is left alone and how often in a row the
  service asked for that, so that the app and the command together read it at most once a minute.
  Entries signed in to the same ChatGPT account have such a file together. It is named by a code
  made from the account's ID and email address, and says which entry's sign-in was used last.
  The last limits read of each account are there too, with short codes in place of the person and the sign-in, for the command.
  The folder holds the times for each Claude sign-in as well, for about a day, under a short code made from its access token, never the
  token itself.
- To read Claude usage, OmniGraft uses the access token Claude already saved on
  your PC and sends it only to `api.anthropic.com`. It never uses or changes the
  refresh token. The name of the plan is read from the same saved login. If the Claude app has
  logins that may be for different organisations, OmniGraft looks in the app's own
  `plan-usage-history.json` for the one in use. It never shows or sends which one that is. It
  saves a short code made from it, to notice when you change to another one. An account can
  have two of them, the app's and Claude Code's, and you can choose which one is used.
- Under **Settings > Accounts and files > Other folders** it can also show the limits of Claude sign-ins that other tools keep
  in folders of their own. It looks for `.claude…` folders in your user folder only when you open that
  window, and reads the sign-in in a folder only when you add it and to check its usage. The access token is used in the
  same way, only to ask `api.anthropic.com`. When you add a folder, its token is compared on this PC with those of your
  other Claude accounts, so that no sign-in is listed twice. Nothing is copied from the folder or changed in it.
- To read ChatGPT and Antigravity usage, it runs `codex` or `agy` as that account
  and reads the answer. Those programs contact their own services, and may renew
  their own saved sign-in as they do in normal use.

## Uninstall

Uninstalling removes the program. It does not remove your extra accounts, which
stay in `%USERPROFILE%\.omnigraft` with their sign-ins. To remove those too, do it
before you uninstall. The easiest way is **Settings > Backup and reset > Erase everything OmniGraft has stored**: it puts the accounts
and OmniGraft's own files into the Recycle Bin, and takes out its entries in Claude Code, Codex and Windows. Then quit OmniGraft and go on with step 3.
Or do it by hand:

1. For the portable copy, turn off **Start with Windows** in OmniGraft if you had
   turned it on, and run `cli\omnigraft.exe hooks remove` in its folder if you let Claude Code
   be answered or sent messages in OmniGraft. If you turned them on, also turn off **Complete omnigraft with Tab** and
   **Type omnigraft in every terminal** in **Settings > Windows and updates**. The installed copy does all this when it is uninstalled.
2. Remove each extra account and choose to put its files into the Recycle Bin, or run:

   ```powershell
   omnigraft remove chatgpt work --delete-data
   ```

   This takes that account's sign-in and local history along. They are gone for good
   once you empty the bin, or at once with `--for-good` in place of `--delete-data`. The
   profiles of accounts imported from Claude Graft stay with Claude Graft.
3. Uninstall OmniGraft from **Settings > Apps > Installed apps**. For the portable
   copy, quit it and delete its folder. Delete any account shortcuts still on your
   desktop.
4. If there is a file `hooks left behind.txt` in `%USERPROFILE%\.omnigraft`, first do what it says. Then
   delete what is left. Open **Command Prompt**, not PowerShell, and run:

   ```bat
   rd /s /q "%USERPROFILE%\.omnigraft"
   ```

   If `%LOCALAPPDATA%\velopack` has a log named after OmniGraft, delete that too. Other
   apps can have logs in the same folder.

> [!WARNING]
> Antigravity accounts contain links to your real `.ssh`, Documents, Desktop and
> other folders. The `rd` command above removes the links and leaves the real
> folders alone. Some other tools, including `Remove-Item -Recurse` in older
> PowerShell, can follow the links and delete your real files.

Your usual `default` accounts are not affected by any of this.

## Building from source

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download) or
newer.

```powershell
git clone https://github.com/Wacns-Projects/omnigraft.git
cd omnigraft
dotnet build OmniGraft.slnx
dotnet test OmniGraft.slnx
```

To make the installer and the portable zip in `artifacts\release`, use
[PowerShell 7](https://learn.microsoft.com/powershell/):

```powershell
.\tools\package.ps1
```

See [CONTRIBUTING.md](CONTRIBUTING.md) before you run a development copy, so that
it does not touch your real accounts.

## Roadmap

[ROADMAP.md](ROADMAP.md) shows what is done and what is planned for each version.
[The feature comparison](docs/features.md) shows which similar apps have each feature.

## Help and contributing

- **Something isn't working?** Start with [Troubleshooting](docs/troubleshooting.md), then
  open an [issue](https://github.com/Wacns-Projects/omnigraft/issues).
- **Found a security problem?** Follow [SECURITY.md](SECURITY.md) and don't open a public issue.
- **Have a question?** Ask in the [discussions](https://github.com/Wacns-Projects/omnigraft/discussions).
- **Want to help?** [CONTRIBUTING.md](CONTRIBUTING.md) shows what helps most and how to begin. It doesn't have to be code.

## Credits

OmniGraft builds on two MIT-licensed projects:

- [Claude Graft](https://github.com/aaditya-v-more/claude-graft) by Aaditya Vitthal
  More, for running Claude profiles side by side and reading Claude's usage.
- [Codex Account Switcher](https://github.com/liuzhao1225/codex-account-switcher) by
  liuzhao1225, for reading Codex usage.

Their licences are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Licence

[MIT](LICENSE). Claude, ChatGPT, Codex, Antigravity, Kimi and Grok are names of their owners'
products and are used here only to say what OmniGraft works with.
