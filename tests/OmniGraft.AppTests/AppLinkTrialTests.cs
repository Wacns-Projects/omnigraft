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
        var app = Enum.Parse<LinkApp>(Environment.GetEnvironmentVariable("OMNIGRAFT_TRIAL_APP")!);
        var its = app switch { LinkApp.ChatGpt => "codex://codex-app/apply-config", LinkApp.Antigravity => "antigravity://open?prompt=made%20up", _ => "claude://claude.ai/login/made-up" };
        var links = AppLinkType.Of(app);
        var work = new AccountStore(AccountStore.DefaultRoot).Add(AppLinks.ProviderOf(app), "work");
        var usual = Account.Default(AppLinks.ProviderOf(app));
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
            if (app != LinkApp.ChatGpt) return "not looked at";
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
        if (app == LinkApp.ChatGpt)
            foreach (var account in new[] { usual, work })
            {
                // Told wrongly it has to be nobody, or the message would prove nothing.
                foreach (var wrong in new[] { true, false })
                {
                    if (!wrong) Launcher.Open(account, its);
                    else
                    {
                        var plan = Launcher.WithLink(Launcher.DesktopPlan(account, Apps.RequireDesktop(AppLinks.ProviderOf(app))), its);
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
            for (var i = 0; i < 40 && dialog is null; i++) { await Task.Delay(500); dialog = AutomationElement.RootElement.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.NameProperty, $"{AppLinks.NameOf(app)} link")); }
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

    /// With the real Claude Code, not signed in. Which account it runs as is seen by the folder in which it notes its session.
    [Fact]
    public async Task A_real_link_of_Claude_Code_opens_a_terminal_as_the_chosen_account()
    {
        if (Environment.GetEnvironmentVariable("OMNIGRAFT_TRIAL") != "terminallinks" || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        var exe = Path.Combine(AppContext.BaseDirectory, "OmniGraft.exe");
        var temp = Environment.GetEnvironmentVariable("RUNNER_TEMP")!;
        var claude = Apps.Cli(Provider.Claude);
        var began = DateTime.Now;
        static string Short(string its) => its.Length > 200 ? its[..200] : its;
        bool IsNew(Process p) { try { return p.StartTime > began; } catch (Exception) { return false; } }
        var found = Terminals.Find();
        Console.WriteLine($"TRIAL {Environment.OSVersion.Version}, terminals {string.Join(", ", found.Select(t => t.Name))}, command {Path.GetFileName(claude)}");
        // What a new tab of Windows Terminal gets of its starter's variables, the first time and with a window that is there.
        if (found.FirstOrDefault(t => t.Key == Terminals.Windows) is { } wt)
            foreach (var time in new[] { "first", "second" })
            {
                var file = Path.Combine(temp, time + ".txt");
                var start = new ProcessStartInfo(wt.Exe) { ArgumentList = { "--", "cmd.exe", "/k", $"set MADE_UP_{time} > {file}" } };
                start.Environment["MADE_UP_" + time] = "here";
                Process.Start(start)?.Dispose();
                await Task.Delay(8000);
                Console.WriteLine($"TRIAL variable of the starter in a new tab, {time}: {(File.Exists(file) ? File.ReadAllText(file).Trim() is { Length: > 0 } its ? its : "lost" : "no tab")}");
            }
        var store = new AccountStore(AccountStore.DefaultRoot);
        var (usual, work) = (Account.Default(Provider.Claude), store.Add(Provider.Claude, "work"));
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var folder = Directory.CreateDirectory(Path.Combine(temp, "a shop")).FullName;
        Directory.CreateDirectory(work.HomeDir!);
        var known = System.Text.Json.JsonSerializer.Serialize(new { hasCompletedOnboarding = true, theme = "dark", primaryApiKey = "made-up", projects = new Dictionary<string, object> { [folder.Replace('\\', '/')] = new { hasTrustDialogAccepted = true } } });
        foreach (var place in new[] { home, work.HomeDir! }) File.WriteAllText(Path.Combine(place, ".claude.json"), known);
        async Task Look(string what)
        {
            await Task.Delay(15000);
            Picture(string.Concat(what.Where(char.IsAsciiLetterOrDigit)));
            var all = Process.GetProcessesByName("claude");
            foreach (var its in all)
            {
                bool Notes(string place) => File.Exists(Path.Combine(place, "sessions", its.Id + ".json"));
                var line = CommandLine.Of(its.Id) ?? [];
                Console.WriteLine($"TRIAL {what}: {(Notes(work.HomeDir!) ? "work" : "")}{(Notes(Path.Combine(home, ".claude")) ? "usual" : "")} [{string.Join(' ', line.Skip(1).Select(w => w.Length > 60 ? w[..60] : w))}]");
            }
            if (all.Length == 0) Console.WriteLine($"TRIAL {what}: no Claude Code runs");
            Console.WriteLine($"TRIAL   new: {string.Join(" | ", Process.GetProcesses().Where(p => p.ProcessName is "wt" or "WindowsTerminal" or "OpenConsole" or "conhost" or "pwsh" or "powershell" or "cmd" or "omnigraft" && IsNew(p)).Select(p => $"{p.ProcessName} {Short(string.Join(' ', (CommandLine.Of(p.Id) ?? []).Skip(1)))}"))}");
            foreach (var name in new[] { "claude", "omnigraft", "WindowsTerminal", "cmd", "pwsh", "powershell" }) foreach (var its in Process.GetProcessesByName(name)) if (IsNew(its) && its.Id != Environment.ProcessId) try { its.Kill(); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            await Task.Delay(1000);
        }
        var link = $"claude-cli://open?cwd={folder}&q=made%20up%20%26%20%25PATH%25%20%22x%22%3B%20y";
        foreach (var terminal in found)
        {
            TerminalChoice.Change(store.Root, c => c with { Terminal = terminal.Key });
            AppLinkStart.OpenTerminal(work, link);
            await Look($"work in {terminal.Name}");
        }
        try { AppLinkStart.OpenTerminal(usual, link); } catch (GraftException e) { Console.WriteLine($"TRIAL usual: {e.Message}"); }
        await Look("usual");
        AppLinkStart.OpenTerminal(work, "claude-cli://install-plugin?plugin=made-up");
        await Look("plugin");
        // All of it, from Windows on.
        using (var type = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes\claude-cli"))
        {
            type.SetValue("", "URL:Claude Code URL Handler");
            type.SetValue("URL Protocol", "");
            using var command = type.CreateSubKey(@"shell\open\command");
            command.SetValue("", $"\"{claude}\" --handle-uri \"%1\"");
        }
        var links = AppLinkType.ClaudeCode;
        void Follow(string its) => Process.Start(new ProcessStartInfo(its) { UseShellExecute = true })?.Dispose();
        Follow(link);
        await Look("without OmniGraft");
        links.Offer(exe);
        links.BeNew();
        Program.AllowSetForegroundWindow(-1);
        Follow(links.Question);
        await Task.Delay(8000);
        Picture("asks");
        Click(512, 364);
        await Task.Delay(1000);
        Click(411, 502);
        await Task.Delay(3000);
        Picture("after");
        Console.WriteLine($"TRIAL chosen by hand: {links.IsChosen()}");
        if (links.IsChosen() != true) { links.Remove(exe); return; }
        foreach (var name in new[] { "work", "Default", "" })
        {
            Follow(link);
            AutomationElement? dialog = null;
            for (var i = 0; i < 40 && dialog is null; i++) { await Task.Delay(500); dialog = AutomationElement.RootElement.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.NameProperty, "Claude Code link")); }
            if (dialog is null) { Console.WriteLine("TRIAL no question"); continue; }
            Picture("question" + name);
            AutomationElement Part(AutomationProperty by, string its) => dialog.FindFirst(TreeScope.Descendants, new AndCondition(new PropertyCondition(by, its), new NotCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text))));
            if (name.Length > 0) { Click(Part(AutomationElement.NameProperty, name)); await Task.Delay(500); }
            Click(Part(AutomationElement.AutomationIdProperty, name.Length > 0 ? "PassButton" : "CancelButton"));
            await Look($"chose '{name}'");
        }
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
