using System.IO;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Made-up accounts held in memory, one for each state a row can be in.</summary>
internal partial class DemoBackend : IBackend
{
    private readonly Lock gate = new();
    private readonly List<Account> accounts;
    private readonly HashSet<string> open = ["Claude/default", "Claude/work", "Antigravity/default"];
    private readonly List<Offer> imports =
    [
        new(Provider.Claude, "Side project", "Claude Graft", @"C:\Users\you\Claude\side-project", null),
        new(Provider.ChatGpt, "client", "Codex Account Switcher", null, "codex-switcher:demo"),
    ];
    private readonly Settings settings = new() { NewsSeen = MainModel.VersionNumber };
    /// Antigravity shows as missing when false.
    private readonly bool antigravity;

    public DemoBackend(bool antigravity = true)
    {
        this.antigravity = antigravity;
        accounts =
        [
            Account.Default(Provider.Claude), Made(Provider.Claude, "work") with { Group = "Client", MoreTags = "Berlin" }, Made(Provider.Claude, "studio") with { Imported = true, Note = Phrase.Of("Shared by the design team"), ReadFrom = LimitSource.Command },
            Account.Default(Provider.ChatGpt), Made(Provider.ChatGpt, "work") with { Group = "Client", Note = Phrase.Of("Billed to the client") }, Made(Provider.ChatGpt, "research"), Made(Provider.ChatGpt, "laptop"),
            Account.Default(Provider.Antigravity),
        ];
    }

    /// Accounts of Kimi and Grok, of which one still has to sign in.
    public bool HasNewer
    {
        get;
        init
        {
            field = value;
            if (value) accounts.AddRange([Account.Default(Provider.Kimi), Made(Provider.Kimi, "studio"), Account.Default(Provider.Grok), Made(Provider.Grok, "work") with { Group = "Client" }]);
        }
    }

    /// For pictures of a long list: many accounts, with many and long tags.
    public bool HasMany
    {
        get;
        init
        {
            field = value;
            if (!value) return;
            string[] names = ["northwind-billing", "nightly", "studio-2", "translations-and-reviews-of-the-team", "ops", "archive", "tests", "personal"];
            string?[] tags = ["Client\nBerlin\nUrgent", null, "Design", "Agency for translations and subtitles\nLong running work of the third quarter\nBerlin", "Berlin\nOn call\nClient\nInternal\nNight shift", null, "Internal\nClient", "Mine"];
            foreach (var (name, i) in names.Select((n, i) => (n, i)))
                accounts.Add(Made(i % 3 == 2 ? Provider.ChatGpt : Provider.Claude, name) with { Group = tags[i]?.Split('\n')[0], MoreTags = tags[i] is { } all && all.Contains('\n') ? all[(all.IndexOf('\n') + 1)..] : null, Note = i == 4 ? Phrase.Of("Only for the weekly checks") : null });
        }
    }

    /// For pictures of squares that the person has changed.
    public bool HasMarks
    {
        init
        {
            if (!value) return;
            (string?, string?)[] marks = [("🏠", "Teal"), ("CL", "Ochre"), (null, "Violet"), (null, null), ("CL", "Ochre"), ("🧪", "Green"), ("LT", "Blue"), (null, null)];
            for (var i = 0; i < accounts.Count; i++) accounts[i] = accounts[i] with { Initials = marks[i % marks.Length].Item1, Colour = marks[i % marks.Length].Item2 };
        }
    }
    /// Nothing is left of the first account’s 5-hour limit.
    public bool HasUsedUp { get; init; }
    public bool IsUnpaid { get; init; }
    public bool IsBlocked { get; init; }
    public bool IsNotAllowed { get; init; }
    /// Only so many accounts. 0 for all.
    public int Most { init { if (value > 0) accounts.RemoveRange(Math.Min(value, accounts.Count), Math.Max(0, accounts.Count - value)); } }

    private static Account Made(Provider provider, string name) => new()
    {
        Provider = provider, Name = name, DataDir = $@"C:\Users\you\.omnigraft\profiles\{Providers.Key(provider)}\{name}\data",
        HomeDir = $@"C:\Users\you\.omnigraft\profiles\{Providers.Key(provider)}\{name}\home",
    };

    private static string Id(Account a) => $"{a.Provider}/{a.Name}";

    public IReadOnlyList<Account> Accounts()
    {
        if (ListFails) throw new GraftException(Phrase.Of("accounts.json can’t be read, so nothing was changed. Another program may be using it."));
        lock (gate) return accounts.OrderBy(a => a.Provider).ThenBy(a => !a.IsDefault).ToList();
    }

    public bool Installed(Provider provider) => !HasNoApps && provider switch { Provider.Antigravity => antigravity, Provider.Kimi or Provider.Grok => HasNewer, _ => true };
    public bool HasOther(Provider provider) => HasKimiApp && provider == Provider.Kimi;
    public bool HasKimiApp { get; init; }
    public static readonly Version Newest = new(19, 56994, 1, 0);
    /// Whether the newest Claude is installed, or was only downloaded.
    public bool IsUpdated { get; init; }
    public ClaudeVersions? ClaudeVersions() => HasNoApps ? null : IsUpdated ? new(Newest) : new(new(19, 39161, 7, 0), Newest);
    public void NameWindows(bool on) { }
    public IReadOnlyList<OpenAccount> OpenAccounts(IReadOnlyList<Account> all) { lock (gate) return all.Where(a => open.Contains(Id(a))).Select(a => new OpenAccount(a, false) { Use = new(1_310L << 20, 4, 9), Old = HasOldRuns && a.Provider == Provider.Claude ? new("19.39161.7", "19.56994.1") : null }).ToList(); }
    /// The accounts of Claude that are open have been so since before its update.
    public bool HasOldRuns { get; init; }

    // Its accounts aren't real, so no update closes them.
    public IReadOnlyList<int> AppProcesses(Provider app) => [];
    public Version? InstalledVersion(Provider app) => null;
    /// Whether ChatGPT and Antigravity have an update waiting, while a session of the second account is at work.
    public bool HasWaiting { get; init { field = value; if (value) open.UnionWith(["ChatGpt/default", "ChatGpt/work"]); } }
    public Version? WaitingVersion(Provider app) => HasWaiting ? new(2, 43, 1) : null;
    public bool HasWork(Account account, CancellationToken cancel) => !account.IsDefault;
    public Task<DateTimeOffset?> EndOf(AppMain main, CancellationToken cancel) => Task.FromResult<DateTimeOffset?>(null);
    public IReadOnlyList<DateTimeOffset>? Installs(Provider app, DateTimeOffset since) => null;
    public bool AskToEnd(AppMain main) => true;
    public bool IsLocked => false;

    public SignIn ReadSignIn(Account a) => a.LimitsOnly ? new(true, null) : Id(a) switch
    {
        "Claude/default" => new(true, null) { Claude = new(new("you", "a"), null), Accounts = new(SavedLogin.Works, SavedLogin.None) { AppWho = "you", AppOrganisation = "own", Organisations = 1 } },
        // Its Claude Code is signed in as the person's own account.
        "Claude/work" => new(true, null) { Claude = new(new("client", "b"), new(null, "a")), Accounts = new(SavedLogin.Works, SavedLogin.Works) { AppWho = "client", AppOrganisation = "studio", Organisations = 1, Owner = new("you@example.com", "you@example.com’s Organization") { Who = "you", OrganisationMark = "own" } } },
        "Claude/studio" => new(true, null) { Claude = new(null, new(null, "c")), Accounts = new(SavedLogin.None, SavedLogin.Works) { Owner = new("team@studio.example", "Studio") { Who = "team", OrganisationMark = "studio" } } },
        "ChatGpt/default" when IsFirst && !hasSignedIn => new(false, null),
        "ChatGpt/default" or "ChatGpt/laptop" => new(true, "you@example.com") { Allowance = "demo|YOU@EXAMPLE.COM", Paid = new(DateTimeOffset.Now.AddDays(24), DateTimeOffset.Now.AddDays(-1)) },
        "ChatGpt/work" => new(true, "you@work.example") { Paid = new(DateTimeOffset.Now.AddDays(-3), DateTimeOffset.Now.AddDays(-20)) },
        "Antigravity/default" or "Kimi/default" => new(true, null),
        "Grok/default" => new(true, "you@example.com"),
        "Grok/work" => new(true, "you@work.example"),
        "Kimi/studio" => new(false, null),
        _ => HasMany ? new(true, null) : new(false, null),
    };

    /// Its only entry with two people is given the figures of the first.
    public Task<UsageReport> ReadOtherUsage(Account a, string source, CancellationToken cancel) => ReadUsage(Account.Default(Provider.Claude), cancel);

    public async Task<UsageReport> ReadUsage(Account a, CancellationToken cancel)
    {
        await Task.Delay(300, cancel);
        var now = DateTimeOffset.Now;
        UsageReport Both(double five, double hours, double week, double days, string? plan = null, SavedResets? saved = null, params Limit[] more) =>
            new([new("5-hour", five, now.AddHours(hours), TimeSpan.FromHours(5)), new("Weekly", week, now.AddDays(days), TimeSpan.FromDays(7)), .. more], plan, saved) 
            { Source = a.Provider == Provider.Claude ? a.ReadFrom ?? LimitSource.App : null, Who = a.Provider == Provider.Claude && a.ReadFrom != LimitSource.Command ? "DEMO" : null, ReadAs = ReadSignIn(a).Claude?.Of(a.ReadFrom ?? LimitSource.App) };
        return Id(a) switch
        {
            "Claude/default" when IsUnpaid => throw new UnpaidException(Phrase.Of("The payment for this Claude subscription is overdue, so Claude doesn't report its limits. Pay the open invoice on claude.ai, in Settings under Billing.")),
            "Claude/default" when IsBlocked => throw BlockedAccounts.Find(Provider.Claude, "account_disabled")!,
            "Claude/default" when IsNotAllowed => throw new RefusedException(Usage.NotAllowedText),
            "ChatGpt/default" or "ChatGpt/laptop" when HasCut => Both(93, 2.4, 71, 3.2, "Plus"),
            "Claude/default" when HasUsedUp => Both(0, 1.6, 58, 3.2, "Max 5x"),
            "Claude/default" => Both(72, 2.4, 58, 3.2, "Max 5x", null, new Limit("Fable weekly", 47, now.AddDays(3.2), TimeSpan.FromDays(7), Extra: true) { Covers = "Fable" })
                with { Spending = new(new(4.20m, "USD"), new(50, "USD")) },
            "Claude/work" => Both(6.4, 0.8, 41, 5.1, "Pro"),
            "Claude/studio" => Both(100, 5, 83, 1, "Team"),
            "ChatGpt/default" or "ChatGpt/laptop" => Both(35, 3.3, 64, 2.2, "Plus", new(2, now.AddDays(12))),
            "ChatGpt/work" => throw new GraftException(Phrase.Of("ChatGPT didn't answer. Check your connection; OmniGraft tries again by itself.")),
            "Grok/work" => new([new("Weekly", 62, now.AddDays(2.6), TimeSpan.FromDays(7))], "SuperGrok") { AsOf = now.AddHours(-3) },
            "Grok/grok-bot" => new([new("Weekly", 52, now.AddDays(3), TimeSpan.FromDays(7))], "Grok Bot") { AsOf = now.AddHours(-5) },
            "Grok/default" => throw new NotNotedException(Usage.GrokUnused),
            _ when HasMany && a.Provider != Provider.Antigravity => Both(20 + Id(a).Length * 3 % 80, 2 + Id(a).Length % 3, 15 + Id(a).Length * 7 % 80, 1 + Id(a).Length % 6, "Pro"),
            _ => Both(88, 4.1, 91, 6),
        };
    }

    public bool HasChats(Account account) => true;
    public TokenCount SavedTokens(Account account) => CountTokens(account, new Progress<double>(), default);
    public void ForgetTokens(Account account) { }
    public void EraseTokens() => choices = choices with { Off = true };
    public void FinishErasingTokens() { }
    private TokenChoices choices = new() { Budget = new(500, "USD") };
    public TokenChoices LoadTokenChoices() => choices;
    public TokenChoices ChangeTokenChoices(Func<TokenChoices, TokenChoices> change) => choices = change(choices);

    /// The same made-up chats each time, over the last 330 days, with less use further back.
    public TokenCount CountTokens(Account account, IProgress<double> progress, CancellationToken cancel)
    {
        var (models, share) = Id(account) switch
        {
            "Claude/default" => (new[] { "claude-opus-5-6", "claude-opus-5-6", "claude-haiku-5-5" }, 1.0),
            "Claude/work" => (["claude-sonnet-5-6", "claude-opus-5-6"], 0.7),
            "ChatGpt/default" => (["gpt-6-sol", "gpt-6-sol", HasCut ? "gpt-6-sol" : ""], HasCut ? 6 : 0.5),
            "ChatGpt/work" => (["gpt-6-astra"], 0.2),
            "Kimi/default" => (["kimi-code/k3", "kimi-code/k3.2-flash"], 0.4),
            "Grok/default" => (["grok-4.6"], 0.3),
            "Grok/work" => (["grok-4.6"], 0.15),
            _ => ([], 0),
        };
        if (models.Length == 0) return new([], DateTimeOffset.MinValue);
        string[] projects = ["web-shop", "reports", "website", "app"];
        var (recent, older) = (new Random(Id(account).Sum(c => c)), new Random(Id(account).Length));
        var uses = new List<TokenUse>();
        for (var day = 329; day >= 0; day--)
        {
            // Some days off that all accounts share, or there would be no gaps.
            if (day >= 60 && new Random(day).Next(4) == 0) continue;
            var random = day < 60 ? recent : older;
            var date = DateTimeOffset.Now.AddDays(-day);
            if (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday && random.Next(3) > 0) continue;
            var chats = day < 60 ? 3 : random.Next(day < 200 ? 4 : 2);
            for (var chat = 0; chat < chats; chat++)
            {
                var (model, project) = (models[random.Next(models.Length)], projects[Math.Min(random.Next(4), random.Next(4))]);
                // By the day alone, so that the other figures stay as they were.
                var (helper, tool) = ((day + chat) % 4 == 0 ? "Explore" : "", new[] { "Edit", "Bash\nRead", "", "Read" }[(day + chat) % 4]);
                for (var reply = 0; reply < 12; reply++)
                    uses.Add(WithDetails(new(date.AddHours(-random.Next(0, 9)), model, $@"C:\Users\you\Projects\{project}", $"{day}-{chat}", (long)(random.Next(200, 3000) * share),
                        (long)(random.Next(20_000, 160_000) * share), (long)(random.Next(500, 9000) * share), 0, (long)(random.Next(300, 6000) * share)), account.Provider, helper, tool, day));
            }
        }
        return new(uses.OrderBy(u => u.At).ToList(), DateTimeOffset.MinValue);
    }

    /// Made up from the counts themselves.
    private static TokenUse WithDetails(TokenUse its, Provider app, string helper, string tool, int day) => app is not (Provider.Claude or Provider.ChatGpt) ? its : its with
    {
        Details = new(helper, day % 3 == 0 ? "main" : "new-checkout", tool, (int)(1500 + its.Output * (its.Model.Contains("opus") ? 9 : 7))),
        Pull = app == Provider.Claude && day % 3 != 0 ? $"shop#{120 - day / 9}" : null,
    };

    public void OfferLinks(bool on) { }
    public ChatList LoadChats(Account account, CancellationToken cancel) => DemoChats.List(account) is var list && deleted.Count == 0 ? list : list with { Chats = list.Chats.Where(c => deleted.All(d => d.Deleted!.Place != c.Key)).ToList() };
    public ChatText ReadChat(Chat chat, IProgress<double> progress, CancellationToken cancel) => DemoChats.Read(chat);
    public IReadOnlyList<Chat> HelpersOf(Chat chat, IReadOnlyCollection<string> calls, CancellationToken cancel) => DemoChats.Helpers(chat);
    public IReadOnlyList<Chat> Sharing(Chat chat, IReadOnlySet<string> lines, CancellationToken cancel) =>
        DemoChats.WasSplit(chat) ? LoadChats(chat.Home, cancel).Chats.Skip(2).Take(2).ToList() : [];
    public void CountHelpers(IReadOnlyList<Chat> helpers, Action<Chat, HelperUse?> counted, CancellationToken cancel)
    {
        foreach (var (helper, i) in helpers.Select((h, i) => (h, i))) counted(helper, i == 3 ? null : new("claude-opus-5-5", 410_000 + i * 1_370_000));
    }
    public string? ReadStep(Chat chat, StepPlace place) => DemoChats.Step(chat, place);
    public byte[]? ReadPicture(Chat chat, StepPlace place) => DemoChats.Picture();
    public void ReadWhole(Chat chat, Func<ChatStep, byte[]?, bool> use, IProgress<double> progress, CancellationToken cancel) => DemoChats.EachWhole(chat, use);
    public int SearchChats(IReadOnlyList<Chat> chats, string words, Action<ChatMatch> found, IProgress<double> progress, CancellationToken cancel) => DemoChats.Search(chats, words, found, progress, cancel);
    public int SearchHelpers(IReadOnlyList<Chat> chats, string words, Action<Chat, ChatMatch> found, IProgress<double> progress, CancellationToken cancel)
    {
        foreach (var chat in chats) DemoChats.Search(DemoChats.Helpers(chat), words, match => found(chat, match), new Progress<double>(), cancel);
        return 0;
    }
    public IReadOnlyList<StepPlace> FindInChat(Chat chat, string words, CancellationToken cancel) => DemoChats.Find(chat, words);

    public IReadOnlyList<Agent> Agents(IReadOnlyList<Account> accounts, CancellationToken cancel) => HasNoApps ? [] : DemoChats.Agents(accounts);
    public bool ShowSession(Agent agent, bool guesses) => true;
    public IReadOnlyList<AgentWarning> Check(IReadOnlyList<Agent> agents, GuardRules? rules, CancellationToken cancel) => [];
    public StopResult StopSession(Agent agent) => StopResult.Failed;
    public bool MayBeUnseen(Agent agent) => false;
    public Task<AgentMessage> SendMessageAsync(Agent agent, string text) => Task.FromResult<AgentMessage>(agent.Home.Provider == Provider.Claude ? new ClaudeMessage(agent, text, "") { State = MessageState.Started } : new CodexMessage(agent, text, "") { State = MessageState.Waiting });
    public IReadOnlyDictionary<string, string> WhyNotSay(IReadOnlyList<Agent> agents) => agents.Where(a => a.Home.Provider == Provider.Claude && hooks.Contains(a.Home.Name + HookKind.Say)).DistinctBy(a => a.Key).ToDictionary(a => a.Key, _ => "");
    public AgentMessage LookAt(AgentMessage message) => message;
    public Task<bool> TakeBackAsync(CodexMessage message) => Task.FromResult(true);
    public nint? WindowOf(Agent agent) => null;
    public IReadOnlyList<int> CodexProcesses() => [];
    public (nint Window, bool IsUsed) Front() => (0, true);
    public bool Mark(nint window, AgentState? state) => true;
    public IDisposable KeepAwake() => new CancellationTokenSource();
    private readonly HashSet<string> hooks = ["workAsk", "workSay", "workHold", Account.DefaultName + "Say", "Codex/work", "Codex/research"];
    private static string HookKey(Account account, HookKind kind) => account.Provider == Provider.ChatGpt ? $"Codex/{account.Name}{(kind == HookKind.Hold ? kind : "")}" : account.Name + kind;
    // As if this one had been imported.
    public IReadOnlyList<SentName> NamesSent() { lock (gate) return [.. accounts.Select(a => new SentName(a.Provider, a.Name == "studio" ? "account 3" : a.Name, a.Name))]; }
    public string HookProgram => @"C:\Users\you\AppData\Local\OmniGraft\current\cli\omnigraft.exe";
    public HookLook HookOf(Account account, HookKind kind) => new(hooks.Contains(HookKey(account, kind)) ? HookState.On : HookState.Off) { Trust = account.Provider != Provider.ChatGpt ? null : account.Name == "work" ? HookTrust.Trusted : HookTrust.NeedsReview };
    public void SetHook(Account account, HookKind kind, bool on) { if (on) hooks.Add(HookKey(account, kind)); else hooks.Remove(HookKey(account, kind)); }
    public string HookLines(Account account, HookKind kind) => "{ \"hooks\": { … } }";

    public IReadOnlyList<Offer> ToImport() { lock (gate) return imports.ToList(); }

    public SavedAccounts ExportAccounts(string file, IReadOnlyList<Account> all, string? password) => new(all.Count, []);
    public IReadOnlyList<AccountOffer> LookAtAccounts(string file, string? password) =>
    [
        new() { App = Provider.ChatGpt, Name = "office", HasLogin = true, Email = "you@office.example", Group = "Client" },
        new() { App = Provider.Claude, Name = "travel", Note = Phrase.Of("For the train") },
        new() { App = Provider.ChatGpt, Name = "work", Kind = OfferKind.Known, Remark = Phrase.Of($"Already here as “{Made(Provider.ChatGpt, "work").Name}”"), Suggested = false },
    ];
    public IReadOnlyList<Account> ImportAccounts(IReadOnlyList<AccountOffer> offers, bool onlyHere) => offers.Select(o => Add(o.App, o.Name)).ToList();
    public Account Add(Provider provider, string name) => Insert(Made(provider, Check(provider, name)));

    public Account Import(string name, Offer offer)
    {
        lock (gate) imports.Remove(offer);
        var made = Made(offer.Provider, Check(offer.Provider, name));
        return Insert(offer.DataDir is null ? made : made with { Imported = true, DataDir = offer.DataDir });
    }

    public void BringLogin(Account account, Offer offer) { }

    internal const string GrokBotFolder = @"C:\Users\you\AppData\Roaming\Grok Bot";
    private readonly List<string> signIns = [@"C:\Users\you\.claude-client", @"C:\Users\you\.claude-night-shift", GrokBotFolder];
    public IReadOnlyList<string> FindSignIns() { lock (gate) return signIns.Where(f => accounts.All(a => a.DataDir != f)).ToList(); }
    public Account Watch(string folder) =>
        folder == GrokBotFolder ? Insert(Made(Provider.Grok, Check(Provider.Grok, "grok-bot")) with { Imported = true, LimitsOnly = true, DataDir = folder, HomeDir = folder }) :
        Insert(Made(Provider.Claude, Check(Provider.Claude, System.IO.Path.GetFileName(folder).Trim('.'))) with { Imported = true, LimitsOnly = true, DataDir = folder, HomeDir = folder });

    public PersonsFolder LookAtFolder(Provider app, string folder) => new(app, folder, 14, true, true);
    public Account UseFolder(Provider app, string name, string folder) => Insert(Made(app, Check(app, name)) with { Imported = true, DataDir = folder, HomeDir = folder });

    public Account Rename(Account account, string name)
    {
        var renamed = account with { Name = Check(account.Provider, name) };
        lock (gate)
        {
            accounts[accounts.IndexOf(account)] = renamed;
            if (open.Remove(Id(account))) open.Add(Id(renamed));
        }
        return renamed;
    }

    /// For the picture of what the details say then.
    public bool HasBrokenTags { get; init; }
    public IReadOnlyList<string> TagsOf(Account account) => HasBrokenTags ? throw new GraftException(Phrase.Of($"Tags can’t be changed now, as {Path.Combine(@"C:\Users\you\.omnigraft", "tags.json")} can’t be read. Fix it or move it aside. Everything else here can be saved.")) : account.Tags;
    public Account Describe(Account account, string? group, string note, bool paused, string? readFrom, IReadOnlyList<string>? more = null)
    {
        var changed = account with { Group = group is null ? account.Group : group.Trim() is { Length: > 0 } g ? g : null, MoreTags = more is null ? account.MoreTags : AccountTags.Join(group, more), Note = note.Trim() is { Length: > 0 } n ? n : null, Paused = paused, ReadFrom = readFrom };
        lock (gate) accounts[accounts.IndexOf(account)] = changed;
        return changed;
    }

    public Account Mark(Account account, string? initials, string? colour, string? picture = null)
    {
        var marked = account with { Picture = picture switch { null => account.Picture, "" => null, _ => picture }, Initials = initials is null ? account.Initials : AccountMarks.Initials(initials), Colour = colour is null ? account.Colour : AccountMarks.Colour(colour) };
        lock (gate) accounts[accounts.IndexOf(account)] = marked;
        return marked;
    }

    public void Move(Account account, Account beside, bool after)
    {
        lock (gate)
        {
            accounts.Remove(account);
            accounts.Insert(accounts.IndexOf(beside) + (after || beside.IsDefault ? 1 : 0), account);
        }
    }

    private readonly List<BinnedAccount> binned = [];
    /// For pictures of the page.
    public bool HasBinned { init => binned.Add(new(new() { Provider = Provider.ChatGpt, Name = "side-job", DataDir = @"C:\Users\you\.omnigraft\profiles\chatgpt\side-job\data", HomeDir = @"C:\Users\you\.omnigraft\profiles\chatgpt\side-job\home" }, DateTimeOffset.Now.AddDays(-2), false)); }
    public IReadOnlyList<BinnedAccount> Binned() { lock (gate) return [.. binned]; }
    public Account BringBack(BinnedAccount its) { lock (gate) { binned.Remove(its); accounts.Add(its.Account); return its.Account; } }
    public void Remove(Account account, bool deleteFiles, bool forGood = false)
    {
        lock (gate)
        {
            if (open.Contains(Id(account))) throw new GraftException(Phrase.Of($"“{account.Name}” is open. Close it first, then remove it."));
            accounts.Remove(account);
            if (deleteFiles && !forGood) binned.Insert(0, new(account, DateTimeOffset.Now, false));
        }
    }

    public string? Warning(Account account) => null;
    public string? OpenQuestion(Account account, IReadOnlyList<Account>? together = null) => null;
    public void Open(Account account) { lock (gate) open.Add(Id(account)); SignInSoon(account); }
    public CloseResult Close(Account account) { lock (gate) open.Remove(Id(account)); return CloseResult.Closed; }
    public void Quit(Account account) => Close(account);
    public bool AskToEnd(Account account) => Close(account) == CloseResult.Closed;
    public void CreateShortcut(Account account) { }
    public void OpenTerminal(Account account, string? folder = null) 
    {
        _ = Terminals.Chosen(Terminal, FindTerminals());
        throw new GraftException(Phrase.Of("The demo doesn’t open a terminal."));
    }
    public void OpenTemporary(Provider app, string folder) => OpenTerminal(Account.Default(app));
    public bool IsTerminalGone { get; init; }
    public IReadOnlyList<TerminalApp> FindTerminals() => [.. new[] { Terminals.Usual, Terminals.Windows, Terminals.Newer, Terminals.Older }.Where(k => !IsTerminalGone || k != Terminal).Select(k => new TerminalApp(k, Terminals.NameOf(k), ""))];
    public string Terminal { get; set; } = Terminals.Windows;
    private bool hasFolders = true;
    public IReadOnlyList<string> TerminalFolders() => hasFolders ? [@"C:\Projects\website", @"C:\Projects\shop & stock", @"D:\Old\notes"] : [];
    public void ForgetTerminalFolders() => hasFolders = false;
    public string? FolderProblem(string folder) => folder.StartsWith("D:") ? Phrase.Of($"Drive {folder[0]}: isn’t there now.") : null;
    public string StartLevel { get; init; } = "";
    private readonly Dictionary<string, AccountStart> starts = [];
    public AccountStart StartOf(Account account) => starts.GetValueOrDefault(Id(account)) ?? new() { Folder = @"C:\Projects\website", Level = StartLevel, Options = "--model sonnet --add-dir \"C:\\Projects\\shop & stock\"", Variables = [new("HTTPS_PROXY", null), new("NODE_EXTRA_CA_CERTS", null)] };
    public void SaveStart(Account account, AccountStart start) => starts[Id(account)] = start;
    public bool CanSignIn => true;
    /// Nobody can finish it.
    public Task SignInAsync(Account account, bool withCode, IProgress<SignInStep> show, CancellationToken cancel)
    {
        show.Report(withCode ? new(new("https://auth.openai.com/codex/device"), "DEMO-12345") : new(new("https://auth.openai.com/demo"), null));
        return Task.Delay(Timeout.Infinite, cancel);
    }
    public void OpenPage(SignInStep step) { }
    public void SignInToCommand(Account account, string? region = null) => OpenTerminal(account);
    public bool HasLinux() => true;
    private (Account? From, SetupParts Parts)? setup;
    public (string Project, string Location) Project { get; set; } = ("", "global");
    public (string Project, string Location) ProjectOf(Account account) => Project;
    public void SaveProject(Account account, string project, string location) => Project = (project, location);
    public (Account? From, SetupParts Parts)? SetupOf(Account account) => setup;
    public void UseSetup(Account account, Account? from, SetupParts parts) => setup = from is null ? null : (from, parts);
    public string? PlaceOf(Account account) => null;
    public bool CanMoveFiles(Account account) => !account.IsDefault && !account.LimitsOnly;
    public void MoveFiles(Account account, string? to, CancellationToken cancel) => throw new GraftException(Phrase.Of("The demo changes nothing."));
    public void OpenLinux(Account account) => OpenTerminal(account);
    private string loginFile = "{\n  \"auth_mode\": \"chatgpt\",\n  \"OPENAI_API_KEY\": null,\n  \"tokens\": {\n    \"id_token\": \"made-up\",\n    \"access_token\": \"made-up\",\n    \"refresh_token\": \"made-up\",\n    \"account_id\": \"made-up\"\n  },\n  \"last_refresh\": \"2026-12-20T08:00:00Z\"\n}";
    public string ReadLoginFile(Account account) => loginFile;
    public void SaveLoginFile(Account account, string text, string was, bool isBack = false) => loginFile = text;
    public bool RepairSandbox(Account account) => false;
    public AppLock ReadLock() => AppLock.None;
    /// Only for as long as the demo runs.
    public void SaveLock(AppLock its) { }
    public string? ChosenProgram(Provider app, bool isApp) => null;
    public (string Folder, bool IsChosen) UsualHome(Provider app) => ($@"C:\Users\you\{(app switch { Provider.Claude => ".claude", Provider.ChatGpt => ".codex", Provider.Kimi => ".kimi-code", _ => ".grok" })}", false);
    public void ChooseUsualHome(Provider app, string? folder) => throw new GraftException(Phrase.Of("The demo changes nothing on this PC."));
    public void ChooseProgram(Provider app, bool isApp, string? file) => throw new GraftException(Phrase.Of("The demo changes nothing on this PC."));
    public Account KeepLogin(string name) => throw new GraftException(Phrase.Of("The demo changes nothing on this PC."));
    public string? AppPlace(Provider app) => app switch { Provider.Claude => @"C:\Users\you\AppData\Local\AnthropicClaude\claude.exe", Provider.Antigravity => @"C:\Users\you\AppData\Local\Programs\antigravity\Antigravity.exe", _ => null };
    public IReadOnlyList<CommandCopy> FindCommands(Provider app) => app switch
    {
        Provider.Claude =>
        [
            new(app, @"C:\Users\you\AppData\Roaming\npm\claude.cmd", CommandSource.Npm) { IsOnPath = true, WindowsUses = true, Version = "2.1.301" },
            new(app, @"C:\Users\you\.local\bin\claude.exe", CommandSource.Maker) { IsOnPath = true, OmniGraftUses = true, Version = "2.1.358" },
        ],
        Provider.ChatGpt => [new(app, @"C:\Users\you\AppData\Local\Programs\OpenAI\Codex\bin\codex.exe", CommandSource.Maker) { IsOnPath = true, WindowsUses = true, OmniGraftUses = true, Version = "0.163.0" }],
        Provider.Kimi when HasNewer => [new(app, @"C:\Users\you\.kimi-code\bin\kimi.exe", CommandSource.Maker) { IsOnPath = true, WindowsUses = true, OmniGraftUses = true, Version = "0.61.0" }],
        Provider.Grok when HasNewer => [new(app, @"C:\Users\you\.grok\bin\grok.exe", CommandSource.Maker) { IsOnPath = true, WindowsUses = true, OmniGraftUses = true, Version = "1.4.2" }],
        _ => [],
    };
    public Task UpdateCommandAsync(CommandCopy copy) => throw new GraftException(Phrase.Of("The demo updates nothing."));
    public Task InstallCommandAsync(Provider app) => throw new GraftException(Phrase.Of("The demo installs nothing."));
    public Task<(IReadOnlyDictionary<string, string> Newer, bool Complete)> NewerCommandsAsync(IReadOnlyList<CommandCopy> copies) =>
        Task.FromResult<(IReadOnlyDictionary<string, string>, bool)>((copies.Where(c => c.Version == "2.1.301").ToDictionary(c => c.File, _ => "2.1.358"), true));
    public ChatResume ResumeOf(Chat chat, string? folder = null) => chat.OnlyRead is { } why ? new(why) : chat.Folder.Length > 0 ? new(null, chat.Folder) { Note = ChatResume.NoteOf(chat) } : ChatResume.Of(chat);
    public string? ResumeCaution(Chat chat) => null;
    public void Resume(Chat chat, string? folder = null, bool copy = false, Account? signer = null) => OpenTerminal(signer ?? chat.Home);
    public string ResumeCommand(Chat chat) => throw new GraftException(Phrase.Of("The demo has no conversation to continue."));
    public Func<Chat, Account?> WhoLists(IReadOnlyList<Account> accounts) => _ => null;
    public void ShowFolder(Account account) => throw new GraftException(Phrase.Of("The demo has no folders to show."));
    /// A folder with a space in its name shows how that is written.
    public bool IsInSpacedFolder { get; init; }
    public StatusLineSetup? StatusLineOf(Account account) => StatusLineSetup.FileOf(account) is not { } file ? null
        : StatusLineSetup.Of(account.Provider, account.IsDefault ? account.Provider == Provider.Claude ? @"C:\Users\you\.claude\settings.json" : @"C:\Users\you\.gemini\antigravity-cli\settings.json" : file,
            account.Name switch { "work" => StatusLineState.Other, "studio" => StatusLineState.Ours, _ => StatusLineState.None },
            IsInSpacedFolder ? HookProgram.Replace("you", "Your Name") : HookProgram, new(), true, DateTimeOffset.Now);
    public void ShowStatusLineFile(Account account) => ShowFolder(account);
    public bool HasBrowser(Account account) => account.Name == "studio";
    public bool HasWebSignIn(Account account) => HasBrowser(account);
    public (string Folder, bool IsNew) OnlineFolder(Account account) => throw new GraftException(Phrase.Of("The demo doesn’t open a web page."));
    public string OpenBrowser(Account account, string? page = null) => throw new GraftException(Phrase.Of("The demo doesn’t open a browser."));
    public IReadOnlyDictionary<string, Figures> LoadFigures() => new Dictionary<string, Figures>();
    public void SaveFigures(IReadOnlyDictionary<string, Figures> figures) { }
    public IReadOnlyList<AccountLink> LoadLastOpen() => [];
    /// Somebody else has signed in at one of them.
    public bool HasStranger { get; init; }
    public Dictionary<string, KnownPeople> LoadPeople() => HasStranger
        ? Accounts().Where(a => Id(a) is "ChatGpt/laptop").ToDictionary(Figures.KeyOf, a => new KnownPeople(a.Created, new Dictionary<string, string> { [""] = "BEFORE" })) : [];
    public void SavePeople(IReadOnlyDictionary<string, KnownPeople> people) { }
    public void SaveLastOpen(IReadOnlyList<AccountLink> open) { }
    private readonly Dictionary<string, List<LimitReading>> history = [];
    public IReadOnlyList<LimitReading> LoadHistory(Account account) { lock (gate) return history.GetValueOrDefault(Id(account))?.ToList() ?? []; }
    public void ClearHistory(Account account) { lock (gate) history[Id(account)] = []; }
    public void ClearUnknownHistory(Account account, DateTimeOffset now, string? source) { }
    public void TrimHistory(DateTimeOffset now) { }
    /// The first reading brings a made-up past that ends with it.
    public void AddHistory(Account account, IReadOnlyList<LimitReading> readings)
    {
        lock (gate)
            if (history.TryGetValue(Id(account), out var past)) past.AddRange(readings);
            else history[Id(account)] = [.. readings.SelectMany(r => account.Provider == Provider.ChatGpt ? Following(r) : Before(r)).OrderBy(r => r.At), .. readings];
    }

    private static IEnumerable<LimitReading> Before(LimitReading now)
    {
        var (window, step, random) = (now.Name == "5-hour" ? TimeSpan.FromHours(5) : TimeSpan.FromDays(7), TimeSpan.FromMinutes(30), new Random(now.Name.Length));
        for (var reset = now.Resets!.Value; reset > now.At.AddDays(-30); reset -= window)
        {
            var (start, end) = (reset - window, reset < now.At ? reset : now.At);
            // Nobody works at night.
            var least = reset > now.At ? now.Left : window.TotalDays < 1 && start.ToLocalTime().Hour is >= 20 or < 6 ? 100 : random.Next(3, 80);
            for (var at = start; at < end; at += step)
                yield return now with { At = at, Resets = reset, Left = 100 - Math.Floor((100 - least) * ((at - start) / (end - start))) };
        }
    }

    private IReadOnlyList<Subscription> subscriptions = MadeUp(DateOnly.FromDateTime(DateTime.Now));
    public int KeepChats(IReadOnlyList<Chat> chats, CancellationToken cancel) => chats.Count(KeptChats.CanKeep);
    public int KeepOldChats(IReadOnlyList<Account> accounts, CancellationToken cancel) => 0;
    public void ForgetKept(IReadOnlyList<Chat> chats) { }
    public IReadOnlyList<Account> Exports() => [];
    private readonly List<Chat> deleted = [];
    public IReadOnlyList<string> NotesOnDeleting(IReadOnlyList<Chat> chats, CancellationToken cancel) => [];
    public int DeleteChats(IReadOnlyList<Chat> chats, IReadOnlyList<Account> accounts, CancellationToken cancel) { deleted.AddRange(chats.Select(c => c with { Deleted = new(c.Key, DateTimeOffset.Now, true) })); return chats.Count; }
    public IReadOnlyList<Chat> DeletedChats(IReadOnlyList<Account> accounts) => deleted.ToList();
    public int RestoreChats(IReadOnlyList<Chat> chats, CancellationToken cancel) => deleted.RemoveAll(chats.Contains);
    public void FinishDeleting(IReadOnlyList<Chat> chats) { }
    public int SaveChats(IReadOnlyList<Chat> chats, string file, CancellationToken cancel) => throw new GraftException(Phrase.Of("The demo saves nothing."));
    public IReadOnlyList<PackedChat> LookAtChats(string file) => throw new GraftException(Phrase.Of("The demo opens no files."));
    public (int Added, int Known) AddChats(string file, Account target, CancellationToken cancel) => throw new GraftException(Phrase.Of("The demo opens no files."));
    private readonly List<Account> sharing = [];
    /// For pictures of the dialog.
    public Account[] SharedChats { init => sharing.AddRange(value); }
    public IReadOnlyList<Account> SharesWith(Account account) { lock (gate) return sharing.Contains(account) ? [.. sharing.Where(a => a != account)] : []; }
    public ShareResult Share(IReadOnlyList<Account> together, CancellationToken cancel) { lock (gate) { sharing.AddRange(together.Except(sharing).ToList()); return new(4, 0, 0, 0, null); } }
    public ShareResult BringShared(Account account, CancellationToken cancel) => ShareResult.None;
    public int StopSharing(Account account, bool keep, CancellationToken cancel) { lock (gate) { sharing.Remove(account); if (sharing.Count == 1) sharing.Clear(); return keep ? 0 : 4; } }
    public int CopyChats(IReadOnlyList<Chat> chats, Account target, CancellationToken cancel) => throw new GraftException(Phrase.Of("The demo copies nothing."));
    public int ShowChats(IReadOnlyList<Chat> chats) => throw new GraftException(Phrase.Of("The demo shows nothing in ChatGPT."));
    public void ForgetDeleted(IReadOnlyList<Chat> chats) => deleted.RemoveAll(chats.Contains);
    public (Account Export, int Count, int Unread) OpenExport(IReadOnlyList<string> files, CancellationToken cancel) => throw new GraftException(Phrase.Of("The demo opens no files."));
    public void CloseExport(Account export) { }
    private readonly Dictionary<string, ChatNote> notes = [];
    public IReadOnlyDictionary<string, ChatNote> LoadChatNotes() => new Dictionary<string, ChatNote>(notes);
    public IReadOnlyDictionary<string, ChatNote> ChangeChatNotes(IReadOnlyList<Chat> chats, Func<ChatNote, ChatNote> change)
    {
        foreach (var key in chats.Select(ChatNotes.KeyOf)) notes[key] = change(notes.GetValueOrDefault(key) ?? new());
        return LoadChatNotes();
    }
    public IReadOnlyList<Subscription> LoadSubscriptions() { lock (gate) return subscriptions; }
    public void SaveSubscriptions(IReadOnlyList<Subscription> list) { lock (gate) subscriptions = list; }

    private static IReadOnlyList<Subscription> MadeUp(DateOnly today) =>
    [
        new(Guid.NewGuid(), "Claude Max 5x", new(100, "USD"), Every.Month, today.AddDays(9)) { Account = For(Account.Default(Provider.Claude)) },
        // The day its sign-in names too.
        new(Guid.NewGuid(), "ChatGPT Plus", new(20, "USD"), Every.Month, today.AddDays(24)) { Account = For(Account.Default(Provider.ChatGpt)) },
        new(Guid.NewGuid(), "Claude Pro", new(20, "USD"), Every.Month, today.AddDays(40), Renews: false) { Account = For(Made(Provider.Claude, "work")), Note = Phrase.Of("Until the project ends") },
        new(Guid.NewGuid(), Phrase.Of("Design tool"), new(120, "EUR"), Every.Year, today.AddDays(75)),
    ];
    private static AccountLink For(Account account) => new(MainModel.Key(account), account.Created);

    public Task<int?> RunCommandAsync(string program, string arguments, LimitEvent what, CancellationToken cancel) => Task.FromResult<int?>(0);
    public Settings LoadSettings() => IsUnread ? Settings.Unread("", isDamaged: false) : Look ?? settings;
    /// The look of the real app, for a window that needs nothing else of it.
    public Settings? Look { get; init; }
    /// Only for the view about it.
    public bool IsUnread { get; init; }
    public void SaveSettings(Settings changed) { }
    public bool StartsWithWindows { get; set; }
    /// Only for the views about it.
    public string? NewVersion { get; init; }
    public Task<string?> FindUpdate(bool withTests) => Task.FromResult(NewVersion);
    public Task<string?> NewestVersion() => Task.FromResult<string?>(null);
    /// Only for the view about it.
    public bool HasFaults { get; init; }
    public Task<IReadOnlyList<ServiceFault>?> ReadFaults(Provider app, CancellationToken cancel) => Task.FromResult<IReadOnlyList<ServiceFault>?>(!HasFaults ? [] : app == Provider.Claude
        ? [new("Elevated errors for several models in Claude Code and on claude.ai", "major", DateTimeOffset.Now.AddMinutes(-40), false), new("Slow sign-in", "minor", DateTimeOffset.Now.AddHours(-2), false)]
        : app == Provider.Kimi ? [new("Kimi Code K3 \u54cd\u5e94\u5ef6\u8fdf\u5347\u9ad8", "major", DateTimeOffset.Now.AddMinutes(-25), false)]
        : app == Provider.Grok ? [new("Elevated errors for some requests", "minor", DateTimeOffset.Now.AddHours(-1), true)]
        : [new("File uploads fail for some people", "minor", DateTimeOffset.Now.AddHours(-3), true)]);
    public bool Metered => false;
    public bool HasUpdate() => false;
    public void DropUpdate() { }
    public void ComeBackWithWindow() { }
    public bool IsCommandInUse => false;
    public bool TakeShortNews() => false;

    private Account Insert(Account account) { lock (gate) accounts.Add(account); return account; }

    private string Check(Provider provider, string name)
    {
        name = name.Trim();
        lock (gate)
        {
            if (name.Length == 0) throw new GraftException(Phrase.Of("Use 1 to 40 letters, digits, '-' or '_' for a name, not starting with '-'."));
            if (accounts.Any(a => a.Provider == provider && a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                throw new GraftException(Phrase.Of($"There is already a {Providers.Label(provider)} account called '{name}'."));
        }
        return name;
    }
}
