using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>With two real windows of an app and a real link of Windows, only on a PC of GitHub that is thrown away afterwards.</summary>
public sealed class AppLinkTrialTests
{
    [Fact]
    public async Task A_real_link_reaches_the_chosen_account()
    {
        if (Environment.GetEnvironmentVariable("OMNIGRAFT_TRIAL") != "applinks" || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        var exe = Path.Combine(AppContext.BaseDirectory, "OmniGraft.exe");
        var app = Enum.Parse<Provider>(Environment.GetEnvironmentVariable("OMNIGRAFT_TRIAL_APP")!);
        var its = app switch { Provider.ChatGpt => "codex://codex-app/apply-config", Provider.Antigravity => "antigravity://open?prompt=made%20up", _ => "claude://claude.ai/login/made-up" };
        var links = AppLinkType.Of(app);
        var work = new AccountStore(AccountStore.DefaultRoot).Add(app, "work");
        var usual = Account.Default(app);
        foreach (var account in new[] { usual, work }) { Launcher.Open(account); await Task.Delay(12000); }
        string Front()
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out var id);
            return id == Running.Find(work) ? "work" : id == Running.Find(usual) ? "usual" : Process.GetProcessById(id).ProcessName;
        }
        // As in a browser: the link is followed by a window that was just clicked.
        System.Windows.Forms.Form? page = null;
        var shown = new TaskCompletionSource();
        var browser = new Thread(() =>
        {
            page = new() { Text = "made up browser", StartPosition = System.Windows.Forms.FormStartPosition.Manual, Location = new(0, 0), Size = new(200, 200) };
            page.Shown += (_, _) => shown.SetResult();
            page.MouseClick += (_, _) => Process.Start(new ProcessStartInfo(its) { UseShellExecute = true })?.Dispose();
            System.Windows.Forms.Application.Run(page);
        }) { IsBackground = true };
        browser.SetApartmentState(ApartmentState.STA);
        browser.Start();
        await shown.Task;
        void Follow()
        {
            // Over the others for the click, and then an ordinary window again.
            page!.Invoke(() => { page.TopMost = true; page.BringToFront(); });
            Click(100, 100);
            page.Invoke(() => page.TopMost = false);
        }
        // ChatGPT answers its link with a message that names the folder of the account that got it, so it shows who took it and not only who came to the front.
        async Task<string> Said()
        {
            if (app != Provider.ChatGpt) return "not looked at";
            for (var i = 0; i < 12; i++)
            {
                if (FindWindowEx(0, 0, "#32770", null) is var box and not 0)
                {
                    await Task.Delay(500);
                    var words = string.Join(" ", AutomationElement.FromHandle(box).FindAll(TreeScope.Subtree, Condition.TrueCondition).Cast<AutomationElement>().Select(e => e.Current.Name));
                    PostMessage(box, 0x10, 0, 0);
                    await Task.Delay(1000);
                    var at = words.IndexOf("Expected file:", StringComparison.Ordinal);
                    var file = at < 0 ? "" : words[at..];
                    return file.Contains(@"\work\", StringComparison.OrdinalIgnoreCase) ? "work took it" : file.Contains(@"\.codex\codex-app", StringComparison.OrdinalIgnoreCase) ? "usual took it" : "unclear: " + words;
                }
                await Task.Delay(500);
            }
            return "nobody took it";
        }
        Console.WriteLine($"TRIAL {exe} is there: {File.Exists(exe)}, chosen before: {links.IsChosen()}, front {Front()}");
        Follow();
        await Task.Delay(4000);
        Console.WriteLine($"TRIAL without OmniGraft: front {Front()}, {await Said()}");
        if (app == Provider.ChatGpt)
            foreach (var account in new[] { usual, work })
            {
                // Told wrongly it has to be nobody, or the message would prove nothing.
                foreach (var wrong in new[] { true, false })
                {
                    if (!wrong) Launcher.Open(account, its);
                    else
                    {
                        var plan = Launcher.WithLink(Launcher.DesktopPlan(account, Apps.RequireDesktop(app)), its);
                        plan = plan with { Arguments = [.. plan.Arguments, "more"] };
                        if (plan.AppUserModelId is { } id) Apps.Activate(id, Launcher.ActivationArguments(plan)); else Process.Start(Launcher.StartInfo(plan))?.Dispose();
                    }
                    await Task.Delay(2000);
                    Console.WriteLine($"TRIAL straight to {account.Name}, {(wrong ? "wrongly" : "rightly")}: {await Said()}");
                }
            }
        links.Offer(exe);
        Console.WriteLine($"TRIAL offered: {links.IsOffered(exe)}, chosen at once: {links.IsChosen()}");
        await Task.Delay(1000);
        Console.WriteLine($"TRIAL chosen after a second: {links.IsChosen()}");
        if (links.IsChosen() != true)
        {
            // As the button does it, and then what the person clicks.
            links.BeNew();
            Program.AllowSetForegroundWindow(-1);
            Process.Start(new ProcessStartInfo(links.Question) { UseShellExecute = true })?.Dispose();
            for (var i = 0; i < 30 && Front() != "OpenWith"; i++) await Task.Delay(500);
            await Task.Delay(2000);
            Console.WriteLine($"TRIAL Windows asks: front {Front()}");
            Picture("asks");
            // Its parts are hidden from other programs. This is where they are on the screen of a PC of GitHub, 1024 wide.
            Click(512, 364);
            await Task.Delay(1000);
            Picture("picked");
            Click(411, 502);
            await Task.Delay(3000);
            Picture("after");
            Console.WriteLine($"TRIAL chosen by hand: {links.IsChosen()}");
            if (links.IsChosen() != true) { links.Remove(exe); return; }
        }
        foreach (var name in new[] { "work", "Default", "work", "Default", "Default", "work", "" })
        {
            Follow();
            AutomationElement? dialog = null;
            for (var i = 0; i < 40 && dialog is null; i++) { await Task.Delay(500); dialog = AutomationElement.RootElement.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.NameProperty, $"{Providers.Label(app)} link")); }
            if (dialog is null) { Console.WriteLine($"TRIAL no question, front {Front()}"); continue; }
            AutomationElement? Part(AutomationProperty by, string its) => dialog.FindFirst(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.IsEnabledProperty, true), new PropertyCondition(by, its), new NotCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text))));
            var choices = dialog.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.RadioButton)).Cast<AutomationElement>().Select(e => e.Current.Name);
            Console.WriteLine($"TRIAL asked, with {string.Join(" and ", choices)}, front {Front()}");
            if (name.Length > 0) Click(Part(AutomationElement.NameProperty, name)!);
            await Task.Delay(300);
            if (Part(AutomationElement.AutomationIdProperty, name.Length > 0 ? "PassButton" : "CancelButton") is null) { Console.WriteLine("TRIAL the click missed"); break; }
            Click(Part(AutomationElement.AutomationIdProperty, name.Length > 0 ? "PassButton" : "CancelButton")!);
            await Task.Delay(5000);
            Console.WriteLine($"TRIAL chose '{name}': front {Front()}, {await Said()}, OmniGraft still runs: {Process.GetProcessesByName("OmniGraft").Length}");
        }
        links.Remove(exe);
        Console.WriteLine($"TRIAL taken back: {links.IsChosen()}");
        Follow();
        await Task.Delay(4000);
        Console.WriteLine($"TRIAL afterwards: front {Front()}, {await Said()}");
    }

    [Fact]
    public async Task What_Windows_does_with_the_links_of_an_ordinary_app()
    {
        if (Environment.GetEnvironmentVariable("OMNIGRAFT_TRIAL") != "applinks11" || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        var exe = Path.Combine(AppContext.BaseDirectory, "OmniGraft.exe");
        var links = AppLinkType.Antigravity;
        // Registered as Antigravity does it, with a program that is easy to see.
        using (var type = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes\antigravity"))
        {
            type.SetValue("", "URL:antigravity");
            type.SetValue("URL Protocol", "");
            using var command = type.CreateSubKey(@"shell\open\command");
            command.SetValue("", $"\"{Environment.SystemDirectory}\\charmap.exe\" \"%1\"");
        }
        async Task Look(string when)
        {
            Process.Start(new ProcessStartInfo(links.Question) { UseShellExecute = true })?.Dispose();
            await Task.Delay(5000);
            var names = AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition).Cast<AutomationElement>().Select(e => e.Current.Name).Where(n => n.Length > 0);
            Console.WriteLine($"TRIAL {when}: offered {links.IsOffered(exe)}, chosen {links.IsChosen()?.ToString() ?? "unknown"}, old app opened {Process.GetProcessesByName("charmap").Length}, windows {string.Join(" | ", names)}");
            foreach (var name in new[] { "charmap", "OpenWith" }) foreach (var process in Process.GetProcessesByName(name)) process.Kill();
        }
        Console.WriteLine($"TRIAL {Environment.OSVersion.Version}");
        await Look("before");
        links.Offer(exe);
        await Look("offered");
        links.Remove(exe);
        await Look("taken back");
        links.Offer(exe);
        links.BeNew();
        await Look("offered again");
        links.Remove(exe);
    }

    private static void Picture(string name)
    {
        var all = System.Windows.Forms.SystemInformation.VirtualScreen;
        using var picture = new System.Drawing.Bitmap(all.Width, all.Height);
        using (var on = System.Drawing.Graphics.FromImage(picture)) on.CopyFromScreen(all.Location, default, all.Size);
        picture.Save(Path.Combine(Directory.CreateDirectory(Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP")!, "shots")).FullName, name + ".png"));
    }

    /// With the mouse, as Windows looks at who had the last input when a window wants to come to the front.
    private static void Click(AutomationElement part)
    {
        var at = part.Current.BoundingRectangle;
        Click((int)(at.X + Math.Min(at.Width / 2, 20)), (int)(at.Y + at.Height / 2));
    }

    private static void Click(int x, int y)
    {
        SetCursorPos(x, y);
        mouse_event(2, 0, 0, 0, 0);
        mouse_event(4, 0, 0, 0, 0);
    }

    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint what, int x, int y, uint data, nuint extra);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string kind, string? title);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, uint what, nint a, nint b);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(nint window, out int process);
}
