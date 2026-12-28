# What works with which app

What OmniGraft can do with each of the five apps, and why something isn't possible for one. [How OmniGraft works](how-it-works.md) has the details.

Not listed are features that don't depend on the app, such as tags, notes, short commands, project folders, subscriptions and backups. Also not listed are imports from other tools, the settings that only one app has, and the server through which an agent can ask OmniGraft.

This page is made from OmniGraft's code, and a test compares the two. To change it, change `src/OmniGraft.Core/AppTable.cs`.

## Accounts

| | Claude | ChatGPT | Antigravity | Kimi | Grok |
|---|---|---|---|---|---|
| Open the desktop app as an account | Yes | Yes | Yes | No | No |
| Run the command as an account | Yes | Yes | Yes | Yes | Yes |
| Sign in from OmniGraft | Yes | Yes | No | Yes | Yes |
| Sign in without a terminal, in your browser | No | Yes | No | No | No |
| Use a folder you already have as an account | No | No | No | Yes | Yes |
| Open the web page in a browser of the account's own | Yes | Yes | Yes | No | No |
| Choose what a terminal may do without asking | Yes | Yes | No | Yes | Yes |
| Clear caches | Yes | Yes | Yes | No | No |

Why not:

- **Open the desktop app as an account**, Kimi and Grok: It isn't known yet whether its desktop app can run once for each account without mixing them. The command opens in a terminal instead.
- **Sign in from OmniGraft**, Antigravity: Its command has no separate sign-in. Open the account and sign in there.
- **Sign in without a terminal, in your browser**, Claude, Kimi and Grok: The sign-in runs in a terminal that OmniGraft opens.
- **Sign in without a terminal, in your browser**, Antigravity: Open the account and sign in there.
- **Use a folder you already have as an account**, Claude: Its app and its command have a folder each. Profiles of Claude Graft can be imported, and the limits of a sign-in in another folder can be shown.
- **Use a folder you already have as an account**, ChatGPT and Antigravity: Its app and its command have a folder each, and OmniGraft makes both.
- **Open the web page in a browser of the account's own**, Kimi and Grok: OmniGraft can't open its maker's web page for its accounts yet.
- **Choose what a terminal may do without asking**, Antigravity: Its maker doesn't describe such levels for the command. Options of your own can be typed.
- **Clear caches**, Kimi and Grok: Only desktop apps keep caches that OmniGraft clears. OmniGraft knows only the command, not a desktop app.

## Limits and cost

| | Claude | ChatGPT | Antigravity | Kimi | Grok |
|---|---|---|---|---|---|
| Show the limits | Yes | Yes | Yes | No | Yes |
| Limits also count what you use on other devices | Yes | Yes | Yes | No | No |
| Limits in the status line of its terminal | Yes | Yes | Yes | No | No |
| Count tokens and what they would cost | Yes | Yes | Yes | Yes | Yes |
| Tell of faults of the service | Yes | Yes | No | Yes | Yes |

Why not:

- **Show the limits**, Kimi: It writes them down nowhere on this PC. Only a server that it starts itself tells them, and that can renew the sign-in while another copy uses it.
- **Limits also count what you use on other devices**, Kimi: Its limits can't be read yet.
- **Limits also count what you use on other devices**, Grok: They are read from the file that it writes while you use it on this PC, so they are as of then.
- **Limits in the status line of its terminal**, Kimi and Grok: OmniGraft has no line for its terminal yet.
- **Tell of faults of the service**, Antigravity: Google's public status pages cover only its edition for enterprises.

## Conversations and agents

| | Claude | ChatGPT | Antigravity | Kimi | Grok |
|---|---|---|---|---|---|
| Find, read, export and continue conversations | Yes | Yes | Yes | Yes | Yes |
| Continue one as a copy | Yes | Yes | No | Yes | Yes |
| Continue one in another folder | Yes | Yes | No | No | No |
| Continue one with the sign-in of another account | Yes | No | No | No | No |
| Delete one and bring it back | Yes | Yes | No | Yes | Yes |
| Copy one to another account | Yes | Yes | No | Yes | No |
| Keep copies of them, and take them to another PC | Yes | Yes | No | No | No |
| Show running sessions, and tell when one waits or is done | Yes | Yes | No | Yes | Yes |
| Answer an agent and send it a message from OmniGraft | Yes | Yes | No | No | No |

Why not:

- **Continue one as a copy**, Antigravity: No way to do that with its command is known.
- **Continue one in another folder**, Antigravity: Its command has no way to say it.
- **Continue one in another folder**, Kimi: It refuses a conversation of another folder.
- **Continue one in another folder**, Grok: It isn't known whether it can.
- **Continue one with the sign-in of another account**, ChatGPT, Antigravity, Kimi and Grok: No way to do that with its command is known.
- **Delete one and bring it back**, Antigravity: It has all conversations in databases that it goes on writing to.
- **Copy one to another account**, Antigravity: It has all conversations in databases that it goes on writing to.
- **Copy one to another account**, Grok: It writes the ID of a conversation into many of its files, and can have it at xAI too.
- **Keep copies of them, and take them to another PC**, Antigravity: It has all conversations in databases that it goes on writing to.
- **Keep copies of them, and take them to another PC**, Kimi and Grok: It isn't known yet how to do that without harming what it keeps.
- **Show running sessions, and tell when one waits or is done**, Antigravity: OmniGraft doesn't know yet how to tell whether its sessions work, wait or are done.
- **Answer an agent and send it a message from OmniGraft**, Antigravity: OmniGraft can't read its running sessions yet.
- **Answer an agent and send it a message from OmniGraft**, Kimi and Grok: It has no official way for another program to answer or to send a message in a session that is open.
