using System.Collections;
using System.Diagnostics;

namespace OmniGraft.Core;

public static class Launcher
{
    /// Folders an Antigravity profile's own home folder links back to, so its
    /// agent keeps the person's keys and toolchains.
    public static readonly string[] SharedHomeFolders =
        [".ssh", ".gnupg", ".aws", ".azure", ".kube", ".docker", ".config", ".cargo", ".rustup", ".nuget",
         ".dotnet", ".m2", ".gradle", "go", "source", "Desktop", "Documents", "Downloads"];

    // Any of these would answer for the chosen account, or leak one app's session into another.
    private static readonly string[] Overrides =
        ["ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "ANTHROPIC_BASE_URL", "OPENAI_API_KEY", "GEMINI_API_KEY",
         "GOOGLE_API_KEY", "GOOGLE_APPLICATION_CREDENTIALS", "ELECTRON_RUN_AS_NODE", "CLAUDECODE"];
    private static readonly string[] OverridePrefixes = ["CLAUDE_", "CODEX_", "AGY_", "ANTIGRAVITY_", "JETSKI_"];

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
        new(exe, args, account.IsDefault ? new Dictionary<string, string?>() : Isolated(account));

    private static Dictionary<string, string?> Clean()
    {
        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in Overrides) env[name] = null;
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            var name = (string)entry.Key;
            if (OverridePrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)) && !DescribesMachine(name))
                env[name] = null;
        }
        return env;
    }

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

    public static void Prepare(Account account, string realHome)
    {
        if (account.IsDefault) return;
        if (account.Imported && !Directory.Exists(account.DataDir))
            throw new GraftException($"{account.DataDir} is missing. It belongs to the tool it was imported from.");
        Directory.CreateDirectory(account.DataDir!);
        Directory.CreateDirectory(account.HomeDir!);
        if (account.Provider != Provider.Antigravity) return;
        foreach (var folder in SharedHomeFolders)
        {
            var target = Path.Combine(realHome, folder);
            var link = Path.Combine(account.HomeDir!, folder);
            if (Directory.Exists(target) && !Path.Exists(link)) Files.CreateJunction(link, target);
        }
    }

    private static string RealHome => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// Opens the desktop app, or brings it forward if it is already open.
    public static void Open(Account account)
    {
        var app = Apps.RequireDesktop(account.Provider);
        Prepare(account, RealHome);
        var plan = DesktopPlan(account, app);
        if (plan.AppUserModelId is { } id)
        {
            Apps.Activate(id, string.Join(' ', plan.Arguments.Select(a => a.Contains(' ') ? $"\"{a}\"" : a)));
            return;
        }
        var start = StartInfo(plan);
        // Electron would otherwise log into, and hold open, the console that started it.
        start.Environment["ELECTRON_NO_ATTACH_CONSOLE"] = "1";
        using var process = Process.Start(start) ?? throw new GraftException("The app didn't start.");
    }

    /// Runs the vendor's command in this console and returns its exit code.
    public static int Run(Account account, IReadOnlyList<string> args)
    {
        var exe = Apps.Cli(account.Provider);
        Prepare(account, RealHome);
        var start = StartInfo(CliPlan(account, exe, args));
        start.WorkingDirectory = Environment.CurrentDirectory;
        ConsoleCancelEventHandler leaveToChild = (_, e) => e.Cancel = true;
        Console.CancelKeyPress += leaveToChild;
        try
        {
            using var process = Process.Start(start) ?? throw new GraftException("The command didn't start.");
            process.WaitForExit();
            return process.ExitCode;
        }
        finally { Console.CancelKeyPress -= leaveToChild; }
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
