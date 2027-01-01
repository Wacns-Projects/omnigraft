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

**Settings > Windows and updates > Stay offline** stops all of this. A test looks through the compiled code, so that no connection can be added past that switch.

- `api.anthropic.com`, to read Claude's limits with the access token Claude saved. No other address gets it.
- GitHub, to look for and download new versions. You can turn that off in **Settings**.
- `status.claude.com`, `status.openai.com`, `status.moonshot.cn` (Kimi) and `status.x.ai` (Grok), public pages that tell of faults of the services. No sign-in and nothing about you or your accounts
  is sent. This is on at first and only while the list of accounts is on screen and has an account of that app. Turn it off under **Settings > Limits > Faults of the services**.
  `omnigraft status` also reads them, each time you run it, whatever is chosen there. If you let Claude or Codex look up your usage, they can have them read too, at most every 10 minutes
  for each session, and not while this is off.
  The health check under **Settings > Help and about** and `omnigraft doctor` ask the first two of these pages and the file for updates on GitHub each time you start them, whatever is chosen, to test the connection.
- `api.github.com` and `raw.githubusercontent.com`, for skills, only when you look for one, open one or look for its newer version. GitHub gets the words you typed or the address of the skill. No sign-in and nothing else about you or your accounts is sent.
- npm (`registry.npmjs.org`) and the public files of the makers that say which version of their command is out: `downloads.claude.ai`, `releases.openai.com`,
  `antigravity-cli-auto-updater-974169037036.us-central1.run.app` (Google), `code.kimi.ai` and `x.ai`. Only while **Settings > Windows and updates > Commands…** is open, for the commands you have, and at most
  once a day each. No sign-in and nothing about you, your accounts or your version is sent.
- `claude.ai` and `downloads.claude.ai`, to find and download a newer Claude, only when you choose **Look for a newer version**, or every 6 hours after you turned on **Update Claude while nothing is at work**, which is off at first. No sign-in and nothing about you or your accounts is sent.
- claude.ai in OmniGraft's own window, only while you have **Chats, projects and artifacts online…** open. That is the site itself, with a web sign-in that you make there. OmniGraft reads nothing from the page.
- `huggingface.co`, to get the speech model for dictation, only when you choose **Download** under **Settings > Dictation**. It may pass the download on to
  another server. No sign-in and nothing about you or your accounts is sent.
- A messaging service, only after you set one up under **Settings > Notifications**: `ntfy.sh` or your own ntfy server, `api.telegram.org`, `discord.com`, `hooks.slack.com` or a web address of your own.
  It gets the title and text of each notification about a limit, with the name you gave the account, and nothing else. If you choose so, it also gets that an agent waits or has finished, without its conversation. Only `https` is accepted, except for an address of your own, and no redirect is followed.
- An API service that you added, only at the addresses you gave it: when you choose **Test**, its credit, its fastest address or **Compare…**. It gets its own key and your question, never a sign-in of an account. The commands you start with it ask it themselves.
- Your other computers, only those you named under **Usage and cost > More > Other computers…**, while that window is open or with `omnigraft pc --others`. OmniGraft starts Windows' own `ssh` with the keys and known computers it has already.

- A storage service of yours, only after you set one up for the same settings on several PCs. It gets this PC's file with the choices listed in [How it works](docs/how-it-works.md#the-same-settings-on-several-pcs), and your name and password for it, or with S3 a signature in place of the secret. Only `https` is accepted and no redirect is followed.
- `speed.cloudflare.com`, only when you choose **Look up** beside **Your public address and speed**. It sees your address, as every site does, and nothing else about you is sent.
- The address of a connected tool (MCP server), only when you choose **Test** beside it under **Tools and skills**. It gets the keys that its own settings hold for it, as from the app itself. No redirect is followed.

For ChatGPT and Antigravity it runs their own commands, `codex` and `agy`, which contact their services themselves.
Other programs that you start from OmniGraft, such as an app, a browser or the installation or update of a command, make connections of their own.

## What OmniGraft does not protect against

Accounts are kept apart so they can be used side by side. This is not a security
barrier: any program running as your Windows user can read every account's files.
Anyone who can sign in to your Windows account can use them too.

**Settings > Agents > Answer agents here** lets you allow what an agent wants to run. A program running as your
Windows user can fake such a question, or an answer to one. It could change the settings of Claude Code or Codex just as well.

**Settings > Agents > Asking about your usage** shows how to let Claude Code, the Claude app or Codex look up your limits, tokens and costs. It is off until you add it there yourself.
**The assistant then sends what it reads to its maker**, Anthropic or OpenAI, also about accounts of the other one. It gets names of accounts and of folders you added to the counts, plans, percentages,
times, models and sums. Unless you turn on one of the two switches below, OmniGraft gives it no account ID, folder, project, conversation, note or sign-in, and it can't open, change or run anything. What makes an assistant ask, such as a text in a web page,
can't get more than that. A name you typed is given as it is, so don't put anything in it that they shouldn't know. A name that OmniGraft made from an email address, or that may
have been made from one before 0.6.1, is given as a number until you rename the account. The window lists the names as they are sent.

**Settings > Agents > Asking about your usage** also has a switch that lets a connected assistant control OmniGraft: see open sessions, open and close accounts, choose the preferred one, and give an agent of another account a prompt that can only read.
It is off until you accept its warning. The assistant can be misled by what it reads, so connect only one that asks you before it uses a tool. It can't remove an account, sign in or change settings.

A second switch there lets a connected assistant search your past work. It is off until you accept its warning. The assistant can then read what you and your assistants wrote in conversations of all five apps on this PC, and **its maker gets
what it reads**, also from conversations with others. Secrets that OmniGraft recognises are masked, but it can't know all of them. Conversations you hid are left out, and so are names of your own home folders.

**Planned tasks…** and `omnigraft ask` let an agent work without you, with your rights and the limits of the account. It only reads unless you allow changes. Kimi has no such mode and also runs commands then. What an agent reads can hold instructions of others.
Planned tasks are in `.omnigraft\planned.json` as plain text, which a program running as your Windows user could change.

**API services** keep their keys encrypted for your Windows user in `.omnigraft\services.json`. A program running as your Windows user could still read them, and a command that uses a service gets its key as a variable.
A link that adds a service never has a key and is shown to you first. Whoever runs a service sees everything you send to it.

**On your phone…** opens port 41830 of this PC while it is on. It answers only addresses of private networks, and only devices that you added with a link that works once and for ten minutes. The page isn't encrypted (`http`), so somebody in the same network could
read along or copy the key of a device. It shows names of accounts, plans and limits, and can't change anything. Use it only at home. `.omnigraft\phones.json` holds only a fingerprint of each device's key.

**Settings and permissions…** of an account can let Claude Code do things without asking you, if you choose so there. OmniGraft writes this only into accounts you added, says so before you save, and never sets a mode that skips all questions.
Saved sets of settings are in `.omnigraft\setting-sets.json`, which a program running as your Windows user could change. Choosing one only fills in the fields, so look through them before you save.

The editor chosen on the **Projects** page is started with your rights when you press its button, with only the folder as its argument. It is kept in `.omnigraft\project-list.json`, which a program running as your Windows user could change.

**Settings > Notifications > Program…** starts a program you chose, with your rights. It can be chosen only there, but it is kept in
`.omnigraft\settings.json`, which a program running as your Windows user could change.

What lets OmniGraft write to **your messaging service** (a topic, a bot's token or the address of a webhook) is encrypted for your Windows user, together with the service and server it is for.
It is never shown again and is in no backup, message or log. A program running as your Windows user could still read it.

The password of **your own proxy** is encrypted for your Windows user too, together with the address it is for. It goes only to that proxy, and the way there isn't encrypted with an `http://` or `socks5://` address.

**Terminal options…** of an account can hold variables. Their values are encrypted for your Windows user, which keeps them out of copies and backups, but not from a program running as
that user. The command gets them, and so does everything it starts. Options you type there can turn off the questions or the sandbox of Claude Code or Codex. OmniGraft offers
none that do and warns beside the box, but it can't know every option. They are kept in `.omnigraft\starts.json`, which a program running as your Windows user could change.

**Settings > Dictation**, off until you turn it on, types into the program in front. It refuses a box that its program marks as one for a
password, a button, a list, a page that is only for reading, and a window with more rights than OmniGraft. Not every program tells these things, so don't dictate where a password goes.
The web sign-in of an account, in its own browser or in OmniGraft's window for claude.ai, is a live one in `.omnigraft`. A program running as your Windows user could use it, as it could the one in your usual browser.

If you turn on **Keep what I dictate**, the words are kept in `.omnigraft\dictations.jsonl` as plain text, which a program running as your Windows user could read. Nothing is kept of a box that its program marks as one for a password.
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
