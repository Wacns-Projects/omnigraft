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
    private static readonly TimeSpan CountsEvery = TimeSpan.FromHours(1), CountsHoursEvery = TimeSpan.FromMinutes(15);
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
    private readonly SaveQueue saves = new();
    private readonly LimitMemory memory;
    private readonly BackPicture picture;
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
        Lock = new(backend);
        memory = new(backend, saves, this.now);
        picture = new(backend);
        Sound = new(Settings, Choose);
        Terminal = new(backend);
        OldChats = new(backend, Settings, () => ShowConversations && ShowsList, () => Counted, Choose, this.now, quitting.Token);
        // When everything here may have changed, so may what they show.
        PropertyChanged += (_, e) => { if (e.PropertyName is "") { Sound.Again(); Terminal.Again(); OldChats.Again(); } };
        Subscriptions = new(backend);
        Subscriptions.Changed += ShowSubscriptions;
        Sync = MadeSync();
        UsageKey = new(Settings, SaveSettings);
        ClaudeInstaller = new(backend, this, quitting.Token);
        AppUpdates Follower(Provider app) => new(app, backend, this.now, () => Settings.ReopenAfterUpdate, a => AllRows.FirstOrDefault(r => AppUpdate.IsSame(r.Account, a)), quitting.Token) { Confirms = question => ConfirmOpen(question), IsHeldBack = () => backup?.HoldsChecks == true };
        (ClaudeLinks, ChatGptLinks, AntigravityLinks, ClaudeCodeLinks) = (new(this, backend, LinkApp.Claude), new(this, backend, LinkApp.ChatGpt), new(this, backend, LinkApp.Antigravity), new(this, backend, LinkApp.ClaudeCode));
        Followers = [Follower(Provider.Claude), Follower(Provider.ChatGpt), Follower(Provider.Antigravity)];
        foreach (var its in Followers) its.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AppUpdates.Text)) PlaceUpdates(); };
        Groups = new(Enum.GetValues<Provider>().Select(p => new AppGroup(p) { Updates = FollowerOf(p), Installer = p == Provider.Claude ? ClaudeInstaller : null }));
        Awake = new(backend, () => Counted, this.now, on => { if (on == Settings.AwakeForAgents) return; Settings.AwakeForAgents = on; SaveSettings(); }, quitting.Token);
        Dictation = new(Settings.Dictation, SaveSettings) { IsForAnother = TakesDictationKey, WhyOffline = () => WhyOffline, HasIcon = () => ShowsTrayIcon, Now = this.now, MayKeep = () => backup?.IsErasing != true, MayTrim = () => !Settings.AreNotOwn };
        StartKeys();
        Asks = new(backend, () => Counted, () => ShowConversations, this.now, quitting.Token) { LowOf = LowOf };
        AgentAlerts = new(backend, () => Counted, () => AgentWishes, quitting.Token) { IsAsking = Asks.IsAsking, MayAsk = Asks.MayAsk, WithAsked = Asks.WithAsked, Now = this.now, IsMuted = a => Mutes(a.Home.Provider), IsQuiet = () => Quiet.IsOn, UnseenBefore = Settings.Finished };
        AgentAlerts.OnScreenChanged += () => { Changed(nameof(OnScreen)); Changed(nameof(OnScreenText)); };
        Faults = new(backend, Groups, () => Settings.ShowFaults && !IsOffline, this.now, quitting.Token);
        Storage = new(backend, () => Counted, this.now, quitting.Token) { Found = left => HiddenNames.LearnRemoved(this, left), Returned = LoadAsync };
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
    public Locking Lock { get; }
    public DateTimeOffset Now => now();
    /// For a window of its own. It stops counting when that closes, or when OmniGraft quits.
    public TokensModel Tokens() => Watched(new TokensModel(backend, () => Counted, now, quitting.Token, Windows, () => (Subscriptions.All, Subscriptions.Problem)) { Story = StoryAsync }, its => its.MonthBudget.HasTyped || its.Hours.HasTyped);
    /// The same for the list of conversations.
    public ChatsModel Chats() => Watched(new ChatsModel(backend, () => Counted, now, quitting.Token)
    {
        Group = Settings.GroupChats,
        Grouped = by => { Settings.GroupChats = by; SaveSettings(); },
    }, its => its.IsAtWork);
    /// Its dialog can be closed while a program that was left running is being stopped, or sessions are being opened.
    public AgentsModel Agents() => Watched(new AgentsModel(backend, () => Counted, now, quitting.Token) { InTerminal = GoToTerminal, Stopped = Stopped(), Awake = Awake, WarningOf = key => AgentAlerts.WarningOf(key), Messages = messages, WithAsked = Asks.WithAsked, WhyNotSay = backend is DemoBackend demo ? demo.WhyNotSay : Asks.WhyNotSay, Say = async (agent, text) => backend is DemoBackend ? await backend.SendMessageAsync(agent, text) : await Asks.SayAsync(agent, text) }, its => its.Left.IsBusy || its.Stopped.IsBusy);
    private readonly AgentMessages messages = new();
    public Awake Awake { get; }
    public NoticeSound Sound { get; }
    public UsualTerminal Terminal { get; }
    public OldChats OldChats { get; }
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
    /// Of each app that closes all its accounts for an update.
    public IReadOnlyList<AppUpdates> Followers { get; }
    public AppUpdates? FollowerOf(Provider app) => Followers.FirstOrDefault(f => f.App == app);
    public AppUpdates ClaudeUpdates => Followers[0];
    public ClaudeInstaller ClaudeInstaller { get; }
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
        if (GoToTerminal(agent)) return true;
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
        new("", Phrase.Of("The OmniGraft logo")), new(Settings.LowestLimit, Phrase.Of("The account with the least left")), new(Settings.InFront, Phrase.Of("The account in front")),
        .. Rows.Where(r => r.HasReadableLimits || Key(r.Account) == Settings.TrayShows).Select(r => new Choice<string>(Key(r.Account), r.FullName)),
        new(Settings.SeveralAccounts, Phrase.Of("Several accounts, an icon each")),
        // Removed, or its app isn't installed just now. Without an entry the box would be blank.
        .. Settings.TrayShows is not ("" or Settings.LowestLimit or Settings.SeveralAccounts or Settings.InFront) and var key && Rows.All(r => Key(r.Account) != key)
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
        foreach (var its in Followers) its.ForgetOldAnswer();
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
            if (group.Provider == Provider.Claude) ShowSignIns(group.Rows);
            Listing.Pair(group.Rows, Settings);
            LookAtPeople(group.Rows);
            group.Together = Listing.Together(group.Rows, Settings);
            group.Arrange(!LeavesOut, Settings.Sort);
        }
        ShowStrip();
        ArrangePanel();
        Changed(nameof(CanSort));
        Changed(nameof(ImportCard));
        Changed(nameof(HidesEverything));
        PlaceUpdates();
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
    public void Quit() { ownTerminals?.End(); if (Settings.HasUnsaved) SaveSettings(); else if (backup?.IsAtWork != true) Sync.Made(); quitting.Cancel(); saves.Done.Wait(SavesAtMost); }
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
        LookAtLinks();
        await Subscriptions.LoadAsync();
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

    private bool StopsClaude()
    {
        try { return backend.ClaudeStop() == ClaudeStopState.Stopped; }
        catch (GraftException) { return false; }
    }

    private async Task<bool> TryPollAsync()
    {
        if (polling || !ShowsList) return false;
        polling = true;
        try
        {
            var rows = AllRows.ToList();
            var accounts = rows.Select(r => r.Account).ToList();
            var (claude, stops) = await Task.Run(() => (backend.ClaudeVersions(), StopsClaude()));
            var its = Groups.First(g => g.Provider == Provider.Claude);
            (its.Version, its.VersionTip) = Wording.Version(claude) is { Length: > 0 } version && stops
                ? ($"{version} {Phrase.Of("Its own updates are turned off here.")}", UpdateClaudeQuietly ? Phrase.Of("OmniGraft looks for a newer version every 6 hours, and installs it while nothing of Claude is at work.") : Phrase.Of("Security fixes wait too. Turn its updates on again under Settings > Accounts and files. OmniGraft doesn’t ask any server for new versions of it."))
                : (Wording.Version(claude), Phrase.Of("Claude looks for new versions by itself while it is open. OmniGraft doesn’t ask any server for them."));
            await ClaudeInstaller.LookAsync();
            var looks = Followers.Select(f => (Of: f, Look: f.BeginLook())).ToList();
            // Not while names are hidden.
            var names = Settings.NameWindows && !HiddenNames.Hides;
            var open = await Task.Run(() => { backend.NameWindows(names); return backend.OpenAccounts(accounts); });
            foreach (var (follower, look) in looks) follower.See(open, look);
            foreach (var row in rows.Where(r => !r.Busy))
            {
                var found = open.FirstOrDefault(o => o.Account.Provider == row.Account.Provider && o.Account.DataDir == row.Account.DataDir);
                row.IsHidden = found?.Hidden == true;
                row.IsOpen = found is not null;
                row.Old = found?.Old;
                row.NeedsText = found?.Use is { } use ? Phrase.Of($"The app and what it started: {Wording.Needs(use)}") : "";
            }
            NoteOpen();
            BringClosed();
            foreach (var group in Groups) group.OldChanged();
            if (filter == Filter.Open || Settings.Sort == SortBy.OpenFirst) Arrange();
            else foreach (var group in Groups) LookAtPeople(group.Rows);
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

    private IReadOnlyList<int> followed = [];

    /// While nobody looks at the list, it is asked for seldom. An account that opens then has to be known before an update can close it,
    /// and one without a window isn't noticed otherwise. The warning before an update needs it too. Called every minute.
    public async Task NoticeOpenAsync()
    {
        if (!ShowsList) return;
        try
        {
            var there = await Task.Run(() => Followers.SelectMany(f => backend.AppProcesses(f.App)).ToList());
            // One that failed is tried again a minute later.
            if (!there.SequenceEqual(followed) && await TryPollAsync()) followed = there;
        }
        // The next look is a minute away.
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }

    private static string? WhoIs(AccountRow row) => row.SignIn is { } signIn ? Figures.WhoIs(row.Account, signIn) : null;

    /// A free plan isn't paid, whatever an old sign-in says, and it still is one while its checks are off.
    private void ShowPaid(AccountRow row) =>
        row.Paid = row is { FreeFor: { } who, SignIn: { } signIn } && (Figures.AreOf(row.Account, signIn, who) == true || who == "" && WhoIs(row) is null) ? "" : Wording.Paid(row.SignIn?.Paid, now());

    public SubscriptionList Subscriptions { get; }
    private void ShowSubscriptions()
    {
        foreach (var row in AllRows) ShowSubscribed(row);
        UsageShown?.Invoke();
    }
    public DateOnly Today => DateOnly.FromDateTime(now().DateTime);

    /// The account a subscription is for, or "" when it is for none of those listed.
    public string AccountOf(Subscription subscription) => Payable.FirstOrDefault(a => a.Link == subscription.Account).Name ?? "";
    public static AccountLink LinkTo(AccountRow row) => LinkTo(row.Account);
    public static AccountLink LinkTo(Account account) => new(Key(account), account.Created);

    /// One that has ended is left out, as the sign-in may say that the plan is still paid.
    private void ShowSubscribed(AccountRow row) => row.Subscribed = string.Join("\n", Subscriptions.All.Where(s => s.Account == LinkTo(row) && !s.HasEnded(Today))
        .OrderBy(s => s.NextFrom(Today)).Select(s => SubscriptionText.OnRow(s, Today)));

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

    /// Counts new chats when the person wants to know that the budget is reached or the hours are used up, and says so. Called every minute; counts once an hour, until it has said so, and more often for hours.
    /// Reads only files on this PC, never a limit.
    public async Task WatchBudgetAsync()
    {
        if (counting || !ShowsList || lastCounted is { } last && (now() - last).Duration() < CountsHoursEvery) return;
        counting = true;
        var cancel = quitting.Token;
        bool IsDue(TokenChoices choices) => choices is { Off: false, TellBudget: true, Budget: { } budget } && Budget.Compares(choices) && Settings.BudgetTold != Budget.Mark(budget, now().LocalDateTime);
        IReadOnlyList<(string Mark, double Hours, bool IsDay)> HoursDue(TokenChoices choices) => choices is { Off: false, Hours: { } hours } ? [.. HoursMarks(hours, now().LocalDateTime).Where(h => !Settings.HoursTold.Split(' ').Contains(h.Mark))] : [];
        // The default account can't be removed, though its row goes when its app is missing, as during an update.
        bool IsListed(Account account) => account.IsPlace ? HasPlace(account) : account.IsDefault || AllRows.Any(r => r.Account.Provider == account.Provider && r.Account.DataDir == account.DataDir);
        try
        {
            var before = await Task.Run(backend.LoadTokenChoices, cancel);
            if (HoursDue(before).Count == 0 && (!IsDue(before) || lastCounted is { } earlier && (now() - earlier).Duration() < CountsEvery)) return;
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
            var (choices, state, used) = await Task.Run(() =>
            {
                var choices = backend.LoadTokenChoices();
                return (choices, Budget.Of(counts, missing, time, new(choices)), HoursUsed.Of(counts.SelectMany(c => c.Uses).Select(u => u.At), time, Wording.Dates.FirstDayOfWeek));
            }, cancel);
            TellHours([.. HoursDue(choices).Where(h => (h.IsDay ? used.Day : used.Week).TotalHours >= h.Hours)], choices.Hours, time);
            if (state is not { Reached: true } || !IsDue(choices)) return;
            Settings.BudgetTold = Budget.Mark(choices.Budget!, time);
            SaveSettings();
            Tell(NoticeKind.Budget, Phrase.Of("Token budget reached"), Phrase.Of($"{Wording.Capital(state.Amounts)} this month, estimated at API prices. This is not a bill."), keep: true, Place.Usage);
        }
        // Usage and cost says what is wrong with a file, and the next look tries again.
        catch (Exception e) when (e is OperationCanceledException || TokenCounting.IsUnreadable(e)) { }
        finally { counting = false; }
    }

    private static IEnumerable<(string Mark, double Hours, bool IsDay)> HoursMarks(OwnHours hours, DateTime time)
    {
        static string On(DateTime day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        if (hours.Day is { } day) yield return (FormattableString.Invariant($"day:{On(time)}:{day}"), day, true);
        if (hours.Week is { } week) yield return (FormattableString.Invariant($"week:{On(HoursUsed.FirstOfWeek(time, Wording.Dates.FirstDayOfWeek))}:{week}"), week, false);
    }

    private void TellHours(IReadOnlyList<(string Mark, double Hours, bool IsDay)> over, OwnHours? set, DateTime time)
    {
        if (over.Count == 0 || set is null) return;
        // Those of other days are of no more use.
        var still = HoursMarks(set, time).Select(h => h.Mark).ToList();
        Settings.HoursTold = string.Join(' ', Settings.HoursTold.Split(' ').Where(still.Contains).Concat(over.Select(h => h.Mark)).Distinct());
        SaveSettings();
        foreach (var (_, hours, isDay) in over)
            Tell(NoticeKind.Budget, Phrase.Of(isDay ? "Your hours for today are used up" : "Your hours for this week are used up"), Phrase.Of($"The time you set is {TokenHours.Written(hours)} h. Nothing is stopped."), keep: true, Place.Usage);
    }
}
