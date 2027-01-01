using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One choice that a restore or a reset changes, as the person sees it.</summary>
internal sealed record SettingChange(string Group, string Name, string Text);

/// <summary>Which choices a backup holds. Only those listed here go into one or come out of one, so that nothing new gets in unseen.</summary>
internal static class SettingsBackup
{
    /// <param name="Travels">Not when it names a program, a file or a screen of this PC: no file may bring such a thing.</param>
    internal sealed record Known(string Property, Func<string> InGroup, Func<string> Called, Func<object?, string>? Say = null, bool Travels = true)
    {
        public string Group => InGroup();
        public string Name => Called();
        public PropertyInfo Its { get; } = typeof(Settings).GetProperty(Property)!;
    }

    private static string Percent(object? v) => v is 0 ? Phrase.Of("Never") : Phrase.Of($"Below {v}%");
    private static string TimeOfDay(object? v) => ClockTime.Text(TimeOnly.MinValue.AddMinutes((int)v!));
    private static string Every(object? v) => v switch
    {
        Settings.OnlyByHand => Phrase.Of("Only by hand"), Settings.WhenShown => Phrase.Of("When the window is shown"), _ => Phrase.Count((int)v!, $"Every minute", $"Every {Numbers.Count((int)v!):count} minutes"),
    };
    private static string Days(object? v) => v switch { 0 => Phrase.Of("Every 15 minutes"), 1 => Phrase.Of("Once a day"), _ => Phrase.Of("Once a week") };
    private static string Key(object? v) => v is "" ? Phrase.Of("Off") : KeyCombination.InWords($"{v}");
    private static string Cost(object? v) => v is 0 ? Phrase.Of("Never") : Phrase.Of($"${v} an hour");
    private static string ThemeOf(object? v) => v switch { Theme.Light => Phrase.Of("Light"), Theme.Dark => Phrase.Of("Dark"), _ => Phrase.Of("Same as Windows") };
    private static string In(object? v) => v switch { ClockFormat.Hours24 => Phrase.Of("24 hours"), ClockFormat.Hours12 => Phrase.Of("12 hours, AM and PM"), _ => Phrase.Of("Same as Windows") };
    private static string FormOf(object? v) => MainModel.NumberForms.FirstOrDefault(f => f.Key.Equals(v))?.Value ?? Phrase.Of("Same as Windows");
    private static string FontOf(object? v) => v is not string { Length: > 0 } font ? Phrase.Of("The original", "a font") : AppFont.IsHere(font) ? font : Phrase.Of($"{font}, which isn’t on this PC");
    private static string OwnColour(object? its) => its is string { Length: > 0 } colour ? colour : Phrase.Of("None", "a colour");

    /// The names of the categories, each asked for when it is shown, so that it is in the language of that moment.
    private static string OfLook() => Phrase.Of("Look");
    private static string OfLimits() => Phrase.Of("Limits");
    private static string OfNotices() => Phrase.Of("Notifications");
    private static string OfChats() => Phrase.Of("Conversations");
    private static string OfAgents() => Phrase.Of("Agents");
    private static string OfDictation() => Phrase.Of("Dictation");
    private static string OfFiles() => Phrase.Of("Accounts and files");
    private static string OfBackup() => Phrase.Of("Backup and reset");
    private static string OfWindows() => Phrase.Of("Windows and updates");
    private static string OfHelp() => Phrase.Of("Help and about");

    /// In the order of the settings page, with its words.
    internal static readonly IReadOnlyList<Known> All = Make();
    private static IReadOnlyList<Known> Make() =>
    [
        new(nameof(Settings.Language), OfLook, () => Phrase.Of("Language"), v => Languages.Choices.FirstOrDefault(l => l.Key.Equals(v))?.Value ?? $"{v}"),
        new(nameof(Settings.Theme), OfLook, () => Phrase.Of("Theme"), ThemeOf),
        new(nameof(Settings.Scheme), OfLook, () => Phrase.Of("Colour scheme"), v => MainModel.Schemes.First(s => s.Key.Equals(v)).Value),
        new(nameof(Settings.OwnPage), OfLook, () => Phrase.Of("Your own background"), OwnColour),
        new(nameof(Settings.OwnAccent), OfLook, () => Phrase.Of("Your own accent colour"), OwnColour),
        new(nameof(Settings.Accent), OfLook, () => Phrase.Of("Accent colour"), v => MainModel.NameOf((Accent)v!)),
        new(nameof(Settings.ClearColours), OfLook, () => Phrase.Of("Colours that are easier to tell apart")),
        new(nameof(Settings.WindowBack), OfLook, () => Phrase.Of("Window background"), v => MainModel.WindowBacks.First(b => b.Key.Equals(v)).Value),
        new(nameof(Settings.Font), OfLook, () => Phrase.Of("Font"), FontOf),
        new(nameof(Settings.LineSpace), OfLook, () => Phrase.Of("Line spacing")),
        new(nameof(Settings.Zoom), OfLook, () => Phrase.Of("Zoom"), v => $"{v}%"),
        new(nameof(Settings.Clock), OfLook, () => Phrase.Of("Show times in"), In),
        new(nameof(Settings.NumberForm), OfLook, () => Phrase.Of("Show numbers as"), FormOf),
        new(nameof(Settings.TrayShows), OfLook, () => Phrase.Of("Icon by the clock shows"), Tray),
        new(nameof(Settings.NameInFront), OfLook, () => Phrase.Of("Name the account in front")),
        new(nameof(Settings.TrayStyle), OfLook, () => Phrase.Of("Form of the icon by the clock")),
        new(nameof(Settings.TrayLimit), OfLook, () => Phrase.Of("Limit at the icon by the clock"), _ => ""),
        new(nameof(Settings.TrayAccounts), OfLook, () => Phrase.Of("Accounts with an icon by the clock"), _ => ""),
        new(nameof(Settings.PanelGrouping), OfLook, () => Phrase.Of("Groups in the panel by the clock")),
        new(nameof(Settings.PanelSize), OfLook, () => Phrase.Of("Size of the panel by the clock")),
        new(nameof(Settings.TrayMenuOrder), OfLook, () => Phrase.Of("Order in the menu of the icon by the clock")),
        new(nameof(Settings.HiddenTrayItems), OfLook, () => Phrase.Of("Hidden in the menu of the icon by the clock")),
        new(nameof(Settings.ShowMini), OfLook, () => Phrase.Of("Keep limits on screen")),
        new(nameof(Settings.MiniForm), OfLook, () => Phrase.Of("Show the mini window as")),
        new(nameof(Settings.MiniOnTop), OfLook, () => Phrase.Of("Mini window above others")),
        new(nameof(Settings.MiniLimits), OfLook, () => Phrase.Of("Limits in the mini window")),
        new(nameof(Settings.MiniRingSize), OfLook, () => Phrase.Of("Size of the rings")),
        new(nameof(Settings.MiniRingLook), OfLook, () => Phrase.Of("Show at the edge")),
        new(nameof(Settings.MiniSlides), OfLook, () => Phrase.Of("Rings slide away")),
        new(nameof(Settings.MiniScreen), OfLook, () => Phrase.Of("Screen of the rings"), _ => "", Travels: false),
        new(nameof(Settings.Layout), OfLook, () => Phrase.Of("Show accounts as")),
        new(nameof(Settings.Sort), OfLook, () => Phrase.Of("Order of the accounts")),
        new(nameof(Settings.HideNames), OfLook, () => Phrase.Of("Hide names")),
        new(nameof(Settings.HideEmails), OfLook, () => Phrase.Of("Hide emails")),
        new(nameof(Settings.HiddenApps), OfLook, () => Phrase.Of("Apps left out of the list")),
        new(nameof(Settings.AppOrder), OfLook, () => Phrase.Of("Order of the apps")),
        new(nameof(Settings.PageOrder), OfLook, () => Phrase.Of("Order of the pages in the menu")),
        new(nameof(Settings.HiddenPages), OfLook, () => Phrase.Of("Pages hidden from the menu")),
        new(nameof(Settings.ShowUsed), OfLimits, () => Phrase.Of("Show how much is used")),
        new(nameof(Settings.ShowCountdown), OfLimits, () => Phrase.Of("Show the time until a reset")),
        new(nameof(Settings.Rings), OfLimits, () => Phrase.Of("Draw limits as rings")),
        new(nameof(Settings.ShowPace), OfLimits, () => Phrase.Of("Show the pace")),
        new(nameof(Settings.DaysOff), OfLimits, () => Phrase.Of("Working days"), v => v is List<DayOfWeek> { Count: > 0 } off ? DailyText.Names(Enum.GetValues<DayOfWeek>().Except(off)) : Phrase.Of("Every day")),
        new(nameof(Settings.Limits), OfLimits, () => Phrase.Of("Limits in the list")),
        new(nameof(Settings.TightestFirst), OfLimits, () => Phrase.Of("Show the limit with the least left first")),
        new(nameof(Settings.ListOnce), OfLimits, () => Phrase.Of("List a shared account once")),
        new(nameof(Settings.AmberBelow), OfLimits, () => Phrase.Of("Limits turn amber"), Percent),
        new(nameof(Settings.RedBelow), OfLimits, () => Phrase.Of("Limits turn red"), Percent),
        new(nameof(Settings.RefreshEvery), OfLimits, () => Phrase.Of("Refresh usage"), Every),
        new(nameof(Settings.OwnPaces), OfLimits, () => Phrase.Of("Accounts refreshed more or less often")),
        new(nameof(Settings.OpenOnesMoreOften), OfLimits, () => Phrase.Of("Refresh open accounts every 3 minutes")),
        new(nameof(Settings.KeepHistory), OfLimits, () => Phrase.Of("Keep a history of limits")),
        new(nameof(Settings.ShowFaults), OfLimits, () => Phrase.Of("Show when a service reports a fault")),
        new(nameof(Settings.AlertBelow), OfNotices, () => Phrase.Of("Tell me when a limit is low"), Percent),
        new(nameof(Settings.OwnLevels), OfNotices, () => Phrase.Of("Levels for each account")),
        new(nameof(Settings.AlertWhenUsedUp), OfNotices, () => Phrase.Of("Tell me when a limit is used up")),
        new(nameof(Settings.AlertWhenBack), OfNotices, () => Phrase.Of("Tell me when an account can be used again")),
        new(nameof(Settings.AlertWhenTooFast), OfNotices, () => Phrase.Of("Tell me when I use a limit too fast")),
        new(nameof(Settings.AlertWhenMuchLeft), OfNotices, () => Phrase.Of("Tell me when much is left shortly before a reset")),
        new(nameof(Settings.AlertBeforeExpiry), OfNotices, () => Phrase.Of("Tell me before a saved reset expires")),
        new(nameof(Settings.AlertBeforeSignInEnds), OfNotices, () => Phrase.Of("Tell me before a sign-in ends")),
        new(nameof(Settings.AlertWhenResetEarly), OfNotices, () => Phrase.Of("Tell me when a limit resets before its time")),
        new(nameof(Settings.AlertWhenWorthChanges), OfNotices, () => Phrase.Of("Tell me when one percent of a limit seems to buy less or more")),
        new(nameof(Settings.MutedApps), OfNotices, () => Phrase.Of("Apps without notifications")),
        new(nameof(Settings.QuietAtNight), OfNotices, () => Phrase.Of("Hold notifications back in quiet hours")),
        new(nameof(Settings.QuietFrom), OfNotices, () => Phrase.Of("Quiet hours from"), TimeOfDay),
        new(nameof(Settings.QuietTo), OfNotices, () => Phrase.Of("Quiet hours to"), TimeOfDay),
        new(nameof(Settings.QuietInFront), OfNotices, () => Phrase.Of("Hold limit notifications back while I use OmniGraft")),
        new(nameof(Settings.HideDetails), OfNotices, () => Phrase.Of("Hide details in notifications")),
        new(nameof(Settings.LimitSound), OfNotices, () => Phrase.Of("Sound of notifications"), _ => ""),
        new(nameof(Settings.LimitSoundFile), OfNotices, () => Phrase.Of("Your own sound file"), _ => "", Travels: false),
        new(nameof(Settings.MuteSounds), OfNotices, () => Phrase.Of("Mute every sound")),
        new(nameof(Settings.KeepNotices), OfNotices, () => Phrase.Of("Keep a list of notifications")),
        new(nameof(Settings.RunsCommand), OfNotices, () => Phrase.Of("Run a program on a limit event"), Travels: false),
        new(nameof(Settings.CommandProgram), OfNotices, () => Phrase.Of("Your own program"), _ => "", Travels: false),
        new(nameof(Settings.CommandArguments), OfNotices, () => Phrase.Of("Options of your own program"), _ => "", Travels: false),
        new(nameof(Settings.SendsMessages), OfNotices, () => Phrase.Of("Send limit notifications to a messaging service"), Travels: false),
        new(nameof(Settings.MessageService), OfNotices, () => Phrase.Of("Messaging service"), v => MainModel.NameOf((MessageService)v!), Travels: false),
        new(nameof(Settings.MessagesAgents), OfNotices, () => Phrase.Of("Send notifications about agents too"), Travels: false),
        new(nameof(Settings.MessageServer), OfNotices, () => Phrase.Of("Server of ntfy"), _ => "", Travels: false),
        new(nameof(Settings.MessageChat), OfNotices, () => Phrase.Of("Chat in Telegram"), _ => "", Travels: false),
        new(nameof(Settings.MessageSecret), OfNotices, () => Phrase.Of("Topic, token or webhook of the messaging service"), _ => "", Travels: false),
        new(nameof(Settings.ShowConversations), OfChats, () => Phrase.Of("Show conversations")),
        new(nameof(Settings.KeepOldChats), OfChats, () => Phrase.Of("Keep copies of conversations before Claude Code deletes them")),
        new(nameof(Settings.GroupChats), OfChats, () => Phrase.Of("Groups in the list of conversations")),
        new(nameof(Settings.AlertWhenAgentWaits), OfAgents, () => Phrase.Of("Tell me when an agent waits for me")),
        new(nameof(Settings.AlertWhenAgentIsDone), OfAgents, () => Phrase.Of("Tell me when an agent has finished")),
        new(nameof(Settings.AgentSound), OfAgents, () => Phrase.Of("Sound for agents"), _ => ""),
        new(nameof(Settings.MarkAgents), OfAgents, () => Phrase.Of("Mark the taskbar button of its window")),
        new(nameof(Settings.NameOnScreen), OfAgents, () => Phrase.Of("Name the conversation on screen at the icon by the clock")),
        new(nameof(Settings.AwakeForAgents), OfAgents, () => Phrase.Of("Keep the PC awake while agents work")),
        new(nameof(Settings.WarnOfSecrets), OfAgents, () => Phrase.Of("Warn when an agent uses a file with passwords or keys")),
        new(nameof(Settings.WarnOfRunaways), OfAgents, () => Phrase.Of("Warn when an agent keeps failing or fills the disk")),
        new(nameof(Settings.WarnOfCost), OfAgents, () => Phrase.Of("Warn when an agent costs"), Cost),
        new(nameof(Settings.WarnOfWords), OfAgents, () => Phrase.Of("Words to warn about"), _ => ""),
        new(nameof(Settings.HoldAgentsBelow), OfAgents, () => Phrase.Of("Ask before an agent starts helpers"), Percent),
        new(nameof(Settings.Dictation), OfDictation, () => Phrase.Of("Dictation")),
        new(nameof(Settings.ReopenAfterUpdate), OfFiles, () => Phrase.Of("Open accounts again after an update of their app")),
        new(nameof(Settings.UpdateClaudeQuietly), OfFiles, () => Phrase.Of("Update Claude while nothing is at work"), Travels: false),
        new(nameof(Settings.BackUpDaily), OfBackup, () => Phrase.Of("Back up by itself")),
        new(nameof(Settings.ShowAtSignIn), OfWindows, () => Phrase.Of("Show the window when Windows starts OmniGraft")),
        new(nameof(Settings.ReopenAfterRestart), OfWindows, () => Phrase.Of("Open my accounts again when Windows starts OmniGraft")),
        new(nameof(Settings.NameWindows), OfWindows, () => Phrase.Of("Name the account in the windows of its app")),
        new(nameof(Settings.QuitOnClose), OfWindows, () => Phrase.Of("Quit when I close the window")),
        new(nameof(Settings.WindowOnTop), OfWindows, () => Phrase.Of("Keep the window above others")),
        new(nameof(Settings.OutOfTaskbar), OfWindows, () => Phrase.Of("Leave the window out of the taskbar")),
        new(nameof(Settings.OpenOn), OfWindows, () => Phrase.Of("Screen the window opens on"), _ => "", Travels: false),
        new(nameof(Settings.ClickOpensWindow), OfWindows, () => Phrase.Of("A click on the icon opens the window")),
        new(nameof(Settings.HideTrayIcon), OfWindows, () => Phrase.Of("Hide the icon by the clock")),
        new(nameof(Settings.Offline), OfWindows, () => Phrase.Of("Stay offline")),
        new(nameof(Settings.ProxyUse), OfWindows, () => Phrase.Of("Proxy"), v => MainModel.ProxyUses.FirstOrDefault(p => p.Key.Equals(v))?.Value ?? "", Travels: false),
        new(nameof(Settings.ProxyAddress), OfWindows, () => Phrase.Of("Address of your own proxy"), _ => "", Travels: false),
        new(nameof(Settings.ProxyExcept), OfWindows, () => Phrase.Of("Sites without your own proxy"), _ => "", Travels: false),
        new(nameof(Settings.ProxyUser), OfWindows, () => Phrase.Of("Name for your own proxy"), _ => "", Travels: false),
        new(nameof(Settings.ProxyPassword), OfWindows, () => Phrase.Of("Password for your own proxy"), _ => "", Travels: false),
        new(nameof(Settings.OpenKey), OfWindows, () => Phrase.Of("Shortcut key to show OmniGraft"), Key),
        new(nameof(Settings.UsageKey), OfWindows, () => Phrase.Of("Shortcut key to show usage"), Key),
        new(nameof(Settings.Keys), OfWindows, () => Phrase.Of("Keyboard shortcuts")),
        new(nameof(Settings.LowResources), OfWindows, () => Phrase.Of("Low-resource mode"), Travels: false),
        new(nameof(Settings.NoGraphicsCard), OfWindows, () => Phrase.Of("Leave out graphics acceleration"), Travels: false),
        new(nameof(Settings.CheckForUpdates), OfWindows, () => Phrase.Of("Check for updates automatically")),
        new(nameof(Settings.UpdatesEvery), OfWindows, () => Phrase.Of("Check for updates"), Days),
        new(nameof(Settings.DownloadUpdates), OfWindows, () => Phrase.Of("Download updates by itself")),
        new(nameof(Settings.InstallUpdates), OfWindows, () => Phrase.Of("Install updates by itself"), Travels: false),
        new(nameof(Settings.ControlByPrograms), OfAgents, () => Phrase.Of("Let a connected assistant control OmniGraft"), Travels: false),
        new(nameof(Settings.ChangesByPrograms), OfAgents, () => Phrase.Of("Let agents that are asked change files"), Travels: false),
        new(nameof(Settings.MemoryForPrograms), OfAgents, () => Phrase.Of("Let a connected assistant search your past work"), Travels: false),
        new(nameof(Settings.PhonePage), OfWindows, () => Phrase.Of("Show limits on your phone"), Travels: false),
        new(nameof(Settings.TestVersions), OfWindows, () => Phrase.Of("Get test versions"), Travels: false),
        new(nameof(Settings.LogDetail), OfHelp, () => Phrase.Of("What goes into the log"), v => MainModel.LogChoices.First(c => c.Value.Equals(v)).Text),
    ];

    /// What OmniGraft notes for itself. It is no choice, so it is in no backup and no reset touches it.
    internal static readonly IReadOnlyList<string> Notes = [nameof(Settings.MadeByCommand), nameof(Settings.StartAnswered), nameof(Settings.AcceptedRisks), nameof(Settings.OpenTalks), nameof(Settings.LinksAnswered), nameof(Settings.ChatGptLinksAnswered), nameof(Settings.AntigravityLinksAnswered), nameof(Settings.ClaudeCodeLinksAnswered), nameof(Settings.Held), nameof(Settings.Alerted), nameof(Settings.CalendarId), nameof(Settings.BudgetTold), nameof(Settings.HoursTold), nameof(Settings.Installing), nameof(Settings.QuietTried), nameof(Settings.ClaudeTried), nameof(Settings.ClaudeWaitsSince), nameof(Settings.RemindOf), nameof(Settings.RemindSince), nameof(Settings.Finished), nameof(Settings.NewsSeen), nameof(Settings.ShowsGuide), nameof(Settings.ToldAboutTray), nameof(Settings.UpdatesChecked), nameof(Settings.FoundVersion), nameof(Settings.FoundWithTests), nameof(Settings.SkippedVersion), nameof(Settings.WindowPlace), nameof(Settings.MiniPlace), nameof(Settings.DeskWidgets), nameof(Settings.LastPage), nameof(Settings.OutPages), nameof(Settings.PagePlaces), nameof(Settings.Listed)];

    private static string Tray(object? value) => value switch { "" => Phrase.Of("The logo"), Settings.LowestLimit => Phrase.Of("The lowest limit"), Settings.SeveralAccounts => Phrase.Of("Several accounts"), Settings.InFront => Phrase.Of("The account in front"), _ => Phrase.Of("One account") };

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
        ids ??= named.TrayAccounts.Concat(named.MiniLimits.Select(l => l.Account)).Concat(named.OwnLevels.Select(l => l.Account)).Concat(named.OwnPaces.Select(p => p.Account)).Append(named.TrayShows).Where(k => k.StartsWith(Marked, StringComparison.Ordinal)).Select(k => k[Marked.Length..]).ToHashSet();
        source.TrayAccounts = Joined(named.TrayAccounts, source.TrayAccounts, now.TrayAccounts, k => k);
        source.MiniLimits = Joined(named.MiniLimits, source.MiniLimits, now.MiniLimits, l => l.Account);
        source.OwnPaces = Joined(named.OwnPaces, source.OwnPaces, now.OwnPaces, p => p.Account);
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
        its.Tidy = Of<bool?>(nameof(its.Tidy)) ?? its.Tidy;
        its.HandsFree = Of<bool?>(nameof(its.HandsFree)) ?? its.HandsFree;
        its.ToEnglish = Of<bool?>(nameof(its.ToEnglish)) ?? its.ToEnglish;
        its.KeepPast = Of<bool?>(nameof(its.KeepPast)) ?? its.KeepPast;
        if (Of<int?>(nameof(its.PastDays)) is { } days && DictationSettings.DayChoices.Contains(days)) its.PastDays = days;
        if (Of<string>(nameof(its.Names)) is { } names) its.Names = DictationSettings.Cut(names);
        if (Of<string>(nameof(its.Shortcuts)) is { } shortcuts) its.Shortcuts = DictationSettings.Cut(shortcuts);
        if (Of<string>(nameof(its.Key)) is { } key && DictationSettings.Keys.Any(k => k.Name == key)) its.Key = key;
        if (Of<string>(nameof(its.Language)) is { } language && DictationSettings.Languages.Any(l => l.Key == language)) its.Language = language;
        if (Of<string>(nameof(its.Model)) is { } model && SpeechModel.All.Any(m => m.Id == model)) its.Model = model;
    }

    private static IReadOnlyList<(string Name, Func<DictationSettings, string> Say)> InDictation =>
    [
        (Phrase.Of("Type what I say"), d => Phrase.Of(d.On ? "On" : "Off")), (Phrase.Of("Fast or accurate"), d => SpeechModel.All.First(m => m.Id == d.Model).Name), (Phrase.Of("Key"), d => KeyCombination.InWords(d.Key)),
        (Phrase.Of("Language I speak"), d => DictationSettings.Languages.First(l => l.Key == d.Language).Value), (Phrase.Of("Also leave the words on the clipboard"), d => Phrase.Of(d.AlsoCopy ? "On" : "Off")),
        (Phrase.Of("Hands-free"), d => Phrase.Of(d.HandsFree ? "On" : "Off")), (Phrase.Of("Type it in English"), d => Phrase.Of(d.ToEnglish ? "On" : "Off")),
        (Phrase.Of("Tidy up the words"), d => Phrase.Of(d.Tidy ? "On" : "Off")),
        (Phrase.Of("Keep what I dictate"), d => Phrase.Of(d.KeepPast ? "On" : "Off")), (Phrase.Of("Keep it for"), d => Dictation.DaysInWords(d.PastDays)),
    ];

    /// The lists of own words. They can be long, so only that they change is said, and how many lines the person has now and wouldn't have any more.
    private static IEnumerable<(string Name, string Text)> OwnWordsIn(DictationSettings from, DictationSettings to)
    {
        foreach (var (name, was, then) in new[] { (Phrase.Of("Names and words"), from.Names, to.Names), (Phrase.Of("Spoken shortcuts"), from.Shortcuts, to.Shortcuts) })
            if (was != then) yield return (name, Lines(was).Except(Lines(then)).Count() is > 0 and var n ? Phrase.Count(n, $"Changed, and 1 of yours goes", $"Changed, and {Numbers.Count(n):count} of yours go") : Phrase.Of("Changed"));
        static string[] Lines(string its) => its.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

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
            ? InDictation.Where(d => d.Say(from.Dictation) != d.Say(to.Dictation)).Select(d => new SettingChange(k.Group, d.Name, Phrase.Of($"{d.Say(from.Dictation)} → {d.Say(to.Dictation)}"))).Concat(OwnWordsIn(from.Dictation, to.Dictation).Select(w => new SettingChange(k.Group, w.Name, w.Text)))
            : [new SettingChange(k.Group, k.Name, Say(k, from) is { Length: > 0 } was && Say(k, to) is { Length: > 0 } then && was != then ? Phrase.Of($"{was} → {then}") : Lost(k, from, to))])];
    }

    /// That it changes, and how many choices for accounts the person has now and wouldn't have any more.
    private static string Lost(Known known, Settings from, Settings to) => known.Property switch
    {
        nameof(Settings.TrayAccounts) => from.TrayAccounts.Except(to.TrayAccounts).Count(),
        nameof(Settings.MiniLimits) => from.MiniLimits.Except(to.MiniLimits).Count(),
        nameof(Settings.OwnPaces) => from.OwnPaces.ExceptBy(to.OwnPaces.Select(p => p.Account), p => p.Account).Count(),
        nameof(Settings.OwnLevels) => from.OwnLevels.ExceptBy(to.OwnLevels.Select(l => (l.Account, l.Long)), l => (l.Account, l.Long)).Count(),
        _ => 0,
    } switch { 0 => Phrase.Of("Changed"), var n => Phrase.Count(n, $"Changed, and 1 of yours goes", $"Changed, and {Numbers.Count(n):count} of yours go") };

    private static string Say(Known known, Settings settings) => known.Its.GetValue(settings) is var value && known.Say is { } say ? say(value) : value switch
    {
        bool on => Phrase.Of(on ? "On" : "Off"),
        Enum its => NameOf(its),
        _ => "",
    };

    private static string NameOf(Enum its) => its switch
    {
        LineSpace.Normal => Phrase.Of("Normal"), LineSpace.Wide => Phrase.Of("Wide"), LineSpace.ExtraWide => Phrase.Of("Extra wide"),
        TrayStyle.Number => Phrase.Of("Number", "the icon by the clock"), TrayStyle.Bar => Phrase.Of("Bar", "the icon by the clock"), TrayStyle.Ring => Phrase.Of("Ring", "the icon by the clock"),
        PanelGrouping.App => Phrase.Of("App"), PanelGrouping.Tag => Phrase.Of("Tag"), PanelGrouping.Nothing => Phrase.Of("Nothing"),
        PanelSize.Roomy => Phrase.Of("Roomy"), PanelSize.Compact => Phrase.Of("Compact"),
        MiniForm.Window => Phrase.Of("Window", "the mini window"), MiniForm.LeftEdge => Phrase.Of("Left edge"), MiniForm.RightEdge => Phrase.Of("Right edge"),
        MiniForm.TopEdge => Phrase.Of("Top edge"), MiniForm.BottomEdge => Phrase.Of("Bottom edge"),
        RingSize.Small => Phrase.Of("Small", "rings"), RingSize.Medium => Phrase.Of("Medium", "rings"), RingSize.Large => Phrase.Of("Large", "rings"),
        RingLook.Figures => Phrase.Of("Rings with figures"), RingLook.RingsOnly => Phrase.Of("Rings only"),
        Layout.Full => Phrase.Of("Full", "the list of accounts"), Layout.Lines => Phrase.Of("Lines", "the list of accounts"), Layout.FoldPlenty => Phrase.Of("Fold plenty", "the list of accounts"), Layout.Cards => Phrase.Of("Cards"),
        SortBy.MyOrder => Phrase.Of("My order"), SortBy.LeastLeft => Phrase.Of("Least left"), SortBy.MostLeft => Phrase.Of("Most left"), SortBy.SoonestReset => Phrase.Of("Soonest reset"),
        SortBy.Plan => Phrase.Of("Plan", "an order"), SortBy.OpenFirst => Phrase.Of("Open first"),
        GroupBy.Project => Phrase.Of("Project", "a kind of group"), GroupBy.Date => Phrase.Of("Date", "a kind of group"), GroupBy.App => Phrase.Of("App"),
        _ => $"{its}",
    };

    /// Not a folder: a word of the settings, every account, or an app's own account.
    private static bool IsWord(string key) => key is "" or Settings.LowestLimit or Settings.SeveralAccounts or Settings.InFront || Enum.GetValues<Provider>().Any(p => key == Figures.KeyOf(Account.Default(p)));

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
        settings.OwnPaces = [.. settings.OwnPaces.Select(p => map(p.Account, p.Created) is { } to ? p with { Account = to.Key, Created = to.Created } : null).OfType<OwnPace>()];
    }
}
