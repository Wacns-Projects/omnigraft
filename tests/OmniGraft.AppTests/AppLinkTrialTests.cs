using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>With two real Antigravities and a real link of Windows, only on a PC of GitHub that is thrown away afterwards.</summary>
public sealed class AppLinkTrialTests
{
    [Fact]
    public async Task A_real_link_reaches_the_chosen_Antigravity()
    {
        if (Environment.GetEnvironmentVariable("OMNIGRAFT_TRIAL") != "applinks" || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        var exe = Path.Combine(AppContext.BaseDirectory, "OmniGraft.exe");
        var links = AppLinkType.Antigravity;
        var work = new AccountStore(AccountStore.DefaultRoot).Add(Provider.Antigravity, "work");
        var usual = Account.Default(Provider.Antigravity);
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
            page.MouseClick += (_, _) => Process.Start(new ProcessStartInfo("antigravity://open?prompt=made%20up") { UseShellExecute = true })?.Dispose();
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
        Console.WriteLine($"TRIAL {exe} is there: {File.Exists(exe)}, chosen before: {links.IsChosen()}, front {Front()}");
        Follow();
        await Task.Delay(4000);
        Console.WriteLine($"TRIAL without OmniGraft: front {Front()}");
        links.Offer(exe);
        Console.WriteLine($"TRIAL offered: {links.IsOffered(exe)}, chosen at once: {links.IsChosen()}");
        await Task.Delay(1000);
        Console.WriteLine($"TRIAL chosen after a second: {links.IsChosen()}");
        foreach (var name in new[] { "work", "Default", "work", "Default", "Default", "work", "" })
        {
            Follow();
            AutomationElement? dialog = null;
            for (var i = 0; i < 40 && dialog is null; i++) { await Task.Delay(500); dialog = AutomationElement.RootElement.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.NameProperty, "Antigravity link")); }
            if (dialog is null) { Console.WriteLine($"TRIAL no question, front {Front()}"); continue; }
            AutomationElement? Part(AutomationProperty by, string its) => dialog.FindFirst(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.IsEnabledProperty, true), new PropertyCondition(by, its), new NotCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text))));
            var choices = dialog.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.RadioButton)).Cast<AutomationElement>().Select(e => e.Current.Name);
            Console.WriteLine($"TRIAL asked, with {string.Join(" and ", choices)}, front {Front()}");
            if (name.Length > 0) Click(Part(AutomationElement.NameProperty, name)!);
            await Task.Delay(300);
            if (Part(AutomationElement.AutomationIdProperty, name.Length > 0 ? "PassButton" : "CancelButton") is null) { Console.WriteLine("TRIAL the click missed"); break; }
            Click(Part(AutomationElement.AutomationIdProperty, name.Length > 0 ? "PassButton" : "CancelButton")!);
            await Task.Delay(5000);
            Console.WriteLine($"TRIAL chose '{name}': front {Front()}, OmniGraft still runs: {Process.GetProcessesByName("OmniGraft").Length}");
        }
        links.Remove(exe);
        Console.WriteLine($"TRIAL taken back: {links.IsChosen()}");
        Follow();
        await Task.Delay(4000);
        Console.WriteLine($"TRIAL afterwards: front {Front()}");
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
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(nint window, out int process);
}
