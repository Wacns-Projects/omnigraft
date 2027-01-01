using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Draws the demo window to a PNG, for the documentation.</summary>
internal static class Screenshot
{
    private static async Task<MainModel> BackupShown(MainModel model, string view)
    {
        if (view == "backup-done") model.Backup.Tell(new(NextKind.Restore, false, () => $"The settings and 5 accounts were restored from the backup of {Wording.At(DateTimeOffset.Now.Date.AddDays(-1).AddHours(9).AddMinutes(12), DateTimeOffset.Now)}. 1 of them needs a sign-in. 1 of them came back paused, as its sign-in may be in use on another PC by now."));
        if (view == "backup-blocked") await model.Backup.LookAtEraseAsync();
        return model;
    }

    private static async Task<Window> Restoring(MainModel model, bool kept)
    {
        await model.Backup.LookAsync();
        var dialog = new RestoreDialog(model.Backup);
        await dialog.Read;
        if (kept) { dialog.MadeChoice.SelectedIndex = model.Backup.Made.ToList().FindIndex(m => m.IsKept); await dialog.Read; }
        return dialog;
    }

    private const double Sharpness = 1.5;

    private static async Task<Window> Looked(ImportAccountsDialog dialog) { await dialog.LookAsync(null); return dialog; }

    private static async Task<Window> Asked(MainModel model, string view)
    {
        var app = view switch { "claude-signin" => Provider.Claude, "kimi-signin" => Provider.Kimi, "grok-signin" => Provider.Grok, _ => Provider.ChatGpt };
        // Signed in before, and not signed in yet.
        var row = model.Rows.First(r => r.SignsIn && r.Account.Provider == app && (r.SignIn?.SignedIn == true) != (view is "code-signin" or "kimi-signin"));
        var signIn = new BrowserSignIn(model, row, _ => { });
        if (view == "browser-signin") _ = signIn.OpenAsync();
        if (view == "code-signin") _ = signIn.SwitchAsync();
        return new BrowserSignInDialog(null, signIn);
    }

    private static AskModel DemoAskOfCodex()
    {
        using var read = System.Text.Json.JsonDocument.Parse("""{"command":"git push origin main","description":"Do you want to allow the push, so that the others can see the change?"}""");
        var now = DateTimeOffset.Now;
        var model = AskModel.Of(new("", "", "Bash", read.RootElement.Clone(), "", "", "default", "", "") { App = Provider.ChatGpt }, () => "work", "Send the monthly report", now.AddSeconds(24), () => now)!;
        model.Unlock();
        return model;
    }

    private static AskModel DemoHold()
    {
        using var read = System.Text.Json.JsonDocument.Parse("""{"description":"Look for slow pages","prompt":"Open each page of the shop, measure how long it takes until it can be used, and list the five slowest with the reason.","subagent_type":"Explore"}""");
        var now = DateTimeOffset.Now;
        var model = AskModel.OfHelper(new("", "", "Agent", read.RootElement.Clone(), @"C:\Projects\shop", "", "default", "", "") { Holds = true }, () => "work", $"5-hour: 8% left. Read {Wording.At(now.AddMinutes(-4), now)}.", now.AddSeconds(24), () => now);
        model.Unlock();
        return model;
    }

    private static AskModel DemoAsk(string tool, string input)
    {
        using var read = System.Text.Json.JsonDocument.Parse(input);
        var model = AskModel.Of(new("", "", tool, read.RootElement.Clone(), @"C:\Projects\shop", "", "default", "", ""), () => "work")!;
        model.Unlock();
        return model;
    }

    /// What a view is to be shown with stands after it: "panel+marks+4" has marks on the squares and four accounts, and "details+covered" is covered as when names are hidden.
    private static (string? View, string[] More) Split(string? view) => view?.Split('+') is [var first, .. var more] ? (first is "" or "main" ? null : first, more) : (null, []);

    internal static DemoBackend DemoOf(Options options) => options.Screenshot is null || options.Scene is not null ? DemoScenes.Backend(options.Scene ?? DemoScenes.All[0]) : Backend(options.View);

    /// The demo's accounts as an update of Claude left them, for the views that are about one.
    internal static DemoBackend Backend(string? view)
    {
        (view, var more) = Split(view);
        if (view?.StartsWith("demo-") == true) return DemoScenes.Backend(DemoScenes.Of(view[5..])!);
        // Marked as the demo that a person opens: "panel+demo".
        if (more.Contains("demo")) return DemoScenes.Backend(DemoScenes.Of("used-up")!);
        if (more.FirstOrDefault(m => m is "first" or "no-apps") is { } scene)
        {
            var its = DemoScenes.Backend(DemoScenes.Of(scene)!);
            if (more.Contains("no-plans")) its.SaveSubscriptions([]);
            return its;
        }
        if (view is "guide" or "guide-import") return new(antigravity: false) { IsFirst = true, OffersImport = view == "guide-import" };
        if (view == "guide-none") return DemoScenes.Backend(DemoScenes.Of("no-apps")!);
        if (view == "guide-done") return new DemoBackend().WithGuide();
        var backend = new DemoBackend { HasNewer = view is "kimi-page" or "account-grok-bot" or "own-figures" || more.Contains("newer"), HasKimiApp = more.Contains("kimi-app"), HasStranger = more.Contains("stranger"), HasBinned = true, BackupOffer = view == "backup-done" ? new(NextKind.Restore, DateTimeOffset.Now.AddMinutes(-1)) : null, EraseIsBlocked = view == "backup-blocked", HasLostFiles = more.Contains("lost"), IsUnread = view == "settings-unread", HasMarks = more.Contains("marks"), HasOldRuns = more.Contains("old-runs"), HasWaiting = more.Contains("waiting"), StopsClaude = more.Contains("claude-stop"), MayOfferAnyLinks = more.Contains("claude-offer") || more.Contains("claude-half") || more.Contains("chatgpt-offer") || more.Contains("antigravity-offer") || more.Contains("claude-code-offer"), LinksTaken = more.Contains("claude-half") ? [LinkApp.Claude] : [], Most = more.Select(m => int.TryParse(m, out var most) ? most : 0).Append(0).Max(), HasMany = view?.StartsWith("many") == true || more.Contains("many"), HasUsedUp = more.Contains("used-up"), HasCut = view == "tokens-look-change", HasEarlyReset = view == "tokens-look-early", IsUnpaid = more.Contains("unpaid"), IsNotAllowed = more.Contains("not-allowed"), Downloads = more.Any(m => m.StartsWith("update-waits")), IsUpdated = view is "claude-update" or "claude-closed" || more.Contains("old-runs"), HasFaults = view == "faults", ProxyRefuses = view == "internet-failed", StartLevel = view == "start-options-newer" ? "strictest" : "", ShortView = view?.StartsWith("short") == true ? view : view switch { "tab-missing" => "short-path", "tab-other" => "short-other", _ => "" }, StartIsBlocked = view == "start-blocked", IsTerminalGone = view?.EndsWith("terminal-gone") == true, MeasuringFails = view == "storage-failed", Measures = view is not ("storage-measuring" or "storage-stopped"), HasBrokenTags = view == "details-broken", NewVersion = more.Any(m => m.StartsWith("update")) ? "9.0.0" : null, IsInSpacedFolder = view is "status-line-space" or "status-line-end" or "status-line-agy", Health = view ?? "" };
        if (view == "claude-closed") foreach (var account in backend.Accounts().Where(a => a is { Provider: Provider.Claude, IsDefault: false })) backend.Quit(account);
        if (view == "claude-hidden") return Backend("claude-closed");
        backend.HasNotices = view is not ("past-empty" or "past-off");
        backend.HasNothingLeft = view == "left-empty";
        backend.HasNoneStopped = view == "stopped-empty";
        backend.HasOnlyOldNotices = view == "past-left";
        if (more.Contains("off")) backend.EraseTokens();
        if (more.Contains("chatgpt-offer")) backend.LoadSettings().LinksAnswered = true;
        if (more.Contains("antigravity-offer")) { backend.LoadSettings().LinksAnswered = backend.LoadSettings().ChatGptLinksAnswered = true; backend.Add(Provider.Antigravity, "work"); }
        if (more.Contains("claude-code-offer")) backend.LoadSettings().LinksAnswered = backend.LoadSettings().ChatGptLinksAnswered = backend.LoadSettings().AntigravityLinksAnswered = true;
        if (view == "shares") backend.Share([.. backend.Accounts().Where(a => a.Provider == Provider.Claude).Take(3)], default);
        if (more.Contains("claude-quiet")) backend.LoadSettings().UpdateClaudeQuietly = true;
        return backend;
    }

    internal static void ShowUpdate(MainModel model, string? view)
    {
        if (view is "others-closed" or "others-hidden")
            foreach (var group in model.Groups.Where(g => g.Provider is Provider.ChatGpt or Provider.Antigravity).ToList())
            {
                model.FollowerOf(group.Provider)!.Show(new(2, 43, 1), [], [.. group.Rows.Take(2).Select(r => r.Account)], null);
                if (view == "others-hidden") model.Show(group.Provider, false);
            }
        if (view is not ("claude-update" or "claude-closed" or "claude-hidden")) return;
        var extra = model.Rows.Where(r => r is { Account.Provider: Provider.Claude, IsExtra: true }).ToList();
        if (view is "claude-closed" or "claude-hidden") model.ClaudeUpdates.Show(DemoBackend.Newest, [], extra.Select(r => r.Account).ToList(), null);
        else model.ClaudeUpdates.Show(DemoBackend.Newest, extra.Where(r => r.IsOpen == true).Select(r => r.Account).ToList(), [], new(Account.Default(Provider.Claude), new(1, model.Now, null)));
    }

    /// Beside the button for updates, on every page: "main+update-loading".
    private static async Task ShowNewVersion(MainModel model, string[] more)
    {
        if (!more.Any(m => m.StartsWith("update"))) return;
        if (more.Any(m => m.StartsWith("update-waits")))
        {
            (model.InstallsUpdates, model.ShowsWindow, model.HasDialog) = (true, () => true, () => more.Contains("update-waits-more"));
            await model.CheckForUpdateAsync(asked: true);
            return;
        }
        model.DownloadsUpdates = more.Contains("update-loading") || more.Contains("update-cancelled");
        var check = model.CheckForUpdateAsync(asked: true);
        while (model.DownloadsUpdates && !model.UpdateOffer.EndsWith('%')) await Task.Delay(20);
        if (more.Contains("update-loading")) return;
        model.CancelDownload();
        await check;
        if (more.Contains("update-skipped")) model.SkipUpdate();
        if (more.Contains("update-skipped-later")) { model.SkipUpdate(); model.SayUpdate(""); }
    }

    private static async Task<Window> LeftOf(MainModel model, string view)
    {
        var left = model.Agents().Left;
        await left.LookAsync();
        var window = new LeftDialog(model, left);
        left.Confirm = _ => true;
        if (view == "left-stopped") await left.StopAsync(left.Sure[0]);
        return window;
    }

    private static async Task<Window> StoppedOf(MainModel model, string view)
    {
        var stopped = model.Agents().Stopped;
        await stopped.LookAsync();
        var window = new StoppedDialog(model, stopped);
        if (view is "stopped-chosen" or "stopped-opened") stopped.ChooseAll();
        if (view == "stopped-opened") await window.ContinueAsync();
        return window;
    }

    public static async Task Take(MainModel model, string path, string? view, System.Windows.Size? size = null)
    {
        (view, var more) = Split(view);
        await model.LoadAsync();
        ScreenshotLook.Choose(model, more);
        if (more.Contains("hidden")) model.HideNames = true;
        if (more.Contains("rings")) EdgeWindow.ExampleSettings(model);
        await Task.WhenAll(model.PollAsync(), model.RefreshAsync());
        await model.Faults.LookAsync();
        ShowUpdate(model, view);
        await model.LookForWaitingAsync();
        model.Scene?.Then?.Invoke(model);
        Example(model, more);
        await ShowNewVersion(model, more);
        if (view == "claude-hidden") model.Show(Provider.Claude, false);
        if (more.Contains("only-newer")) foreach (var app in Enum.GetValues<Provider>().Where(AppParts.HasDesktop)) model.Show(app, false);
        // After a click on a notification whose details were hidden.
        if (view == "past-hidden-many") for (var i = 1; i <= 21; i++) model.Withhold("ChatGPT has finished", $"Report {i} of the month");
        if (view is "past-hidden" or "past-hidden-many")
        {
            model.Withhold("Claude usage is low", "", () => $"{model.Rows.First(r => r.RealName == "work").Name}: 5-hour limit, 6% left. Resets in 2 hours.");
            model.Withhold("ChatGPT has finished", "Send the monthly report");
            model.SayWithheld();
        }
        if (view is "many-cards" or "many-cards-drag") model.Layout = Layout.Cards;
        if (view is "many-lines") model.Layout = Layout.Lines;
        if (view is "storage-result")
        {
            await model.Storage.ComeAsync();
            // One of them is open by then.
            await model.Storage.CleanAsync(lines => { foreach (var line in lines) line.Chosen = true; return true; });
        }
        if (view is "storage-own")
        {
            await model.Storage.ComeAsync();
            await model.Storage.CleanOwnAsync(lines => { foreach (var line in lines) line.Chosen = true; return true; });
        }
        if (view is "guide-none") await model.DoStepAsync(model.GuideSteps()[0]);
        if (view is "account-grok-bot") { await model.WatchAsync(DemoBackend.GrokBotFolder); await model.RefreshAsync(); }
        if (view is "many-tag") model.Tag = "Berlin";
        if (view is "many-sorted") model.Sort = SortBy.LeastLeft;
        Window window = view switch { "panel" => new TrayPanel(model, () => { }), "account" or "account-grok-bot" or "account-both" or "account-terminal-gone" or "kimi-page" => Shown(new(model), Place.Accounts), "settings" or "settings-unread" => Shown(new(model), Place.Settings), "settings-search" => Searched(new(model), "sound"), "settings-nothing" => Searched(new(model), "printer"), "settings-found" => Searched(new(model), "dark", go: true), "window-settings" => ShownAt(new(model), p => p.WindowsAndUpdates), "window-no-icon" or "internet" or "internet-offline" or "internet-tested" or "internet-failed" or "internet-ways" or "internet-wrong" or "words-no-icon" or "name-no-icon" or "help-offline" or "dictation-offer" => RunsExample.At(model, view), "proxy" or "proxy-saved" or "proxy-lost" or "proxy-wrong" => RunsExample.Proxy(model, view), "start-offer" or "start-offered" => RunsExample.Offer(model), "sync" or "sync-start" or "sync-setup" or "sync-damaged" or "sync-on" or "sync-off" or "sync-back" => await SyncExample.At(model, view), "start-blocked" => ShownAt(new(Starting(model)), p => p.WindowsAndUpdates), "help" => ShownAt(new(model), p => p.Help), "health" or "health-fine" or "health-offline" or "health-running" or "health-stopped" or "health-step" or "health-removed" => await CheckedAsync(ShownAt(new(model), p => p.Help), model, view), "report" or "report-issue" or "report-log" => await Reported(new(model), view), "licence" => LegalWindow.Licence(), "credits" => LegalWindow.Credits(), "own-files" => new CachesDialog(CachesDialog.Own, StorageModel.OwnLines(DemoBackend.OwnFiles)), "window-key-taken" => KeyTaken(new(model), model), "live" or "live-new" or "live-waiting" or "live-done" or "live-two" => await LiveOf(model, view), "risk-chat" => RiskDialog.Example(null, Risk.Chat), "palette" or "palette-typed" or "palette-account" or "palette-names" or "palette-nothing" => Asked(new MainWindow(model), view), "keys" => more.Contains("rings") ? EdgeWindow.ExampleKeys(model) : new KeysDialog(model), "keys-choosing" or "keys-taken" or "keys-original" => ChoosingKey(new(model), view, model), "agent-settings" => new PageWindow(SettingsPage.AtAgents(model)), "alert-settings" => ShownAt(new(model), p => p.Notifications), "terminal-settings" or "terminal-gone" or "tab-missing" or "tab-other" or "tab-found" => ShownAt(new(model), p => p.WindowsAndUpdates), "terminal-folder" => new TerminalFolderDialog(null, model, model.Rows.First(r => r.OpensApart)), "short" or "short-path" or "short-none" or "short-problem" or "short-other" or "short-missing" => new ShortDialog(null, model, model.Rows.First(r => r.OpensApart)), "start-options" or "start-options-newer" => new StartDialog(null, model, model.Rows.First(r => r.OpensApart)),
            "start-options-warning" or "start-options-wrong" or "start-options-pasted" => Typed(new(null, model, model.Rows.First(r => r.OpensApart)), view), "alert-levels" => new LevelsDialog(model), "widgets" or "widget-accounts" or "widget-limits" or "widget-figure" or "widget-past" => WidgetsDialog.Example(model, view), "alert-service" or "alert-service-saved" or "alert-service-telegram" or "alert-service-wrong" or "alert-service-tested" => MessageServiceDialog.Example(model, view), "link-settings" => ShownAt(new(Linked(model)), p => p.AccountsAndFiles), "chatgpt-link" => new AppLinkDialog(model, LinkApp.ChatGpt, [new() { Provider = Provider.ChatGpt, Name = "work", DataDir = "work" }]), "antigravity-link" => new AppLinkDialog(model, LinkApp.Antigravity, [new() { Provider = Provider.Antigravity, Name = "work", DataDir = "work" }]), "claude-code-link" => new AppLinkDialog(model, LinkApp.ClaudeCode, [.. model.Rows.Where(r => r is { Provider: Provider.Claude, IsExtra: true }).Select(r => r.Account)]), "claude-link" => new AppLinkDialog(model, LinkApp.Claude, [.. model.Rows.Where(r => r is { Provider: Provider.Claude, IsExtra: true }).Select(r => r.Account)]), "alert-command" => new CommandDialog(model),
            "how-to" or "how-to-open" or "how-to-demo" => ShownAt(new(model), p => p.HowTo), "info" or "limit-settings" => ShownAt(new(model), p => p.Limits), "usage-settings" => ShownAt(new(model), p => p.Look), "claude-settings" => ShownAt(new(model), p => p.AccountsAndFiles), "tray-settings" => ShownAt(new(Several(model)), p => p.Look), "tray-menu" or "tray-menu-own" => new TrayMenuDialog(view == "tray-menu" ? model : OwnMenu(model)), "tray-accounts" => new TrayAccountsDialog(Several(model)), "storage" or "storage-end" or "storage-measuring" or "storage-stopped" or "storage-failed" or "storage-result" or "storage-own" or "many-storage" => ShownAt(new(model), p => p.Storage), "caches" => new CachesDialog(CachesDialog.Caches, DemoBackend.CacheLines(model.Rows.Select(r => r.Account))), "sound-settings" => ShownAt(new(Held(model)), p => p.Notifications), "mini" => new MiniWindow(model), "backup" or "backup-end" or "backup-done" or "backup-blocked" => ShownAt(new(await BackupShown(model, view)), p => p.BackupAndReset), "backup-restore" => await Restoring(model, more.Contains("kept")), "backup-undo" => new RestoreDialog(model.Backup, (await model.Backup.LookAtUndoAsync())!, false), "backup-reset" => new RestoreDialog(model.Backup, await model.Backup.LookAtResetAsync()), "backup-erase" => new EraseDialog((await model.Backup.LookAtEraseAsync())!), "edge" => EdgeWindow.Example(model, more), "mini-limits" => new MiniLimitsDialog(model),
            "dictation-settings" => new PageWindow(SettingsPage.AtDictation(model)), "dictation-setup" => Setup(model), "dictation-words-own" or "dictation-hidden" => OwnWordsOf(model, view), "past-dictations" or "past-dictations-empty" => PastOf(model, view), "dictation-key-used" => KeyUsed(model), "dictation" => new DictationBar(model.Dictation.Example("")), "dictation-late" => new DictationBar(model.Dictation.ExampleLate()), "dictation-words" => new DictationBar(model.Dictation.Example("Please send me the notes from this morning’s meeting before lunch.")),
            "online" => new OnlineWindow(model, model.Rows.First(r => r.IsExtra && r.Provider == Provider.Claude), _ => { }),
            "tools" => Shown(new(model), Place.Tools), "projects" => Shown(new(model), Place.Projects), "project-details" => await ProjectOf(model), "copy-tools" => await CopyToolsOf(model), "add-tool" => await AddToolOf(model), "code-settings" => new CodeSettingsDialog(null, model, model.AllRows.First(r => r.Provider == Provider.Claude && ToolShelf.CanChange(r.Account))), "code-settings-codex" => new CodeSettingsDialog(null, model, model.AllRows.First(r => r.Provider == Provider.ChatGpt && CodeSettings.Has(r.Account))), "add-hook" => await AddToolOf(model, ToolKind.Hook), "skill-finder" or "skill-finder-files" or "skill-update" or "combine" or "tool-sets" => await MoreToolsOf(model, view), "assistant-files" or "assistant-files-hermes" or "assistant-files-changed" => await AssistantFilesDialog.At(view, model), "ask-assistant" => await AskingOf(model), "services" => ShownAt(new(model), p => p.Services), "service" or "service-new" or "service-more" or "service-from" or "service-compare" => await ServiceOf(model, view), "service-choice" => await Choosing(model),
            "service-desktop" => new DesktopServiceDialog(null, model, (await model.ServicesAsync()).Services[0]), "code-settings-antigravity" => new CodeSettingsDialog(null, model, model.AllRows.First(r => r.Provider == Provider.Antigravity && CodeSettings.Has(r.Account))),
            "savings" => new SavingsDialog(null, await Counted(model.Tokens()), (_, _) => { }), "metrics" => new MetricsDialog(null, model), "own-figures" => await OwnOf(model, r => r.Provider == Provider.Kimi), "own-command" => await OwnOf(model, r => r.Account.Provider == Provider.Claude && r.Name == "work"),
            "computers" => new ComputersDialog(null, model), "phone" => await PhoneOf(model), "phone-off" => new PhoneDialog(null, model), "crew" or "crew-empty" or "crew-agents" or "crew-agent" or "crew-memory" or "crew-task" => await CrewOf(model, view), "planned" => await PlannedOf(model), "terminals" or "terminals-two" => await TerminalsOf(model, view), "terminals-empty" => new TerminalsWindow(model), "saved-commands" => new SavedCommandsDialog(null, model.OwnTerminals), "planned-new" => new PlannedWorkDialog(null, model, null), "planned-event" => new PlannedWorkDialog(null, model, new(Guid.NewGuid(), "Look over the work", MainModel.LinkTo(model.Rows.First(r => r.IsExtra)), @"C:\Projects\website", "Look over what was changed and say what could go wrong.", model.TimeNow.ToLocalTime().DateTime, Repeats.Once) { After = new(WorkEvent.SessionDone, @"C:\Projects\website") }), "risk" => RiskDialog.Example(null, Risk.Unattended),
            "remote-control" => new TerminalFolderDialog(null, model, model.AllRows.First(r => r.Provider == Provider.Claude), forRemote: true),
            "setup" => new SetupDialog(null, model, model.Rows.First(r => model.SetupSources(r).Count > 0)), "google-project" => new ProjectDialog(null, model, model.Rows.First(r => r.Provider == Provider.Antigravity)), "login-file" => new LoginFileDialog(null, model, model.Rows.First(r => r.Provider == Provider.ChatGpt)), "storage-service" => new StorageServiceDialog(model.Sync), "storage-service-s3" => new StorageServiceDialog(model.Sync) { KindBox = { SelectedIndex = 1 } }, "start-options-agy" => new StartDialog(null, model, model.Rows.First(r => r.Provider == Provider.Antigravity)),  "share" or "shares" => new ShareDialog(null, model, model.Rows.First(r => r.Name == "studio")), "several-details" => new SeveralDialog(null, model, [.. model.Rows.Where(r => r.IsExtra)]), "many-details" => new DetailsDialog(null, model, model.Rows.First(r => r.Account.Tags.Count > 4)), "details" or "details-broken" => new DetailsDialog(null, model, model.Rows.First(r => r.Account.Note?.Length > 0)), "browser" => new BrowserDialog(null, model, model.Rows.First(r => r.OpensApart)), "remove" => new RemoveDialog(null, model, model.Rows.First(r => r.Account.Imported)),
            "tokens" or "tokens-plans" or "tokens-limits" or "tokens-resets" or "tokens-look" or "tokens-look-chats" or "tokens-look-none" or "tokens-look-change" or "tokens-look-early" or "tokens-activity" => TokensPage.At(view, Shown(new(model), Place.Usage)), "prices" => new PricesDialog(await Counted(model.Tokens())), "folders" => new PlacesDialog(await Counted(model.Tokens())), "signins" => new SignInsDialog(model), "own-folder" => FolderDialog.Example(model, "", null), "own-folder-found" => FolderDialog.Example(model, "client", @"D:\Work\kimi for a client"), "browser-signin" or "code-signin" or "claude-signin" or "kimi-signin" or "grok-signin" => await Asked(model, view), "export-accounts" => new ExportAccountsDialog(model) { WithLogins = { IsChecked = true } }, "import-accounts" => await Looked(new ImportAccountsDialog(model)), "picture" => new SharePictureDialog(await Counted(model.Tokens())), "add-kimi" => NameDialog.AddTo(Provider.Kimi, model), "news" => new NewsWindow(model), "limits" => new LimitsDialog(model), "subscriptions" => Shown(new(model), Place.Subscriptions), "commands" => new CommandsDialog(model), "chats" => Shown(new(model), Place.Conversations), "chat" => new ChatWindow(DemoChat(more.Contains("newer"))), "hand-over" or "hand-over-end" => HandOverDialog.At(view, await Read(DemoChat(false))), "helpers" => new HelpersWindow(DemoHelpers()), "past-map" => new PastMapWindow(new ChatsModel(new DemoBackend(), new DemoBackend().Accounts, () => DateTimeOffset.Now, default).PastMap()), "files" or "files-many" or "files-other" or "files-odd" => new MadeFilesWindow(DemoMade(view)), "secrets" or "secrets-found" or "secrets-looking" or "secrets-none" or "secrets-failed" or "secrets-harmless" => new SecretsWindow(new ChatsModel(new DemoBackend() { SecretsView = view }, new DemoBackend().Accounts, () => DateTimeOffset.Now, default).Secrets()), "agents" => Shown(new(model), Place.Agents), "answers" => new AnswersDialog(model), "ask" => new AskWindow(DemoAsk("Bash", """{"command":"npm publish --access public","description":"Publish the package"}"""), 1), "ask-codex" => new AskWindow(DemoAskOfCodex(), 0), "ask-hold" => new AskWindow(DemoHold(), 0), "ask-question" => new AskWindow(DemoAsk("AskUserQuestion", """{"questions":[{"question":"Which database should the app use?","options":[{"label":"SQLite","preview":"+------------+      +----------------------+      +---------------------+\n| shop.exe   | ---> | shop.db (one file)   | ---> | backup every night  |\n+------------+      +----------------------+      +---------------------+","description":"One file, nothing to install"},{"label":"PostgreSQL","description":"For many people at once"}]},{"question":"What should be tested?","multiSelect":true,"options":[{"label":"Sign-in"},{"label":"Search"},{"label":"Export"}]}]}"""), 0), "ask-plan" => new AskWindow(DemoAsk("ExitPlanMode", """{"plan":"# Faster search\n\n1. Add an index for the names\n2. Read the list in parts of 100\n3. Measure again"}"""), 0),
            "status-line" or "status-line-space" or "status-line-end" => new StatusLineDialog(null, model, model.Rows.First(r => r.Account is { Provider: Provider.Claude, IsDefault: true })), "status-line-other" => new StatusLineDialog(null, model, model.Rows.First(r => r.Account is { Provider: Provider.Claude, Name: "work" })),
            "status-line-ours" => new StatusLineDialog(null, model, model.Rows.First(r => r.Name == "studio")), "status-line-agy" => new StatusLineDialog(null, model, model.Rows.First(r => r.Account.Provider == Provider.Antigravity)), "status-line-codex" => new StatusLineDialog(null, model, model.Rows.First(r => r.Account.Provider == Provider.ChatGpt)),
            "left" or "left-stopped" or "left-empty" => await LeftOf(model, view), "stopped" or "stopped-chosen" or "stopped-opened" or "stopped-empty" => await StoppedOf(model, view),
            "past" or "past-empty" or "past-off" or "past-kept" or "past-gone" or "past-left" => new PastNoticesDialog(Muted(model, view)), "muted-settings" or "muted-kept" or "past-settings" => ShownAt(new(Muted(model, view)), p => p.Notifications), "muted-levels" => new LevelsDialog(Muted(model, view)),
            "ask-usage" => new AskUsageDialog(model.OmniGraftProgram, model.NamesSent, []) { Model = model }, "ask-usage-space" => new AskUsageDialog(model.OmniGraftProgram.Replace("you", "Your Name"), model.NamesSent, [new("OMNIGRAFT_HOME", @"D:\My accounts\.omnigraft")]),
            // One that names what it covers.
            "limit" => new LimitWindow(null, model, model.Rows.First(r => r.HasLimits), "Fable weekly"), _ => new MainWindow(model) };
        // A page that is in a window of its own: that window with "own", or with "out" what the main one shows meanwhile.
        if (window is MainWindow main && Enum.Parse<Place>(main.PageNow) is var apart && more.Contains("own")) window = main.MakeOut(apart);
        else if (window is MainWindow other && more.Contains("out")) other.MakeOut(Enum.Parse<Place>(other.PageNow));
        // After a click on a notification whose details were hidden.
        if (window is OutWindow told && more.Contains("news"))
        {
            model.Withhold("Claude usage is low", "", () => $"{model.Rows.First(r => r.RealName == "work").Name}: 5-hour limit, 6% left. Resets in 2 hours.");
            model.Withhold("Your budget", "80% of what you wanted to use this month is used.");
            model.SayWithheld();
            told.Strip.Visibility = Visibility.Visible;
        }
        (window.Left, window.Top, window.WindowStartupLocation, window.ShowInTaskbar, window.ShowActivated) = (-20_000, 0, WindowStartupLocation.Manual, false, false);
        var root = (FrameworkElement)window.FindName("Root");
        // Windows keeps a window about as small as the screen, unless it is told a larger size in answer to WM_GETMINMAXINFO.
        if (size is not null) System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle()).AddHook((nint _, int message, nint _, nint sizes, ref bool _) =>
        {
            if (message == 0x24) { Marshal.WriteInt32(sizes, 32, 10_000); Marshal.WriteInt32(sizes, 36, 10_000); }
            return 0;
        });
        if (size is { } wanted) (window.Width, window.Height) = (wanted.Width, wanted.Height);
        var page = (window as MainWindow)?.Page ?? (window as OutWindow)?.Page;
        window.Show();
        if (more.Contains("covered"))
        {
            Covered.Cover(window);
            root = (FrameworkElement)window.Content;
        }
        if (more.Contains("locked"))
        {
            var locking = new Locking(new DemoBackend(), new(() => [window], w => w == window));
            locking.Save(AppLock.None.WithPassword("made up") with { Hello = true });
            locking.Lock();
            root = (FrameworkElement)window.Content;
        }
        if (window is LoginFileDialog file && more.Contains("open")) await file.ShowAsync();
        if (window is EdgeWindow edge) root = await edge.ShowExample(more);
        if (view?.StartsWith("secrets-") == true && window is SecretsWindow secrets) await secrets.ShowExampleAsync(view);
        if (view == "account-grok-bot" && page is AccountsPage bot) bot.Choose(model.Rows.First(r => GrokBot.Is(r.Account)));
        if (view == "account-both" && page is AccountsPage both) both.Choose(model.Rows.First(r => r.SecondTitle.Length > 0));
        if (view == "account" && page is AccountsPage accounts) accounts.Choose(model.Rows.First(r => more.Contains("old-runs") ? r is { IsExtra: true, IsOpen: true } : r.Account.Note?.Length > 0));
        if (view == "storage-stopped")
        {
            while (!model.Storage.HasReport) await Task.Delay(50);
            await model.Storage.MeasureOrStopAsync();
            while (model.Storage.IsMeasuring) await Task.Delay(50);
        }
        if (view == "past-gone" && window is PastNoticesDialog past)
        {
            await past.Ready;
            await past.LeadAsync(past.List.Items.Cast<PastNoticeRow>().First(r => r.Text.StartsWith(PastNoticesModel.Removed)));
        }
        if (view == "account-terminal-gone" && page is AccountsPage list)
        {
            var row = model.Rows.First(r => r.Account.Note?.Length > 0);
            list.Choose(row);
            await model.OpenTerminalAsync(row);
        }
        if (view == "kimi-page")
        {
            var row = model.Rows.First(r => r.HasOwnPage);
            ((AccountsPage)page!).Choose(row);
            await model.OpenPageAsync(row);
        }
        if (view is "many-account") ((AccountsPage)page!).Choose(model.Rows.First(r => r.Account.Tags.Count > 4));
        if (view is "several" or "several-one" or "several-none" or "several-actions" or "several-closed" or "several-failed" or "several-failed-bar" or "several-busy" or "many-several")
        {
            var its = (AccountsPage)page!;
            its.ShowSeveral([.. model.Rows.Where(r => view != "several-none").Skip(1).Take(view switch { "several-one" => 1, "several" or "several-actions" => 2, _ => 99 })], opens: view is not ("several" or "several-one" or "several-none" or "several-failed-bar"));
            if (view == "several-closed") await model.Several.EndAsync([.. model.Rows.Where(r => r.CanQuit)], restarts: false, _ => true);
            // They were read just before.
            if (view.StartsWith("several-failed")) await model.Several.RefreshAsync(its.Picked);
            if (view == "several-busy") model.Several.Hold(its.Picked);
        }
        if (view is "how-to-open" or "info" && page is SettingsPage helped)
        {
            if (view == "info") helped.OpenInfo("Show the pace"); else helped.ShowHowTo(HowTos.For(Place.Accounts));
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }
        if (view == "how-to-demo" && page is SettingsPage tries) await tries.HowToPart.TryDemoAsync();
        if (more.Contains("moving") && window is MainWindow moving) moving.Dragging.Hold(moving.PlacesNow[4], moving.PlacesNow[1], after: false);
        if (more.Contains("pages") && page is SettingsPage pages) { pages.PagesCard.BringIntoView(new(0, 0, 1, 2000)); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); }
        if (more.Contains("sizes") && page is SettingsPage sizes) { sizes.SizeAndTime.BringIntoView(new(0, 0, 1, 2000)); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); }
        if (more.Contains("backs") && page is SettingsPage backs) { backs.BackPart.BringIntoView(new(0, 0, 1, 2000)); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); }
        if (more.Contains("fonts") && page is SettingsPage fonts) { fonts.FontPart.BringIntoView(new(0, 0, 1, 2000)); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); }
        if (view is "tab-missing" or "tab-other" or "tab-found" && page is SettingsPage tab) { if (more.Contains("copied")) { tab.CopyText = _ => { }; tab.TabButton.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); } tab.TabLine.BringIntoView(new(0, 0, 1, 2000)); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); }
        if (view == "commands" && more.Contains("end")) { ((System.Windows.Controls.ScrollViewer)window.FindName("Scroller")).ScrollToEnd(); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); }
        if (more.Contains("ownkey") && window is KeysDialog keys) { keys.Of(KeyAction.Subscriptions).Line.BringIntoView(); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); }
        if (view is "many-sorted") ((AccountsPage)page!).FilterButton.IsChecked = true;
        if (view is "many-drag" or "many-cards-drag") ((AccountsPage)page!).ShowDrag();
        var scroller = page?.FindName("Scroller") as System.Windows.Controls.ScrollViewer;
        // At the size asked for, the picture is what a person sees.
        if (size is not null) scroller = null;
        // The window counts by itself.
        while (page?.DataContext is TokensModel { CanCount: false } or ChatsModel { Rows.Count: 0 } or AgentsModel { Rows.Count: 0 }) await Task.Delay(50);
        // One that has finished, with what it says it did.
        if (more.Contains("finished") && page?.DataContext is AgentsModel agents) { agents.Selected = agents.Rows.First(r => r.Agent.State == AgentState.Idle); await agents.ClaimsRead; }
        // Tall enough for the whole list, so nothing is cut off.
        for (var i = 0; i < 3; i++)
        {
            await Task.Delay(200);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            if (scroller is not null) window.Height = window.ActualHeight + Math.Ceiling(scroller.ScrollableHeight * TextSize.Scale);
        }
        // What is below the end of the screen with large text.
        if (view is "status-line-end" or "storage-end" or "backup-end" or "backup-blocked" or "many-storage" or "past-settings")
        {
            ((System.Windows.Controls.ScrollViewer)(page ?? (FrameworkElement)window).FindName("Scroller")).ScrollToEnd();
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }
        if (view is "storage-own" && page is SettingsPage storage)
        {
            storage.StoragePart.OwnCard.BringIntoView();
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }
        if (window is TerminalsWindow terminals && view != "terminals-empty")
        {
            await terminals.Started;
            for (var i = 0; i < 100 && model.OwnTerminals.Tabs.Any(t => (t == model.OwnTerminals.Left || t == model.OwnTerminals.Right) && !t.IsRunning); i++) await Task.Delay(100);
            await Task.Delay(1000);
            await terminals.HoldStillAsync();
            // Nobody is there to answer whether it may close.
            model.OwnTerminals.IsEnding = true;
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }
        await RunsExample.ShowAsync(model, view);
        await SyncExample.ShowAsync();
        // Windows makes no window higher than the screen.
        if (scroller is { ScrollableHeight: > 0 })
        {
            window.Content = null;
            window.Content = new System.Windows.Controls.ScrollViewer { Content = root, VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Hidden };
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Picture.Save(Picture.Render(root, new(root.ActualWidth * TextSize.Scale, root.ActualHeight * TextSize.Scale), Sharpness), path);
        if (window is LiveWindow held) held.End(); else window.Close();
    }

    /// How a person can have set up the panel by the clock and the menu.
    private static void Example(MainModel model, string[] more)
    {
        if (more.Contains("screens") || more.Contains("screen-gone"))
        {
            static ScreenNow Made(int left, int width, int height, string id) => new(new(left, 0, width, height - 48), 1) { Whole = new(left, 0, width, height), Id = id };
            ScreenNow[] made = [Made(0, 1920, 1080, "a"), Made(1920, 2560, 1440, "b"), Made(-1280, 1280, 1024, "c")];
            MainModel.Screens = () => made;
            model.OpenOn = model.OpenOnChoices[^1];
            if (more.Contains("screen-gone")) MainModel.Screens = () => made[..1];
        }
        if (more.Contains("tags")) model.PanelGrouping = PanelGrouping.Tag;
        if (more.Contains("ungrouped")) model.PanelGrouping = PanelGrouping.Nothing;
        if (more.Contains("compact")) model.PanelSize = PanelSize.Compact;
        if (more.Contains("ownkey")) model.Keys.Choose(KeyAction.Agents, KeyCombination.Read("F7")!);
        if (!more.Contains("hiding")) return;
        model.ShowPage(Place.Subscriptions, false);
        model.ShowPage(Place.Agents, false);
        model.MovePage(Place.Conversations, Place.Usage, after: false);
    }

    private static StartDialog Typed(StartDialog dialog, string view) { if (view == "start-options-pasted") dialog.ShowPasted("-----BEGIN CERTIFICATE-----\nMIIB"); else dialog.Show(view == "start-options-warning" ? "--dangerously-skip-permissions" : "--continue"); return dialog; }
    private static PageWindow OwnWordsOf(MainModel model, string view)
    {
        model.Dictation.ExampleWords();
        (model.Settings.Dictation.Language, model.Settings.Dictation.KeepPast) = ("en", true);
        if (view == "dictation-hidden") model.Settings.HideNames = true;
        return new(SettingsPage.AtDictation(model));
    }
    private static async Task<AddToolDialog> AddToolOf(MainModel model, ToolKind kind = ToolKind.Server)
    {
        var its = new ToolsModel(model);
        await its.ReadAsync();
        var dialog = new AddToolDialog(null, its);
        dialog.Choose(kind);
        return dialog;
    }
    private static async Task<Window> AskingOf(MainModel model)
    {
        var dialog = new AskAssistantDialog(null, model, ToolHelp.PromptForMissing(Provider.Kimi, onServer: false), ToolHelp.PromptForMissing(Provider.Kimi, onServer: true));
        await dialog.Shown;
        dialog.AccountBox.SelectedIndex = 0;
        return dialog;
    }
    private static async Task<Window> MoreToolsOf(MainModel model, string view)
    {
        var its = new ToolsModel(model);
        await its.ReadAsync();
        if (view == "skill-update")
        {
            var place = its.Rows.SelectMany(r => r.Places).First(p => p.CanLook);
            return new SkillUpdateDialog(null, its, place, (await its.LookAsync(place))!);
        }
        if (view == "combine")
        {
            var dialog = new CombineDialog(null, its) { NameBox = { Text = "ready-to-merge" }, WhatBox = { Text = "Checks the change and writes its tests" } };
            dialog.Take();
            dialog.PartBox.SelectedIndex = 1;
            dialog.Take();
            await dialog.Shown;
            return dialog;
        }
        if (view == "tool-sets")
        {
            var sets = new ToolSetsDialog(null, its);
            await sets.ReadAsync();
            return sets;
        }
        var finder = new SkillFinderDialog(null, its) { WordsBox = { Text = "release notes" } };
        await finder.LookAsync();
        if (view == "skill-finder") return finder;
        await finder.ListAsync("example/skills");
        finder.SkillsList.SelectedIndex = 1;
        await finder.ShowInsideAsync();
        finder.FilesList.SelectedIndex = 2;
        return finder;
    }
    private static async Task<Window> ServiceOf(MainModel model, string view)
    {
        var all = (await model.ServicesAsync()).Services;
        if (view == "service-compare")
        {
            var compare = new CompareDialog(null, model, all);
            compare.Add();
            compare.ServiceChoice.SelectedIndex = 1;
            compare.Add();
            await compare.AskAsync();
            return compare;
        }
        var dialog = view == "service-from" ? new ServiceDialog(null, model, all[1] with { Id = "" }, null, Phrase.Of("a link")) : new ServiceDialog(null, model, view == "service-new" ? new() : all[0]);
        if (view == "service-more") dialog.ContentRendered += (_, _) => { dialog.MoreBox.IsExpanded = true; dialog.UpdateLayout(); dialog.Scroller.ScrollToEnd(); };
        return dialog;
    }
    private static async Task<Window> PhoneOf(MainModel model)
    {
        model.Settings.AcceptedRisks.Add($"{Risk.Phone}");
        await model.TurnPhonePageAsync(true);
        return new PhoneDialog(null, model);
    }
    /// A picture is taken as the person sees it, and its window is never the one in front.
    private static LiveWindow InFront(LiveWindow its) { its.LeftPane.IsInFront = its.RightPane.IsInFront = () => true; return its; }
    /// The chats: before one begins, at work with a question, done, and two side by side.
    private static async Task<Window> LiveOf(MainModel model, string view)
    {
        var desk = model.Live;
        var its = desk.New(@"C:\Projects\website")!;
        if (view is "live-new") return InFront(new(desk));
        async Task Heard(LiveModel of) { for (var i = 0; i < 50 && !of.HasAsk; i++) await Task.Delay(20); }
        its.TrustsFolder = true;
        await its.BeginAsync();
        its.Draft = "The total in the checkout is too high. Find out why and fix it.";
        await its.SendAsync();
        await Heard(its);
        if (view is "live-waiting") { its.Draft = "Then add a test for it."; await its.SendAsync(); }
        if (view is not ("live-done" or "live-two")) return InFront(new(desk));
        foreach (var button in its.Ask!.Buttons) button.Look();
        its.Ask.Unlock();
        its.Ask.SeenAll();
        await its.AnswerAsync(its.Ask.Buttons[0]);
        await Task.Delay(100);
        if (view is "live-done") return InFront(new(desk));
        var other = desk.New(@"C:\Projects\notes", model.Rows.First(r => r.Provider == Provider.ChatGpt && LiveChats.WhyNot(r.Account) is null).Account)!;
        await other.BeginAsync();
        other.Draft = "Look for links that no longer work.";
        await other.SendAsync();
        await Heard(other);
        desk.Split(other);
        desk.Show(its);
        desk.Split(other);
        return InFront(new(desk));
    }
    private static async Task<Window> CrewOf(MainModel model, string view)
    {
        var homes = model.Rows.Where(r => r.IsExtra).ToList();
        var (one, two) = (MainModel.LinkTo(homes[0]), MainModel.LinkTo(homes[1]));
        var (site, notes) = (@"C:\Projects\website", @"C:\Projects\notes");
        var crew = model.Crew;
        if (view is "crew-empty") return new CrewWindow(model);
        await crew.LoadAsync();
        var tester = new OwnAgent(Guid.NewGuid(), "Tester", one, site, "You only look for mistakes and say where they are. You never change anything.");
        var helper = new OwnAgent(Guid.NewGuid(), "Secretary", two, notes, "You keep my notes in order.") { IsAssistant = true, MayChange = true, Ideas = [new(Guid.NewGuid(), true, "Meetings are on Tuesdays"), new(Guid.NewGuid(), false, "Sort the notes of December")] };
        await crew.SaveAgentAsync(tester);
        await crew.SaveAgentAsync(helper);
        await crew.SaveMemoryAsync(helper, string.Join("\n", "- Prefers short lists", "- The folder “old” is not needed any more", ""));
        if (view is "crew-agent") return new OwnAgentDialog(null, model, helper);
        if (view is "crew-memory") return new MemoryDialog(null, model, helper);
        if (view is "crew-task") return new BoardCardDialog(null, model, null);
        BoardCard Of(string title, string text, CardState state) => new(Guid.NewGuid(), title, text, one, site) { State = state, Begun = model.TimeNow.AddMinutes(-40), Ended = state > CardState.Working ? PlannedEnd.Done : PlannedEnd.None, Said = state > CardState.Working ? "The total counted the discount twice. I corrected that and added a test for it." : "" };
        await crew.SaveCardAsync(Of("Look for links that no longer work", "Look for links that no longer work.", CardState.ToDo) with { Agent = tester.Id });
        await crew.SaveCardAsync(Of("", "Write a short text for the page about us.", CardState.ToDo) with { MayChange = true, WantsCopy = true });
        await crew.SaveCardAsync(Of("Fix the total in the checkout", "Fix the total.", CardState.ToReview) with { MayChange = true, WantsCopy = true, Copy = @"C:\Projects\website-copies\fix-the-total-3f2a", Branch = "omnigraft/fix-the-total-3f2a", Session = "made-up" });
        await crew.SaveCardAsync(Of("Sum up last week", "Sum up last week.", CardState.Done));
        await crew.SaveCardAsync(Of("Check the texts for typing mistakes", "Check the texts.", CardState.Working));
        return new CrewWindow(model, view is "crew-agents" ? CrewPart.Agents : CrewPart.Board);
    }
    private static async Task<Window> TerminalsOf(MainModel model, string view)
    {
        await model.OwnTerminals.OpenAsync(model.Rows.First(r => r.OpensApart && r.Provider == Provider.Claude).Account);
        await model.OwnTerminals.OpenAsync(null);
        if (view == "terminals-two") model.OwnTerminals.SwitchSplit();
        return new TerminalsWindow(model);
    }

    private static async Task<Window> PlannedOf(MainModel model)
    {
        var (its, day) = (MainModel.LinkTo(model.Rows.First(r => r.IsExtra)), DateTime.Today.AddDays(1));
        await model.Planned.SaveAsync(new(Guid.NewGuid(), "Morning summary", its, @"C:\Projects\website", "Sum up what changed since yesterday.", day.AddHours(8), Repeats.Workdays));
        await model.Planned.RunAsync(model.Planned.Rows[0].Its);
        await model.Planned.SaveAsync(new(Guid.NewGuid(), "", its, @"C:\Projects\notes", "Look for links that no longer work.", day.AddHours(20), Repeats.Once));
        return new PlannedDialog(null, model);
    }
    private static async Task<StartDialog> Choosing(MainModel model)
    {
        var row = model.Rows.First(r => r.OpensApart);
        await model.UseServiceAsync(row, (await model.ServicesAsync()).Services[0].Id);
        return new(null, model, row);
    }
    private static async Task<ProjectDetailsDialog> ProjectOf(MainModel model)
    {
        var its = new ProjectsModel(model);
        await its.ReadAsync();
        return new(null, its, its.Rows[0]);
    }
    private static async Task<CopyToolsDialog> CopyToolsOf(MainModel model)
    {
        var its = new ToolsModel(model);
        await its.ReadAsync();
        return new(null, its, its.CopySources[0], null);
    }
    private static DictationsDialog PastOf(MainModel model, string view)
    {
        if (view == "past-dictations-empty") model.Dictation.Past = new DemoDictations { IsEmpty = true }; else model.Settings.Dictation.KeepPast = true;
        return new(model.Dictation);
    }
    private static PageWindow Setup(MainModel model) { model.Dictation.ExampleSetup(); return new(SettingsPage.AtDictation(model)); }

    private static MainModel Starting(MainModel model) { model.StartsWithWindows = true; return model; }
    private static async Task<Window> Reported(ReportDialog dialog, string view)
    {
        await dialog.Looked;
        if (view == "report-issue") dialog.IssueButton.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        if (view == "report-log") dialog.ContentRendered += (_, _) => dialog.LogBox.IsChecked = true;
        return dialog;
    }

    /// The health check as it was found, while it runs, or stopped in the middle.
    private static async Task<Window> CheckedAsync(Window window, MainModel model, string view)
    {
        var check = model.Health.CheckOrStopAsync();
        if (view is "health-running" or "health-stopped") await Task.Delay(1500);
        if (view == "health-running") return window;
        if (view == "health-stopped") _ = model.Health.CheckOrStopAsync();
        await check;
        if (view == "health-fine") window.ContentRendered += (_, _) => AccountsPage.Parts(window).OfType<HealthBox>().First().FinePart.IsExpanded = true;
        if (view == "health-step") await model.Health.GoAsync(model.Health.NeedsYou[0]);
        return window;
    }

    private static MainWindow KeyTaken(MainWindow window, MainModel model)
    {
        model.OpenKey.Start(key => key?.Key == 'K' ? Phrase.Of($"Another program already uses {key}.") : null);
        foreach (var key in new[] { "Ctrl+Shift+O", "Ctrl+Shift+K" }) model.OpenKey.Choose(KeyCombination.Read(key)!);
        return ShownAt(window, p => p.WindowsAndUpdates);
    }

    /// The key for dictation already does something in the windows.
    private static PageWindow KeyUsed(MainModel model)
    {
        model.Keys.Choose(KeyAction.Names, KeyCombination.Read("F9")!);
        model.Dictation.ExampleKeyUsed();
        return new(SettingsPage.AtDictation(model));
    }

    private static KeysDialog ChoosingKey(KeysDialog dialog, string view, MainModel model)
    {
        if (view == "keys-original")
        {
            model.Keys.Choose(KeyAction.Names, KeyCombination.Read("Ctrl+J")!);
            model.OpenKey.Start(_ => null);
            model.OpenKey.Choose(KeyCombination.Read("Ctrl+Shift+H")!);
            dialog.GoBackForAll();
            return dialog;
        }
        dialog.Of(KeyAction.Palette).Press(System.Windows.Input.Key.J, System.Windows.Input.ModifierKeys.Control);
        var its = dialog.Of(KeyAction.Names);
        its.Open();
        if (view == "keys-taken") its.Press(System.Windows.Input.Key.F, System.Windows.Input.ModifierKeys.Control);
        return dialog;
    }

    private static MainModel OwnMenu(MainModel model)
    {
        foreach (var item in new[] { TrayItem.Mini, TrayItem.StartWithWindows, TrayItem.Updates }) model.ShowTrayItem(item, false);
        for (var i = 0; i < 4; i++) model.MoveTrayItem(TrayItem.Accounts, up: true);
        return model;
    }

    private static MainModel Several(MainModel model) { (model.TrayShows, model.TrayStyle) = (Settings.SeveralAccounts, TrayStyle.Ring); return model; }

    /// With a sound file that is gone, and a notification that waits.
    private static MainModel Held(MainModel model)
    {
        (model.Settings.LimitSound, model.Settings.LimitSoundFile, model.QuietInFront, model.IsInFront) = (WindowsSounds.Own, @"C:\Sounds\bell.wav", true, () => true);
        model.Quiet.Hold("Claude usage is low", "work: 5-hour limit, 6% left.", keep: true, aboutLimit: true);
        return model;
    }

    private static MainModel Muted(MainModel model, string view)
    {
        if (view is "past-off" or "past-kept") model.KeepNotices = false;
        if (view.StartsWith("muted")) (model.TellsOfChatGpt, model.HideDetails, model.KeepNotices) = (false, true, view != "muted-settings");
        return model;
    }

    private static MainModel Linked(MainModel model) { foreach (var links in model.AllLinks) links.IsTaken = true; return model; }

    private static MainWindow ShownAt(MainWindow window, Func<SettingsPage, SettingCategory> category)
    {
        var page = (SettingsPage)window.Go(Place.Settings);
        page.Choose(category(page));
        return window;
    }

    private static MainWindow Searched(MainWindow window, string words, bool go = false)
    {
        var page = (SettingsPage)window.Go(Place.Settings);
        page.SearchBox.Text = words;
        if (go) window.ContentRendered += (_, _) => page.Go(page.Find(words)[0].Setting);
        return window;
    }

    private static PaletteWindow Asked(MainWindow window, string view)
    {
        // Until its settings are bound, they have no names.
        window.Dispatcher.Invoke(() => { window.MakePalette(); }, DispatcherPriority.Send);
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var palette = window.MakePalette();
        palette.Box.Text = view switch { "palette-typed" => "work", "palette-account" => "details claude", "palette-names" => "names", "palette-nothing" => "printer", _ => "" };
        return palette;
    }

    private static MainWindow Shown(MainWindow window, Place place) { window.Go(place); return window; }

    private static ChatModel DemoChat(bool isNewer)
    {
        var backend = new DemoBackend { HasNewer = isNewer };
        return new(backend, backend.LoadChats(backend.Accounts().First(a => a.IsDefault && a.Provider == (isNewer ? Provider.Kimi : Provider.Claude)), default).Chats[0]);
    }

    private static async Task<HandOverModel> Read(ChatModel chat) { await chat.ReadAsync(); return chat.HandOver(); }

    private static HelpersModel DemoHelpers()
    {
        var backend = new DemoBackend();
        var helpers = DemoChats.Helpers(backend.LoadChats(backend.Accounts().First(a => a is { Provider: Provider.Claude, IsDefault: true }), default).Chats[0]);
        return new(backend, "Fix the checkout total", helpers, helpers, () => DateTimeOffset.Now);
    }

    private static MadeFilesModel DemoMade(string view)
    {
        var backend = new DemoBackend();
        var chat = backend.LoadChats(backend.Accounts().First(a => a is { Provider: Provider.Claude, IsDefault: true }), default).Chats[0];
        var model = new MadeFilesModel(backend, chat.Title, DemoFiles.Of(chat, many: view == "files-many"), chat.Folder, hasHelpers: true, () => DateTimeOffset.Now);
        if (view == "files-other") model.Selected = model.Rows.First(r => r.File.Path.StartsWith(@"\\", StringComparison.Ordinal));
        if (view == "files-odd") model.Selected = model.Rows[^1];
        return model;
    }

    private static async Task<Window> OwnOf(MainModel model, Func<AccountRow, bool> which)
    {
        await model.ReadOwnFiguresAsync();
        return new OwnFiguresDialog(null, model, model.Rows.First(which));
    }

    private static async Task<TokensModel> Counted(TokensModel tokens)
    {
        await tokens.CountAsync();
        return tokens;
    }
}
