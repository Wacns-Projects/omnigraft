using OmniGraft.Core;
using static Arguments;
using static Common;
using static ListCommands;
using static MoveCommands;
using static RunCommands;
using static SetupCommands;
using static UsageCommands;

// Started by the short command of an account. First of all, because every word behind it belongs to the vendor's command.
if (ShortCommands.CalledBy(Environment.ProcessPath) is not null)
{
    try { return Launcher.Run(new ShortCommands(Store()).AccountOf(Environment.ProcessPath!), args, new(AccountStore.DefaultRoot)); }
    catch (Exception e)
    {
        Console.Error.WriteLine(e is GraftException ? e.Message : $"Something went wrong: {e.Message}");
        return 1;
    }
}

// The line in the profile calls this for Tab. Before the next step, as that would start a second program while somebody waits.
if (args is [TabCompletion.Command, ..])
{
    Completion.Answer(args[1..], AccountStore.DefaultRoot, Console.OpenStandardOutput());
    return 0;
}

// Started by the word omnigraft in the same folder. The installed program does the work: what it writes down for others must lead there, it needs
// the files beside it, and a file that is taken away while its program runs can't be read from any more.
// A session needs none of that. It runs where no update replaces it, and this one only waits for its end.
if (ShortCommands.InstalledFor(Environment.ProcessPath) is { } installed)
    return Launcher.HandOn(SessionProgram.Starts(args) ? SessionProgram.For(Path.GetDirectoryName(Path.GetDirectoryName(Environment.ProcessPath))!, installed) : installed, args);

// Claude Code calls this, not a person. It ends well whatever happens, because any other end could count as an answer.
if (args is ["hook", ..])
{
    await HookCall.RunAsync(args[1..], Console.OpenStandardInput(), Console.OpenStandardOutput());
    return 0;
}

// Claude Code and agy call this for the line at the bottom. A person who types it gets the lines for the settings below.
if (args is ["statusline"] && Console.IsInputRedirected)
{
    await StatusLine.RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput());
    return 0;
}

// Claude Code, the Claude app or Codex starts this and asks. A person who types it gets how to connect them.
if (args is ["mcp"] && Console.IsInputRedirected)
{
    var output = Console.OpenStandardOutput();
    // Only messages may go there.
    Console.SetOut(TextWriter.Null);
    await Mcp.ServeAsync(Console.OpenStandardInput(), output);
    return 0;
}

// OmniGraft starts this for itself.
if (args is [ConsoleHelper.Command])
{
    await ConsoleHelper.ServeAsync(Console.OpenStandardInput(), Console.OpenStandardOutput());
    return 0;
}

try
{
    return await Dispatch(args);
}
catch (UsageError e)
{
    Console.Error.WriteLine(e.Message);
    Console.Error.WriteLine("Run 'omnigraft help' to see every command.");
    return 2;
}
catch (GraftException e)
{
    Log(new(LogEvent.CommandFailed, Error: e));
    Console.Error.WriteLine(e.Message);
    return 1;
}
catch (Exception e)
{
    Log(new(LogEvent.CommandFailed, Error: e));
    Console.Error.WriteLine($"Something went wrong: {e.Message}");
    return 1;
}

static async Task<int> Dispatch(string[] args)
{
    if (args.Length == 0) return ShowHelp();
    var command = args[0].ToLowerInvariant();
    var rest = args[1..];

    // Everything after the name belongs to the vendor's command, --help included.
    if (command == "run" && rest.FirstOrDefault() is not ("--help" or "-h")) return Run(rest);
    if (command == "with" && rest.FirstOrDefault() is not ("--help" or "-h")) return RunWith(rest);

    if (command == "temp" && rest.FirstOrDefault() is not ("--help" or "-h")) return Temporary(rest);

    // The window writes this line, in a terminal that the person sees.
    if (command == ToolHelp.Command && rest.Length == 3) return ToolHelp.Run(Store().Find(App(rest[0]), rest[1]), rest[2], new(Store().Root));

    if (command is "help" or "--help" or "-h" or "/?" || rest.Any(a => a is "--help" or "-h")) return ShowHelp();
    switch (command)
    {
        case "--version" or "-v" or "version":
            Console.WriteLine("omnigraft " + OwnVersion());
            return 0;
        case "list": return List(Read(rest, "omnigraft list [--json]", 0, 0, "--json"));
        case "add":
            var own = TakeValue(ref rest, "--folder", "a folder");
            return own is null ? Add(Read(rest, AccountCommands.AddUsage, 2, 2)) : Say(AccountCommands.AddFolder(Store(), Read(rest, AccountCommands.AddUsage, 2, 2), own));
        case "open": return Open(Read(rest, "omnigraft open <app> [<name>]", 1, 2));
        case "close": return Close(Read(rest, "omnigraft close <app> <name> [--quit]", 2, 2, "--quit"));
        case "linux": return InLinux(Read(rest, "omnigraft linux <app> <name>", 2, 2));
        case "login":
            var region = TakeValue(ref rest, "--region", "global or mainland-cn");
            return Login(Read(rest, "omnigraft login <app> <name> [--region <region>]", 2, 2), region);
        case "usage":
            var every = TakeNumber(ref rest, "--every", "minutes", 60);
            return await ShowUsage(Read(rest, "omnigraft usage [<app> [<name>]] [--json|--watch [--every <minutes>]]", 0, 2, "--json", "--watch"), every);
        case "limits": return ShowPast(Read(rest, "omnigraft limits [<app> [<name>]] [--json]", 0, 2, "--json"));
        case "resets": return Resets(Read(rest, ResetsView.Usage, 0, 2, "--json"));
        case "status": return await ShowStatus(Read(rest, "omnigraft status [<app>] [--json]", 0, 1, "--json"));
        case "check":
            var (least, age, limit) = (TakeNumber(ref rest, "--least", "percent", 100), TakeNumber(ref rest, "--max-age", "minutes", 1440), TakeValue(ref rest, "--limit", "the name of a limit"));
            const string how = "omnigraft check <app> <name> --least <percent> [--limit <limit>] [--max-age <minutes>]";
            return await Check(Read(rest, how, 2, 2), least ?? throw new UsageError($"Usage: {how}"), limit, TimeSpan.FromMinutes(age ?? 10));
        case "statusline":
            Read(rest, "omnigraft statusline [--setup]", 0, 0, "--setup");
            Console.WriteLine(StatusLine.Setup(Environment.ProcessPath!, Store().All()));
            return 0;
        case "mcp":
            Read(rest, "omnigraft mcp [--setup]", 0, 0, "--setup");
            Console.WriteLine(McpSetup.Text(Environment.ProcessPath!, Store().All(), SentNames.All(Store().Root), McpSetup.Variables()));
            return 0;
        case "tokens":
            var file = TakeValue(ref rest, "--out", "a file name");
            var (from, to) = (TakeDate(ref rest, "--from"), TakeDate(ref rest, "--to"));
            var (models, projects) = (TakeValues(ref rest, "--model", "a model name"), TakeValues(ref rest, "--project", "a folder"));
            return Tokens(Read(rest, "omnigraft tokens [<app> [<name>]] [--today|--week|--month|--from <date> --to <date>] [--model <model>] [--project <folder>] [--by-model|--by-project|--by-day] [--json|--csv [--out <file>]]", 0, 2,
                "--today", "--week", "--month", "--by-model", "--by-project", "--by-day", "--json", "--csv"), file, from, to, models, projects);
        case "secrets":
            var asked = Read(rest, SecretsCommand.Usage, 0, 2, "--json");
            var (home, known) = (Store().Root, Store().All());
            var places = known.Concat(TokenPlaces.Accounts(TokenChoices.Load(home), known)).Concat(new Exports(home).All()).Where(a => asked.Words.Length == 0 || a.Provider == App(asked.Words[0])).ToList();
            if (asked.Words.Length == 2) places = places.Where(a => a.Name.Equals(asked.Words[1], StringComparison.OrdinalIgnoreCase)).ToList() is { Count: > 0 } its ? its : [Chosen(asked)];
            return SecretsCommand.Run(home, places, asked.Has("--json"), Console.Out, Console.IsErrorRedirected ? null : Console.Error);
        case "rename": return Rename(Read(rest, "omnigraft rename <app> <old> <new>", 3, 3));
        case "remove": return Remove(Read(rest, "omnigraft remove <app> <name> [--delete-data|--for-good] [--yes]", 2, 2, "--delete-data", "--for-good", "--yes"));
        case "share": return Share(Read(rest, "omnigraft share [<app> <name> [<other>]]", 0, 3));
        case "unshare": return Unshare(Read(rest, "omnigraft unshare <app> <name> [--keep]", 2, 2, "--keep"));
        case "restore": return Restore(Read(rest, "omnigraft restore [<app> <removed>]", 0, 2));
        case "import": RefuseTypedPassword(rest); return Import(Read(rest, "omnigraft import claude-graft|codex-switcher|other-tools|<file> [--with-logins] [--yes]", 1, 1, "--with-logins", "--yes"));
        case "export": RefuseTypedPassword(rest); return Export(Read(rest, "omnigraft export <file> [<app> [<name>]] [--with-logins]", 1, 3, "--with-logins"));
        case "tags": return Say(AccountCommands.Tags(Store(), ReadText(rest, AccountCommands.TagsUsage, "--add", "--remove", "--clear")));
        case "note": return Say(AccountCommands.Note(Store(), ReadText(rest, AccountCommands.NoteUsage, "--clear")));
        case "move":
            var (before, after) = (TakeValue(ref rest, "--before", "the name of an account"), TakeValue(ref rest, "--after", "the name of an account"));
            return Say(AccountCommands.Move(Store(), Read(rest, AccountCommands.MoveUsage, 2, 2, "--first", "--last"), before, after));
        case "alias":
            var alias = Read(rest, AccountCommands.AliasUsage, 0, 3, "--remove", "--yes", "--json");
            if (alias.Has("--json")) { WriteJson(AccountCommands.AliasList(Store(), alias)); return 0; }
            return Say(AccountCommands.Alias(Store(), alias, Environment.ProcessPath!, AccountCommands.Asker(Console.IsInputRedirected, Console.IsErrorRedirected, Console.In, Console.Error)));
        case "ask":
            var (text, where, minutes) = (TakeValue(ref rest, "--text", "what the agent should do"), TakeValue(ref rest, "--folder", "a folder"), TakeNumber(ref rest, "--minutes", "minutes", 240));
            var (wantedModel, level) = (TakeValue(ref rest, "--model", "the name of a model"), TakeValue(ref rest, "--thinking", "a level, such as high"));
            return await AskCommand.RunAsync(Read(rest, AskCommand.Usage, 1, 2, "--edit", "--json"), text, where, minutes ?? 30, new(wantedModel ?? "", level ?? ""));
        case "project":
            var project = Read(rest, AccountCommands.ProjectUsage, 0, 3, "--remove", "--json");
            if (project.Has("--json")) { WriteJson(AccountCommands.ProjectList(Store(), project)); return 0; }
            return Say(AccountCommands.Project(Store(), project, Environment.CurrentDirectory));
        case "prefer": return Say(AccountCommands.Prefer(Store(), Read(rest, AccountCommands.PreferUsage, 0, 2, "--remove")));
        case "service":
            var service = Read(rest, ServiceCommands.Usage, 0, 3, "--off", "--json");
            var services = new ApiServices(Store().Root);
            if (service.Words.Length > 0 || service.Has("--off")) return Say(ServiceCommands.Choose(Store(), services, service));
            if (service.Has("--json")) { WriteJson(ServiceCommands.Listed(Store(), services.Load())); return 0; }
            return Say(ServiceCommands.List(Store(), services.Load()));
        case "shortcut": return Shortcut(Read(rest, "omnigraft shortcut <app> <name>", 2, 2));
        case "web": return Web(Read(rest, "omnigraft web <app> <name> [chats | projects | artifacts | usage]", 2, 3));
        case "hooks": return Hooks(Read(rest, "omnigraft hooks [remove]", 0, 1));
        case "agents": return Agents(Read(rest, "omnigraft agents [--json] [--needs]", 0, 0, "--json", "--needs"));
        case "stopped": return Stopped(Read(rest, StoppedCommands.Usage, 0, 0, "--json"));
        case "programs": return Programs(Read(rest, LeftCommands.Usage, 0, 2, "--json"));
        case "pc":
            var pc = Read(rest, PcView.Usage, 0, 0, "--others", "--json");
            if (pc.Has("--others") && pc.Has("--json")) throw new GraftException("Use --json without --others: each computer gives its own.");
            var ownUse = PcUsage.Of(AccountStore.DefaultRoot, DateTimeOffset.Now);
            // The same as in the file, as another OmniGraft reads it.
            if (pc.Has("--json")) { Console.WriteLine(ownUse.Written()); return 0; }
            foreach (var line in PcView.Lines(ownUse, pc.Has("--others") ? await new OtherPcs(AccountStore.DefaultRoot).ReadAsync(default) : null)) Console.WriteLine(line);
            return 0;
        case "metrics":
            Read(rest, "omnigraft metrics", 0, 0);
            Console.Write(Metrics.Text(PcUsage.Of(AccountStore.DefaultRoot, DateTimeOffset.Now)));
            return 0;
        case "resume": return Resume(rest);
        case "chat": return ShowChat(Read(rest, "omnigraft chat <link>, or omnigraft chat <app> <id>", 1, 2));
        case "commands": return ShowCommands(Read(rest, "omnigraft commands [--json]", 0, 0, "--json"));
        case "completion": return ShowCompletion(Read(rest, Completion.Usage, 1, 1));
        case "screen":
            Read(rest, ScreenView.Usage, 0, 0);
            return await ScreenView.RunAsync(AccountStore.DefaultRoot, OwnVersion(), FindLauncher());
        case "settings": return Settings(Read(rest, SettingsView.Usage, 0, 2, "--yes", "--json"));
        case "update": return await Update(Read(rest, UpdateView.Usage, 0, 1, "--yes", "--json"));
        case "doctor": return Doctor(Read(rest, "omnigraft doctor [--names]", 0, 0, "--names").Has("--names"));
        default: throw new UsageError($"There is no command called '{args[0]}'.");
    }
}
