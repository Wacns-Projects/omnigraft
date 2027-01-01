using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A terminal that is on this PC. The usual one has the key "".</summary>
internal sealed record TerminalApp(string Key, string Name, string Exe);

/// <summary>Finds the terminals and writes the line that starts one. What comes into a line is the path of our own command and plain words, never anything the person typed.</summary>
internal static class Terminals
{
    public const string Usual = "", Windows = "wt", Newer = "pwsh", Older = "powershell";

    public static string NameOf(string key) => key switch { Usual => Phrase.Of("Command Prompt"), Windows => "Windows Terminal", Newer => "PowerShell 7", Older => "Windows PowerShell", _ => Phrase.Of("The chosen terminal") };

    public static IReadOnlyList<TerminalApp> Find() => Find(Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetEnvironmentVariable("PATH") ?? "");

    /// Only looks whether the files are there. None of them is started for it.
    internal static IReadOnlyList<TerminalApp> Find(string system, string local, string programs, string path)
    {
        var store = Path.Combine(local, "Microsoft", "WindowsApps");
        var onPath = path.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim('"', ' ')).Where(p => Path.IsPathFullyQualified(p) && StartFolder.IsOnDrive(p));
        (string Key, IEnumerable<string> Files)[] known =
        [
            (Usual, [Path.Combine(system, "cmd.exe")]),
            (Windows, [Path.Combine(store, "wt.exe")]),
            (Newer, onPath.Select(p => Path.Combine(p, "pwsh.exe")).Prepend(Path.Combine(store, "pwsh.exe")).Prepend(Path.Combine(programs, "PowerShell", "7", "pwsh.exe"))),
            (Older, [Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe")]),
        ];
        return [.. known.Select(k => (k.Key, File: k.Files.FirstOrDefault(File.Exists))).Where(k => k.File is not null || k.Key == Usual).Select(k => new TerminalApp(k.Key, NameOf(k.Key), k.File ?? Path.Combine(system, "cmd.exe")))];
    }

    /// Never another one instead: its window would come as a surprise, and the setting would say something else.
    public static TerminalApp Chosen(string key, IReadOnlyList<TerminalApp> found) => found.FirstOrDefault(t => t.Key == key)
        ?? throw new GraftException(Phrase.Of($"{NameOf(key)} isn’t on this PC any more. Choose another terminal under Settings > Windows and updates."));

    /// For a terminal that OmniGraft shows itself. The newer one if it is there. The one from the Store is only a link, which Windows follows by itself.
    public static ProcessStartInfo PowerShell(IReadOnlyList<TerminalApp> found, string folder) =>
        (found.FirstOrDefault(t => t.Key == Newer) ?? found.FirstOrDefault(t => t.Key == Older)) is { } its ? Inside(new(its.Exe) { WorkingDirectory = folder, ArgumentList = { "-NoLogo" } })
            : throw new GraftException(Phrase.Of("PowerShell wasn’t found on this PC."));

    /// A program could take the variables of the terminal that OmniGraft itself was started from for those of this one.
    internal static ProcessStartInfo Inside(ProcessStartInfo plan)
    {
        plan.UseShellExecute = false;
        foreach (var name in new[] { "WT_SESSION", "WT_PROFILE_ID", "TERM_PROGRAM", "TERM_PROGRAM_VERSION" }) plan.Environment.Remove(name);
        return plan;
    }

    public static ProcessStartInfo Line(TerminalApp terminal, string tool, string run, string folder) => terminal.Key switch
    {
        Usual => ForCmd(terminal.Exe, tool, run, folder),
        Windows => ForWindowsTerminal(terminal.Exe, tool, run, folder),
        _ => ForPowerShell(terminal.Exe, tool, run, folder),
    };

    // The pause keeps an error readable; without one the window closes with the command.
    private static ProcessStartInfo ForCmd(string exe, string tool, string run, string folder)
    {
        // It would put in the value, also between quotes, and there is no sign against it.
        if (Environment.ExpandEnvironmentVariables(tool) != tool) throw new GraftException(Phrase.Of("The Command Prompt can’t start a program from a folder with the name of a variable in it. Choose another terminal under Settings > Windows and updates."));
        return new(exe, $"/d /c \"\"{tool}\" {run} || pause\"") { UseShellExecute = true, WorkingDirectory = folder };
    }

    /// The folder is set again behind the person's profile, which can go elsewhere.
    private static ProcessStartInfo ForPowerShell(string exe, string tool, string run, string folder) => new(exe)
    {
        UseShellExecute = true, WorkingDirectory = folder,
        ArgumentList = { "-NoLogo", "-Command", $"try {{ {CommandTool.InPowerShell(tool, run, folder)}; $failed = $LASTEXITCODE }} catch {{ $_; $failed = 1 }}; if ($failed) {{ cmd.exe /d /c pause }}" },
    };

    /// Our command runs in it without a shell. A tab of a command that fails stays open by itself.
    /// The new tab gets its variables from the terminal and not from us, and Windows Terminal puts in the value of a variable that is named between two %.
    private static ProcessStartInfo ForWindowsTerminal(string exe, string tool, string run, string folder)
    {
        if (Environment.GetEnvironmentVariable("OMNIGRAFT_HOME") is { Length: > 0 })
            throw new GraftException(Phrase.Of("This OmniGraft uses a folder of its own, which Windows Terminal wouldn’t pass on. Choose another terminal under Settings > Windows and updates."));
        if (Regex.IsMatch(tool, "%.+%")) throw new GraftException(Phrase.Of("Windows Terminal can’t start a program from a folder with % in its name. Choose another terminal under Settings > Windows and updates."));
        var start = new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = folder };
        foreach (var part in new[] { "new-tab", "--startingDirectory", folder, tool }.Concat(run.Split(' '))) start.ArgumentList.Add(Unsplit(part));
        return start;
    }

    /// Windows Terminal begins another command at each ; without a backslash before it, also between quotes.
    private static string Unsplit(string part) => part.Replace(";", @"\;");
}

/// <summary>Opens every terminal of OmniGraft, so that all of them follow what the person chose.</summary>
internal sealed class TerminalOpener(AccountStore store, Func<Account, string> tool)
{
    public Func<IReadOnlyList<TerminalApp>> Find { get; init; } = Terminals.Find;
    public Action<ProcessStartInfo> Start { get; init; } = start => Process.Start(start)?.Dispose();
    /// Throws when nothing may start as this account now.
    public Action<Account> Refuse { get; init; } = _ => { };
    public Func<string, string?> Ours { get; init; } = Environment.GetEnvironmentVariable;
    /// What a new tab of Windows Terminal gets.
    public Func<string, string?> SavedInWindows { get; init; } = name => Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User) ?? Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.Machine);
    private AccountStarts Starts { get; } = new(store.Root);
    public string Home { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public string Key { get => TerminalChoice.Load(store.Root).Terminal; set => TerminalChoice.Change(store.Root, c => c with { Terminal = value }); }
    public IReadOnlyList<string> Folders => TerminalChoice.Load(store.Root).Folders;
    public void ForgetFolders() => TerminalChoice.Change(store.Root, c => c with { Folders = [] });
    public AccountStart StartOf(Account account) => Starts.Look(account);
    public void SaveStart(Account account, AccountStart start)
    {
        if (!store.WhileListed(account, () => Starts.Save(account, start))) throw new GraftException(Phrase.Of("This account was removed meanwhile, so nothing was saved."));
    }

    /// In the folder of the account, or in another one just this time, which is then offered again.
    public void Open(Account account, string? folder = null)
    {
        var there = folder ?? Starts.Look(account).Folder;
        Open(tool(account), CommandTool.Run(account, [], null), there.Length == 0 && folder is null ? null : there, account);
        if (folder is null) return;
        try { TerminalChoice.Change(store.Root, c => c.With(folder)); }
        // The terminal is open. Whoever reads that it isn't opens a second one.
        catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { }
    }

    /// For a terminal that OmniGraft shows itself: our command alone, with no shell around it. It gets our variables, so no folder is lost on the way.
    public ProcessStartInfo Plan(Account account, string? folder = null)
    {
        var there = folder ?? Starts.Look(account).Folder;
        var isOwn = there.Length == 0 && folder is null;
        if (!isOwn) Check(there);
        Check([account]);
        var plan = new ProcessStartInfo(tool(account)) { WorkingDirectory = isOwn ? Home : there };
        foreach (var word in CommandTool.Run(account, [], null).Split(' ')) plan.ArgumentList.Add(word);
        return Terminals.Inside(plan);
    }

    /// The app's own remote control, which runs in that terminal.
    public void OpenRemote(Account account, string folder) => Open(tool(account), CommandTool.Run(account, AppParts.RemoteControl(account.Provider), null), folder, account);

    /// With what is written in a link, and nothing of what the person chose for the account: a website must not start it with their options.
    public void Open(Account account, TerminalLink link)
    {
        var run = CommandTool.Run(account, link);
        if (Key == Terminals.Usual && run.Length > MostForCmd) throw new GraftException(Phrase.Of("The prompt in this link is too long for the Command Prompt. Choose another terminal under Settings > Windows and updates."));
        Open(tool(account), run, link.FolderFor(account), account);
    }

    /// It would cut a longer line, and the prompt with it.
    private const int MostForCmd = 7500;
    /// The command of an app that can be given a prompt, or why there is none.
    public Func<Provider, string> Program { get; init; } = ToolHelp.ProgramOf;

    /// With a text about a tool, which the assistant gets at once, and the level that asks before changes. Nothing of what the person chose for the account’s terminals goes along.
    public void AskAbout(Account account, string prompt)
    {
        if (ToolHelp.WhyNot(account, prompt) is { } why) throw new GraftException(why);
        // Said here rather than in a terminal.
        _ = Program(account.Provider);
        var run = CommandTool.Ask(account, prompt);
        if (Key == Terminals.Usual && run.Length > MostForCmd) throw new GraftException(Phrase.Of("This text is too long for the Command Prompt. Make it shorter, or choose another terminal under Settings > Windows and updates."));
        Open(tool(account), run, null, account);
    }

    /// No account, so there is none that could be refused.
    public void OpenTemporary(Provider app, string folder)
    {
        // Said here rather than in a terminal.
        _ = Apps.Cli(app);
        Open(tool(Account.Default(app)), CommandTool.Temporary(app), folder);
    }

    public void SignIn(Account account, string? region = null) => Open(tool(account), CommandTool.Login(account, region), null, account);

    /// Said here rather than in a terminal.
    public void OpenLinux(Account account)
    {
        if (Linux.Refusal(account) is { } why) throw new GraftException(why);
        var there = Starts.Look(account).Folder;
        Open(tool(account), CommandTool.InLinux(account), there.Length == 0 ? null : there, account);
    }

    public void Resume(Chat chat, string? folder = null, bool copy = false, Account? signer = null)
    {
        var all = store.All();
        var account = ChatResume.Current(chat, all);
        var there = FolderOf(chat, folder);
        if (signer is not null)
        {
            signer = ChatResume.Current(signer, all);
            // Said here rather than in a terminal.
            _ = ChatResume.FromAnywhere(account, chat.Id, signer);
            Open(tool(signer), CommandTool.Run(account, [], chat.Id, signer: signer), there, account, signer);
            return;
        }
        Open(tool(account), CommandTool.Run(account, ChatResume.Arguments(chat), !copy && ChatResume.IsKeptUnder(chat, there) ? null : chat.Id, copy), there, account);
    }

    /// Looked at again, because the folder may be gone by now.
    public static string FolderOf(Chat chat, string? chosen = null) => ChatResume.Of(chat, chosen) is var can && can.Refusal is { } why ? throw new GraftException(why) : can.Folder;

    /// Without a folder in the person's own one, which isn't judged: Windows says where it is, and nobody chose it here.
    private void Open(string program, string run, string? folder, params Account[] whose)
    {
        if (folder is not null) Check(folder);
        Check(whose);
        var terminal = Terminals.Chosen(Key, Find());
        // The command would silently use another account than the one shown here.
        if (terminal.Key == Terminals.Windows && whose.Select(a => Launcher.LostHome(a, Ours, SavedInWindows)).FirstOrDefault(n => n is not null) is { } name)
            throw new GraftException(Phrase.Of($"This OmniGraft was started with another {name} than the one saved in Windows, which Windows Terminal wouldn’t pass on. Choose another terminal under Settings > Windows and updates."));
        Start(Terminals.Line(terminal, program, run, folder ?? Home));
    }

    private static void Check(string folder) { if (StartFolder.Problem(folder) is { } problem) throw new GraftException($"{problem} {Phrase.Of("No terminal was opened.")}"); }
    /// Otherwise only the terminal would say it.
    private void Check(Account[] whose) { foreach (var account in whose) { store.RefuseToOpen(account); Refuse(account); } }
}
