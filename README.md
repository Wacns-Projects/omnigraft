# OmniGraft

Use several Claude, ChatGPT/Codex and Antigravity accounts on one Windows PC, all
signed in and open at the same time. Each account gets its own copy of the app's
data, so there is no signing out and in to change account.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/window-dark.png">
  <img src="docs/images/window-light.png" alt="The OmniGraft window, listing example Claude and ChatGPT accounts with the usage left on each">
</picture>

> [!IMPORTANT]
> OmniGraft is unofficial. It is not affiliated with or endorsed by Anthropic,
> OpenAI or Google. Use it only with accounts that are yours, and follow each
> provider's terms. That is your responsibility.

## Status

This is an early version. What has been checked so far:

| | Two windows side by side | Signing in to an extra account |
|---|---|---|
| ChatGPT 26.1215 | Tested | Still being checked |
| Antigravity 2.36.0 | Tested | Still being checked |
| Claude | Not yet tested with OmniGraft | Still being checked |

"Still being checked" means we have not confirmed that signing in to an extra
account always leaves your usual account signed in. Read [Limits](#limits) first.

## What it does

- Opens a desktop app as any of your accounts, with several open at once.
- Runs `claude`, `codex` or `agy` as an account you choose.
- Shows how much of each account's limits is left, where the service reports it.
- Shows each account's plan, where the service says it, and when a limit would run out
  at your current pace.
- Opens a small panel with every limit from its icon near the clock, which can show a
  percentage too.
- Warns you when a limit is running low or used up, and tells you when it is back.
- Keeps accounts in the order, groups and notes you choose, with a search.
- Puts a desktop shortcut for an account on your desktop.
- Gives each extra account its own taskbar button, icon and Start menu entry, and each
  open extra ChatGPT account its own icon near the clock.
- Uses profiles you already made in Claude Graft, where they are, and adds the accounts in
  Codex Account Switcher, with their logins if you want.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/panel-dark.png">
  <img src="docs/images/panel-light.png" width="470" alt="The panel near the clock, with a bar for each limit of each account">
</picture>

The account you already use in each app is listed as `default`. OmniGraft opens it
but does not move it, change it or remove it.

## Install

You need 64-bit Windows 10 or 11, and the apps you want to use: Claude,
ChatGPT or Antigravity.

1. Download `OmniGraft-<version>-win-x64-Setup.exe` from
   [Releases](https://github.com/wacns/omnigraft/releases).
2. Run it. It installs for your Windows account only and does not need
   administrator rights.

The installer is not code-signed, so Windows SmartScreen will warn you about it.
Before you choose **More info** and **Run anyway**, you can check the download
against `SHA256SUMS.txt` from the same release:

```powershell
Get-FileHash .\OmniGraft-*-Setup.exe -Algorithm SHA256
```

There is also a portable zip. Unpack the whole folder and run `OmniGraft.exe`.

Once installed, OmniGraft looks for a new version on GitHub when it starts and twice
a day, downloads it, and tells you when it is ready. It installs it only when you
choose **Restart now**. Finish any `omnigraft` session in a terminal first.
Your accounts are kept. On a metered connection it asks before downloading. You can
turn the download or the whole check off in **Settings**. The portable copy does not update itself.

`OmniGraft-<version>-full.nupkg` and `releases.win.json` in a release are for this
check. You don't need to download them.

### The `omnigraft` command

The installer does not add the command to your PATH. It is here:

- Installed: `%LOCALAPPDATA%\OmniGraft\current\cli\omnigraft.exe`
- Portable: `cli\omnigraft.exe` in the unpacked folder

To type just `omnigraft`, open Start, search for "Edit environment variables for
your account", and add that `cli` folder to `Path`. Add the `cli` folder, not the
one above it, which holds the desktop app under the same name.

## Quick start

With the app:

1. Open OmniGraft from Start.
2. Add an account, choose the app and give it a name such as `work`.
3. Open it, and sign in inside the window that appears. For Claude, use your email
   address and the code it emails you, not Google or company sign-in.
   [Limits](#limits) says why.

With the command:

```powershell
omnigraft add chatgpt work
omnigraft open chatgpt work
omnigraft run chatgpt work -- exec "explain this project"
omnigraft usage
```

The apps are called `claude`, `chatgpt` and `antigravity`. A name can have up to 40
letters, digits, `-` and `_`. Other commands:

| Command | What it does |
|---|---|
| `omnigraft list` | Shows every account, and which are open and signed in |
| `omnigraft login claude work` | Signs the `claude` or `codex` command in to an account |
| `omnigraft close chatgpt work` | Asks the app to close. Add `--quit` to stop it for good |
| `omnigraft shortcut chatgpt work` | Puts a shortcut on your desktop |
| `omnigraft rename chatgpt work client` | Renames an account |
| `omnigraft remove chatgpt work` | Takes an account off the list and keeps its files |
| `omnigraft import claude-graft` | Adds the profiles you made in Claude Graft |
| `omnigraft import codex-switcher` | Adds the accounts in Codex Account Switcher by name. `--with-logins` brings their logins too; stop using the Switcher for those accounts afterwards |
| `omnigraft doctor` | Checks what is installed and what OmniGraft can find |
| `omnigraft help` | Shows every command and option |

## What is separated

| App | Desktop app | Command | Still shared |
|---|---|---|---|
| Claude | Its data folder, which holds the sign-in | Its settings folder. The command has a sign-in of its own | Claude Code inside the desktop app may use your usual `.claude` folder |
| ChatGPT | Its data folder and its Codex folder | The same Codex folder as the desktop app | Your project folders |
| Antigravity | Its data folder, a home folder and a sign-in file | The same home folder and sign-in file | `.ssh`, git and npm settings, cloud and build tool folders, Desktop, Documents and Downloads |

API keys set in your environment, such as `OPENAI_API_KEY`, are not passed to
extra accounts, because they would be used instead of the account you chose. The
exception is Claude installed as a Windows package: Windows starts it with the
variables saved for your PC, so Claude Code inside it may use a saved
`ANTHROPIC_API_KEY`. OmniGraft warns you when it finds one.

[How it works](docs/how-it-works.md) has the details.

## Limits

- **The installer is not code-signed.** Windows SmartScreen will warn about it.
- **Do not use Google or company sign-in for an extra Claude account.** They finish
  in your browser, which opens a `claude://` link, and Windows gives that link to
  your usual Claude. The extra account then stays signed out, and your usual one may
  change account. A sign-in link in an email can go the same way. Closing the usual
  Claude first is not expected to help, because Windows would open it again. We have
  not tested this with OmniGraft, nor whether `codex://` links do the same.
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
- **Usage can be unavailable.** ChatGPT needs the `codex` command and Antigravity
  needs the `agy` command. A service can also change how it reports usage.
- **App updates can break this.** OmniGraft depends on how each app stores its data.
- **Windows only.** There is no macOS or Linux version.

## Privacy

- OmniGraft has no server, no analytics and no account of its own.
- Your account list, settings and extra accounts are kept in
  `%USERPROFILE%\.omnigraft` on your PC. Outside it, OmniGraft adds only a
  Start menu entry for each extra account, the desktop shortcuts you ask for and, if you
  turn it on, an entry to start with Windows.
  Velopack, which installs it, may also keep a log in `%LOCALAPPDATA%\velopack`.
- It reads the email address in a ChatGPT account's saved sign-in to show it in the
  list. It does not send it anywhere. For Claude and Antigravity it shows only whether
  the account is signed in, where it can tell.
- Groups and notes you write are kept there as plain text.
- The apps save their sign-ins in each account's folder there. Treat that folder
  as private, and do not share or upload it.
- To check for updates, the installed app asks GitHub for this project's releases. As
  with any download, GitHub sees your IP address. Nothing about you or your accounts is
  added, and you can turn the check off.
- To read Claude usage, OmniGraft uses the access token Claude already saved on
  your PC and sends it only to `api.anthropic.com`. It never uses or changes the
  refresh token. The name of the plan is read from the same saved login.
- To read ChatGPT and Antigravity usage, it runs `codex` or `agy` as that account
  and reads the answer. Those programs contact their own services, and may renew
  their own saved sign-in as they do in normal use.

## Uninstall

Uninstalling removes the program. It does not remove your extra accounts, which
stay in `%USERPROFILE%\.omnigraft` with their sign-ins. To remove those too, do it
before you uninstall:

1. For the portable copy, turn off **Start with Windows** in OmniGraft if you had
   turned it on. The installed copy does this when it is uninstalled.
2. Remove each extra account and choose to delete its files, or run:

   ```powershell
   omnigraft remove chatgpt work --delete-data
   ```

   This also deletes that account's local history, and it cannot be undone. The
   profiles of accounts imported from Claude Graft stay with Claude Graft.
3. Uninstall OmniGraft from **Settings > Apps > Installed apps**. For the portable
   copy, quit it and delete its folder. Delete any account shortcuts still on your
   desktop.
4. Delete what is left. Open **Command Prompt**, not PowerShell, and run:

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

## Build from source

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download) or
newer.

```powershell
git clone https://github.com/wacns/omnigraft.git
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

[ROADMAP.md](ROADMAP.md) lists what is done, what comes in each version and what is
not going to be built. [Every feature, compared](docs/features.md) shows where the list
comes from.

## Help

Start with [Troubleshooting](docs/troubleshooting.md). To report a security
problem, see [SECURITY.md](SECURITY.md).

## Credits

OmniGraft builds on two MIT-licensed projects:

- [Claude Graft](https://github.com/aaditya-v-more/claude-graft) by Aaditya Vitthal
  More, for running Claude profiles side by side and reading Claude's usage.
- [Codex Account Switcher](https://github.com/liuzhao1225/codex-account-switcher) by
  liuzhao1225, for reading Codex usage.

Their licences are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Licence

[MIT](LICENSE). Claude, ChatGPT, Codex and Antigravity are names of their owners'
products and are used here only to say what OmniGraft works with.
