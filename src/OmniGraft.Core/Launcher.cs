using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using System.Text;

namespace OmniGraft.Core;

public static class Launcher
{
    /// Folders an Antigravity profile's own home folder links back to, so its
    /// agent keeps the person's keys and toolchains.
    public static readonly string[] SharedHomeFolders =
        [".ssh", ".gnupg", ".aws", ".azure", ".kube", ".docker", ".config", ".cargo", ".rustup", ".nuget",
         ".dotnet", ".m2", ".gradle", "go", "source", "Desktop", "Documents", "Downloads"];

    // Any of these would answer for the chosen account, or leak one app's session into another.
    private static readonly string[] OverrideNames =
        ["GOOGLE_API_KEY", "GOOGLE_APPLICATION_CREDENTIALS", "ELECTRON_RUN_AS_NODE", "CLAUDECODE"];
    // Whole families, because besides keys they hold addresses and headers that would send a login elsewhere.
    private static readonly string[] OverridePrefixes =
        ["ANTHROPIC_", "OPENAI_", "GEMINI_", "GOOGLE_GEMINI_", "CLAUDE_", "CODEX_", "AGY_", "ANTIGRAVITY_", "JETSKI_"];

    public static LaunchPlan DesktopPlan(Account account, Apps.Desktop app)
    {
        if (account.IsDefault) return new(app.Exe, [], Clean(), app.AppUserModelId);
        var env = Isolated(account);
        if (account.Provider == Provider.ChatGpt) env["CODEX_ELECTRON_USER_DATA_PATH"] = account.DataDir;
        // Activation can't pass variables, and ChatGPT needs them.
        return new(app.Exe, ["--user-data-dir=" + account.DataDir], env,
            account.Provider == Provider.Claude ? app.AppUserModelId : null);
    }

    public static LaunchPlan CliPlan(Account account, string exe, IReadOnlyList<string> args) =>
        new(exe, args, account.IsDefault ? Unredirected() : Isolated(account));

    /// In a terminal, Codex starts a server in the background by itself and talks to it through a file in the account's folder. Windows allows that file's
    /// path fewer than 108 bytes. When it has more, Codex gives up after some seconds, so it is told to do without. A version that doesn't know this setting ignores it.
    internal static IReadOnlyList<string> ForTerminal(Account account, IReadOnlyList<string> args) =>
        account is { IsDefault: false, Provider: Provider.ChatGpt, HomeDir: { } home }
        && Encoding.UTF8.GetByteCount(Path.Combine(home, "app-server-control", "app-server-control.sock")) >= 108
            ? ["-c", "features.daemon_auto_start=false", .. args] : args;

    /// In a terminal that belongs to one account, variables that lead to its folders would
    /// send every other account, the default included, to the same place.
    private static Dictionary<string, string?> Unredirected()
    {
        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in new[] { "USERPROFILE", "HOME", "CLAUDE_CONFIG_DIR", "CODEX_HOME", "CODEX_ELECTRON_USER_DATA_PATH" })
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } value && Files.IsInside(value, AccountStore.DefaultRoot))
                env[name] = null;
        if (env.ContainsKey("USERPROFILE"))
        {
            env["USERPROFILE"] = RealHome;
            env["AGY_CLI_FORCE_FILE_TOKEN_STORAGE"] = null;
        }
        return env;
    }

    /// The folder the person chose for a command's default account, or null when they left it alone.
    internal static string? ChosenHome(string variable) =>
        ChosenHome(Environment.GetEnvironmentVariable(variable), AccountStore.DefaultRoot);

    internal static string? ChosenHome(string? folder, string root) => folder is not null && Path.IsPathFullyQualified(folder) && !Files.IsInside(folder, root) ? folder : null;

    /// The variable that leads the command of an app's own account to other files when it gets what is saved in Windows and not what we have, or null.
    /// One that leads into an account of OmniGraft counts for neither, because the command never gets it.
    public static string? LostHome(Account account, Func<string, string?> ours, Func<string, string?> saved)
    {
        if (!account.IsDefault || account.Provider switch { Provider.Claude => "CLAUDE_CONFIG_DIR", Provider.ChatGpt => "CODEX_HOME", _ => null } is not { } name) return null;
        static string? Counts(string? folder) => folder is not { Length: > 0 } || Files.IsInside(folder, AccountStore.DefaultRoot) ? null : folder;
        var (here, there) = (Counts(ours(name)), Counts(saved(name)));
        return here is null && there is null || here is not null && there is not null && Files.Same(here, there) ? null : name;
    }

    internal static Dictionary<string, string?> Clean()
    {
        var env = Unredirected();
        foreach (var name in OverrideNames) env[name] = null;
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            var name = (string)entry.Key;
            if (Overrides(name)) env[name] = null;
        }
        return env;
    }

    /// Whether a variable would answer for the chosen account.
    internal static bool Overrides(string name) => OverrideNames.Contains(name, StringComparer.OrdinalIgnoreCase)
        || OverridePrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)) && !DescribesMachine(name);

    // Where Git Bash is, or which certificates a network needs, is the same for every account.
    private static bool DescribesMachine(string name) =>
        name.Equals("CLAUDE_CODE_GIT_BASH_PATH", StringComparison.OrdinalIgnoreCase)
        || name.Contains("CA_CERT", StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, string?> Isolated(Account account)
    {
        var env = Clean();
        switch (account.Provider)
        {
            case Provider.Claude:
                env["CLAUDE_CONFIG_DIR"] = account.HomeDir;
                break;
            case Provider.ChatGpt:
                env["CODEX_HOME"] = account.HomeDir;
                break;
            case Provider.Antigravity:
                var real = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                env["USERPROFILE"] = account.HomeDir;
                env["HOME"] = account.HomeDir;
                env["AGY_CLI_FORCE_FILE_TOKEN_STORAGE"] = "1";
                foreach (var (name, file) in new[] { ("GIT_CONFIG_GLOBAL", ".gitconfig"), ("NPM_CONFIG_USERCONFIG", ".npmrc") })
                    if (Environment.GetEnvironmentVariable(name) is null && File.Exists(Path.Combine(real, file)))
                        env[name] = Path.Combine(real, file);
                break;
        }
        return env;
    }

    public static void Prepare(Account account, string realHome) => Prepare(account, realHome, new Dictionary<string, string>());

    internal static void Prepare(Account account)
    {
        Prepare(account, RealHome, MovedFolders(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)));
        if (account is { IsDefault: false, Provider: Provider.ChatGpt })
            CodexSandbox.Prepare(account.HomeDir!, DefaultCodexHome, AccountStore.DefaultRoot);
    }

    /// Every folder the usual ChatGPT may use. With CODEX_HOME set, the app and the command can use different ones.
    internal static IReadOnlyList<string> UsualCodexHomes => new[] { DefaultCodexHome, Path.Combine(RealHome, ".codex") }.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    internal static string DefaultCodexHome => ChosenHome("CODEX_HOME") ?? Path.Combine(RealHome, ".codex");

    /// OneDrive's folder backup moves these two out of the home folder. Windows may give no
    /// answer, or the account's own folder, when OmniGraft runs inside an Antigravity account.
    internal static Dictionary<string, string> MovedFolders(string desktop, string documents) =>
        new[] { ("Desktop", desktop), ("Documents", documents) }
            .Where(f => f.Item2.Length > 0 && Directory.Exists(f.Item2) && !Files.IsInside(f.Item2, AccountStore.DefaultRoot))
            .ToDictionary(f => f.Item1, f => f.Item2);

    internal static void Prepare(Account account, string realHome, IReadOnlyDictionary<string, string> moved)
    {
        if (account.IsDefault) return;
        account.RefuseIfOnlyRead();
        if (account.Imported && !Directory.Exists(account.DataDir))
            throw new GraftException($"{account.DataDir} is missing. It belongs to the tool it was imported from.");
        Directory.CreateDirectory(account.DataDir!);
        Directory.CreateDirectory(account.HomeDir!);
        if (account.Provider != Provider.Antigravity) return;
        foreach (var folder in SharedHomeFolders)
        {
            var target = moved.GetValueOrDefault(folder) ?? Path.Combine(realHome, folder);
            var link = Path.Combine(account.HomeDir!, folder);
            if (!Directory.Exists(target) || Path.Exists(link)) continue;
            // Another opening may have just made it, and a folder on a network drive
            // can't be linked. Neither should stop the app from opening.
            try { Files.CreateJunction(link, target); } catch (IOException) { }
        }
    }

    private static string RealHome => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// Opens the desktop app, or brings it forward if it is already open.
    public static void Open(Account account)
    {
        account.RefuseIfOnlyRead();
        var app = Apps.RequireDesktop(account.Provider);
        Prepare(account);
        // Refused while its login is being moved. Once the app runs, that is seen by itself.
        using var login = LoginUse.Share(account);
        var plan = DesktopPlan(account, app);
        if (plan.AppUserModelId is { } id)
        {
            LeaveFolder();
            Apps.Activate(id, ActivationArguments(plan));
            return;
        }
        var start = StartInfo(plan);
        // Electron would otherwise log into, and hold open, the console that started it.
        start.Environment["ELECTRON_NO_ATTACH_CONSOLE"] = "1";
        KeepOutputToOurselves();
        using var process = Start(start);
    }

    /// Windows hands the folder we are in to the programs we open, and nobody can move or delete it while they run.
    /// In our own folder that kept an open Claude from letting an update of OmniGraft in.
    public static void LeaveFolder()
    {
        // A place that counts from the folder we are in has to stay the same one.
        if (Environment.GetEnvironmentVariable("OMNIGRAFT_HOME") is { Length: > 0 }) Environment.SetEnvironmentVariable("OMNIGRAFT_HOME", Files.Full(AccountStore.DefaultRoot));
        try { Environment.CurrentDirectory = RealHome; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            Environment.CurrentDirectory = Environment.SystemDirectory;
        }
    }

    /// Starts a program that lives on after this one, such as OmniGraft's window from its command.
    public static void Leave(string exe, params string[] arguments)
    {
        KeepOutputToOurselves();
        Process.Start(new ProcessStartInfo(exe, arguments))?.Dispose();
    }

    internal static void StartAndLeave(LaunchPlan plan)
    {
        KeepOutputToOurselves();
        Start(StartInfo(plan)).Dispose();
    }

    // The app would inherit a pipe that a script reads our output from, and the script would wait until the app closes.
    internal static void KeepOutputToOurselves()
    {
        const uint inherit = 1;
        foreach (var standard in new[] { -10, -11, -12 }) SetHandleInformation(GetStdHandle(standard), inherit, 0);
    }

    [DllImport("kernel32.dll")] private static extern nint GetStdHandle(int which);
    [DllImport("kernel32.dll")] private static extern bool SetHandleInformation(nint handle, uint mask, uint flags);

    // These choose who pays or where requests go. The rest of the family are preferences.
    private static readonly string[] ClaudeKeys =
        ["ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "ANTHROPIC_BASE_URL", "ANTHROPIC_CUSTOM_HEADERS", "CLAUDE_CODE_OAUTH_TOKEN"];

    /// What to know before opening an account, or null. Windows starts a packaged Claude with
    /// the person's saved variables, which can't be taken out as they are for the other apps.
    public static string? Warning(Account account) =>
        account.Provider == Provider.Claude && !account.IsDefault && Apps.FindDesktop(Provider.Claude)?.AppUserModelId is not null
            ? KeyWarning(SavedVariables())
            : account is { IsDefault: false, Provider: Provider.ChatGpt } ? CodexSandbox.Warning(account.HomeDir!, DefaultCodexHome) : null;

    internal static string? KeyWarning(IEnumerable<string> saved)
    {
        var found = ClaudeKeys.Intersect(saved, StringComparer.OrdinalIgnoreCase).ToList();
        return found.Count == 0 ? null
            : $"Windows has {string.Join(" and ", found)} saved for every program. Claude Code inside this Claude may use "
                + "that instead of the account. To prevent that, delete it in Windows' environment variable settings.";
    }

    /// Names only: the values can be secret.
    private static IEnumerable<string> SavedVariables()
    {
        foreach (var (root, path) in new[] { (Registry.CurrentUser, "Environment"),
                     (Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment") })
        {
            string[] names = [];
            try
            {
                using var key = root.OpenSubKey(path);
                names = key?.GetValueNames() ?? [];
            }
            // Not a reason to keep the account from opening.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
            foreach (var name in names) yield return name;
        }
    }

    /// The arguments as the single string that activation takes.
    public static string ActivationArguments(LaunchPlan plan) => string.Join(' ', plan.Arguments.Select(Quoted));

    // A backslash before the closing quote has to be doubled. No path has a quote inside it.
    private static string Quoted(string argument) => !argument.Contains(' ') ? argument
        : $"\"{argument}{new string('\\', argument.Length - argument.TrimEnd('\\').Length)}\"";

    internal static Process Start(ProcessStartInfo start)
    {
        try { return Process.Start(start) ?? throw new GraftException($"{Path.GetFileName(start.FileName)} didn't start."); }
        catch (Win32Exception e) { throw new GraftException($"{Path.GetFileName(start.FileName)} didn't start: {Files.Reason(e)}"); }
    }

    /// Runs the vendor's command in this console and returns its exit code. With what the person chose for the account, where that is meant.
    public static int Run(Account account, IReadOnlyList<string> args, AccountStarts? chosen = null)
    {
        account.RefuseIfOnlyRead();
        var exe = Apps.Cli(account.Provider);
        Prepare(account);
        using var login = LoginUse.Share(account);
        var start = StartInfo(TerminalPlan(account, exe, args, chosen, Console.Error.WriteLine));
        start.WorkingDirectory = Environment.CurrentDirectory;
        return WaitFor(start);
    }

    /// Runs a program in this terminal, with the same input, output and exit code.
    public static int HandOn(string program, IReadOnlyList<string> args) => WaitFor(new(program, args) { UseShellExecute = false });

    private static int WaitFor(ProcessStartInfo start)
    {
        ConsoleCancelEventHandler leaveToChild = (_, e) => e.Cancel = true;
        Console.CancelKeyPress += leaveToChild;
        try
        {
            using var process = Start(start);
            process.WaitForExit();
            return process.ExitCode;
        }
        finally { Console.CancelKeyPress -= leaveToChild; }
    }

    /// The variables go only to the vendor's command, never to the terminal or to anything else OmniGraft starts.
    internal static LaunchPlan TerminalPlan(Account account, string exe, IReadOnlyList<string> args, AccountStarts? chosen, Action<string> say)
    {
        if (chosen is null || !AccountStarts.Fits(account.Provider, args)) return CliPlan(account, exe, ForTerminal(account, args));
        var start = chosen.Load(account);
        var plan = CliPlan(account, exe, ForTerminal(account, AccountStarts.Together(account.Provider, args, start)));
        var environment = new Dictionary<string, string?>(plan.Environment, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in start.Variables)
            if (StartVariables.Problem(name) is null) environment[name] = value;
            else say($"{name} was left out, because it can change whose account is used.");
        return plan with { Environment = environment };
    }

    public static ProcessStartInfo StartInfo(LaunchPlan plan)
    {
        var start = new ProcessStartInfo(plan.Exe) { UseShellExecute = false, WorkingDirectory = RealHome };
        foreach (var arg in plan.Arguments) start.ArgumentList.Add(arg);
        foreach (var (name, value) in plan.Environment)
            if (value is null) start.Environment.Remove(name); else start.Environment[name] = value;
        return start;
    }
}
