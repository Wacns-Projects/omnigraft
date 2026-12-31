using System.ComponentModel;

namespace OmniGraft.Core;

/// <summary>Runs the command that is installed inside Linux on Windows as an account of this PC. The folder of the account stays where it is and Linux is told where, so that there is one login
/// and not two copies that sign each other out. For that reason it doesn't start while the account is in use in Windows.</summary>
public static class Linux
{
    /// Its variables for Linux are named in this one, each with how it is changed on the way: /p for a folder.
    private const string Passes = "WSLENV";
    /// So that the program that waits for Linux can be told from others of the person.
    internal const string Mark = "OMNIGRAFT_LINUX";
    private const int NotFound = 127;

    private static string Exe => Path.Combine(Environment.SystemDirectory, "wsl.exe");
    public static bool CanUse(Account account) => !account.LimitsOnly && !account.IsPlace && AppParts.HomeVariable(account.Provider) is not null;
    /// Only looks into the registry, as asking would start Linux.
    public static bool IsThere() => File.Exists(Exe) && Wsl.AnyInstalled();

    /// The shell is one of a sign-in and of a person, as many put the command's folder on the path only there.
    internal static LaunchPlan Plan(Account account, IEnumerable<StartVariable> variables, string? passed)
    {
        var (home, its) = (AppParts.HomeVariable(account.Provider)!, new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { [Mark] = "1" });
        its[home] = account.HomeDir ?? TokenRecords.Home(account);
        var names = new List<string> { home + "/p" };
        foreach (var one in variables.Where(v => StartVariables.Problem(v.Name, account) is null)) { its[one.Name] = one.Value; names.Add(one.Name); }
        its[Passes] = string.Join(':', (passed ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries).Where(p => names.All(n => !n.Split('/')[0].Equals(p.Split('/')[0], StringComparison.OrdinalIgnoreCase))).Concat(names));
        return new(Exe, ["--exec", "bash", "-lic", CommandOf(account.Provider)], its);
    }

    private static string CommandOf(Provider app) => app switch { Provider.Claude => "claude", Provider.ChatGpt => "codex", Provider.Kimi => "kimi", Provider.Grok => "grok", _ => throw new ArgumentOutOfRangeException(nameof(app)) };

    /// Why it can't start now, or null.
    public static string? Refusal(Account account)
    {
        if (!CanUse(account)) return Phrase.Of($"{Providers.Label(account.Provider)} can’t be used in Linux as an account of this PC.");
        if (!IsThere()) return Phrase.Of("There is no Linux on this PC. Install one with: wsl --install");
        try
        {
            if (AppParts.HasDesktop(account.Provider) && Running.Find(account) is not null) return Phrase.Of($"{Providers.Label(account.Provider)} is open as this account. Quit it first, as Windows and Linux can’t use one login at the same time.");
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
        return new RunningCommands.OneLook().Why(account.HomeDir ?? TokenRecords.Home(account));
    }

    /// In this terminal, until it ends.
    public static int Run(Account account, AccountStarts chosen, Action<string> say)
    {
        account.RefuseIfOnlyRead();
        if (Refusal(account) is { } why) throw new GraftException(why);
        var store = new AccountStore(AccountStore.DefaultRoot);
        if (chosen.Services.For(account, null) is { } its) throw new GraftException(Phrase.Of($"This account uses {its.Name}, which OmniGraft can’t start in Linux yet. Go back to its own sign-in first."));
        store.RefuseToOpen(account);
        ChatShares.BeforeOpening(store, account);
        SetupShare.BeforeOpening(store, account);
        using var login = LoginUse.Share(account);
        var start = Launcher.StartInfo(Plan(account, chosen.Load(account).Variables, Environment.GetEnvironmentVariable(Passes)));
        start.WorkingDirectory = Environment.CurrentDirectory;
        var code = Launcher.WaitFor(start);
        if (code == NotFound) say(Phrase.Of($"The command {CommandOf(account.Provider)} wasn’t found in Linux. Install it there first, as its maker describes."));
        return code;
    }
}
