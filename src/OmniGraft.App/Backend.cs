using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using Microsoft.Win32;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>An account another tool has. With a data folder it is used where it is;
/// without one, a new account is made that needs a sign-in.</summary>
internal sealed record Offer(Provider Provider, string Name, string Tool, string? DataDir, string? Source, CodexSwitcher.Login? Login = null, bool FromEmail = false);

/// <summary>An account that is open. Hidden means it runs without a window.</summary>
internal sealed record OpenAccount(Account Account, bool Hidden)
{
    /// Null when it can't be told.
    public AppMain? Main { get; init; }
    /// When it is still the version before an update of the app.
    public OldRun? Old { get; init; }
    /// What the app needs of this PC with all it started.
    public ProgramUse? Use { get; init; }
}

/// <summary>Everything the window does outside itself, so --demo can replace it all.</summary>
internal partial interface IBackend
{
    IReadOnlyList<Account> Accounts();
    bool Installed(Provider provider);
    /// The maker's app for Windows, of whom OmniGraft knows only the command.
    bool HasOther(Provider provider);
    /// Null when the version can't be read. Asked again and again.
    ClaudeVersions? ClaudeVersions();
    IReadOnlyList<OpenAccount> OpenAccounts(IReadOnlyList<Account> accounts);
    /// Whether the windows of the apps have the names of their accounts, from the next look at what is open.
    void NameWindows(bool on);
    /// The numbers of the processes of the app, to see cheaply whether one began or ended.
    IReadOnlyList<int> AppProcesses(Provider app);
    /// Null when it can't be read, or while the app is being replaced.
    Version? InstalledVersion(Provider app);
    /// One that was downloaded and is installed when somebody clicks for it in the app. Null when there is none.
    Version? WaitingVersion(Provider app);
    /// Whether a session in the window of this ChatGPT or Antigravity is at work. False also when that can't be told, as nothing true could be said of it.
    bool HasWork(Account account, CancellationToken cancel);
    /// Ends when that one does, and says when. Null when it can't be watched.
    Task<DateTimeOffset?> EndOf(AppMain main, CancellationToken cancel);
    /// When Windows began to install the app and closed it for that. Null when Windows' log can't be read.
    IReadOnlyList<DateTimeOffset>? Installs(Provider app, DateTimeOffset since);
    /// Asks it to end, never more. Says whether it has.
    bool AskToEnd(AppMain main);
    bool IsLocked { get; }
    SignIn ReadSignIn(Account account);
    Task<UsageReport> ReadUsage(Account account, CancellationToken cancel);
    /// The other sign-in of an entry of Claude, given as a LimitSource.
    Task<UsageReport> ReadOtherUsage(Account account, string source, CancellationToken cancel);
    IReadOnlyList<Offer> ToImport();

    /// Whether there are chats whose tokens could be counted.
    bool HasChats(Account account);
    /// The tokens counted before, without looking for new ones.
    TokenCount SavedTokens(Account account);
    TokenCount CountTokens(Account account, IProgress<double> progress, CancellationToken cancel);
    void ForgetTokens(Account account);
    /// Deletes every count and stops counting.
    void EraseTokens();
    /// Deletes what an erasing left, if counting is off.
    void FinishErasingTokens();
    /// What the person chose about tokens.
    TokenChoices LoadTokenChoices();
    /// Hands back what was saved.
    TokenChoices ChangeTokenChoices(Func<TokenChoices, TokenChoices> change);

    /// The conversations in an account's folder. Read anew each time.
    ChatList LoadChats(Account account, CancellationToken cancel);
    ChatText ReadChat(Chat chat, IProgress<double> progress, CancellationToken cancel);
    /// Calls are those the steps of the chat have.
    IReadOnlyList<Chat> HelpersOf(Chat chat, IReadOnlyCollection<string> calls, CancellationToken cancel);
    /// Other conversations that hold some of these lines, the newest first.
    IReadOnlyList<Chat> Sharing(Chat chat, IReadOnlySet<string> lines, CancellationToken cancel);
    /// Hands over each from another thread, with null when nothing is recorded.
    void CountHelpers(IReadOnlyList<Chat> helpers, Action<Chat, HelperUse?> counted, CancellationToken cancel);
    /// The whole text of a step that was cut, or null when it is gone.
    string? ReadStep(Chat chat, StepPlace place);
    byte[]? ReadPicture(Chat chat, StepPlace place);
    /// Every step in order, with its whole text and the bytes of its picture, until one is refused.
    void ReadWhole(Chat chat, Func<ChatStep, byte[]?, bool> use, IProgress<double> progress, CancellationToken cancel);
    /// Calls found from several threads, and returns how many conversations couldn't be read to the end.
    int SearchChats(IReadOnlyList<Chat> chats, string words, Action<ChatMatch> found, IProgress<double> progress, CancellationToken cancel);
    /// The same in their helper agents, with the chat each worked for.
    int SearchHelpers(IReadOnlyList<Chat> chats, string words, Action<Chat, ChatMatch> found, IProgress<double> progress, CancellationToken cancel);
    /// Every place in one conversation, in order, also in text that was cut.
    IReadOnlyList<StepPlace> FindInChat(Chat chat, string words, CancellationToken cancel);

    /// The sessions that are open now. Asked again and again, on other threads.
    IReadOnlyList<Agent> Agents(IReadOnlyList<Account> accounts, CancellationToken cancel);
    /// Brings forward the window a session runs in, and says whether it was found.
    bool ShowSession(Agent agent, bool guesses = true);
    /// What they did since the last time that the person wants to be warned of. Null forgets where that was.
    IReadOnlyList<AgentWarning> Check(IReadOnlyList<Agent> agents, GuardRules? rules, CancellationToken cancel);
    /// Ends a session and what it started, and says whether it was there.
    StopResult StopSession(Agent agent);
    /// Its terminal may show another conversation.
    bool MayBeUnseen(Agent agent);
    /// Only to Codex. Those to Claude Code go through Asks.
    Task<AgentMessage> SendMessageAsync(Agent agent, string text);
    AgentMessage LookAt(AgentMessage message);
    Task<bool> TakeBackAsync(CodexMessage message);
    /// The window a session runs in, if it is found. It takes a moment.
    nint? WindowOf(Agent agent);
    IReadOnlyList<int> CodexProcesses();
    /// The window in front, or 0, and whether the person is at the PC.
    (nint Window, bool IsUsed) Front();
    /// Puts a dot on a window's taskbar button: red for Waiting, green for Idle, none for null. Used from the UI thread.
    /// False when Windows didn't take it.
    bool Mark(nint window, AgentState? state);
    /// Windows doesn't go to sleep by itself until this is disposed.
    IDisposable KeepAwake();
    /// The program that Claude Code and Codex call when they ask for a permission.
    string HookProgram { get; }
    IReadOnlyList<SentName> NamesSent();
    /// Whether an account calls it, to ask or for messages.
    HookLook HookOf(Account account, HookKind kind);
    /// Adds or takes out the entry in the settings of Claude Code or Codex. Turning on one that leads elsewhere puts it right.
    void SetHook(Account account, HookKind kind, bool on);
    /// What would be added, to show it first.
    string HookLines(Account account, HookKind kind);

    /// What is in a file with accounts, changing nothing. Throws PasswordNeeded when it has a password and none was given.
    IReadOnlyList<AccountOffer> LookAtAccounts(string file, string? password);
    /// All or none. OnlyHere: the logins aren't used anywhere else, so their limits can be checked.
    IReadOnlyList<Account> ImportAccounts(IReadOnlyList<AccountOffer> offers, bool onlyHere);
    /// With a password, logins of ChatGPT go along, and those accounts are paused.
    SavedAccounts ExportAccounts(string file, IReadOnlyList<Account> accounts, string? password);
    Account Add(Provider provider, string name);
    Account Import(string name, Offer offer);
    void BringLogin(Account account, Offer offer);
    /// Folders of other tools with a Claude sign-in in them that aren't in the list.
    IReadOnlyList<string> FindSignIns();
    /// Lists such a folder, only to show its limits.
    Account Watch(string folder);
    /// What is in a folder that the person made for an account of this app, or why it can't be used. Changes nothing.
    PersonsFolder LookAtFolder(Provider app, string folder);
    /// Uses it where it is.
    Account UseFolder(Provider app, string name, string folder);
    Account Rename(Account account, string name);
    /// As they are saved now. Throws when they can't be read.
    IReadOnlyList<string> TagsOf(Account account);
    /// The group is the first tag. Null for both keeps all. The account is as it was shown, and what the person left as it was stays as it is saved now.
    Account Describe(Account account, string? group, string note, bool paused, string? readFrom, IReadOnlyList<string>? more = null);
    /// Null takes the person's own away.
    Account Mark(Account account, string? initials, string? colour, string? picture = null);
    void Move(Account account, Account beside, bool after);
    /// Its files go into the Recycle Bin when they go, or for good.
    void Remove(Account account, bool deleteFiles, bool forGood = false);
    /// Removed accounts whose files are still in the Recycle Bin. Asked on another thread.
    IReadOnlyList<BinnedAccount> Binned();
    Account BringBack(BinnedAccount its);
    /// What to know before opening the account, or null.
    string? Warning(Account account);
    /// What to ask before each time it opens, or null. Not about those that were open together with it just before.
    string? OpenQuestion(Account account, IReadOnlyList<Account>? together = null);
    void Open(Account account);
    CloseResult Close(Account account);
    void Quit(Account account);
    /// Asks an app that hid its window to end, never more. Says whether it has.
    bool AskToEnd(Account account);
    void CreateShortcut(Account account);
    /// In the folder of the account, or in another one just this time.
    void OpenTerminal(Account account, string? folder = null);
    /// A session of which nothing stays on this PC but its work in the folder.
    void OpenTemporary(Provider app, string folder);
    /// Those that are on this PC.
    IReadOnlyList<TerminalApp> FindTerminals();
    /// The key of the one that is opened.
    string Terminal { get; set; }
    /// Where terminals were opened last, the newest first.
    IReadOnlyList<string> TerminalFolders();
    void ForgetTerminalFolders();
    /// Why a terminal can't start there, or null.
    string? FolderProblem(string folder);
    /// Without the values of its variables.
    AccountStart StartOf(Account account);
    /// Moves the login of the usual ChatGPT to a new account.
    Account KeepLogin(string name);
    void SaveStart(Account account, AccountStart start);
    /// Whether SignInAsync has the command it needs.
    bool CanSignIn { get; }
    /// Signs a ChatGPT account in, and shows what the person needs for it. Asked on another thread. Afterwards, also when it failed or was cancelled, the sign-in has to be read again.
    Task SignInAsync(Account account, bool withCode, IProgress<SignInStep> show, CancellationToken cancel);
    /// Opens the page in the person's browser. What it throws can hold the link.
    void OpenPage(SignInStep step);
    /// Opens a terminal in which Claude Code signs in.
    /// <param name="region">Only for Kimi: at which of its sites the account is.</param>
    void SignInToCommand(Account account, string? region = null);
    /// Whether Linux on Windows is on this PC.
    bool HasLinux();
    /// Whose setup it uses, and which parts, or null.
    (Account? From, SetupParts Parts)? SetupOf(Account account);
    /// The Google Cloud project that Antigravity offers at the next sign-in. Empty for none.
    (string Project, string Location) ProjectOf(Account account);
    void SaveProject(Account account, string project, string location);
    /// Without another account, it gets its own setup back.
    void UseSetup(Account account, Account? from, SetupParts parts);
    /// Where its files are, when they were moved away.
    string? PlaceOf(Account account);
    bool CanMoveFiles(Account account);
    void MoveFiles(Account account, string? to, CancellationToken cancel);
    void OpenLinux(Account account);
    string ReadLoginFile(Account account);
    void SaveLoginFile(Account account, string text, string was, bool isBack = false);
    /// Says whether ChatGPT asks for administrator permission at its next start.
    bool RepairSandbox(Account account);
    /// The site for which the usual Kimi is set up here, or null.
    string? KimiRegion => null;
    /// Every copy of claude, codex or agy on this PC, the one that Windows uses first.
    IReadOnlyList<CommandCopy> FindCommands(Provider app);
    /// The command, or the app itself, that the person chose, or null.
    string? ChosenProgram(Provider app, bool isApp);
    AppLock ReadLock();
    void SaveLock(AppLock its);
    /// Null for the one that OmniGraft finds by itself.
    void ChooseProgram(Provider app, bool isApp, string? file);
    /// The folder with the settings of the app's usual account, and whether the person chose it.
    (string Folder, bool IsChosen) UsualHome(Provider app);
    void ChooseUsualHome(Provider app, string? folder);
    /// Where the app is that OmniGraft opens.
    string? AppPlace(Provider app);
    /// Runs the maker's update in a terminal that the person sees, and ends when that is closed.
    Task UpdateCommandAsync(CommandCopy copy);
    /// The same with the maker's installer, for a command that isn't here.
    Task InstallCommandAsync(Provider app);
    /// The version that is out for each of these copies that is older, by its file, and whether everybody answered. Asks an address at most once a day.
    Task<(IReadOnlyDictionary<string, string> Newer, bool Complete)> NewerCommandsAsync(IReadOnlyList<CommandCopy> copies);
    /// Whether the conversation can go on in a terminal, and where.
    ChatResume ResumeOf(Chat chat, string? folder = null);
    /// What to know before it goes on, or null.
    string? ResumeCaution(Chat chat);
    /// In its own folder, or in the one given. As a copy, the conversation itself stays as it is. With a signer, as that account.
    void Resume(Chat chat, string? folder = null, bool copy = false, Account? signer = null);
    /// The same as Resume, for somebody to paste into PowerShell.
    string ResumeCommand(Chat chat);
    /// Which account's Claude app lists a chat when that isn't the one whose folder holds it. Asked on other threads.
    Func<Chat, Account?> WhoLists(IReadOnlyList<Account> accounts);
    /// Whose the chats of Claude are, by the lists of these entries' windows. Asked on another thread.
    ChatOwners OwnersOf(IReadOnlyList<Account> claudes) => ChatOwners.None;
    void ShowFolder(Account account);
    /// Blocks until it is measured or cancelled.
    SpaceReport MeasureSpace(IReadOnlyList<Account> accounts, IProgress<SpaceReport> progress, CancellationToken cancel);
    CleanResult DeleteCaches(Account account);
    /// The folder of an account that was removed.
    void ShowLeftFolder(string folder);
    void RecycleLeft(string folder);
    /// How the account gets the status line, or null for an app that can't have it. Reads its settings and changes nothing.
    StatusLineSetup? StatusLineOf(Account account);
    /// Shows the file for it in its folder.
    void ShowStatusLineFile(Account account);
    /// Whether its web page was opened in a browser of its own before.
    bool HasBrowser(Account account);
    /// Whether a web sign-in may be left on the disk, also after a removal that was interrupted.
    bool HasWebSignIn(Account account);
    /// Opens its web page there, and hands back the browser's name.
    string OpenBrowser(Account account, string? page = null);
    /// Where the pages of the site keep what they need, and whether that is new.
    (string Folder, bool IsNew) OnlineFolder(Account account);

    IReadOnlyDictionary<string, Figures> LoadFigures();
    void SaveFigures(IReadOnlyDictionary<string, Figures> figures);
    IReadOnlyList<AccountLink> LoadLastOpen();
    Dictionary<string, KnownPeople> LoadPeople();
    void SavePeople(IReadOnlyDictionary<string, KnownPeople> people);
    void SaveLastOpen(IReadOnlyList<AccountLink> open);
    /// Every past reading of the account's limits that is kept, whoever was signed in.
    IReadOnlyList<LimitReading> LoadHistory(Account account);
    void AddHistory(Account account, IReadOnlyList<LimitReading> readings);
    void ClearHistory(Account account);
    /// Drops the readings that don't say whose they are, of one sign-in or, with null, of all.
    void ClearUnknownHistory(Account account, DateTimeOffset now, string? source);
    /// Drops what every account has kept for too long.
    void TrimHistory(DateTimeOffset now);
    /// Makes a copy of each, and says how many it was.
    int KeepChats(IReadOnlyList<Chat> chats, CancellationToken cancel);
    /// The same for all that a tool deletes soon.
    int KeepOldChats(IReadOnlyList<Account> accounts, CancellationToken cancel);
    void ForgetKept(IReadOnlyList<Chat> chats);
    /// What to know before these are deleted.
    IReadOnlyList<string> NotesOnDeleting(IReadOnlyList<Chat> chats, CancellationToken cancel);
    /// Deletes each so that it can be restored, and says how many it was.
    int DeleteChats(IReadOnlyList<Chat> chats, IReadOnlyList<Account> accounts, CancellationToken cancel);
    IReadOnlyList<Chat> DeletedChats(IReadOnlyList<Account> accounts);
    int RestoreChats(IReadOnlyList<Chat> chats, CancellationToken cancel);
    int CopyChats(IReadOnlyList<Chat> chats, Account target, CancellationToken cancel);
    /// The other accounts that show the same conversations as this one.
    IReadOnlyList<Account> SharesWith(Account account);
    ShareResult Share(IReadOnlyList<Account> together, CancellationToken cancel);
    ShareResult BringShared(Account account, CancellationToken cancel);
    /// How many conversations left the account with it.
    int StopSharing(Account account, bool keep, CancellationToken cancel);
    /// Puts them in the list of ChatGPT again.
    int ShowChats(IReadOnlyList<Chat> chats);
    /// Packs them into a file for another PC, and says how many it was.
    int SaveChats(IReadOnlyList<Chat> chats, string file, CancellationToken cancel);
    IReadOnlyList<PackedChat> LookAtChats(string file);
    (int Added, int Known) AddChats(string file, Account target, CancellationToken cancel);
    /// For those that were interrupted.
    void FinishDeleting(IReadOnlyList<Chat> chats);
    void ForgetDeleted(IReadOnlyList<Chat> chats);
    /// The exports of claude.ai and ChatGPT that were opened, each as an account.
    IReadOnlyList<Account> Exports();
    (Account Export, int Count, int Unread) OpenExport(IReadOnlyList<string> files, CancellationToken cancel);
    void CloseExport(Account export);
    /// How the person sorted the conversations, by ChatNotes.KeyOf.
    IReadOnlyDictionary<string, ChatNote> LoadChatNotes();
    IReadOnlyDictionary<string, ChatNote> ChangeChatNotes(IReadOnlyList<Chat> chats, Func<ChatNote, ChatNote> change);
    IReadOnlyList<Subscription> LoadSubscriptions();
    void SaveSubscriptions(IReadOnlyList<Subscription> list);
    /// The newest first. Whole is false when a part couldn't be read.
    (IReadOnlyList<PastNotice> Notices, bool Whole, IReadOnlyList<Guid> LeftOut) LoadNotices(DateTimeOffset now);
    /// Also drops what is too old or too much.
    void AddNotices(IReadOnlyList<PastNotice> notices, DateTimeOffset now);
    void RemoveNotices(IReadOnlySet<Guid> ids);

    Settings LoadSettings();
    /// Runs the person's own program, as in LimitCommand.
    Task<int?> RunCommandAsync(string program, string arguments, LimitEvent what, CancellationToken cancel);
    void SaveSettings(Settings settings);
    /// Whether Windows opens links to conversations with this app.
    void OfferLinks(bool on);
    bool StartsWithWindows { get; set; }

    /// The newer version, or null when there is none.
    /// Also the test versions, when the person chose them.
    Task<string?> FindUpdate(bool withTests);
    /// A quick look at which version is the newest. Null when that can't be seen.
    Task<string?> NewestVersion();
    /// What the maker's public status page reports. Null when it can't be read.
    Task<IReadOnlyList<ServiceFault>?> ReadFaults(Provider app, CancellationToken cancel);
    bool Metered { get; }
    Task DownloadUpdate(Action<int> progress, CancellationToken cancel);
    /// Whether the version that was found last lies here whole, with the contents that are offered now. Deletes anything else that waits to be installed.
    bool HasUpdate();
    /// Deletes what was downloaded and isn't installed yet.
    void DropUpdate();
    /// Whether the omnigraft command runs in a terminal or a session, which would be cut off.
    bool IsCommandInUse { get; }
    /// The same without these processes, which asked for an update and end by themselves.
    bool IsCommandInUseBut(IReadOnlyList<int> these) => IsCommandInUse;
    /// Comes back with its window or without one. By itself, it ends nothing of the person's, whatever that is.
    /// <param name="minimized">Without the window, but with its button in the taskbar, as it was.</param>
    /// <param name="behind">With its window, but behind those it was behind.</param>
    void InstallUpdateAfterExit(bool withWindow, bool byItself = false, bool minimized = false, bool behind = false);
    /// What the new version has to know about that window, or null to forget it. False when it can't be kept.
    bool KeepWindow(LeftWindow? left) => true;
    /// Somebody opened the window while the update was being prepared.
    void ComeBackWithWindow();
}

/// <summary>Windows' own log of app installs, which everybody may read.</summary>
internal static class InstallLog
{
    public static IReadOnlyList<DateTimeOffset>? Of(Provider app, DateTimeOffset since)
    {
        try
        {
            var found = new List<DateTimeOffset>();
            using var reader = new EventLogReader(new EventLogQuery(AppUpdate.Log, PathType.LogName, AppUpdate.Query(since)));
            while (reader.ReadEvent() is { } entry)
                using (entry)
                    if (AppUpdate.InstallAt(entry.ToXml(), app) is { } at) found.Add(at);
            return found;
        }
        catch (Exception e) when (e is EventLogException or UnauthorizedAccessException or InvalidOperationException) { return null; }
    }
}

internal static class TokenCounting
{
    /// Counts an account's tokens. Null when it was removed meanwhile. Whether its counts are kept isn't decided here, but by the saved list when they are written.
    /// IsListed is asked where this was called from.
    public static async Task<TokenCount?> CountWhileListedAsync(this IBackend backend, Account account, Func<bool> isListed, bool again, IProgress<double> progress, CancellationToken cancel)
    {
        try
        {
            var count = await Task.Run(() =>
            {
                // Without its folder, nothing could be counted again.
                if (again && !TokenPlaces.IsGone(account)) backend.ForgetTokens(account);
                return backend.CountTokens(account, progress, cancel);
            }, cancel);
            return isListed() ? count : null;
        }
        // Nobody needs to know that the records of an account that is gone couldn't be read.
        catch (Exception e) when (IsUnreadable(e) && !isListed()) { return null; }
    }

    public static bool IsUnreadable(Exception e) => e is IOException or UnauthorizedAccessException or GraftException or AggregateException;
}

internal sealed partial class LiveBackend : IBackend
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static string StartCommand => $"\"{Environment.ProcessPath}\" --background";
    private readonly AccountStore store = new(AccountStore.DefaultRoot) { UserPath = WindowsPath.OfThisPerson() };
    public string HookProgram { get; } = Path.Combine(AppContext.BaseDirectory, "cli", "omnigraft.exe");
    public LiveBackend() => ConsoleHelper.Shared ??= File.Exists(HookProgram) ? new(HookProgram) : null;
    public IReadOnlyList<SentName> NamesSent() => SentNames.All(store.Root);
    private HookFile Hooks => hooks ??= new(store, HookProgram, HookFile.InstanceOf(store.Root));
    private HookFile? hooks;
    public HookLook HookOf(Account account, HookKind kind) => Hooks.Look(account, kind);
    public void SetHook(Account account, HookKind kind, bool on) { if (on) Hooks.Add(account, kind); else Hooks.Remove(account, kind); }
    public string HookLines(Account account, HookKind kind) => Hooks.Lines(account, kind);
    /// Before the program is gone. Hands back what couldn't be changed.
    public IReadOnlyList<HookLeft> RemoveHooks() => Hooks.RemoveAll();

    public IReadOnlyList<Account> Accounts()
    {
        var all = store.All();
        // A copy with accounts of its own must not fill the person's Start menu.
        if (Environment.GetEnvironmentVariable("OMNIGRAFT_HOME") is null or "") Shortcuts.SyncStartMenu(all, Environment.ProcessPath!);
        return all;
    }

    /// True when an update had changed one.
    public bool RepairShortcuts()
    {
        if (Environment.GetEnvironmentVariable("OMNIGRAFT_HOME") is not (null or "")) return false;
        try { return Shortcuts.SyncStartMenu(store.All(), Environment.ProcessPath!); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or GraftException) { return false; } // Loading the list tells about it.
    }

    /// After shortcuts were repaired: gives the windows of open accounts their own buttons back.
    public void SortButtons()
    {
        try
        {
            var accounts = store.All().Where(a => a is { IsDefault: false, LimitsOnly: false }).ToList();
            var processes = Running.Snapshot();
            var apps = accounts.Select(a => a.Provider).Distinct().ToDictionary(p => p, Apps.FindDesktop);
            foreach (var account in accounts)
                if (Running.Find(account, processes, apps[account.Provider]) is { } id) Taskbar.Dress(account, id, Environment.ProcessPath!, AccountStore.DefaultRoot, again: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or GraftException) { }
    }

    public bool Installed(Provider provider) => Apps.IsHere(provider);
    public bool HasOther(Provider provider) => WindowsApp.Find(provider) is not null;
    public ClaudeVersions? ClaudeVersions() => ClaudeApp.Versions();

    public void NameWindows(bool on) => WindowNames.Turn(on);

    public IReadOnlyList<OpenAccount> OpenAccounts(IReadOnlyList<Account> accounts)
    {
        accounts = accounts.Where(a => !a.LimitsOnly).ToList();
        var processes = Running.Snapshot();
        var apps = accounts.Select(a => a.Provider).Distinct().ToDictionary(p => p, Apps.FindDesktop);
        var open = accounts.Select(a => (Account: a, Main: Running.FindEntry(a, processes, apps[a.Provider])!)).Where(a => a.Main is not null).ToList();
        foreach (var (account, main) in open) Taskbar.Dress(account, main.Id, Environment.ProcessPath!, AccountStore.DefaultRoot);
        var uses = UsesOf([.. open.Select(a => a.Main.Id)]);
        return open.Select(a => new OpenAccount(a.Account, Running.IsHidden(a.Main.Id)) { Use = uses.GetValueOrDefault(a.Main.Id), Main = OpenApp.MainOf(a.Account.Provider, a.Main), Old = OldRun.Of(a.Main.Exe, apps[a.Account.Provider]!) }).ToList();
    }

    public IReadOnlyList<int> AppProcesses(Provider app) => OpenApp.Processes(app);
    public Version? InstalledVersion(Provider app) => OpenApp.Installed(app);
    public Version? WaitingVersion(Provider app) => OpenApp.Waiting(app);
    /// Apart from the one for the Agents page, which would forget the sessions of the other apps.
    private readonly AgentWatch inWindows = new();
    public bool HasWork(Account account, CancellationToken cancel) => account.Provider == Provider.Antigravity ? OpenApp.IsAntigravityAtWork(account)
        : Reading.In(cancel, cancel => { lock (inWindows) return OpenApp.HasWorkInChatGpt(inWindows.Look([account], cancel)); });
    public Task<DateTimeOffset?> EndOf(AppMain main, CancellationToken cancel) => Running.EndOf(main.Id, main.Started, cancel);
    public IReadOnlyList<DateTimeOffset>? Installs(Provider app, DateTimeOffset since) => InstallLog.Of(app, since);
    // Claude took up to 7 seconds to stop its sessions.
    public bool AskToEnd(AppMain main) => Running.AskToEnd(main.Id, main.Started, TimeSpan.FromSeconds(20));
    public bool IsLocked => LockScreen.IsUp();

    public SignIn ReadSignIn(Account account) => SignIn.Read(account) with { Organisation = Usage.OrganisationMark(account), Claude = Usage.ClaudeLoginsOf(account), Accounts = Usage.ClaudeAccountsOf(account) };
    public Task<UsageReport> ReadOtherUsage(Account account, string source, CancellationToken cancel) => Usage.ReadOtherAsync(account, source, new(store.Root), cancel);
    public Task<UsageReport> ReadUsage(Account account, CancellationToken cancel) => Usage.ReadAsync(account, new(store.Root), store.All(), cancel);

    public IReadOnlyList<Offer> ToImport()
    {
        var saved = store.Saved();
        // One tool's unreadable list only means it has nothing to offer.
        IEnumerable<Offer> From(Func<IEnumerable<Offer>> find) { try { return find().ToList(); } catch (GraftException) { return []; } }
        return
        [
            .. From(() => ClaudeGraft.Find().Where(p => !saved.Any(a => Files.Same(a.DataDir!, p.DataDir)))
                .Select(p => new Offer(Provider.Claude, p.Name, "Claude Graft", p.DataDir, null, FromEmail: p.FromEmail))),
            .. From(() => CodexSwitcher.Find().Where(l => !saved.Any(a => a.Source == l.Source))
                .Select(l => new Offer(l.Provider, l.Name, "Codex Account Switcher", null, l.Source, l.File is null ? null : l, l.FromEmail))),
            .. From(() => AccountTools.Find(store.All()).Where(f => !saved.Any(a => a.Source == f.Login.Source))
                .Select(f => new Offer(f.Login.Provider, f.Login.Name, f.Tool, null, f.Login.Source, f.Login.File is null ? null : f.Login, f.Login.FromEmail))),
        ];
    }

    /// One for all, so that only one count runs at a time.
    private TokenLog Tokens { get; } = new(AccountStore.DefaultRoot, store: new(AccountStore.DefaultRoot));
    public bool HasChats(Account account) => TokenLog.HasChats(account);
    public TokenCount SavedTokens(Account account) => Tokens.Saved(account);
    public TokenCount CountTokens(Account account, IProgress<double> progress, CancellationToken cancel) => Reading.In(cancel, cancel => Tokens.Update(account, progress, cancel));
    public void ForgetTokens(Account account) => Tokens.Forget(account);
    public void EraseTokens() => Tokens.EraseAll();
    public void FinishErasingTokens() => Tokens.FinishErasing();
    public TokenChoices LoadTokenChoices() => TokenChoices.Load(store.Root);
    public TokenChoices ChangeTokenChoices(Func<TokenChoices, TokenChoices> change) => TokenChoices.Change(store.Root, change);

    public ChatList LoadChats(Account account, CancellationToken cancel) => Reading.In(cancel, cancel => Kept.Merge(account, ChatFiles.List(account, cancel), cancel));
    // One for all, because it keeps two changes apart.
    private KeptChats Kept { get; } = new(AccountStore.DefaultRoot);
    public int KeepChats(IReadOnlyList<Chat> chats, CancellationToken cancel) => Reading.In(cancel, cancel => Kept.KeepAll(chats, cancel), isAsked: true);
    public int KeepOldChats(IReadOnlyList<Account> accounts, CancellationToken cancel) => Reading.In(cancel, cancel => Kept.KeepOld(accounts, DateTimeOffset.Now, cancel));
    private DeletedChats Deleted => field ??= new(AccountStore.DefaultRoot, Kept);
    public IReadOnlyList<string> NotesOnDeleting(IReadOnlyList<Chat> chats, CancellationToken cancel) => Deleted.Notes(chats, cancel);
    public int DeleteChats(IReadOnlyList<Chat> chats, IReadOnlyList<Account> accounts, CancellationToken cancel) => Reading.In(cancel, cancel => Deleted.DeleteAll(chats, accounts, cancel), isAsked: true);
    public IReadOnlyList<Chat> DeletedChats(IReadOnlyList<Account> accounts) => Deleted.List(accounts);
    public int RestoreChats(IReadOnlyList<Chat> chats, CancellationToken cancel) => Reading.In(cancel, cancel => Deleted.RestoreAll(chats, cancel), isAsked: true);
    public int CopyChats(IReadOnlyList<Chat> chats, Account target, CancellationToken cancel) => Reading.In(cancel, cancel => new ChatCopies().CopyAll(chats, target, cancel, Accounts()), isAsked: true);
    public IReadOnlyList<Account> SharesWith(Account account) => new ChatShares(store.Root).With(account, store.All());
    public ShareResult Share(IReadOnlyList<Account> together, CancellationToken cancel) => new ChatShares(store.Root).Begin(together, store.All(), cancel);
    public ShareResult BringShared(Account account, CancellationToken cancel) => new ChatShares(store.Root).Bring(account, store.All(), cancel);
    public int StopSharing(Account account, bool keep, CancellationToken cancel) => new ChatShares(store.Root).End(account, store.All(), keep, cancel);
    public int ShowChats(IReadOnlyList<Chat> chats) => new ChatCopies().ShowAll(chats);
    public int SaveChats(IReadOnlyList<Chat> chats, string file, CancellationToken cancel) => Reading.In(cancel, cancel => ChatPackages.Save(chats, file, cancel), isAsked: true);
    public IReadOnlyList<PackedChat> LookAtChats(string file) => ChatPackages.Look(file);
    public (int Added, int Known) AddChats(string file, Account target, CancellationToken cancel) => Reading.In(cancel, cancel => new ChatPackages().Add(file, target, cancel), isAsked: true);
    public void FinishDeleting(IReadOnlyList<Chat> chats) => Deleted.CompleteAll(chats, Accounts());
    public void ForgetDeleted(IReadOnlyList<Chat> chats) => Deleted.Forget(chats);
    private Exports Opened { get; } = new(AccountStore.DefaultRoot);
    public IReadOnlyList<Account> Exports() => Opened.All();
    public (Account Export, int Count, int Unread) OpenExport(IReadOnlyList<string> files, CancellationToken cancel) => Opened.Open(files, cancel);
    public void CloseExport(Account export) => Opened.Close(export);
    public void ForgetKept(IReadOnlyList<Chat> chats) => Core.DeletedChats.Each(chats, Kept.Forget, "deleted");
    public ChatText ReadChat(Chat chat, IProgress<double> progress, CancellationToken cancel) => Reading.In(cancel, cancel => ChatFiles.Read(chat, progress, cancel), isAsked: true);
    public IReadOnlyList<Chat> HelpersOf(Chat chat, IReadOnlyCollection<string> calls, CancellationToken cancel) => Reading.In(cancel, cancel => ChatFiles.Helpers(chat, calls, cancel), isAsked: true);
    public IReadOnlyList<Chat> Sharing(Chat chat, IReadOnlySet<string> lines, CancellationToken cancel)
    {
        var chats = Reading.In(cancel, cancel => ChatFiles.Sharing(chat, lines, cancel), isAsked: true);
        if (chats.Count == 0) return chats;
        // As in the list, or the window wouldn't say whose limits are used.
        var find = WhoLists(Accounts());
        return chats.Select(c => c with { ListedBy = find(c) ?? c.ListedBy }).ToList();
    }
    public void CountHelpers(IReadOnlyList<Chat> helpers, Action<Chat, HelperUse?> counted, CancellationToken cancel) => Reading.In(cancel, cancel => { ChatFiles.CountHelpers(helpers, counted, cancel); return true; });
    public string? ReadStep(Chat chat, StepPlace place) => ChatFiles.Step(chat, place);
    public byte[]? ReadPicture(Chat chat, StepPlace place) => ChatFiles.Picture(chat, place);
    public void ReadWhole(Chat chat, Func<ChatStep, byte[]?, bool> use, IProgress<double> progress, CancellationToken cancel) => Reading.In(cancel, cancel => { ChatFiles.EachWhole(chat, use, progress, cancel); return true; }, isAsked: true);
    public int SearchChats(IReadOnlyList<Chat> chats, string words, Action<ChatMatch> found, IProgress<double> progress, CancellationToken cancel) => Reading.In(cancel, cancel => ChatSearch.Find(chats, words, found, progress, cancel), isAsked: true);
    public int SearchHelpers(IReadOnlyList<Chat> chats, string words, Action<Chat, ChatMatch> found, IProgress<double> progress, CancellationToken cancel) => Reading.In(cancel, cancel => ChatSearch.FindInHelpers(chats, words, found, progress, cancel), isAsked: true);
    public IReadOnlyList<StepPlace> FindInChat(Chat chat, string words, CancellationToken cancel) => Reading.In(cancel, cancel => ChatSearch.FindIn(chat, words, cancel), isAsked: true);

    private readonly AgentWatch agents = new();
    public IReadOnlyList<Agent> Agents(IReadOnlyList<Account> accounts, CancellationToken cancel) => Reading.In(cancel, cancel => { lock (agents) return Uses(Noted(agents.Look(accounts, cancel))); });
    public bool ShowSession(Agent agent, bool guesses) => SessionWindow.Show(agent, guesses);
    private readonly Lock guarding = new();
    private AgentGuard? guard;
    public IReadOnlyList<AgentWarning> Check(IReadOnlyList<Agent> agents, GuardRules? rules, CancellationToken cancel)
    {
        lock (guarding)
        {
            if (rules is null) { guard = null; return []; }
            // The person's own prices matter only here. Without them, the usual ones do.
            if (rules.Cost > 0) try { rules = rules with { Prices = new(LoadTokenChoices()) }; } catch (Exception e) when (TokenCounting.IsUnreadable(e)) { }
            return (guard ??= new()).Look(agents, rules, cancel);
        }
    }
    public StopResult StopSession(Agent agent) => AgentWatch.Stop(agent);
    public bool MayBeUnseen(Agent agent) => CodexMessage.MayBeUnseen(agent);
    public async Task<AgentMessage> SendMessageAsync(Agent agent, string text) => await CodexMessage.SendAsync(agent, text);
    public AgentMessage LookAt(AgentMessage message) => message.Look();
    public Task<bool> TakeBackAsync(CodexMessage message) => message.TakeBackAsync();
    public nint? WindowOf(Agent agent) => SessionWindow.Find(agent);
    public IReadOnlyList<int> CodexProcesses() => SessionWindow.CodexProcesses();
    public (nint Window, bool IsUsed) Front() => SessionWindow.Front();
    public bool Mark(nint window, AgentState? state)
    {
        using var dot = state is null ? null : TrayPicture.Dot(state == AgentState.Waiting);
        // Windows keeps a copy.
        return TaskbarBadge.Set(window, dot?.Handle ?? 0, Phrase.Of(state == AgentState.Waiting ? "An agent waits for you" : "An agent has finished"));
    }
    public IDisposable KeepAwake() => new PowerRequest(Phrase.Of("OmniGraft keeps the PC awake, as chosen on its Agents page"));

    public IReadOnlyList<AccountOffer> LookAtAccounts(string file, string? password) => AccountFile.Look(store, file, password);
    public IReadOnlyList<Account> ImportAccounts(IReadOnlyList<AccountOffer> offers, bool onlyHere) => AccountFile.Add(store, offers, onlyHere);
    public SavedAccounts ExportAccounts(string file, IReadOnlyList<Account> accounts, string? password) => AccountFile.Save(store, file, accounts, password, replace: true);
    public Account Add(Provider provider, string name) => store.Add(provider, name);
    public Account Import(string name, Offer offer) => offer.DataDir is { } folder
        ? store.Import(offer.Provider, name, folder, offer.FromEmail)
        : store.Add(offer.Provider, name, offer.Source, offer.FromEmail);
    public void BringLogin(Account account, Offer offer) => CodexSwitcher.BringLogin(offer.Login!, account, store);
    public IReadOnlyList<string> FindSignIns() => OtherSignIns.Find(store.Saved());
    public Account Watch(string folder) => store.Watch(folder);
    public PersonsFolder LookAtFolder(Provider app, string folder) => store.LookAtFolder(app, folder);
    public Account UseFolder(Provider app, string name, string folder) => store.UseFolder(app, name, folder);
    public Account Rename(Account account, string name)
    {
        var renamed = store.Rename(account, name);
        Shortcuts.Renamed(account, renamed, Environment.ProcessPath!);
        return renamed;
    }
    public IReadOnlyList<string> TagsOf(Account account) => store.TagsOf(account);
    public Account Describe(Account account, string? group, string note, bool paused, string? readFrom, IReadOnlyList<string>? more = null) =>
        store.Describe(account, group is null && more is null ? null : [.. new[] { group ?? account.Group ?? "" }.Concat(more ?? []).Where(t => t.Length > 0)], note, paused, readFrom);
    public Account Mark(Account account, string? initials, string? colour, string? picture = null)
    {
        var marked = store.Mark(account, initials, colour, picture);
        // Their icons have it too.
        RepairShortcuts();
        return marked;
    }
    public void Move(Account account, Account beside, bool after) => store.Move(account, beside, after);

    public IReadOnlyList<BinnedAccount> Binned() => new AccountBin(store).All();
    public Account BringBack(BinnedAccount its) => new AccountBin(store).BringBack(its);
    public void Remove(Account account, bool deleteFiles, bool forGood)
    {
        if (!account.LimitsOnly && Running.Find(account) is not null)
            throw new GraftException(Phrase.Of($"“{account.Name}” is open. Close it first, then remove it."));
        // Forgotten, nobody could stop it any more.
        Pages.RefuseIfOn(account, Phrase.Of("Stop it first, then remove the account."));
        if (deleteFiles && !forGood) new AccountBin(store).Put(account);
        else store.Remove(account, deleteFiles);
        // They are a part of its history too.
        if (!deleteFiles) return;
        Deleted.ForgetAll(account, toBin: !forGood);
    }

    public string? Warning(Account account) => Launcher.Warning(account);
    public string? OpenQuestion(Account account, IReadOnlyList<Account>? together = null) => SameChats.Question(account, store.All(), together);
    public void Open(Account account) { if (AppParts.HasDesktop(account.Provider)) Launcher.Open(account); else OpenTerminal(account); }
    /// What a shortcut of such an account opens, without the rest of OmniGraft.
    internal static void OpenInTerminal(AccountStore store, Account account) => new TerminalOpener(store, a => ToolIn(store, a)).Open(account);
    /// What a link opens as an extra account of Claude.
    internal static void OpenInTerminal(AccountStore store, Account account, TerminalLink link) => new TerminalOpener(store, a => ToolIn(store, a)).Open(account, link);
    public CloseResult Close(Account account) { account.RefuseIfOnlyRead(); return Running.Close(account, TimeSpan.FromSeconds(10)); }
    public void Quit(Account account) { account.RefuseIfOnlyRead(); Running.Quit(account); }
    public bool AskToEnd(Account account) { account.RefuseIfOnlyRead(); return Running.AskToEnd(account, TimeSpan.FromSeconds(20)); }
    public void CreateShortcut(Account account) => Shortcuts.Create(account, Environment.ProcessPath!);

    private TerminalOpener Opener => field ??= new(store, a => ToolIn(store, a)) { Refuse = account => Pages.RefuseIfOn(account) };
    public void OpenTerminal(Account account, string? folder = null) => Opener.Open(account, folder);
    public void OpenTemporary(Provider app, string folder) => Opener.OpenTemporary(app, folder);
    public IReadOnlyList<TerminalApp> FindTerminals() => Terminals.Find();
    public string Terminal { get => Opener.Key; set => Opener.Key = value; }
    public IReadOnlyList<string> TerminalFolders() => Opener.Folders;
    public void ForgetTerminalFolders() => Opener.ForgetFolders();
    public string? FolderProblem(string folder) => StartFolder.Problem(folder);
    public Account KeepLogin(string name) => LoginMove.Keep(store, name);
    public AccountStart StartOf(Account account) => Opener.StartOf(account);
    public void SaveStart(Account account, AccountStart start) => Opener.SaveStart(account, start);

    public bool CanSignIn => Apps.FindCodexForLimits() is not null;
    public Task SignInAsync(Account account, bool withCode, IProgress<SignInStep> show, CancellationToken cancel) =>
        account.Provider == Provider.ChatGpt ? Usage.SignInToCodexAsync(account, withCode, show.Report, cancel) : Usage.SignInByCommandAsync(account, show.Report, cancel);
    public void OpenPage(SignInStep step) => News.OpenPage(step.Link);
    public void SignInToCommand(Account account, string? region = null) => Opener.SignIn(account, region);
    public bool HasLinux() => Linux.IsThere();
    public (string Project, string Location) ProjectOf(Account account) => GoogleProject.Of(account);
    public void SaveProject(Account account, string project, string location) => GoogleProject.Save(account, project, location);
    public (Account? From, SetupParts Parts)? SetupOf(Account account) => new SetupShare(store.Root).Of(account, store.All());
    public void UseSetup(Account account, Account? from, SetupParts parts) { var its = new SetupShare(store.Root); if (from is null) its.Stop(account); else its.Follow(account, from, parts, store.All()); }
    public string? PlaceOf(Account account) => AccountPlace.Of(store, account);
    public bool CanMoveFiles(Account account) => AccountPlace.CanMove(store, account);
    public void MoveFiles(Account account, string? to, CancellationToken cancel) => AccountPlace.Move(store, account, to, cancel);
    public void OpenLinux(Account account) => Opener.OpenLinux(account);
    public string ReadLoginFile(Account account) => LoginFile.Read(account);
    public void SaveLoginFile(Account account, string text, string was, bool isBack = false) => LoginFile.Save(account, text, was, isBack);
    public bool RepairSandbox(Account account) => CodexSandbox.Repair(store, account);
    public string? KimiRegion => KimiGrok.UsualRegion;
    /// A copy with accounts of its own, for a trial, keeps to the PATH it was given.
    private static string CommandPath => Environment.GetEnvironmentVariable("OMNIGRAFT_HOME") is null or "" ? Commands.SavedPath() : Environment.GetEnvironmentVariable("PATH") ?? "";
    public AppLock ReadLock() => AppLock.Read(store.Root);
    public void SaveLock(AppLock its) => its.Save(store.Root);
    public string? ChosenProgram(Provider app, bool isApp) => new ChosenPrograms(store.Root) is var all && isApp ? all.App(app) : all.Command(app);
    public (string Folder, bool IsChosen) UsualHome(Provider app) => (ChosenPrograms.FolderInUse(app), new ChosenPrograms(store.Root).Home(app) is not null);
    public void ChooseUsualHome(Provider app, string? folder) => new ChosenPrograms(store.Root).ChooseHome(app, folder, store.Saved());
    public void ChooseProgram(Provider app, bool isApp, string? file)
    {
        var all = new ChosenPrograms(store.Root);
        if (isApp) all.ChooseApp(app, file); else all.ChooseCommand(app, file);
    }
    public string? AppPlace(Provider app) => Apps.FindDesktop(app)?.Exe;
    public IReadOnlyList<CommandCopy> FindCommands(Provider app) => Commands.Find(app, CommandPath);
    /// Always in the Command Prompt: OmniGraft has to wait for its end, and Windows Terminal doesn't say when that is.
    public async Task UpdateCommandAsync(CommandCopy copy)
    {
        using var terminal = Process.Start(Commands.Updating(copy, CommandPath)) ?? throw new GraftException(Phrase.Of("The terminal didn’t open."));
        await terminal.WaitForExitAsync();
    }

    public async Task InstallCommandAsync(Provider app)
    {
        using var terminal = Process.Start(Commands.Installing(app, CommandPath)) ?? throw new GraftException(Phrase.Of("The terminal didn’t open."));
        await terminal.WaitForExitAsync();
    }
    public Task<(IReadOnlyDictionary<string, string> Newer, bool Complete)> NewerCommandsAsync(IReadOnlyList<CommandCopy> copies) => CommandNews.NewerAsync(copies, store.Root);

    /// For a terminal that OmniGraft opens, whose session goes on while OmniGraft is updated.
    private static string ToolIn(AccountStore store, Account account) => SessionProgram.For(store.Root, Tool(account));

    private static string Tool(Account account)
    {
        account.RefuseIfOnlyRead();
        var tool = CommandTool.Find(AppContext.BaseDirectory, Environment.GetEnvironmentVariable("PATH") ?? "")
            ?? throw new GraftException(Phrase.Of("The omnigraft command isn't installed, so a terminal can't be opened as this account.") + " " +
                                        Phrase.Of("Put omnigraft.exe in a folder on your PATH and try again."));
        Apps.Cli(account.Provider);
        return tool;
    }

    public ChatResume ResumeOf(Chat chat, string? folder = null) => ChatResume.WithCache(chat, folder);
    public string? ResumeCaution(Chat chat) => ChatResume.Caution(chat, DateTimeOffset.Now, store.All());
    public Func<Chat, Account?> WhoLists(IReadOnlyList<Account> accounts) => ChatResume.WhoLists(accounts);
    public ChatOwners OwnersOf(IReadOnlyList<Account> claudes) => ChatOwners.Of(claudes);

    public void Resume(Chat chat, string? folder = null, bool copy = false, Account? signer = null) => Opener.Resume(chat, folder, copy, signer);

    public string ResumeCommand(Chat chat)
    {
        var account = ChatResume.Current(chat, store.All());
        var there = TerminalOpener.FolderOf(chat);
        return CommandTool.ForPowerShell(Tool(account), account, there, ChatResume.Arguments(chat), ChatResume.IsKeptUnder(chat, there) ? null : chat.Id);
    }

    public void ShowFolder(Account account)
    {
        ShowLeftFolder(AccountFolder.Of(account));
    }

    public SpaceReport MeasureSpace(IReadOnlyList<Account> accounts, IProgress<SpaceReport> progress, CancellationToken cancel) => new Space(store).Measure(accounts, progress, cancel);
    public CleanResult DeleteCaches(Account account) => new Space(store).Clean(account);
    public void RecycleLeft(string folder) => store.RecycleLeft(folder);
    public void ShowLeftFolder(string folder)
    {
        if (!Directory.Exists(folder)) throw new GraftException(Phrase.Of($"{folder} is missing."));
        using var process = Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder } });
    }

    public StatusLineSetup? StatusLineOf(Account account)
    {
        if (!File.Exists(HookProgram)) throw new GraftException(Phrase.Of("The omnigraft command is missing from OmniGraft’s folder. Install OmniGraft again."));
        TokenChoices? choices = null;
        try { choices = TokenChoices.Load(store.Root); } catch (GraftException) { }
        return StatusLineSetup.Of(account, HookProgram, choices ?? new(), StatusLineSetup.FindGitBash(), DateTimeOffset.UtcNow);
    }
    public void ShowStatusLineFile(Account account)
    {
        var file = StatusLineSetup.FileOf(account)!;
        var folder = Path.GetDirectoryName(file)!;
        if (!Directory.Exists(folder)) throw new GraftException(Phrase.Of($"The folder isn’t there yet. Start {Apps.CliName(account.Provider)} once as this account, which makes it."));
        // Explorer has rules of its own for quotes.
        using var process = Process.Start(new ProcessStartInfo("explorer.exe", File.Exists(file) ? $"/select,\"{file}\"" : $"\"{folder}\""));
    }

    public bool HasBrowser(Account account) => OwnBrowser.Has(account);
    public bool HasWebSignIn(Account account) => OwnBrowser.Left(account).Count > 0;
    public string OpenBrowser(Account account, string? page = null) => OwnBrowser.Open(store, account, page);
    public (string Folder, bool IsNew) OnlineFolder(Account account) => OnlinePages.Prepare(store, account);

    private readonly Updates updates = new();
    public Task<string?> FindUpdate(bool withTests) => updates.FindAsync(withTests);
    public Task<string?> NewestVersion() => Releases.NewestAsync();
    public Task<IReadOnlyList<ServiceFault>?> ReadFaults(Provider app, CancellationToken cancel) => ServiceStatus.ReadAsync(app, cancel, throwsOffline: true);
    public bool Metered => Updates.IsMetered();
    public Task DownloadUpdate(Action<int> progress, CancellationToken cancel) => updates.DownloadAsync(progress, cancel);
    public bool HasUpdate() => updates.HasDownload();
    public void DropUpdate() => updates.Drop();
    public bool IsCommandInUse => IsCommandInUseBut([]);
    public bool IsCommandInUseBut(IReadOnlyList<int> these) => updates.IsInUse(Path.Combine(AppContext.BaseDirectory, "cli"), ConsoleHelper.Shared, p => !these.Contains(p)) || Updates.OthersRun(AppContext.BaseDirectory);
    public void InstallUpdateAfterExit(bool withWindow, bool byItself = false, bool minimized = false, bool behind = false)
    {
        var returns = ComesBack.Of(store.Root);
        if (withWindow) returns.Take(); else returns.Expect();
        try { updates.InstallAfterExit(withWindow, byItself, minimized, behind); }
        catch { returns.Take(); throw; }
    }

    public bool KeepWindow(LeftWindow? left)
    {
        if (left is not null) return LeftNote.Of(store.Root).Save(left);
        LeftNote.Of(store.Root).Drop();
        return true;
    }

    public void ComeBackWithWindow() => ComesBack.Of(store.Root).Want();

    private LastFigures Last { get; } = new(AccountStore.DefaultRoot);
    public IReadOnlyDictionary<string, Figures> LoadFigures() => Last.Load();
    public void SaveFigures(IReadOnlyDictionary<string, Figures> all) => Last.Save(all);
    public Dictionary<string, KnownPeople> LoadPeople() => new SignedAs(store.Root).Load();
    public void SavePeople(IReadOnlyDictionary<string, KnownPeople> people) => new SignedAs(store.Root).Save(people);
    public IReadOnlyList<AccountLink> LoadLastOpen() => new LastOpen(store.Root).Load();
    public void SaveLastOpen(IReadOnlyList<AccountLink> open) => new LastOpen(store.Root).Save(open);
    private LimitHistory History { get; } = new(AccountStore.DefaultRoot);
    public IReadOnlyList<LimitReading> LoadHistory(Account account) => History.Load(account);
    public void AddHistory(Account account, IReadOnlyList<LimitReading> readings) => store.WhileListed(account, () => History.Add(account, readings));
    public void ClearHistory(Account account) => History.Forget(account);
    public void ClearUnknownHistory(Account account, DateTimeOffset now, string? source) => store.WhileListed(account, () => History.ForgetUnknown(account, now, source));
    public void TrimHistory(DateTimeOffset now)
    {
        foreach (var account in store.All())
            try { store.WhileListed(account, () => History.Trim(account, now)); }
            // One file that is in use must not keep the others.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    private Subscriptions Subscribed { get; } = new(AccountStore.DefaultRoot);
    private ChatNotes Notes => field ??= new(store.Root);
    public IReadOnlyDictionary<string, ChatNote> LoadChatNotes() => Notes.Load();
    public IReadOnlyDictionary<string, ChatNote> ChangeChatNotes(IReadOnlyList<Chat> chats, Func<ChatNote, ChatNote> change) => Notes.Change(chats.Select(ChatNotes.KeyOf), change);
    public IReadOnlyList<Subscription> LoadSubscriptions() => Subscribed.Load();
    public void SaveSubscriptions(IReadOnlyList<Subscription> list) => Subscribed.Save(list);
    private PastNotices Notices => field ??= new(store.Root);
    public (IReadOnlyList<PastNotice> Notices, bool Whole, IReadOnlyList<Guid> LeftOut) LoadNotices(DateTimeOffset now) => Notices.Load(now);
    public void AddNotices(IReadOnlyList<PastNotice> notices, DateTimeOffset now) => Notices.Add(notices, now);
    public void RemoveNotices(IReadOnlySet<Guid> ids) => Notices.Remove(ids);
    public Task<int?> RunCommandAsync(string program, string arguments, LimitEvent what, CancellationToken cancel) => LimitCommand.RunAsync(program, arguments, what, cancel);
    public Settings LoadSettings()
    {
        var its = Settings.Load(store.Root);
        // At once, as a second start finds what the first one left here.
        if (its.ShowsGuide && !File.Exists(Settings.PathIn(store.Root))) try { its.Save(store.Root); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or GraftException) { }
        return its;
    }
    public void SaveSettings(Settings settings) => settings.Save(store.Root);

    /// Only when it is installed. A copy that was unpacked somewhere, or one with a folder of its own, must not take the links of the installed one.
    public void OfferLinks(bool on)
    {
        if (updates.IsInstalled && Environment.GetEnvironmentVariable("OMNIGRAFT_HOME") is null or "") LinkType.Sync(on, Environment.ProcessPath!);
    }

    public bool StartsWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue("OmniGraft") as string == StartCommand;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue("OmniGraft", StartCommand);
            else key.DeleteValue("OmniGraft", throwOnMissingValue: false);
        }
    }
}

/// <summary>Finds omnigraft.exe. This app has the same file name on Windows, so
/// only a console program counts.</summary>
internal static class CommandTool
{
    public static string? Find(string appFolder, string path) =>
        new[] { Path.Combine(appFolder, "cli"), Path.Combine(appFolder, "bin") }
            .Concat(path.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim('"', ' ')))
            .Where(Path.IsPathFullyQualified)
            .Select(folder => Path.Combine(folder, "omnigraft.exe"))
            .FirstOrDefault(IsConsoleProgram);

    /// Without the folder the whole line stops, or the tool would start wherever the terminal is.
    public static string ForPowerShell(string tool, Account account, string folder, IReadOnlyList<string> more, string? conversation = null) =>
        InPowerShell(tool, Run(account, more, conversation), folder);

    internal static string InPowerShell(string tool, string run, string folder) => $"Set-Location -LiteralPath {Quoted(folder)} -ErrorAction Stop; & {Quoted(tool)} {run}";

    internal static string InLinux(Account account) => Plain("linux", Providers.Key(account.Provider), account.Name);

    internal static string Temporary(Provider app) => Plain("temp", Providers.Key(app));

    /// The text is one word of plain signs there.
    internal static string Ask(Account account, string prompt) => Plain(ToolHelp.Command, Providers.Key(account.Provider), account.Name, ToolHelp.Written(prompt));

    internal static string Login(Account account, string? region = null) =>
        Plain(["login", Providers.Key(account.Provider), account.Name, .. region is null ? Array.Empty<string>() : ["--region", region]]);

    /// What our own command is told. The folder can come from a conversation, so it is never part of this text.
    /// With a conversation, our command looks up where its record is, so that no path comes into it either.
    internal static string Run(Account account, IReadOnlyList<string> more, string? conversation, bool copy = false, Account? signer = null)
    {
        string[] words = conversation is not null ? ["resume", Providers.Key(account.Provider), account.Name, conversation, .. copy ? ["--copy"] : Array.Empty<string>(), .. signer is null ? Array.Empty<string>() : ["--as", signer.Name]] : ["run", Providers.Key(account.Provider), account.Name, .. more.Count > 0 ? ["--", .. more] : more];
        return Plain(words);
    }

    /// A word for Claude Code can have the = of an option in it.
    internal static string Run(Account account, TerminalLink link) => link.Arguments.All(a => a.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '='))
        ? $"{Run(account, [], null)} -- {string.Join(' ', link.Arguments)}" : throw new GraftException(Phrase.Of("This link can’t be opened."));

    /// Only plain words, which mean the same to every terminal.
    private static string Plain(params string[] words) =>
        words.All(w => w.Length > 0 && w.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) ? string.Join(' ', words)
            : throw new GraftException(Phrase.Of("The name of this account can’t be used in a command."));

    private static string Quoted(string text) => Commands.Quoted(text);

    public static bool IsConsoleProgram(string exe) => Commands.IsConsoleProgram(exe);
}

internal static class Problem
{
    /// The message for the person: our own words when we have them, a plain fallback otherwise.
    public static string Describe(Exception e, string fallback)
    {
        if (IsNew(e)) Failed?.Invoke(e);
        return Words(e, fallback);
    }

    /// For the log. Nearly everything that goes wrong is told through here.
    internal static Action<Exception>? Failed { get; set; }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Exception, object> seen = [];

    /// A message is worded again when names are hidden, and that is no new problem. False from the second time on.
    internal static bool IsNew(Exception e) => seen.TryAdd(e, e.GetType());

    private static string Words(Exception e, string fallback) => e switch
    {
        GraftException => HiddenNames.Said(e.Message, fallback),
        UnauthorizedAccessException => $"{fallback} {Phrase.Of("Windows denied access to a file it needs.")}",
        Win32Exception windows => $"{fallback} {Phrase.Of($"Windows said: {Files.Reason(windows)}")}",
        IOException => HiddenNames.Said(e.Message, "") is { Length: > 0 } said ? $"{fallback} {Phrase.Of($"Windows said: {said}")}" : fallback,
        _ => fallback,
    };
}
