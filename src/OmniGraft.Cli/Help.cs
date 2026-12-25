internal static class Help
{
    public const string Text = """
        omnigraft: use several Claude, ChatGPT and Antigravity accounts side by side.

        Usage: omnigraft <command>

        Accounts
          list [--json]                      Show every account, and which are open and signed in
          add <app> <name>                   Add an account
          rename <app> <old> <new>           Give an account another name
          remove <app> <name>                Take an account off the list and keep its files
              --delete-data                  Delete its files too, after asking
              --yes                          Don't ask
          import claude-graft                Add the profiles you made in Claude Graft
          import codex-switcher              Add the accounts in Codex Account Switcher, by name
              --with-logins                  Bring their logins too. Stop using the Switcher for them
          import <file>                      Add accounts from a file that 'export' made, or a ChatGPT login from
                                             the auth.json of Codex, after showing what is in it
              --yes                          Don't ask
          export <file> [<app> [<name>]]     Save accounts in a file, for another PC. Not the default ones
              --with-logins                  Take the logins of ChatGPT along, behind a password that is shown once.
                                             Stop using those accounts here

        Desktop apps
          open <app> <name>                  Open the app as an account
          close <app> <name> [--quit]        Ask the app to close, or stop it for good
          shortcut <app> <name>              Put a shortcut for an account on the desktop
          web <app> <name>                   Open claude.ai, chatgpt.com or the Google Account page as an account, in your
                                             Edge or Chrome with a data folder of its own. Sign in there once. The
                                             folder then holds a live web sign-in

        Conversations
          agents [--json]                    Show which sessions of Claude Code and Codex are open, and whether each is
                                             working, has finished or waits for you
          hooks                              Show for which accounts Claude Code or Codex can be answered in OmniGraft, or
                                             Claude Code sent messages
          hooks remove                       Take the entries for that out of the settings of Claude Code and Codex
          chat <app> <id>                    Show a conversation in OmniGraft's window, by its ID
          chat <link>                        The same with a link copied there
          resume <app> <name> <id>           Continue a conversation in this folder, as the account that holds it
              --copy                         In a new conversation. The old one stays as it is. Not for Antigravity
              --as <name>                    As another account of Claude, with its limits. The tokens count for the
                                             account that holds the conversation

        Command line
          run <app> <name> [--] [args...]    Run claude, codex or agy as an account
          login <app> <name>                 Sign that command in

        Information
          usage [<app> [<name>]] [--json]    Show how much of each limit is left.
                                             An account is read at most once a minute. Folders of other tools,
                                             added in the window under Settings, are listed by their name too
              --watch                        Keep them open and up to date until Ctrl+C. What the app has read is used too
              --every <minutes>              Ask an account again after this long, 5 minutes if you don't say. 1 is the least
          check <app> <name>                 For scripts: whether an account has enough left. See the exit codes below
              --least <percent>              What has to be left of each limit, such as 20
              --limit <name>                 Look only at this limit, by its name in 'usage'. Otherwise at all of them but
                                             those for one model or kind of work
              --max-age <minutes>            How old the figures may be when they can't be read now, 10 if you don't say
          statusline --setup                 Show how to get your limits, their pace and the cost of a session at the bottom
                                             of Claude Code or agy, which then run this command
          mcp --setup                        Show how Claude Code, the Claude app or Codex can look up your limits and tokens
                                             here, and what they then get. They run 'omnigraft mcp', which only reads
          status [<app>] [--json]            Show whether Anthropic or OpenAI reports a fault, from status.claude.com and
                                             status.openai.com. Nothing about you or your accounts is sent
          tokens [<app> [<name>]]            Count the tokens used, and what they would cost through the API.
                                             Folders added in the window count too, by the name they have there.
                                             One with the same name as an account counts together with it
              --today, --week, --month       Only today, the last 7 days or the last 30
              --from <date>, --to <date>     Only these days, both included, written like 2026-12-31
              --model <name>                 Only this model. Can be used more than once
              --project <folder>             Only this folder, by its name or full path. Can be used more than once
              --by-model, --by-project, --by-day
              --json, --csv                  For other programs, with costs in US dollars. --csv lists every reply
              --csv --out <file>             Save that list as a file for a spreadsheet.
                                             PowerShell's own > can lose letters of other alphabets
          commands [--json]                  Show every copy of claude, codex and agy, which one is used, and the
                                             makers' lines to install, update or remove them
          doctor                             Check what is installed and what OmniGraft can find
          help                               Show this text
          --version                          Show the version

        <app> is claude, chatgpt or antigravity. 'codex' and 'agy' work too.
        The account you already use in each app is called 'default'.

        Examples
          omnigraft add chatgpt work
          omnigraft open chatgpt work
          omnigraft login claude work
          omnigraft run claude work
          omnigraft run codex work -- exec "explain this project"
          omnigraft usage claude

        Exit codes: 0 worked, 1 failed, 2 the command was typed wrongly.
        'run' and 'login' return the exit code of the command they run.
        'run' adds the terminal options you saved for the account in OmniGraft when you give no arguments, and when you
        continue a conversation by its ID, such as with -- --resume <id>. With other arguments, only yours count.
        'usage' fails only when no account could be read.
        'check' returns 0 when enough is left, 3 when less is left, and 4 when that isn't known or the figures are too
        old. A script that goes on only after 0 is safe: omnigraft check claude work --least 20 && npm run agent
        """;
}
