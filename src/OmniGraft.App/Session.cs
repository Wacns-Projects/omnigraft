using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using OmniGraft.Core;
using Velopack;
using Velopack.Locators;

namespace OmniGraft.App;

/// <summary>The running app: one window, the tray icon and the timers.</summary>
internal sealed class Session
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);

    private readonly Application app;
    private readonly MainModel model;
    private readonly MainWindow window;
    private readonly Tray tray;
    private readonly TrayPanel panel;
    private readonly WindowKeeper keeper;

    /// The window in front is one of OmniGraft, or the panel by the clock. Whoever uses one of them needn't be told about limits.
    internal static bool IsInUse(nint front, MainWindow main, Window panel) => main.IsInUse(front) || WindowFamily.Has(WindowFamily.Handle(panel), front);

    private readonly Task loaded;
    private bool quitting;
    private AskWindow? question;
    private string? asksAt, saysAt;

    public Session(Application app, MainModel model, bool background, bool noWindow, EventWaitHandle? shown, string? pipe, ChatLink? link, EventWaitHandle? answered, StartResult? began = null, bool minimized = false, bool behind = false, LeftWindow? left = null, string? serviceLink = null)
    {
        (this.app, this.model) = (app, model);
        window = new MainWindow(model) { Quit = QuitIfAgreed, ComeForward = Show };
        if (model.Scene is not null) DemoProcess.WhenAsked(() => app.Dispatcher.BeginInvoke(Quit));
        if (model.Scene is null) _ = Task.Run(PastedPictures.Clear);
        model.Lock.ShowMain = Show;
        model.Lock.Start();
        System.Windows.Input.InputManager.Current.PreProcessInput += (_, e) => { if (e.StagingItem.Input is System.Windows.Input.KeyEventArgs or System.Windows.Input.MouseEventArgs && IsUse(e.StagingItem.Input)) model.Lock.LastUse = DateTime.UtcNow; };
        Every(TimeSpan.FromSeconds(20), () => { model.Lock.LookAtTime(DateTime.UtcNow); return Task.CompletedTask; });
        keeper = new(window, model) { HasIcon = () => model.ShowsTrayIcon && tray!.IsThere };
        window.ComeBackTo(model.Settings.LastPage);
        if (left is not null) window.ComeBackAs(left);
        // Told to every window when Explorer has started again, also to a hidden one.
        var again = RegisterWindowMessage("TaskbarCreated");
        System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle())?.AddHook((nint _, int message, nint _, nint _, ref bool _) =>
        {
            if (message == again) model.AgentAlerts.MarkAgain();
            return 0;
        });
        Program.ButtonsSorted += () => app.Dispatcher.BeginInvoke(model.AgentAlerts.MarkAgain);
        panel = new TrayPanel(model, Show);
        tray = new Tray(model, Show, panel, QuitIfAgreed);
        // The demo's accounts aren't real, so nothing by the clock should stand for them.
        var accounts = new AccountTray(model, a => shown is null ? null : AccountIcon.For(a, AccountStore.DefaultRoot));
        model.Polled += accounts.Update;
        model.NamesChanged += accounts.Update;
        var key = new HotKey(() => model.Pressed(model.UsageKey, panel.ToggleByKey));
        model.UsageKey.Start(key.Take);
        KeyTip.Everywhere = model.Keys;
        var opens = new HotKey(() => model.Pressed(model.OpenKey, keeper.Toggle));
        model.OpenKey.Start(opens.Take);
        Every(TimeSpan.FromMinutes(1), () => { model.UsageKey.TryAgain(); model.OpenKey.TryAgain(); return Task.CompletedTask; });
        app.Exit += (_, _) => { key.Dispose(); opens.Dispose(); };
        app.Exit += (_, _) => { model.Reopening.Quits(); model.UnnameWindows(); model.Quit(); model.AgentAlerts.Close(); tray.Dispose(); accounts.Dispose(); model.CloseDemo(); };
        app.SessionEnding += (_, _) => { quitting = true; model.OwnTerminals.IsEnding = true; model.Reopening.WindowsEnds(); keeper.Remember(); foreach (var its in model.Followers) its.Stop(); SignOut.Wait(window, model.Backup); };
        app.DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            if (Problem.IsNew(e.Exception)) model.Log(new(LogEvent.Crash, Error: e.Exception));
            model.Say(Problem.Describe(e.Exception, Phrase.Of("Something went wrong. If OmniGraft misbehaves, quit it and open it again.")), true);
        };
        window.Closing += (_, e) =>
        {
            if (quitting) { keeper.Remember(); return; }
            e.Cancel = true;
            // Nobody wants a demo that goes on by the clock.
            if (model.Scene is not null) { Quit(); return; }
            if (!keeper.Close()) { QuitIfAgreed(); return; }
            if (model.Settings.ToldAboutTray || window.IsVisible || model.IsUpdating) return;
            model.Settings.ToldAboutTray = true;
            model.SaveSettings();
            var where = Phrase.Of("Open it from its icon by the clock. To stop it, right-click the icon and choose Quit.");
            tray.Tell(Phrase.Of("OmniGraft is still running"), where, undetailed: where);
        };
        model.Sound.Play = sound => _ = Sounds.Windows.Play(sound);
        model.Sound.Stop = () => _ = Sounds.Windows.Stop();
        model.IsInFront = () => IsInUse(WindowFamily.InFront(), window, panel);
        model.HasWindow = () => tray.IsMenuOpen || WindowFamily.AnyOpen(window, panel);
        model.ShowsWindow = () => Watching;
        model.LeftWindow = () => tray.IsMenuOpen || panel.IsVisible || model.HasDialog() ? null : window.LeftNow(w => LeftBehind.Look(w, [.. MainModel.Screens().Select(s => s.Area)]));
        model.CanBeLeft = () => window.CanBeLeft;
        model.IsBack = () => WindowFamily.AnyOpen(window, panel) && LeftBehind.Look(WindowFamily.Handle(window), [.. MainModel.Screens().Select(s => s.Area)]) is null;
        window.Activated += (_, _) => model.WasUsed();
        model.WaitsInTaskbar = () => window.IsVisible && window.WindowState == WindowState.Minimized;
        model.HasDialog = () => WindowFamily.AnyOpen(window, panel, butMain: true);
        // The demo has no installation, and asking for it would be an error.
        var known = VelopackLocator.IsCurrentSet ? VelopackLocator.Current.AppUserModelId : null;
        var updates = new UpdateNotice(model, Show, (xml, answer, values) => known is { Length: > 0 } ? Toast.Show(known, xml, answer, values) : null, act => app.Dispatcher.BeginInvoke(act)) { SeesIt = () => window.ShowsUpdate(WindowFamily.InFront()) };
        var backs = new BackNotice(model, row => { ShowFor(Place.Accounts); if (row is not null) window.ShowAccount(row); else window.ShowPage(Place.Accounts); },
            (tag, xml, answer) => known is { Length: > 0 } ? Toast.Show(known, xml, answer, tag: tag) : null, act => app.Dispatcher.BeginInvoke(act));
        app.Exit += (_, _) => { updates.Dispose(); backs.Dispose(); };
        if (known is { Length: > 0 }) Toast.Clear(known);
        // What it is about is on that page. An update is told on every page.
        model.Alert += (title, text) =>
        {
            var about = model.AlertIsAbout;
            if (updates.Offer(title, text, model.Heard(model.Sound.FullPath)) || backs.Offer(title, text, model.Heard(model.Sound.FullPath))) return;
            tray.Tell(title, text, model.Sound.FullPath, () => { ShowFor(about); window.ShowPage(about); }, model.AlertUndetailed, model.AlertWords);
        };
        Every(TimeSpan.FromSeconds(15), () => { model.TellHeld(); return Task.CompletedTask; });
        model.AgentAlerts.Told += (title, text, agents) =>
        {
            if (!model.MayTell(title, text, agents)) return;
            var hidden = model.HideDetails;
            tray.Tell(title, text, model.Settings.AgentSound, async () =>
            {
                // One session has a window of its own to go to. For more, or when it isn't found, there is the list. What was hidden is told there too.
                if (hidden || agents.Count != 1 || !await model.GoToAsync(agents[0])) { ShowFor(Place.Agents); window.ShowAgents(); }
            }, Undetailed.Agent, model.AgentAlerts.Words);
        };
        model.Planned.Ended += (title, text, home) =>
        {
            if (model.MayTellOfWork(title, text, home)) tray.Tell(title, text, model.Settings.AgentSound, () => ShowFor(Place.Agents), Undetailed.Agent);
        };
        model.Crew.Ended += (title, text, home) =>
        {
            if (model.MayTellOfWork(title, text, home)) tray.Tell(title, text, model.Settings.AgentSound, () => { ShowFor(Place.Agents); window.ShowCrew(); }, Undetailed.Agent);
        };
        // Before the list of accounts is there, each task would seem to have lost its own.
        Every(TimeSpan.FromSeconds(15), () => model.ShowsList ? model.Planned.LookAsync() : Task.CompletedTask);
        Every(TimeSpan.FromMinutes(10), model.ShareUsageAsync);
        Every(TimeSpan.FromSeconds(10), model.WatchOwnFiguresAsync);
        _ = model.StartPhonePageAsync();
        Every(() => Pace.Of(model.Settings).Agents, model.AgentAlerts.LookAsync);
        // A look takes longer than seeing that Claude Code changed something, which is worth one at once.
        var signal = new SessionSignal();
        Every(TimeSpan.FromSeconds(1), async () => { if (model.SignalAccounts is { Count: > 0 } all && await Task.Run(() => signal.HasChanged(all))) await model.AgentAlerts.LookAsync(); });
        Every(TimeSpan.FromSeconds(1), model.LookInFrontAsync);
        model.MessageShown += () => { if (!window.ShowsMessages) tray.Tell("OmniGraft", model.Message, words: model.MessageWords); };
        model.UpdateAnswered += () => { if (!Watching) tray.Tell("OmniGraft", model.UpdateStatus, words: model.UpdateWords); };

        foreach (var its in model.Followers)
        {
            its.Told += () => { if (!SeesAccounts || !model.ShowsList) if (model.MayTellOfUpdate(its.App)) tray.Tell("OmniGraft", its.Text, "", ShowAccounts, Undetailed.Account, its.Words); };
            Every(TimeSpan.FromSeconds(5), its.TellLaterAsync);
        }
        // Also while OmniGraft is in front, as the click that it warns of comes in the window of the app.
        model.Cautioned += group => tray.Tell(group.CautionTitle, group.Caution, "", ShowAccounts, Undetailed.Account, () => group.Caution.Length > 0 ? group.Caution : Phrase.Of("The work there has finished."));
        Every(TimeSpan.FromMinutes(1), model.LookForWaitingAsync);

        Every(TimeSpan.FromMinutes(1), model.ClaudeInstaller.LookQuietlyAsync);

        model.ReadyToUpdate += Quit;
        model.Backup.Restart += () => { Program.StartsAgain = model.Scene is null; Quit(); };

        Every(TimeSpan.FromMinutes(1), () => model.RefreshDueAsync());
        TellOfRefresh(model, window, text => tray.Tell("OmniGraft", text, "", ShowAccounts));
        Every(TimeSpan.FromMinutes(1), model.WatchBudgetAsync);
        Every(TimeSpan.FromMinutes(1), model.WatchWorthAsync);
        Every(TimeSpan.FromMinutes(1), LookForFaults);
        Every(TimeSpan.FromMinutes(1), model.OldChats.LookAsync);
        Every(TimeSpan.FromMinutes(1), model.Backup.DailyAsync);
        Every(TimeSpan.FromMinutes(1), model.Sync.LookAsync);
        Every(TimeSpan.FromMinutes(1), () => model.CheckForUpdateAsync());
        Every(TimeSpan.FromMinutes(1), model.InstallQuietlyAsync);
        Every(TimeSpan.FromMinutes(1), () => { model.RemindOfUpdate(); return Task.CompletedTask; });
        Every(() => Pace.Of(model.Settings).List, () => Watching || panel.IsVisible ? model.PollAsync() : Task.CompletedTask);
        // Countdowns and "runs out about" move on by themselves. So does the taskbar's colour.
        Every(TimeSpan.FromMinutes(1), () => { model.ShowUsage(); return Task.CompletedTask; });
        Every(TimeSpan.FromSeconds(15), () => model.Awake.LookAsync());
        // An icon must not outlive its account while nobody looks at the list.
        Every(() => Pace.Of(model.Settings).HiddenList, () => !Watching && accounts.Any ? model.PollAsync() : Task.CompletedTask);
        Every(TimeSpan.FromMinutes(1), () => Watching ? Task.CompletedTask : model.NoticeOpenAsync());
        // A window that appears while nobody looks at the list still needs its own taskbar button.
        var soon = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        soon.Tick += async (_, _) => { soon.Stop(); await model.PollAsync(); };
        var watcher = new Taskbar.Watcher(soon.Start);
        app.Exit += (_, _) => watcher.Dispose();
        var rest = new Rest(() => window.IsVisible && window.WindowState != WindowState.Minimized, () => !tray.IsMenuOpen && !WindowFamily.AnyOpen(window, panel), () => model.Dictation.Stage != DictationStage.Idle);
        void Used() { if (Watching) model.WasUsed(); model.LookWhyItWaits(); }
        window.IsVisibleChanged += async (_, _) => { Used(); await LookAsync(); };
        window.StateChanged += async (_, _) => { Used(); await LookAsync(); };
        rest.Follow(window, panel);
        window.Accounts.IsVisibleChanged += async (_, _) => { if (model.ShowsList) await LookForFaults(); };
        panel.IsVisibleChanged += async (_, _) => { model.WasUsed(); if (panel.IsVisible && model.ShowsList) await model.WindowShownAsync(); };

        if (shown is not null)
            ThreadPool.RegisterWaitForSingleObject(shown, (_, _) => app.Dispatcher.BeginInvoke(() => ShowWhenAsked(answered)), null, Timeout.Infinite, executeOnlyOnce: false);
        if (WindowKeeper.ShowsAtStart(background, model.Settings, noWindow)) Show();
        else if (behind) _ = keeper.ShowBehind(left ?? new());
        else if (minimized || !model.ShowsTrayIcon) keeper.StandBy(asItWas: minimized);
        Every(TimeSpan.FromMinutes(1), () => { keeper.LookForIcon(); return Task.CompletedTask; });
        MiniWindow.Follow(model, () => quitting, row =>
        {
            Show();
            if (row is null) { window.GoTo(Place.Accounts); return; }
            window.ShowAccount(row);
            window.Accounts.Pane.TakeKeyboard();
        }, () => { Show(); window.ShowMiniSettings(); });
        WidgetWindow.Follow(model, () => quitting, row =>
        {
            Show();
            if (row is null) window.GoTo(Place.Accounts); else window.ShowAccount(row);
        }, () => { Show(); window.ShowMiniSettings(); if (WindowFamily.CanBeUsed(WindowFamily.Handle(window))) new WidgetsDialog(model) { Owner = window }.ShowDialog(); });
        // After an update of its own it has no window either, but then Windows went on.
        model.Reopening.Begin(byWindows: background && !noWindow);
        loaded = model.LoadAsync();
        _ = Start(noWindow, minimized);
        if (began is not null) _ = TellAsync(began);
        if (pipe is not null)
        {
            var links = new LinkPipe(pipe, l => app.Dispatcher.BeginInvoke(() => OpenAsync(l)), s => app.Dispatcher.BeginInvoke(() => OfferAsync(s)));
            app.Exit += (_, _) => { links.Dispose(); model.Asks.Dispose(); };
            model.ListenToCommand(AccountStore.DefaultRoot, act => app.Dispatcher.InvokeAsync(act).Task.Unwrap());
            model.Asks.Changed += ShowQuestion;
            DictationBar.Follow(model.Dictation);
            model.Dictation.Stays = () => Pace.Of(model.Settings).SpeechStays;
            model.Dictation.Past = new PastDictations(AccountStore.DefaultRoot);
            _ = model.Dictation.TrimPastAsync();
            var hourly = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
            hourly.Tick += (_, _) => _ = model.Dictation.TrimPastAsync();
            hourly.Start();
            model.Dictation.Start(new DictationDesk(), new Microphone(new WaveCalls()), new Recogniser(), new SpeechModels(Path.Combine(AccountStore.DefaultRoot, "speech")));
            app.Exit += (_, _) => model.Dictation.Dispose();
            var instance = HookFile.InstanceOf(AccountStore.DefaultRoot);
            (asksAt, saysAt) = (HookCall.PipeName(instance), HookListen.PipeName(instance));
            model.OfferLinks();
        }
        if (link is not null) _ = OpenAsync(link);
        if (serviceLink is not null && ServiceShare.FromLink(serviceLink) is { } offered) _ = OfferAsync(offered);
    }

    /// One window for each question, and one question at a time.
    private void ShowQuestion()
    {
        var current = model.Asks.Current;
        if (question is not null && question.DataContext == current) { question.SayOthers(model.Asks.Others); return; }
        // Until the next one, it says what came of the answer, and closes by itself.
        if (current is null && question is { IsLeaving: true } && !quitting) { question.SayOthers(0); return; }
        var old = question;
        question = null;
        old?.Close();
        if (current is null || quitting) return;
        question = new(current, model.Asks.Others);
        question.Show();
        model.PlayForQuestion(current);
    }

    private bool Watching => window.IsVisible && window.WindowState != WindowState.Minimized;

    /// Some news stands only on that page.
    private bool SeesAccounts => window.ShowsAccounts;

    /// Only when the answer stands nowhere on screen, neither on the page nor in the panel.
    internal static void TellOfRefresh(MainModel model, MainWindow window, Action<string> tell) => model.RefreshAnswered += () => { if (!window.ShowsAccounts && !model.PanelIsOpen) tell(model.RefreshState); };

    private void ShowAccounts() { Show(); window.GoTo(Place.Accounts); }

    private async Task Start(bool noWindow, bool minimized)
    {
        await loaded;
        model.SayIfUpdateFailed(noWindow, minimized);
        _ = model.TellOfCommandAsync();
        if (asksAt is not null) _ = model.Asks.StartAsync(asksAt, saysAt);
        model.StayAwake();
        await Task.WhenAll(model.PollAsync(), Watching ? model.WindowShownAsync() : Task.CompletedTask, LookForFaults(), model.RefreshDueAsync(), model.CheckForUpdateAsync(), model.Sync.LookAsync());
        await model.ReopenAsync();
        model.Scene?.Then?.Invoke(model);
    }

    private async Task LookAsync()
    {
        // Until the list is there, Start does this.
        if (Watching && model.ShowsList) await Task.WhenAll(model.PollAsync(), model.WindowShownAsync(), LookForFaults());
    }

    /// Only for someone who sees the answer.
    private Task LookForFaults() => SeesAccounts ? model.Faults.LookAsync() : Task.CompletedTask;

    private static void Every(TimeSpan time, Func<Task> action) => Every(() => time, action);
    /// With a time that can change by a choice.
    private static void Every(Func<TimeSpan> time, Func<Task> action)
    {
        var timer = new DispatcherTimer { Interval = time() };
        timer.Tick += async (_, _) => { if (timer.Interval != time()) timer.Interval = time(); await action(); };
        timer.Start();
    }

    private void Show() { window.LeadHere(); keeper.Show(); }
    /// A page in a window of its own needs no other one.
    private void ShowFor(Place page) { if (!window.IsOut(page)) Show(); }

    private async Task TellAsync(StartResult began)
    {
        model.Backup.Tell(began);
        Show();
        // Until the accounts are there, the window has no page to go to.
        await loaded;
        if (quitting) return;
        window.ShowBackup(began);
        await Task.Delay(500);
        // Windows can still leave another program in front. Then it is said once more when the person comes here.
        if (!window.IsActive) window.Activated += Again;
        void Again(object? sender, EventArgs e)
        {
            window.Activated -= Again;
            if (!quitting) window.ShowBackup(began);
        }
    }

    /// No answer while it is ending, so that the one that asks takes over.
    private void ShowWhenAsked(EventWaitHandle? answered)
    {
        if (quitting) return;
        Show();
        answered?.Set();
    }

    /// A page can open such a link again and again, but only one of its questions is there at a time.
    private async Task OfferAsync(ApiService its)
    {
        await loaded;
        if (quitting) return;
        ShowFor(Place.Settings);
        window.OfferService(its);
    }

    private async Task OpenAsync(ChatLink link)
    {
        // Which accounts there are has to be known first.
        await loaded;
        if (quitting) return;
        ShowFor(Place.Conversations);
        await window.OpenLinkAsync(link);
    }

    private bool ends;

    /// For whoever chooses it. A restart that something else needs was agreed to before.
    /// Windows and WPF tell of a move also when something under a still mouse changes, such as a limit.
    private bool IsUse(System.Windows.Input.InputEventArgs input)
    {
        if (input is System.Windows.Input.KeyEventArgs or System.Windows.Input.MouseButtonEventArgs or System.Windows.Input.MouseWheelEventArgs) return true;
        var at = System.Windows.Forms.Cursor.Position;
        if (at == mouse) return false;
        mouse = at;
        return true;
    }
    private System.Drawing.Point mouse = System.Windows.Forms.Cursor.Position;

    /// A question can't be seen while it is locked, so the window to unlock it comes first.
    private void QuitIfAgreed()
    {
        if (model.Lock.IsLocked && (model.AsksToEndPages || model.Live.IsAtWork)) { Show(); return; }
        if (!ends && model.MayEndChats(Phrase.Of("Quit OmniGraft?")) && model.MayEndPages(Phrase.Of("Quit OmniGraft?"))) Quit();
    }

    private async void Quit()
    {
        if (ends) return;
        ends = true;
        // Nothing in a demo has to be finished.
        if (model.Scene is null) await model.QuitWhenDoneAsync();
        model.LookWhoIsBack();
        quitting = true;
        model.OwnTerminals.IsEnding = true;
        if (Program.StartsAgain) Program.StartAgain();
        app.Shutdown();
    }
}
