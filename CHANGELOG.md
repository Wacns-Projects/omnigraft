# Changelog

Versions follow [Semantic Versioning](https://semver.org).

## 0.3.1

- Checking for updates now answers beside the **Check now** button, which becomes
  **Restart now** when an update is ready.
- **What's new**, beside the version, shows the changes of every version. After an update
  it says which version you now have.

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
