using OmniGraft.Core;
using static Arguments;
using static Common;

/// <summary>Opens, closes and starts things as an account, and shows what runs.</summary>
internal static class RunCommands
{
    public static int List(Input input)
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

    public static int Agents(Input input)
    {
        var all = Store().All();
        using var consoles = ConsoleHelper.Shared = new(Environment.ProcessPath!);
        var agents = new AgentWatch().Look(all.Concat(TokenPlaces.Accounts(TokenChoices.Load(Store().Root), all)).ToList(), default);
        var needs = input.Has("--needs");
        if (needs)
        {
            var watch = new UseWatch();
            _ = watch.With(agents);
            // The share of the processor is told from two looks.
            if (agents.Count > 0) Thread.Sleep(1100);
            agents = watch.With(agents);
        }
        static string Name(AgentState state) => state switch { AgentState.Waiting => "waiting", AgentState.Working => "working", AgentState.Idle => "finished", _ => "unknown" };
        if (input.Has("--json"))
            WriteJson(agents.Select(a => new { app = Providers.Key(a.Home.Provider), name = a.Home.Name, id = a.Id, state = Name(a.State), waitingFor = a.WaitingFor, since = a.Since, title = a.Chat?.Title ?? "", folder = a.Folder, cachedUntil = a.Cache is { } cache && cache.IsKept(DateTimeOffset.Now) ? cache.Until : (DateTimeOffset?)null, lastStep = a.Steps.LastOrDefault() ?? "",
                memoryBytes = a.Use?.Memory, processorPercent = a.Use?.Processor is { } share ? Math.Round(share, 1) : (double?)null, sessionsInProgram = a.Use?.Sessions }));
        else if (agents.Count == 0) Console.WriteLine("No session of Claude Code, Codex, Antigravity, Kimi or Grok is open.");
        else
        {
            WriteTable(["APP", "NAME", "STATE", "SINCE", .. needs ? ["MEMORY", "PROCESSOR"] : Array.Empty<string>(), "CONVERSATION"], agents.Select(a => new[] { Providers.Label(a.Home.Provider), a.Home.Name, Name(a.State), a.Since?.ToLocalTime().ToString("g") ?? "-" }
                .Concat(needs ? [a.Use is { } use ? $"{use.Memory >> 20} MB{(use.Sessions > 1 ? " *" : "")}" : "-", a.Use?.Processor is { } part ? $"{part:0.#}%" : "-"] : Array.Empty<string>())
                .Append(a.Chat?.Title is { Length: > 0 } title ? title : a.Id).ToArray()));
            if (needs && agents.Any(a => a.Use?.Sessions > 1)) Console.WriteLine("\n* One program has several of these sessions, so this is for all of them together.");
        }
        return 0;
    }

    public static int Stopped(Input input)
    {
        var all = Store().All();
        using var consoles = ConsoleHelper.Shared = new(Environment.ProcessPath!);
        var stopped = new StoppedWatch(Store().Root).Look(all.Concat(TokenPlaces.Accounts(TokenChoices.Load(Store().Root), all)).ToList(), default);
        if (input.Has("--json")) WriteJson(StoppedCommands.Listed(stopped, DateTimeOffset.Now));
        else return Say(StoppedCommands.List(stopped));
        return 0;
    }

    public static int Programs(Input input)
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

    public static int Open(Input input)
    {
        var account = input.Words.Length > 1 ? Chosen(input) : new PreferredAccounts(Store()).Of(App(input.Words[0]))
            ?? throw new GraftException($"Name an account, or choose one for good: omnigraft prefer {Providers.Key(App(input.Words[0]))} <name>");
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

    public static int Close(Input input)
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

    public static int Run(string[] args)
    {
        if (args.Length == 0) throw new UsageError("Usage: omnigraft run <app> [<name>] [--] [args...]");
        var store = Store();
        var (account, rest, why) = AccountCommands.WhomToRun(store, App(args[0]), args[1..], Environment.CurrentDirectory);
        // Not on the output, which a script may read.
        if (why is not null) Console.Error.WriteLine(why);
        return Launcher.Run(account, rest, new(store.Root));
    }

    /// Only this one session uses the service.
    public static int RunWith(string[] args)
    {
        if (args.Length < 2 || args[0].StartsWith('-')) throw new UsageError($"Usage: {ServiceCommands.WithUsage}");
        var store = Store();
        var (account, rest, why) = AccountCommands.WhomToRun(store, App(args[1]), args[2..], Environment.CurrentDirectory);
        if (why is not null) Console.Error.WriteLine(why);
        return Launcher.Run(account, rest, new(store.Root), args[0]);
    }

    public static int Temporary(string[] args)
    {
        if (args.Length == 0 || args[0].StartsWith('-')) throw new UsageError($"Usage: {TemporarySession.Usage}");
        return TemporarySession.Run(App(args[0]), args[1..] is ["--", .. var behind] ? behind : args[1..], Console.Error.WriteLine);
    }

    public static int Resume(string[] args)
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

    public static int InLinux(Input input) => Linux.Run(Chosen(input), new(Store().Root), Console.Error.WriteLine);

    public static int Login(Input input, string? region)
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
                return Launcher.Run(account, Usage.SignInArguments(account.Provider));
            default:
                Console.WriteLine($"This signs in the agy command. The desktop app can ask for its own sign-in: run '{Command("open", account)}'.");
                return Launcher.Run(account, Usage.SignInArguments(account.Provider));
        }
    }

    public static int Web(Input input)
    {
        var account = Chosen(input);
        var (isNew, page, pages) = (!OwnBrowser.Has(account), input.Words.Length > 2 ? input.Words[2].ToLowerInvariant() : null, OwnBrowser.Pages(account.Provider).Select(p => p.Key).ToList());
        if (page is not null && !pages.Contains(page)) throw new UsageError(pages.Count == 0 ? $"OmniGraft opens only the first page for {Providers.Label(account.Provider)}." : $"The page can be {string.Join(", ", pages[..^1])} or {pages[^1]}.");
        var browser = OwnBrowser.Open(Store(), account, page);
        Console.WriteLine($"Opening {OwnBrowser.Site(account.Provider).Name} as {Title(account)} in {browser}.");
        if (!isNew) return 0;
        Console.WriteLine($"Sign in there once yourself. It is apart from your usual browser and keeps its data in {OwnBrowser.FolderOf(account)}.");
        Console.WriteLine("That folder then holds a live web sign-in: whoever can use your Windows account can open the page as this account. OmniGraft never reads the cookies or passwords in it.");
        Console.WriteLine($"To delete it, remove the account with its files: {Command("remove", account)} --delete-data");
        return 0;
    }

    public static int ShowChat(Input input)
    {
        var link = ChatLink.Parse(input.Words.Length == 1 ? input.Words[0] : $"{ChatLink.Scheme}://{Providers.Key(App(input.Words[0]))}/{input.Words[1]}")
            ?? throw new UsageError(input.Words.Length == 1 ? "That isn't a link to a conversation." : "That isn't the ID of a conversation.");
        var launcher = FindLauncher() ?? throw new GraftException("OmniGraft.exe, which shows conversations, isn't in the folder above this command or beside it. Install OmniGraft again to put it back.");
        Launcher.Leave(launcher, "--link", link.ToString());
        Console.WriteLine("Opening the conversation in OmniGraft.");
        return 0;
    }
}
