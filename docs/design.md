# OmniGraft design

This is the original design, from December 2026, kept for its reasons. Some of it has
changed since: see [How it works](how-it-works.md) for how OmniGraft works today and the
[roadmap](../ROADMAP.md) for what is planned.

## Why

People with several Claude, ChatGPT/Codex or Antigravity accounts have to log out
and in to change account. OmniGraft gives each account its own copy of the app's
data, so all of them stay signed in and can be open together.

## Goals

- Windows app and command line covering Claude, ChatGPT/Codex and Antigravity.
- Add, open, close, rename and remove accounts; run each vendor's CLI as an account.
- Five-hour and weekly usage per account, where the service reports it.
- Import accounts already set up in Claude Graft.

## Non-goals for the first version

- macOS and Linux.
- Moving a running conversation to another account when one hits its limit.
- Swapping the default login in place (see "Approaches").

## Anti-goals

- Never sign the user out of an account they already use.
- Never write to a vendor's default profile, or delete a folder OmniGraft did not make.
- Never send a token anywhere except the service that issued it.

## Approaches

1. **Separate profiles (chosen).** Each account has its own data folder and
   signs in once. Nothing is shared, so nothing can be overwritten.
   A login that is exported to a file is moved, not shared: its checks stop here, and it is written over another only where that is an older copy of it, or the person chose so.
2. **Swap the saved login.** One app, with credentials copied in and out. Needs a
   restart for every change, and OpenAI rotates refresh tokens, so two copies of a
   login eventually sign one of them out. Left out.
3. **Fork Claude Graft.** Mature, but built around Claude's internals throughout.

## How each app is separated

Checked against ChatGPT 26.1215, Antigravity 2.36.0 and agy 1.5.20.

| App | Desktop | Command line |
|---|---|---|
| Claude | `--user-data-dir`, through package activation when installed as MSIX | `CLAUDE_CONFIG_DIR` |
| ChatGPT | `CODEX_ELECTRON_USER_DATA_PATH`, `CODEX_HOME` and `--user-data-dir` together | `CODEX_HOME` |
| Antigravity | `--user-data-dir`, a home folder of its own, `AGY_CLI_FORCE_FILE_TOKEN_STORAGE=1` | the same home folder and variable |

Antigravity keeps its login in one Credential Manager entry for the whole PC. The
variable moves it to a file. Its state lives under the home folder, so the home
folder has to move too: without that, a new profile's first-run wizard copies the
real `.gemini\antigravity` folder. The moved home links back to `.ssh`, `.aws`
and similar folders, and git and npm are pointed at the real config files.

## Storage

`%USERPROFILE%\.omnigraft`, not AppData: a packaged app that starts OmniGraft
would have its AppData writes redirected into a private copy.

    accounts.json
    tags.json                          tags after the first one, which an older version would drop from accounts.json
    terminal.json, starts.json         the chosen terminal, and folder, options and variables of accounts, apart for the same reason
    profiles\<provider>\<name>\data    desktop data folder
    profiles\<provider>\<name>\home    CODEX_HOME, CLAUDE_CONFIG_DIR or home folder

## Safety rules

- A profile is matched by its exact `--user-data-dir`, never by process name alone.
- Removing an account keeps its files unless asked, refuses while it is open, and
  never follows a link out of the profile.
- An unreadable `accounts.json` stops every write.
- API keys in the environment are not passed on, since they would override the account.

## Order of work

1. Core and command line.
2. Check that signing in to an extra ChatGPT and Antigravity leaves the default
   accounts alone.
3. Tray app and window, shortcuts, alerts, installer.
