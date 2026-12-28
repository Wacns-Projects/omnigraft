using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// The whole program as the updater starts it again, among real windows of another program: this one.
[Collection("The real screen")]
public sealed class StartBehindTests
{
    /// Shows windows, so only where nobody looks.
    private sealed class OnGitHubAttribute : TheoryAttribute
    {
        public OnGitHubAttribute() { if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") Skip = "Shows windows, so it runs only on GitHub's PCs."; }
    }

    [OnGitHub]
    [InlineData(false)]
    [InlineData(true)]
    public void After_an_update_it_is_behind_the_window_that_covered_it(bool fills) => OnScreen(async () =>
    {
        var area = MainModel.Screens()[0].Area;
        var place = new WindowPlace(area.Left + 60, area.Top + 40, 700, 440, fills);
        var cover = Cover(area, fills);
        await ToFront(cover, area);
        var watch = new Watch(cover);
        await using (var its = await Running.Start(place, "--behind", new() { Above = [new(WindowFamily.Handle(cover), Environment.ProcessId)] }))
        {
            await its.Watched(watch, TimeSpan.FromSeconds(6));
            Assert.Equal((false, 0), (watch.WasInFront, watch.Flashes));
            Assert.Equal(fills, IsZoomed(its.Window));
            var order = Order();
            Assert.True(order.IndexOf(WindowFamily.Handle(cover)) is var above and >= 0 && order.IndexOf(its.Window) > above, "It is above the window that covered it.");
            // The rule finds it there again, and only as long as nothing of it can be seen.
            ScreenBox[] screens = [.. MainModel.Screens().Select(s => s.Area)];
            var left = LeftBehind.Look(its.Window, screens);
            Assert.NotNull(left);
            order = Order();
            Assert.Contains(left.Above, a => a.Window == WindowFamily.Handle(cover));
            // A program that opens a window without being in use gets its place under the one in front. Such a one is above ours too, and belongs in the note.
            foreach (var other in left.Above.TakeWhile(a => a.Window != WindowFamily.Handle(cover)))
                Assert.True(order.IndexOf((nint)other.Window) is var at && at > order.IndexOf(WindowFamily.Handle(cover)) && at < order.IndexOf(its.Window), $"Not between the two, but noted there: {About((nint)other.Window)}.");
            cover.WindowState = WindowState.Normal;
            SetWindowPos(WindowFamily.Handle(cover), 0, area.Left + 90, area.Top + 40, 900, 600, 0x14);
            await Task.Delay(500);
            var covered = LeftBehind.Look(its.Window, screens);
            // Windows on GitHub's PCs with an ARM processor asks every 90 seconds in a terminal of its own whether to update WSL, which covers it as well.
            for (var i = 0; i < 20 && covered is not null; i++, covered = LeftBehind.Look(its.Window, screens))
            {
                foreach (var other in covered.Above.Where(a => a.Window != WindowFamily.Handle(cover) && a.Window != FindWindow("Shell_TrayWnd", null))) ShowWindowAsync((nint)other.Window, 7); // Minimized, and not in use.
                await Task.Delay(200);
            }
            Assert.True(covered is null, $"Covered by {string.Join(", ", covered?.Above.Select(a => About((nint)a.Window)) ?? [])}.");
            // Another program can have come to the front, and then Windows lets this one bring nothing there.
            await ToFront(cover, new(area.Left + 70, area.Top + 30, area.Width, area.Height));
            // From now on it is a window like any other.
            Assert.True(SetForegroundWindow(its.Window));
            for (var i = 0; i < 40 && WindowFamily.InFront() != its.Window; i++) await Task.Delay(50);
            Assert.Equal(its.Window, WindowFamily.InFront());
            Assert.Equal(its.Window, Order().First(w => w == its.Window || w == WindowFamily.Handle(cover)));
            cover.Activate();
        }
        // The other way round: started as by hand, the same look does see it come forward. Or else it would prove nothing.
        await using (var its = await Running.Start(place, "", null))
        {
            await its.Watched(watch, TimeSpan.FromSeconds(6));
            Assert.True(watch.WasInFront || watch.Flashes > 0, "Even a normal start neither came forward nor flashed here.");
        }
        cover.Close();
    });

    [OnGitHub]
    [InlineData(false)]
    [InlineData(true)]
    public void On_another_virtual_desktop_it_is_there_again(bool fills) => OnScreen(async () =>
    {
        var area = MainModel.Screens()[0].Area;
        var stays = Cover(area, fills: false);
        try
        {
            if (await LeaveOnAnotherDesktop(stays, area) is not { } desktop) return;
            var cover = Cover(area, fills: false);
            await ToFront(cover, area);
            var watch = new Watch(cover);
            await using var its = await Running.Start(new(area.Left + 60, area.Top + 40, 700, 440, fills), "--behind", new() { Desktop = desktop });
            await its.Watched(watch, TimeSpan.FromSeconds(6));
            Assert.Equal((false, 0), (watch.WasInFront, watch.Flashes));
            Assert.Equal(desktop, Desktops.OtherOf(its.Window));
            Assert.Equal((false, fills), (IsIconic(its.Window), IsZoomed(its.Window)));
            Assert.Equal(desktop, LeftBehind.Look(its.Window, [area])?.Desktop);
            cover.Close();
        }
        finally { Keys(0x5B, 0x11, 0x73); /* Win, Ctrl and F4 */ await Task.Delay(1000); stays.Close(); }
    });

    /// Between the windows there as before: above one that it covered, and first when none was above it.
    [OnGitHub]
    [InlineData(false)]
    [InlineData(true)]
    public void On_another_virtual_desktop_it_has_its_place_among_the_windows_there(bool wasFirst) => OnScreen(async () =>
    {
        var area = MainModel.Screens()[0].Area;
        var (under, above) = (Cover(area, fills: false), Cover(area, fills: false));
        try
        {
            if (await LeaveOnAnotherDesktop(above, area) is not { } desktop) return;
            var here = Cover(area, fills: false);
            await ToFront(here, area);
            var watch = new Watch(here);
            await using var its = await Running.Start(new(area.Left + 60, area.Top + 40, 700, 440), "--behind",
                new() { Desktop = desktop, Above = wasFirst ? [] : [new(WindowFamily.Handle(above), Environment.ProcessId)] });
            await its.Watched(watch, TimeSpan.FromSeconds(6));
            Assert.Equal((false, 0), (watch.WasInFront, watch.Flashes));
            Assert.Equal(desktop, Desktops.OtherOf(its.Window));
            var order = Order();
            int Of(Window w) => order.IndexOf(WindowFamily.Handle(w));
            var mine = order.IndexOf(its.Window);
            Assert.True(mine < Of(under) && mine < Of(above) == wasFirst, $"{Of(above)} {mine} {Of(under)}");
            // And that is what the next update finds.
            Assert.Equal(wasFirst ? [] : [(long)WindowFamily.Handle(above)], LeftBehind.Look(its.Window, [area])!.Above.Select(a => a.Window).Where(w => w == WindowFamily.Handle(above) || w == WindowFamily.Handle(under)));
            here.Close();
        }
        finally { Keys(0x5B, 0x11, 0x73); /* Win, Ctrl and F4 */ await Task.Delay(1000); under.Close(); above.Close(); }
    });

    /// The desktop that this window is on, after going to a new one. Null only on GitHub's PCs with an ARM processor, where Windows sometimes makes none:
    /// the same tests on the other PCs have to find one.
    private static async Task<Guid?> LeaveOnAnotherDesktop(Window window, ScreenBox area)
    {
        for (var tries = 0; tries < 3; tries++)
        {
            await ToFront(window, area); // The keys go to what is in front.
            Keys(0x5B, 0x11, 0x44); // Win, Ctrl and D
            for (var i = 0; i < 100; i++)
            {
                if (Desktops.OtherOf(WindowFamily.Handle(window)) is { } desktop) return desktop;
                await Task.Delay(100);
            }
        }
        Assert.True(System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == Architecture.Arm64, "Windows made no other desktop here.");
        return null;
    }

    private static Window Cover(ScreenBox area, bool fills)
    {
        var cover = new Window { Title = "Another program", WindowStartupLocation = WindowStartupLocation.Manual };
        cover.Show();
        SetWindowPos(WindowFamily.Handle(cover), 0, area.Left + 20, area.Top + 10, 900, 600, 0x14);
        if (fills) cover.WindowState = WindowState.Maximized;
        cover.Activate();
        return cover;
    }

    /// Or nothing that comes to the front later would say anything.
    private static async Task ToFront(Window cover, ScreenBox area)
    {
        for (var i = 0; i < 10 && WindowFamily.InFront() != WindowFamily.Handle(cover); i++)
        {
            // Where the first sign-in was in front, Windows lets this program bring nothing forward by itself. A click on the title does it, as for a person.
            foreach (var level in new nint[] { -1, -2 }) SetWindowPos(WindowFamily.Handle(cover), level, 0, 0, 0, 0, 0x13); // Above all, and no longer.
            SetCursorPos(area.Left + 300, area.Top + (cover.WindowState == WindowState.Maximized ? 8 : 24));
            foreach (var how in new uint[] { 2, 4 }) mouse_event(how, 0, 0, 0, 0);
            await Task.Delay(1000); // Two clicks at once would change its size.
        }
        Assert.True(WindowFamily.InFront() == WindowFamily.Handle(cover), $"In front is a window of {Process.GetProcessById(ProcessOf(WindowFamily.InFront())).ProcessName}.");
    }

    /// Whether a window came to the front or asked for attention, as the taskbar hears of it.
    private sealed class Watch
    {
        private readonly HashSet<nint> flashed = [];
        private int process;
        public bool WasInFront { get; private set; }
        public int Flashes => flashed.Count(w => ProcessOf(w) == process);

        public Watch(Window hears)
        {
            var shell = RegisterWindowMessage("SHELLHOOK");
            Assert.True(RegisterShellHookWindow(WindowFamily.Handle(hears)));
            HwndSource.FromHwnd(WindowFamily.Handle(hears))!.AddHook((nint _, int message, nint what, nint window, ref bool _) => { if (message == shell && what == 0x8006) flashed.Add(window); return 0; });
        }

        public void Begin(int process) { (this.process, WasInFront) = (process, false); flashed.Clear(); }
        public void Look() => WasInFront |= ProcessOf(WindowFamily.InFront()) == process;
    }

    private sealed class Running : IAsyncDisposable
    {
        private readonly DirectoryInfo home = Directory.CreateTempSubdirectory("omnigraft behind ");
        private Process program = null!;
        public nint Window { get; private set; }

        public static async Task<Running> Start(WindowPlace place, string option, LeftWindow? left)
        {
            var its = new Running();
            // Nothing is asked of any service.
            var settings = new { WindowPlace = place, LastPage = "Settings", CheckForUpdates = false, DownloadUpdates = false };
            File.WriteAllText(Path.Combine(its.home.FullName, "settings.json"), JsonSerializer.Serialize(settings));
            if (left is not null) Assert.True(LeftNote.Of(its.home.FullName).Save(left));
            var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "OmniGraft.exe"), option) { UseShellExecute = false };
            start.Environment["OMNIGRAFT_HOME"] = its.home.FullName;
            its.program = Process.Start(start)!;
            await Task.Yield();
            return its;
        }

        /// From the start until a while after its window is there.
        public async Task Watched(Watch watch, TimeSpan after)
        {
            watch.Begin(program.Id);
            DateTime? shown = null;
            for (var end = DateTime.UtcNow.AddSeconds(90); shown is null || DateTime.UtcNow - shown < after; await Task.Delay(5))
            {
                Assert.False(program.HasExited, program.HasExited ? $"It ended with {program.ExitCode}." : "");
                Assert.True(DateTime.UtcNow < end, "No window came.");
                watch.Look();
                if (shown is not null) continue;
                Window = Order().FirstOrDefault(w => ProcessOf(w) == program.Id && GetWindowTextLength(w) > 0);
                if (Window != 0) shown = DateTime.UtcNow;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (!program.HasExited) program.Kill(entireProcessTree: true);
            await program.WaitForExitAsync();
            program.Dispose();
            for (var i = 0; ; i++)
                try { home.Delete(recursive: true); return; }
                catch (IOException) when (i < 20) { await Task.Delay(200); }
        }
    }

    /// GitHub's PCs with an ARM processor still show the page of Windows for the first sign-in, over everything. No other window comes to the front beside it, and no key gets past it.
    private static void PutFirstSignInAway()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        for (var i = 0; i < 50 && FindWindow("Shell_OOBEProxy", null) != 0; i++)
        {
            foreach (var page in Process.GetProcessesByName("WWAHost")) using (page) page.Kill();
            Thread.Sleep(200);
        }
        Assert.True(FindWindow("Shell_OOBEProxy", null) == 0, "Windows still shows its first sign-in.");
    }

    /// On the desktop of the PC itself, unlike the other tests.
    private static void OnScreen(Func<Task> action)
    {
        PutFirstSignInAway();
        Exception? problem = null;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
            {
                try { await action(); }
                catch (Exception e) { problem = e; }
                Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
            });
            Dispatcher.Run();
            done.Set();
            // As in the other tests with windows, it never ends.
            new ManualResetEvent(false).WaitOne();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        done.Reset();
        thread.Start();
        Assert.True(done.Wait(TimeSpan.FromMinutes(5)));
        if (problem is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(problem);
    }
    private static readonly ManualResetEventSlim done = new();

    /// All that can be seen, from the top.
    private static List<nint> Order()
    {
        List<nint> all = [];
        EnumWindows((w, _) => { if (IsWindowVisible(w)) all.Add(w); return true; }, 0);
        return all;
    }

    private static int ProcessOf(nint window) { GetWindowThreadProcessId(window, out var process); return process; }

    /// For the message of a test that fails.
    private static string About(nint window)
    {
        var kind = new char[64];
        var length = GetClassName(window, kind, kind.Length);
        string program;
        try { using var its = Process.GetProcessById(ProcessOf(window)); program = its.ProcessName; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { program = "a program that ended"; }
        return $"{new string(kind, 0, length)} of {program}";
    }

    private static void Keys(params byte[] keys)
    {
        foreach (var key in keys) keybd_event(key, 0, 0, 0);
        foreach (var key in keys.Reverse()) keybd_event(key, 0, 2, 0);
    }

    private delegate bool Each(nint window, nint more);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Each each, nint more);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(nint window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint how);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int how);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")] private static extern int GetClassName(nint window, [Out] char[] name, int length);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindow(string kind, string? title);
    [DllImport("user32.dll")] private static extern bool RegisterShellHookWindow(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint how, int x, int y, int more, nint extra);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint how, nint more);
}
