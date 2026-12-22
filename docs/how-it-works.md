# How OmniGraft works

Each desktop app keeps its sign-in, settings and history in folders on your PC.
OmniGraft starts the same installed app with different folders for each account. It
does not change the apps, and it does not copy sign-ins between accounts.

## Where things are

    %USERPROFILE%\.omnigraft\
      accounts.json                       the list of accounts
      settings.json                       the desktop app's settings
      defaults.json                       groups and notes of the default accounts
      profiles\<app>\<name>\data          the desktop app's data
      profiles\<app>\<name>\home          settings and sign-in for the command

Set the `OMNIGRAFT_HOME` environment variable to keep all of this somewhere else.

Renaming an account changes its name in the list, not its folder. An account
imported from Claude Graft keeps its data where Claude Graft put it, so both tools
can open it.

OmniGraft uses your user folder and not AppData because Windows gives some apps a
private copy of AppData. If one of those started OmniGraft, the accounts would end
up in that private copy.

## What each app is given

| App | Desktop app | Command |
|---|---|---|
| Claude | `--user-data-dir` | `CLAUDE_CONFIG_DIR` |
| ChatGPT | `--user-data-dir`, `CODEX_ELECTRON_USER_DATA_PATH` and `CODEX_HOME` | `CODEX_HOME` |
| Antigravity | `--user-data-dir`, a home folder of its own and `AGY_CLI_FORCE_FILE_TOKEN_STORAGE=1` | The same home folder and variable |

### Claude

When Claude is installed as a Windows package, Windows has to start it, and
Windows does not pass environment variables along. The desktop app still gets its
own data folder, but Claude Code inside it may use your usual `.claude` folder.
Claude Code run with `omnigraft run claude <name>` always uses the account's own.

### Antigravity

Antigravity normally keeps one sign-in for the whole PC in Windows Credential
Manager. The variable above makes it use a file instead, so each account can have
its own.

It also keeps its state under your home folder, so each account needs a home folder
too. OmniGraft links these folders back to your real ones, if you have them:

`.ssh`, `.gnupg`, `.aws`, `.azure`, `.kube`, `.docker`, `.config`, `.cargo`,
`.rustup`, `.nuget`, `.dotnet`, `.m2`, `.gradle`, `go`, `source`, `Desktop`,
`Documents` and `Downloads`

If OneDrive or you moved Desktop or Documents, the link goes to where Windows says
they are now.

Git and npm are pointed at your real `.gitconfig` and `.npmrc`. Anything saved in a
linked folder is saved in the real one.

## Environment variables

These are removed when OmniGraft starts an extra account, or a desktop app, because
they could answer for the wrong account. This does not cover a desktop app that
Windows itself has to start, which is Claude installed as a Windows package and the
`default` ChatGPT. Those get the variables saved for your PC. OmniGraft warns you
before it opens an extra Claude account if one of them is a key or an address.

- Variables that begin with `ANTHROPIC_`, `OPENAI_`, `GEMINI_`, `GOOGLE_GEMINI_`,
  `CLAUDE_`, `CODEX_`, `AGY_`, `ANTIGRAVITY_` or `JETSKI_`. These hold API keys, but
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

ChatGPT gives its icon near the clock a fixed ID, so Windows shows that icon for only
one copy, and the others have none. While OmniGraft runs, it adds an icon of its own
for each open extra ChatGPT account.

## ChatGPT's sandbox

ChatGPT can run commands as two restricted Windows users, `CodexSandboxOffline` and
`CodexSandboxOnline`. There is one pair for the whole PC. Setting them up needs
administrator permission and gives them new passwords, which are saved only in the
profile that asked. The other profiles' saved passwords then stop working.

Each time an extra ChatGPT account opens, OmniGraft copies the latest setup into it
from your usual ChatGPT or another extra account. It never changes the usual one.

ChatGPT also lets those two users read most folders in your home folder. OmniGraft
refuses them its own folder, except the parts of a ChatGPT profile that commands need.
They can't read the saved logins.

## Usage

- **Claude:** reads the access token the app or command saved, and asks
  `api.anthropic.com`. If the token has expired, open that Claude once to renew it.
  OmniGraft does not renew it, because each refresh token works once and using it
  would sign Claude out.
- **ChatGPT:** starts `codex app-server` as the account and asks it.
- **Antigravity:** runs `agy` with its `/usage` command as the account. For an extra
  account this waits until a saved sign-in is found or you choose Refresh, because
  `agy` could otherwise start a sign-in. A version of `agy` too old to know the
  command answers it as a question, which uses a little quota, so OmniGraft does not
  ask it again until it is updated or OmniGraft is restarted.

If `codex` or `agy` takes too long, OmniGraft stops waiting but gives it a minute to
finish, so that a sign-in it is renewing is not lost.

## Safety

- The `default` account cannot be renamed or removed.
- Removing an account keeps its files unless you ask to delete them, and is refused
  while the account is open. If a file is in use, nothing is deleted.
- Deleting never follows a link out of the account's folder, and never touches a
  folder that belongs to another tool.
- If `accounts.json` cannot be read, OmniGraft changes nothing until it is fixed.
