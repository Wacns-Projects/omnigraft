using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OmniGraft.Core;
using Velopack;
using Forms = System.Windows.Forms;

namespace OmniGraft.App;

internal static class Program
{
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int process);

    [STAThread]
    public static int Main(string[] args)
    {
        // Setup starts the app with its own options, which end the process here.
        if (!args.Contains("--demo"))
            VelopackApp.Build().OnBeforeUninstallFastCallback(_ => { ForgetStartup(); Shortcuts.ClearStartMenu(Environment.ProcessPath!); }).SetAutoApplyOnStartup(false).Run(); // Only when asked.

        Options options;
        try { options = Options.Parse(args); }
        catch (GraftException e) { return Fail(e.Message, args.Contains("--screenshot")); }

        if (options.Open is { } open)
        {
            try
            {
                var account = ForShortcut(new AccountStore(AccountStore.DefaultRoot), open.Provider, open.Name);
                Launcher.Open(account);
                Taskbar.DressWhenShown(account, Environment.ProcessPath!, AccountStore.DefaultRoot, TimeSpan.FromSeconds(30));
                return 0;
            }
            catch (Exception e)
            {
                return Fail(Problem.Describe(e, $"The {Providers.Label(open.Provider)} account “{open.Name}” couldn’t be opened."), false);
            }
        }
        if (options.Demo) return Run(options, new DemoBackend(), null);

        Mutex only;
        EventWaitHandle shown;
        try
        {
            var name = InstanceName(AccountStore.DefaultRoot);
            only = new Mutex(false, name);
            shown = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Show");
        }
        catch (UnauthorizedAccessException)
        {
            return Fail("OmniGraft is already running as administrator. Quit it from its icon by the clock, then open it again.", false);
        }
        using (only)
        using (shown) return RunOnce(options, only, shown);
    }

    /// A copy with an OMNIGRAFT_HOME of its own must not hand over to the installed one, which shows the real accounts.
    internal static string InstanceName(string root) => @"Local\OmniGraft.App."
        + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Files.Full(root).ToUpperInvariant())))[..16];

    /// A shortcut keeps the name an account had when it was made.
    internal static Account ForShortcut(AccountStore store, Provider provider, string name) =>
        store.All().FirstOrDefault(a => a.Provider == provider && a.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? throw new GraftException($"There is no {Providers.Label(provider)} account called “{name}” any more. It was renamed or removed. "
            + "Delete this shortcut, then open OmniGraft and create a new one for the account you want.");

    private static int RunOnce(Options options, Mutex only, EventWaitHandle shown)
    {
        bool first;
        try { first = only.WaitOne(0); }
        catch (AbandonedMutexException) { first = true; }
        if (!first)
        {
            // Windows only lets the first copy come forward if this one, which the person started, allows it.
            const int anyProcess = -1;
            AllowSetForegroundWindow(anyProcess);
            if (!options.Background) shown.Set();
            return 0;
        }
        try { return Run(options, new LiveBackend(), shown); }
        finally { only.ReleaseMutex(); }
    }

    private static void ForgetStartup()
    {
        var backend = new LiveBackend();
        if (backend.StartsWithWindows) backend.StartsWithWindows = false;
    }

    private static int Fail(string message, bool quietly)
    {
        if (quietly) Console.Error.WriteLine(message);
        else MessageBox.Show(message, "OmniGraft", MessageBoxButton.OK, MessageBoxImage.Warning);
        return 1;
    }

    private static int Run(Options options, IBackend backend, EventWaitHandle? shown)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.ThemeMode = options.Theme switch { "light" => ThemeMode.Light, "dark" => ThemeMode.Dark, _ => ThemeMode.System };
        // Gives the tray menu its arrow keys and Enter, which WPF would otherwise swallow.
        Forms.Integration.WindowsFormsHost.EnableWindowsFormsInterop();
        Forms.Application.EnableVisualStyles();
        Forms.Application.SetColorMode(options.Theme switch
        {
            "light" => Forms.SystemColorMode.Classic, "dark" => Forms.SystemColorMode.Dark, _ => Forms.SystemColorMode.System,
        });
        if (options.TextScale is { } scale) TextSize.Scale = scale;

        var model = new MainModel(backend);
        if (options.Screenshot is { } picture)
        {
            app.DispatcherUnhandledException += (_, e) =>
            {
                Console.Error.WriteLine(e.Exception);
                e.Handled = true;
                app.Shutdown(1);
            };
            app.Startup += async (_, _) =>
            {
                await Screenshot.Take(model, Path.GetFullPath(picture));
                app.Shutdown();
            };
            return app.Run();
        }
        app.Startup += (_, _) => new Session(app, model, options.Background, shown);
        return app.Run();
    }
}

/// <summary>The running app: one window, the tray icon and the timers.</summary>
internal sealed class Session
{
    private readonly Application app;
    private readonly MainModel model;
    private readonly MainWindow window;
    private readonly Tray tray;
    private bool quitting;

    public Session(Application app, MainModel model, bool background, EventWaitHandle? shown)
    {
        (this.app, this.model) = (app, model);
        window = new MainWindow(model);
        tray = new Tray(model, Show, Quit);
        // The demo's accounts aren't real, so nothing by the clock should stand for them.
        var accounts = new AccountTray(model, a => shown is null ? null : AccountIcon.For(a, AccountStore.DefaultRoot));
        model.Polled += accounts.Update;
        app.Exit += (_, _) => { model.Quit(); tray.Dispose(); accounts.Dispose(); };
        app.SessionEnding += (_, _) => quitting = true;
        app.DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            model.Say(Problem.Describe(e.Exception, "Something went wrong. If OmniGraft misbehaves, quit it and open it again."), true);
        };
        window.Closing += (_, e) =>
        {
            if (quitting) return;
            e.Cancel = true;
            window.Hide();
            if (model.Settings.ToldAboutTray) return;
            model.Settings.ToldAboutTray = true;
            model.SaveSettings();
            tray.Tell("OmniGraft is still running", "Open it from its icon by the clock. To stop it, right-click the icon and choose Quit.");
        };
        model.Alert += tray.Tell;
        model.MessageShown += () => { if (!Watching) tray.Tell("OmniGraft", model.Message); };

        model.ReadyToUpdate += Quit;

        Every(TimeSpan.FromMinutes(10), () => model.RefreshAsync());
        Every(TimeSpan.FromMinutes(30), () => model.CheckForUpdateAsync());
        Every(TimeSpan.FromSeconds(5), () => Watching ? model.PollAsync() : Task.CompletedTask);
        // An icon must not outlive its account while nobody looks at the list.
        Every(TimeSpan.FromSeconds(20), () => !Watching && accounts.Any ? model.PollAsync() : Task.CompletedTask);
        // A window that appears while nobody looks at the list still needs its own taskbar button.
        var soon = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        soon.Tick += async (_, _) => { soon.Stop(); await model.PollAsync(); };
        var watcher = new Taskbar.Watcher(soon.Start);
        app.Exit += (_, _) => watcher.Dispose();
        window.IsVisibleChanged += async (_, _) => { if (Watching) await model.PollAsync(); };
        window.StateChanged += async (_, _) => { if (Watching) await model.PollAsync(); };

        if (shown is not null)
            ThreadPool.RegisterWaitForSingleObject(shown, (_, _) => app.Dispatcher.BeginInvoke(Show), null, Timeout.Infinite, executeOnlyOnce: false);
        if (!background) Show();
        _ = Start();
    }

    private bool Watching => window.IsVisible && window.WindowState != WindowState.Minimized;

    private async Task Start()
    {
        await model.LoadAsync();
        await Task.WhenAll(model.PollAsync(), model.RefreshAsync(), model.CheckForUpdateAsync());
    }

    private static void Every(TimeSpan time, Func<Task> action)
    {
        var timer = new DispatcherTimer { Interval = time };
        timer.Tick += async (_, _) => await action();
        timer.Start();
    }

    private void Show()
    {
        window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    private void Quit()
    {
        quitting = true;
        app.Shutdown();
    }
}

/// <summary>Draws the demo window to a PNG, for the documentation.</summary>
internal static class Screenshot
{
    private const double Sharpness = 1.5;

    public static async Task Take(MainModel model, string path)
    {
        await model.LoadAsync();
        await Task.WhenAll(model.PollAsync(), model.RefreshAsync());
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        // Tall enough for the whole list, so nothing is cut off.
        for (var i = 0; i < 3; i++)
        {
            await Task.Delay(200);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            window.Height = window.ActualHeight + Math.Ceiling(window.HiddenHeight);
        }

        var size = new Rect(0, 0, window.Root.ActualWidth * TextSize.Scale, window.Root.ActualHeight * TextSize.Scale);
        var drawing = new DrawingVisual();
        using (var pen = drawing.RenderOpen())
        {
            // The window itself is see-through where Windows 11 paints its backdrop.
            pen.DrawRectangle((Brush)window.FindResource("SolidBackgroundFillColorBaseBrush"), null, size);
            pen.DrawRectangle(new VisualBrush(window.Root) { Stretch = Stretch.Fill }, null, size);
        }
        var bitmap = new RenderTargetBitmap((int)(size.Width * Sharpness), (int)(size.Height * Sharpness), 96 * Sharpness, 96 * Sharpness, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var file = File.Create(path)) encoder.Save(file);
        window.Close();
    }
}
