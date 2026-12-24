# Security

## Reporting a problem

Please do not open a public issue. Use **Report a vulnerability** on the
[Security page](https://github.com/Wacns-Projects/omnigraft/security) of the repository. If
that button is not there, open an issue that only asks for a private way to get in
touch, with no details.

Say which version you use, what happens and how to reproduce it. Never send a real
token, sign-in file or the contents of `.omnigraft`.

Only the latest version gets security fixes.

## What matters most

- A sign-in token being shown, logged or sent anywhere except the service that
  issued it.
- One account's sign-in being used for another.
- OmniGraft changing or signing out a `default` account.
- Deleting or writing files outside OmniGraft's own folder.

## What OmniGraft connects to

- `api.anthropic.com`, to read Claude's limits with the access token Claude saved. No other address gets it.
- GitHub, to look for and download new versions. You can turn that off in **Settings**.
- `status.claude.com` and `status.openai.com`, public pages that tell of faults of the services. No sign-in and nothing about you or your accounts
  is sent. This is on at first and only while the list of accounts is on screen. Turn it off under **Settings > Limits > Faults of the services**.
  `omnigraft status` also reads them, each time you run it, whatever is chosen there.
- `huggingface.co`, to get the speech model for dictation, only when you choose **Download** under **Settings > Dictation**. It may pass the download on to
  another server. No sign-in and nothing about you or your accounts is sent.

For ChatGPT and Antigravity it runs their own commands, `codex` and `agy`, which contact their services themselves.
Other programs that you start from OmniGraft, such as an app, a browser or the update of a command, make connections of their own.

## What OmniGraft does not protect against

Accounts are kept apart so they can be used side by side. This is not a security
barrier: any program running as your Windows user can read every account's files.
Anyone who can sign in to your Windows account can use them too.

**Settings > Agents > Answer agents here** lets you allow what an agent wants to run. A program running as your
Windows user can fake such a question, or an answer to one. It could change the settings of Claude Code or Codex just as well.

**Settings > Notifications > Program…** starts a program you chose, with your rights. It can be chosen only there, but it is kept in
`.omnigraft\settings.json`, which a program running as your Windows user could change.

**Settings > Dictation**, off until you turn it on, types into the program in front. It refuses a box that its program marks as one for a
password, a button, a list, a page that is only for reading, and a window with more rights than OmniGraft. Not every program tells these things, so don't dictate where a password goes.
The speech model comes from `huggingface.co` when you ask for it. That site may pass the download on to another server. After the download the file is
kept only if it is exactly the one OmniGraft expects (SHA-256). It isn't checked again later, except for its size.

Antigravity sign-ins for extra accounts are kept in a file and not in Windows
Credential Manager. Do not share, sync or upload `%USERPROFILE%\.omnigraft`.

A file from **Settings > Accounts and files > Export** with ChatGPT logins is encrypted (AES-256-GCM, with a key made from the password by
PBKDF2-SHA256 in 600,000 rounds). Whoever has the file can try passwords as often as they like, so use the one OmniGraft
suggests or one just as hard to guess. Import only files you made: a login somebody else gives you is their account, and
they can see what is done in it.

Releases are not code-signed. Download them only from this repository and check them
against `SHA256SUMS.txt`.
