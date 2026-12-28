using System.Collections.ObjectModel;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What the window and the tray menu show. Used from the UI thread only;
/// everything slow runs elsewhere and comes back through await.</summary>
internal sealed partial class MainModel : Observable
{
    private static readonly TimeSpan ReadAtMostEvery = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan ReadGivesUpAfter = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan OpenOnesEvery = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan CountsEvery = TimeSpan.FromHours(1);
    private static readonly TimeSpan LooksEvery = TimeSpan.FromMinutes(10);
    /// Older than this, figures are worth reading again when the window opens, and worth a word about their age.
    private static readonly TimeSpan StaysFresh = TimeSpan.FromMinutes(5), RefusedAsksEvery = TimeSpan.FromMinutes(30), GetsOld = TimeSpan.FromMinutes(15);

    private readonly IBackend backend;
    private readonly Func<DateTimeOffset> now;
    private readonly CancellationTokenSource quitting = new();
    private readonly SemaphoreSlim readers = new(3);
    private readonly HashSet<AccountRow> warned = [];
    /// Whether to open an account although there is something to know first.
    internal Func<string, bool> ConfirmOpen { get; set; } = _ => true;
    private bool polling, loaded, refreshing;
    private Func<string> refreshNote = Nothing;
    private DateTimeOffset refreshNoted;
    private IReadOnlyDictionary<string, Figures>? last;
    private Task saving = Task.CompletedTask;
    private string loadError = "", message = "";
    private DateTimeOffset? updatedAt;
    private bool messageIsError;
    private IReadOnlyList<Offer> imports = [];
    private string? newVersion;
    private string updateOffer = "";
    private string? readyVersion;
    private (string Version, bool Ready)? told;
    private string search = "";
    private Filter filter;
    private int edits, loads, merged;
    private string updateMessage = "";
    private bool checking, updating, checkAsked, updateFailed, installFailed;
    private DateTimeOffset answered;
    private DateTimeOffset? lastChecked, lastLooked;
    private static readonly TimeSpan ChecksEvery = TimeSpan.FromHours(12);
    /// How often it looks whether a new version is out, or tries a check again that had no answer.
    private static readonly TimeSpan LooksForUpdatesEvery = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan AnswerStaysFor = TimeSpan.FromMinutes(5);

    public MainModel(IBackend backend, Func<DateTimeOffset>? now = null)
    {
        this.backend = backend;
        this.now = now ?? (() => DateTimeOffset.Now);
        Settings = backend.LoadSettings();
        Sync = MadeSync();
        UsageKey = new(Settings, SaveSettings);
        ClaudeUpdates = new(backend, this.now, () => Settings.ReopenAfterUpdate, a => AllRows.FirstOrDefault(r => ClaudeUpdate.IsSame(r.Account, a)), quitting.Token) { Confirms = question => ConfirmOpen(question), IsHeldBack = () => backup?.HoldsChecks == true };
        ClaudeUpdates.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ClaudeUpdates.Text)) Changed(nameof(ShowsUpdateOnTop)); };
        Groups = new(Enum.GetValues<Provider>().Select(p => new AppGroup(p) { Updates = p == Provider.Claude ? ClaudeUpdates : null }));
        Awake = new(backend, () => Counted, this.now, on => { if (on == Settings.AwakeForAgents) return; Settings.AwakeForAgents = on; SaveSettings(); }, quitting.Token);
        Dictation = new(Settings.Dictation, SaveSettings) { IsForAnother = TakesDictationKey, WhyOffline = () => WhyOffline, HasIcon = () => ShowsTrayIcon };
        StartKeys();
        Asks = new(backend, () => Counted, () => ShowConversations, this.now, quitting.Token);
        AgentAlerts = new(backend, () => Counted, () => AgentWishes, quitting.Token) { IsAsking = Asks.IsAsking, MayAsk = Asks.MayAsk, WithAsked = Asks.WithAsked, Now = this.now, IsMuted = a => Mutes(a.Home.Provider), IsQuiet = () => Quiet.IsOn, UnseenBefore = Settings.Finished };
        AgentAlerts.OnScreenChanged += () => { Changed(nameof(OnScreen)); Changed(nameof(OnScreenText)); };
        Faults = new(backend, Groups, () => Settings.ShowFaults && !IsOffline, this.now, quitting.Token);
        Storage = new(backend, () => Counted, this.now, quitting.Token) { Found = left => HiddenNames.LearnRemoved(this, left) };
        Health = new(backend, this.now, Log, quitting.Token) { Choice = () => Settings.Internet };
        backend.KimiPagesChanged += () => { if (ui is null) ShowPages(); else ui.Post(_ => ShowPages(), null); };
        Settings.InternetLearned += () => { hasLearned = true; ui?.Post(_ => TakeLearned(), null); };
        OrderGroups();
        OfferFound();
    }

    /// Raised with a title and text when a limit runs low, the budget is reached or there is an update.
    public event Action<string, string>? Alert;
    /// Raised after looking at which accounts are open.
    public event Action? Polled;
    /// Raised when there is something new to tell the person.
    public event Action? MessageShown;

    public Settings Settings { get; }
    public DateTimeOffset Now => now();
    /// For a window of its own. It stops counting when that closes, or when OmniGraft quits.
    public TokensModel Tokens() => Watched(new TokensModel(backend, () => Counted, now, quitting.Token, Windows, () => (Subscriptions, SubscriptionsProblem)) { Story = StoryAsync }, its => its.HasTypedBudget);
    /// The same for the list of conversations.
    public ChatsModel Chats() => Watched(new ChatsModel(backend, () => Counted, now, quitting.Token)
    {
        Group = Settings.GroupChats,
        Grouped = by => { Settings.GroupChats = by; SaveSettings(); },
    }, its => its.IsAtWork);
    /// Its dialog can be closed while a program that was left running is being stopped, or sessions are being opened.
    public AgentsModel Agents() => Watched(new AgentsModel(backend, () => Counted, now, quitting.Token) { Stopped = Stopped(), Awake = Awake, WarningOf = key => AgentAlerts.WarningOf(key), Messages = messages, WithAsked = Asks.WithAsked, WhyNotSay = backend is DemoBackend demo ? demo.WhyNotSay : Asks.WhyNotSay, Say = async (agent, text) => backend is DemoBackend ? await backend.SendMessageAsync(agent, text) : await Asks.SayAsync(agent, text) }, its => its.Left.IsBusy || its.Stopped.IsBusy);
    private readonly AgentMessages messages = new();
    public Awake Awake { get; }
    public Asks Asks { get; }
    public Dictation Dictation { get; }
    public StorageModel Storage { get; }
    /// The accounts whose permissions can be answered here, those of Claude first, and one for each folder.
    public IReadOnlyList<Account> AskAccounts => Counted.Where(a => HookFile.IdOf(a) is not null).DistinctBy(a => (a.Provider, HookFile.IdOf(a))).OrderBy(a => a.Provider != Provider.Claude).ToList();
    public Task<StatusLineSetup?> StatusLineOfAsync(Account account) => Task.Run(() => backend.StatusLineOf(account));
    public Task ShowStatusLineFileAsync(Account account) => Task.Run(() => backend.ShowStatusLineFile(account));
    /// The full path of omnigraft.exe.
    public string OmniGraftProgram => backend.HookProgram;

    /// Those that an assistant gets, a line for each app.
    public string NamesSent
    {
        get
        {
            try { return SentNames.Lines(backend.NamesSent()); }
            catch (GraftException) { return Phrase.Of("The list of accounts can’t be read now, and then no name is sent."); }
        }
    }
    public Task<HookLook> HookOfAsync(Account account, HookKind kind) => Task.Run(() => backend.HookOf(account, kind));
    /// Hands back why it didn't work, or "".
    public async Task<string> SetHookAsync(Account account, HookKind kind, bool on)
    {
        try
        {
            await Task.Run(() => backend.SetHook(account, kind, on));
            if (kind == HookKind.Say && !on) await Asks.EndSaysAsync(account);
            await Asks.StartAsync();
            return "";
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return Problem.Describe(e, Phrase.Of($"The settings of {(account.Provider == Provider.ChatGpt ? "Codex" : "Claude Code")} couldn’t be changed.")); }
    }
    public string HookLines(Account account, HookKind kind) => backend.HookLines(account, kind);
    /// After a restart, as it was chosen.
    public void StayAwake() { if (Settings.AwakeForAgents && ShowConversations) Awake.Choice = Awake.WhileWorking; }
    /// One conversation. With a place, it opens where these words were found.
    public ChatModel Conversation(Chat chat, string words, StepPlace? place) => new(backend, chat, words, place, now) { Resumed = resumed, Keys = Keys };
    private readonly Dictionary<string, DateTimeOffset> resumed = [];

    /// The windows of the limits shown, as last read. A limit for one kind of work is left out, because nothing says which tokens count for it.
    private IReadOnlyList<WindowStart> Windows() =>
        (from row in AllRows where AppParts.HasTokens(row.Provider) from shown in row.Chosen where !shown.Limit.Extra
         let start = Forecast.Started(shown.Limit, now()) where start is not null
         select new WindowStart(row.Account, shown.Label, start.Value, shown.Limit.Resets!.Value,
             // Grok can have been used since it wrote down that nothing was.
             shown.Limit.Remaining < 100 || AppParts.LimitsAreHere(row.Provider))
         {
             // Its reset is told already. Without a text that counts down, the same reading stays the same.
             Read = LimitRow.From(shown.Limit, Settings, now(), row.ReadAt, shown.Label) with { Resets = "" },
             AsOf = AsOf(row),
         }).ToList();

    public ObservableCollection<AppGroup> Groups { get; }
    public ClaudeUpdates ClaudeUpdates { get; }
    public Faults Faults { get; }
    /// Whether what came of an update of Claude has its place in the list now.
    public bool ShowsClaudeUpdate => ShowsList && Groups.First(g => g.Provider == Provider.Claude).ShowsGroup;
    /// Every account of the apps that are shown.
    public IEnumerable<AccountRow> Rows => Groups.Where(g => !g.IsHidden).SelectMany(g => g.Rows);
    /// Those of hidden apps too, for what isn’t about the list.
    public IEnumerable<AccountRow> AllRows => Groups.SelectMany(g => g.Rows);

    /// Claude Code or Codex can be used without the desktop app, whose own account then has no row, though its chats still count.
    private IReadOnlyList<Account> withoutRow = [];
    /// The accounts whose tokens are counted.
    private IReadOnlyList<Account> Counted => [.. AllRows.Select(r => r.Account), .. withoutRow];
    /// Those a subscription can be for.
    public IReadOnlyList<(AccountLink Link, string Name)> Payable =>
        [.. AllRows.Select(r => (LinkTo(r), r.FullName)), .. withoutRow.Select(a => (LinkTo(a), Phrase.Of($"{Providers.Label(a.Provider)} default account")))];

    public bool Loaded { get => loaded; private set { loaded = value; Changed(""); } }
    public string LoadError { get => loadError; private set { loadError = value; Changed(""); } }
    public bool ShowsLoading => !loaded && loadError.Length == 0;
    public bool ShowsList => loaded && loadError.Length == 0;
    public bool ShowsWelcome => ShowsList && AllRows.All(r => r.Account.IsDefault);

    public string Message { get => message; private set => Set(ref message, value); }
    public bool MessageIsError { get => messageIsError; private set => Set(ref messageIsError, value); }
    public bool Refreshing { get => refreshing; private set { Set(ref refreshing, value); Changed(nameof(RefreshState)); } }
    public string Updated => updatedAt is { } at ? UpdatedAt(at) : "";
    /// Beside the Refresh button, which is where the person looks for it.
    public string RefreshState => refreshing ? Asking : refreshNote() is { Length: > 0 } note ? note : IsOffline ? $"{Phrase.Of("Offline.")} {Updated}".TrimEnd() : Updated;
    /// What stands beside a button while it is asked for. The code also knows by it that an account is being refreshed, so nobody else writes it.
    internal static string Asking => Phrase.Of("Refreshing…");
    private void SayRefresh(Func<string> text)
    {
        (refreshNote, refreshNoted) = (text, now());
        Changed(nameof(RefreshState));
        if (text().Length > 0) RefreshAnswered?.Invoke();
    }
    /// Raised when the person asked for a refresh and there is something to say about it.
    public event Action? RefreshAnswered;

    /// Until OmniGraft is started again.
    public void PutImportOff() { importPutOff = true; Changed(nameof(ImportOffer)); Changed(nameof(ImportCard)); }
    private bool importPutOff;

    public string ImportOffer => importPutOff ? "" : string.Join("\n", imports.GroupBy(i => i.Tool).Select(g =>
    {
        var (tool, count, names) = (g.Key, g.Count(), string.Join(Phrase.Comma, g.Select(i => i.Name)));
        return HiddenNames.Hides ? Phrase.Count(count, $"{tool} has an account that isn’t listed here.", $"{tool} has {Wording.Plain(count):count} accounts that aren’t listed here.")
            : Phrase.Count(count, $"{tool} has an account that isn’t listed here: {names}.", $"{tool} has {Wording.Plain(count):count} accounts that aren’t listed here: {names}.");
    }));

    public int AlertBelow { get => Settings.AlertBelow; set => Choose(() => Settings.AlertBelow = value); }
    public bool AlertWhenUsedUp { get => Settings.AlertWhenUsedUp; set => Choose(() => Settings.AlertWhenUsedUp = value); }
    public bool AlertWhenBack { get => Settings.AlertWhenBack; set => Choose(() => Settings.AlertWhenBack = value); }
    public bool AlertWhenAgentWaits { get => Settings.AlertWhenAgentWaits; set => Choose(() => Settings.AlertWhenAgentWaits = value); }
    public bool AlertWhenAgentIsDone { get => Settings.AlertWhenAgentIsDone; set => Choose(() => Settings.AlertWhenAgentIsDone = value); }
    public bool MarkAgents { get => Settings.MarkAgents; set => Choose(() => Settings.MarkAgents = value); }
    public bool NameOnScreen { get => Settings.NameOnScreen; set => Choose(() => Settings.NameOnScreen = value); }
    private AgentWishes AgentWishes => ShowConversations ? new(AlertWhenAgentWaits, AlertWhenAgentIsDone, MarkAgents, NameOnScreen && CanNameOnScreen, Guard) : default;
    private GuardRules? Guard => Settings is { WarnOfSecrets: false, WarnOfRunaways: false, WarnOfCost: 0, WarnOfWords: "" } ? null : new(WarnOfSecrets, WordsOf(WarnOfWords), WarnOfRunaways, WarnOfCost);
    /// One letter would be in every command.
    private static string[] WordsOf(string lines) => lines.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 1).Distinct(StringComparer.OrdinalIgnoreCase).Take(50).ToArray();
    public bool WarnOfSecrets { get => Settings.WarnOfSecrets; set => Choose(() => Settings.WarnOfSecrets = value); }
    public bool WarnOfRunaways { get => Settings.WarnOfRunaways; set => Choose(() => Settings.WarnOfRunaways = value); }
    public int WarnOfCost { get => Settings.WarnOfCost; set => Choose(() => Settings.WarnOfCost = value); }
    public string WarnOfWords { get => Settings.WarnOfWords; set => Choose(() => Settings.WarnOfWords = value.Trim()); }
    /// Over the limits in the panel by the clock.
    public string OnScreen => AgentAlerts.OnScreen;
    public string OnScreenText => Phrase.Of($"On screen: {OnScreen}");
    public bool AlertsAboutAgents => ShowConversations && (AlertWhenAgentWaits || AlertWhenAgentIsDone || Guard is not null);
    /// A list without the saved choice hands back null.
    public string? AgentSound { get => Settings.AgentSound; set { if (value is not null) Choose(() => Settings.AgentSound = value); } }
    public IReadOnlyList<Choice<string>> SoundChoices =>
    [
        new("", Phrase.Of("Windows’ notification sound")), new(Settings.Silent, Phrase.Of("None")),
        .. Settings.AgentSound is not ("" or Settings.Silent) and var file ? [new Choice<string>(file, System.IO.Path.GetFileName(file))] : Array.Empty<Choice<string>>(),
    ];
    public AgentAlerts AgentAlerts { get; }
    /// The accounts whose sessions are watched for a change, which are none while nobody wants to know.
    public IReadOnlyList<Account> SignalAccounts => AgentWishes == default ? [] : Counted;
    /// Brings forward the window of a session.
    public async Task<bool> GoToAsync(Agent agent, bool guesses = true)
    {
        try { return await Task.Run(() => backend.ShowSession(agent, guesses)); }
        catch (Exception e) when (e is not OutOfMemoryException) { return false; }
    }
    public int RefreshEvery { get => Settings.RefreshEvery; set => Choose(() => Settings.RefreshEvery = value); }
    public bool OpenOnesMoreOften { get => Settings.OpenOnesMoreOften; set => Choose(() => Settings.OpenOnesMoreOften = value); }
    public bool RefreshesByTime => Settings.RefreshEvery > 0;
    public bool KeepHistory { get => Settings.KeepHistory; set => Choose(() => Settings.KeepHistory = value); }
    public SortBy Sort { get => Settings.Sort; set => Choose(() => Settings.Sort = value); }
    /// Comes back at the next start, with the box that says so open. What is typed in the search doesn't.
    public Filter Filter { get => filter; set { if (value != filter || tag.Length > 0) aside.Tag = ""; (filter, tag) = (value, ""); KeepListed(); Changed(""); Arrange(); } }
    public Layout Layout { get => Settings.Layout; set => Choose(() => Settings.Layout = value); }
    public bool ShowsCards => Settings.Layout == Layout.Cards;
    public bool Rings { get => Settings.Rings; set => Choose(() => Settings.Rings = value); }
    public bool TightestFirst { get => Settings.TightestFirst; set => Choose(() => Settings.TightestFirst = value); }
    public bool ListOnce { get => Settings.ListOnce; set => Choose(() => Settings.ListOnce = value); }
    public int RedBelow { get => Settings.RedBelow; set => Choose(() => Settings.RedBelow = value); }
    public int AmberBelow { get => Settings.AmberBelow; set => Choose(() => Settings.AmberBelow = value); }
    public bool HidesEverything => ShowsList && Groups.All(g => g.IsHidden || !g.IsThere);
    public bool Shows(Provider app) => !Settings.HiddenApps.Contains(app);
    public void Show(Provider app, bool shown)
    {
        if (shown == Shows(app)) return;
        Choose(() => { if (shown) Settings.HiddenApps.Remove(app); else Settings.HiddenApps.Add(app); });
        if (shown) _ = RefreshDueAsync();
    }

    public void MoveApp(Provider app, bool up)
    {
        var order = Settings.AppOrder;
        var at = order.IndexOf(app);
        var to = up ? at - 1 : at + 1;
        if (to < 0 || to >= order.Count) return;
        Choose(() =>
        {
            (order[at], order[to]) = (order[to], order[at]);
            OrderGroups();
        });
    }

    /// Moved, not made again, so that the rows on screen stay the same.
    private void OrderGroups()
    {
        for (var i = 0; i < Groups.Count; i++)
            if (Groups.IndexOf(Groups.Single(g => g.Provider == Settings.AppOrder[i])) is var at && at != i) Groups.Move(at, i);
    }

    /// Every limit seen so far, in the order it is shown.
    public IReadOnlyList<LimitChoice> LimitChoices() => Settings.Limits.Concat(AllRows.SelectMany(r => r.RawLimits.Select(l => new LimitChoice(r.Account.Provider, l.Name))))
        .DistinctBy(l => (l.App, l.Name)).OrderBy(l => Settings.AppOrder.IndexOf(l.App)).ThenBy(l => !l.Pinned).ToList();
    public void SaveLimitChoices(IEnumerable<LimitChoice> choices) => Choose(() => Settings.Limits = choices.ToList());

    public bool ShowUsed { get => Settings.ShowUsed; set => Choose(() => Settings.ShowUsed = value); }
    public bool ShowCountdown { get => Settings.ShowCountdown; set => Choose(() => Settings.ShowCountdown = value); }
    public bool ShowPace { get => Settings.ShowPace; set => Choose(() => Settings.ShowPace = value); }
    public bool ReopenAfterUpdate { get => Settings.ReopenAfterUpdate; set => Choose(() => Settings.ReopenAfterUpdate = value); }
    public bool ShowFaults { get => Settings.ShowFaults; set { Choose(() => Settings.ShowFaults = value); Faults.Show(); } }
    public static string FaultsNote => Faults.Note;
    public bool ShowConversations { get => Settings.ShowConversations; set { Choose(() => Settings.ShowConversations = value); OfferLinks(); if (!value) Awake.Choice = Awake.No; } }
    public bool KeepOldChats { get => Settings.KeepOldChats; set { Choose(() => Settings.KeepOldChats = value); (keptLast, keepAsked) = (null, value); if (value) _ = KeepOldChatsAsync(); else SayKept(() => ""); } }
    /// What the last look for old conversations did, beside the choice.
    public string KeepState => keepState();
    private Func<string> keepState = () => "";
    private void SayKept(Func<string> its) { keepState = its; Changed(nameof(KeepState)); }
    private DateTimeOffset? keptLast;
    private bool keepingOld, keepAsked;
    /// Raised when the person turned it on and there is an answer, and when a look by itself has a new problem.
    public event Action? KeepAnswered;
    private static readonly TimeSpan KeepsEvery = TimeSpan.FromHours(6);

    public async Task KeepOldChatsAsync()
    {
        if (keepingOld || !Settings.KeepOldChats || !ShowConversations || !ShowsList || keptLast is { } last && (now() - last).Duration() < KeepsEvery) return;
        (keepingOld, keptLast) = (true, now());
        try
        {
            var (all, cancel) = (Counted, quitting.Token);
            var count = await Task.Run(() => backend.KeepOldChats(all, cancel), cancel);
            var at = now();
            SayKept(() => count == 0 ? Phrase.Of($"Last looked {Wording.At(at, at)}: nothing new to keep.")
                : Phrase.Count(count, $"Last looked {Wording.At(at, at)}: 1 copy was made.", $"Last looked {Wording.At(at, at)}: {Numbers.Count(count):count} copies were made."));
        }
        // Sent away while something was erased, so it begins again soon.
        catch (OperationCanceledException) { keptLast = null; }
        catch (Exception e)
        {
            var before = KeepState;
            SayKept(() => Problem.Describe(e, Phrase.Of("Copies couldn’t be made.")));
            keepAsked |= KeepState != before;
        }
        finally { keepingOld = false; }
        if (!keepAsked || KeepState.Length == 0) return;
        keepAsked = false;
        KeepAnswered?.Invoke();
    }

    /// Links to conversations open here as long as conversations are shown.
    public void OfferLinks()
    {
        try { backend.OfferLinks(ShowConversations); }
        // Everything else works without them, and this runs at every start.
        catch (Exception) { }
    }
    public Theme Theme { get => Settings.Theme; set { Choose(() => Settings.Theme = value); ThemeChanged?.Invoke(); } }
    public event Action? ThemeChanged;

    /// A list without the saved choice hands back null.
    public string? TrayShows { get => Settings.TrayShows; set { if (value is not null) Choose(() => Settings.TrayShows = value); } }
    public IReadOnlyList<Choice<string>> TrayChoices =>
    [
        new("", Phrase.Of("The OmniGraft logo")), new(Settings.LowestLimit, Phrase.Of("The account with the least left")),
        .. Rows.Where(r => r.HasReadableLimits || Key(r.Account) == Settings.TrayShows).Select(r => new Choice<string>(Key(r.Account), r.FullName)),
        new(Settings.SeveralAccounts, Phrase.Of("Several accounts, an icon each")),
        // Removed, or its app isn't installed just now. Without an entry the box would be blank.
        .. Settings.TrayShows is not ("" or Settings.LowestLimit or Settings.SeveralAccounts) and var key && Rows.All(r => Key(r.Account) != key)
            ? [new Choice<string>(key, Phrase.Of("An account that isn’t listed"))] : Array.Empty<Choice<string>>(),
    ];

    public bool ShowMini { get => Settings.ShowMini; set => Choose(() => Settings.ShowMini = value); }
    public bool MiniOnTop { get => Settings.MiniOnTop; set => Choose(() => Settings.MiniOnTop = value); }
    public MiniPlace? MiniPlace { get => Settings.MiniPlace; set { Settings.MiniPlace = value; SaveSettings(); } }
    public IReadOnlyList<MiniLimit> MiniLimits { get => Settings.MiniLimits; set => Choose(() => Settings.MiniLimits = [.. value]); }
    public UsageKey UsageKey { get; }

    private void Choose(Action change)
    {
        change();
        Changed("");
        ShowUsage();
        SaveSettings();
    }

    /// Raised when the figures on screen may have changed.
    public event Action? UsageShown;

    /// Writes the figures again, for a new choice or because time has passed.
    public void ShowUsage()
    {
        ForgetOldAnswer();
        ClaudeUpdates.ForgetOldAnswer();
        if (refreshNote().Length > 0 && now() - refreshNoted >= ReadAtMostEvery) SayRefresh(Nothing);
        foreach (var row in Rows.Where(r => !r.Reading && now() - r.AskedAt >= ReadAtMostEvery)) (row.Asked, row.AskedAt) = ("", null);
        foreach (var row in Rows.Where(r => now() - r.OpenedAt >= ReadAtMostEvery)) (row.Opened, row.OpenedAt) = ("", null);
        foreach (var row in Rows.Where(r => now() - r.PlacedAt >= ReadAtMostEvery)) (row.Placed, row.PlacedAt) = ("", null);
        foreach (var group in Groups.Where(g => g.IsHidden == Shows(g.Provider))) group.IsHidden = !group.IsHidden;
        foreach (var row in AllRows)
        {
            (row.Layout, row.CanMove) = (Settings.Layout, Settings.Sort == SortBy.MyOrder);
            row.HidesEmail = HidesEmails;
            row.ShowsUsed = Settings.ShowUsed;
            ShowPaid(row);
            ShowSubscribed(row);
            ShowLimits(row);
        }
        Arrange();
        UsageShown?.Invoke();
    }

    /// Accounts whose figures are current, the one with the least left first.
    public IReadOnlyList<AccountRow> Lowest =>
        Rows.Where(r => r.IsCurrent && r.Usable is not null && r.StandsAt is null).OrderBy(r => r.Usable).ToList();

    internal static string Key(Account account) => Figures.KeyOf(account);

    public string Search
    {
        get => search;
        set { if (value != search) aside.Search = ""; search = value; Changed(""); Arrange(); }
    }

    /// The box stays while its words are put aside, as the keyboard can be in it.
    public bool CanSearch => ShowsList && (search.Length > 0 || aside.Search.Length > 0 || Rows.Count() > 5);
    public bool CanSort => ShowsList && (LeavesOut || Settings.Sort != SortBy.MyOrder || Rows.Count() > 2);
    public bool FindsNothing => ShowsList && !HidesEverything && LeavesOut && !Rows.Any(r => r.IsMatch);
    public void ShowAll() { search = ""; aside = ("", ""); Filter = Filter.All; }

    private void Arrange()
    {
        LookAtTags();
        foreach (var group in Groups)
        {
            Listing.Join(group.Rows, Settings);
            foreach (var row in group.Rows.Where(r => !r.WrittenFrom.Equals(r.Written))) ShowLimits(row);
            Listing.Rank(group.Rows, Settings, now());
            group.Match(search.Trim(), filter, tag);
            Listing.Pair(group.Rows, Settings);
            group.Together = Listing.Together(group.Rows, Settings);
            group.Arrange(!LeavesOut, Settings.Sort);
        }
        ShowStrip();
        ArrangePanel();
        Changed(nameof(CanSort));
        Changed(nameof(ImportCard));
        Changed(nameof(HidesEverything));
        Changed(nameof(ShowsUpdateOnTop));
        Changed(nameof(CanSearch));
        Changed(nameof(FindsNothing));
    }

    public bool StartsWithWindows
    {
        get { try { return backend.StartsWithWindows; } catch (Exception) { return false; } }
        set
        {
            var was = StartsWithWindows;
            try { backend.StartsWithWindows = value; }
            catch (Exception e) { Say(Problem.Describe(e, Phrase.Of("Couldn’t change whether OmniGraft starts with Windows.")), true); }
            if (was && !StartsWithWindows) TurnedStartOff();
            Changed();
            LookAtStart();
        }
    }

    public static string VersionNumber => typeof(MainModel).Assembly.GetName().Version?.ToString(3) ?? "";
    public static string Version => "OmniGraft " + VersionText;

    public bool ChecksForUpdates
    {
        get => Settings.CheckForUpdates;
        set
        {
            Settings.CheckForUpdates = value;
            if (!value) LeaveWaiting();
            Changed();
            Changed(nameof(LooksForUpdates));
            InstallChoiceChanged();
            SaveSettings();
        }
    }

    public bool DownloadsUpdates
    {
        get => Settings.DownloadUpdates;
        set
        {
            Settings.DownloadUpdates = value;
            if (!value) LeaveWaiting();
            Changed();
            InstallChoiceChanged();
            SaveSettings();
        }
    }

    /// Raised when a downloaded update is waiting for the app to quit.
    public event Action? ReadyToUpdate;
    public string UpdateOffer { get => updateOffer; private set { Set(ref updateOffer, value); Changed(nameof(UpdateStatus)); Changed(nameof(OffersUpdate)); Changed(nameof(OffersInstall)); Changed(nameof(HasSkipped)); } }
    public bool OffersUpdate => updateOffer.Length > 0;
    /// Beside the button, so that the answer is where the person looks for it.
    public string UpdateStatus => updateMessage.Length > 0 ? updateMessage : OffersUpdate ? OfferNow : checking ? Phrase.Of("Checking for updates…") : IsOffline ? Phrase.Of($"{Version}. Offline, so no updates are looked for.")
        : HasSkipped ? Phrase.Of($"{Version}. You skipped {Skipped}.") : HasNews ? Phrase.Of($"Updated to {Version}.") : Version;
    public bool HasNews => Settings.NewsSeen != VersionNumber;
    /// The page about the version on offer, whose changes this copy can't know yet. Null when the news is in the app.
    public string? NewsPage => OffersUpdate && newVersion is { } version ? $"{News.Releases}/tag/v{version}" : null;

    public void SawNews()
    {
        if (!HasNews) return;
        Settings.NewsSeen = VersionNumber;
        SaveSettings();
        Changed(nameof(UpdateStatus));
    }

    public bool UpdateFailed => updateFailed;
    /// Raised when the person asked and there is an answer.
    public event Action? UpdateAnswered;
    /// Raised when nothing is installed after all: there is nothing any more, or the person has to choose again.
    public event Action? UpdateStopped;
    /// Downloaded, so that only a restart is left.
    public bool UpdateIsReady => newVersion is not null && readyVersion == newVersion;
    public string UpdateAction => UpdateIsReady ? Phrase.Of("Restart now") : Phrase.Of("Install and restart");
    public string UpdateActionName => UpdateIsReady ? Phrase.Of("Restart OmniGraft to install the update") : Phrase.Of("Install the update and restart OmniGraft");
    /// Being downloaded or prepared. It ends OmniGraft by itself.
    public bool IsUpdating => updating;
    public bool CanUpdate => !updating && !checking;
    public bool CanCheck => CanUpdate;

    public Task CheckForUpdateAsync(bool asked = false) => CheckForUpdateAsync(asked, null);

    private async Task CheckForUpdateAsync(bool asked, (string Version, bool WasAsked)? goesOn)
    {
        if (IsOffline) { if (asked && !updating) SayUpdate($"{NotChecked} {WhyOffline}"); return; }
        // A check that is already running answers the person too.
        checkAsked |= asked && !updating;
        if (checking || updating) return;
        if (!asked && goesOn is null)
        {
            if (!Settings.CheckForUpdates || IsWithin(lastLooked, LooksForUpdatesEvery)) return;
            lastLooked = now();
            if (!await IsCheckDueAsync()) return;
            // The person may have asked meanwhile.
            if (checking || updating) return;
        }
        checking = true;
        UpdateStateChanged();
        // The check at the start must not take away that an update failed before anybody could read it.
        if (checkAsked || !installFailed) ClearUpdateMessage();
        try
        {
            var answer = await AskForUpdateAsync();
            var found = answer.Version;
            if (!TakeAnswer(answer) || found is null) { if (checkAsked) SayNotOffered(); return; }
            var before = stopped;
            var ready = UpdateIsReady || (goesOn == (found, true) || Settings.DownloadUpdates && stopped != found && await Task.Run(() => !backend.Metered)) && newVersion == found && await FetchAsync(found, wasAsked: goesOn == (found, true));
            if (newVersion != found || stopped != before || paused is not null || !ready && IsOffline) return;
            // Told once for each version, and once more if it could only be downloaded later.
            if (!checkAsked && (told == (found, ready) || told == (found, true))) return;
            told = (found, ready);
            Log(new(LogEvent.UpdateFound));
            if (checkAsked) { UpdateAnswered?.Invoke(); return; }
            // The person said when they want to hear of it, or it is about to be installed. If something keeps it from that for a day, they hear of it.
            if (IsPutOff(found)) return;
            if (!ready || !InstallsUpdates || Settings.QuietTried == found) TellOfUpdate(found);
            // Counted from the first time, also over a restart. RemindOfUpdate sees that the day is over.
            else if (Settings.RemindOf != found) RemindLater();
        }
        // Nobody asked, and the next check is hours away.
        catch (Exception e)
        {
            if (checkAsked) SayUpdate(Problem.Describe(e, Phrase.Of("Couldn’t check for updates.")), true);
            // The next look tries it again.
            if (goesOn is not null) (lastChecked, Settings.UpdatesChecked) = (null, null);
        }
        finally
        {
            checking = checkAsked = false;
            UpdateStateChanged();
            GoOnDownloading();
        }
    }

    /// Whether a version is out that isn't on offer yet.
    private async Task<bool> IsNewerOutAsync() =>
        await Task.Run(backend.NewestVersion) is { } newest && newest != newVersion && IsNewer(newest);

    private string Offered(string version) =>
        UpdateIsReady ? Phrase.Of($"OmniGraft {version} is ready. Restart to install it.") : Phrase.Of($"OmniGraft {version} is available.");

    /// Downloads without being asked. When that fails, the update can still be installed by hand.
    private async Task<bool> FetchAsync(string version, bool wasAsked)
    {
        try { await DownloadAsync(version); }
        catch (OperationCanceledException) when (!quitting.IsCancellationRequested) { DownloadStopped(version, wasAsked); return false; }
        catch (Exception) { }
        // It was dropped meanwhile, and came to another end than being stopped.
        if (newVersion != version) { DownloadStopped(version, wasAsked); return false; }
        UpdateOffer = Offered(version);
        return UpdateIsReady;
    }

    private async Task DownloadAsync(string version, CancellationToken cancel = default)
    {
        var running = true;
        Downloaded = 0;
        // Each download deletes the one before.
        (readyVersion, pausing, unwanted) = (null, false, false);
        using var its = CancellationTokenSource.CreateLinkedTokenSource(quitting.Token, cancel);
        download = its;
        UpdateStateChanged();
        UpdateOffer = Phrase.Of($"Downloading OmniGraft {version}…");
        // The last reports can arrive after the end.
        var progress = new Progress<int>(done => { if (running && !its.IsCancellationRequested) (Downloaded, UpdateOffer) = (done, Phrase.Of($"Downloading OmniGraft {version}… {done}%")); });
        try
        {
            await Task.Run(() => backend.DownloadUpdate(((IProgress<int>)progress).Report, its.Token));
            its.Token.ThrowIfCancellationRequested();
            readyVersion = version;
            Log(new(LogEvent.UpdateDownloaded));
        }
        // Its next request was refused before it heard of the stop.
        catch (OfflineException) when (its.IsCancellationRequested) { throw new OperationCanceledException(its.Token); }
        finally
        {
            (running, download) = (false, null);
            UpdateStateChanged();
        }
    }

    private void UpdateStateChanged()
    {
        LookWhyItWaits();
        Changed(nameof(UpdateIsReady));
        Changed(nameof(UpdateAction));
        Changed(nameof(UpdateActionName));
        Changed(nameof(CanUpdate));
        Changed(nameof(CanCheck));
        Changed(nameof(IsDownloading));
        Changed(nameof(CanCancelDownload));
        Changed(nameof(OffersInstall));
        Changed(nameof(HasSkipped));
        Changed(nameof(SkipName));
        Changed(nameof(OfferAgainName));
        Changed(nameof(UpdateStatus));
    }

    /// The answer on screen, when it has a name that can be written anew.
    private Func<string>? updateWords;
    public void SayUpdate(string text, bool isError = false, Func<string>? again = null)
    {
        SetUpdateMessage(text, isError, again);
        if (text.Length > 0) UpdateAnswered?.Invoke();
    }

    /// For the window alone.
    private void SetUpdateMessage(string text, bool isError, Func<string>? again = null)
    {
        updateWords = again;
        (updateMessage, updateFailed, answered, installFailed) = (text, isError, now(), false);
        Changed(nameof(UpdateStatus));
        Changed(nameof(UpdateFailed));
    }

    /// An old answer must not stay beside a new one.
    private void ClearUpdateMessage() => SayUpdate("");

    /// Nor stay for good when nobody checks again.
    private void ForgetOldAnswer()
    {
        if (updateMessage.Length > 0 && now() - answered >= AnswerStaysFor) ClearUpdateMessage();
    }

    private void RememberInstalling(string version)
    {
        // Also those that finished, whose marks go when OmniGraft ends.
        (Settings.Installing, Settings.Finished) = (version, [.. AgentAlerts.Unseen]);
        SaveSettings();
    }

    private void ForgetInstalling()
    {
        if (Settings.Installing.Length == 0) return;
        (Settings.Installing, Settings.Finished) = ("", []);
        SaveSettings();
    }

    /// At the start after an update, which is installed while OmniGraft is closed. HasNews tells of one that worked.
    /// <param name="noWindow">It came back without one, so the person sees nothing of it.</param>
    /// <param name="minimized">Its button is in the taskbar, whether there is an icon or not.</param>
    public void SayIfUpdateFailed(bool noWindow = false, bool minimized = false)
    {
        if (Settings.Installing is not { Length: > 0 } version) return;
        ForgetInstalling();
        var byItself = Settings.QuietTried == version;
        if (!System.Version.TryParse(version, out var wanted)) return;
        if (System.Version.Parse(VersionNumber) >= wanted)
        {
            if (byItself) NoteQuietUpdate(version);
            else if (noWindow) Tell(NoticeKind.Update, Phrase.Of($"OmniGraft was updated to {version}"), minimized ? InTaskbarText : ComesBackText, keep: false);
            return;
        }
        var text = Phrase.Of($"OmniGraft {version} couldn’t be installed, so this is still {VersionNumber}. Quit the accounts that are open and try again, or restart the PC.");
        if (byItself) { SetUpdateMessage(text, true); TellQuietFailed(version); } else SayUpdate(text, true);
        installFailed = true;
    }

    public Task UpdateAsync() => UpdateAsync(null);
    /// <param name="press">Of the notification, which has a way to cancel all of it.</param>
    /// <param name="gently">Asked for in a terminal: nothing at all of OmniGraft is ended for it, as nobody sees what that would be.</param>
    private async Task UpdateAsync(UpdatePress? press, bool gently = false)
    {
        var cancel = press?.Cancel ?? default;
        if (updating || checking || newVersion is not { } version || IsSkipped(version)) return;
        updating = true;
        UpdateStateChanged();
        ClearUpdateMessage();
        try
        {
            if (!await IsStillOfferedAsync(version, changed: press?.Changed)) { UpdateStopped?.Invoke(); return; }
            cancel.ThrowIfCancellationRequested();
            if (!UpdateIsReady) await DownloadAsync(version, cancel);
            UpdateOffer = Phrase.Of($"Installing OmniGraft {version}…");
            // An account that was closed to be restarted would stay closed.
            if (!Several.IsIdle)
            {
                var waits = Phrase.Of("OmniGraft is still at work on your accounts, and restarts when that is done.");
                SayUpdate(waits, again: () => waits);
                await Several.IdleAsync().WaitAsync(cancel);
                ClearUpdateMessage();
            }
            if (Backup.IsErasing)
            {
                var waits = Phrase.Of("The update waits until OmniGraft is done erasing its data.");
                SayUpdate(waits, again: () => waits);
                await Backup.ErasedAsync().WaitAsync(cancel);
                ClearUpdateMessage();
            }
            await Backup.ErasedAsync().WaitAsync(cancel);
            // Only now, as a page can be opened during a download, and a question about a restart that doesn't come would be for nothing.
            if (!gently && !Several.IsQuitting && !cancel.IsCancellationRequested && !MayEndPages(Phrase.Of("Restart OmniGraft for the update?")))
            {
                UpdateOffer = Offered(version);
                UpdateStopped?.Invoke();
                return;
            }
            // Whoever chose Quit meanwhile wants it closed, not started again.
            if (Several.IsQuitting) return;
            cancel.ThrowIfCancellationRequested();
            if (gently)
            {
                if (await StillBusyAsync() is { } busy) throw new GraftException(SaidBusy(busy));
                // Only after that wait, as a session can begin during it.
                if (await Task.Run(() => backend.IsCommandInUse)) throw new StillRunsException("OmniGraft");
                if (WhyBusy() is { } why) throw new GraftException(SaidBusy(why));
            }
            // From here on it can't be cancelled any more.
            press?.Begins();
            RememberInstalling(version);
            // Asked for in a notification, it comes back by the clock, as it was.
            var (withWindow, minimized) = (HasWindow(), WaitsInTaskbar());
            await Task.Run(() => { Asks.Stop(); backend.InstallUpdateAfterExit(withWindow, byItself: gently, minimized: minimized); });
            // Waiting for a command to end can take seconds.
            if (!withWindow && HasWindow()) backend.ComeBackWithWindow();
            Log(new(LogEvent.UpdateInstalled));
            ReadyToUpdate?.Invoke();
        }
        catch (OperationCanceledException) when (!quitting.IsCancellationRequested) { DownloadStopped(version, wasAsked: true); }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            ForgetInstalling();
            UpdateOffer = Offered(version);
            var runs = e as StillRunsException;
            SayUpdate(runs?.Shown ?? Problem.Describe(e, Phrase.Of("The update couldn’t be installed.")), true, runs is null ? null : () => runs.Shown);
            _ = Asks.StartAgainAsync();
        }
        finally
        {
            updating = false;
            UpdateStateChanged();
            GoOnDownloading();
        }
    }

    /// The message on screen, when it has a name that can be written anew.
    private Func<string>? words;
    /// For a text with the name of an account.
    public void Say(Func<string> text, bool isError = false) => Say(text(), isError, text);
    public void Say(string text, bool isError = false) => Say(text, isError, null);
    private void Say(string text, bool isError, Func<string>? again)
    {
        // Before anybody hears of it, as a notification takes them along.
        words = again;
        MessageIsError = isError;
        Message = text;
        Changed(nameof(MessageSaysAgain));
        if (text.Length > 0) MessageShown?.Invoke();
    }

    public void SaveSettings()
    {
        // First, as the time of a change is that of now. An erasing takes the note away, and it isn't made again.
        if (backup?.IsAtWork != true) Sync.Made();
        try { backend.SaveSettings(Settings); }
        catch (Exception e) { Say(Problem.Describe(e, Phrase.Of("Couldn’t save the settings.")), true); }
        Changed(nameof(SettingsNote));
        Sync.Soon();
    }

    /// Above the settings, as what they show isn't what the person has saved.
    public string SettingsNote => (Settings.AreNotOwn || Settings.IsOnlyForNow(nameof(Settings.HideNames)) ? Phrase.Of("Your settings couldn’t be read when OmniGraft started, so it uses the original ones and hid names and emails.") : "")
        + (Settings.AreNotOwn ? " " + Phrase.Of("What you change now is added to yours as soon as the file can be read. To use yours again, quit OmniGraft and open it again.") : "");

    /// What is still to be saved is, unless that takes long. Nothing in there waits for this thread.
    public void Quit() { if (Settings.HasUnsaved) SaveSettings(); else if (backup?.IsAtWork != true) Sync.Made(); quitting.Cancel(); saving.Wait(SavesAtMost); }
    internal static readonly TimeSpan SavesAtMost = TimeSpan.FromSeconds(3);

    /// Reads the list of accounts again and fits the rows to it.
    public async Task LoadAsync()
    {
        ui ??= SynchronizationContext.Current;
        TakeLearned();
        try
        {
            IReadOnlyList<Account> accounts;
            Dictionary<Provider, bool> installed;
            IReadOnlyList<Provider> others;
            IReadOnlyList<Account> rowless;
            int before, load;
            // Read again when something was changed meanwhile, or the old list would undo it on screen.
            do
            {
                (before, load) = (edits, ++loads);
                (accounts, installed, others, rowless) = await Task.Run(() =>
                {
                    var (all, apps) = (backend.Accounts(), Enum.GetValues<Provider>().ToDictionary(p => p, backend.Installed));
                    return (all, apps, Enum.GetValues<Provider>().Where(backend.HasOther).ToList(), all.Where(a => a.IsDefault && !apps[a.Provider] && backend.HasChats(a)).ToList());
                });
            }
            while (before != edits);
            // A load that started later has already shown a newer list.
            if (load > merged) { withoutRow = rowless; Merge(accounts, installed); foreach (var group in Groups) group.HasOther = others.Contains(group.Provider); merged = load; }
            loadError = "";
            Loaded = true;
            ListAsBefore();
            // The first try can have come before the list or the settings could be read.
            _ = Asks.StartAsync();
        }
        catch (Exception e)
        {
            LoadError = Problem.Describe(e, Phrase.Of("The account list can’t be read."));
            return;
        }
        // Without an answer, a new ChatGPT account is opened as before.
        try { CanSignIn = await Task.Run(() => backend.CanSignIn); }
        catch (Exception) { CanSignIn = false; }
        // An unreadable Claude Graft folder only means there is nothing to offer.
        try { imports = await Task.Run(backend.ToImport); }
        catch (Exception) { imports = []; }
        Changed(nameof(ImportOffer));
        Changed(nameof(ImportCard));
        await LoadSubscriptionsAsync();
    }

    private void Merge(IReadOnlyList<Account> accounts, Dictionary<Provider, bool> installed)
    {
        HiddenNames.Learn(this, accounts);
        foreach (var group in Groups)
        {
            group.Installed = installed[group.Provider];
            // With the app missing, its own account has nothing to open.
            var wanted = accounts.Where(a => a.Provider == group.Provider && (group.Installed || !a.IsDefault)).ToList();
            // One that was made anew in the same folder is another account. It gets a row of its own, so that nothing a person began with the one before reaches it.
            foreach (var gone in group.Rows.Where(r => !wanted.Any(a => LinkTo(a) == LinkTo(r))).ToList()) { group.Rows.Remove(gone); StopPageOf(gone); }
            for (var i = 0; i < wanted.Count; i++)
            {
                var at = group.Rows.ToList().FindIndex(r => LinkTo(r) == LinkTo(wanted[i]));
                if (at < 0) group.Rows.Insert(i, new AccountRow(wanted[i], group.Installed));
                else
                {
                    if (at != i) group.Rows.Move(at, i);
                    group.Rows[i].Account = wanted[i];
                    group.Rows[i].Installed = group.Installed;
                }
            }
        }
        Changed(nameof(HasKimi));
        Changed(nameof(HasGrok));
        Restore();
        Arrange();
        ShowPages();
        ShowUsage();
    }

    /// Checks which accounts are open, and whether anyone has signed in since.
    public Task PollAsync() => TryPollAsync();

    private async Task<bool> TryPollAsync()
    {
        if (polling || !ShowsList) return false;
        polling = true;
        try
        {
            var rows = AllRows.ToList();
            var accounts = rows.Select(r => r.Account).ToList();
            var claude = await Task.Run(backend.ClaudeVersions);
            Groups.First(g => g.Provider == Provider.Claude).Version = Wording.Version(claude);
            var look = ClaudeUpdates.BeginLook();
            var open = await Task.Run(() => backend.OpenAccounts(accounts));
            ClaudeUpdates.See(open, look);
            foreach (var row in rows.Where(r => !r.Busy))
            {
                var found = open.FirstOrDefault(o => o.Account.Provider == row.Account.Provider && o.Account.DataDir == row.Account.DataDir);
                row.IsHidden = found?.Hidden == true;
                row.IsOpen = found is not null;
            }
            if (filter == Filter.Open || Settings.Sort == SortBy.OpenFirst) Arrange();
            Polled?.Invoke();
            // Not awaited: a slow answer would hold up the next check of what is open.
            foreach (var row in Rows.ToList().Where(r => (r.IsOpen == true || r.IsInTerminal) && (r.SignIn is { SignedIn: false } || AwaitsSignIn(r)))) _ = ReadUsageAsync(row);
            // The guide waits for the sign-in in the app. The service has nothing to do with that.
            if (ShowsGuide) foreach (var row in Rows.ToList().Where(r => r.IsOpen == true && r.SignIn is { OutOfApp: true })) _ = ReadUsageAsync(row, service: false, isTry: false);
            return true;
        }
        // The next check is seconds away, and the last known state is better than none.
        catch (Exception) { return false; }
        finally { polling = false; }
    }

    private IReadOnlyList<int> claudes = [];

    /// While nobody looks at the list, it is asked for seldom. A Claude that opens then has to be known before an update can close it,
    /// and one without a window isn't noticed otherwise. Called every minute.
    public async Task NoticeClaudeAsync()
    {
        if (!Settings.ReopenAfterUpdate || !ShowsList) return;
        try
        {
            var there = await Task.Run(backend.ClaudeProcesses);
            // One that failed is tried again a minute later.
            if (!there.SequenceEqual(claudes) && await TryPollAsync()) claudes = there;
        }
        // The next look is a minute away.
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }

    /// Reads the accounts whose time has come. Called every minute.
    public Task RefreshDueAsync() => RefreshAsync(false, Due);

    /// The window has come up, so its figures should be fresh.
    public Task WindowShownAsync() => Settings.RefreshEvery == Settings.OnlyByHand ? Task.CompletedTask
        : RefreshAsync(false, r => r.LastRead is null || now() - r.LastRead >= StaysFresh && MayAskAgain(r), shown: true);

    private bool Due(AccountRow row)
    {
        if (row.LastTried is not { } tried) return true;
        var wait = Settings.RefreshEvery > 0 ? TimeSpan.FromMinutes(Settings.RefreshEvery) : LooksEvery;
        if (Settings.RefreshEvery > 0)
        {
            if (row.Refused is not null) return MayAskAgain(row);
            if (row.IsOpen == true && Settings.OpenOnesMoreOften) wait = Shorter(wait, OpenOnesEvery);
            // The network may only just be back, as after sleep.
            if (row.Failures > 0) wait = Shorter(wait, TimeSpan.FromMinutes(Math.Pow(2, Math.Min(row.Failures, 10))));
            // Only asks the files on this PC until the work is done.
            if (row.AtWork && !AppParts.LimitsAreHere(row.Provider)) wait = Shorter(wait, ReadAtMostEvery);
        }
        // The timer isn't exact, and a second too early must not cost a whole minute.
        return now() - tried >= wait - TimeSpan.FromSeconds(5);
    }

    /// A service that refused an account does so again until something is changed there, and counts every question.
    private bool MayAskAgain(AccountRow row) => row.Refused is null || row.LastRead is not { } read || now() - read >= RefusedAsksEvery - TimeSpan.FromSeconds(5);

    private static TimeSpan Shorter(TimeSpan a, TimeSpan b) => a < b ? a : b;

    /// Reads one account because the person asked for it. The answer shows with its figures. True when it was read.
    public async Task<bool> RefreshOneAsync(AccountRow row)
    {
        if (row.Asked == Asking) return false;
        (row.Asked, row.AskedAt, row.Opened) = (Asking, now(), "");
        // One under way may only look at the sign-in. If it does read, the next one is refused.
        var before = row.LastSuccess;
        while (row.Reading) await Task.Delay(50);
        // Its sign-in isn't ours to use any more.
        if (!AllRows.Contains(row)) { (row.Asked, row.AskedAt) = ("", null); return false; }
        var read = row.LastSuccess is { } success && success != before ? true : await ReadUsageAsync(row, asked: true);
        var at = now();
        // When figures were written down says how new they are, not when they were looked up.
        row.SayAsked(read == true ? AppParts.LimitsAreHere(row.Provider) && row.LastSuccess is { } noted ? () => Phrase.Of($"As of {Wording.At(noted, at)}") : () => UpdatedAt(at) : read is null && HoldsUsage ? () => UsageWaits : read == false || row.SignIn?.SignedIn == false || AwaitsSignIn(row) || !row.ChecksUsage ? Nothing : Refusal(row));
        row.AskedAt = at;
        SaveFigures();
        return read == true;
    }

    private Func<string> Refusal(AccountRow row)
    {
        var (app, at) = (Providers.Label(row.Account.Provider), now());
        return row.WaitUntil is { } end && end > at && !IsOffline ? () => Phrase.Of($"{app} asked OmniGraft to wait until {Wording.When(end, at)}.")
            : row.AtWork && AppParts.LimitsAreHere(row.Provider) ? () => Phrase.Of($"{app} hasn’t written anything newer.")
            : IsOffline ? () => Phrase.Of("Nothing was read.") + " " + WhyOffline
            : row.AtWork ? () => Phrase.Of("Not checked, so that Antigravity isn’t interrupted.") : () => Phrase.Of("Checked less than a minute ago. Try again shortly.");
    }

    public async Task RefreshAsync(bool asked = false) => await RefreshAsync(asked, _ => true);

    private bool askedAgain, shownAgain;

    private async Task RefreshAsync(bool asked, Func<AccountRow, bool> which, bool shown = false, bool follows = false)
    {
        if (Refreshing)
        {
            // The one under way may cover only some accounts, or not ask the services at all.
            (askedAgain, shownAgain) = (askedAgain || asked, shownAgain || shown);
            return;
        }
        // Without any accounts, it still looks whether one of the apps has been installed.
        if (!asked && loaded && Rows.Any() && !Rows.Any(which)) return;
        var service = asked || shown || Settings.RefreshEvery > 0;
        Refreshing = true;
        (askedAgain, shownAgain) = (false, false);
        bool?[] read = [];
        try
        {
            // The omnigraft command, or Setup of one of the apps, may have changed the list.
            await LoadAsync();
            if (!ShowsList) return;
            TrimHistory();
            read = await Task.WhenAll(Rows.Where(which).ToList().Select(r => ReadUsageAsync(r, asked, service)));
            SaveFigures();
            // Before the answer, which is shown and read out at once.
            Refreshing = false;
            if (read.Any(r => r == true))
            {
                SayRefresh(Nothing);
                updatedAt = now();
                Changed(nameof(RefreshState));
            }
            else if (asked && !follows && HoldsUsage) SayRefresh(() => UsageWaits);
            else if (asked && !follows && IsOffline) SayRefresh(() => Phrase.Of("Nothing was read.") + " " + WhyOffline);
            else if (asked && !follows && read.All(r => r is null) && Rows.Any(r => r.LastRead is not null || r.HeldBack))
                SayRefresh((Rows.FirstOrDefault(r => r.WaitUntil > now()) ?? Rows.FirstOrDefault(r => r.AtWork && (!AppParts.LimitsAreHere(r.Provider) || Rows.All(a => a.AtWork || !a.ChecksUsage)))) is { } busy ? Refusal(busy) : () => Phrase.Of("Checked less than a minute ago. Try again shortly."));
            if (asked && read.Any(r => r == false))
            {
                var at = now();
                SayRefresh(read.Any(r => r == true) ? () => Phrase.Of($"{UpdatedAt(at)}, but not every account") : () => Phrase.Of("Usage couldn’t be read"));
            }
        }
        finally { Refreshing = false; }
        var (again, window) = (askedAgain, shownAgain);
        (askedAgain, shownAgain) = (false, false);
        // If this one read something, leaving that out the second time is no news.
        if (again) await RefreshAsync(asked: true, _ => true, follows: read.Any(r => r == true));
        else if (window) await WindowShownAsync();
    }

    /// An extra Antigravity account that may never have been signed in. Asking agy about one
    /// could start a sign-in nobody expects, so that is left until the person asks.
    private static bool AwaitsSignIn(AccountRow row) =>
        row.Account is { Provider: Provider.Antigravity, IsDefault: false } && row.SignIn is { SignedIn: null } && row.LastSuccess is null;

    /// Reads one account's usage. True when it was read, false when that failed, null when it was left out.
    /// Without service, only looks on this PC whether the account is signed in. One that is no try leaves the next refresh when it is due.
    private async Task<bool?> ReadUsageAsync(AccountRow row, bool asked = false, bool service = true, bool isTry = true)
    {
        // While somebody signs in, nothing else may use that login, whichever entry it is asked for.
        if (row.Reading || row.SigningIn || Same(row).Any(r => r.SigningIn) || HoldsUsage) return null;
        // Whether it is signed in is still looked at, as that is on this PC.
        service &= !IsOffline || AppParts.LimitsAreHere(row.Provider);
        row.Reading = true;
        var (tried, lastRead, note, before, wasAtWork) = (row.LastTried, row.LastRead, Nothing, row.LastSuccess, row.AtWork);
        TaskCompletionSource<bool?>? asking = null;
        bool? outcome = null;
        if (isTry) row.LastTried = now();
        var cancel = quitting.Token;
        var held = false;
        var account = row.Account;
        // The answer on its way is for the sign-in chosen before, which may be another person's.
        bool ChoseAnother() => LimitSource.Known(row.Account.ReadFrom) != LimitSource.Known(account.ReadFrom);
        try
        {
            await readers.WaitAsync(cancel);
            held = true;
            account = row.Account;
            var wasOut = row.SignIn is { SignedIn: false };
            var signIn = await Task.Run(() => backend.ReadSignIn(account), cancel);
            var isNew = signIn != row.SignIn;
            row.SignIn = signIn;
            if (!row.HasReadableLimits)
            {
                row.UsageNote = signIn.SignedIn == false ? row.SignsIn ? Phrase.Of("Choose “Sign in” in the menu of this account to use it.") : Phrase.Of($"Open {Providers.Label(account.Provider)} here to sign in.")
                    : Phrase.Of($"OmniGraft can’t read the limits of {Providers.Label(account.Provider)} yet.");
                return null;
            }
            ShowPaid(row);
            // Whoever signs in next may be somebody else, and not every sign-in says who that is. Each time, as it may have failed before.
            if (row.SignIn.SignedIn == false) Save(() => backend.ClearUnknownHistory(account, now(), null));
            if (row.SignIn.OutOfApp) Save(() => backend.ClearUnknownHistory(account, now(), LimitSource.App));
            if (row.SignIn.OutOfCommand) Save(() => backend.ClearUnknownHistory(account, now(), LimitSource.Command));
            if (row.Account.Paused)
            {
                Pause(row);
                return null;
            }
            if (row.SignIn.SignedIn == false)
            {
                Forget(row);
                row.UsageNote = account.LimitsOnly ? Phrase.Of("There is no sign-in in this folder now. Usage shows here once you sign in with the tool it belongs to.")
                    : $"{(row.CanSignInHere ? Phrase.Of("Usage shows here once you sign in: open this account, or choose “Sign in” in its menu.") : Phrase.Of("Usage shows here once you open this account and sign in."))} {(account.IsDefault ? null : SignIn.Caution(account.Provider))}".TrimEnd();
                return null;
            }
            // "Sign in first" is no longer true.
            if (wasOut) row.UsageNote = "";
            // One that was asked for, but had to wait for Antigravity's work, is still wanted.
            if (!asked && !row.AtWork && AwaitsSignIn(row))
            {
                // Keeps the reason from the last time the person asked.
                if (!row.UsageFailed) row.UsageNote = Phrase.Of("Once you have signed in to this account, choose Refresh to see its usage.");
                return null;
            }
            // Before the service answers, so that nobody sees figures of an account that is no longer theirs.
            if (ForgetAnothers(row) || isNew) Arrange();
            Follow(row);
            if (!service)
            {
                if (isTry && row.Chosen.Count == 0 && !row.UsageFailed && row.UsageNote.Length == 0) row.UsageNote = IsOffline && !AppParts.LimitsAreHere(row.Provider) ? RowIsOffline : Phrase.Of("Choose Refresh to see this account’s usage.");
                return null;
            }
            // One answer is enough for every entry signed in to the account.
            while (Same(row).Select(r => r.Asking).FirstOrDefault(a => a is not null) is { } underWay)
            {
                var answer = await underWay;
                // Its checks were turned off meanwhile.
                if (row.Account.Paused) { Pause(row); return null; }
                if (answer is not null) return answer;
            }
            Follow(row);
            if (now() - row.LastRead < ReadAtMostEvery || row.WaitUntil > now())
            {
                // Another entry brought the figures just now.
                if (row.LastSuccess is { } given && given != before && row.ReadingIsCurrent) return true;
                LeaveOut(row);
                return null;
            }
            asking = new(TaskCreationOptions.RunContinuationsAsynchronously);
            row.Asking = asking.Task;
            (row.LastRead, row.HeldBack, row.AtWork, note) = (now(), false, false, row.NoteWords);
            // Now, so that a restart doesn't ask again too soon.
            SaveFigures();
            if (row.Chosen.Count == 0) row.UsageNote = Phrase.Of("Reading usage…");
            using var giveUp = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            giveUp.CancelAfter(ReadGivesUpAfter);
            var report = await Task.Run(() => backend.ReadUsage(account, giveUp.Token), giveUp.Token);
            // Turned off while the answer was on its way.
            if (row.Account.Paused) { Pause(row); return null; }
            if (ChoseAnother()) { LeaveOut(row); return null; }
            (row.RawLimits, row.SavedResets, row.SavedCount, row.Plan, row.Over) = (report.Limits, report.SavedResets, report.SavedCount, report.Plan ?? "", null);
            (row.Spending, row.Stopped, row.Source) = (report.Spending, report.Stopped, report.Source);
            row.Allowance = SignIn.AllowanceOf(report.Allowance, row.SignIn.Email);
            row.NoShortLimit = report.Limits.Count > 0 && !report.Limits.Any(l => l.Window is null || l.Window <= TimeSpan.FromDays(1));
            // Claude Code's sign-in doesn't say whose it is, and the app's may be for another organisation than a moment ago.
            row.Who = report.Source is null ? WhoIs(row) : report.Who;
            row.ReadAs = report.ReadAs;
            // One email address can have a plan of its own and a place in some workspaces.
            row.WhosePast = Figures.Mark(account, row.Allowance) ?? row.Who;
            row.FreeFor = row.Plan == "Free" ? row.Who ?? "" : null;
            ShowPaid(row);
            row.LastSuccess = report.AsOf ?? now();
            row.LastOf = null;
            (row.UsageFailed, row.Restored, row.IsOutdated, row.Failures, row.FailureLogged, row.WaitUntil) = (false, false, false, 0, null, null);
            row.IsOutdated = report.AsOf is { } noted && IsOld(now() - noted);
            row.UsageNote = row.RawLimits.Count == 0 ? Phrase.Of($"{Providers.Label(account.Provider)} reports no usage limits for this account.") : "";
            ShowLimits(row);
            // What was written down before is in the history already.
            if (report.AsOf is null || row.LastSuccess != before) Record(row);
            await ShareAsync(row);
            // Or while the other entries were looked at.
            if (row.Account.Paused) { Pause(row); SaveFigures(); return null; }
            Warn(row);
            TellOfEarlyResets(row);
            Log(new(LogEvent.UsageRead, row.Account));
            SaveFigures();
            return outcome = true;
        }
        catch (Exception) when (cancel.IsCancellationRequested) { return null; }
        catch (Exception) when (row.Account.Paused) { Pause(row); return null; }
        catch (TooSoonException e)
        {
            // The omnigraft command came first. Nothing failed, so everything stays as it was and the next look tries again.
            (row.LastTried, row.LastRead, row.HeldBack) = (tried, lastRead, true);
            row.SayNote(ChoseAnother() ? Nothing : note);
            if (e.ServiceAsked) row.WaitUntil = e.Until;
            LeaveOut(row);
            SaveFigures();
            return null;
        }
        // Turned on just now. Nothing failed.
        catch (OfflineException)
        {
            (row.LastTried, row.LastRead) = (tried, lastRead);
            row.SayNote(ChoseAnother() ? Nothing : note);
            LeaveOut(row);
            return null;
        }
        catch (AtWorkException e) when (!ChoseAnother())
        {
            // Whoever signs in gets a new key, so old figures stay only when the sign-in names the same person.
            if (e is NotNotedException && row.Who is null && row.LastSuccess is not null)
            {
                Forget(row);
                row.LastSuccess = null;
                Arrange();
            }
            // Nothing failed, and nothing is known about what failed before. The next look in a minute tries again. Looking into Grok's log was a reading.
            (row.LastRead, row.HeldBack, row.AtWork) = (e is NotNotedException ? row.LastRead : lastRead, true, true);
            row.IsOutdated = row.LastSuccess is { } last && IsOld(now() - last);
            row.ProblemWords = () => e.Message;
            ShowOlder(row, row.ProblemWords);
            if (!wasAtWork) Log(new(LogEvent.UsageWaits, row.Account));
            await ShareAsync(row);
            if (row.Account.Paused) Pause(row);
            SaveFigures();
            return null;
        }
        // A wait still counts, as it is for the whole account.
        catch (Exception e) when (e is not BusyException && ChoseAnother()) { LeaveOut(row); return null; }
        catch (Exception e)
        {
            // Without a connection every account fails every few minutes. The first time tells enough, until it fails in another way or unless every check is wanted.
            var forLog = new LogEntry(LogEvent.UsageFailed, row.Account, e);
            if (Problem.IsNew(e) && Settings.LogNow != LogDetail.Off)
            {
                // Asked before it is logged, so that a line that couldn't be written counts as gone.
                var logged = (forLog.Text, backend.LogRound);
                if (row.FailureLogged != logged || LogDetail == LogDetail.Everything) Log(forLog);
                row.FailureLogged = logged;
            }
            var why = e is OperationCanceledException
                ? Phrase.Of($"{Providers.Label(row.Account.Provider)} took too long to answer.")
                : Problem.Describe(e, Phrase.Of("Usage couldn’t be read."));
            var problem = () => why;
            if (e is not BusyException) (row.IsUnpaid, row.Refused) = (e is UnpaidException, e is RefusedException ? why : null);
            var refused = row.Refused;
            row.UsageFailed = true;
            row.Failures++;
            if (e is BusyException { Wait: { } wait })
            {
                var (app, at) = (Providers.Label(row.Account.Provider), now());
                row.WaitUntil = at + wait;
                problem = () => refused is null ? Phrase.Of($"{app} is getting too many usage checks and asked to wait. OmniGraft can read it again from {Wording.When(at + wait, at)}.")
                    : Phrase.Of($"{refused} OmniGraft can ask again from {Wording.When(at + wait, at)}.");
            }
            row.ProblemWords = problem;
            ShowOlder(row, problem);
            await ShareAsync(row);
            var paused = row.Account.Paused;
            if (paused) Pause(row);
            SaveFigures();
            return paused ? null : outcome = false;
        }
        finally
        {
            // The note may have changed too.
            (row.Reading, row.Asking, row.Written) = (false, null, null);
            asking?.SetResult(outcome);
            if (held) readers.Release();
            // It may only now be known whose account it is.
            Arrange();
            UsageShown?.Invoke();
        }
    }

    /// Forgets figures of somebody who was signed in before, or of another organisation. Only when that is certain.
    private static bool ForgetAnothers(AccountRow row)
    {
        if (row.SignIn is not { } signIn) return false;
        // The mark of an allowance only matters for a sign-in that names nobody.
        var namesNobody = row.Account.Provider == Provider.ChatGpt && signIn is { SignedIn: true, Email: null };
        // Who names the organisation only, and two people can be in one.
        if (!Figures.AreAnothers(row.Account, signIn, namesNobody ? row.Who ?? row.Allowance : row.Who, row.ReadAs, row.Source)) return false;
        Forget(row);
        (row.LastSuccess, row.UsageNote) = (null, "");
        return true;
    }

    /// Keeps what was read before, with why there is nothing newer.
    private void ShowOlder(AccountRow row, Func<string> why)
    {
        // A limit that has reset since says nothing about now.
        var holding = row.RawLimits.Where(l => Figures.StillHolds(l, row.LastSuccess ?? now(), now())).ToList();
        if (holding.Count < row.RawLimits.Count) { row.OverOf = row.LastSuccess; KeepOver(row, holding); }
        row.RawLimits = holding;
        ShowLimits(row);
        row.SayNote(AsRead(row, why));
    }

    /// Why there is nothing newer, with the time of the figures unless they are current all the same.
    private Func<string> AsRead(AccountRow row, Func<string> why)
    {
        var at = now();
        return row.Chosen.Count > 0 && !(row.UsageFailed && row.IsCurrent) && row.ReadAt is { } last ? () => Phrase.Of($"Shown as of {Wording.At(last, at)}. {why()}") : why;
    }

    /// The other entries signed in to the same account.
    private IEnumerable<AccountRow> Same(AccountRow row) => row.Shares is { } whose ? AllRows.Where(r => r != row && r.Shares == whose) : [];

    /// Takes over what another entry for the same account has learned since, and the minute or the wait it started.
    private void Follow(AccountRow row)
    {
        var same = Same(row).ToList();
        // Not figures from before somebody else signed in there.
        if (same.Where(r => r.Who == WhoIs(r) && r.LastSuccess > (row.LastSuccess ?? DateTimeOffset.MinValue)).MaxBy(r => r.LastSuccess) is { } newer) Give(newer, row);
        foreach (var other in same)
        {
            if (other.LastRead > (row.LastRead ?? DateTimeOffset.MinValue)) row.LastRead = other.LastRead;
            if (other.WaitUntil > (row.WaitUntil ?? DateTimeOffset.MinValue)) row.WaitUntil = other.WaitUntil;
        }
    }

    /// Gives what came of a reading to the other entries signed in to the same account.
    private async Task ShareAsync(AccountRow row)
    {
        foreach (var other in Same(row).ToList())
        {
            var account = other.Account;
            var signIn = await Task.Run(() => backend.ReadSignIn(account));
            // Somebody else may have signed in there. Its own look, at the next chance, finds that out.
            if ((signIn.SignedIn, signIn.Allowance, signIn.Email) != (other.SignIn?.SignedIn, other.SignIn?.Allowance, other.SignIn?.Email)) { other.LastTried = null; continue; }
            // Removed, or its checks turned off meanwhile.
            if (!Same(row).Contains(other)) continue;
            other.SignIn = signIn;
            Give(row, other);
        }
        // Entries of Claude keep their own readings. But whoever has signed in there since must not get this one.
        foreach (var other in row.Joined.Where(r => r != row && r.Shares is null).ToList())
        {
            var account = other.Account;
            var signIn = await Task.Run(() => backend.ReadSignIn(account));
            // A reading under way has looked by itself.
            if (other.Reading || other.SigningIn || other.Account != account || signIn == other.SignIn) continue;
            other.SignIn = signIn;
            ForgetAnothers(other);
            Arrange();
            if (!other.Joined.Contains(row)) other.LastTried = null;
        }
    }

    private void Give(AccountRow from, AccountRow to)
    {
        var isNew = !from.Restored && from.LastSuccess > (to.LastSuccess ?? DateTimeOffset.MinValue);
        (to.RawLimits, to.SavedResets, to.SavedCount, to.Plan, to.Spending, to.Stopped) = (from.RawLimits, from.SavedResets, from.SavedCount, from.Plan, from.Spending, from.Stopped);
        (to.Source, to.Allowance, to.NoShortLimit, to.OverOf, to.Over) = (from.Source, from.Allowance, from.NoShortLimit, from.OverOf, from.Over);
        (to.LastTried, to.LastRead, to.LastSuccess, to.WaitUntil) = (from.LastTried, from.LastRead, from.LastSuccess, from.WaitUntil);
        (to.UsageFailed, to.Failures, to.Restored, to.HeldBack, to.AtWork, to.IsOutdated) = (from.UsageFailed, from.Failures, from.Restored, false, from.AtWork, from.IsOutdated);
        to.SayNote(from.NoteWords);
        to.ProblemWords = from.ProblemWords;
        if (to.Failures == 0) to.FailureLogged = null;
        // Each entry has marks of its own.
        to.Who = WhoIs(to);
        to.WhosePast = Figures.Mark(to.Account, to.Allowance) ?? to.Who;
        to.FreeFor = to.Plan == "Free" ? to.Who ?? "" : null;
        ShowPaid(to);
        ShowLimits(to);
        if (isNew) Record(to);
    }

    /// Adds the figures just read to the account's history.
    private void Record(AccountRow row)
    {
        if (!Settings.KeepHistory || row.LastSuccess is not { } read) return;
        var (account, readings) = (row.Account, ReadingsOf(row, read));
        Save(() => backend.AddHistory(account, readings));
    }

    private static List<LimitReading> ReadingsOf(AccountRow row, DateTimeOffset read) =>
        row.RawLimits.Select(l => new LimitReading(read, l.Name, l.Remaining, l.Resets, row.Source, row.WhosePast, PersonOf(row), row.Plan.Length > 0 ? row.Plan : null, l.Extra, row.SavedCount)).ToList();

    /// It is too soon to read this account again.
    private void LeaveOut(AccountRow row)
    {
        if (row.Chosen.Count > 0) return;
        // A wait outlasts what was said before it, except why the last reading failed.
        if (row.UsageNote.Length == 0 || row.WaitUntil > now() && !row.UsageFailed) row.SayNote(Refusal(row));
        // Nothing to show yet, so the next look in a minute reads it.
        if (!(row.WaitUntil > now()) && row.Refused is null) row.LastTried = null;
    }

    private static string? WhoIs(AccountRow row) => row.SignIn is { } signIn ? Figures.WhoIs(row.Account, signIn) : null;

    /// A free plan isn't paid, whatever an old sign-in says, and it still is one while its checks are off.
    private void ShowPaid(AccountRow row) =>
        row.Paid = row is { FreeFor: { } who, SignIn: { } signIn } && (Figures.AreOf(row.Account, signIn, who) == true || who == "" && WhoIs(row) is null) ? "" : Wording.Paid(row.SignIn?.Paid, now());

    private readonly SemaphoreSlim subscriptionsTurn = new(1);
    /// The person's own list. Nothing in it comes from a service.
    public IReadOnlyList<Subscription> Subscriptions { get; private set; } = [];
    /// Why the list can't be read, or empty.
    public string SubscriptionsProblem { get; private set; } = "";
    public DateOnly Today => DateOnly.FromDateTime(now().DateTime);

    /// The account a subscription is for, or "" when it is for none of those listed.
    public string AccountOf(Subscription subscription) => Payable.FirstOrDefault(a => a.Link == subscription.Account).Name ?? "";
    public static AccountLink LinkTo(AccountRow row) => LinkTo(row.Account);
    public static AccountLink LinkTo(Account account) => new(Key(account), account.Created);

    public Task LoadSubscriptionsAsync() => WithSubscriptionsAsync(null);
    /// Adds it, or puts it in the place of the one it was made from. Returns what is wrong, or null.
    public Task<string?> SaveSubscriptionAsync(Subscription changed) => WithSubscriptionsAsync(list =>
        list.Any(s => s.Id == changed.Id) ? list.Select(s => s.Id == changed.Id ? changed : s).ToList() : [.. list, changed]);
    public Task<string?> RemoveSubscriptionAsync(Subscription gone) => WithSubscriptionsAsync(list => list.Where(s => s.Id != gone.Id).ToList());

    /// One at a time and always from the file, so that no change undoes another.
    private async Task<string?> WithSubscriptionsAsync(Func<IReadOnlyList<Subscription>, IReadOnlyList<Subscription>>? change)
    {
        await subscriptionsTurn.WaitAsync();
        try
        {
            var list = await Task.Run(() =>
            {
                var saved = backend.LoadSubscriptions();
                if (change is null) return saved;
                backend.SaveSubscriptions(saved = change(saved));
                return saved;
            });
            ShowSubscriptions(list, "");
            return null;
        }
        catch (Exception e)
        {
            var problem = Problem.Describe(e, change is null ? Phrase.Of("The list of subscriptions couldn’t be read.") : Phrase.Of("The list of subscriptions couldn’t be saved."));
            if (change is null) ShowSubscriptions([], problem);
            return problem;
        }
        finally { subscriptionsTurn.Release(); }
    }

    private void ShowSubscriptions(IReadOnlyList<Subscription> list, string problem)
    {
        if (list.SequenceEqual(Subscriptions) && problem == SubscriptionsProblem) return;
        (Subscriptions, SubscriptionsProblem) = (list, problem);
        foreach (var row in AllRows) ShowSubscribed(row);
        UsageShown?.Invoke();
    }

    /// One that has ended is left out, as the sign-in may say that the plan is still paid.
    private void ShowSubscribed(AccountRow row) => row.Subscribed = string.Join("\n", Subscriptions.Where(s => s.Account == LinkTo(row) && !s.HasEnded(Today))
        .OrderBy(s => s.NextFrom(Today)).Select(s => SubscriptionText.OnRow(s, Today)));

    private Figures? Known(AccountRow row) =>
        (last ??= backend.LoadFigures()).GetValueOrDefault(Key(row.Account)) is { } known && known.Created == row.Account.Created ? known : null;

    /// Shows what was known when OmniGraft last ran, until the first reading of this run.
    private void Restore()
    {
        foreach (var row in AllRows.Where(r => !r.LookedUp))
        {
            row.LookedUp = true;
            if (Known(row) is not { } known || known.Read > now()) continue;
            if (known.WaitUntil > now()) row.WaitUntil = known.WaitUntil;
            if (known.Plan == "Free") row.FreeFor = known.Who ?? "";
            row.LastRead = known.Asked <= now() ? known.Asked : null;
            var limits = known.Limits.Where(l => Figures.StillHolds(l, known.Read, now())).ToList();
            row.OverOf = limits.Count < known.Limits.Count ? known.Read : known.OverOf;
            // A wait holds for an account whose checks are off too, as they can be turned on again.
            if (limits.Count == 0 || row.Account.Paused)
            {
                // Whoever signs in next must not get the reason of somebody else.
                if (known.Who is not null || known.ReadAs is not null) row.LastOf = new(known.Who, known.ReadAs, known.Source);
                continue;
            }
            (row.RawLimits, row.Plan, row.SavedResets) = (limits, known.Plan ?? "", known.SavedResets);
            (row.Spending, row.Who, row.WhosePast, row.Source) = (known.Spending, known.Who, known.WhosePast ?? known.Who, known.Source);
            row.ReadAs = known.ReadAs;
            (row.Restored, row.LastSuccess, row.LastRead) = (true, known.Read, row.LastRead ?? known.Read);
        }
    }

    /// Finished when the last figures are on the disk.
    internal Task Saved => saving;

    private void SaveFigures()
    {
        if (!ShowsList) return;
        var all = AllRows.Where(r => r.LastSuccess is not null && r.RawLimits.Count > 0 || r.WaitUntil > now() || now() - r.LastRead < ReadAtMostEvery || r.FreeFor is not null || r.OverOf is not null || r.LastOf is not null).ToDictionary(r => Key(r.Account), r =>
            new Figures(r.LastSuccess ?? now(), r.Account.Created, r.RawLimits)
            {
                Plan = r.Plan.Length > 0 ? r.Plan : r.FreeFor is null ? null : "Free", SavedResets = r.SavedResets, Spending = r.Spending, WaitUntil = r.WaitUntil, Asked = r.LastRead, Who = r.Who ?? Last(r)?.Who ?? (r.FreeFor is { Length: > 0 } free ? free : null), WhosePast = r.WhosePast, Source = r.Source ?? Last(r)?.Source, ReadAs = r.ReadAs ?? Last(r)?.ReadAs, OverOf = r.OverOf,
            });
        static ReadOf? Last(AccountRow row) => row.LastSuccess is null ? row.LastOf : null;
        // One after the other, so that the newest is what stays. Without them, the next start only shows less.
        Save(() => backend.SaveFigures(all));
    }

    private void Save(Action action) => saving = saving.ContinueWith(_ => { try { action(); } catch (Exception) { } }, TaskScheduler.Default);

    private DateTimeOffset? trimmed;

    /// Once a day, for every account, also those that are no longer read.
    private void TrimHistory()
    {
        var at = now();
        if (trimmed is { } last && (at - last).Duration() < TimeSpan.FromDays(1)) return;
        trimmed = at;
        Save(() => backend.TrimHistory(at));
        Save(() => backend.AddNotices([], at));
    }

    /// The entries whose past readings belong to the figures a row shows. ChatGPT's all have every reading already.
    internal static IReadOnlyList<AccountRow> PastsOf(AccountRow row) => row.Shares is null && row.Joined.Count > 0 ? row.Joined : [row];
    /// Whether a reading that HistoryAsync gave still belongs there, as somebody else can have signed in since.
    internal static bool IsPastOf(AccountRow row, LimitReading reading) => PastsOf(row).Any(r => IsFrom(r, row, reading));
    private static string? PersonOf(AccountRow row) => Figures.Mark(row.Account, row.ReadAs?.Who);
    /// Marks are different at each entry.
    private static bool IsFrom(AccountRow read, AccountRow row, LimitReading reading) => read.LastSuccess is not null && EntryOf(read, []).Has(reading, read == row);

    /// The past readings of the person and organisation whose figures the row shows, and of the sign-in they were read with. The oldest first.
    public async Task<IReadOnlyList<LimitReading>> HistoryAsync(AccountRow row)
    {
        await saving;
        var from = PastsOf(row).Select(r => (Row: r, r.Account)).ToList();
        var all = await Task.Run(() => from.SelectMany(f => backend.LoadHistory(f.Account).Select(r => (f.Row, Reading: r))).ToList());
        // Compared last, as somebody else can have signed in meanwhile.
        return all.Where(r => PastsOf(row).Contains(r.Row) && IsFrom(r.Row, row, r.Reading)).Select(r => r.Reading).Where(r => r.At > now().AddDays(-LimitHistory.KeptDays)).OrderBy(r => r.At).ToList();
    }

    /// Erases the past readings of an account, whoever they are of. Returns what is wrong, or null.
    public async Task<string?> ClearHistoryAsync(AccountRow row)
    {
        var (account, problem) = (row.Account, (Exception?)null);
        // In turn, or a reading that is still being saved would bring the file back.
        Save(() => { try { backend.ClearHistory(account); } catch (Exception e) { problem = e; } });
        await saving;
        return problem is null ? null : Problem.Describe(problem, Phrase.Of("The history couldn’t be cleared."));
    }

    /// Says how old figures are once that matters.
    private string Age(AccountRow row)
    {
        // The note says it then.
        if (row.UsageFailed && !row.IsCurrent || row.AtWork || row.Chosen.Count == 0) return "";
        return OldSince(row) is { } read ? Phrase.Of($"As of {Wording.At(read, now())}") : "";
    }

    /// Goes after an old figure. Whatever isn't IsCurrent is never told as if it were of now: no warning, no pace, no advice, no icon.
    private string AsOf(AccountRow row) => OldSince(row) is { } read ? " " + Phrase.Of($"as of {Wording.At(read, now())}", "after a figure") : "";
    private DateTimeOffset? OldSince(AccountRow row) => row.ReadAt is { } read && (!row.IsCurrent || IsOld(now() - read)) ? read : null;

    private bool IsOld(TimeSpan age) => DailyShare.IsOld(age, Settings.RefreshEvery);

    /// The limits of its own last reading that the person wants to see.
    private IReadOnlyList<(Limit Limit, string Label, bool Pinned)> OwnChosen(AccountRow row) => Listing.Choose(row.RawLimits, row.Account.Provider, Settings);

    private void DropOver(AccountRow row)
    {
        if (row.LastSuccess is { } read && now() - read >= GetsOld && row.RawLimits.Any(l => !Figures.StillHolds(l, read, now())))
        {
            var holding = row.RawLimits.Where(l => Figures.StillHolds(l, read, now())).ToList();
            KeepOver(row, holding);
            (row.RawLimits, row.OverOf) = (holding, read);
            if (row.RawLimits.Count == 0 && row.UsageNote.Length == 0) row.UsageNote = Phrase.Of("The limits have reset since they were last read. Choose Refresh to see them.");
        }
    }

    private void ShowLimits(AccountRow row)
    {
        DropOver(row);
        var from = row.Newest;
        if (from != row) DropOver(from);
        row.Chosen = OwnChosen(from);
        row.Written = row.WrittenFrom;
        // Another entry can have brought newer figures since it failed. While it is read, the note says that.
        if (row.UsageFailed && !row.Reading && row.Problem.Length > 0) row.SayNote(AsRead(row, row.ProblemWords));
        row.Limits = row.Chosen.Select(l => LimitRow.From(l.Limit, Settings, now(), row.ReadAt, l.Label) with { IsPinned = l.Pinned }).ToList();
        var lines = row.Chosen.Select(l => (Name: l.Label, End: EndOf(row, l.Limit))).Where(l => l.End is not null)
            .Select(l => Phrase.Of($"At this pace, the {Inside(l.Name)} limit runs out about {Wording.When(l.End!.Value, now())}.")).ToList();
        var soon = lines.ToList();
        // Once one has expired, only a new reading can say how many are left.
        if (from.SavedResets is { } saved && !(saved.FirstExpires <= now()))
            lines.Add(SavedText(saved));
        lines.AddRange(Wording.Spending(from.Spending));
        var stopped = row.IsCurrent && from.Stopped is { } why ? Usage.Said(why) : null;
        if (stopped is not null) lines.Insert(0, stopped);
        // Claude and ChatGPT normally have one, so that its absence could look like a fault.
        if (row.IsCurrent && row.Provider is (Provider.Claude or Provider.ChatGpt) && from.RawLimits.Count > 0 && from.NoShortLimit)
            lines.Add(Phrase.Of("This account has no 5-hour limit."));
        var allHidden = from.RawLimits.Count > 0 && row.Chosen.Count == 0 ? Phrase.Of("Every limit of this account is hidden. Choose in Settings which ones to show.") : null;
        if (allHidden is not null) lines.Add(allHidden);
        row.Outlook = string.Join("\n", lines);
        row.Soon = string.Join("\n", soon.Concat(new[] { stopped, allHidden }.OfType<string>()).Distinct());
        row.ReadWith = from == row && row.RawLimits.Count > 0 ? Wording.ReadWith(row.Source, row.Account.ReadFrom) : "";
        (row.Age, row.AsOf) = (Age(row), AsOf(row));
    }

    /// The name of a limit inside a sentence.
    private static string Inside(string limit) => Wording.LimitWithin(limit);

    private static void Pause(AccountRow row)
    {
        Forget(row);
        row.UsageNote = Phrase.Of("Usage checks are off for this account.");
    }

    private static void Forget(AccountRow row)
    {
        if (row.Who is not null || row.ReadAs is not null) row.LastOf = new(row.Who, row.ReadAs, row.Source);
        (row.RawLimits, row.Chosen, row.Limits, row.SavedResets, row.SavedCount) = ([], [], [], null, null);
        (row.Spending, row.Stopped, row.Allowance, row.SharesWith, row.Who, row.WhosePast, row.Source, row.NoShortLimit) = (null, null, null, null, null, null, null, false);
        (row.Plan, row.Outlook, row.Soon, row.ReadWith, row.Age, row.UsageFailed, row.Restored) = ("", "", "", "", "", false, false);
        (row.AtWork, row.IsOutdated, row.ReadAs, row.ProblemWords, row.OverOf, row.Over) = (false, false, null, Nothing, null, null);
        (row.Joined, row.Newest, row.Written, row.Seen) = ([], row, null, []);
    }

    /// What the marks of an account begin with. The two sign-ins can be different people, and the app's can change its organisation, so what was told about one says nothing about another.
    private static (string? Shared, string Account) MarksOf(AccountRow row)
    {
        var shared = row.Shares is { } whose ? $"{Providers.Key(row.Account.Provider)}|{ReadGate.CodeOf(whose)}" : null;
        return (shared, shared ?? Key(row.Account) + (row.Source == LimitSource.Command ? "|" + row.Source : row.Source == LimitSource.App && row.Who is { } who ? "|" + who : ""));
    }

    private void Warn(AccountRow row)
    {
        // They were read just now, but Grok can have written them down long ago.
        if (!row.ReadingIsCurrent || row.LastSuccess is not { } read) return;
        var (known, moved) = (Settings.Alerted.Count, false);
        // One account runs low once, however many entries it has, so they remember together what was told.
        var (shared, account) = MarksOf(row);
        // Each entry used to have marks of its own. All move at once, or a later one would bring back what is over.
        var entries = shared is null ? [] : Same(row).Prepend(row).Select(r => Key(r.Account)).ToList();
        foreach (var mark in entries.SelectMany(e => Settings.Alerted.Keys.Where(k => k.StartsWith(e + "|", StringComparison.Ordinal)).Select(k => k[e.Length..])).Distinct().ToList())
        {
            var had = entries.Select(e => (Told: Settings.Alerted.Remove(e + mark, out var resets), Resets: resets)).ToList();
            moved = true;
            // After its reset, one that some entry lacks may be over: that one can have told so while the other's checks were off.
            if (had.All(h => h.Told) || had.Any(h => h.Told && !(h.Resets <= now()))) Settings.Alerted.TryAdd(shared + mark, had.Max(h => h.Resets));
        }
        moved |= LowUsage.Clean(Settings, now());
        var link = LinkTo(row.LevelsAt ?? row);
        // Only what it has read itself, as the others are told about by themselves.
        var due = OwnChosen(row).Select(l => (l.Limit, l.Label, Alert: LowUsage.Check(Settings, account, l.Limit, read, Levels.Of(Levels.Holds(Settings, link, Levels.IsLong(l.Limit))), IsStillStopped(row, account, l.Limit, read)))).ToList();
        var expires = LowUsage.Expires(Settings, account, row.SavedResets, now());
        TellAbout(row, due, expires, moved || known != Settings.Alerted.Count);
    }

    private bool counting;
    private DateTimeOffset? lastCounted;

    /// Counts new chats when the person wants to know that the budget is reached, and says so. Called every minute; counts once an hour, until it has said so.
    /// Reads only files on this PC, never a limit.
    public async Task WatchBudgetAsync()
    {
        if (counting || !ShowsList || lastCounted is { } last && (now() - last).Duration() < CountsEvery) return;
        counting = true;
        var cancel = quitting.Token;
        bool IsDue(TokenChoices choices) => choices is { Off: false, TellBudget: true, Budget: { } budget } && Budget.Compares(choices) && Settings.BudgetTold != Budget.Mark(budget, now().LocalDateTime);
        // The default account can't be removed, though its row goes when its app is missing, as during an update.
        bool IsListed(Account account) => account.IsPlace ? HasPlace(account) : account.IsDefault || AllRows.Any(r => r.Account.Provider == account.Provider && r.Account.DataDir == account.DataDir);
        try
        {
            var before = await Task.Run(backend.LoadTokenChoices, cancel);
            if (!IsDue(before)) return;
            lastCounted = now();
            var accounts = Counted.ToList();
            accounts.AddRange(await Task.Run(() => TokenPlaces.Accounts(before, accounts), cancel));
            var (counts, missing) = (new List<TokenCount>(), false);
            foreach (var account in accounts)
            {
                if (!IsListed(account)) continue;
                missing |= await Task.Run(() => TokenPlaces.IsGone(account), cancel);
                try { if (await backend.CountWhileListedAsync(account, () => IsListed(account), again: false, new Progress<double>(), cancel) is { } count) counts.Add(count); }
                catch (Exception e) when (TokenCounting.IsUnreadable(e)) { missing = true; }
            }
            // The first count can take minutes, and the budget may have been changed meanwhile.
            var time = now().LocalDateTime;
            var (choices, state) = await Task.Run(() =>
            {
                var choices = backend.LoadTokenChoices();
                return (choices, Budget.Of(counts, missing, time, new(choices)));
            }, cancel);
            if (state is not { Reached: true } || !IsDue(choices)) return;
            Settings.BudgetTold = Budget.Mark(choices.Budget!, time);
            SaveSettings();
            Tell(NoticeKind.Budget, Phrase.Of("Token budget reached"), Phrase.Of($"{Wording.Capital(state.Amounts)} this month, estimated at API prices. This is not a bill."), keep: true, Place.Usage);
        }
        // Usage and cost says what is wrong with a file, and the next look tries again.
        catch (Exception e) when (e is OperationCanceledException || TokenCounting.IsUnreadable(e)) { }
        finally { counting = false; }
    }

    /// Whether the person still wants the folder counted. If that can't be read they do, or its counts would be forgotten.
    private bool HasPlace(Account account)
    {
        try { return backend.LoadTokenChoices().Places.Any(p => p.Provider == account.Provider && Files.Same(p.Folder, account.HomeDir!)); }
        catch (Exception e) when (TokenCounting.IsUnreadable(e)) { return true; }
    }

    public Task OpenAsync(AccountRow row) => OpenAsync(row, null);

    private async Task OpenAsync(AccountRow row, Func<string>? said)
    {
        if (row.Busy) return;
        // It says beside the account how that went.
        if (row.IsInTerminal) { await OpenTerminalAsync(row); return; }
        row.Busy = true;
        try
        {
            RefuseWhileErasing(row.Account);
            if (await Task.Run(() => backend.OpenQuestion(row.Account)) is { } question && !ConfirmOpen(question)) return;
            if (await Task.Run(() => backend.Warning(row.Account)) is { } warning && (said is not null || warned.Add(row)))
                Say(() => $"{said?.Invoke()} {warning}".TrimStart());
            if (row.IsOpen != true) ClaudeUpdates.OpensByHand(row.Account);
            await LaunchAsync(row.Account);
            Log(new(LogEvent.Opened, row.Account));
        }
        catch (Exception e) { Say(() => Problem.Describe(e, Phrase.Of($"{row.FullName} couldn’t be opened.")), true); }
        finally { row.Busy = false; }
        await PollAsync();
    }

    /// Closes the account for good. An app that only hides its window is stopped, so ask the person first.
    public async Task CloseAsync(AccountRow row)
    {
        if (row.Busy) return;
        var (result, problem) = await EndAsync(row);
        if (problem is not null) Say(() => Problem.Describe(problem, Phrase.Of($"{row.FullName} couldn’t be closed.")), true);
        else if (result == CloseResult.StillOpen) Say(() => Phrase.Of($"“{row.Name}” is still open. It may be asking you something: check its window. To stop it anyway, choose Quit in its menu."), true);
        await PollAsync();
    }

    public async Task QuitAsync(AccountRow row)
    {
        if (row.Busy) return;
        // It can have been removed while the person was asked, and another one can use its folder now.
        if (!AllRows.Contains(row)) { Say(() => Phrase.Of($"{row.FullName} isn’t in the list any more, so nothing was done."), true); return; }
        (row.Closes, row.Busy) = (true, true);
        ClaudeUpdates.Closes(row.Account);
        try
        {
            await Task.Run(() => backend.Quit(row.Account));
            Log(new(LogEvent.Closed, row.Account));
            Say("");
        }
        catch (Exception e) { ClaudeUpdates.StaysOpen(row.Account); Say(() => Problem.Describe(e, Phrase.Of($"{row.FullName} couldn’t be stopped.")), true); }
        finally { (row.Closes, row.Busy) = (false, false); }
        await PollAsync();
    }

    /// Adds an account and opens it for signing in. Returns what is wrong, or null.
    public async Task<string?> AddAsync(Provider provider, string name)
    {
        var (added, problem) = await AddOnlyAsync(provider, name);
        if (added is not { } row) return problem;
        var account = row.Account;
        if (row.IsInTerminal) Say(() => Phrase.Of($"Added “{HiddenNames.Name(account)}”. Choose “Sign in” in its menu next."));
        else if (row.Installed)
        {
            string said() => $"{Phrase.Of($"Added “{HiddenNames.Name(account)}”. Sign in once in the {Providers.Label(provider)} window that opens.")} {SignIn.Caution(provider)}".TrimEnd();
            Say(said);
            _ = OpenAsync(row, said);
        }
        else Say(() => Phrase.Of($"Added “{HiddenNames.Name(account)}”. {Providers.Label(provider)} for Windows isn’t installed, so for now only a terminal can use it."));
        return null;
    }

    /// Adds an account and leaves it closed. Neither a row nor a problem means that the list couldn't be read.
    public async Task<(AccountRow? Row, string? Problem)> AddOnlyAsync(Provider provider, string name)
    {
        Account account;
        try { account = await Task.Run(() => backend.Add(provider, name)); }
        catch (Exception e) { return (null, Problem.Describe(e, Phrase.Of("The account couldn’t be added."))); }
        Log(new(LogEvent.Added, account));
        // It would seem lost in a hidden app.
        Show(provider, true);
        await LoadAsync();
        var row = Rows.FirstOrDefault(r => r.Account.DataDir == account.DataDir);
        if (row is not null) _ = ReadUsageAsync(row);
        return (row, null);
    }

    /// Accounts that can be saved in a file, in their order.
    public IReadOnlyList<AccountRow> Exportable => AllRows.Where(r => AccountFile.CanSave(r.Account)).ToList();

    /// Saves accounts in a file. Says what came of it, with the names as they are when it is asked.
    public async Task<Func<string>> ExportAccountsAsync(string file, IReadOnlyList<AccountRow> rows, string? password)
    {
        SavedAccounts saved;
        try
        {
            saved = await Task.Run(() => backend.ExportAccounts(file, rows.Select(r => r.Account).ToList(), password));
        }
        catch (Exception e) { return () => Problem.Describe(e, Phrase.Of("The accounts couldn’t be exported.")); }
        await LoadAsync();
        // Says beside each that its checks are off now.
        foreach (var row in rows.Where(r => r.Account.Paused)) _ = ReadUsageAsync(row);
        return () => Phrase.Count(saved.Count, $"Saved 1 account in {HiddenNames.Folder(Path.GetFileName(file))}.", $"Saved {Wording.Plain(saved.Count):count} accounts in {HiddenNames.Folder(Path.GetFileName(file))}.")
            + string.Concat(saved.Without.Select(w => " " + WentWithout(HiddenNames.Name(w.Account), HiddenNames.Said(w.Why, ""))))
            + (password is null ? "" : saved.Logins.Count == 0 ? saved.Without.Count > 0 ? "" : " " + Phrase.Of("None of them has a login of ChatGPT to take along.")
                : " " + Phrase.Of($"The login of {Listed(saved.Logins.Select(HiddenNames.Name).ToList())} is in it.") + " " + (saved.Logins.Count == 1 ? Phrase.Of("Import it on the other PC, and don’t use that account here any more.") : Phrase.Of("Import it on the other PC, and don’t use those accounts here any more.")));
    }
    private static string WentWithout(string name, string why) => why.Length == 0 ? Phrase.Of($"“{name}” went without its login.") : $"{Phrase.Of($"“{name}” went without its login:")} {why}";

    internal static string Listed(IReadOnlyList<string> names) => names.Count == 1 ? $"“{names[0]}”" : Phrase.Of($"{string.Join(Phrase.Comma, names.SkipLast(1).Select(n => $"“{n}”"))} and “{names[^1]}”");

    /// What is in a file with accounts, or why it can't be read.
    public async Task<(IReadOnlyList<AccountOffer> Offers, string Problem, bool NeedsPassword)> LookAtAccountsAsync(string file, string? password)
    {
        try { return (await Task.Run(() => backend.LookAtAccounts(file, password)), "", false); }
        catch (PasswordNeeded) { return ([], "", true); }
        catch (Exception e) { return ([], Problem.Describe(e, Phrase.Of("The file couldn’t be read.")), false); }
    }

    /// Imports accounts of a file, all or none. Says what came of it, with the names as they are when it is asked. Left are those not chosen whose login is in the file too.
    public async Task<(bool Done, Func<string> Answer)> ImportAccountsAsync(IReadOnlyList<AccountOffer> offers, bool onlyHere, IReadOnlyList<string>? left = null)
    {
        IReadOnlyList<Account> added;
        try { added = await Task.Run(() => backend.ImportAccounts(offers, onlyHere)); }
        catch (Exception e) { return (false, () => Problem.Describe(e, Phrase.Of("The accounts couldn’t be imported."))); }
        // They would seem lost in a hidden app.
        foreach (var app in added.Select(a => a.Provider).Distinct()) Show(app, true);
        await LoadAsync();
        foreach (var row in Rows.Where(r => added.Any(a => a.DataDir == r.Account.DataDir)).ToList()) _ = ReadUsageAsync(row);
        // They come back in the order of the offers.
        var toSignIn = added.Where((_, i) => !offers[i].HasLogin).ToList();
        static string Names(IEnumerable<Account> its) => Listed(its.Select(HiddenNames.Name).ToList());
        return (true, () => Phrase.Of($"Imported {Names(added)}.")
            + (toSignIn.Count == 0 ? "" : " " + Phrase.Of($"Open {Names(toSignIn)} and sign in once."))
            // Those have no other name than the one in the file.
            + (left is { Count: > 0 } ? " " + (HiddenNames.Hides ? Phrase.Count(left.Count, $"Keep the file: it still has the login of 1 account, which you didn’t import.", $"Keep the file: it still has the login of {Wording.Plain(left.Count):count} accounts, which you didn’t import.")
                    : Phrase.Of($"Keep the file: it still has the login of {Listed(left)}, which you didn’t import."))
                : offers.All(o => !o.HasLogin) ? "" : " " + Phrase.Of("Now delete the file: it still holds the login, also in the Recycle Bin and in backups.")));
    }

    public Task<IReadOnlyList<CommandCopy>> FindCommandsAsync(Provider app) => Task.Run(() => backend.FindCommands(app));
    private readonly Dictionary<Provider, (CommandCopy Copy, Task<string> Ended)> commandUpdates = [];
    /// The update that still runs in a terminal. The window it was started from may be closed by now.
    public (CommandCopy Copy, Task<string> Ended)? CommandUpdate(Provider app) => commandUpdates.TryGetValue(app, out var its) && !its.Ended.IsCompleted ? its : null;
    /// Ends when the person closes the terminal. Hands back why it didn't open, or "".
    public Task<string> UpdateCommandAsync(CommandCopy copy)
    {
        // Two at once could get in each other's way.
        if (CommandUpdate(copy.App) is { } running) return running.Ended;
        var ended = RunCommandUpdateAsync(copy);
        commandUpdates[copy.App] = (copy, ended);
        return ended;
    }
    private async Task<string> RunCommandUpdateAsync(CommandCopy copy)
    {
        try { await Task.Run(() => backend.UpdateCommandAsync(copy)); return ""; }
        catch (Exception e) { return Problem.Describe(e, Phrase.Of("The terminal couldn’t be opened.")); }
    }

    public Task<IReadOnlyList<string>> FindSignInsAsync() => Task.Run(backend.FindSignIns);

    /// Lists another tool's folder, to show the limits of the sign-in in it. Gives the account, or why not.
    public async Task<(Account? Added, string Problem)> WatchAsync(string folder)
    {
        Account account;
        try { account = await Task.Run(() => backend.Watch(folder)); }
        catch (Exception e) { return (null, Problem.Describe(e, Phrase.Of("The folder couldn’t be added."))); }
        Show(account.Provider, true);
        await LoadAsync();
        if (Rows.FirstOrDefault(r => r.Account.DataDir == account.DataDir) is { } row) _ = ReadUsageAsync(row);
        return (account, "");
    }

    public async Task<string?> RenameAsync(AccountRow row, string name)
    {
        try { row.Account = await Task.Run(() => backend.Rename(row.Account, name)); }
        catch (Exception e) { return Problem.Describe(e, Phrase.Of("The account couldn’t be renamed.")); }
        Log(new(LogEvent.Renamed, row.Account));
        edits++;
        // Other entries may name it.
        ShowUsage();
        Say(() => Phrase.Of($"Renamed to “{row.Name}”.") + (row.CanOpen ? " " + Phrase.Of("Desktop shortcuts made before this still use the old name.") : ""));
        return null;
    }

    /// What is on the square of an account. "" takes the person's own away, and null leaves what is saved, which can be more than was read.
    public async Task<string?> MarkAsync(AccountRow row, string? initials, string? colour) => (await TryMarkAsync(row, initials, colour))?.Invoke();

    /// These say what is wrong in words that are asked for when they are shown, as names can be hidden by then.
    private async Task<Func<string>?> TryMarkAsync(AccountRow row, string? initials, string? colour)
    {
        if (initials is null && colour is null) return null;
        try { row.Account = await Task.Run(() => backend.Mark(row.Account, initials, colour)); }
        catch (Exception e) { return () => Problem.Describe(e, Phrase.Of("The initials and the colour couldn’t be saved.")); }
        edits++;
        // The small window and the icons by the clock have it too.
        ShowUsage();
        return null;
    }

    /// <param name="told">Gets the account whose note the answer tells of, when someone else changed it meanwhile.</param>
    public async Task<string?> DescribeAsync(AccountRow row, string? group, string note, bool paused, string? readFrom, IReadOnlyList<string>? more = null, Account? shown = null, Action<Account>? told = null) =>
        (await TryDescribeAsync(row, group, note, paused, readFrom, more, shown, told))?.Invoke();

    private async Task<Func<string>?> TryDescribeAsync(AccountRow row, string? group, string note, bool paused, string? readFrom, IReadOnlyList<string>? more = null, Account? shown = null, Action<Account>? told = null)
    {
        var (wasPaused, wasFrom) = (row.Account.Paused, row.Account.ReadFrom);
        try { row.Account = await Task.Run(() => backend.Describe(shown is null ? row.Account : shown with { Name = row.Account.Name }, group, note, paused, readFrom, more)); }
        catch (ChangedMeanwhileException e) { row.Account = e.Now; edits++; told?.Invoke(e.Now); return () => e.Message; }
        catch (Exception e) { return () => Problem.Describe(e, Phrase.Of("The details couldn’t be saved.")); }
        edits++;
        Arrange();
        var choseAnother = LimitSource.Known(row.Account.ReadFrom) != LimitSource.Known(wasFrom);
        if (paused == wasPaused && !choseAnother) return null;
        if (choseAnother)
        {
            // The two sign-ins can be different people. When it may be read again stays as it was.
            Forget(row);
            row.LastSuccess = null;
            // The others go back to their own.
            Arrange();
            SaveFigures();
        }
        // It says that checks are off, which is over, or is about the other sign-in.
        if (!paused) row.UsageNote = "";
        _ = ReadUsageAsync(row);
        return null;
    }

    /// <param name="says">False when whoever removes several says it for all of them.</param>
    public async Task<string?> RemoveAsync(AccountRow row, bool deleteFiles, bool says = true) => (await TryRemoveAsync(row, deleteFiles, says))?.Invoke();

    private async Task<Func<string>?> TryRemoveAsync(AccountRow row, bool deleteFiles, bool says)
    {
        if (row.Busy) return () => Phrase.Of($"“{row.Name}” is being opened or closed. Try again in a moment.");
        // Until it is gone from the list, or an account that comes back after an update could open while its files are deleted.
        row.Busy = true;
        try { return await RemoveNowAsync(row, deleteFiles, says); }
        finally { row.Busy = false; }
    }

    private async Task<Func<string>?> RemoveNowAsync(AccountRow row, bool deleteFiles, bool says)
    {
        try { await Task.Run(() => backend.Remove(row.Account, deleteFiles)); }
        catch (Exception e) { return () => Problem.Describe(e, Phrase.Of("The account couldn’t be removed.")); }
        Log(new(LogEvent.Removed, row.Account));
        // The plan may still be paid, so what the person typed stays. A link left behind fits no account, so nothing is said when this fails.
        if (Subscriptions.Any(s => s.Account == LinkTo(row)))
            await WithSubscriptionsAsync(list => list.Select(s => s.Account == LinkTo(row) ? s with { Account = null } : s).ToList());
        await LoadAsync();
        SaveFigures();
        if (says) Say(() => row.Account.LimitsOnly || row.Account.IsPersonsFolder ? Phrase.Of($"Removed “{row.Name}” from the list. Its folder stays as it is.") : deleteFiles && row.Account.Imported ? Phrase.Of($"Removed “{row.Name}” and deleted what OmniGraft made for it. The files of Claude Graft are still there.") : deleteFiles ? Phrase.Of($"Removed “{row.Name}” and deleted its files.") : Phrase.Of($"Removed “{row.Name}” from the list. Its files are still there."));
        return null;
    }

    /// Accounts to import whose saved login can come along.
    public IReadOnlyList<string> SavedLogins => imports.Where(i => i.Login is not null).Select(i => i.Name).ToList();

    public async Task ImportAsync(bool withLogins = false)
    {
        var added = new List<string>();
        var folders = new List<string?>();
        try
        {
            var (shown, signIn, problems) = (new List<Account>(), new List<Account>(), new List<Func<string>>());
            foreach (var offer in imports)
            {
                var name = ClaudeGraft.AccountName(offer.Name,
                    AllRows.Where(r => r.Account.Provider == offer.Provider).Select(r => r.Account.Name).Concat(added));
                var account = await Task.Run(() => backend.Import(name, offer));
                folders.Add(account.DataDir);
                HiddenNames.Learn(this, [account]);
                added.Add(name);
                shown.Add(account);
                if (offer.DataDir is not null) continue;
                if (withLogins && offer.Login is not null)
                {
                    try { await Task.Run(() => backend.BringLogin(account, offer)); continue; }
                    catch (Exception e) { problems.Add(() => Problem.Describe(e, Phrase.Of($"The login for “{HiddenNames.Name(account)}” couldn’t be brought."))); }
                }
                signIn.Add(account);
            }
            Say(() => Phrase.Of($"Imported {string.Join(Phrase.Comma, shown.Select(HiddenNames.Name))}. The other tools keep their own accounts.")
                + (signIn.Count == 0 ? "" : " " + Phrase.Of($"Open {Wording.And(signIn.Select(HiddenNames.Name))} and sign in once."))
                + string.Concat(problems.Select(p => p()).Distinct().Select(p => " " + p)), problems.Count > 0);
        }
        catch (Exception e) { Say(Problem.Describe(e, Phrase.Of("The accounts couldn’t be imported.")), true); }
        await LoadAsync();
        // Not a refresh, which does nothing while another is running.
        await Task.WhenAll([PollAsync(), .. Rows.Where(r => folders.Contains(r.Account.DataDir)).ToList().Select(r => ReadUsageAsync(r))]);
    }

    public bool HasBrowser(AccountRow row) => backend.HasBrowser(row.Account);

    public bool HasWebSignIn(AccountRow row) => backend.HasWebSignIn(row.Account);

    /// Returns what is wrong, or nothing. What was opened is said beside the account.
    public async Task<string?> OpenBrowserAsync(AccountRow row)
    {
        try
        {
            RefuseWhileErasing(row.Account);
            var browser = await Task.Run(() => backend.OpenBrowser(row.Account));
            if (row.Asked != Asking)
            {
                row.SayOpened(() => Phrase.Of($"Opened {OwnBrowser.Site(row.Account.Provider).Name} in {browser}."));
                row.OpenedAt = now();
            }
            return null;
        }
        catch (Exception e) { return Problem.Describe(e, Phrase.Of("The browser couldn’t be opened.")); }
    }

    public async Task DoAsync(Action<IBackend> action, Func<string>? done, string fallback)
    {
        try
        {
            await Task.Run(() => action(backend));
            if (done is not null) Say(done);
        }
        catch (Exception e) { Say(Problem.Describe(e, fallback), true); }
    }
}
