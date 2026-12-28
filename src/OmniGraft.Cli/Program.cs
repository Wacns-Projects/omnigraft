using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using OmniGraft.Core;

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
if (ShortCommands.InstalledFor(Environment.ProcessPath) is { } installed) return Launcher.HandOn(installed, args);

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
        case "open": return Open(Read(rest, "omnigraft open <app> <name>", 2, 2));
        case "close": return Close(Read(rest, "omnigraft close <app> <name> [--quit]", 2, 2, "--quit"));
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
        case "remove": return Remove(Read(rest, "omnigraft remove <app> <name> [--delete-data] [--yes]", 2, 2, "--delete-data", "--yes"));
        case "import": RefuseTypedPassword(rest); return Import(Read(rest, "omnigraft import claude-graft|codex-switcher|<file> [--with-logins] [--yes]", 1, 1, "--with-logins", "--yes"));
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
        case "project":
            var project = Read(rest, AccountCommands.ProjectUsage, 0, 3, "--remove", "--json");
            if (project.Has("--json")) { WriteJson(AccountCommands.ProjectList(Store(), project)); return 0; }
            return Say(AccountCommands.Project(Store(), project, Environment.CurrentDirectory));
        case "shortcut": return Shortcut(Read(rest, "omnigraft shortcut <app> <name>", 2, 2));
        case "web": return Web(Read(rest, "omnigraft web <app> <name>", 2, 2));
        case "hooks": return Hooks(Read(rest, "omnigraft hooks [remove]", 0, 1));
        case "agents": return Agents(Read(rest, "omnigraft agents [--json]", 0, 0, "--json"));
        case "stopped": return Stopped(Read(rest, StoppedCommands.Usage, 0, 0, "--json"));
        case "programs": return Programs(Read(rest, LeftCommands.Usage, 0, 2, "--json"));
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

static string? TakeValue(ref string[] args, string option, string what) =>
    TakeValues(ref args, option, what) is var given && given.Count < 2 ? given.FirstOrDefault() : throw new UsageError($"Use {option} only once.");

static List<string> TakeValues(ref string[] args, string option, string what)
{
    var values = new List<string>();
    while (Array.FindIndex(args, a => a.Equals(option, StringComparison.OrdinalIgnoreCase)) is >= 0 and var at)
    {
        if (at + 1 == args.Length || args[at + 1].Length == 0 || args[at + 1][0] == '-') throw new UsageError($"{option} needs {what}.");
        values.Add(args[at + 1]);
        args = [.. args[..at], .. args[(at + 2)..]];
    }
    return values;
}

static int? TakeNumber(ref string[] args, string option, string of, int most)
{
    var what = $"a whole number of {of} from 1 to {most}";
    if (TakeValue(ref args, option, what) is not { } text) return null;
    return int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number) && number >= 1 && number <= most
        ? number : throw new UsageError($"{option} needs {what}, not '{text}'.");
}

static DateTime? TakeDate(ref string[] args, string option)
{
    const string what = "a date like 2026-12-31";
    if (TakeValue(ref args, option, what) is not { } text) return null;
    return DateTime.TryParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day)
        ? day : throw new UsageError($"{option} needs {what}, not '{text}'.");
}

static Input Read(string[] args, string usage, int least, int most, params string[] options)
{
    var words = args.Where(a => !a.StartsWith('-')).ToArray();
    var chosen = args.Where(a => a.StartsWith('-')).Select(a => a.ToLowerInvariant()).ToHashSet();
    if (chosen.FirstOrDefault(o => !options.Contains(o)) is { } unknown)
        throw new UsageError($"'{unknown}' isn't an option here. Usage: {usage}");
    if (words.Length < least || words.Length > most) throw new UsageError($"Usage: {usage}");
    return new(words, chosen);
}

/// An app, a name and a text of the person's own, which can begin with a hyphen, such as "-20% until March".
static Input ReadText(string[] args, string usage, params string[] options)
{
    if (args.Length < 3 || !args[2].StartsWith('-') || args[2].StartsWith("--")) return Read(args, usage, 2, 3, options);
    var rest = Read([.. args[..2], .. args[3..]], usage, 2, 2, options);
    return rest with { Words = [.. rest.Words, args[2]] };
}

static Provider App(string text)
{
    try { return Providers.Parse(text); }
    catch (GraftException e) { throw new UsageError(e.Message); }
}

static AccountStore Store() => new(AccountStore.DefaultRoot) { UserPath = WindowsPath.OfThisPerson() };
static Account Chosen(Input input) => Store().Find(App(input.Words[0]), input.Words[1]);
static string Title(Account a) => $"{Providers.Label(a.Provider)} ({a.Name}{(a.IsPlace ? ", added folder" : "")})";
static string Command(string verb, Account a) => $"omnigraft {verb} {Providers.Key(a.Provider)} {a.Name}";

static int ShowHelp()
{
    Console.WriteLine(Help.Text);
    return 0;
}

static int List(Input input)
{
    List<Running.Entry>? processes = null;
    try { processes = Running.Snapshot(); }
    catch (GraftException e) { Console.Error.WriteLine(e.Message); } // The rest of the list is still worth showing.
    var apps = Enum.GetValues<Provider>().ToDictionary(p => p, Apps.FindDesktop);
    var rows = Store().All().Where(Apps.IsListed).Select(a => (Account: a, Open: processes is null ? (bool?)null : a.LimitsOnly || !AppParts.HasDesktop(a.Provider) ? null : Running.Find(a, processes, apps[a.Provider]) is not null, Login: SignIn.Read(a))).ToList();
    if (input.Has("--json"))
    {
        WriteJson(rows.Select(r => new
        {
            app = Providers.Key(r.Account.Provider), name = r.Account.Name, isDefault = r.Account.IsDefault,
            open = r.Open, signedIn = r.Login.SignedIn, email = r.Login.Email, group = r.Account.Group, tags = r.Account.Tags, note = r.Account.Note,
            imported = r.Account.Imported, limitsOnly = r.Account.LimitsOnly, dataFolder = r.Account.DataDir, homeFolder = r.Account.HomeDir,
        }));
        return 0;
    }
    WriteTable(["APP", "NAME", "OPEN", "SIGNED IN"], rows.Select(r => new[]
    {
        Providers.Label(r.Account.Provider), r.Account.Name, r.Account.LimitsOnly || !AppParts.HasDesktop(r.Account.Provider) ? "-" : r.Open switch { true => "yes", false => "no", null => "unknown" },
        r.Login.SignedIn switch { true => r.Login.Email ?? "yes", false => "no", null => "unknown" },
    }));
    return 0;
}

static int Agents(Input input)
{
    var all = Store().All();
    using var consoles = ConsoleHelper.Shared = new(Environment.ProcessPath!);
    var agents = new AgentWatch().Look(all.Concat(TokenPlaces.Accounts(TokenChoices.Load(Store().Root), all)).ToList(), default);
    static string Name(AgentState state) => state switch { AgentState.Waiting => "waiting", AgentState.Working => "working", AgentState.Idle => "finished", _ => "unknown" };
    if (input.Has("--json"))
        WriteJson(agents.Select(a => new { app = Providers.Key(a.Home.Provider), name = a.Home.Name, id = a.Id, state = Name(a.State), waitingFor = a.WaitingFor, since = a.Since, title = a.Chat?.Title ?? "", folder = a.Folder, cachedUntil = a.Cache is { } cache && cache.IsKept(DateTimeOffset.Now) ? cache.Until : (DateTimeOffset?)null, lastStep = a.Steps.LastOrDefault() ?? "" }));
    else if (agents.Count == 0) Console.WriteLine("No session of Claude Code, Codex, Kimi or Grok is open.");
    else WriteTable(["APP", "NAME", "STATE", "SINCE", "CONVERSATION"], agents.Select(a => new[] { Providers.Label(a.Home.Provider), a.Home.Name, Name(a.State), a.Since?.ToLocalTime().ToString("g") ?? "-", a.Chat?.Title is { Length: > 0 } title ? title : a.Id }));
    return 0;
}

static int Stopped(Input input)
{
    var all = Store().All();
    using var consoles = ConsoleHelper.Shared = new(Environment.ProcessPath!);
    var stopped = new StoppedWatch(Store().Root).Look(all.Concat(TokenPlaces.Accounts(TokenChoices.Load(Store().Root), all)).ToList(), default);
    if (input.Has("--json")) WriteJson(StoppedCommands.Listed(stopped, DateTimeOffset.Now));
    else return Say(StoppedCommands.List(stopped));
    return 0;
}

static int Programs(Input input)
{
    if (input.Words.Length > 0 && (input.Words is not ["stop", _] || input.Has("--json"))) throw new UsageError($"Usage: {LeftCommands.Usage}");
    var all = Store().All();
    var places = all.Concat(TokenPlaces.Accounts(TokenChoices.Load(Store().Root), all)).ToList();
    using var consoles = ConsoleHelper.Shared = new(Environment.ProcessPath!);
    var (sessions, watch) = (new AgentWatch(), new LeftWatch(Store().Root, saves: false));
    watch.Note(sessions.Look(places, default));
    var left = watch.Look(places);
    if (input.Has("--json")) WriteJson(LeftCommands.Listed(left));
    else if (input.Words is [_, var number]) Console.WriteLine(LeftCommands.Stop(left, number, AccountCommands.Asker(Console.IsInputRedirected, Console.IsErrorRedirected, Console.In, Console.Error), its => watch.Stop(its, sessions.Look(places, default))));
    else return Say(LeftCommands.List(left));
    return 0;
}

static int Add(Input input)
{
    var account = Store().Add(App(input.Words[0]), input.Words[1]);
    Console.WriteLine($"Added {Title(account)}. Its files are in {Path.GetDirectoryName(account.HomeDir)}.");
    if (!AppParts.HasDesktop(account.Provider))
    {
        Console.WriteLine($"To sign in, run '{Command("login", account)}'. {KimiGrok.NoCopies}");
        return 0;
    }
    Console.WriteLine($"To sign in, run '{Command("open", account)}' and sign in there.");
    if (SignIn.Caution(account.Provider) is { } caution) Console.WriteLine(caution);
    if (account.Provider != Provider.Antigravity)
        Console.WriteLine($"To sign in to the {Apps.CliName(account.Provider)} command, run '{Command("login", account)}'.");
    return 0;
}

static int Open(Input input)
{
    var account = Chosen(input);
    account.RefuseIfOnlyRead();
    if (!AppParts.HasDesktop(account.Provider))
    {
        Console.Error.WriteLine($"{Providers.Label(account.Provider)} has no app that OmniGraft can open, so its command starts here.");
        return Launcher.Run(account, [], new(Store().Root));
    }
    if (Launcher.Warning(account) is { } warning) Console.Error.WriteLine(warning);
    if (SameChats.Question(account, Store().All()) is { } same) Console.Error.WriteLine(same);
    Launcher.Open(account);
    Console.WriteLine($"Opening {Title(account)}.");
    if (!account.IsDefault && SignIn.Caution(account.Provider) is { } caution && SignIn.Read(account).SignedIn == false) Console.WriteLine(caution);
    if (FindLauncher() is { } launcher) Taskbar.DressWhenShown(account, launcher, AccountStore.DefaultRoot, TimeSpan.FromSeconds(15));
    return 0;
}

static int Close(Input input)
{
    var account = Chosen(input);
    account.RefuseIfOnlyRead();
    if (!AppParts.HasDesktop(account.Provider)) throw new GraftException($"Accounts of {Providers.Label(account.Provider)} run in a terminal. Close them there.");
    if (Running.Find(account) is null)
    {
        Console.WriteLine($"{Title(account)} isn't open.");
        return 0;
    }
    if (input.Has("--quit"))
    {
        Running.Quit(account);
        Console.WriteLine($"Quit {Title(account)}.");
        return 0;
    }
    switch (Running.Close(account, TimeSpan.FromSeconds(15)))
    {
        case CloseResult.Hidden:
            throw new GraftException($"{Title(account)} has no window open but keeps running. "
                + "To stop it, add --quit. Anything it is still working on stops too.");
        case CloseResult.StillOpen:
            throw new GraftException($"{Title(account)} is still open. It may be asking you something: check its window.");
    }
    Console.WriteLine($"Closed {Title(account)}.");
    return 0;
}

static int Run(string[] args)
{
    if (args.Length == 0) throw new UsageError("Usage: omnigraft run <app> [<name>] [--] [args...]");
    var store = Store();
    var (account, rest, why) = AccountCommands.WhomToRun(store, App(args[0]), args[1..], Environment.CurrentDirectory);
    // Not on the output, which a script may read.
    if (why is not null) Console.Error.WriteLine(why);
    return Launcher.Run(account, rest, new(store.Root));
}

static int Say(IEnumerable<string> lines)
{
    foreach (var line in lines) Console.WriteLine(line);
    return 0;
}

static int Resume(string[] args)
{
    const string usage = "omnigraft resume <app> <name> <id> [--copy | --as <name>]";
    var input = Read(args, usage, 3, 4, "--copy", "--as");
    // The name belongs right behind it, or another word could be taken for it.
    var signs = input.Has("--as") && args.Length == 5 && args[3].Equals("--as", StringComparison.OrdinalIgnoreCase);
    if (input.Has("--as") != signs || input.Words.Length != (signs ? 4 : 3)) throw new UsageError($"Usage: {usage}");
    var account = Store().Find(App(input.Words[0]), input.Words[1]);
    account.RefuseIfOnlyRead();
    var signer = signs ? Store().Find(App(input.Words[0]), input.Words[3]) : account;
    signer.RefuseIfOnlyRead();
    var arguments = signs ? ChatResume.FromAnywhere(account, input.Words[2], signer) : ChatResume.FromAnywhere(account, input.Words[2], input.Has("--copy"));
    var chat = ChatResume.ForCommand(account, input.Words[2], arguments[1], Environment.CurrentDirectory);
    // Nothing writes to the old one when it goes on as a copy.
    if (!input.Has("--copy") && ChatResume.Caution(chat, DateTimeOffset.Now, Store().All()) is { } caution) Console.Error.WriteLine(caution);
    if (input.Has("--copy") && account.Provider == Provider.Kimi)
    {
        if (KimiFork.Begin(account, chat.Id, out var code) is not { } made) return code;
        arguments = ChatResume.FromAnywhere(account, made);
    }
    return Launcher.Run(signer, arguments, new(Store().Root));
}

static int Login(Input input, string? region)
{
    var account = Chosen(input);
    if (region is not null && (account.Provider != Provider.Kimi || KimiGrok.Sites.All(s => s.Region != region)))
        throw new UsageError("--region is only for Kimi, and is global for an account of kimi.ai or mainland-cn for one of kimi.com.");
    if (account.IsDefault)
        throw new GraftException("The default account is the one you already use, and signing in again here could sign you out of it. "
            + $"Sign in from {Providers.Label(account.Provider)} itself, or add another account with 'omnigraft add'.");
    account.RefuseIfOnlyRead();
    switch (account.Provider)
    {
        case Provider.ChatGpt: return Launcher.Run(account, ["login"]);
        case Provider.Kimi or Provider.Grok: return Launcher.Run(account, KimiGrok.SignInWith(account.Provider, region));
        case Provider.Claude:
            Console.WriteLine($"This signs in the claude command. The desktop app has its own sign-in: run '{Command("open", account)}'.");
            return Launcher.Run(account, ["auth", "login"]);
        default:
            Console.WriteLine("Antigravity has no separate sign-in command.");
            Console.WriteLine($"Run '{Command("open", account)}' and sign in inside the app, or run '{Command("run", account)}' and sign in when it asks.");
            return 0;
    }
}

static async Task<int> ShowStatus(Input input)
{
    // An app that is named needs no account.
    List<Provider> apps = input.Words.Length == 1 ? [App(input.Words[0])]
        : [.. Store().All().Where(a => !a.IsDefault || Apps.FindDesktop(a.Provider) is not null || Apps.FindCli(a.Provider) is not null).Select(a => a.Provider).Distinct()];
    var answers = await Task.WhenAll(apps.Select(async a => (App: a, Page: ServiceStatus.PageOf(a), Faults: await ServiceStatus.ReadAsync(a, default))));
    if (input.Has("--json"))
        WriteJson(answers.Select(a => new { app = Providers.Key(a.App), page = a.Page, read = a.Faults is not null, faults = a.Faults?.Select(f => new { title = f.Title, impact = f.Impact, since = f.Since, mayBeFixed = f.MayBeFixed }) }));
    else
        foreach (var (text, isProblem) in StatusView.Lines([.. answers.Select(a => (a.App, a.Faults))]))
            (isProblem ? Console.Error : Console.Out).WriteLine(text);
    var pages = answers.Where(a => a.Page is not null).ToList();
    return pages.Count > 0 && pages.All(a => a.Faults is null) ? 1 : 0;
}

static int ShowPast(Input input)
{
    var store = Store();
    var app = input.Words.Length > 0 ? App(input.Words[0]) : (Provider?)null;
    if (input.Words.Length == 1 && !AppParts.HasLimits(app!.Value)) throw new GraftException(Usage.NotYet(app.Value));
    var accounts = input.Words.Length == 2 ? [Chosen(input)] : UsageAnswer.Listed(store.All(), app);
    if (accounts.Count == 0 && !input.Has("--json")) { Console.WriteLine(UsageAnswer.WhyNone(store.All(), app)); return 0; }
    // How far the count of an account is, while its line is still open.
    var shown = -1;
    void EndCount() { if (shown >= 0) Console.Error.WriteLine(); shown = -1; }
    var failed = new HashSet<Account>();
    var answers = LimitsView.Answers(store, accounts, a => { EndCount(); Console.Error.WriteLine($"{Title(a)}: {LimitsView.NotRead}"); },
        (a, e) => { EndCount(); failed.Add(a); Console.Error.WriteLine($"{Title(a)}: {LimitsView.Unread(e)}"); }, Console.IsErrorRedirected ? null : a =>
        {
            EndCount();
            return new Direct(part => { if ((int)(part * 100) is var now && now > shown) Console.Error.Write($"\rCounting {Title(a)}: {shown = now}% "); });
        });
    EndCount();
    if (input.Has("--json")) WriteJson(answers);
    else foreach (var line in LimitsView.Lines(answers, TokenChoices.Load(store.Root))) Console.WriteLine(line);
    return LimitsView.Code(accounts, failed);
}

static async Task<int> ShowUsage(Input input, int? every)
{
    if (input.Has("--watch") && input.Has("--json")) throw new UsageError("--watch can't be combined with --json.");
    if (every is not null && !input.Has("--watch")) throw new UsageError("--every works only with --watch.");
    IReadOnlyList<Account> Listed() => input.Words.Length switch
    {
        0 => UsageAnswer.Listed(Store().All(), null),
        1 when !AppParts.HasLimits(App(input.Words[0])) => throw new GraftException(Usage.NotYet(App(input.Words[0]))),
        1 => UsageAnswer.Listed(Store().All(), App(input.Words[0])),
        _ => [Chosen(input)],
    };
    var accounts = Listed();
    if (accounts.Count == 0)
    {
        if (input.Has("--json")) WriteJson(Array.Empty<object>());
        else Console.WriteLine(UsageAnswer.WhyNone(Store().All(), input.Words.Length == 1 ? App(input.Words[0]) : null));
        return 0;
    }
    if (input.Has("--watch"))
    {
        using var stop = new CancellationTokenSource();
        await WatchView.RunAsync(Listed, every ?? 5, Title, stop);
        return 0;
    }
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
    var all = Store().All();
    var readings = (await Usage.OnceEachAsync(accounts, a => Task.Run(() => ReadUsage(a, all, timeout.Token)))).Select(r => r.Answer with { Account = r.Account }).ToList();
    var (now, (daysOff, refreshEvery), shares) = (DateTimeOffset.UtcNow, DayChoices(), new Dictionary<(Account, Limit), DailyShare?>());
    foreach (var r in readings.Where(r => r.Usage.Limits.Count > 0))
    {
        var past = PastOf(r);
        foreach (var l in r.Usage.Limits) shares[(r.Account, l)] = DailyShare.Of(l, past, r.Usage.AsOf ?? now, DailyShare.IsCurrent(r.Usage, refreshEvery, now), daysOff, now);
    }

    if (input.Has("--json"))
        WriteJson(readings.Select(r => UsageAnswer.Of(r.Account, r.Usage, r.Error, now, l => shares[(r.Account, l)])));
    else
    {
        var rows = readings.Where(r => r.Error is null).SelectMany(r => r.Usage.Limits.Count == 0
            ? [[Providers.Label(r.Account.Provider), r.Account.Name, r.Usage.Plan ?? "-", "none reported", "-", "-", "-"]]
            : r.Usage.Limits.Select(l => new[]
            {
                // Rounded down, so a limit never looks better than it is.
                Providers.Label(r.Account.Provider), r.Account.Name, r.Usage.Plan ?? "-", l.Name, $"{Math.Floor(l.Remaining):0}%",
                l.Resets?.ToLocalTime().ToString("ddd d MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture) ?? "-", UsageAnswer.Today(shares[(r.Account, l)], now),
            })).ToList();
        if (rows.Count > 0) WriteTable(["APP", "NAME", "PLAN", "LIMIT", "LEFT", "RESETS", "TODAY"], rows);
        foreach (var line in UsageAnswer.AboutToday(shares.Values, daysOff)) Console.WriteLine(line);
        foreach (var r in readings)
            if (LimitSource.ToName(r.Usage.Source, r.Account.ReadFrom) is { } name) Console.WriteLine($"{Title(r.Account)}: read with {name}'s sign-in.");
        foreach (var r in readings)
            if (LimitText.AsOf(r.Usage, now) is { } old) Console.WriteLine($"{Title(r.Account)}: {old}");
        foreach (var r in readings.Where(r => r.Error is null))
            if (readings.First(o => o.Usage == r.Usage) is var first && first.Account != r.Account) Console.WriteLine($"{Title(r.Account)}: the same account as '{first.Account.Name}', so it was read once.");
        foreach (var r in readings.Where(r => r.Error is not null)) Console.Error.WriteLine($"{Title(r.Account)}: {r.Error}");
    }
    // One that took too long may still be saving a sign-in.
    await Usage.FinishAsync();
    return readings.All(r => r.Error is not null) ? 1 : 0;
}

/// The history only makes today's share more exact, so a file that can't be read costs no more than that.
static IReadOnlyList<LimitReading> PastOf(Reading its)
{
    try { return DailyShare.PastOf(new(AccountStore.DefaultRoot), its.Account, its.Usage, SignIn.Read(its.Account) with { Organisation = Usage.OrganisationMark(its.Account) }); }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
}

/// What today's share goes by in the settings of the window.
static (IReadOnlyList<DayOfWeek> DaysOff, int RefreshEvery) DayChoices()
{
    try
    {
        var its = SettingsFile.Look(AccountStore.DefaultRoot);
        return (DailyShare.DaysOffIn(its), DailyShare.RefreshEveryIn(its));
    }
    catch (GraftException) { Console.Error.WriteLine("The settings can't be read, so TODAY counts every day as a working day."); return ([], 10); }
}

static int Resets(Input input)
{
    var (store, now) = (Store(), DateTimeOffset.UtcNow);
    IReadOnlyList<Account> accounts = input.Words.Length == 2 ? [Chosen(input)]
        : [.. store.All().Where(a => (!a.IsDefault || Apps.FindDesktop(a.Provider) is not null || Apps.FindCli(a.Provider) is not null) && (input.Words.Length == 0 || a.Provider == App(input.Words[0])))];
    var all = AccountResets.Look(store.Root, accounts, now);
    var (plans, problem) = ResetsView.Plans(store.Root);
    var rows = ResetsView.Rows(all, plans, input.Words.Length == 0, DateOnly.FromDateTime(now.LocalDateTime));
    if (input.Has("--json")) WriteJson(ResetsView.Json(all, rows, problem));
    else foreach (var line in ResetsView.Lines(all, rows, Title, now, problem)) Console.WriteLine(line);
    return 0;
}

/// 0 is said only for figures that are known. The other two answers have codes of their own, so that a script can tell them from a mistake.
static async Task<int> Check(Input input, int least, string? limit, TimeSpan longest)
{
    var account = Chosen(input);
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
    var answer = await ReadUsage(account, Store().All(), timeout.Token);
    var now = DateTimeOffset.UtcNow;
    var reading = answer.Error is null ? LastReading.From(answer.Usage, now) : LastReading.Of(account, new(Store().Root));
    var check = QuotaCheck.Of(reading, least, limit, longest, answer.Error, now);
    await Usage.FinishAsync();
    switch (check.Result)
    {
        case Quota.Enough: Console.WriteLine($"{Title(account)} has at least {least}% left: {check.Why}"); return 0;
        case Quota.TooLow: Console.WriteLine($"{Title(account)} has less than {least}% left: {check.Why}"); return 3;
        default: Console.Error.WriteLine($"It isn't known whether {Title(account)} has {least}% left. {check.Why}"); return 4;
    }
}

static int Tokens(Input input, string? file, DateTime? from, DateTime? to, List<string> models, List<string> projects)
{
    string? One(params string[] options) => options.Where(input.Has).ToList() is var given && given.Count < 2 ? given.FirstOrDefault()
        : throw new UsageError($"Choose one of {string.Join(", ", options)}.");
    var (period, by, form) = (One("--today", "--week", "--month"), One("--by-model", "--by-project", "--by-day"), One("--json", "--csv"));
    if (period is not null && (from ?? to) is not null) throw new UsageError($"--from and --to can't be combined with {period}.");
    if (from > to) throw new UsageError("The day in --from must not be after the day in --to.");
    if (file is not null && form != "--csv") throw new UsageError("--out works only with --csv.");
    if (form == "--csv" && by is not null) throw new UsageError("--csv lists every reply, so it can't be combined with --by-model, --by-project or --by-day.");
    var store = Store();
    // First, because a count takes longer than finding out that these can't be read.
    var choices = TokenChoices.Load(store.Root);
    if (choices.Off) throw new GraftException(TokenLog.IsOff);
    var all = store.All();
    var accounts = all.Concat(TokenPlaces.Accounts(choices, all)).Where(a => input.Words.Length == 0 || a.Provider == App(input.Words[0])).ToList();
    // An account and an added folder can have the same name. Both count then, each on a line of its own.
    if (input.Words.Length == 2) accounts = accounts.Where(a => a.Name.Equals(input.Words[1], StringComparison.OrdinalIgnoreCase)).ToList() is { Count: > 0 } named ? named : [Chosen(input)];

    var first = period switch
    {
        "--today" => DateTime.Today, "--week" => DateTime.Today.AddDays(-6), "--month" => DateTime.Today.AddDays(-29), _ => from ?? DateTime.MinValue,
    };
    // Names as this command prints them. A folder can also be given without its path.
    projects = projects.Select(p => p.Replace('/', '\\').TrimEnd('\\')).ToList();
    bool Fits(TokenUse use)
    {
        var (day, model, project) = (use.At.LocalDateTime.Date, use.Model.Length > 0 ? use.Model : "unknown", use.Project.Length > 0 ? use.Project : "unknown");
        return day >= first && !(day > to) && (models.Count == 0 || models.Contains(model, StringComparer.OrdinalIgnoreCase))
            && (projects.Count == 0 || projects.Any(p => p.Equals(project, StringComparison.OrdinalIgnoreCase) || !p.Contains('\\') && project.EndsWith('\\' + p, StringComparison.OrdinalIgnoreCase)));
    }
    var prices = new PriceTable(choices);
    var log = new TokenLog(store.Root, store: store);
    var uses = new List<(Account Account, TokenUse Use)>();
    foreach (var account in accounts)
    {
        if (TokenPlaces.IsGone(account)) Console.Error.WriteLine($"{account.HomeDir} isn't there now, so its last counts are used.");
        // The first count of a long history can take a minute.
        var shown = -1;
        var progress = Console.IsErrorRedirected ? null : new Direct(part =>
        {
            if ((int)(part * 100) is var now && now > shown) Console.Error.Write($"\rCounting {Title(account)}: {shown = now}% ");
        });
        uses.AddRange(log.Update(account, progress).Uses.Where(Fits).Select(u => (account, u)));
        if (shown >= 0) Console.Error.WriteLine();
    }
    if (file is not null)
    {
        File.WriteAllText(file, TokenExport.Csv(uses, prices), new System.Text.UTF8Encoding(true));
        Console.WriteLine($"Saved {uses.Count} replies in {Path.GetFullPath(file)}.");
        return 0;
    }
    // Otherwise a folder name in another alphabet becomes question marks. A spreadsheet needs the mark at the start.
    // Not for a pipe, where PowerShell expects what the console uses.
    if (Output.IsFile)
        Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(form == "--csv")) { AutoFlush = true });
    if (form == "--csv") { Console.Write(TokenExport.Csv(uses, prices)); return 0; }

    // A copied conversation is at two accounts, and was paid for once.
    var once = TokenCopies.Once(uses);
    var groups = (by switch
    {
        "--by-model" => once.GroupBy(u => u.Use.Model.Length > 0 ? u.Use.Model : "unknown"),
        "--by-project" => once.GroupBy(u => u.Use.Project.Length > 0 ? u.Use.Project : "unknown", StringComparer.OrdinalIgnoreCase),
        "--by-day" => once.GroupBy(u => u.Use.At.LocalDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)),
        _ => uses.GroupBy(u => Title(u.Account)),
    }).Select(g => (Name: g.Key, Sum: TokenSum.Of(g.Select(u => u.Use), prices))).ToList();
    groups = (by == "--by-day" ? groups.OrderBy(g => g.Name, StringComparer.Ordinal) : groups.OrderByDescending(g => g.Sum.Total)).ToList();
    if (form == "--json")
    {
        WriteJson(groups.Select(g => new
        {
            name = g.Name, input = g.Sum.Input, cacheRead = g.Sum.CacheRead, cacheWrite = g.Sum.CacheWrite, output = g.Sum.Output, total = g.Sum.Total,
            replies = g.Sum.Replies, costUsd = Math.Round(g.Sum.Cost, 4), tokensWithoutPrice = g.Sum.Unpriced, isAtLeast = g.Sum.IsLow,
        }));
        return 0;
    }
    if (groups.Count == 0)
    {
        Console.WriteLine(models.Count + projects.Count == 0 ? "No tokens were found for this time."
            : "No tokens were found for this time, model and project. Use names in full, as --by-model and --by-project show them.");
        return 0;
    }
    var total = TokenSum.Of(once.Select(u => u.Use), prices);
    string[] Line(string name, TokenSum sum) =>
        [name, .. new[] { sum.Input, sum.CacheRead, sum.CacheWrite, sum.Output, sum.Total }.Select(n => n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)),
            sum.Unpriced == sum.Total ? "-" : choices.Convert(sum.Cost).ToString(choices.IsInDollars ? "$#,0.00" : "#,0.00", System.Globalization.CultureInfo.InvariantCulture) + (choices.IsInDollars ? "" : " " + choices.Currency) + (sum.Unpriced > 0 || sum.IsLow ? "+" : "")];
    WriteTable([by switch { "--by-model" => "MODEL", "--by-project" => "PROJECT", "--by-day" => "DAY", _ => "ACCOUNT" }, "INPUT", "CACHE READ", "CACHE WRITE", "OUTPUT", "TOTAL", "API PRICE"],
        groups.Select(g => Line(g.Name, g.Sum)).Concat(groups.Count > 1 ? [Line("Total", total)] : []));
    Console.WriteLine($"\nAPI price: an estimate at list prices of {Prices.Checked.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}{(choices.Changes > 0 ? $" with the prices you changed ({choices.Changes})" : "")}, not what your plan costs."
        + (choices.IsInDollars ? "" : string.Create(System.Globalization.CultureInfo.InvariantCulture, $" In {choices.Currency} at the rate you typed{(choices.RateSet is { } day ? $" on {day:yyyy-MM-dd}" : "")}: 1 USD is {choices.Rate:0.##########} {choices.Currency}."))
        + (by is null && groups.Count > 1 && once.Count < uses.Count ? " The accounts add up to more than the total, because a copied conversation counts at each account that has it, and once in the total." : "")
        + (total.Unpriced > 0 ? " + means some tokens have no known price and aren't in it." : "")
        + (total.IsLow ? " Grok marked some of these counts as too low, so what has them is at least that much." : "")
        + (uses.Any(u => u.Account.Provider is Provider.Kimi or Provider.Grok) ? " Kimi and Grok don't save the use of everything that was stopped, so the real use can be higher." : ""));
    return 0;
}

static async Task<Reading> ReadUsage(Account account, IReadOnlyList<Account> all, CancellationToken cancel)
{
    try { return new(account, await Usage.ReadAsync(account, new(AccountStore.DefaultRoot), all, cancel), null); }
    catch (GraftException e) { return new(account, new([]), e.Message); }
    catch (OperationCanceledException) { return new(account, new([]), "The service took too long to answer. Try again later."); }
    catch (Exception e) { return new(account, new([]), $"Its usage couldn't be read ({e.GetType().Name})."); }
}

static int Rename(Input input)
{
    var renamed = Store().Rename(App(input.Words[0]), input.Words[1], input.Words[2]);
    Console.WriteLine($"Renamed '{input.Words[1]}' to {Title(renamed)}.");
    Say(AccountCommands.AfterRename(Store(), renamed));
    if (!renamed.LimitsOnly) Console.WriteLine($"A desktop shortcut with the old name no longer works. To make a new one, run '{Command("shortcut", renamed)}'.");
    return 0;
}

static int Hooks(Input input)
{
    if (input.Words.Length > 0 && !input.Words[0].Equals("remove", StringComparison.OrdinalIgnoreCase)) throw new UsageError("Use: omnigraft hooks [remove]");
    var store = Store();
    var hooks = new HookFile(store, Environment.ProcessPath!, HookFile.InstanceOf(store.Root));
    if (input.Words.Length == 0)
    {
        var all = store.All().Where(a => a is { Provider: Provider.Claude or Provider.ChatGpt, LimitsOnly: false }).OrderBy(a => a.Provider != Provider.Claude).ToList();
        static string Said(HookLook look) => look.State switch
        {
            HookState.Off => "off", HookState.Elsewhere => "changed, or leads to another place", HookState.Unreadable => look.Problem ?? "can't be read",
            _ when look.AllOff => "on, but hooks are turned off",
            _ when look.Blocked is { } why => $"on, but: {why}",
            _ => look.Trust switch
            {
                HookTrust.NeedsReview => "added, needs a review in Codex", HookTrust.SwitchedOff => "added, but switched off in Codex", HookTrust.TrustedInProfile => "on, only with a profile of Codex",
                HookTrust.Unknown => "added, unknown whether Codex trusts it", _ => "on",
            } + (look.NeverAsks ? "; Codex is set to never ask" : ""),
        };
        WriteTable(["APP", "NAME", "ANSWERS IN OMNIGRAFT", "MESSAGES", "FILE"], all.Select(a => new[] { a.Provider == Provider.ChatGpt ? "Codex" : "Claude Code", a.Name, Said(hooks.Look(a)), a.Provider == Provider.Claude ? Said(hooks.Look(a, HookKind.Say)) : "", HookFile.FileOf(a) }));
        return 0;
    }
    using var ends = HookListen.EndAll(Environment.ProcessPath!);
    List<string> followed = [];
    try { followed = store.All().Where(a => a is { Provider: Provider.ChatGpt, LimitsOnly: false } && hooks.Look(a).IsFollowed).Select(HookFile.FileOf).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }
    // Then the entries are found by what was noted of them.
    catch (GraftException) { }
    var left = hooks.RemoveAll();
    Console.WriteLine(left.Count == 0 ? "No settings of Claude Code or Codex have an entry of this OmniGraft any more." : "The entry is still in these files:");
    foreach (var (file, problem) in left) Console.WriteLine($"  {file}: {problem}");
    foreach (var file in followed.Where(f => left.All(l => !l.File.Equals(f, StringComparison.OrdinalIgnoreCase)))) Console.WriteLine($"Codex will ask you to review an entry of your own in {file} again, because it was behind this one in the same group.");
    return left.Count == 0 ? 0 : 1;
}

static int Remove(Input input)
{
    var account = Chosen(input);
    if (account.IsDefault) throw new GraftException("The default account belongs to the app itself and can't be removed.");
    var delete = input.Has("--delete-data");
    if (account.LimitsOnly)
    {
        if (delete) account.RefuseIfOnlyRead();
        Store().Remove(account, deleteData: false);
        Console.WriteLine($"Removed {Title(account)} from the list. Its folder belongs to another tool and stays as it is: {account.HomeDir}");
        return 0;
    }
    if (account.IsPersonsFolder)
    {
        if (delete) throw new GraftException(Account.FolderStays);
        Store().Remove(account, deleteData: false);
        Console.WriteLine($"Removed {Title(account)} from the list. You made its folder yourself, and it stays as it is: {account.HomeDir}");
        return Say(AccountCommands.AfterRemove(Store(), account));
    }
    RefuseIfOpen(account);

    // An imported account's data folder still belongs to the tool that made it.
    var browser = OwnBrowser.Left(account);
    var hasBrowser = browser.Count > 0;
    string[] own = [.. account.Imported ? Array.Empty<string>() : [account.DataDir!], account.HomeDir!, .. browser];
    if (delete)
    {
        Console.WriteLine($"This deletes the saved sign-in, {(hasBrowser ? "the web sign-in in its own browser, " : "")}settings, local history and kept copies of conversations of {Title(account)}, and can't be undone.");
        Console.WriteLine("Conversations you deleted in OmniGraft before go to the Recycle Bin.");
        foreach (var folder in own) Console.WriteLine("  " + folder);
        if (!input.Has("--yes") && !Confirm())
        {
            Console.WriteLine("Nothing was changed.");
            return 1;
        }
        // It may have been opened while the question was on screen.
        RefuseIfOpen(account);
    }
    Store().Remove(account, delete);
    if (delete) new DeletedChats(Store().Root, new KeptChats(Store().Root)).ForgetAll(account);

    Console.WriteLine($"Removed {Title(account)} from the list.");
    if (!delete)
    {
        Console.WriteLine($"Its files were kept, including any saved sign-in{(hasBrowser ? " and the live web sign-in in its own browser" : "")}:");
        foreach (var folder in own) Console.WriteLine("  " + folder);
    }
    else Console.WriteLine("Its files were deleted.");
    Say(AccountCommands.AfterRemove(Store(), account));
    if (account.Imported) Console.WriteLine($"The app data still belongs to the tool it was imported from and was kept in {account.DataDir}.");
    return 0;
}

static void RefuseIfOpen(Account account)
{
    if (Running.Find(account) is not null)
        throw new GraftException($"{Title(account)} is open. Quit it first, then remove it.");
}

static string OwnVersion() => Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);

/// For what can be confirmed in advance with --yes.
static Func<string, bool> Asker(bool yes, string todo) => about =>
{
    Console.WriteLine(about);
    if (yes) return true;
    if (Console.IsInputRedirected) throw new GraftException($"There is nobody here to confirm this, so nothing was changed. Add --yes to {todo} without asking.");
    Console.Write($"Type yes to {todo}: ");
    return Console.ReadLine()?.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase) == true;
};

static int Settings(Input input)
{
    var root = Store().Root;
    if (input.Words is [var name, var value])
    {
        if (input.Has("--json")) throw new UsageError($"--json only shows settings. Usage: {SettingsView.Usage}");
        return Say(SettingsView.Change(root, name, value, OwnVersion(), Asker(input.Has("--yes"), "change it")));
    }
    if (input.Has("--yes")) throw new UsageError($"--yes is for changing a setting. Usage: {SettingsView.Usage}");
    var own = SettingsFile.Look(root);
    if (input.Has("--json")) { WriteJson(SettingsView.Json(own, input.Words.FirstOrDefault())); return 0; }
    return Say(input.Words is [var one] ? SettingsView.Show(own, one) : SettingsView.List(own));
}

static async Task<int> Update(Input input)
{
    if (input.Words is [var word] && !word.Equals("install", StringComparison.OrdinalIgnoreCase)) throw new UsageError($"Usage: {UpdateView.Usage}");
    var install = input.Words.Length > 0;
    if (install && input.Has("--json") || !install && input.Has("--yes")) throw new UsageError($"Usage: {UpdateView.Usage}");
    Task<string?> Newest() => Releases.NewestAsync(Releases.WantsTests(Store().Root));
    if (input.Has("--json"))
    {
        var newest = await UpdateView.FindAsync(Newest);
        WriteJson(new { version = OwnVersion(), newest, isNewer = Releases.IsNewer(newest, OwnVersion()) });
        return 0;
    }
    return Say(await UpdateView.RunAsync(install, OwnVersion(), Newest, Asker(input.Has("--yes"), "install it"), ask => UpdateView.AskApp(Store().Root, ask)));
}

static bool Confirm()
{
    if (Console.IsInputRedirected)
        throw new GraftException("There is nobody here to confirm this, so nothing was changed. Add --yes to delete without asking.");
    Console.Write("Type yes to delete: ");
    return Console.ReadLine()?.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase) == true;
}

static int Import(Input input)
{
    var isSwitcher = input.Words[0].Equals("codex-switcher", StringComparison.OrdinalIgnoreCase);
    if (!isSwitcher && !input.Words[0].Equals("claude-graft", StringComparison.OrdinalIgnoreCase))
    {
        // 'export' adds the ending by itself, so it can be left out here too.
        var file = File.Exists(input.Words[0]) ? input.Words[0] : input.Words[0] + AccountFile.Ending;
        if (Directory.Exists(input.Words[0]) && !File.Exists(file)) throw new UsageError($"'{input.Words[0]}' is a folder. Name the file in it.");
        if (!File.Exists(file)) throw new UsageError($"There is no file '{input.Words[0]}'. Usage: omnigraft import claude-graft|codex-switcher|<file>");
        if (input.Has("--with-logins")) throw new UsageError("A file brings the logins that are in it. Usage: omnigraft import <file> [--yes]");
        return ImportFile(file, input.Has("--yes"));
    }
    if (input.Has("--yes")) throw new UsageError("--yes is only for a file. Usage: omnigraft import claude-graft|codex-switcher");
    if (isSwitcher) return ImportSwitcher(input.Has("--with-logins"));
    if (input.Has("--with-logins"))
        throw new UsageError("Claude Graft profiles always keep their logins. Usage: omnigraft import claude-graft");
    var profiles = ClaudeGraft.Find();
    if (profiles.Count == 0)
    {
        Console.WriteLine("No Claude Graft profiles were found. A profile shows up here after it has been opened once.");
        return 0;
    }
    var store = Store();
    foreach (var profile in profiles)
    {
        var saved = store.Saved();
        if (saved.FirstOrDefault(a => a.DataDir is { } folder && Files.Same(folder, profile.DataDir)) is { } known)
        {
            Console.WriteLine($"Skipped '{profile.Name}': it is already here as {Title(known)}.");
            continue;
        }
        var name = ClaudeGraft.AccountName(profile.Name, saved.Where(a => a.Provider == Provider.Claude).Select(a => a.Name));
        Console.WriteLine($"Imported '{profile.Name}' as {Title(store.Import(Provider.Claude, name, profile.DataDir, profile.FromEmail))}.");
    }
    Console.WriteLine("Imported profiles stay where Claude Graft keeps them, and both tools can open them.");
    return 0;
}

// The list of commands in PowerShell keeps what was typed, and other programs can see it. It isn't repeated here either.
static void RefuseTypedPassword(string[] args)
{
    if (args.Any(a => a.StartsWith("--pass", StringComparison.OrdinalIgnoreCase)))
        throw new UsageError("A password can't be typed as part of a command, because it would be kept. 'export' makes one, and 'import' asks for it.");
}

static int Export(Input input)
{
    var (store, withLogins) = (Store(), input.Has("--with-logins"));
    if (input.Words.Length == 1 && Enum.GetValues<Provider>().Any(p => Providers.Key(p).Equals(input.Words[0], StringComparison.OrdinalIgnoreCase)))
        throw new UsageError($"The name of the file comes first. For the accounts of one app: omnigraft export <file> {input.Words[0].ToLowerInvariant()}");
    if (Path.GetFileName(input.Words[0]).Length == 0 || Directory.Exists(input.Words[0])) throw new UsageError($"'{input.Words[0]}' is a folder. Add a name for the file.");
    Provider? app = input.Words.Length > 1 ? App(input.Words[1]) : null;
    var accounts = input.Words.Length == 3 ? [store.Find(app!.Value, input.Words[2])]
        : store.All().Where(a => AccountFile.CanSave(a) && (app is null || a.Provider == app)).ToList();
    if (accounts.Count == 0) throw new GraftException("There are no accounts to export. The default ones belong to the apps: sign in to those on the other PC.");
    var file = input.Words[0].EndsWith(AccountFile.Ending, StringComparison.OrdinalIgnoreCase) ? input.Words[0] : input.Words[0] + AccountFile.Ending;
    var password = withLogins ? AccountFile.NewPassword() : null;
    var saved = AccountFile.Save(store, file, accounts, password, replace: false);
    Console.WriteLine($"Saved {(saved.Count == 1 ? "1 account" : $"{saved.Count} accounts")} in {Path.GetFullPath(file)}.");
    foreach (var (account, why) in saved.Without) Console.WriteLine($"{account.Name} went without its login: {why}");
    if (password is null)
    {
        Console.WriteLine("It has names, tags and notes, which anyone who has it can read. On the other PC, sign in once to each.");
        return 0;
    }
    Console.WriteLine($"Password: {password}");
    Console.WriteLine("Write it down: OmniGraft doesn't keep it, and without it the file can't be opened.");
    if (saved.Logins.Count > 0 || saved.Without.Count == 0) Console.WriteLine(saved.Logins.Count == 0 ? "None of these accounts has a login of ChatGPT to take along."
        : $"Holds the ChatGPT login of {string.Join(", ", saved.Logins.Select(a => a.Name))}. A login works in one place only: import it on the other PC, and don't use or sign out of "
            + $"{(saved.Logins.Count == 1 ? "that account" : "those accounts")} here any more. Their limits aren't checked here from now on.");
    return 0;
}

static int ImportFile(string file, bool yes)
{
    var store = Store();
    IReadOnlyList<AccountOffer> offers;
    try { offers = AccountFile.Look(store, file); }
    catch (PasswordNeeded)
    {
        if (Console.IsInputRedirected) throw new GraftException("This file has a password, which has to be typed in a terminal. Or import it in OmniGraft's window, under Settings.");
        offers = AccountFile.Look(store, file, AskPassword());
    }
    WriteTable(["App", "Name", "Login", "About"], offers.Select(o => new[]
    {
        Providers.Label(o.App), o.Name, o.Kind == OfferKind.Known ? "" : o.HasLogin ? "in the file" : "sign in once",
        string.Join(". ", new[] { o.Remark, o.Email is { } email ? $"The file says it is {email}" : "", o.Note ?? "" }.Where(t => t.Length > 0)),
    }));
    // Those that only may be the same account as another are left to the window, where each can be ticked, unless the file has nothing else.
    var chosen = offers.Where(o => o.Kind != OfferKind.Known && (o.Suggested || offers.Count == 1 && !o.IsGuess)).ToList();
    if (chosen.Count == 0)
    {
        Console.WriteLine(offers.All(o => o.Kind == OfferKind.Known) ? "Everything in this file is here already." : "Nothing was changed. Import this in OmniGraft's window, under Settings, where you can choose each.");
        return 0;
    }
    var hasLogin = chosen.Any(o => o.HasLogin);
    var left = offers.Where(o => o.Kind != OfferKind.Known && !chosen.Contains(o)).ToList();
    if (left.Count > 0) Console.WriteLine($"Left out, because it may be an account that is here already: {string.Join(", ", left.Select(o => o.Name))}. You can choose it in OmniGraft's window, under Settings.");
    if (hasLogin) Console.WriteLine("Whoever owns a login sees what is done with it. Import only your own accounts, from files you made.");
    if (!yes)
    {
        if (Console.IsInputRedirected) throw new GraftException("There is nobody here to confirm this, so nothing was changed. Add --yes to import without asking.");
        Console.Write($"Type yes to import {string.Join(", ", chosen.Select(o => o.Name))}: ");
        if (Console.ReadLine()?.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase) != true) { Console.WriteLine("Nothing was changed."); return 1; }
    }
    foreach (var account in AccountFile.Add(store, chosen, onlyHere: false)) Console.WriteLine($"Added {Title(account)}.");
    if (chosen.Any(o => !o.HasLogin)) Console.WriteLine("Open each one without a login and sign in once.");
    if (hasLogin)
    {
        Console.WriteLine("A login works in one place only, so don't use it anywhere else any more. Once you have stopped, turn on checking its limits in OmniGraft's window, with Tags and note in the account's menu.");
        Console.WriteLine(left.Any(o => o.HasLogin) ? "Keep the file: it still has a login that wasn't imported." : "Now delete the file: it still holds the login, also in the Recycle Bin and in backups.");
    }
    return 0;
}

static string AskPassword()
{
    Console.Write("Password of the file (it isn't shown): ");
    var typed = new System.Text.StringBuilder();
    for (; ; )
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter) { Console.WriteLine(); return typed.ToString(); }
        if (key.Key == ConsoleKey.Backspace) { if (typed.Length > 0) typed.Length--; }
        else if (key.KeyChar >= ' ') typed.Append(key.KeyChar);
    }
}

static int ImportSwitcher(bool withLogins)
{
    var logins = CodexSwitcher.Find();
    if (logins.Count == 0)
    {
        Console.WriteLine("Codex Account Switcher has no accounts besides the active ones, which are the default accounts here.");
        return 0;
    }
    if (withLogins && CodexSwitcher.IsRunning())
        throw new GraftException("Codex Account Switcher is running. Quit it from its icon near the clock, then try again.");
    var store = Store();
    var failed = false;
    foreach (var login in logins)
    {
        var saved = store.Saved();
        var account = saved.FirstOrDefault(a => a.Source == login.Source);
        if (account is not null) Console.WriteLine($"'{login.Name}' is already here as {Title(account)}.");
        else
        {
            var name = ClaudeGraft.AccountName(login.Name, saved.Where(a => a.Provider == login.Provider).Select(a => a.Name));
            account = store.Add(login.Provider, name, login.Source, login.FromEmail);
            Console.WriteLine($"Added '{login.Name}' as {Title(account)}.");
        }
        if (!withLogins) continue;
        try
        {
            CodexSwitcher.BringLogin(login, account, store);
            Console.WriteLine("  Brought its login.");
        }
        catch (GraftException e) { failed = true; Console.Error.WriteLine("  " + e.Message); }
    }
    Console.WriteLine(withLogins
        ? "Don't use Codex Account Switcher for these accounts any more: a login used by both tools can stop working."
        : "Open each one and sign in once, or run this again with --with-logins to bring the saved logins.");
    return failed ? 1 : 0;
}

static int Shortcut(Input input)
{
    var account = Chosen(input);
    account.RefuseIfOnlyRead();
    var launcher = FindLauncher() ?? throw new GraftException(
        "OmniGraft.exe, which the shortcut would open, isn't in the folder above this command or beside it. Install OmniGraft again to put it back.");
    Console.WriteLine($"Created {Shortcuts.Create(account, launcher)}.");
    return 0;
}

static int Web(Input input)
{
    var account = Chosen(input);
    var isNew = !OwnBrowser.Has(account);
    var browser = OwnBrowser.Open(Store(), account);
    Console.WriteLine($"Opening {OwnBrowser.Site(account.Provider).Name} as {Title(account)} in {browser}.");
    if (!isNew) return 0;
    Console.WriteLine($"Sign in there once yourself. It is apart from your usual browser and keeps its data in {OwnBrowser.FolderOf(account)}.");
    Console.WriteLine("That folder then holds a live web sign-in: whoever can use your Windows account can open the page as this account. OmniGraft never reads the cookies or passwords in it.");
    Console.WriteLine($"To delete it, remove the account with its files: {Command("remove", account)} --delete-data");
    return 0;
}

static int ShowChat(Input input)
{
    var link = ChatLink.Parse(input.Words.Length == 1 ? input.Words[0] : $"{ChatLink.Scheme}://{Providers.Key(App(input.Words[0]))}/{input.Words[1]}")
        ?? throw new UsageError(input.Words.Length == 1 ? "That isn't a link to a conversation." : "That isn't the ID of a conversation.");
    var launcher = FindLauncher() ?? throw new GraftException("OmniGraft.exe, which shows conversations, isn't in the folder above this command or beside it. Install OmniGraft again to put it back.");
    Launcher.Leave(launcher, "--link", link.ToString());
    Console.WriteLine("Opening the conversation in OmniGraft.");
    return 0;
}

// Released as OmniGraft.exe with this command in a "cli" folder below it. Windows
// ignores case, so the name on disk is what tells the app from omnigraft.exe itself.
static string? FindLauncher()
{
    var here = Files.Full(AppContext.BaseDirectory);
    return new[] { Path.GetDirectoryName(here), here }.OfType<string>()
        .SelectMany(folder => Directory.EnumerateFiles(folder, "OmniGraft.exe"))
        .FirstOrDefault(file => Path.GetFileName(file) == "OmniGraft.exe");
}

/// Only shows. In a terminal, the maker's own line does the rest.
static int ShowCommands(Input input)
{
    var path = Environment.GetEnvironmentVariable("PATH") ?? "";
    var all = Enum.GetValues<Provider>().Select(p => (App: p, Copies: Commands.Find(p, path))).ToList();
    if (input.Has("--json"))
    {
        WriteJson(all.Select(a => new
        {
            app = Providers.Key(a.App), command = Apps.CliName(a.App), install = Commands.InstallLine(a.App), page = Commands.Page(a.App),
            copies = a.Copies.Select(c => new { file = c.File, version = c.Version, source = c.Source.ToString().ToLowerInvariant(), onPath = c.IsOnPath, windowsUses = c.WindowsUses, omnigraftUses = c.OmniGraftUses, update = c.UpdateLine, remove = c.RemoveLine }),
        }));
        return 0;
    }
    foreach (var (app, copies) in all)
    {
        var several = copies.Count(c => c.Source != CommandSource.App) > 1;
        Console.WriteLine($"{Apps.CliName(app)}: {(copies.Count == 0 ? AppParts.HasDesktop(app) ? "not installed" : $"command of {Apps.ProgramName(app)} not found" : several ? $"{copies.Count(c => c.Source != CommandSource.App)} copies" : "installed")}");
        if (copies.Count == 0 && WindowsApp.Find(app) is not null) Console.WriteLine($"  The {Providers.Label(app)} app for Windows was found, but OmniGraft can't open it as an account yet. Accounts here are of {Apps.ProgramName(app)}, which has its own sign-in.");
        if (copies.Count == 0) Console.WriteLine($"  Install:  {Commands.InstallLine(app)}\n  Page:     {Commands.Page(app)}");
        foreach (var copy in copies)
        {
            var source = copy.Source switch
            {
                CommandSource.Maker => $"from {Commands.Maker(app)}'s installer", CommandSource.Npm => "from npm", CommandSource.WinGet => "from WinGet",
                CommandSource.App => app == Provider.ChatGpt ? "part of the ChatGPT app, which updates it" : "part of an app from the Microsoft Store, which updates it",
                _ => "installed in a way OmniGraft can't tell",
            };
            Console.WriteLine($"  {copy.File}");
            Console.WriteLine($"    {copy.Version ?? "version not known"}, {source}{(copy.WindowsUses ? ". This terminal uses it" : "")}{(copy is { OmniGraftUses: true, WindowsUses: false } ? ". OmniGraft uses it" : "")}");
            if (copy.UpdateLine is { } update) Console.WriteLine($"    Update:  {update}");
            if (several && copy.RemoveLine is { } remove) Console.WriteLine($"    Remove:  {remove.Replace("\r\n", "\n             ")}");
        }
        Console.WriteLine();
    }
    Console.WriteLine("The lines are for PowerShell. OmniGraft doesn't look whether a newer version is out.");
    return 0;
}

/// Only the line goes to the output, so that it can be piped. Where it belongs is for a person.
static int ShowCompletion(Input input)
{
    var shell = input.Words[0].ToLowerInvariant();
    if (shell is "cmd") throw new UsageError("The Command Prompt can't complete the words of a command. PowerShell and Git Bash can.");
    if (shell is "pwsh") shell = TabCompletion.PowerShell;
    if (shell is not (TabCompletion.PowerShell or TabCompletion.Bash)) throw new UsageError($"Usage: {Completion.Usage}");
    Console.WriteLine(TabCompletion.Line(shell));
    if (Completion.IsSeen()) Console.Error.WriteLine(Completion.Where(shell));
    return 0;
}

static int Doctor(bool names) => DoctorView.Write(Console.Out, Checkup.AppsNow, Store, FindLauncher, null, apps =>
{
    var failures = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
    var result = HealthCheck.RunAsync(HealthSources.OfThisPc(Store, p => apps.First(a => a.App == p)), failed: failures.Enqueue).GetAwaiter().GetResult();
    foreach (var e in failures) Log(new(LogEvent.CheckFailed, Error: e));
    Log(new(LogEvent.HealthChecked, Number: result.Of(HealthLevel.NeedsYou).Count));
    return result;
}, names, Internet.Choice()) ? 0 : 1;

/// As much as the person chose in the window. A command makes no folder for it and waits only a moment.
static void Log(LogEntry entry)
{
    try
    {
        var root = AccountStore.DefaultRoot;
        if (!Directory.Exists(root) || entry.Level > ProblemLog.DetailIn(root)) return;
        var log = new ProblemLog(root, "command");
        log.Add(entry);
        log.Flush(TimeSpan.FromSeconds(1));
    }
    // Whatever went wrong is told on screen either way.
    catch (Exception e) when (e is not OutOfMemoryException) { }
}

static void WriteJson<T>(T value) =>
    Console.WriteLine(JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));

static void WriteTable(string[] header, IEnumerable<string[]> body)
{
    foreach (var line in Table.Lines(header, body)) Console.WriteLine(line);
}

internal static partial class Output
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern nint GetStdHandle(int which);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern int GetFileType(nint handle);
    public static bool IsFile => Console.IsOutputRedirected && GetFileType(GetStdHandle(-11)) == 1;
}

internal sealed record Input(string[] Words, HashSet<string> Options)
{
    public bool Has(string option) => Options.Contains(option);
}

internal sealed record Reading(Account Account, UsageReport Usage, string? Error);

internal sealed class UsageError(string message) : Exception(message);

/// <summary>Reports at once and in order, which Progress doesn't.</summary>
internal sealed class Direct(Action<double> report) : IProgress<double>
{
    public void Report(double value) => report(value);
}
