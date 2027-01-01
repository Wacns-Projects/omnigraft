internal static class Help
{
    public const string Text = """
        omnigraft: use several Claude, ChatGPT, Antigravity, Kimi and Grok accounts side by side.

        Usage: omnigraft <command>

        Accounts
          list [--json]                      Show every account, and which are open and signed in
          add <app> <name>                   Add an account
              --folder <folder>              Only for Kimi and Grok: use a data folder that you made yourself, where it is
          rename <app> <old> <new>           Give an account another name
          remove <app> <name>                Take an account off the list and keep its files
              --delete-data                  Put its files into the Recycle Bin, after asking
              --for-good                     Delete its files for good, after asking
              --yes                          Don't ask
          restore [<app> <removed>]          Bring back a removed account whose files are in the Recycle Bin, or list them
          import claude-graft                Add the profiles you made in Claude Graft
          import codex-switcher              Add the accounts in Codex Account Switcher, by name
              --with-logins                  Bring their logins too. Stop using the Switcher for them
          import other-tools                 The same for codex-auth, caam, claude-swap, codex-switcher, CC Switch
                                             and Cockpit Tools. --with-logins brings those of ChatGPT that
                                             codex-auth and caam keep
          import <file>                      Add accounts from a file that 'export' made, or a ChatGPT login from
                                             the auth.json of Codex, after showing what is in it
              --yes                          Don't ask
          export <file> [<app> [<name>]]     Save accounts in a file, for another PC. Not the default ones
              --with-logins                  Take the logins of ChatGPT along, behind a password that is shown once.
                                             Stop using those accounts here

          tags <app> <name> [<tags>]         Show the tags of an account, or set them: "client, Berlin"
              --add, --remove                Only add these, or only take these away
              --clear                        Take all away
          note <app> <name> [<text>]         Show the note of an account, or set it
              --clear                        Take it away
          move <app> <name>                  Give an account another place in your own order
              --before <name>, --after <name>, --first, --last

        Desktop apps
          open <app> [<name>]                Open the app as an account, or as the one you prefer. Kimi and Grok start
                                             in this terminal
          close <app> <name> [--quit]        Ask the app to close, or stop it for good
          shortcut <app> <name>              Put a shortcut for an account on the desktop
          web <app> <name>                   Open claude.ai, chatgpt.com or the Google Account page as an account, in your
                                             Edge or Chrome with a data folder of its own. Sign in there once. The
                                             folder then holds a live web sign-in

        Conversations
          agents [--json]                    Show which sessions of Claude Code, Codex, Kimi and Grok are open, and
                                             whether each is working, has finished or waits for you
              --needs                        With the memory and the share of the processor each needs. It takes a second longer
          stopped [--json]                   Show the sessions that were cut off at work or stopped at a limit, and are open
                                             nowhere now. 'resume' continues one
          programs [--json]                  Show the programs that agents started and that still run although the session
                                             has ended, with their memory and ports
          programs stop <number>             Stop one of them, with what it started, after you agree
          hooks                              Show for which accounts Claude Code or Codex can be answered in OmniGraft, or
                                             Claude Code sent messages
          hooks remove                       Take the entries for that out of the settings of Claude Code and Codex
          chat <app> <id>                    Show a conversation in OmniGraft's window, by its ID
          chat <link>                        The same with a link copied there
          resume <app> <name> <id>           Continue a conversation in this folder, as the account that holds it.
                                             Kimi and Grok do it only in the folder it belongs to
              --copy                         In a new conversation. The old one stays as it is.
                                             Not for Antigravity
              --as <name>                    As another account of Claude, with its limits. The tokens count for the
                                             account that holds the conversation
          secrets [<app> [<name>]]           Look for keys and passwords left in conversations, on this PC alone. They
                                             are shown masked, nothing is sent, and no key is tried out. Finding
                                             nothing is no proof. See the exit codes below
              --json                         The same for scripts, masked too

        Command line
          run <app> [<name>] [--] [args...]  Run claude, codex, agy, kimi or grok as an account. Without a name, as the one that this
                                             folder or the nearest one above it is tied to with 'project', or else the one you
                                             chose with 'prefer'. Then put -- before a word for that command
          service [--json]                   Show the API services from the window, and which accounts use them
          service <app> <name> <service>     Let claude, codex, kimi or grok of this account use a service with a key of its own
                                             instead of the sign-in, from the next start on. The sign-in stays as it is
          service <app> <name> --off         Back to the sign-in
          with <service> <app> [<name>] [--] [args...]
                                             The same as run, with this service for this one session
          temp <app> [--] [args...]          Run claude, codex, agy, kimi or grok once without an account. You sign in there, and the
                                             sign-in, history and settings are deleted when it ends. Changes in this folder stay
          ask <app> [<name>]                 Give the agent of an account one prompt without a window, and print its answer. For
                                             scripts and other programs. It uses the limits of the account. The prompt comes
                                             from --text, or from the input, such as: Get-Content task.txt | omnigraft ask claude work
              --text <text>                  What it should do
              --folder <folder>              Where it works. This folder if you don't say
              --edit                         Let it change files there. Otherwise it only reads. Kimi can't be told to only
                                             read, and then also runs commands without asking
              --model <model>                The model that answers, by the name that the app itself uses
              --thinking <level>             How long it thinks first, such as high. Only Claude, ChatGPT and Grok have this
              --minutes <minutes>            Stop it after this long, 30 if you don't say
              --json                         With whether it worked, the ID of the conversation and how long it took
          project [--json]                   Show which folders are tied to which accounts
          project <app> <name> [<folder>]    Tie a folder, and all below it, to an account. This folder if you name none
          project <app> --remove [<folder>]  Untie it
          prefer                             Show which accounts are used when you name none
          prefer <app> <name>                Use this account of an app when you name none
          prefer <app> --remove              Ask for a name again
          share                              Show which accounts share conversations
          share <app> <name>                 Bring what it shares in step now
          share <app> <name> <other>         Let two accounts show the same conversations
          unshare <app> <name>               Let it go back to its own
              --keep                         Keep the conversations that came from the others
          alias [--json]                     Show the short commands
          alias <app> <name> <word>          Start this account's command from any terminal by a word such as claude-work.
                                             Asks before it adds the folder of these commands to your PATH
              --yes                          Don't ask
          alias <app> <name> --remove        Take it away. The last one takes the folder out of your PATH
          alias <word> --remove              The same by its word, also when its account is gone
          alias omnigraft [--yes|--remove]   Let terminals find the omnigraft command itself, in the same way
          linux <app> <name>                 Run claude, codex, kimi or grok inside Linux on Windows (WSL) as this account, with
                                             the command that is installed there. Not while Windows uses the account
          login <app> <name>                 Sign that command in
              --region <region>              Only for Kimi: global for kimi.ai, or mainland-cn for kimi.com

        Information
          usage [<app> [<name>]] [--json]    Show how much of each limit is left.
                                             An account is read at most once a minute. Folders of other tools,
                                             added in the window under Settings, are listed by their name too
              --watch                        Keep them open and up to date until Ctrl+C. What the app has read is used too
              --every <minutes>              Ask an account again after this long, 5 minutes if you don't say. 1 is the least
          pc [--json]                        Show what this PC used in 30 days and its limits, as your other computers get it
              --others                       With your other computers, as set in the window under Usage and cost
          metrics                            Print the same for monitoring systems, in the text format of Prometheus
          resets [<app> [<name>]] [--json]   Show when limits reset and plans renew next, the soonest first. From what OmniGraft
                                             last read and the plans you added in the window. No service is asked
          check <app> <name>                 For scripts: whether an account has enough left. See the exit codes below
              --least <percent>              What has to be left of each limit, such as 20
              --limit <limit>                Look only at this limit, by its name in 'usage'. Otherwise at all of them but
                                             those for one model or kind of work
              --max-age <minutes>            How old the figures may be when they can't be read now, 10 if you don't say
          limits [<app> [<name>]] [--json]   Show which projects used each limit, what one percent of it buys and how full
                                             earlier windows were, from what was read and counted already. Asks no service
          statusline --setup                 Show how to get your limits, their pace and the cost of a session at the bottom
                                             of Claude Code or agy, which then run this command
          mcp --setup                        Show how Claude Code, the Claude app or Codex can look up your limits and tokens
                                             here, and what they then get. They run 'omnigraft mcp', which only reads until you
                                             let it do more in the window, under Settings, Agents
          status [<app>] [--json]            Show whether Anthropic, OpenAI, Moonshot AI (Kimi) or xAI (Grok) reports a fault,
                                             from status.claude.com, status.openai.com, status.moonshot.cn and status.x.ai.
                                             Nothing about you or your accounts is sent
          tokens [<app> [<name>]]            Count the tokens used, and what they would cost through the API.
                                             Folders added in the window count too, by the name they have there.
                                             One with the same name as an account counts together with it
              --today, --week, --month       Only today, the last 7 days or the last 30
              --from <date>, --to <date>     Only these days, both included, written like 2026-12-31
              --model <model>                Only this model. Can be used more than once
              --project <folder>             Only this folder, by its name or full path. Can be used more than once
              --by-model, --by-project, --by-day
              --json, --csv                  For other programs, with costs in US dollars. --csv lists every reply,
                                             is_at_least says yes where the app marked a count as too low, and the
                                             last columns have what the record says about helper, branch and tools
              --csv --out <file>             Save that list as a file for a spreadsheet.
                                             PowerShell's own > can lose letters of other alphabets
          commands [--json]                  Show every copy of claude, codex, agy, kimi and grok, which one is used, and the
                                             makers' lines to install, update or remove them
          screen                             Accounts, limits and settings on one full screen, for the keyboard.
                                             With a screen reader, use list, usage and settings instead
          settings [--json]                  Show the settings of OmniGraft that can be changed here
          settings <setting> [--json]        Show one of them, with its choices
          settings <setting> <value>         Change it. An open OmniGraft uses it at once
              --yes                          Don't ask, for the few that ask first
          update [--json]                    Look whether a new version of OmniGraft is out
          update install                     Install it, after asking. The open OmniGraft does that, closes and comes back.
                                             It never ends a session in a terminal for it
              --yes                          Don't ask
          completion powershell              Print the line for your PowerShell profile that lets Tab complete commands, options and accounts
          completion bash                    The same for Git Bash. The Command Prompt can't do this
          doctor [--names]                   Check what is installed, and look for problems: saved keys that stand in
                                             for a sign-in, damaged files, the disk, the clock and the internet.
                                             It asks two status pages and GitHub, without a sign-in. --names also
                                             shows the names of accounts and the folders of your user
          help                               Show this text
          --version                          Show the version

        <app> is claude, chatgpt, antigravity, kimi or grok. 'codex' and 'agy' work too.
        The account you already use in each app is called 'default'.

        Examples
          omnigraft add chatgpt work
          omnigraft open chatgpt work
          omnigraft login claude work
          omnigraft run claude work
          omnigraft project claude work C:\Projects\client
          omnigraft alias claude work claude-work
          omnigraft run codex work -- exec "explain this project"
          omnigraft run codex -- exec "explain this project"    (in a folder that is tied to an account)
          omnigraft usage claude

        Exit codes: 0 worked, 1 failed, 2 the command was typed wrongly.
        'run', 'login' and short commands return the exit code of the command they run.
        A short command hands on everything behind it as you typed it, --help included.
        'run' adds the terminal options you saved for the account in OmniGraft when you give no arguments, and when you
        continue a conversation by its ID, such as with -- --resume <id>. With other arguments, only yours count.
        'usage' fails only when no account could be read.
        'secrets' returns 0 when nothing was found, 3 when something was, and 4 when nothing was found but not
        everything could be read, also because a folder is gone.
        'check' returns 0 when enough is left, 3 when less is left, and 4 when that isn't known or the figures are too
        old. A script that goes on only after 0 is safe: omnigraft check claude work --least 20 && npm run agent
        """;
}
