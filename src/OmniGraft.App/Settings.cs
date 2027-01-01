using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using OmniGraft.Core;

namespace OmniGraft.App;

[JsonConverter(typeof(JsonStringEnumConverter<Theme>))]
internal enum Theme { System, Light, Dark }

/// <summary>The person's choices, in settings.json beside accounts.json.</summary>
internal sealed partial class Settings
{
    internal static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public static readonly int[] AlertChoices = [0, 5, 10, 20], HoldChoices = [0, 10, 20, 30, 50];
    public const string LowestLimit = "lowest";
    public const int OnlyByHand = 0, WhenShown = -1;
    public static readonly int[] RefreshChoices = [5, 10, 15, 30, 60, WhenShown, OnlyByHand];

    /// Alert when less than this percentage is left. 0 turns every alert about limits off.
    public int AlertBelow { get; set; } = 10;
    /// Minutes between two readings of an account's usage, or one of the two choices above.
    public int RefreshEvery { get; set; } = 10;
    /// Accounts that are read more or less often than that.
    public List<OwnPace> OwnPaces { get; set; } = [];
    /// Reads open accounts every few minutes, however long the others wait.
    public bool OpenOnesMoreOften { get; set; } = true;
    /// How much is written into the log for problems.
    public LogDetail LogDetail { get; set; } = LogDetail.Problems;
    /// Saves each reading of a limit, to draw the past ones.
    public bool KeepHistory { get; set; } = true;
    public SortBy Sort { get; set; }
    public Layout Layout { get; set; }
    /// Shows the limits of an account that several entries are signed in to at one of them only.
    public bool ListOnce { get; set; } = true;
    /// Shows limits as rings instead of bars.
    public bool Rings { get; set; }
    /// Apps left out of the list and the checks.
    public List<Provider> HiddenApps { get; set; } = [];
    /// Every app, in the order the person wants.
    public List<Provider> AppOrder { get; set; } = [.. Enum.GetValues<Provider>()];
    /// The order, names and visibility of limits, where the person changed them.
    public List<LimitChoice> Limits { get; set; } = [];
    public bool TightestFirst { get; set; }
    public static readonly int[] RedChoices = [5, 10, 20], AmberChoices = [0, 20, 30, 50];
    /// What was changed while no window ran, or while this file couldn't be read, and when, for SyncModel.
    public Dictionary<string, long> MadeByCommand { get; set; } = [];
    /// Bars turn red, and then amber, below these percentages. 0 means never.
    public int RedBelow { get; set; } = 10;
    public int AmberBelow { get; set; } = 30;
    public bool AlertWhenUsedUp { get; set; } = true;
    public bool AlertWhenBack { get; set; } = true;
    /// Levels of their own for accounts, and for limits of a day or more.
    public List<OwnLevel> OwnLevels { get; set; } = [];
    public bool AlertWhenTooFast { get; set; }
    public bool AlertWhenMuchLeft { get; set; }
    public bool AlertBeforeExpiry { get; set; }
    public bool AlertBeforeSignInEnds { get; set; } = true;
    public bool AlertWhenResetEarly { get; set; }
    public bool AlertWhenWorthChanges { get; set; }
    /// The sound of the other notifications: "" for that of Windows, Silent, or one of WindowsSounds.
    public string LimitSound { get; set; } = "";
    public bool MuteSounds { get; set; }
    /// Minutes after midnight.
    public bool QuietAtNight { get; set; }
    public int QuietFrom { get; set; } = 22 * 60;
    public int QuietTo { get; set; } = 7 * 60;
    /// Notifications that wait for the end of the quiet hours.
    public List<HeldNotice> Held { get; set; } = [];
    /// Apps whose notifications aren't shown at all.
    public List<Provider> MutedApps { get; set; } = [];
    /// Notifications say only that there is news.
    public bool HideDetails { get; set; }
    /// Keeps a list of the last notifications, in a file of its own.
    public bool KeepNotices { get; set; } = true;
    /// Holds notifications about limits back while OmniGraft is in front.
    public bool QuietInFront { get; set; }
    /// The path of the person's own sound for them, also while another one is chosen.
    public string LimitSoundFile { get; set; } = "";
    /// The person's own program for limit events. It is chosen in the window only: no file, link or option brings one.
    public bool RunsCommand { get; set; }
    public string CommandProgram { get; set; } = "";
    /// One on each line.
    public string CommandArguments { get; set; } = "";
    /// Both off at first, because they read the records of the sessions all the time.
    public bool AlertWhenAgentWaits { get; set; }
    public bool AlertWhenAgentIsDone { get; set; }
    /// Dots on the taskbar buttons of the windows they run in.
    public bool MarkAgents { get; set; }
    /// The conversation on screen, at the icon by the clock.
    public bool NameOnScreen { get; set; }
    public bool WarnOfSecrets { get; set; }
    public bool WarnOfRunaways { get; set; }
    /// Dollars an hour, 0 for never.
    public int WarnOfCost { get; set; }
    /// What has to be left for a helper agent to start without a question, in percent. 0 for never.
    public int HoldAgentsBelow { get; set; }
    /// One on each line.
    public string WarnOfWords { get; set; } = "";
    /// The sound of notifications about agents: "" for that of Windows, Silent, or the path of a .wav file.
    public string AgentSound { get; set; } = "";
    public const string Silent = "none";
    /// Opens the accounts again that an update of their app closed.
    public bool ReopenAfterUpdate { get; set; } = true;
    /// Updates Claude while nothing of it is at work in any account, instead of its own updates.
    public bool UpdateClaudeQuietly { get; set; }
    /// Reads the makers' public status pages.
    public bool ShowFaults { get; set; } = true;
    public bool CheckForUpdates { get => field && !IsOnlyForNow(); set { field = value; Choose(); } } = true;
    public bool DownloadUpdates { get => field && !IsOnlyForNow(); set { field = value; Choose(); } } = true;
    /// Off until the person wants it: the installer isn't signed, and OmniGraft restarts for it.
    public bool InstallUpdates { get => field && !IsOnlyForNow(); set { field = value; Choose(); } }
    public const int OnlyWhenAsked = -1;
    /// Days between two checks for a new version. 0 is at each start and every few minutes. Whether there are any at all is CheckForUpdates.
    public static readonly int[] UpdateChoices = [0, 1, 7];
    public int UpdatesEvery { get; set { field = value; Choose(); } }
    /// Looks less often at what goes on, see Pace.
    public bool LowResources { get; set; }
    /// The processor draws the windows, for a graphics card that does it wrong.
    public bool NoGraphicsCard { get; set; }
    /// Also versions that aren't out for everybody yet.
    public bool TestVersions { get; set; }
    /// The one in FoundVersion came with that choice, so without it nobody offers it.
    public bool FoundWithTests { get; set; }
    /// When GitHub answered last.
    public DateTimeOffset? UpdatesChecked { get; set; }
    /// The newer version of that answer, unless it was skipped. It is offered at each start without asking anybody, until it is installed. "" for none.
    public string FoundVersion { get; set; } = "";
    /// The version that the person doesn't want. "" for none.
    public string SkippedVersion { get; set; } = "";
    public bool ToldAboutTray { get; set; }
    /// The X ends OmniGraft instead of hiding its window.
    public bool QuitOnClose { get; set; }
    /// A click on the icon by the clock opens the window instead of the panel.
    public bool ClickOpensWindow { get; set; }
    /// Shows the window when Windows starts OmniGraft.
    public bool ShowAtSignIn { get; set; }
    /// Opens the accounts that were open when Windows ended, once it starts OmniGraft.
    public bool ReopenAfterRestart { get; set; }
    /// The name and the icon of an account on the window of its app.
    public bool NameWindows { get; set; } = true;
    /// Where the window was, the page that was open in it, and which accounts it listed, as MainModel.Shown has it.
    public WindowPlace? WindowPlace { get; set; }
    public string LastPage { get; set; } = "";
    /// The screen on which the window opens. Null for the one where it was last.
    public ScreenSpot? OpenOn { get; set; }
    /// The pages that were in a window of their own, and where each of these windows was, also of one that is closed. By the name of the page.
    public List<string> OutPages { get; set; } = [];
    public Dictionary<string, WindowPlace> PagePlaces { get; set; } = [];
    public string Listed { get; set; } = nameof(Filter.All);
    /// The version whose changes the person has seen.
    public string NewsSeen { get; set; } = "";
    /// The setup guide is open above the accounts. Only a first start opens it by itself, and it stays until the person closes it.
    public bool ShowsGuide { get; set; }
    /// The version that OmniGraft closed for to install. The next start says so if that failed.
    public string Installing { get; set; } = "";
    /// The version that was installed without asking last. When that fails, it isn't tried again by itself.
    public string QuietTried { get; set; } = "";
    /// The same for Claude, and since when a newer one of it waits.
    public string ClaudeTried { get; set; } = "";
    public DateTimeOffset? ClaudeWaitsSince { get; set; }
    /// The offer to take the links of Claude was answered, and those for ChatGPT and Antigravity below, or they were turned on or off by hand. It doesn't come back.
    public bool LinksAnswered { get; set; }
    public bool ChatGptLinksAnswered { get; set; }
    public bool AntigravityLinksAnswered { get; set; }
    public bool ClaudeCodeLinksAnswered { get; set; }
    /// The version that the person wants to be asked about later, and since when. "" for none.
    public string RemindOf { get; set; } = "";
    public DateTimeOffset? RemindSince { get; set; }
    /// The sessions of agents that finished and weren't looked at when OmniGraft closed for an update, by their keys. The next start marks their windows again.
    public List<string> Finished { get; set; } = [];
    public Theme Theme { get; set; }
    public Accent Accent { get; set; }
    public Scheme Scheme { get; set; }
    /// Colours of the person's own as #RRGGBB, for Scheme.Own. "" is the original one.
    public string OwnPage { get; set; } = "";
    public string OwnAccent { get; set; } = "";
    public WindowBack WindowBack { get; set; }
    /// Colours of limits and charts that more people can tell apart.
    public bool ClearColours { get; set; }
    /// The language of the windows, such as "ar". "" is that of Windows, and "en" English. It holds from the next start.
    public string Language { get; set; } = "";
    public ClockFormat Clock { get; set; }
    /// MainModel.NumberForm reads it, as a later version can have more of them.
    public NumberForm NumberForm { get; set; }
    /// The name of a font, or "" for the original one. It stays when that font is removed, and holds again when it is back.
    public string? Font { get; set; } = "";
    public LineSpace LineSpace { get; set; }
    public static readonly int[] ZoomChoices = [80, 90, 100, 110, 125, 150, 175, 200];
    /// How large everything is, in percent of the text size of Windows.
    public int Zoom { get; set; } = 100;
    /// Shows how much of a limit is used instead of how much is left.
    public bool ShowUsed { get; set; }
    /// Shows how long until a reset instead of its time.
    public bool ShowCountdown { get; set; }
    public bool ShowPace { get; set; } = true;
    /// The days on which the person doesn't work, for today's share of a limit. None at first: weekends differ between countries, and the pace counts every day too.
    public List<DayOfWeek> DaysOff { get; set; } = [];
    public bool HideEmails { get => field || IsOnlyForNow(); set { field = value; Choose(); } }
    /// The names of the accounts too, with their tags and notes. Apart from the other, which is what to go back to, and which an older version knows.
    public bool HideNames { get => field || IsOnlyForNow(); set { field = value; Choose(); } }
    /// Without this, there is no button for conversations, and none is opened.
    public bool ShowConversations { get; set; } = true;
    /// Keeps copies of conversations that Claude Code deletes soon.
    public bool KeepOldChats { get; set; }
    /// Keeps the PC awake while agents work.
    public bool AwakeForAgents { get; set; }
    /// How the list of conversations is grouped. Nothing else about it is saved.
    public GroupBy GroupChats { get; set; } = GroupBy.Date;
    /// The pages of the menu by name: all of them in the person's order, or none for the original one, and those hidden from the menu. MenuPages reads both.
    public List<string> PageOrder { get; set; } = [];
    public List<string> HiddenPages { get; set; } = [];
    /// The same for the menu of the icon by the clock. TrayMenu reads both.
    public List<string> TrayMenuOrder { get; set; } = [];
    public List<string> HiddenTrayItems { get; set; } = [];
    /// The panel by the clock.
    public PanelGrouping PanelGrouping { get; set; }
    public PanelSize PanelSize { get; set; }
    /// What the icon by the clock shows: "" for the logo, LowestLimit, one account's key, or SeveralAccounts.
    public string TrayShows { get; set; } = "";
    public const string SeveralAccounts = "several";
    public const string InFront = "front";
    /// Begins the text at the icon and its menu with the account whose window is in front.
    public bool NameInFront { get; set; }
    public TrayStyle TrayStyle { get; set; }
    /// The service's own name of the limit it shows, or "" for the one with the least left.
    public string TrayLimit { get; set; } = "";
    /// The keys of the accounts that have an icon each. None stands for the first ones in the list.
    public List<string> TrayAccounts { get; set; } = [];
    /// The small window with limits: whether it is on screen, whether it stays above others, where it was, and its limits. None stands for the lowest of each account.
    public bool ShowMini { get; set; }
    public bool MiniOnTop { get; set; } = true;
    public MiniPlace? MiniPlace { get; set; }
    /// Only for this PC, like the places of windows.
    public List<DeskWidget> DeskWidgets { get; set; } = [];
    public List<MiniLimit> MiniLimits { get; set; } = [];
    /// As rings at the edge: at which one, a place on the screen that was chosen, and whether they slide away. No place stands for the main screen.
    public MiniForm MiniForm { get; set; }
    public ScreenSpot? MiniScreen { get; set; }
    public bool MiniSlides { get; set; }
    public RingSize MiniRingSize { get; set; }
    public RingLook MiniRingLook { get; set; }
    /// Shows usage from any program, such as Ctrl+Shift+U. "" for off.
    public string UsageKey { get; set; } = "";
    /// Shows the window from any program, or hides it. "" for off.
    public string OpenKey { get; set; } = "";
    /// The keys that the person chose for a KeyAction in place of the original ones. "" for none.
    public Dictionary<string, string> Keys { get; set; } = [];
    /// The window stays above others, or has no button in the taskbar.
    public bool WindowOnTop { get; set; }
    public bool OutOfTaskbar { get; set; }
    /// No icon by the clock. The window then stays in the taskbar.
    public bool HideTrayIcon { get; set; }
    /// The features beside which the person answered whether OmniGraft should start with Windows, as StartFeature has them.
    public List<string> StartAnswered { get; set; } = [];
    /// Which warnings before something risky were accepted, on this PC only.
    public List<string> AcceptedRisks { get; set; } = [];
    /// The conversations that were held here when the chat window closed. Only where they are, and nothing of what was said.
    public List<OpenTalk> OpenTalks { get; set; } = [];
    /// Whether an assistant that is connected may also open and close accounts and ask agents. The name is in McpControl too.
    public bool ControlByPrograms { get; set; }
    /// Whether an agent that they ask may also change files. The name is in McpControl too.
    public bool ChangesByPrograms { get; set; }
    /// Whether it may also search past conversations. The name is in McpMemory too.
    public bool MemoryForPrograms { get; set; }
    /// Whether devices that were added may see the limits in the same network.
    public bool PhonePage { get; set; }
    /// Alerts already shown: account and limit, with the reset time of that window.
    public Dictionary<string, DateTimeOffset?> Alerted { get; set; } = [];

    public DictationSettings Dictation { get; set; } = new();

    /// Makes the marks in a calendar file the person's own. Empty until the first file is saved.
    public string CalendarId { get; set; } = "";
    /// The budget warning already shown: its month and amount.
    public string BudgetTold { get; set; } = "";
    /// The same for the hours: the days and weeks whose end was told.
    public string HoursTold { get; set; } = "";

    /// Makes a small backup of the choices and the list of accounts once a day, when something changed.
    public bool BackUpDaily { get; set; } = true;

    public static Settings Load(string root)
    {
        // Nothing is new to somebody who has only just installed it.
        try { return From(Read(root, waits: true)); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return new() { NewsSeen = MainModel.VersionNumber, ShowsGuide = IsFirstStart(root) }; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return Unread(root, e is JsonException); }
    }

    /// Whoever used OmniGraft before has something in its folder, also when the settings are lost.
    private static bool IsFirstStart(string root)
    {
        try { return Erase.IsUnused(root); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// With every choice checked. One that is missing or wrong is as at the beginning.
    internal static Settings From(JsonObject saved)
    {
        var settings = new Settings();
        saved = NewerChoices.Joined(saved);
        SettingsFile.UpToDate(saved);
        // One by one, so that a choice from another version costs only itself.
        foreach (var property in typeof(Settings).GetProperties().Where(p => p.CanWrite))
            try
            {
                if (saved[property.Name] is { } value) property.SetValue(settings, value.Deserialize(property.PropertyType, Json));
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException) { }
        if (saved.ContainsKey(nameof(Offline)) && saved[nameof(Offline)] is null) settings.LeaveOffline();
        if (!AlertChoices.Contains(settings.AlertBelow)) settings.AlertBelow = 10;
        if (!HoldChoices.Contains(settings.HoldAgentsBelow)) settings.HoldAgentsBelow = 0;
        if (!RefreshChoices.Contains(settings.RefreshEvery)) settings.RefreshEvery = 10;
        if (!RedChoices.Contains(settings.RedBelow)) settings.RedBelow = 10;
        if (!AmberChoices.Contains(settings.AmberBelow)) settings.AmberBelow = 30;
        settings.Dictation = DictationSettings.Checked(settings.Dictation);
        LowUsage.MoveMarks(settings);
        settings.BudgetTold ??= "";
        settings.HoursTold ??= "";
        settings.MadeByCommand ??= [];
        settings.TrayLimit ??= "";
        settings.TrayAccounts = (settings.TrayAccounts ?? []).Where(a => a is { Length: > 0 }).Distinct().ToList();
        if (!Enum.IsDefined(settings.TrayStyle)) settings.TrayStyle = TrayStyle.Number;
        settings.Installing ??= "";
        settings.AcceptedRisks = (settings.AcceptedRisks ?? []).Where(r => r is { Length: > 0 }).Distinct().ToList();
        // A backup from another PC doesn't turn it on where nobody read the warning.
        settings.OpenTalks = (settings.OpenTalks ?? []).Where(t => t is { Account.Key.Length: > 0, Id.Length: > 0, Folder: not null } && Enum.IsDefined(t.Mode)).DistinctBy(t => (t.Account, t.Id)).Take(LiveDesk.MostTabs).ToList();
        settings.ControlByPrograms &= settings.AcceptedRisks.Contains($"{Risk.Control}");
        settings.ChangesByPrograms &= settings.ControlByPrograms && settings.AcceptedRisks.Contains($"{Risk.Change}");
        settings.MemoryForPrograms &= settings.AcceptedRisks.Contains($"{Risk.Memory}");
        settings.PhonePage &= settings.AcceptedRisks.Contains($"{Risk.Phone}");
        settings.StartAnswered = (settings.StartAnswered ?? []).Where(f => f is { Length: > 0 }).Distinct().ToList();
        if (!Enum.IsDefined(settings.ProxyUse)) settings.ProxyUse = ProxyUse.Windows;
        (settings.ProxyAddress, settings.ProxyExcept, settings.ProxyUser, settings.ProxyPassword) = (settings.ProxyAddress ?? "", settings.ProxyExcept ?? "", settings.ProxyUser ?? "", settings.ProxyPassword ?? "");
        settings.QuietTried ??= "";
        settings.ClaudeTried ??= "";
        settings.RemindOf ??= "";
        settings.Finished = (settings.Finished ?? []).Where(k => k is { Length: > 0 }).ToList();
        settings.SkippedVersion ??= "";
        settings.FoundVersion ??= "";
        settings.CalendarId ??= "";
        if (!UpdateChoices.Contains(settings.UpdatesEvery)) settings.UpdatesEvery = 0;
        settings.AgentSound ??= "";
        settings.WarnOfWords ??= "";
        settings.OwnPaces = (settings.OwnPaces ?? []).Where(p => p is { Account: not null } && RefreshChoices.Contains(p.Every)).ToList();
        settings.OwnLevels = (settings.OwnLevels ?? []).Where(l => l is { Account: not null } && Levels.Choices.Contains(l.Below)).ToList();
        if (settings.LimitSound is null || !WindowsSounds.IsKnown(settings.LimitSound)) settings.LimitSound = "";
        settings.LimitSoundFile ??= "";
        if (settings.LimitSound == WindowsSounds.Own && settings.LimitSoundFile.Length == 0) settings.LimitSound = "";
        // The window offers every half hour.
        if (settings.QuietFrom is < 0 or >= 1440 || settings.QuietFrom % 30 != 0) settings.QuietFrom = 22 * 60;
        if (settings.QuietTo is < 0 or >= 1440 || settings.QuietTo % 30 != 0) settings.QuietTo = 7 * 60;
        settings.Held = (settings.Held ?? []).Where(h => h is { Title: not null, Text: not null } && Enum.IsDefined(h.About) && h.Back is null or { Whose: not null, Limits: not null, Of: not null } && h.Times?.Contains(null!) != true)
            .Select(h => h.App is { } app && !Enum.IsDefined(app) ? h with { App = null } : h).Select(h => h.Back is { Whose: null } or { Limits: null } ? h with { Back = null } : h).ToList();
        settings.MutedApps = (settings.MutedApps ?? []).Where(Enum.IsDefined).Distinct().ToList();
        // One wrong day costs only itself. The command reads them in the same way.
        settings.DaysOff = [.. DailyShare.DaysOffIn(saved)];
        settings.CommandProgram ??= "";
        settings.CommandArguments ??= "";
        settings.WarnOfCost = Math.Clamp(settings.WarnOfCost, 0, 1000);
        settings.HiddenApps = (settings.HiddenApps ?? []).Where(Enum.IsDefined).Distinct().ToList();
        // An app that OmniGraft got since then comes last.
        settings.AppOrder = (settings.AppOrder ?? []).Where(Enum.IsDefined).Union(Enum.GetValues<Provider>()).ToList();
        settings.Limits = (settings.Limits ?? []).Where(l => l is { Name.Length: > 0 }).DistinctBy(l => (l.App, l.Name)).ToList();
        settings.MiniLimits = (settings.MiniLimits ?? []).Where(l => l is { Account.Length: > 0, Limit.Length: > 0 }).Distinct().ToList();
        if (settings.MiniPlace is { IsUsable: false }) settings.MiniPlace = null;
        settings.DeskWidgets = [.. (settings.DeskWidgets ?? []).Where(w => w is { IsUsable: true }).DistinctBy(w => w.Id).Take(App.DeskWidgets.Most)];
        if (settings.MiniScreen is { IsUsable: false }) settings.MiniScreen = null;
        if (!Enum.IsDefined(settings.MessageService)) settings.MessageService = MessageService.Ntfy;
        (settings.MessageServer, settings.MessageChat, settings.MessageSecret) = (settings.MessageServer ?? "", settings.MessageChat ?? "", settings.MessageSecret ?? "");
        if (!Enum.IsDefined(settings.MiniForm)) settings.MiniForm = MiniForm.Window;
        if (!Enum.IsDefined(settings.MiniRingSize)) settings.MiniRingSize = RingSize.Medium;
        if (!Enum.IsDefined(settings.MiniRingLook)) settings.MiniRingLook = RingLook.Figures;
        if (settings.WindowPlace is { IsUsable: false }) settings.WindowPlace = null;
        settings.LastPage ??= "";
        if (settings.OpenOn is { IsUsable: false }) settings.OpenOn = null;
        // Only by name, as Parse would also take a number, and so open a page twice.
        var pages = Enum.GetNames<Place>();
        settings.OutPages = (settings.OutPages ?? []).Where(pages.Contains).Distinct().ToList();
        settings.PagePlaces = (settings.PagePlaces ?? []).Where(p => pages.Contains(p.Key) && p.Value is { IsUsable: true }).ToDictionary();
        if (settings.Listed is not ['#', _, ..] && !Enum.GetNames<Filter>().Contains(settings.Listed)) settings.Listed = nameof(Filter.All);
        settings.UsageKey = KeyCombination.Parse(settings.UsageKey)?.ToString() ?? "";
        settings.OpenKey = KeyCombination.Parse(settings.OpenKey)?.ToString() is { } open && open != settings.UsageKey ? open : "";
        settings.Keys = AppKeys.Checked(settings.Keys);
        if (!Enum.IsDefined(settings.Sort)) settings.Sort = SortBy.MyOrder;
        if (!Enum.IsDefined(settings.Layout)) settings.Layout = Layout.Full;
        if (!Enum.IsDefined(settings.GroupChats)) settings.GroupChats = GroupBy.Date;
        settings.PageOrder = (settings.PageOrder ?? []).Where(p => p is { Length: > 0 }).Distinct().ToList();
        settings.HiddenPages = (settings.HiddenPages ?? []).Where(p => p is { Length: > 0 }).Distinct().ToList();
        settings.TrayMenuOrder = (settings.TrayMenuOrder ?? []).Where(i => i is { Length: > 0 }).Distinct().ToList();
        settings.HiddenTrayItems = (settings.HiddenTrayItems ?? []).Where(i => i is { Length: > 0 }).Distinct().ToList();
        if (!Enum.IsDefined(settings.PanelGrouping)) settings.PanelGrouping = PanelGrouping.App;
        if (!Enum.IsDefined(settings.PanelSize)) settings.PanelSize = PanelSize.Roomy;
        if (!Enum.IsDefined(settings.LogDetail)) settings.LogDetail = LogDetail.Problems;
        if (!Enum.IsDefined(settings.Theme)) settings.Theme = Theme.System;
        if (!Enum.IsDefined(settings.Accent)) settings.Accent = Accent.Windows;
        if (!Enum.IsDefined(settings.Scheme)) settings.Scheme = Scheme.Original;
        (settings.OwnPage, settings.OwnAccent) = (Shade.Clean(settings.OwnPage), Shade.Clean(settings.OwnAccent));
        if (!Enum.IsDefined(settings.WindowBack)) settings.WindowBack = WindowBack.Windows;
        if (!ZoomChoices.Contains(settings.Zoom)) settings.Zoom = 100;
        if (!Enum.IsDefined(settings.Clock)) settings.Clock = ClockFormat.Windows;
        return settings;
    }

    internal JsonObject ToJson() => WithOffline((JsonObject)JsonSerializer.SerializeToNode(this, Json)!);

    internal static string PathIn(string root) => SettingsFile.PathIn(root);
}
