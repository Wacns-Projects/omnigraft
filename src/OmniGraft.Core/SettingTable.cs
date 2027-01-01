using System.Text.Json;
using System.Text.Json.Nodes;

namespace OmniGraft.Core;

/// <summary>One of the values that the window offers: the word for it in a terminal, and how settings.json has it.</summary>
/// <param name="About">What it means, where the word alone doesn't say.</param>
public sealed record SettingValue(string Word, string Json, string About = "")
{
    public JsonNode Node => JsonNode.Parse(Json)!;
}

/// <summary>A choice of the Settings page that can be made in a terminal too.</summary>
/// <param name="Property">Its name in settings.json.</param>
/// <param name="Standard">The word for how it is at the beginning.</param>
public sealed record Setting(string Name, string Property, string Group, string Title, IReadOnlyList<SettingValue> Values, string Standard)
{
    /// Why it can't be chosen now, as it is greyed out in the window then.
    public Func<JsonObject, string?>? Needs { get; init; }
    /// What to know before it gets this value. It has to be confirmed.
    public (string Word, string Text)? Warning { get; init; }

    /// What else the window changes with it, or would lose without it.
    public Action<JsonObject, SettingValue>? Along { get; init; }

    public SettingValue? Find(string word) => Values.FirstOrDefault(v => v.Word.Equals(word, StringComparison.OrdinalIgnoreCase));

    /// The value in the file. One that is missing or wrong counts as at the beginning, as in the window.
    public SettingValue In(JsonObject own)
    {
        // Whether to stay offline wasn't chosen yet after a damaged file, and until then nothing connects.
        if (Property == "Offline" && own.ContainsKey(Property) && own[Property] is null) return Find("on")!;
        var saved = own[Property]?.ToJsonString();
        return Values.FirstOrDefault(v => v.Json == saved) ?? Find(Standard)!;
    }

    public string? Refusal(JsonObject own, SettingValue value) => Needs?.Invoke(own)
        ?? (Property == "ProxyUse" && value.Word == "own" && OwnProxy.Read(own["ProxyAddress"] is JsonValue its && its.TryGetValue(out string? address) ? address : "").Problem is not null
            ? "Your own proxy has no address yet. Set it up in OmniGraft: Settings, Windows and updates, Internet." : null);

    public string? WarningFor(SettingValue value) => Warning is { } its && its.Word == value.Word ? its.Text : null;
}

/// <summary>The choices that can be made in a terminal, in the groups and the order of the Settings page. What isn't here can only be chosen in the window: lists and orders, levels for
/// each account, sounds, colours and a picture of the person's own, fonts, screens, keys, dictation, the address of a proxy, starting with Windows, the same settings on several PCs, as that needs a folder and a look at what would change, and above all a program of the person's own.</summary>
public static class SettingTable
{
    private static readonly SettingValue[] Switch = [new("on", "true"), new("off", "false")];
    private static SettingValue[] Percent(params int[] levels) => [.. levels.Select(l => new SettingValue(l == 0 ? "never" : $"{l}", $"{l}", l == 0 ? "" : $"below {l}%"))];
    /// Every half hour, as the window offers them.
    private static readonly SettingValue[] Times = [.. Enumerable.Range(0, 48).Select(i => new SettingValue($"{i / 2:00}:{i % 2 * 30:00}", $"{i * 30}"))];
    private static SettingValue Word(string word, string saved, string about = "") => new(word, JsonSerializer.Serialize(saved), about);

    private static bool Is(JsonObject own, string property) => All.First(s => s.Property == property).In(own).Word == "on";
    private static string? NeedsConversations(JsonObject own) => Is(own, "ShowConversations") ? null : "This needs conversations. Turn them on first: omnigraft settings conversations on";
    private static string? NeedsOriginal(JsonObject own) => All.First(s => s.Property == "Scheme").In(own).Word == "original" ? null : "The colour scheme has an accent colour of its own. To choose this one, run first: omnigraft settings colour-scheme original";
    private static string? NeedsIcon(JsonObject own) => Is(own, "HideTrayIcon") ? "This needs the icon by the clock. Show it first: omnigraft settings hide-tray-icon off" : null;
    private static string? NeedsAlerts(JsonObject own) =>
        own["AlertBelow"]?.ToJsonString() == "0" && !(own["OwnLevels"] is JsonArray levels && levels.Any(l => l is JsonObject its && its["Below"] is JsonValue below && below.TryGetValue(out string? text) && text != "0"))
            ? "This needs notifications about low limits. Choose a level first, such as: omnigraft settings alert-below 10" : null;
    private static string? NeedsNight(JsonObject own) => Is(own, "QuietAtNight") ? null : "This needs quiet hours. Turn them on first: omnigraft settings quiet-hours on";

    private static string? NeedsHistory(JsonObject own) => own["KeepHistory"]?.ToJsonString() == "false" ? "This needs the history of limits. Turn it on first: omnigraft settings history on" : null;

    private static Setting One(string name, string property, string group, string title, IReadOnlyList<SettingValue> values, string standard, Func<JsonObject, string?>? needs = null) =>
        new(name, property, group, title, values, standard) { Needs = needs };

    private const string Look = "Look", Limits = "Limits", Notices = "Notifications", Chats = "Conversations", Agents = "Agents", Files = "Accounts and files", Backup = "Backup and reset",
        Windows = "Windows and updates", Help = "Help and about";

    public static IReadOnlyList<Setting> All { get; } =
    [
        One("theme", "Theme", Look, "Theme", [Word("system", "System", "same as Windows"), Word("light", "Light"), Word("dark", "Dark")], "system"),
        One("colour-scheme", "Scheme", Look, "Colour scheme", [new("original", "0"), new("sea", "1"), new("forest", "2"), new("dusk", "3"), new("sand", "4"), new("slate", "5"), new("own", "6", "the colours you chose in the window")], "original"),
        One("accent", "Accent", Look, "Accent colour", [new("windows", "0", "same as Windows"), new("blue", "1"), new("teal", "2"), new("violet", "3"), new("grey", "4")], "windows", NeedsOriginal),
        One("clear-colours", "ClearColours", Look, "Colours that are easier to tell apart", Switch, "off"),
        One("window-background", "WindowBack", Look, "Window background", [new("windows", "0", "same as Windows"), new("see-through", "1"), new("solid", "2", "one colour"), new("picture", "3", "the one you chose in the window")], "windows"),
        One("line-spacing", "LineSpace", Look, "Line spacing", [new("normal", "0"), new("wide", "1"), new("extra-wide", "2")], "normal"),
        One("times", "Clock", Look, "Show times in", [new("windows", "0", "same as Windows"), new("24h", "1"), new("12h", "2", "with AM and PM")], "windows"),
        One("numbers", "NumberForm", Look, "Show numbers as", [new("windows", "0", "same as Windows"), new("comma-point", "1", "1,234.56"), new("point-comma", "2", "1.234,56"), new("space-comma", "3", "1 234,56"), new("apostrophe-point", "4", "1'234.56")], "windows"),
        One("name-in-front", "NameInFront", Look, "Name the account in front", Switch, "off", NeedsIcon),
        One("panel-groups", "PanelGrouping", Look, "Groups in the panel by the clock", [Word("app", "App"), Word("tag", "Tag"), Word("nothing", "Nothing")], "app"),
        One("panel-size", "PanelSize", Look, "Size of the panel by the clock", [Word("roomy", "Roomy"), Word("compact", "Compact")], "roomy"),
        One("mini-window", "ShowMini", Look, "Keep limits on screen", Switch, "off"),
        One("mini-as", "MiniForm", Look, "Show the mini window as", [new("window", "0"), new("left-edge", "1", "rings at the left edge"), new("right-edge", "2", "rings at the right edge"), new("top-edge", "3", "rings at the top edge"), new("bottom-edge", "4", "rings at the bottom edge")], "window"),
        One("mini-above", "MiniOnTop", Look, "Mini window above others", Switch, "on"),
        One("ring-size", "MiniRingSize", Look, "Size of the rings", [new("small", "1"), new("medium", "0"), new("large", "2")], "medium"),
        One("ring-look", "MiniRingLook", Look, "Show at the edge", [new("figures", "0", "rings with figures"), new("rings-only", "1", "rings without figures")], "figures"),
        One("mini-slides", "MiniSlides", Look, "Rings slide away", Switch, "off"),
        One("accounts-as", "Layout", Look, "Show accounts as", [Word("full", "Full", "a list with every limit"), Word("lines", "Lines", "one line each"), Word("fold-plenty", "FoldPlenty", "one line if plenty is left"), Word("cards", "Cards")], "full"),
        One("order", "Sort", Look, "Order of the accounts", [Word("my-order", "MyOrder"), Word("least-left", "LeastLeft"), Word("most-left", "MostLeft"), Word("soonest-reset", "SoonestReset"), Word("plan", "Plan"), Word("open-first", "OpenFirst")], "my-order"),
        One("hide-names", "HideNames", Look, "Hide names", Switch, "off"),
        One("hide-emails", "HideEmails", Look, "Hide emails", Switch, "off"),

        One("show-used", "ShowUsed", Limits, "Show how much is used", Switch, "off"),
        One("show-remaining-time", "ShowCountdown", Limits, "Show the time until a reset", Switch, "off"),
        One("rings", "Rings", Limits, "Draw limits as rings", Switch, "off"),
        One("pace", "ShowPace", Limits, "Show the pace", Switch, "on"),
        One("tightest-first", "TightestFirst", Limits, "Show the limit with the least left first", Switch, "off"),
        One("list-once", "ListOnce", Limits, "List a shared account once", Switch, "on"),
        One("amber-below", "AmberBelow", Limits, "Limits turn amber", Percent(0, 20, 30, 50), "30"),
        One("red-below", "RedBelow", Limits, "Limits turn red", Percent(5, 10, 20), "10"),
        One("refresh", "RefreshEvery", Limits, "Refresh usage", [.. new[] { 5, 10, 15, 30, 60 }.Select(m => new SettingValue($"{m}", $"{m}", $"every {m} minutes")), new("when-opened", "-1", "when the window is shown"), new("by-hand", "0", "only when you choose Refresh")], "10"),
        One("refresh-open-often", "OpenOnesMoreOften", Limits, "Refresh open accounts every 3 minutes", Switch, "on",
            own => own["RefreshEvery"]?.ToJsonString() is "0" or "-1" ? "This needs usage that is refreshed by the clock. Choose the minutes first, such as: omnigraft settings refresh 10" : null),
        One("history", "KeepHistory", Limits, "Keep a history of limits", Switch, "on"),
        One("faults", "ShowFaults", Limits, "Show when a service reports a fault", Switch, "on"),

        One("alert-below", "AlertBelow", Notices, "Tell me when a limit is low", Percent(0, 5, 10, 20), "10")
            // A file without the level for red is taken for one of before 0.3.1, where this one was both.
            with { Along = (own, _) => own["RedBelow"] ??= 10 },
        One("alert-used-up", "AlertWhenUsedUp", Notices, "Tell me when a limit is used up", Switch, "on", NeedsAlerts),
        One("alert-back", "AlertWhenBack", Notices, "Tell me when an account can be used again", Switch, "on", NeedsAlerts),
        One("alert-too-fast", "AlertWhenTooFast", Notices, "Tell me when I use a limit too fast", Switch, "off", NeedsAlerts),
        One("alert-much-left", "AlertWhenMuchLeft", Notices, "Tell me when much is left shortly before a reset", Switch, "off", NeedsAlerts),
        One("alert-saved-reset", "AlertBeforeExpiry", Notices, "Tell me before a saved reset expires", Switch, "off"),
        One("alert-sign-in", "AlertBeforeSignInEnds", Notices, "Tell me before a sign-in ends", Switch, "on"),
        One("alert-early-reset", "AlertWhenResetEarly", Notices, "Tell me when a limit resets before its time", Switch, "off"),
        One("alert-worth", "AlertWhenWorthChanges", Notices, "Tell me when one percent of a limit seems to buy less or more", Switch, "off", NeedsHistory),
        One("quiet-hours", "QuietAtNight", Notices, "Hold notifications back in quiet hours", Switch, "off"),
        One("quiet-from", "QuietFrom", Notices, "Quiet hours from", Times, "22:00", NeedsNight),
        One("quiet-to", "QuietTo", Notices, "Quiet hours to", Times, "07:00", NeedsNight),
        One("quiet-in-front", "QuietInFront", Notices, "Hold limit notifications back while I use OmniGraft", Switch, "off"),
        One("hide-details", "HideDetails", Notices, "Hide details in notifications", Switch, "off"),
        One("mute", "MuteSounds", Notices, "Mute every sound", Switch, "off"),
        One("keep-notifications", "KeepNotices", Notices, "Keep a list of notifications", Switch, "on"),

        One("conversations", "ShowConversations", Chats, "Show conversations", Switch, "on")
            with { Along = (own, value) => { if (value.Word == "off" && own["AwakeForAgents"] is not null) own["AwakeForAgents"] = false; } },
        One("keep-old-conversations", "KeepOldChats", Chats, "Keep copies of conversations before Claude Code deletes them", Switch, "off", NeedsConversations)
            with { Warning = ("on", "Claude Code deletes conversations that were not used for 30 days, or as long as its settings say. The copies are plain text in OmniGraft's folder.") },

        One("agent-waits", "AlertWhenAgentWaits", Agents, "Tell me when an agent waits for me", Switch, "off", NeedsConversations),
        One("agent-finished", "AlertWhenAgentIsDone", Agents, "Tell me when an agent has finished", Switch, "off", NeedsConversations),
        One("agent-marks", "MarkAgents", Agents, "Mark the taskbar button of its window", Switch, "off", NeedsConversations),
        One("keep-awake", "AwakeForAgents", Agents, "Keep the PC awake while agents work", Switch, "off", NeedsConversations),
        One("agent-secrets", "WarnOfSecrets", Agents, "Warn when an agent uses a file with passwords or keys", Switch, "off", NeedsConversations),
        One("agent-failing", "WarnOfRunaways", Agents, "Warn when an agent keeps failing or fills the disk", Switch, "off", NeedsConversations),
        One("agent-cost", "WarnOfCost", Agents, "Warn when an agent costs", [new("never", "0"), .. new[] { 5, 20, 50, 100 }.Select(c => new SettingValue($"{c}", $"{c}", $"${c} or more an hour"))], "never", NeedsConversations),
        One("hold-agents", "HoldAgentsBelow", Agents, "Ask before an agent starts helpers", Percent(0, 10, 20, 30, 50), "never"),

        One("reopen-after-update", "ReopenAfterUpdate", Files, "Open accounts again after an update of their app", Switch, "on"),
        One("update-claude-quietly", "UpdateClaudeQuietly", Files, "Update Claude while nothing is at work", Switch, "off")
            with { Warning = ("on", "OmniGraft then looks for a newer Claude every 6 hours and installs it without asking, when nobody has used the PC for 10 minutes and no session of Claude Code or Cowork was at work in any account for about an hour. It closes the open accounts for that and opens them again. This needs Claude's own updates to be stopped, under Settings > Accounts and files in the window.") },
        One("daily-backup", "BackUpDaily", Backup, "Back up by itself", Switch, "on"),

        One("reopen-after-restart", "ReopenAfterRestart", Windows, "Open my accounts again when Windows starts OmniGraft", Switch, "off"),
        One("name-windows", "NameWindows", Windows, "Name the account in the windows of its app", Switch, "on"),
        One("quit-on-close", "QuitOnClose", Windows, "Quit when I close the window", Switch, "off"),
        One("window-above", "WindowOnTop", Windows, "Keep the window above others", Switch, "off"),
        One("out-of-taskbar", "OutOfTaskbar", Windows, "Leave the window out of the taskbar", Switch, "off", NeedsIcon),
        One("click-opens-window", "ClickOpensWindow", Windows, "A click on the icon opens the window", Switch, "off", NeedsIcon),
        One("hide-tray-icon", "HideTrayIcon", Windows, "Hide the icon by the clock", Switch, "off"),
        One("offline", "Offline", Windows, "Stay offline", Switch, "off"),
        One("proxy", "ProxyUse", Windows, "Proxy", [Word("windows", "Windows", "same as Windows"), Word("none", "None", "no proxy"), Word("own", "Own", "the one you set up in the window")], "windows"),
        One("low-resources", "LowResources", Windows, "Low-resource mode", Switch, "off"),
        // In a terminal it can be chosen also when no window can be read.
        One("no-graphics-card", "NoGraphicsCard", Windows, "Leave out graphics acceleration", Switch, "off"),
        One("check-updates", "CheckForUpdates", Windows, "Check for updates automatically", Switch, "on"),
        One("check-updates-every", "UpdatesEvery", Windows, "Check for updates", [new("15-minutes", "0", "and at each start"), new("day", "1"), new("week", "7")], "15-minutes",
            own => Is(own, "CheckForUpdates") ? null : "This needs checks for updates. Turn them on first: omnigraft settings check-updates on"),
        One("download-updates", "DownloadUpdates", Windows, "Download updates by itself", Switch, "on"),
        One("install-updates", "InstallUpdates", Windows, "Install updates by itself", Switch, "off",
            own => Is(own, "CheckForUpdates") && Is(own, "DownloadUpdates") ? null : "This needs check-updates and download-updates. Turn both on first.")
            with { Warning = ("on", "OmniGraft then installs new versions without asking, when it has been closed or minimized for 5 minutes, or left out of sight behind other windows for an hour, and nothing is running that this would cut off. It restarts for that.") },
        One("test-versions", "TestVersions", Windows, "Get test versions", Switch, "off")
            with
            {
                Warning = ("on", "Test versions aren't out for everybody yet and can have faults that nobody has found. If you turn this off again, you keep the version you have until a newer one is out for everybody."),
                // Whatever was found came with the other choice, so the window looks again when it starts.
                Along = (own, _) => own.Remove("UpdatesChecked"),
            },

        One("log", "LogDetail", Help, "What goes into the log", [Word("off", "Off", "nothing"), Word("problems", "Problems"), Word("actions", "Actions", "problems and actions"), Word("everything", "Everything", "also every usage check")], "problems"),
    ];

    public static Setting? Find(string name) => All.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}
