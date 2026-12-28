using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OmniGraft.Core;
using Velopack;
using Velopack.Locators;
using Forms = System.Windows.Forms;

namespace OmniGraft.App;

internal static class Program
{
    [DllImport("user32.dll")] internal static extern bool AllowSetForegroundWindow(int process);

    [STAThread]
    public static int Main(string[] args)
    {
        if (Options.IsLinkMisused(args))
        {
            Languages.StartFrom(AccountStore.DefaultRoot);
            return Fail(Phrase.Of("This link can’t be opened."), false);
        }
        // Setup starts the app with its own options, which end the process here.
        if (!args.Contains("--demo"))
            VelopackApp.Build().OnAfterInstallFastCallback(_ => SetUpShorts())
                // The new version is asked just before the updater turns to the shortcuts.
                .OnAfterUpdateFastCallback(_ => Shortcuts.Shield(Environment.ProcessPath!))
                .OnBeforeUninstallFastCallback(_ => { Shortcuts.Unshield(Environment.ProcessPath!); RemoveHooks(); RemoveShorts(); ForgetStartup(); LinkType.Remove(Environment.ProcessPath!); Shortcuts.ClearStartMenu(Environment.ProcessPath!); }).SetAutoApplyOnStartup(false).Run(); // Only when asked.

        // Before anything makes a text. The demo knows nothing of the settings, and takes its language from the options.
        if (!args.Contains("--demo")) Languages.StartFrom(AccountStore.DefaultRoot);

        Options options;
        try
        {
            options = Options.Parse(args);
            if (options.Language is { } language) Languages.Try(language);
        }
        catch (GraftException e) { return Fail(e.Message, args.Contains("--screenshot")); }

        // A picture's file name counts from where the command was typed.
        if (!options.Demo) Launcher.LeaveFolder();

        if (options.Open is { } open)
        {
            // Only the running app knows which number stands for which account, so nothing here has a name or a number then.
            var hides = Settings.Load(AccountStore.DefaultRoot).HideNames;
            try
            {
                var account = ForShortcut(new AccountStore(AccountStore.DefaultRoot), open.Provider, open.Name);
                if (SameChats.Question(account, new AccountStore(AccountStore.DefaultRoot).All()) is { } question && !Confirms(hides ? SharesChats : question)) return 0;
                if (!AppParts.HasDesktop(account.Provider)) { LiveBackend.OpenInTerminal(new(AccountStore.DefaultRoot), account); return 0; }
                Launcher.Open(account);
                Taskbar.DressWhenShown(account, Environment.ProcessPath!, AccountStore.DefaultRoot, TimeSpan.FromSeconds(30));
                return 0;
            }
            catch (Exception e)
            {
                return Fail(WhyNotOpened(e, open.Provider, open.Name, hides), false);
            }
        }
        if (options.Demo) return Run(options, Screenshot.DemoOf(options), null, null);

        Mutex only;
        EventWaitHandle shown, answered;
        try
        {
            var name = InstanceName(AccountStore.DefaultRoot);
            only = new Mutex(false, name);
            shown = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Show");
            answered = new EventWaitHandle(false, EventResetMode.ManualReset, name + ".Shown");
        }
        catch (UnauthorizedAccessException)
        {
            return Fail(RunsAsAdministrator(Settings.Load(AccountStore.DefaultRoot).HideTrayIcon), false);
        }
        using (only)
        using (answered)
        using (shown) return RunOnce(options, only, shown, answered);
    }

    internal static string RunsAsAdministrator(bool hidesIcon) =>
        Phrase.Of(hidesIcon ? "OmniGraft is already running as administrator. Quit it in its settings, under Windows and updates, then open it again."
            : "OmniGraft is already running as administrator. Quit it from its icon by the clock, then open it again.");

    internal static string InstanceName(string root) => RunningApp.NameOf(root);

    internal static string WhyNotOpened(Exception e, Provider app, string name, bool hides) =>
        hides ? Phrase.Of($"The {Providers.Label(app)} account of this shortcut couldn’t be opened. Open OmniGraft and show names again to see more, then try once more.")
            : Problem.Describe(e, Phrase.Of($"The {Providers.Label(app)} account “{name}” couldn’t be opened."));

    /// A shortcut keeps the name an account had when it was made.
    internal static Account ForShortcut(AccountStore store, Provider provider, string name) =>
        store.All().FirstOrDefault(a => a.Provider == provider && a.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? throw new GraftException(Phrase.Of($"There is no {Providers.Label(provider)} account called “{name}” any more. It was renamed or removed.") + " "
            + Phrase.Of("Delete this shortcut, then open OmniGraft and create a new one for the account you want."));

    private static int RunOnce(Options options, Mutex only, EventWaitHandle shown, EventWaitHandle answered)
    {
        if (!StartTurn.TryTake(only, TimeSpan.Zero))
        {
            // Windows only lets the first copy come forward if this one, which the person started, allows it.
            const int anyProcess = -1;
            AllowSetForegroundWindow(anyProcess);
            if (options.Link is { } link)
            {
                var isMine = StartTurn.HandOverOrTake(only, () => LinkPipe.Send(PipeName, link, TimeSpan.FromSeconds(1)), StartTurn.Patience);
                if (isMine is null) return Fail(Phrase.Of("OmniGraft didn’t answer. Try the link again in a moment."), false);
                if (isMine == false) return 0;
            }
            // One that Windows starts needs no window of the first.
            else if (!(options.Background ? StartTurn.TryTake(only, StartTurn.Patience) : StartTurn.AskOrTake(only, shown, answered, StartTurn.Patience))) return 0;
        }
        try
        {
            // Opened while an update is installed that comes back without a window: the updater would end this one, and nothing would show.
            var returns = ComesBack.Of(AccountStore.DefaultRoot);
            if (!options.Background && returns.Ask(ComesBack.UpdaterRuns)) return 0;
            // Only the start that the updater makes right after it was noted may use it.
            var note = LeftNote.Of(AccountStore.DefaultRoot);
            if (options.Behind) options = options with { Left = note.Take() }; else note.Drop();
            if (returns.Take()) options = options with { Background = false, NoWindow = false, Minimized = false, Behind = false };
            // Before anything reads the settings or the accounts.
            var began = new Backups(new AccountStore(AccountStore.DefaultRoot)).Start();
            // A restore or a reset can have brought another one.
            if (began is not null) Languages.StartFrom(AccountStore.DefaultRoot);
            var backend = new LiveBackend();
            _ = Task.Run(backend.KeepShortsAsync);
            Shortcuts.Unshield(Environment.ProcessPath!);
            // Before any window. Installing by hand over it gives the accounts' shortcuts OmniGraft's own ID, and if its window
            // appears then, Windows puts it under the button of an account that is open. It needs a moment to notice.
            if (backend.RepairShortcuts())
            {
                Thread.Sleep(1000);
                // The windows of open accounts can have come under one button meanwhile. Once more later, as a busy PC notices the shortcuts late.
                _ = Task.Run(async () => { backend.SortButtons(); await Task.Delay(5000); backend.SortButtons(); ButtonsSorted?.Invoke(); });
            }
            return Run(options, backend, shown, PipeName, answered, began);
        }
        finally
        {
            only.ReleaseMutex();
            // It gave up when this one took long to end.
            if (StartsAgain && next is not { HasExited: false }) StartAgain();
        }
    }

    /// The buttons of open accounts were made anew, without the dots that they had.
    internal static event Action? ButtonsSorted;

    /// Set before it quits, to come back as a new one.
    internal static bool StartsAgain { get; set; }

    private static System.Diagnostics.Process? next;

    /// While this one is still in front, as only then Windows lets the new one come forward. It waits for its turn, and nothing answers it here any more.
    internal static void StartAgain()
    {
        try { if ((next = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false })) is { } its) AllowSetForegroundWindow(its.Id); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { StartsAgain = false; Fail(Phrase.Of("OmniGraft couldn’t open itself again. Open it from the Start menu to finish."), false); }
    }

    private static string PipeName => InstanceName(AccountStore.DefaultRoot)[@"Local\".Length..] + ".Link";

    /// First of all, because Claude Code and Codex would go on calling a program that is gone. What couldn't be changed is written down for the person.
    private static void RemoveHooks()
    {
        try
        {
            using var ends = HookListen.EndAll(new LiveBackend().HookProgram);
            var left = new LiveBackend().RemoveHooks();
            if (left.Count > 0) File.WriteAllLines(Path.Combine(AccountStore.DefaultRoot, "hooks left behind.txt"),
                ["OmniGraft couldn't take its entry out of these files of Claude Code and Codex. Open each, and delete the parts about PermissionRequest and SessionStart that name omnigraft.exe.", .. left.Select(l => $"{l.File}: {l.Problem}")]);
        }
        // The rest still has to be tidied up.
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }

    private static void RemoveShorts()
    {
        try { new LiveBackend().RemoveShorts(); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        // It can have been installed before there was an OMNIGRAFT_HOME.
        try { ShortCommands.RemoveFromUsualFolder(new LiveBackend().HookProgram); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        try { TabProfiles.UninstallFromUsualFolder(); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }

    /// Only after installing. An update never does this, and nobody has to have the command: Settings add it as well.
    private static void SetUpShorts()
    {
        try { new LiveBackend().SetUpShorts(); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }

    private static void ForgetStartup()
    {
        var backend = new LiveBackend();
        if (backend.StartsWithWindows) backend.StartsWithWindows = false;
    }

    private static bool Confirms(string question) => QuestionBox.Asks(null, $"{HiddenNames.Said(question, SharesChats)}\n\n{Phrase.Of("Open it anyway?")}");
    /// The same question without a name.
    internal static string SharesChats => Phrase.Of("The Claude app of another account is open and lists conversations that this one lists too. Don’t continue the same conversation in both: parts of it can be lost.");

    private static int Fail(string message, bool quietly)
    {
        if (quietly) Console.Error.WriteLine(message);
        else QuestionBox.Tell(null, message);
        return 1;
    }

    private static int Run(Options options, IBackend backend, EventWaitHandle? shown, string? pipe, EventWaitHandle? answered = null, StartResult? began = null)
    {
        // Or a picture made while the PC is locked would be empty.
        if (options.Screenshot is not null) AppContext.SetSwitch("Switch.System.Windows.Media.ShouldRenderEvenWhenNoDisplayDevicesAreAvailable", true);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Messages.Listen();
        // Gives the tray menu its arrow keys and Enter, which WPF would otherwise swallow.
        Forms.Integration.WindowsFormsHost.EnableWindowsFormsInterop();
        Forms.Application.EnableVisualStyles();
        if (options.TextScale is { } scale) TextSize.Scale = scale;

        var model = new MainModel(backend) { ConfirmOpen = Confirms, AgreesTo = question => QuestionBox.Asks(null, question) };
        HiddenNames.Follow(model);
        model.TakeLook();
        // A picture has the size it was asked for.
        if (options.TextScale is null) TextSize.Zoom = model.Zoom / 100.0;
        if (!model.UsesGraphicsCard) WindowDrawing.Use(card: false);
        void DressApp()
        {
            Schemes.Dress(app, model, model.Theme switch { Theme.Light => ThemeMode.Light, Theme.Dark => ThemeMode.Dark, _ => ThemeMode.System });
        }
        void Dress()
        {
            DressApp();
            Forms.Application.SetColorMode(model.Theme switch
            {
                Theme.Light => Forms.SystemColorMode.Classic, Theme.Dark => Forms.SystemColorMode.Dark, _ => Forms.SystemColorMode.System,
            });
        }
        if (options.Theme is { } theme) model.Theme = theme == "light" ? Theme.Light : Theme.Dark;
        Dress();
        model.ThemeChanged += Dress;
        // Windows can change between light, dark and high contrast while OmniGraft runs. WPF takes that over a moment later.
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) => app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => { DressApp(); TextSize.LookAgain(); });
        // The battery saver and Remote Desktop turn off what shines through.
        void DressSoon() => app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => { if (WindowPaint.WhyNot() != model.TransparencyOff) DressApp(); });
        WindowPaint.HearSaver(DressSoon);
        Microsoft.Win32.SystemEvents.SessionSwitch += (_, _) => DressSoon();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, model.LookAtScreens);
        if (options.Screenshot is { } picture)
        {
            app.DispatcherUnhandledException += (_, e) =>
            {
                Console.Error.WriteLine(e.Exception);
                e.Handled = true;
                app.Shutdown(1);
            };
            app.Dispatcher.BeginInvoke(async () =>
            {
                await Screenshot.Take(model, Path.GetFullPath(picture), options.View, options.Size);
                app.Shutdown();
            });
            return app.Run();
        }
        // Not in the Startup event: on a busy PC, Windows can deliver what the Application queued while the
        // look is set above. Startup is then over before anybody listens, and no window ever appears.
        if (!options.Demo)
        {
            Problem.Failed = e => model.Log(new(LogEvent.Problem, Error: e));
            // What counts is what is chosen here, also before it is saved.
            Internet.Choice = () => model.Settings.Internet;
            model.Log(new(LogEvent.Started));
            // The last words of a program that ends by itself, and what a task fails with that nobody waits for.
            AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception its) model.Log(new(LogEvent.Crash, Error: its)); model.EndLog(); };
            TaskScheduler.UnobservedTaskException += (_, e) => model.Log(new(LogEvent.Crash, Error: e.Exception.InnerException));
            app.Exit += (_, _) => model.EndLog();
        }
        app.Dispatcher.BeginInvoke(() => new Session(app, model, options.Background, options.NoWindow, shown, pipe, options.Link, answered, began, options.Minimized, options.Behind, options.Left));
        return app.Run();
    }
}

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

    public Session(Application app, MainModel model, bool background, bool noWindow, EventWaitHandle? shown, string? pipe, ChatLink? link, EventWaitHandle? answered, StartResult? began = null, bool minimized = false, bool behind = false, LeftWindow? left = null)
    {
        (this.app, this.model) = (app, model);
        window = new MainWindow(model) { Quit = QuitIfAgreed, ComeForward = Show };
        if (model.Scene is not null) DemoProcess.WhenAsked(() => app.Dispatcher.BeginInvoke(Quit));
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
        app.Exit += (_, _) => { model.Quit(); model.AgentAlerts.Close(); tray.Dispose(); accounts.Dispose(); model.CloseDemo(); };
        app.SessionEnding += (_, _) => { quitting = true; keeper.Remember(); model.ClaudeUpdates.Stop(); SignOut.Wait(window, model.Backup); };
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
        model.PlaySound = sound => _ = Sounds.Windows.Play(sound);
        model.StopSound = () => _ = Sounds.Windows.Stop();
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
            if (updates.Offer(title, text, model.Heard(model.LimitSoundPath)) || backs.Offer(title, text, model.Heard(model.LimitSoundPath))) return;
            tray.Tell(title, text, model.LimitSoundPath, () => { ShowFor(about); window.ShowPage(about); }, model.AlertUndetailed, model.AlertWords);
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
        Every(() => Pace.Of(model.Settings).Agents, model.AgentAlerts.LookAsync);
        // A look takes longer than seeing that Claude Code changed something, which is worth one at once.
        var signal = new SessionSignal();
        Every(TimeSpan.FromSeconds(1), async () => { if (model.SignalAccounts is { Count: > 0 } all && await Task.Run(() => signal.HasChanged(all))) await model.AgentAlerts.LookAsync(); });
        model.MessageShown += () => { if (!window.ShowsMessages) tray.Tell("OmniGraft", model.Message, words: model.MessageWords); };
        model.UpdateAnswered += () => { if (!Watching) tray.Tell("OmniGraft", model.UpdateStatus, words: model.UpdateWords); };

        model.ClaudeUpdates.Told += () => { if (!SeesAccounts || !model.ShowsList) if (model.MayTellOfClaudeUpdate()) tray.Tell("OmniGraft", model.ClaudeUpdates.Text, "", ShowAccounts, Undetailed.Account, model.ClaudeUpdates.Words); };

        Every(TimeSpan.FromSeconds(5), model.ClaudeUpdates.OpenWaitingAsync);

        model.ReadyToUpdate += Quit;
        model.Backup.Restart += () => { Program.StartsAgain = model.Scene is null; Quit(); };

        Every(TimeSpan.FromMinutes(1), () => model.RefreshDueAsync());
        TellOfRefresh(model, window, text => tray.Tell("OmniGraft", text, "", ShowAccounts));
        Every(TimeSpan.FromMinutes(1), model.WatchBudgetAsync);
        Every(TimeSpan.FromMinutes(1), model.WatchWorthAsync);
        Every(TimeSpan.FromMinutes(1), LookForFaults);
        Every(TimeSpan.FromMinutes(1), model.KeepOldChatsAsync);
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
        Every(TimeSpan.FromMinutes(1), () => Watching ? Task.CompletedTask : model.NoticeClaudeAsync());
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
        loaded = model.LoadAsync();
        _ = Start(noWindow, minimized);
        if (began is not null) _ = TellAsync(began);
        if (pipe is not null)
        {
            var links = new LinkPipe(pipe, l => app.Dispatcher.BeginInvoke(() => OpenAsync(l)));
            app.Exit += (_, _) => { links.Dispose(); model.Asks.Dispose(); };
            model.ListenToCommand(AccountStore.DefaultRoot, act => app.Dispatcher.InvokeAsync(act).Task.Unwrap());
            model.Asks.Changed += ShowQuestion;
            DictationBar.Follow(model.Dictation);
            model.Dictation.Stays = () => Pace.Of(model.Settings).SpeechStays;
            model.Dictation.Start(new DictationDesk(), new Microphone(new WaveCalls()), new Recogniser(), new SpeechModels(Path.Combine(AccountStore.DefaultRoot, "speech")));
            app.Exit += (_, _) => model.Dictation.Dispose();
            var instance = HookFile.InstanceOf(AccountStore.DefaultRoot);
            (asksAt, saysAt) = (HookCall.PipeName(instance), HookListen.PipeName(instance));
            model.OfferLinks();
        }
        if (link is not null) _ = OpenAsync(link);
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
    private void QuitIfAgreed() { if (!ends && model.MayEndPages(Phrase.Of("Quit OmniGraft?"))) Quit(); }

    private async void Quit()
    {
        if (ends) return;
        ends = true;
        // Nothing in a demo has to be finished.
        if (model.Scene is null) await model.QuitWhenDoneAsync();
        model.LookWhoIsBack();
        quitting = true;
        if (Program.StartsAgain) Program.StartAgain();
        app.Shutdown();
    }
}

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
        var backend = new DemoBackend { HasNewer = view == "kimi-page" || more.Contains("newer"), HasKimiApp = more.Contains("kimi-app"), BackupOffer = view == "backup-done" ? new(NextKind.Restore, DateTimeOffset.Now.AddMinutes(-1)) : null, EraseIsBlocked = view == "backup-blocked", HasLostFiles = more.Contains("lost"), IsUnread = view == "settings-unread", HasMarks = more.Contains("marks"), Most = more.Select(m => int.TryParse(m, out var most) ? most : 0).Append(0).Max(), HasMany = view?.StartsWith("many") == true || more.Contains("many"), HasUsedUp = more.Contains("used-up"), HasCut = view == "tokens-look-change", HasEarlyReset = view == "tokens-look-early", IsUnpaid = more.Contains("unpaid"), IsNotAllowed = more.Contains("not-allowed"), Downloads = more.Any(m => m.StartsWith("update-waits")), IsUpdated = view is "claude-update" or "claude-closed", HasFaults = view == "faults", ProxyRefuses = view == "internet-failed", StartLevel = view == "start-options-newer" ? "strictest" : "", ShortView = view?.StartsWith("short") == true ? view : view switch { "tab-missing" => "short-path", "tab-other" => "short-other", _ => "" }, StartIsBlocked = view == "start-blocked", IsTerminalGone = view?.EndsWith("terminal-gone") == true, MeasuringFails = view == "storage-failed", Measures = view is not ("storage-measuring" or "storage-stopped"), HasBrokenTags = view == "details-broken", NewVersion = more.Any(m => m.StartsWith("update")) ? "9.0.0" : null, IsInSpacedFolder = view is "status-line-space" or "status-line-end" or "status-line-agy", Health = view ?? "" };
        if (view == "claude-closed") foreach (var account in backend.Accounts().Where(a => a is { Provider: Provider.Claude, IsDefault: false })) backend.Quit(account);
        if (view == "claude-hidden") return Backend("claude-closed");
        backend.HasNotices = view is not ("past-empty" or "past-off");
        backend.HasNothingLeft = view == "left-empty";
        backend.HasNoneStopped = view == "stopped-empty";
        backend.HasOnlyOldNotices = view == "past-left";
        if (more.Contains("off")) backend.EraseTokens();
        return backend;
    }

    internal static void ShowUpdate(MainModel model, string? view)
    {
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
        if (view is "many-tag") model.Tag = "Berlin";
        if (view is "many-sorted") model.Sort = SortBy.LeastLeft;
        Window window = view switch { "panel" => new TrayPanel(model, () => { }), "account" or "account-terminal-gone" or "kimi-page" => Shown(new(model), Place.Accounts), "settings" or "settings-unread" => Shown(new(model), Place.Settings), "settings-search" => Searched(new(model), "sound"), "settings-nothing" => Searched(new(model), "printer"), "settings-found" => Searched(new(model), "dark", go: true), "window-settings" => ShownAt(new(model), p => p.WindowsAndUpdates), "window-no-icon" or "internet" or "internet-offline" or "internet-tested" or "internet-failed" or "internet-ways" or "internet-wrong" or "words-no-icon" or "name-no-icon" or "help-offline" or "dictation-offer" => RunsExample.At(model, view), "proxy" or "proxy-saved" or "proxy-lost" or "proxy-wrong" => RunsExample.Proxy(model, view), "start-offer" or "start-offered" => RunsExample.Offer(model), "sync" or "sync-start" or "sync-setup" or "sync-damaged" or "sync-on" or "sync-off" or "sync-back" => await SyncExample.At(model, view), "start-blocked" => ShownAt(new(Starting(model)), p => p.WindowsAndUpdates), "help" => ShownAt(new(model), p => p.Help), "health" or "health-fine" or "health-offline" or "health-running" or "health-stopped" or "health-step" => await CheckedAsync(ShownAt(new(model), p => p.Help), model, view), "report" or "report-issue" or "report-log" => await Reported(new(model), view), "licence" => LegalWindow.Licence(), "credits" => LegalWindow.Credits(), "own-files" => new CachesDialog(CachesDialog.Own, StorageModel.OwnLines(DemoBackend.OwnFiles)), "window-key-taken" => KeyTaken(new(model), model), "palette" or "palette-typed" or "palette-account" or "palette-names" or "palette-nothing" => Asked(new MainWindow(model), view), "keys" => more.Contains("rings") ? EdgeWindow.ExampleKeys(model) : new KeysDialog(model), "keys-choosing" or "keys-taken" or "keys-original" => ChoosingKey(new(model), view, model), "agent-settings" => new PageWindow(SettingsPage.AtAgents(model)), "alert-settings" => ShownAt(new(model), p => p.Notifications), "terminal-settings" or "terminal-gone" or "tab-missing" or "tab-other" or "tab-found" => ShownAt(new(model), p => p.WindowsAndUpdates), "terminal-folder" => new TerminalFolderDialog(null, model, model.Rows.First(r => r.OpensApart)), "short" or "short-path" or "short-none" or "short-problem" or "short-other" or "short-missing" => new ShortDialog(null, model, model.Rows.First(r => r.OpensApart)), "start-options" or "start-options-newer" => new StartDialog(null, model, model.Rows.First(r => r.OpensApart)),
            "start-options-warning" or "start-options-wrong" or "start-options-pasted" => Typed(new(null, model, model.Rows.First(r => r.OpensApart)), view), "alert-levels" => new LevelsDialog(model), "alert-command" => new CommandDialog(model),
            "how-to" or "how-to-open" or "how-to-demo" => ShownAt(new(model), p => p.HowTo), "info" or "limit-settings" => ShownAt(new(model), p => p.Limits), "usage-settings" => ShownAt(new(model), p => p.Look), "tray-settings" => ShownAt(new(Several(model)), p => p.Look), "tray-menu" or "tray-menu-own" => new TrayMenuDialog(view == "tray-menu" ? model : OwnMenu(model)), "tray-accounts" => new TrayAccountsDialog(Several(model)), "storage" or "storage-end" or "storage-measuring" or "storage-stopped" or "storage-failed" or "storage-result" or "storage-own" or "many-storage" => ShownAt(new(model), p => p.Storage), "caches" => new CachesDialog(CachesDialog.Caches, DemoBackend.CacheLines(model.Rows.Select(r => r.Account))), "sound-settings" => ShownAt(new(Held(model)), p => p.Notifications), "mini" => new MiniWindow(model), "backup" or "backup-end" or "backup-done" or "backup-blocked" => ShownAt(new(await BackupShown(model, view)), p => p.BackupAndReset), "backup-restore" => await Restoring(model, more.Contains("kept")), "backup-undo" => new RestoreDialog(model.Backup, (await model.Backup.LookAtUndoAsync())!, false), "backup-reset" => new RestoreDialog(model.Backup, await model.Backup.LookAtResetAsync()), "backup-erase" => new EraseDialog((await model.Backup.LookAtEraseAsync())!), "edge" => EdgeWindow.Example(model, more), "mini-limits" => new MiniLimitsDialog(model),
            "dictation-settings" => new PageWindow(SettingsPage.AtDictation(model)), "dictation-setup" => Setup(model), "dictation-key-used" => KeyUsed(model), "dictation" => new DictationBar(model.Dictation.Example("")), "dictation-late" => new DictationBar(model.Dictation.ExampleLate()), "dictation-words" => new DictationBar(model.Dictation.Example("Please send me the notes from this morning’s meeting before lunch.")),
            "several-details" => new SeveralDialog(null, model, [.. model.Rows.Where(r => r.IsExtra)]), "many-details" => new DetailsDialog(null, model, model.Rows.First(r => r.Account.Tags.Count > 4)), "details" or "details-broken" => new DetailsDialog(null, model, model.Rows.First(r => r.Account.Note?.Length > 0)), "browser" => new BrowserDialog(null, model, model.Rows.First(r => r.OpensApart)), "remove" => new RemoveDialog(null, model, model.Rows.First(r => r.Account.Imported)),
            "tokens" or "tokens-plans" or "tokens-limits" or "tokens-resets" or "tokens-look" or "tokens-look-chats" or "tokens-look-none" or "tokens-look-change" or "tokens-look-early" or "tokens-activity" => TokensPage.At(view, Shown(new(model), Place.Usage)), "prices" => new PricesDialog(await Counted(model.Tokens())), "folders" => new PlacesDialog(await Counted(model.Tokens())), "signins" => new SignInsDialog(model), "own-folder" => FolderDialog.Example(model, "", null), "own-folder-found" => FolderDialog.Example(model, "client", @"D:\Work\kimi for a client"), "browser-signin" or "code-signin" or "claude-signin" or "kimi-signin" or "grok-signin" => await Asked(model, view), "export-accounts" => new ExportAccountsDialog(model) { WithLogins = { IsChecked = true } }, "import-accounts" => await Looked(new ImportAccountsDialog(model)), "picture" => new SharePictureDialog(await Counted(model.Tokens())), "add-kimi" => NameDialog.AddTo(Provider.Kimi, model), "news" => new NewsWindow(model), "limits" => new LimitsDialog(model), "subscriptions" => Shown(new(model), Place.Subscriptions), "commands" => new CommandsDialog(model), "chats" => Shown(new(model), Place.Conversations), "chat" => new ChatWindow(DemoChat(more.Contains("newer"))), "hand-over" or "hand-over-end" => HandOverDialog.At(view, await Read(DemoChat(false))), "helpers" => new HelpersWindow(DemoHelpers()), "files" or "files-many" or "files-other" or "files-odd" => new MadeFilesWindow(DemoMade(view)), "secrets" or "secrets-found" or "secrets-looking" or "secrets-none" or "secrets-failed" or "secrets-harmless" => new SecretsWindow(new ChatsModel(new DemoBackend() { SecretsView = view }, new DemoBackend().Accounts, () => DateTimeOffset.Now, default).Secrets()), "agents" => Shown(new(model), Place.Agents), "answers" => new AnswersDialog(model), "ask" => new AskWindow(DemoAsk("Bash", """{"command":"npm publish --access public","description":"Publish the package"}"""), 1), "ask-codex" => new AskWindow(DemoAskOfCodex(), 0), "ask-question" => new AskWindow(DemoAsk("AskUserQuestion", """{"questions":[{"question":"Which database should the app use?","options":[{"label":"SQLite","preview":"+------------+      +----------------------+      +---------------------+\n| shop.exe   | ---> | shop.db (one file)   | ---> | backup every night  |\n+------------+      +----------------------+      +---------------------+","description":"One file, nothing to install"},{"label":"PostgreSQL","description":"For many people at once"}]},{"question":"What should be tested?","multiSelect":true,"options":[{"label":"Sign-in"},{"label":"Search"},{"label":"Export"}]}]}"""), 0), "ask-plan" => new AskWindow(DemoAsk("ExitPlanMode", """{"plan":"# Faster search\n\n1. Add an index for the names\n2. Read the list in parts of 100\n3. Measure again"}"""), 0),
            "status-line" or "status-line-space" or "status-line-end" => new StatusLineDialog(null, model, model.Rows.First(r => r.Account is { Provider: Provider.Claude, IsDefault: true })), "status-line-other" => new StatusLineDialog(null, model, model.Rows.First(r => r.Account is { Provider: Provider.Claude, Name: "work" })),
            "status-line-ours" => new StatusLineDialog(null, model, model.Rows.First(r => r.Name == "studio")), "status-line-agy" => new StatusLineDialog(null, model, model.Rows.First(r => r.Account.Provider == Provider.Antigravity)), "status-line-codex" => new StatusLineDialog(null, model, model.Rows.First(r => r.Account.Provider == Provider.ChatGpt)),
            "left" or "left-stopped" or "left-empty" => await LeftOf(model, view), "stopped" or "stopped-chosen" or "stopped-opened" or "stopped-empty" => await StoppedOf(model, view),
            "past" or "past-empty" or "past-off" or "past-kept" or "past-gone" or "past-left" => new PastNoticesDialog(Muted(model, view)), "muted-settings" or "muted-kept" or "past-settings" => ShownAt(new(Muted(model, view)), p => p.Notifications), "muted-levels" => new LevelsDialog(Muted(model, view)),
            "ask-usage" => new AskUsageDialog(model.OmniGraftProgram, model.NamesSent, []), "ask-usage-space" => new AskUsageDialog(model.OmniGraftProgram.Replace("you", "Your Name"), model.NamesSent, [new("OMNIGRAFT_HOME", @"D:\My accounts\.omnigraft")]),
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
        if (window is EdgeWindow edge) root = await edge.ShowExample(more);
        if (view?.StartsWith("secrets-") == true && window is SecretsWindow secrets) await secrets.ShowExampleAsync(view);
        if (view == "account" && page is AccountsPage accounts) accounts.Choose(model.Rows.First(r => r.Account.Note?.Length > 0));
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
        if (more.Contains("ownkey") && window is KeysDialog keys) { keys.Of(KeyAction.Subscriptions).Line.BringIntoView(); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); }
        if (view is "many-sorted") ((AccountsPage)page!).FilterButton.IsChecked = true;
        if (view is "many-drag" or "many-cards-drag") ((AccountsPage)page!).ShowDrag();
        var scroller = page?.FindName("Scroller") as System.Windows.Controls.ScrollViewer;
        // At the size asked for, the picture is what a person sees.
        if (size is not null) scroller = null;
        // The window counts by itself.
        while (page?.DataContext is TokensModel { CanCount: false } or ChatsModel { Rows.Count: 0 } or AgentsModel { Rows.Count: 0 }) await Task.Delay(50);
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
        window.Close();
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

    private static async Task<TokensModel> Counted(TokensModel tokens)
    {
        await tokens.CountAsync();
        return tokens;
    }
}
