# Troubleshooting

Start with:

```powershell
omnigraft doctor
```

It shows which apps and commands OmniGraft can find, looks for problems and says
what to do next about each. **Settings > Help and about > Check for problems** does
the same in the window. See [Checking for problems](how-it-works.md#checking-for-problems).

## Windows says the installer is not recognised

The installer is not code-signed, so SmartScreen warns about it. Check the file
against `SHA256SUMS.txt` from the same release before you run it.

## "omnigraft" is not recognised

Open a new terminal first: one that was open while you installed doesn't know the command yet.

Then look at **Settings > Windows and updates > Type omnigraft in every terminal**, and turn it on.
It is off when OmniGraft was installed before version 0.7.23 and only updated since, for the portable copy, after you took the command away, and when you had short commands
before you installed it. If another `omnigraft` is in the way, it is named there. See
[The omnigraft command](../README.md#the-omnigraft-command).

With `OMNIGRAFT_HOME`, OmniGraft leaves your PATH alone and the switch is off. Add the folder that is named there to
your PATH yourself.

If typing `omnigraft` opens the desktop window, PATH points at the main folder.
Change it to the `cli` folder inside.

## Signing in to an extra account opens or changes the usual one

Your browser probably sent the sign-in link to the usual copy of the app. Windows
gives these links to one copy, whichever asked. Closing the usual copy is not
expected to help, because Windows would open it again for the link.

1. Open the usual copy and check which account it is signed in to. If it changed,
   sign in to your usual account there again.
2. Open the extra account from OmniGraft and sign in again. For Claude, use your email
   address and the code it emails you, not Google or company sign-in.

If your usual account was signed out, please report it with the app's version.

## Your browser signs in as the wrong person

The browser is probably already signed in to the provider. Sign out there, or use a
private window or another browser profile for the sign-in page.

## "isn't installed"

OmniGraft looks for the Windows desktop app and the command in their usual places.
The command is also looked for on your PATH. Except for `codex`, only an `.exe` counts, so a
command installed through npm may not be found. Install the provider's Windows version.

- `codex` comes with the ChatGPT app, so installing or updating the app is enough.
- `agy` doesn't come with the Antigravity app. Get Antigravity CLI from
  [Google's download page](https://antigravity.google/download). Sign in to it once if it asks.

## "Kimi Code (command not found)", but Kimi is open

The Kimi app for Windows and Kimi Code are two programs, each with its own sign-in. Accounts in OmniGraft are of
Kimi Code, the command `kimi`. OmniGraft finds the app and says so, but can't open it as an account yet.
**Settings** > **Commands** has the line that installs Kimi Code, and **Add account** has a button that leads there.
Nothing is installed by itself. Grok is the same: its accounts are of Grok Build, the command `grok`.

## An account says "Open, hidden"

ChatGPT keeps running when you close its window with the X, and other apps may too.
Choose **Show** to get the window back, or
**…** > **Quit** to stop it completely. While OmniGraft runs, each open extra
ChatGPT account also has an icon near the clock with the same two choices.

**…** > **Close** in OmniGraft stops an account completely, without hiding it first.

## Usage cannot be read

- **Claude:** if it says the login has expired, open that Claude once and try again.
  If it names Claude Code, use Claude Code once as that account instead. You can also
  choose the other sign-in under **…**, **Colour, tags and note**.
  If it says there were too many checks, wait a few minutes.
- **ChatGPT:** the `codex` command must be installed and the account signed in with
  a ChatGPT plan, not an API key.
- **Antigravity:** the `agy` command must be installed, up to date and signed in. For
  an extra account, choose **Refresh usage** once after you sign in. Until then OmniGraft
  may not be able to tell that you did, and does not ask by itself.
  If it says that the saved sign-in couldn't be used, check the internet connection first. The figures come back
  by themselves. Sign in again only if the connection works and the message stays.

## accounts.json can't be read

Nothing was changed. Rename `%USERPROFILE%\.omnigraft\accounts.json` to keep a copy,
then fix it or restore it from a backup. Without the file, OmniGraft starts with an
empty list. The account folders are still in `profiles`.

## You removed an account and want it back

Unless you chose to delete its files, they are still in
`%USERPROFILE%\.omnigraft\profiles`. Adding an account with the same name makes a
new, empty folder. OmniGraft does not reuse the old one by itself.

## Something is missing in Antigravity

An extra Antigravity account has its own home folder, linked to
[some of your real folders](how-it-works.md#antigravity). A tool that keeps its
settings elsewhere in your home folder will not find them. Do not delete the
account's folder by hand to start again, because of those links. Use
`omnigraft remove antigravity <name> --delete-data`.

## Reporting a problem

Choose **Show report** under **Settings > Help and about**. It shows all that you would
share, without names, emails or folders, and can open an issue on GitHub with it filled in.

If the window doesn't open, use the output of `omnigraft doctor` instead. It has a short
code for each account and `%USERPROFILE%` for your user folder. A folder elsewhere, such as
one you chose with `OMNIGRAFT_HOME`, is shown as it is. Don't share the output of
`omnigraft doctor --names`, which has the names of your accounts and your Windows user name.
Leave out tokens, emails and the contents of `.omnigraft`.
