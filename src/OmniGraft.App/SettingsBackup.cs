using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One choice that a restore or a reset changes, as the person sees it.</summary>
internal sealed record SettingChange(string Group, string Name, string Text);

/// <summary>Which choices a backup holds. Only those listed here go into one or come out of one, so that nothing new gets in unseen.</summary>
internal static partial class SettingsBackup
{
    /// <param name="Travels">Not when it names a program, a file or a screen of this PC: no file may bring such a thing.</param>
    internal sealed record Known(string Property, string Group, string Name, Func<object?, string>? Say = null, bool Travels = true)
    {
        public PropertyInfo Its { get; } = typeof(Settings).GetProperty(Property)!;
    }

    private static readonly Func<object?, string> Percent = v => v is 0 ? "Never" : $"Below {v}%", TimeOfDay = v => ClockTime.Text(TimeOnly.MinValue.AddMinutes((int)v!)),
        Every = v => v switch { Settings.OnlyByHand => "Only by hand", Settings.WhenShown => "When the window is shown", _ => $"Every {v} minutes" },
        Days = v => v switch { 0 => "Every 15 minutes", 1 => "Once a day", _ => "Once a week" }, Key = v => v is "" ? "Off" : $"{v}", Cost = v => v is 0 ? "Never" : $"${v} an hour",
        LikeWindows = v => v is Theme.System or Accent.Windows ? "Same as Windows" : $"{v}", In = v => v switch { ClockFormat.Hours24 => "24 hours", ClockFormat.Hours12 => "12 hours, AM and PM", _ => "Same as Windows" },
        FormOf = v => MainModel.NumberForms.FirstOrDefault(f => f.Key.Equals(v))?.Value ?? "Same as Windows", FontOf = v => v is not string { Length: > 0 } font ? "The original" : AppFont.IsHere(font) ? font : $"{font}, which isn’t on this PC";

    private static string OwnColour(object? its) => its is string { Length: > 0 } colour ? colour : "None";

    /// In the order of the settings page, with its words.
    internal static readonly IReadOnlyList<Known> All =
    [
        new("Language", "Look", "Language", v => Languages.Choices.FirstOrDefault(l => l.Key.Equals(v))?.Value ?? $"{v}"), new("Theme", "Look", "Theme", LikeWindows), new("Scheme", "Look", "Colour scheme", v => MainModel.Schemes.First(s => s.Key.Equals(v)).Value),
        new("OwnPage", "Look", "Your own background", OwnColour), new("OwnAccent", "Look", "Your own accent colour", OwnColour), new("Accent", "Look", "Accent colour", LikeWindows), new("ClearColours", "Look", "Colours that are easier to tell apart"),
        new("WindowBack", "Look", "Window background", v => MainModel.WindowBacks.First(b => b.Key.Equals(v)).Value),
        new("Font", "Look", "Font", FontOf), new("LineSpace", "Look", "Line spacing"),
        new("Zoom", "Look", "Zoom", v => $"{v}%"), new("Clock", "Look", "Show times in", In), new("NumberForm", "Look", "Show numbers as", FormOf), new("TrayShows", "Look", "Icon by the clock shows", Tray), new("TrayStyle", "Look", "Form of the icon by the clock"), new("TrayLimit", "Look", "Limit at the icon by the clock", _ => ""),
        new("TrayAccounts", "Look", "Accounts with an icon by the clock", _ => ""), new("PanelGrouping", "Look", "Groups in the panel by the clock"), new("PanelSize", "Look", "Size of the panel by the clock"),
        new("TrayMenuOrder", "Look", "Order in the menu of the icon by the clock"), new("HiddenTrayItems", "Look", "Hidden in the menu of the icon by the clock"),
        new("ShowMini", "Look", "Keep limits on screen"), new("MiniForm", "Look", "Show the mini window as"), new("MiniOnTop", "Look", "Mini window above others"), new("MiniLimits", "Look", "Limits in the mini window"),
        new("MiniSlides", "Look", "Rings slide away"), new("MiniScreen", "Look", "Screen of the rings", _ => "", Travels: false),
        new("Layout", "Look", "Show accounts as"), new("Sort", "Look", "Order of the accounts"), new("HideNames", "Look", "Hide names"), new("HideEmails", "Look", "Hide emails"),
        new("HiddenApps", "Look", "Apps left out of the list"), new("AppOrder", "Look", "Order of the apps"), new("PageOrder", "Look", "Order of the pages in the menu"), new("HiddenPages", "Look", "Pages hidden from the menu"),
        new("ShowUsed", "Limits", "Show how much is used"), new("ShowCountdown", "Limits", "Show the time until a reset"), new("Rings", "Limits", "Draw limits as rings"), new("ShowPace", "Limits", "Show the pace"),
        new("DaysOff", "Limits", "Working days", v => v is List<DayOfWeek> { Count: > 0 } off ? DailyText.Names(Enum.GetValues<DayOfWeek>().Except(off)) : "Every day"),
        new("Limits", "Limits", "Limits in the list"), new("TightestFirst", "Limits", "Show the limit with the least left first"), new("ListOnce", "Limits", "List a shared account once"),
        new("AmberBelow", "Limits", "Limits turn amber", Percent), new("RedBelow", "Limits", "Limits turn red", Percent), new("RefreshEvery", "Limits", "Refresh usage", Every),
        new("OpenOnesMoreOften", "Limits", "Refresh open accounts every 3 minutes"), new("KeepHistory", "Limits", "Keep a history of limits"),
        new("ShowFaults", "Limits", "Show when a service reports a fault"),
        new("AlertBelow", "Notifications", "Tell me when a limit is low", Percent), new("OwnLevels", "Notifications", "Levels for each account"), new("AlertWhenUsedUp", "Notifications", "Tell me when a limit is used up"),
        new("AlertWhenBack", "Notifications", "Tell me when an account can be used again"), new("AlertWhenTooFast", "Notifications", "Tell me when I use a limit too fast"),
        new("AlertWhenMuchLeft", "Notifications", "Tell me when much is left shortly before a reset"), new("AlertBeforeExpiry", "Notifications", "Tell me before a saved reset expires"),
        new("AlertWhenResetEarly", "Notifications", "Tell me when a limit resets before its time"), new("AlertWhenWorthChanges", "Notifications", "Tell me when one percent of a limit seems to buy less or more"),
        new("MutedApps", "Notifications", "Apps without notifications"), new("QuietAtNight", "Notifications", "Hold notifications back in quiet hours"), new("QuietFrom", "Notifications", "Quiet hours from", TimeOfDay),
        new("QuietTo", "Notifications", "Quiet hours to", TimeOfDay), new("QuietInFront", "Notifications", "Hold limit notifications back while I use OmniGraft"), new("HideDetails", "Notifications", "Hide details in notifications"),
        new("LimitSound", "Notifications", "Sound of notifications", _ => ""), new("LimitSoundFile", "Notifications", "Your own sound file", _ => "", Travels: false), new("MuteSounds", "Notifications", "Mute every sound"),
        new("KeepNotices", "Notifications", "Keep a list of notifications"), new("RunsCommand", "Notifications", "Run a program on a limit event", Travels: false),
        new("CommandProgram", "Notifications", "Your own program", _ => "", Travels: false), new("CommandArguments", "Notifications", "Options of your own program", _ => "", Travels: false),
        new("ShowConversations", "Conversations", "Show conversations"), new("KeepOldChats", "Conversations", "Keep copies of conversations before Claude Code deletes them"), new("GroupChats", "Conversations", "Groups in the list of conversations"),
        new("AlertWhenAgentWaits", "Agents", "Tell me when an agent waits for me"), new("AlertWhenAgentIsDone", "Agents", "Tell me when an agent has finished"), new("AgentSound", "Agents", "Sound for agents", _ => ""),
        new("MarkAgents", "Agents", "Mark the taskbar button of its window"), new("NameOnScreen", "Agents", "Name the conversation on screen at the icon by the clock"), new("AwakeForAgents", "Agents", "Keep the PC awake while agents work"),
        new("WarnOfSecrets", "Agents", "Warn when an agent uses a file with passwords or keys"), new("WarnOfRunaways", "Agents", "Warn when an agent keeps failing or fills the disk"), new("WarnOfCost", "Agents", "Warn when an agent costs", Cost),
        new("WarnOfWords", "Agents", "Words to warn about", _ => ""), new("Dictation", "Dictation", "Dictation"),
        new("ReopenAfterUpdate", "Accounts and files", "Open accounts again after an update of Claude"), new("BackUpDaily", "Backup and reset", "Back up by itself"),
        new("ShowAtSignIn", "Windows and updates", "Show the window when Windows starts OmniGraft"), new("QuitOnClose", "Windows and updates", "Quit when I close the window"),
        new("WindowOnTop", "Windows and updates", "Keep the window above others"), new("OutOfTaskbar", "Windows and updates", "Leave the window out of the taskbar"), new("OpenOn", "Windows and updates", "Screen the window opens on", _ => "", Travels: false), new("ClickOpensWindow", "Windows and updates", "A click on the icon opens the window"),
        new("HideTrayIcon", "Windows and updates", "Hide the icon by the clock"), new("Offline", "Windows and updates", "Stay offline"),
        new("ProxyUse", "Windows and updates", "Proxy", v => MainModel.ProxyUses.FirstOrDefault(p => p.Key.Equals(v))?.Value ?? "", Travels: false), new("ProxyAddress", "Windows and updates", "Address of your own proxy", _ => "", Travels: false),
        new("ProxyExcept", "Windows and updates", "Sites without your own proxy", _ => "", Travels: false), new("ProxyUser", "Windows and updates", "Name for your own proxy", _ => "", Travels: false),
        new("ProxyPassword", "Windows and updates", "Password for your own proxy", _ => "", Travels: false),
        new("OpenKey", "Windows and updates", "Shortcut key to show OmniGraft", Key), new("UsageKey", "Windows and updates", "Shortcut key to show usage", Key), new("Keys", "Windows and updates", "Keyboard shortcuts"),
        new("LowResources", "Windows and updates", "Low-resource mode", Travels: false), new("NoGraphicsCard", "Windows and updates", "Leave out graphics acceleration", Travels: false),
        new("CheckForUpdates", "Windows and updates", "Check for updates automatically"), new("UpdatesEvery", "Windows and updates", "Check for updates", Days), new("DownloadUpdates", "Windows and updates", "Download updates by itself"),
        new("InstallUpdates", "Windows and updates", "Install updates by itself", Travels: false), new("TestVersions", "Windows and updates", "Get test versions", Travels: false),
        new("LogDetail", "Help and about", "What goes into the log", v => MainModel.LogChoices.First(c => c.Value.Equals(v)).Text),
    ];

    /// What OmniGraft notes for itself. It is no choice, so it is in no backup and no reset touches it.
    internal static readonly IReadOnlyList<string> Notes = ["MadeByCommand", "StartAnswered", "Held", "Alerted", "CalendarId", "BudgetTold", "Installing", "QuietTried", "RemindOf", "RemindSince", "Finished", "NewsSeen", "ShowsGuide", "ToldAboutTray", "UpdatesChecked", "FoundVersion", "FoundWithTests", "SkippedVersion", "WindowPlace", "MiniPlace", "LastPage", "OutPages", "PagePlaces", "Listed"];

    private static string Tray(object? value) => value switch { "" => "The logo", Settings.LowestLimit => "The lowest limit", Settings.SeveralAccounts => "Several accounts", _ => "One account" };

    /// Stands before the id of an account, where the settings have its folder.
    private const string Marked = "account:";

    public static JsonObject Of(Settings settings, IReadOnlyList<Account> accounts)
    {
        var copy = Settings.From(settings.ToJson());
        WithAccounts(copy, (key, created) => IsWord(key) ? (key, created) : accounts.FirstOrDefault(a => Figures.KeyOf(a) == key) is { } its ? (Marked + AccountFile.IdOf(its), default) : null);
        var all = copy.ToJson();
        return NewerChoices.Apart(new(All.Where(k => k.Travels && !NamesFile(k, settings) && !(k.Property == nameof(Settings.Offline) && settings.IsOnlyForNow(k.Property))).Select(k => KeyValuePair.Create(k.Property, all[k.Property]?.DeepClone()))));
    }

    /// The choices of now with those of a backup in their place. What it doesn't have, or has wrong, stays as it is.
    /// <param name="ids">The accounts that the backup knows. What was chosen for others stays. Without it, those that its choices name.</param>
    public static Settings Restored(Settings now, JsonObject from, IReadOnlyList<Account> accounts, IReadOnlySet<string>? ids = null)
    {
        from = NewerChoices.Joined(from);
        var (source, result) = (Settings.From((JsonObject)from.DeepClone()), Settings.From(now.ToJson()));
        var named = Settings.From((JsonObject)from.DeepClone());
        WithAccounts(source, (key, created) => IsWord(key) ? (key, created) : key.StartsWith(Marked, StringComparison.Ordinal) && accounts.FirstOrDefault(a => !a.IsDefault && AccountFile.IdOf(a) == key[Marked.Length..]) is { } its ? (Figures.KeyOf(its), its.Created) : null);
        ids ??= named.TrayAccounts.Concat(named.MiniLimits.Select(l => l.Account)).Concat(named.OwnLevels.Select(l => l.Account)).Append(named.TrayShows).Where(k => k.StartsWith(Marked, StringComparison.Ordinal)).Select(k => k[Marked.Length..]).ToHashSet();
        source.TrayAccounts = Joined(named.TrayAccounts, source.TrayAccounts, now.TrayAccounts, k => k);
        source.MiniLimits = Joined(named.MiniLimits, source.MiniLimits, now.MiniLimits, l => l.Account);
        source.OwnLevels = Joined(named.OwnLevels, source.OwnLevels, now.OwnLevels, l => l.Account);
        if (named.TrayShows.Length > 0 && source.TrayShows.Length == 0) source.TrayShows = now.TrayShows;
        // Older backups say that a sound file was chosen, but not which one.
        if (from[nameof(Settings.LimitSound)] is JsonValue sound && sound.TryGetValue(out string? word) && word == WindowsSounds.Own) source.LimitSound = result.LimitSound;
        // Nor does any say that there is a picture, and none may make this PC show one.
        if (source.WindowBack == WindowBack.Picture) source.WindowBack = result.WindowBack;
        bool IsWrong(string name) => from[name] is JsonValue value && value.TryGetValue(out string? colour) && colour.Length > 0 && Shade.Read(colour) is null;
        if (IsWrong(nameof(Settings.OwnPage))) source.OwnPage = result.OwnPage;
        if (IsWrong(nameof(Settings.OwnAccent))) source.OwnAccent = result.OwnAccent;
        // Every day counts where the list is empty, not where nothing in it is right.
        if (source.DaysOff.Count == 0 && from[nameof(Settings.DaysOff)] is JsonArray { Count: > 0 }) source.DaysOff = result.DaysOff;
        if (!AppFont.IsName(source.Font)) source.Font = result.Font;
        foreach (var known in All.Where(k => k.Travels && k.Property != nameof(Settings.Dictation) && IsFit(from[k.Property], k.Its.PropertyType, k.Its.GetValue(source)))) known.Its.SetValue(result, known.Its.GetValue(source));
        Dictate(result.Dictation, from[nameof(Settings.Dictation)]);
        if (result.AgentSound is not ("" or Settings.Silent)) result.AgentSound = now.AgentSound;
        return Hidden(Settings.From(result.ToJson()), now);

        // All of it stays when none of the accounts that the backup names is here.
        List<T> Joined<T>(IReadOnlyList<T> named, IReadOnlyList<T> here, IReadOnlyList<T> now, Func<T, string> keyOf) =>
            named.Count > 0 && here.Count == 0 ? [.. now] : [.. here, .. now.Where(n => !here.Contains(n) && !IsWord(keyOf(n)) && accounts.FirstOrDefault(a => Figures.KeyOf(a) == keyOf(n)) is { } its && !ids.Contains(AccountFile.IdOf(its)))];
    }

    /// Each choice of its own, as a file can have only some of them.
    private static void Dictate(DictationSettings its, JsonNode? from)
    {
        if (from is not JsonObject saved) return;
        T? Of<T>(string name) => saved[name] is JsonValue value && value.TryGetValue(out T? read) ? read : default;
        its.On = Of<bool?>(nameof(its.On)) ?? its.On;
        its.AlsoCopy = Of<bool?>(nameof(its.AlsoCopy)) ?? its.AlsoCopy;
        if (Of<string>(nameof(its.Key)) is { } key && DictationSettings.Keys.Any(k => k.Name == key)) its.Key = key;
        if (Of<string>(nameof(its.Language)) is { } language && DictationSettings.Languages.Any(l => l.Key == language)) its.Language = language;
        if (Of<string>(nameof(its.Model)) is { } model && SpeechModel.All.Any(m => m.Id == model)) its.Model = model;
    }

    private static readonly IReadOnlyList<(string Name, Func<DictationSettings, string> Say)> InDictation =
    [
        ("Type what I say while I hold a key", d => d.On ? "On" : "Off"), ("Fast or accurate", d => SpeechModel.All.First(m => m.Id == d.Model).Name), ("Key to hold", d => d.Key),
        ("Language I speak", d => DictationSettings.Languages.First(l => l.Key == d.Language).Value), ("Also leave the words on the clipboard", d => d.AlsoCopy ? "On" : "Off"),
    ];

    /// A sound or picture of the person's own. The file stays on this PC, so the backup says nothing about that choice.
    private static bool NamesFile(Known known, Settings settings) => known.Property switch
    {
        nameof(Settings.AgentSound) => settings.AgentSound is not ("" or Settings.Silent),
        nameof(Settings.LimitSound) => settings.LimitSound == WindowsSounds.Own,
        nameof(Settings.WindowBack) => settings.WindowBack == WindowBack.Picture,
        _ => false,
    };

    public static Settings Reset(Settings now) => WithNotes(new(), now);

    /// Exactly as it was, for the undo of what was done on this PC.
    public static Settings PutBack(string? before, Settings now)
    {
        try { return WithNotes(before is not null && JsonNode.Parse(before) is JsonObject saved ? Settings.From(saved) : new(), now); }
        catch (Exception e) when (e is JsonException or ArgumentException) { return WithNotes(new(), now); }
    }

    private static Settings WithNotes(Settings settings, Settings now)
    {
        foreach (var name in Notes) if (typeof(Settings).GetProperty(name) is { } its) its.SetValue(settings, its.GetValue(now));
        return Hidden(settings, now);
    }

    /// Nobody's names may appear on a screen that others see because of something else that was chosen, and nothing may connect to the internet because of it.
    private static Settings Hidden(Settings settings, Settings now)
    {
        (settings.HideNames, settings.HideEmails) = (settings.HideNames || now.HideNames, settings.HideEmails || now.HideEmails);
        // A backup can say that somebody chose it, which is more than what is known now.
        if (settings.Offline && !settings.IsOnlyForNow(nameof(Settings.Offline))) return settings;
        if (now.IsOnlyForNow(nameof(Settings.Offline))) settings.LeaveOffline();
        else if (now.Offline) settings.Offline = true;
        return settings;
    }

    public static IReadOnlyList<SettingChange> Changes(Settings from, Settings to)
    {
        var (a, b) = (from.ToJson(), to.ToJson());
        return [.. All.Where(k => !JsonNode.DeepEquals(a[k.Property], b[k.Property])).SelectMany(k => k.Property == nameof(Settings.Dictation)
            ? InDictation.Where(d => d.Say(from.Dictation) != d.Say(to.Dictation)).Select(d => new SettingChange(k.Group, d.Name, $"{d.Say(from.Dictation)} → {d.Say(to.Dictation)}"))
            : [new SettingChange(k.Group, k.Name, Say(k, from) is { Length: > 0 } was && Say(k, to) is { Length: > 0 } then && was != then ? $"{was} → {then}" : "Changed" + Lost(k, from, to))])];
    }

    /// How many choices for accounts the person has now and wouldn't have any more.
    private static string Lost(Known known, Settings from, Settings to) => known.Property switch
    {
        nameof(Settings.TrayAccounts) => from.TrayAccounts.Except(to.TrayAccounts).Count(),
        nameof(Settings.MiniLimits) => from.MiniLimits.Except(to.MiniLimits).Count(),
        nameof(Settings.OwnLevels) => from.OwnLevels.ExceptBy(to.OwnLevels.Select(l => (l.Account, l.Long)), l => (l.Account, l.Long)).Count(),
        _ => 0,
    } switch { 0 => "", 1 => ", and 1 of yours goes", var n => $", and {n} of yours go" };

    private static string Say(Known known, Settings settings) => known.Its.GetValue(settings) is var value && known.Say is { } say ? say(value) : value switch
    {
        bool on => on ? "On" : "Off",
        Enum its => Wording.Capital(Humps().Replace(its.ToString(), " ").ToLowerInvariant()),
        _ => "",
    };

    [GeneratedRegex("(?<=[a-z])(?=[A-Z])")] private static partial Regex Humps();

    /// Not a folder: a word of the settings, every account, or an app's own account.
    private static bool IsWord(string key) => key is "" or Settings.LowestLimit or Settings.SeveralAccounts || Enum.GetValues<Provider>().Any(p => key == Figures.KeyOf(Account.Default(p)));

    /// A number that isn't offered was corrected when it was read, which isn't what the backup says.
    private static bool IsFit(JsonNode? value, Type type, object? read)
    {
        try { return value?.Deserialize(type, Settings.Json) is { } its && (!type.IsValueType || its.Equals(read)) && (!type.IsEnum || Enum.IsDefined(type, its)); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or NotSupportedException) { return false; }
    }

    private static void WithAccounts(Settings settings, Func<string, DateTimeOffset, (string Key, DateTimeOffset Created)?> map)
    {
        settings.TrayShows = map(settings.TrayShows, default)?.Key ?? "";
        settings.TrayAccounts = [.. settings.TrayAccounts.Select(a => map(a, default)?.Key).OfType<string>()];
        settings.MiniLimits = [.. settings.MiniLimits.Select(l => map(l.Account, default) is { } to ? l with { Account = to.Key } : null).OfType<MiniLimit>()];
        settings.OwnLevels = [.. settings.OwnLevels.Select(l => map(l.Account, l.Created) is { } to ? l with { Account = to.Key, Created = to.Created } : null).OfType<OwnLevel>()];
    }
}
