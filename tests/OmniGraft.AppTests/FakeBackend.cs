using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// A clock that only moves when a test moves it.
internal sealed class Clock { public DateTimeOffset Now = AppTests.Now; }

/// One signed-in and one new Claude account; the other apps aren't installed.
internal sealed partial class FakeBackend : IBackend
{
    private readonly Settings settings = new() { NewsSeen = MainModel.VersionNumber };
    public List<string> Reads { get; } = [];
    public HashSet<string> Open { get; } = [];
    public Exception? UsageProblem { get; set; }
    /// By account.
    public Dictionary<string, Exception> UsageProblems { get; } = [];
    public Exception? ListProblem { get; set; }
    /// Holds up every usage read until it is finished.
    public TaskCompletionSource? Slow { get; set; }
    public Offer? Offer { get; set; }
    public Dictionary<string, List<TokenUse>> Tokens { get; } = [];
    /// Apps that have chats, whether they are installed or not.
    public HashSet<Provider> Chats { get; } = [];
    public bool HasChats(Account account) => Chats.Contains(account.Provider);
    public Exception? TokenProblem { get; set; }
    public List<string> Forgotten { get; } = [];
    /// What was counted the last time, by account.
    public Dictionary<string, List<TokenUse>> SavedCounts { get; } = [];
    public TokenCount SavedTokens(Account account) => TokenProblem is { } e && account.Name == "work" ? throw e : new(SavedCounts.GetValueOrDefault(account.Name) ?? [], default);
    public DateTimeOffset Whole { get; set; }
    public DateTimeOffset? LastUse { get; set; }
    /// The accounts whose tokens were counted.
    public List<string> Counts { get; } = [];
    public Action<Account>? Counting { get; set; }
    public TokenCount CountTokens(Account account, IProgress<double> progress, CancellationToken cancel)
    {
        Counts.Add(account.Name);
        Counting?.Invoke(account);
        return TokenProblem is { } e && account.Name == "work" ? throw e : new(Tokens.GetValueOrDefault(account.Name)?.ToList() ?? [], Whole) { LastUse = LastUse };
    }
    public void ForgetTokens(Account account) => Forgotten.Add(account.Name);
    public Exception? EraseProblem { get; set; }
    public void EraseTokens() { ChangeTokenChoices(c => c with { Off = true }); if (EraseProblem is { } e) throw e; Tokens.Clear(); }
    public void FinishErasingTokens() { if (Choices.Off && EraseProblem is { } e) throw e; }
    public TokenChoices Choices { get; set; } = new();
    public Exception? ChoicesProblem { get; set; }
    public TokenChoices LoadTokenChoices() => ChoicesProblem is { } e ? throw e : Choices;
    public TokenChoices ChangeTokenChoices(Func<TokenChoices, TokenChoices> change) => Choices = ChoicesProblem is { } e ? throw e : change(Choices);
    /// The conversations by the name of the account. One without a list has none.
    public Dictionary<string, ChatList> Conversations { get; } = [];
    public Dictionary<string, Exception> ChatProblems { get; } = [];
    public ChatList LoadChats(Account account, CancellationToken cancel)
    {
        LoadingChats?.Invoke(account);
        return ChatProblems.TryGetValue(account.Name, out var e) ? throw e : account.Provider is Provider.Claude or Provider.Kimi or Provider.Grok ? Conversations.GetValueOrDefault(account.Provider == Provider.Claude ? account.Name : $"{Providers.Label(account.Provider)}: {account.Name}") ?? new([]) : new([]);
    }
    /// Runs on another thread.
    public Action<Account>? LoadingChats { get; set; }
    public Func<Chat, ChatText>? Reading { get; set; }
    public ChatText ReadChat(Chat chat, IProgress<double> progress, CancellationToken cancel) => Reading?.Invoke(chat) ?? new([], false);
    public Dictionary<StepPlace, string> WholeSteps { get; } = [];
    /// Before the rest of a step is handed over. It runs on another thread.
    public Action<StepPlace>? ReadingStep { get; set; }
    public Func<Chat, IReadOnlyCollection<string>, IReadOnlyList<Chat>> Helping { get; set; } = (_, _) => [];
    public IReadOnlyList<Chat> HelpersOf(Chat chat, IReadOnlyCollection<string> calls, CancellationToken cancel) => Helping(chat, calls);
    public Func<IReadOnlyList<Account>, IReadOnlyList<Agent>> Sessions { get; set; } = _ => [];
    public IReadOnlyList<Agent> Agents(IReadOnlyList<Account> accounts, CancellationToken cancel) => Sessions(accounts);
    public List<PastNotice> Notices { get; } = [];
    public Exception? NoticesProblem { get; set; }
    public (IReadOnlyList<PastNotice> Notices, bool Whole, IReadOnlyList<Guid> LeftOut) LoadNotices(DateTimeOffset now) => NoticesProblem is { } e ? throw e : ([.. Notices.AsEnumerable().Reverse().OrderByDescending(n => n.At)], true, []);
    public void AddNotices(IReadOnlyList<PastNotice> notices, DateTimeOffset now) { SavingNotices(); if (NoticesProblem is { } e) throw e; Notices.AddRange(notices); }
    /// Another program can hold the file for a while.
    public Action SavingNotices { get; set; } = () => { };
    public void RemoveNotices(IReadOnlySet<Guid> ids) { if (NoticesProblem is { } e) throw e; Notices.RemoveAll(n => ids.Contains(n.Id)); }
    public Func<Agent, bool> ShowingSession { get; set; } = _ => false;
    public bool ShowSession(Agent agent, bool guesses) { Guessed = guesses; return ShowingSession(agent); }
    public bool? Guessed { get; private set; }
    public Func<IReadOnlyList<Agent>, GuardRules?, IReadOnlyList<AgentWarning>> Warnings { get; set; } = (_, _) => [];
    public IReadOnlyList<AgentWarning> Check(IReadOnlyList<Agent> agents, GuardRules? rules, CancellationToken cancel) => Warnings(agents, rules);
    public List<Agent> Stopped { get; } = [];
    public StopResult StopResult { get; set; }
    public StopResult StopSession(Agent agent) { Stopped.Add(agent); return StopResult; }
    public bool Unseen { get; set; }
    public Func<AgentMessage, AgentMessage> LookingAt { get; set; } = m => m;
    public Func<Agent, string, Task<AgentMessage>> Sending { get; set; } = (agent, text) => Task.FromResult<AgentMessage>(new CodexMessage(agent, text, "1") { State = MessageState.Waiting });
    public bool GivenBack { get; set; } = true;
    public bool MayBeUnseen(Agent agent) => Unseen;
    public Task<AgentMessage> SendMessageAsync(Agent agent, string text) => Sending(agent, text);
    public AgentMessage LookAt(AgentMessage message) => LookingAt(message);
    public Task<bool> TakeBackAsync(CodexMessage message) => TakingBack?.Invoke(message) ?? Task.FromResult(GivenBack);
    public Func<CodexMessage, Task<bool>>? TakingBack { get; set; }
    /// The windows of sessions, by their id.
    public Dictionary<string, nint> Windows { get; } = [];
    public List<int> Codex { get; } = [];
    public IReadOnlyList<int> CodexProcesses() => Codex.ToList();
    public nint? WindowOf(Agent agent) => Windows.TryGetValue(agent.Id, out var window) ? window : null;
    public (nint Window, bool IsUsed) InFront { get; set; } = (0, true);
    public (nint Window, bool IsUsed) Front() => InFront;
    public Dictionary<nint, AgentState> Marks { get; } = [];
    public bool TakesMarks { get; set; } = true;
    public bool Mark(nint window, AgentState? state) { if (state is { } its && TakesMarks) Marks[window] = its; else Marks.Remove(window); return TakesMarks; }
    /// How many requests to stay awake there are now.
    public int Awake { get; private set; }
    public Exception? AwakeProblem { get; set; }
    public Dictionary<string, HookLook> Hooks { get; } = [];
    public Dictionary<string, HookLook> SayHooks { get; } = [];
    /// Those of accounts of ChatGPT, whose names can be the same.
    public Dictionary<string, HookLook> CodexHooks { get; } = [];
    public Dictionary<(Provider, string), HookLook> HoldHooks { get; } = [];
    private Dictionary<string, HookLook> HooksOf(Account account, HookKind kind) => account.Provider == Provider.ChatGpt ? CodexHooks : kind == HookKind.Ask ? Hooks : SayHooks;
    public Exception? HookProblem { get; set; }
    public string HookProgram => Environment.ProcessPath!;
    public IReadOnlyList<SentName> NamesSent() => SentNames.Of(Accounts());
    public HookLook HookOf(Account account, HookKind kind) => kind == HookKind.Hold ? HoldHooks.GetValueOrDefault((account.Provider, account.Name)) ?? new(HookState.Off) : HooksOf(account, kind).GetValueOrDefault(account.Name) ?? new(HookState.Off);
    public void SetHook(Account account, HookKind kind, bool on) { if (HookProblem is { } e) throw e; var look = new HookLook(on ? HookState.On : HookState.Off) { Trust = on && account.Provider == Provider.ChatGpt ? HookTrust.NeedsReview : null }; if (kind == HookKind.Hold) HoldHooks[(account.Provider, account.Name)] = look; else HooksOf(account, kind)[account.Name] = look; }
    public string HookLines(Account account, HookKind kind) => "{ entry }";
    public IDisposable KeepAwake() { if (AwakeProblem is { } e) throw e; Awake++; return new Ends(() => Awake--); }
    private sealed class Ends(Action end) : IDisposable { public void Dispose() => end(); }
    public Func<Chat, IReadOnlyList<Chat>> Others { get; set; } = _ => [];
    public IReadOnlyList<Chat> Sharing(Chat chat, IReadOnlySet<string> lines, CancellationToken cancel) => Others(chat);
    public Action<IReadOnlyList<Chat>, Action<Chat, HelperUse?>, CancellationToken> CountingHelpers { get; set; } = (helpers, counted, _) => { foreach (var h in helpers) counted(h, null); };
    public void CountHelpers(IReadOnlyList<Chat> helpers, Action<Chat, HelperUse?> counted, CancellationToken cancel) => CountingHelpers(helpers, counted, cancel);
    public string? ReadStep(Chat chat, StepPlace place)
    {
        ReadingStep?.Invoke(place);
        return WholeSteps.GetValueOrDefault(place);
    }
    public byte[]? ChatPicture { get; set; }
    public byte[]? ReadPicture(Chat chat, StepPlace place) => ChatPicture;
    /// The steps that the record still has, when they aren't those that were read.
    public Func<Chat, IEnumerable<ChatStep>>? StillThere { get; set; }
    public void ReadWhole(Chat chat, Func<ChatStep, byte[]?, bool> use, IProgress<double> progress, CancellationToken cancel)
    {
        ReadingWhole?.Invoke();
        _ = (StillThere?.Invoke(chat) ?? ReadChat(chat, progress, cancel).Steps).All(s => use(s with { Text = WholeSteps.GetValueOrDefault(s.Place) ?? s.Text }, s.Kind == StepKind.Picture ? ChatPicture : null));
    }
    /// Runs on another thread.
    public Action? ReadingWhole { get; set; }
    /// What a search does. It runs on another thread.
    public Action<IReadOnlyList<Chat>, string, Action<ChatMatch>, IProgress<double>, CancellationToken>? Searching { get; set; }
    public int SearchChats(IReadOnlyList<Chat> chats, string words, Action<ChatMatch> found, IProgress<double> progress, CancellationToken cancel)
    {
        Searching?.Invoke(chats, words, found, progress, cancel);
        return Unsearched;
    }
    public int Unsearched { get; set; }
    public Action<IReadOnlyList<Chat>, Action<Chat, ChatMatch>, CancellationToken>? SearchingHelpers { get; set; }
    public int SearchHelpers(IReadOnlyList<Chat> chats, string words, Action<Chat, ChatMatch> found, IProgress<double> progress, CancellationToken cancel)
    {
        SearchingHelpers?.Invoke(chats, found, cancel);
        return Unsearched;
    }
    public Func<string, IReadOnlyList<StepPlace>>? Finding { get; set; }
    public IReadOnlyList<StepPlace> FindInChat(Chat chat, string words, CancellationToken cancel) => Finding?.Invoke(words) ?? [];
    public bool? OffersLinks { get; private set; }
    public void OfferLinks(bool on) => OffersLinks = on;
    public bool Antigravity { get; set; }
    /// Whether the commands of Kimi and Grok are here, and their extra accounts.
    public bool KimiGrok { get; set; }
    public bool KimiApp { get; set; }
    public bool HasOther(Provider provider) => KimiApp && provider == Provider.Kimi;
    public List<(Provider App, string Name)> NewerOnes { get; } = [];
    public string? Caution { get; set; }
    private Account? imported;

    /// When an account was made. Another one of the same name and folder has another time.
    public Dictionary<string, DateTimeOffset> MadeAt { get; } = [];
    private Account Made(string name) => new() { Provider = Provider.Claude, Name = name, DataDir = @"X:\" + name, HomeDir = @"X:\h" + name, Created = MadeAt.GetValueOrDefault(name) };

    /// Before the list is read. It runs on another thread.
    public Action? Listing { get; set; }
    public IReadOnlyList<Account> Accounts() => Listed(ListProblem) is { } e ? throw e : OnlyThese is { } these ? these
        : new[] { Account.Default(Provider.Claude), Made("work") with { Paused = PausedWork, ReadFrom = WorkReadFrom }, Made("new") with { Imported = NewIsImported }, Account.Default(Provider.ChatGpt), Account.Default(Provider.Antigravity), Account.Default(Provider.Kimi), Account.Default(Provider.Grok) }
            .Concat(imported is null ? [] : [imported])
            .Concat(Antigravity ? [Made("agy") with { Provider = Provider.Antigravity }] : [])
            .Concat(ChatGpts.Keys.Select(n => Made(n) with { Provider = Provider.ChatGpt, Paused = n == PausedChatGpt }))
            .Concat(SignedOutChatGpts.Except(ChatGpts.Keys).Select(n => Made(n) with { Provider = Provider.ChatGpt }))
            .Concat(NewerOnes.Select(o => Made(o.Name) with { Provider = o.App }))
            .Where(a => a.Name != Hidden).Select(a => Tags.TryGetValue(a.Name, out var tags) ? a with { Group = tags.First, MoreTags = tags.More } : a)
            .OrderBy(a => Order is null ? 0 : a.IsDefault ? -1 : Order.IndexOf(a.Name)).ToList();
    private Exception? Listed(Exception? problem) { Listing?.Invoke(); return problem; }
    public bool NewIsImported { get; set; }
    public bool SignedOut { get; set; }
    public string? Email { get; set; }
    public string? Hidden { get; set; }
    public bool HasChatGpt { get; set; }
    public bool Installed(Provider provider) => provider == Provider.Claude || HasChatGpt && provider == Provider.ChatGpt || Antigravity && provider == Provider.Antigravity || KimiGrok && (provider is Provider.Kimi or Provider.Grok);
    public ClaudeVersions? Claude { get; set; }
    public ClaudeVersions? ClaudeVersions() => Claude;
    public HashSet<string> Windowless { get; } = [];
    public Exception? OpenProblem { get; set; }
    /// The accounts that were open the last time.
    public IReadOnlyList<AccountLink> LastOpen { get; set; } = [];
    public IReadOnlyList<AccountLink> LoadLastOpen() => LastOpen;
    /// Who was signed in where.
    public Dictionary<string, KnownPeople> People { get; set; } = [];
    public Dictionary<string, KnownPeople> LoadPeople() => new(People);
    public void SavePeople(IReadOnlyDictionary<string, KnownPeople> people) => People = new(people);
    public void SaveLastOpen(IReadOnlyList<AccountLink> open) => LastOpen = open;
    public bool NamesWindows { get; private set; }
    public void NameWindows(bool on) => NamesWindows = on;
    public IReadOnlyList<OpenAccount> OpenAccounts(IReadOnlyList<Account> accounts) => OpenProblem is { } e ? throw e :
        accounts.Where(a => Open.Contains(a.Name)).Select(a => new OpenAccount(a, Windowless.Contains(a.Name)) { Main = Mains.GetValueOrDefault(a.Name), Old = OldRuns.GetValueOrDefault(a.Name) }).ToList();
    /// Those that are open in an older version, by name.
    public Dictionary<string, OldRun> OldRuns { get; } = [];
    /// The processes of the accounts that are open, by name. One without an entry isn't watched.
    public Dictionary<string, AppMain> Mains { get; } = [];
    public Func<IReadOnlyList<int>> Processes { get; set; } = () => [];
    public IReadOnlyList<int> AppProcesses(Provider app) => Processes();
    /// Of the apps other than Claude.
    public Version? OtherInstalled { get; set; }
    public Version? InstalledVersion(Provider app) => app == Provider.Claude ? Claude?.Installed : OtherInstalled;
    public Dictionary<Provider, Version> WaitingVersions { get; } = [];
    public Version? WaitingVersion(Provider app) => WaitingVersions.GetValueOrDefault(app);
    /// The names of those at work.
    public HashSet<string> AtWork { get; } = [];
    public bool HasWork(Account account, CancellationToken cancel) => AtWork.Contains(account.Name);
    public Func<AppMain, CancellationToken, Task<DateTimeOffset?>> Ending { get; set; } = (_, _) => Task.FromResult<DateTimeOffset?>(null);
    public Task<DateTimeOffset?> EndOf(AppMain main, CancellationToken cancel) => Ending(main, cancel);
    public Func<IReadOnlyList<DateTimeOffset>?> InstallTimes { get; set; } = () => [];
    public IReadOnlyList<DateTimeOffset>? Installs(Provider app, DateTimeOffset since) => InstallTimes()?.Where(i => i >= since).ToList();
    public ClaudeStopState? Stops { get; set; } = ClaudeStopState.Updates;
    public ClaudeStopState? ClaudeStop() => Stops;
    /// What Windows lets happen. False is a no there.
    public Func<bool> Administrator { get; set; } = () => true;
    public Task<bool> StopClaudeUpdatesAsync() { if (!Administrator()) return Task.FromResult(false); Stops = ClaudeStopState.Stopped; return Task.FromResult(true); }
    public Task<bool> LetClaudeUpdateAsync() { if (!Administrator()) return Task.FromResult(false); Stops = ClaudeStopState.Updates; return Task.FromResult(true); }
    public Func<AppMain, Version?> UpdatedTo { get; set; } = _ => null;
    public Version? ClaudeUpdatedTo(AppMain ended, DateTimeOffset at) => UpdatedTo(ended);
    public Func<AppMain, bool> AskingToEnd { get; set; } = _ => true;
    /// Null for a PC on which OmniGraft leaves Claude alone.
    public ClaudeOffer? Offered { get; set; }
    public Func<Task> InstallingClaude { get; set; } = () => Task.CompletedTask;
    public int ClaudeDownloads { get; private set; }
    public int ClaudeDownloadsGone { get; private set; }
    public Func<CancellationToken, Task> DownloadingClaude { get; set; } = _ => Task.CompletedTask;
    public bool CanInstallClaude => Offered is not null;
    public bool CanUpdateClaudeQuietly { get; set; } = true;
    public bool ClaudeIsCleanedUp { get; set; }
    public Func<ClaudeOffer>? Newest { get; set; }
    public bool? ClaudeMayAsk { get; private set; }
    public Func<bool> ClaudeWorks { get; set; } = () => false;
    public bool ClaudeIsAtWork(IReadOnlyList<Account> accounts, IReadOnlyCollection<Account>? closed) { ClosedForClaude = closed?.Select(a => a.Name).ToList(); return ClaudeWorks(); }
    public IReadOnlyList<string>? ClosedForClaude { get; private set; }
    public TimeSpan UnusedFor { get; set; } = TimeSpan.FromHours(1);
    public Task<ClaudeOffer> NewestClaudeAsync(CancellationToken cancel) => Task.FromResult(Newest?.Invoke() ?? Offered!);
    public async Task<IClaudePackage> GetClaudeAsync(ClaudeOffer offer, IProgress<int> progress, CancellationToken cancel) { ClaudeDownloads++; await DownloadingClaude(cancel); return new Package(this); }
    private sealed class Package(FakeBackend its) : IClaudePackage { public Task InstallAsync(bool mayAsk) { its.ClaudeMayAsk = mayAsk; return its.InstallingClaude(); } public bool IsThere => !its.ClaudeIsCleanedUp; public void Dispose() => its.ClaudeDownloadsGone++; }
    public bool AskToEnd(AppMain main) => AskingToEnd(main);
    public bool IsLocked { get; set; }
    /// Extra ChatGPT accounts, with what their sign-in says of whose they are.
    public Dictionary<string, string?> ChatGpts { get; } = [];
    public string? PausedChatGpt { get; set; }
    /// When the sign-in of Claude Code ends.
    public DateTimeOffset? SignInEnds { get; set; }
    public SignIn ReadSignIn(Account account) => ChatGpts.TryGetValue(account.Name, out var whose) ? Look(account, whose) : account.Provider == Provider.Antigravity ? new(null, null)
        : new((account.Name is "work" or "side" || EveryoneSignedIn) && !SignedOut, Email) { Ends = account.Provider == Provider.Claude ? SignInEnds : null, Paid = Paid, Organisation = Organisation, OutOfCommand = OutOfCommand, OutOfApp = OutOfApp, Claude = account.Provider == Provider.Claude ? Claudes.GetValueOrDefault(account.Name) : null, Accounts = account.Provider == Provider.Claude ? Both.GetValueOrDefault(account.Name) : null };
    /// What the sign-ins of a Claude account say, by its name, and which one its limits are read with.
    public Dictionary<string, ClaudeLogins> Claudes { get; } = [];
    public Dictionary<string, string> Sources { get; } = [];
    /// The state of both and whose they are, by the name of the entry.
    public Dictionary<string, ClaudeAccounts> Both { get; } = [];
    /// The readings of the other sign-in, as "work command".
    public List<string> OtherReads { get; } = [];
    public Func<Task<UsageReport>> OtherAnswer { get; set; } = () => Task.FromResult(new UsageReport([new("5-hour", 80, AppTests.Now.AddHours(2))], null));
    public Task<UsageReport> ReadOtherUsage(Account account, string source, CancellationToken cancel) { lock (OtherReads) OtherReads.Add($"{account.Name} {source}"); return OtherAnswer(); }
    private SignIn Look(Account account, string? whose)
    {
        Looking?.Invoke(account);
        return new(true, account.Name == WithKey ? null : "you@example.com") { Allowance = whose };
    }
    /// Called before the sign-in of an extra ChatGPT account is read.
    public Action<Account>? Looking { get; set; }
    /// The ChatGPT account that is signed in with an API key, which names nobody.
    public string? WithKey { get; set; }
    public bool OutOfCommand { get; set; }
    /// Only Claude Code is signed in, and the app isn't.
    public bool OutOfApp { get; set; }
    /// The workspace, as ChatGPT names it.
    public string? Allowance { get; set; }
    public PaidUntil? Paid { get; set; }
    public string? Plan { get; set; }
    public bool EveryoneSignedIn { get; set; }
    public bool PausedWork { get; set; }
    public string? WorkReadFrom { get; set; }
    /// The sign-in a report says it used.
    public string? Source { get; set; }
    /// The mark of the one in use.
    public string? Organisation { get; set; }
    /// Of the 5-hour limit, in percent.
    public double Left { get; set; } = 6;
    public SavedResets? Saved { get; set; }
    public int? SavedCount { get; set; }
    /// By account, in place of the two that everyone has.
    public Dictionary<string, List<Limit>> Limits { get; } = [];
    /// By account, what its next answer waits for.
    public Dictionary<string, TaskCompletionSource> Answers { get; } = [];
    public async Task<UsageReport> ReadUsage(Account account, CancellationToken cancel)
    {
        lock (Reads) Reads.Add(account.Name);
        if (Slow is { } slow) await slow.Task;
        if (Answers.Remove(account.Name, out var answer)) await answer.Task;
        return (UsageProblem ?? UsageProblems.GetValueOrDefault(account.Name)) is { } e ? throw e : new(Limits.GetValueOrDefault(account.Name) ?? [new("5-hour", Left, AppTests.Now.AddHours(3)), new("weekly", 60, AppTests.Now.AddDays(3))], Plan, Saved) { Source = account.Provider == Provider.Claude ? Sources.GetValueOrDefault(account.Name, Source!) : Source, Who = Source == LimitSource.App ? Organisation : null, ReadAs = Claudes.GetValueOrDefault(account.Name)?.Of(Sources.GetValueOrDefault(account.Name, Source!)), Allowance = Allowance, AsOf = NotedAt, Stopped = StoppedBy, SavedCount = SavedCount };
    }
    /// Why nothing works though limits have room, as the service says it.
    public string? StoppedBy { get; set; }
    /// When the app itself wrote the figures down.
    public DateTimeOffset? NotedAt { get; set; }
    public Dictionary<string, Figures> Figures { get; set; } = [];
    public IReadOnlyDictionary<string, Figures> LoadFigures() => Figures;
    public void SaveFigures(IReadOnlyDictionary<string, Figures> all) => Figures = new(all);
    /// By account, as the file would hold them.
    public Dictionary<string, List<LimitReading>> History { get; } = [];
    public Exception? HistoryProblem { get; set; }
    /// The accounts whose history can't be read.
    public HashSet<string> UnreadHistories { get; } = [];
    /// Holds up the reading of the history, as a busy disk would.
    public ManualResetEventSlim HistoryReady { get; } = new(true);
    public IReadOnlyList<LimitReading> LoadHistory(Account account) { HistoryReady.Wait(TimeSpan.FromSeconds(30)); lock (History) return HistoryProblem is { } e ? throw e : UnreadHistories.Contains(account.Name) ? throw new IOException("In use.") : History.GetValueOrDefault(account.Name)?.ToList() ?? []; }
    public void AddHistory(Account account, IReadOnlyList<LimitReading> readings) { lock (History) History[account.Name] = [.. History.GetValueOrDefault(account.Name) ?? [], .. readings]; }
    public void ClearHistory(Account account) { lock (History) if (HistoryProblem is { } e) throw e; else History.Remove(account.Name); }
    public void ClearUnknownHistory(Account account, DateTimeOffset now, string? source) { lock (History) if (HistoryProblem is { } e) throw e; else History.GetValueOrDefault(account.Name)?.RemoveAll(r => r.Who is null && (source is null || r.Source == source)); }
    public List<DateTimeOffset> Trims { get; } = [];
    public void TrimHistory(DateTimeOffset now) { lock (History) Trims.Add(now); }
    public IReadOnlyList<Subscription> Subscriptions { get; set; } = [];
    public Exception? SubscriptionsProblem { get; set; }
    public List<Chat> KeptChats { get; } = [];
    public Exception? KeepProblem { get; set; }
    public int KeepChats(IReadOnlyList<Chat> chats, CancellationToken cancel) { if (KeepProblem is { } e) throw e; KeptChats.AddRange(chats); return chats.Count; }
    public int KeepOldChats(IReadOnlyList<Account> accounts, CancellationToken cancel) => KeepProblem is { } e ? throw e : 2;
    public List<Account> Opened { get; } = [];
    public List<Chat> Deleted { get; } = [];
    public List<Chat> Finished { get; } = [];
    public IReadOnlyList<string> DeletingNotes { get; set; } = [];
    public Exception? DeleteProblem { get; set; }
    public IReadOnlyList<string> NotesOnDeleting(IReadOnlyList<Chat> chats, CancellationToken cancel) => DeletingNotes;
    public int DeleteChats(IReadOnlyList<Chat> chats, IReadOnlyList<Account> accounts, CancellationToken cancel)
    {
        if (DeleteProblem is { } e) throw e;
        foreach (var chat in chats)
        {
            Deleted.Add(chat with { Deleted = new(chat.Id, AppTests.Now, true) });
            Conversations[chat.Home.Name] = Conversations[chat.Home.Name] with { Chats = Conversations[chat.Home.Name].Chats.Where(c => c.Id != chat.Id).ToList() };
        }
        return chats.Count;
    }
    public IReadOnlyList<Chat> DeletedChats(IReadOnlyList<Account> accounts) => Deleted.ToList();
    public List<string> Copied { get; } = [];
    public int CopyChats(IReadOnlyList<Chat> chats, Account target, CancellationToken cancel) { Copied.AddRange(chats.Select(c => $"{c.Id} to {target.Name}")); return chats.Count; }
    public IReadOnlyList<PackedChat> Packed { get; set; } = [];
    public int SaveChats(IReadOnlyList<Chat> chats, string file, CancellationToken cancel) { Copied.Add($"{chats.Count} in {file}"); return chats.Count; }
    public IReadOnlyList<PackedChat> LookAtChats(string file) => Packed;
    public (int Added, int Known) AddChats(string file, Account target, CancellationToken cancel) { Copied.Add($"{file} to {target.Name}"); return (Packed.Count(c => c.App == target.Provider), 1); }
    public int ShowChats(IReadOnlyList<Chat> chats) { Copied.AddRange(chats.Select(c => c.Id + " shown")); return chats.Count; }
    public int RestoreChats(IReadOnlyList<Chat> chats, CancellationToken cancel)
    {
        foreach (var chat in chats)
        {
            Deleted.Remove(chat);
            Conversations[chat.Home.Name] = Conversations[chat.Home.Name] with { Chats = [.. Conversations[chat.Home.Name].Chats, chat with { Deleted = null }] };
        }
        return chats.Count;
    }
    public void FinishDeleting(IReadOnlyList<Chat> chats) => Finished.AddRange(chats);
    public void ForgetDeleted(IReadOnlyList<Chat> chats) => Deleted.RemoveAll(chats.Contains);
    public Func<IReadOnlyList<string>, (Account Export, int Count, int Unread)> Opening { get; set; } = _ => throw new GraftException("No conversations of claude.ai were found in this file.");
    public IReadOnlyList<Account> Exports() => Opened.ToList();
    public (Account Export, int Count, int Unread) OpenExport(IReadOnlyList<string> files, CancellationToken cancel) { var its = Opening(files); Opened.Add(its.Export); return its; }
    public void CloseExport(Account export) => Opened.Remove(export);
    public void ForgetKept(IReadOnlyList<Chat> chats) => KeptChats.RemoveAll(chats.Contains);
    private readonly Dictionary<string, ChatNote> notes = [];
    public IReadOnlyDictionary<string, ChatNote> LoadChatNotes() => NotesProblem is { } e ? throw e : new Dictionary<string, ChatNote>(notes);
    public Exception? NotesProblem { get; set; }
    public IReadOnlyDictionary<string, ChatNote> ChangeChatNotes(IReadOnlyList<Chat> chats, Func<ChatNote, ChatNote> change)
    {
        foreach (var key in chats.Select(ChatNotes.KeyOf)) notes[key] = change(notes.GetValueOrDefault(key) ?? new());
        return LoadChatNotes();
    }
    public IReadOnlyList<Subscription> LoadSubscriptions() => SubscriptionsProblem is { } e ? throw e : Subscriptions;
    public void SaveSubscriptions(IReadOnlyList<Subscription> list) { if (SubscriptionsProblem is { } e) throw e; Subscriptions = list; }
    /// The events the person's program was started for. None is really started.
    public List<LimitEvent> LimitEvents { get; } = [];
    public Func<int?> CommandEnds { get; set; } = () => 0;
    public Task<int?> RunCommandAsync(string program, string arguments, LimitEvent what, CancellationToken cancel) { lock (LimitEvents) LimitEvents.Add(what); return Task.FromResult(CommandEnds()); }
    /// A folder to really save the settings in.
    public string? SettingsIn { get; set; }
    public Settings LoadSettings() => SettingsIn is null ? settings : Settings.Load(SettingsIn);
    public Exception? SettingsProblem { get; set; }
    public int SettingsSaves { get; private set; }
    public void SaveSettings(Settings changed) { SettingsSaves++; if (SettingsProblem is { } e) throw e; if (SettingsIn is not null) changed.Save(SettingsIn); }
    public bool StartsWithWindows { get; set; }
    public string? NewVersion { get; set; }
    public Exception? UpdateProblem { get; set; }
    public Exception? InstallProblem { get; set; }
    public bool Metered { get { LooksAt?.Invoke("connection"); return field; } set; }
    /// Told on another thread that this is looked at now. It goes on once this returns.
    public Action<string>? LooksAt { get; set; }
    public int Downloads { get; private set; }
    public int UpdateChecks { get; private set; }
    public bool Installing { get; set; }
    public int Looks { get; private set; }
    /// Null for a page that can't be read.
    public IReadOnlyList<ServiceFault>? Faults { get; set; } = [];
    public List<Provider> FaultReads { get; } = [];
    public Task<IReadOnlyList<ServiceFault>?> ReadFaults(Provider app, CancellationToken cancel) { lock (FaultReads) FaultReads.Add(app); return FaultsError is { } error ? Task.FromException<IReadOnlyList<ServiceFault>?>(error) : Task.FromResult(Faults); }
    public Exception? FaultsError { get; set; }
    public Task<string?> NewestVersion() { Looks++; return Task.FromResult(NewVersion); }
    /// Out only for those who chose test versions.
    public string? TestVersion { get; set; }
    public async Task<string?> FindUpdate(bool withTests)
    {
        UpdateChecks++;
        var found = CheckAnswer is { } answer ? await answer.Task : withTests && TestVersion is { } test ? test : NewVersion;
        lastAnswer = (found, Published);
        return found;
    }
    /// As in Updates, what is here is only ever compared with the last answer, not with what is out by now.
    private (string? Version, int Published) lastAnswer;
    public TaskCompletionSource<string?>? CheckAnswer { get; set; }
    /// Holds a download until it is set or cancelled.
    public TaskCompletionSource? DownloadEnds { get; set; }
    /// As one that came to its end just before it was cancelled.
    public bool IgnoresCancel { get; set; }
    public int Dropped { get; private set; }
    public void DropUpdate() { Dropped++; OnDisk = null; }
    /// Goes up when a version is published again with other contents.
    public int Published { get; set; }
    /// The package that waits to be installed.
    public (string? Version, int Published)? OnDisk { get; set; }
    public bool HasUpdate() { LooksAt?.Invoke("package"); if (lastAnswer.Version is null || OnDisk != lastAnswer) OnDisk = null; return OnDisk is not null; }
    public async Task DownloadUpdate(Action<int> progress, CancellationToken cancel)
    {
        Downloads++;
        if (UpdateProblem is { } e) throw e;
        if (DownloadEnds is { } ends)
        {
            progress(40);
            await ends.Task.WaitAsync(IgnoresCancel ? default : cancel);
        }
        OnDisk = lastAnswer;
    }
    /// Runs on another thread.
    public Action? Preparing { get; set; }
    /// What was handed to the installer.
    public (string? Version, int Published)? Applied { get; private set; }
    /// Asked before each quiet installation.
    public Func<bool> InUse { get; set; } = () => false;
    public bool IsCommandInUse => InUse();
    public bool HasShortNews { get; set; }
    public bool TakeShortNews() => HasShortNews && !(HasShortNews = false);
    public bool? CameBackWithWindow { get; private set; }
    public bool WasByItself { get; private set; }
    public bool CameBackMinimized { get; private set; }
    public bool CameBackBehind { get; private set; }
    public LeftWindow? Kept { get; private set; }
    public bool CanKeep { get; set; } = true;
    public bool KeepWindow(LeftWindow? left) { Kept = CanKeep ? left : null; return CanKeep; }
    public void InstallUpdateAfterExit(bool withWindow, bool byItself = false, bool minimized = false, bool behind = false) { (CameBackWithWindow, WasByItself, CameBackMinimized, CameBackBehind) = (withWindow, byItself, minimized, behind); Preparing?.Invoke(); if (InstallProblem is { } e) throw e; (Installing, Applied) = (true, OnDisk); }
    public void ComeBackWithWindow() => CameBackWithWindow = true;
    public IReadOnlyList<Offer> ToImport() => Offer is null ? [] : [Offer];
    public Func<string, string?, IReadOnlyList<AccountOffer>> LookingAtFile { get; set; } = (_, _) => [];
    public IReadOnlyList<AccountOffer> LookAtAccounts(string file, string? password) => LookingAtFile(file, password);
    public List<(string Names, bool OnlyHere)> ImportedOffers { get; } = [];
    public Exception? ImportProblem { get; set; }
    /// Runs on another thread.
    public Action? Importing { get; set; }
    public IReadOnlyList<Account> ImportAccounts(IReadOnlyList<AccountOffer> offers, bool onlyHere)
    {
        Importing?.Invoke();
        if (ImportProblem is { } e) throw e;
        ImportedOffers.Add((string.Join(",", offers.Select(o => o.Name)), onlyHere));
        imported = Made(offers[0].Name);
        return [.. offers.Select(o => Made(o.Name) with { Provider = o.App })];
    }
    public List<(string File, string Names, string? Password)> Exported { get; } = [];
    /// Runs on another thread.
    public Action? Exporting { get; set; }
    public Func<Account, bool> HasLoginToTake { get; set; } = a => a.Name == "work";
    public SavedAccounts ExportAccounts(string file, IReadOnlyList<Account> accounts, string? password)
    {
        Exporting?.Invoke();
        Exported.Add((file, string.Join(",", accounts.Select(a => a.Name)), password));
        return new(accounts.Count, password is null ? [] : [.. accounts.Where(HasLoginToTake)]);
    }
    /// Only for ChatGPT, whose extra accounts are those in ChatGpts and SignedOutChatGpts.
    public Account Add(Provider provider, string name)
    {
        if (provider is Provider.Kimi or Provider.Grok) { NewerOnes.Add((provider, name)); return Made(name) with { Provider = provider }; }
        if (provider != Provider.ChatGpt) throw new NotSupportedException();
        SignedOutChatGpts.Add(name);
        return Made(name) with { Provider = provider };
    }
    public List<string> SignedOutChatGpts { get; } = [];
    public bool CanSignIn { get; set; }
    /// What a sign-in does until it returns.
    public Func<Account, bool, IProgress<SignInStep>, CancellationToken, Task> SigningIn { get; set; } = (_, _, _, _) => Task.CompletedTask;
    public Task SignInAsync(Account account, bool withCode, IProgress<SignInStep> show, CancellationToken cancel) => SigningIn(account, withCode, show, cancel);
    public List<string> Pages { get; } = [];
    public Exception? PageProblem { get; set; }
    public void OpenPage(SignInStep step) { if (PageProblem is { } e) throw e; Pages.Add(step.Link); }
    public List<string> CommandSignIns { get; } = [];
    public void SignInToCommand(Account account, string? region = null) => CommandSignIns.Add(account.Name + (region is null ? "" : " " + region));
    public bool HasLinux() => true;
    public (Account? From, SetupParts Parts)? Setup { get; set; }
    public (string Project, string Location) Project { get; set; } = ("", "global");
    public (string Project, string Location) ProjectOf(Account account) => Project;
    public void SaveProject(Account account, string project, string location) => Project = (project, location);
    public (Account? From, SetupParts Parts)? SetupOf(Account account) => Setup;
    public void UseSetup(Account account, Account? from, SetupParts parts) => Setup = from is null ? null : (from, parts);
    public string? Moved { get; set; }
    public string? PlaceOf(Account account) => Moved;
    public bool CanMoveFiles(Account account) => !account.IsDefault && !account.LimitsOnly;
    public void MoveFiles(Account account, string? to, CancellationToken cancel) => Moved = to;
    public List<string> InLinux { get; } = [];
    public void OpenLinux(Account account) => InLinux.Add(account.Name);
    public string LoginText { get; set; } = "{}";
    public Exception? LoginFileProblem { get; set; }
    public string ReadLoginFile(Account account) => LoginText;
    public void SaveLoginFile(Account account, string text, string was, bool isBack = false) { if (LoginFileProblem is { } e) throw e; Assert.Equal(LoginText, was); LoginText = text; }
    public bool AsksForSandbox { get; set; }
    public bool RepairSandbox(Account account) => AsksForSandbox;
    public string? KimiRegion { get; set; }
    public Account Import(string name, Offer offer) => imported = Made(name);
    /// Runs on another thread.
    public Action? Bringing { get; set; }
    public List<string> SignIns { get; } = [];
    public IReadOnlyList<string> FindSignIns() => SignIns;
    public Account Watch(string folder) => !folder.Contains(".claude") ? throw new GraftException("No Claude sign-in was found there.")
        : imported = new() { Provider = Provider.Claude, Name = "side", DataDir = folder, HomeDir = folder, Imported = true, LimitsOnly = true };
    /// Folders that were looked at, and those that were added.
    public List<string> Folders { get; } = [];
    public PersonsFolder LookAtFolder(Provider app, string folder) { Folders.Add("look " + folder); return folder.Contains("good") ? new(app, folder, 2, true, !folder.Contains("out")) : throw new GraftException("Nothing of it was found there."); }
    public Account UseFolder(Provider app, string name, string folder)
    {
        if (name == "taken") throw new GraftException("There is already an account called 'taken'.");
        Folders.Add($"add {app} {name} {folder}");
        return imported = Made(name) with { Provider = app, DataDir = folder, HomeDir = folder, Imported = true };
    }
    public Exception? LoginProblem { get; set; }
    public List<string> Brought { get; } = [];
    public void BringLogin(Account account, Offer offer) { Bringing?.Invoke(); if (LoginProblem is { } e) throw e; Brought.Add(account.Name); }
    public Account Rename(Account account, string name) => account with { Name = name };
    public Exception? TagsProblem { get; set; }
    public IReadOnlyList<string> TagsOf(Account account) => TagsProblem is { } e ? throw e : Tags.TryGetValue(account.Name, out var tags) ? (account with { Group = tags.First, MoreTags = tags.More }).Tags : account.Tags;
    /// What was saved last: the group, and the other tags or null for unchanged.
    public (string? Group, IReadOnlyList<string>? More)? Described { get; private set; }
    public Account Describe(Account account, string? group, string note, bool paused, string? readFrom, IReadOnlyList<string>? more = null)
    {
        Described = (group, more);
        DescribedFrom.Add(account);
        if (DescribeProblem is { } problem) throw problem;
        if (NoteMeanwhile is { } now && now != account.Note) throw new ChangedMeanwhileException(account with { Note = now });
        if (account.Name == "work") WorkReadFrom = readFrom;
        // What is on the square stays as it is saved, whatever the window has seen.
        if (SavedMarks.TryGetValue(account.Name, out var marks)) account = account with { Initials = marks.Initials, Colour = marks.Colour };
        return account with { Group = group ?? account.Group, MoreTags = more is null ? account.MoreTags : AccountTags.Join(group, more), Note = note, Paused = paused, ReadFrom = readFrom };
    }
    public Exception? MarkProblem { get; set; }
    /// Those that the window may not have read.
    public Dictionary<string, (string? Initials, string? Colour)> SavedMarks { get; } = [];
    public Account Mark(Account account, string? initials, string? colour, string? picture = null) => MarkProblem is { } e ? throw e : account with { Picture = picture switch { null => account.Picture, "" => null, _ => picture }, Initials = initials is null ? account.Initials : AccountMarks.Initials(initials), Colour = colour is null ? account.Colour : AccountMarks.Colour(colour) };
    /// The names in the order after a move. Until then it is that of Accounts.
    public List<string>? Order { get; set; }
    public Exception? MoveProblem { get; set; }
    public void Move(Account account, Account beside, bool after)
    {
        if (MoveProblem is { } e) throw e;
        var names = Accounts().Where(a => !a.IsDefault && a.Name != account.Name).Select(a => a.Name).ToList();
        names.Insert(beside.IsDefault ? 0 : names.IndexOf(beside.Name) + (after ? 1 : 0), account.Name);
        Order = names;
    }
    /// By name: the first tag, and the others one on each line.
    public Dictionary<string, (string First, string? More)> Tags { get; } = [];
    public Action<Account>? Removing { get; set; }
    public bool? RemovedForGood { get; private set; }
    public void Remove(Account account, bool deleteFiles, bool forGood = false) { (Removing ?? throw new NotSupportedException())(account); RemovedForGood = deleteFiles ? forGood : null; }
    public List<Account> Shared { get; } = [];
    public Func<ShareResult> SharedNow { get; set; } = () => ShareResult.None;
    public IReadOnlyList<Account> SharesWith(Account account) => Shared.Contains(account) ? [.. Shared.Where(a => a != account)] : [];
    public ShareResult Share(IReadOnlyList<Account> together, CancellationToken cancel) { var result = SharedNow(); Shared.AddRange(together.Except(Shared).ToList()); return result; }
    public ShareResult BringShared(Account account, CancellationToken cancel) => Shared.Contains(account) ? SharedNow() : ShareResult.None;
    public int StopSharing(Account account, bool keep, CancellationToken cancel) { Shared.Remove(account); return keep ? 0 : 2; }
    public List<BinnedAccount> InBin { get; } = [];
    public Exception? BringBackProblem { get; set; }
    public IReadOnlyList<BinnedAccount> Binned() => [.. InBin];
    public Account BringBack(BinnedAccount its) { if (BringBackProblem is { } e) throw e; InBin.Remove(its); return its.Account; }
    public string? Warning(Account account) { Cautioning?.Invoke(); return Caution; }
    /// Runs on another thread.
    public Action? Cautioning { get; set; }
    public string? AsksFirst;
    /// With accounts that were open together, it asks only when another one is open.
    public string? OpenQuestion(Account account, IReadOnlyList<Account>? together = null) =>
        together is null || Open.Any(o => o != account.Name && together.All(a => a.Name != o)) ? AsksFirst : null;
    /// What opening an account does. It runs on another thread.
    public Action<Account>? Launching { get; set; }
    void IBackend.Open(Account account) => Launching?.Invoke(account);
    public CloseResult Close(Account account) { Closing.Add(account.Name); if (StaysOpen.Contains(account.Name)) return CloseResult.StillOpen; if (!Stubborn) Windowless.Add(account.Name); return Stubborn ? CloseResult.StillOpen : CloseResult.Hidden; }
    public bool Stubborn { get; set; }
    /// Those that were asked to close, and those that don't.
    public List<string> Closing { get; } = [];
    public HashSet<string> StaysOpen { get; } = [];
    /// It says that it has ended, and runs on.
    public HashSet<string> Lingers { get; } = [];
    /// Those that were stopped by force.
    public List<string> Quitted { get; } = [];
    public void Quit(Account account) { Quitted.Add(account.Name); if (!Lingers.Contains(account.Name)) Open.Remove(account.Name); }
    /// Those that were asked to end after they hid their window.
    public List<string> AskedToEnd { get; } = [];
    public Action<string>? Closed { get; set; }
    public bool AskToEnd(Account account)
    {
        AskedToEnd.Add(account.Name);
        if (Lingers.Contains(account.Name) || !Open.Remove(account.Name)) return false;
        Closed?.Invoke(account.Name);
        return true;
    }
    public Action<Account>? MakingShortcut { get; set; }
    public void CreateShortcut(Account account) => (MakingShortcut ?? throw new NotSupportedException())(account);
    public Dictionary<Provider, IReadOnlyList<CommandCopy>> Commands { get; } = [];
    public Dictionary<(Provider App, bool IsApp), string> Chosen { get; } = [];
    public AppLock SavedLock { get; set; } = AppLock.None;
    public AppLock ReadLock() => SavedLock;
    public void SaveLock(AppLock its) => SavedLock = its;
    public string? ChosenProgram(Provider app, bool isApp) => Chosen.GetValueOrDefault((app, isApp));
    public Dictionary<Provider, string> UsualHomes { get; } = [];
    public (string Folder, bool IsChosen) UsualHome(Provider app) => UsualHomes.TryGetValue(app, out var its) ? (its, true) : ($@"C:\usual\{app}", false);
    public void ChooseUsualHome(Provider app, string? folder)
    {
        if (folder == "wrong") throw new GraftException("Nothing of it was found there.");
        if (folder is null) UsualHomes.Remove(app); else UsualHomes[app] = folder;
    }
    public void ChooseProgram(Provider app, bool isApp, string? file)
    {
        if (file?.Contains("wrong") == true) throw new GraftException("Not that one.");
        if (file is null) Chosen.Remove((app, isApp)); else Chosen[(app, isApp)] = file;
    }
    public Func<string, Account> KeepingLogin { get; set; } = _ => throw new NotSupportedException();
    public Account KeepLogin(string name) => KeepingLogin(name);
    public string? AppPlace(Provider app) => ChosenProgram(app, true) ?? $@"C:\usual\{app}.exe";
    public IReadOnlyList<CommandCopy> FindCommands(Provider app) => Commands.GetValueOrDefault(app) ?? [];
    public Func<CommandCopy, Task> Updating { get; set; } = _ => throw new NotSupportedException();
    public Task UpdateCommandAsync(CommandCopy copy) => Updating(copy);
    public Func<Provider, Task> InstallingCommand { get; set; } = _ => throw new NotSupportedException();
    public Task InstallCommandAsync(Provider app) => InstallingCommand(app);
    /// The versions that are out, by the file of the copy that is older, and how often that was asked.
    public Dictionary<string, string> NewerCommands { get; } = [];
    public bool MakersAnswer { get; set; } = true;
    public int NewerAsked { get; private set; }
    public Task<(IReadOnlyDictionary<string, string> Newer, bool Complete)> NewerCommandsAsync(IReadOnlyList<CommandCopy> copies) { NewerAsked++; return Task.FromResult<(IReadOnlyDictionary<string, string>, bool)>((NewerCommands, MakersAnswer)); }
    public List<(string Name, string? Folder)> OpenedTerminals { get; } = [];
    public Exception? TerminalProblem { get; set; }
    public Action? OpeningTerminal { get; set; }
    public List<(Provider App, string Folder)> Temporary { get; } = [];
    public void OpenTemporary(Provider app, string folder) { if (TerminalProblem is { } e) throw e; Temporary.Add((app, folder)); }
    public void OpenTerminal(Account account, string? folder = null) { OpeningTerminal?.Invoke(); if (TerminalProblem is { } e) throw e; OpenedTerminals.Add((account.Name, folder)); }
    public List<TerminalApp> TerminalsHere { get; } = [new("", "Command Prompt", "cmd.exe"), new("pwsh", "PowerShell 7", "pwsh.exe")];
    public IReadOnlyList<TerminalApp> FindTerminals() => TerminalsHere;
    public Action<string>? SavingTerminal { get; set; }
    public string Terminal { get; set { SavingTerminal?.Invoke(value); field = value; } } = "";
    public List<string> LastFolders { get; } = [];
    public IReadOnlyList<string> TerminalFolders() => LastFolders;
    public void ForgetTerminalFolders() => LastFolders.Clear();
    public Action? LookingAtFolder { get; set; }
    public string? FolderProblem(string folder) { LookingAtFolder?.Invoke(); return FolderProblemOf(folder); }
    private static string? FolderProblemOf(string folder) => folder.Contains("gone") ? folder + " isn’t there any more." : null;
    public Dictionary<string, AccountStart> Starts { get; } = [];
    public AccountStart StartOf(Account account) => Starts.GetValueOrDefault(account.Name) ?? new();
    public void SaveStart(Account account, AccountStart start) => Starts[account.Name] = start;
    public HashSet<string> Browsers { get; } = [];
    public string? NoBrowser { get; set; }
    public bool HasBrowser(Account account) => Browsers.Contains(account.Name);
    public HashSet<string> LeftBrowsers { get; } = [];
    public bool HasWebSignIn(Account account) => HasBrowser(account) || LeftBrowsers.Contains(account.Name);
    public Action? OpeningBrowser { get; set; }
    public List<string> OnlineFolders { get; } = [];
    public (string Folder, bool IsNew) OnlineFolder(Account account) { OnlineFolders.Add(account.Name); throw new GraftException("No page in a test."); }
    public List<string?> PagesOpened { get; } = [];
    public string OpenBrowser(Account account, string? page = null) { PagesOpened.Add(page); OpeningBrowser?.Invoke(); if (NoBrowser is { } why) throw new GraftException(why); Browsers.Add(account.Name); return "Microsoft Edge"; }
    public Func<Chat, ChatResume> Resuming { get; set; } = c => new(null, c.Folder);
    public ChatResume ResumeOf(Chat chat, string? folder = null) => folder is null ? Resuming(chat) : new(null, folder);
    public List<string?> ResumedIn { get; } = [];
    public string? Careful { get; set; }
    /// Before the caution is handed over. It runs on another thread.
    public Action? LookingAtCaution { get; set; }
    public string? ResumeCaution(Chat chat) { LookingAtCaution?.Invoke(); return Careful; }
    public List<Chat> Resumed { get; } = [];
    public string? NoTerminal { get; set; }
    public List<Chat> Copies { get; } = [];
    public Account? Signer;
    public void Resume(Chat chat, string? folder = null, bool copy = false, Account? signer = null) { Signer = signer; if (NoTerminal is { } why) throw new GraftException(why); if (copy) { Copies.Add(chat); return; } Resumed.Add(chat); ResumedIn.Add(folder); }
    public string ResumeCommand(Chat chat) => NoTerminal is { } why ? throw new GraftException(why) : $"continue {chat.Id}";
    public Func<Chat, Account?> Lister { get; set; } = _ => null;
    public ChatOwners Owners { get; set; } = ChatOwners.None;
    public ChatOwners OwnersOf(IReadOnlyList<Account> claudes) => Owners;
    public Func<Chat, Account?> WhoLists(IReadOnlyList<Account> accounts) => Lister;
    public void ShowFolder(Account account) => throw new NotSupportedException();
    /// Runs on another thread.
    public Func<IReadOnlyList<Account>, IProgress<SpaceReport>, CancellationToken, SpaceReport> Measuring { get; set; } = (_, _, _) => new([], SpaceUse.None, [], true, default);
    public SpaceReport MeasureSpace(IReadOnlyList<Account> accounts, IProgress<SpaceReport> progress, CancellationToken cancel) => Measuring(accounts, progress, cancel);
    public List<string> Cleaned { get; } = [];
    public Func<Account, CleanResult> Cleaning { get; set; } = _ => new(0, 0, []);
    public CleanResult DeleteCaches(Account account) { Cleaned.Add(account.Name); return Cleaning(account); }
    public List<string> Recycled { get; } = [];
    public Exception? RecycleProblem { get; set; }
    public void ShowLeftFolder(string folder) => throw new GraftException("The folder is missing.");
    public void RecycleLeft(string folder) { if (RecycleProblem is { } e) throw e; Recycled.Add(folder); }
    public Func<Account, StatusLineSetup?> StatusLines { get; set; } = _ => null;
    public StatusLineSetup? StatusLineOf(Account account) => StatusLines(account);
    public void ShowStatusLineFile(Account account) => throw new GraftException("The folder isn’t there yet.");
}
