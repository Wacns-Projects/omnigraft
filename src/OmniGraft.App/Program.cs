using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;
using Velopack;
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
        if (AppLinkStart.IsAsked(args)) return AppLinkStart.Run(args);
        // Setup starts the app with its own options, which end the process here.
        if (!args.Contains("--demo"))
            VelopackApp.Build().OnAfterInstallFastCallback(_ => SetUpShorts())
                // The new version is asked just before the updater turns to the shortcuts.
                .OnAfterUpdateFastCallback(_ => Shortcuts.Shield(Environment.ProcessPath!))
                .OnBeforeUninstallFastCallback(_ => { Shortcuts.Unshield(Environment.ProcessPath!); RemoveHooks(); RemoveShorts(); ForgetStartup(); LinkType.Remove(Environment.ProcessPath!); foreach (var links in AppLinkType.All) links.Remove(Environment.ProcessPath!); Shortcuts.ClearStartMenu(Environment.ProcessPath!); }).SetAutoApplyOnStartup(false).Run(); // Only when asked.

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
                if (SignIn.Question(account, SignIn.Read(account)) is { } risk && Running.Find(account) is null && !Confirms(risk)) return 0;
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
            if ((options.Link?.ToString() ?? options.ServiceLink) is { } link)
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
            // As an action, or what goes wrong in it is never heard of and the program waits for ever.
            app.Dispatcher.BeginInvoke((Action)(async () =>
            {
                await Screenshot.Take(model, Path.GetFullPath(picture), options.View, options.Size);
                app.Shutdown();
            }));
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
        app.Dispatcher.BeginInvoke(() => new Session(app, model, options.Background, options.NoWindow, shown, pipe, options.Link, answered, began, options.Minimized, options.Behind, options.Left, options.ServiceLink));
        return app.Run();
    }
}
