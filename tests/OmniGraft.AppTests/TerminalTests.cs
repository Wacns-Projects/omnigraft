using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>The lines that start a terminal. The shells are real and run hidden with a stand-in for our command. Windows Terminal is never started.</summary>
public sealed class TerminalTests : IDisposable
{
    private const string AnId = "0b7f8a52-3c1d-4f7e-9a55-1c2d3e4f5a6b";
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    private readonly AccountStore store;
    private readonly List<ProcessStartInfo> started = [];
    private readonly string? home = Environment.GetEnvironmentVariable("OMNIGRAFT_HOME");

    public TerminalTests()
    {
        store = new(Path.Combine(root, "store"));
        // GitHub's PC has one, and Windows Terminal is refused with it.
        Environment.SetEnvironmentVariable("OMNIGRAFT_HOME", null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("OMNIGRAFT_HOME", home);
        Directory.Delete(root, true);
    }

    private static readonly IReadOnlyList<TerminalApp> Shells = [.. Terminals.Find().Where(t => t.Key != Terminals.Windows)];
    private static readonly TerminalApp Wt = new(Terminals.Windows, "Windows Terminal", @"X:\never\wt.exe");

    /// The same line, but hidden and with its output here.
    private static string[] Run(ProcessStartInfo start)
    {
        Assert.NotEqual("wt.exe", Path.GetFileName(start.FileName), StringComparer.OrdinalIgnoreCase);
        // What is in the profile of whoever runs the tests is no part of them.
        if (start.ArgumentList.Count > 0) { start.ArgumentList.Insert(0, "-NoProfile"); start.ArgumentList.Insert(1, "-NonInteractive"); }
        (start.UseShellExecute, start.RedirectStandardOutput, start.RedirectStandardError, start.RedirectStandardInput, start.CreateNoWindow) = (false, true, true, true, true);
        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        var text = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    }

    /// Says what it was given, and leaves a mark where it was started.
    private string Tool(string folder)
    {
        var tool = Path.Combine(Directory.CreateDirectory(Path.Combine(root, folder)).FullName, "omnigraft.cmd");
        File.WriteAllText(tool, "@echo given %*\r\n@copy nul started-here.txt >nul\r\n");
        return tool;
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("it's & calc")]
    [InlineData("50% ^ (new) !x!")]
    [InlineData("a;b ; calc")]
    [InlineData("$HOME `n $(calc)")]
    [InlineData("‘curly’ [ab] , =")]
    public void EveryShellStartsTheRightProgramInTheRightFolder(string name)
    {
        Assert.Contains(Shells, t => t.Key == Terminals.Usual);
        Assert.Contains(Shells, t => t.Key == Terminals.Older);
        var tool = Tool("tool " + name);
        var folder = Directory.CreateDirectory(Path.Combine(root, "work " + name)).FullName;
        foreach (var shell in Shells)
            // A backslash at the end must not swallow what comes after it.
            foreach (var there in new[] { folder, folder + @"\" })
            {
                Assert.Equal(["given run claude work"], Run(Terminals.Line(shell, tool, "run claude work", there)));
                var mark = Path.Combine(folder, "started-here.txt");
                Assert.True(File.Exists(mark), shell.Name);
                File.Delete(mark);
            }
    }

    /// The text has every sign that a shell could take for its own, and comes out as it was.
    [Theory]
    [InlineData("say \"hi\" & calc | %PATH% ^ ; $(calc) `n 'x' <> !x!")]
    [InlineData("first\r\nsecond \\")]
    [InlineData("It’s “curly” – ~~~ ÿÿÿ 😀")]
    public void ATextForAnAssistantIsOneWordInEveryShell(string prompt)
    {
        var run = CommandTool.Ask(store.Add(Provider.Claude, "work"), prompt);
        var tool = Tool("tool");
        var folder = Directory.CreateDirectory(Path.Combine(root, "work")).FullName;
        foreach (var shell in Shells)
        {
            var words = Assert.Single(Run(Terminals.Line(shell, tool, run, folder))).Split(' ');
            Assert.Equal(["given", "repair-tool", "claude", "work"], words[..^1]);
            Assert.Equal(prompt, ToolHelp.Read(words[^1]));
        }
        Assert.Single(AsWindowsTerminalReads(Terminals.Line(Wt, tool, run, folder)));
    }

    /// Our command finds the account by the same words as in an ordinary terminal.
    [Fact]
    public void ATextGoesToTheAccountThatWasChosen()
    {
        foreach (var account in new[] { store.Add(Provider.Claude, "work"), Account.Default(Provider.Claude), Account.Default(Provider.ChatGpt) })
        {
            var (asked, usual) = (CommandTool.Ask(account, "Look at it.").Split(' '), CommandTool.Run(account, [], null).Split(' '));
            Assert.Equal(usual[1..], asked[1..^1]);
            Assert.Equal(4, asked.Length);
            var found = store.Find(account.Provider, asked[2]);
            Assert.Equal((account.Provider, account.Name, account.IsDefault), (found.Provider, found.Name, found.IsDefault));
        }
    }

    [Fact]
    public void NoTerminalOpensForATextThatCannotBeGiven()
    {
        var work = store.Add(Provider.Claude, "work");
        var opener = new TerminalOpener(store, _ => @"X:\omnigraft.exe") { Find = () => [Cmd], Start = started.Add, Home = root, Program = _ => "" };
        Assert.Throws<GraftException>(() => opener.AskAbout(work, "/login now"));
        // Longer in plain signs than the Command Prompt takes.
        Assert.Contains("Command Prompt", Assert.Throws<GraftException>(() => opener.AskAbout(work, "a " + new string('é', 3900))).Message);
        var gone = new TerminalOpener(store, _ => @"X:\omnigraft.exe") { Find = () => [Cmd], Start = started.Add, Program = _ => throw new GraftException("It is a script.") };
        Assert.Equal("It is a script.", Assert.Throws<GraftException>(() => gone.AskAbout(work, "Look at it.")).Message);
        Assert.Empty(started);
        opener.AskAbout(work, "Look at it.");
        Assert.Single(started);
    }

    [Fact]
    public void AShellWhoseFolderIsGoneStartsNothing()
    {
        var tool = Tool("tool");
        foreach (var shell in Shells.Where(s => s.Key != Terminals.Usual))
        {
            var start = Terminals.Line(shell, tool, "run claude work", Path.Combine(root, "gone"));
            start.WorkingDirectory = root;
            Assert.DoesNotContain(Run(start), l => l.StartsWith("given"));
        }
        Assert.False(File.Exists(Path.Combine(root, "started-here.txt")));
    }

    [Fact]
    public void AFailureStaysOnScreen()
    {
        var tool = Tool("tool");
        File.WriteAllText(tool, "@echo failed\r\n@exit /b 3\r\n");
        foreach (var shell in Shells) Assert.True(Run(Terminals.Line(shell, tool, "run claude work", root)).Length > 1, shell.Name + " closed at once");
        File.WriteAllText(tool, "@echo worked\r\n");
        foreach (var shell in Shells) Assert.Equal(["worked"], Run(Terminals.Line(shell, tool, "run claude work", root)));
    }

    /// As Windows Terminal reads its line, from its public source: another command begins at each ; without a backslash before it (AppCommandlineArgs.cpp),
    /// and \; becomes ; in what is left (Commandline.cpp).
    private static List<List<string>> AsWindowsTerminalReads(ProcessStartInfo start)
    {
        var commands = new List<List<string>> { new() };
        foreach (var argument in start.ArgumentList)
        {
            var rest = argument;
            while (Regex.Match(rest, @"^;|[^\\];") is { Success: true } end)
            {
                var at = end.Index + end.Length - 1;
                if (at > 0) commands[^1].Add(rest[..at]);
                commands.Add([]);
                rest = rest[(at + 1)..];
            }
            if (rest.Length > 0) commands[^1].Add(rest);
        }
        return [.. commands.Select(c => c.Select(a => a.Replace(@"\;", ";")).ToList())];
    }

    [Theory]
    [InlineData(@"C:\plain")]
    [InlineData(@"C:\a; calc")]
    [InlineData(@"C:\;calc;b;")]
    [InlineData(@"C:\a & b\it's 50%^$x`n\")]
    [InlineData(@"C:\")]
    public void WindowsTerminalGetsOneCommand(string folder)
    {
        const string tool = @"C:\my; tools\omnigraft.exe";
        var start = Terminals.Line(Wt, tool, "run claude work -- --resume " + AnId, folder);
        Assert.Equal(["new-tab", "--startingDirectory", folder, tool, "run", "claude", "work", "--", "--resume", AnId], Assert.Single(AsWindowsTerminalReads(start)));
        Assert.Equal((Wt.Exe, ""), (start.FileName, start.Arguments));
    }

    [Fact]
    public void WindowsTerminalIsRefusedWhereItWouldStartSomethingElse()
    {
        Assert.Throws<GraftException>(() => Terminals.Line(Wt, @"C:\%PATH%\omnigraft.exe", "run claude work", @"C:\"));
        Assert.Throws<GraftException>(() => Terminals.Line(Shells[0], @"C:\%PATH%\omnigraft.exe", "run claude work", @"C:\"));
        var before = Environment.GetEnvironmentVariable("OMNIGRAFT_HOME");
        try
        {
            Environment.SetEnvironmentVariable("OMNIGRAFT_HOME", root);
            Assert.Contains("folder of its own", Assert.Throws<GraftException>(() => Terminals.Line(Wt, @"C:\omnigraft.exe", "run claude work", @"C:\")).Message);
        }
        finally { Environment.SetEnvironmentVariable("OMNIGRAFT_HOME", before); }
    }

    [Fact]
    public void OnlyTerminalsThatAreThereAreFound()
    {
        Assert.Equal([Terminals.Usual], Terminals.Find(root, root, root, $@"relative;\\nowhere.invalid\x;{root}").Select(t => t.Key));
        void Put(params string[] parts) { var file = Path.Combine([root, .. parts]); Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, ""); }
        Put("pwsh.exe");
        Put("Microsoft", "WindowsApps", "wt.exe");
        Put("WindowsPowerShell", "v1.0", "powershell.exe");
        Assert.Equal([Terminals.Usual, Terminals.Windows, Terminals.Newer, Terminals.Older], Terminals.Find(root, root, root, root).Select(t => t.Key));
    }

    [Fact]
    public void Nothing_opens_as_an_account_that_may_not_start_now()
    {
        var (work, other) = (store.Add(Provider.Claude, "busy"), store.Add(Provider.Claude, "free"));
        var opener = new TerminalOpener(store, _ => @"X:\omnigraft.exe") { Find = () => [Cmd], Start = started.Add, Refuse = a => { if (a.Name == "busy") throw new GraftException("Its page is on."); } };
        foreach (var start in new Action[] { () => opener.Open(work), () => opener.Open(work, root), () => opener.SignIn(work) })
            Assert.Equal("Its page is on.", Assert.Throws<GraftException>(start).Message);
        Assert.Empty(started);
        opener.Open(other);
        Assert.Single(started);
    }

    [Fact]
    public void A_link_opens_a_terminal_in_its_folder_and_only_with_plain_signs()
    {
        var work = store.Add(Provider.Claude, "work");
        var folder = Directory.CreateDirectory(Path.Combine(root, "a project")).FullName;
        var opener = Opener(Cmd, Pwsh);
        opener.SaveStart(work, new() { Folder = root });
        opener.Open(work, TerminalLink.Read($"claude-cli://open?cwd={Uri.EscapeDataString(folder)}&q=a%22%20%26%20calc%20%25PATH%25")!);
        var line = Assert.Single(started);
        Assert.Equal(folder, line.WorkingDirectory);
        Assert.Contains("run claude work -- --deep-link-origin --prefill-b64=", line.Arguments);
        Assert.DoesNotContain("calc", line.Arguments);
        // Without a folder it is the person's own one, not that of the account: a website doesn't start it with what was chosen there.
        opener.Open(work, TerminalLink.Read("claude-cli://open")!);
        Assert.NotEqual(root, started[1].WorkingDirectory);
        Assert.Contains("isn’t there any more", Assert.Throws<GraftException>(() => opener.Open(work, TerminalLink.Read($"claude-cli://open?cwd={Uri.EscapeDataString(Path.Combine(root, "gone"))}")!)).Message);
        // The Command Prompt would cut it.
        var longest = TerminalLink.Read("claude-cli://open?q=" + string.Concat(Enumerable.Repeat("%D9%85", 5000)))!;
        Assert.Contains("too long", Assert.Throws<GraftException>(() => opener.Open(work, longest)).Message);
        Assert.Equal(2, started.Count);
        opener.Key = Pwsh.Key;
        opener.Open(work, longest);
        Assert.Contains("--deep-link-origin", started[2].ArgumentList.Last());
    }

    private TerminalOpener Opener(params TerminalApp[] found) => new(store, _ => @"X:\omnigraft.exe") { Find = () => found, Start = started.Add };
    private static readonly TerminalApp Cmd = new("", "Command Prompt", @"X:\cmd.exe"), Pwsh = new("pwsh", "PowerShell 7", @"X:\pwsh.exe");

    [Fact]
    public void EveryTerminalFollowsTheChoice()
    {
        var work = store.Add(Provider.Claude, "work");
        var other = store.Add(Provider.Claude, "other");
        var folder = Directory.CreateDirectory(Path.Combine(root, "project")).FullName;
        var record = Path.Combine(work.HomeDir!, "projects", Regex.Replace(folder, "[^A-Za-z0-9]", "-"), AnId + ".jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(record)!);
        File.WriteAllText(record, "{}\n");
        var chat = new Chat(work, AnId, record, "", folder, default);
        foreach (var chosen in new[] { Pwsh, Cmd })
        {
            var opener = Opener(Cmd, Pwsh);
            opener.Key = chosen.Key;
            started.Clear();
            opener.Open(work);
            opener.Open(work, folder);
            opener.SignIn(work);
            opener.Resume(chat);
            opener.Resume(chat, root);
            opener.Resume(chat, copy: true);
            opener.Resume(chat, signer: other);
            Assert.Equal(7, started.Count);
            Assert.All(started, s => Assert.Equal(chosen.Exe, s.FileName));
            string Said(int i) => started[i].Arguments + string.Join(' ', started[i].ArgumentList);
            string[] wanted = ["run claude work", "run claude work", "login claude work", $"run claude work -- --resume {AnId}", $"resume claude work {AnId}", $"resume claude work {AnId} --copy", $"resume claude work {AnId} --as other"];
            for (var i = 0; i < 7; i++) Assert.Contains(wanted[i], Said(i));
            Assert.Equal([folder, folder, root, folder, folder], new[] { 1, 3, 4, 5, 6 }.Select(i => started[i].WorkingDirectory));
        }
    }

    [Fact]
    public void ATerminalThatIsGoneIsntReplacedByAnother()
    {
        var work = store.Add(Provider.Claude, "work");
        Opener(Cmd, Pwsh).Key = "pwsh";
        var problem = Assert.Throws<GraftException>(() => Opener(Cmd).Open(work)).Message;
        Assert.Contains("PowerShell 7 isn’t on this PC any more", problem);
        Assert.Throws<GraftException>(() => Opener(Cmd).SignIn(work));
        Assert.Empty(started);
    }

    [Fact]
    public void WindowsTerminalIsRefusedWhereItWouldUseAnotherAccount()
    {
        var work = store.Add(Provider.Claude, "work");
        var own = Account.Default(Provider.Claude);
        var folder = Directory.CreateDirectory(Path.Combine(root, "claude-b")).FullName;
        var record = Path.Combine(work.HomeDir!, "projects", Regex.Replace(folder, "[^A-Za-z0-9]", "-"), AnId + ".jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(record)!);
        File.WriteAllText(record, "{}\n");
        var chat = new Chat(work, AnId, record, "", folder, default);
        TerminalOpener With(string? ours, string? saved, params TerminalApp[] found) => new(store, _ => @"X:\omnigraft.exe") { Find = () => found, Start = started.Add, Ours = n => n == "CLAUDE_CONFIG_DIR" ? ours : null, SavedInWindows = n => n == "CLAUDE_CONFIG_DIR" ? saved : null };
        var opener = With(folder, null, Cmd, Wt);
        opener.Key = "wt";
        foreach (var start in new Action[] { () => opener.Open(own), () => opener.SignIn(own), () => opener.Resume(chat, signer: own) })
            Assert.Contains("another CLAUDE_CONFIG_DIR", Assert.Throws<GraftException>(start).Message);
        Assert.Empty(started);
        opener.Open(work);
        opener.Resume(chat);
        With(folder, folder, Cmd, Wt).Open(own);
        Assert.Equal(3, started.Count);
        // Others hand on what we have.
        opener.Key = "";
        opener.Open(own);
        Assert.Equal(4, started.Count);
    }

    [Fact]
    public void ThePersonsOwnFolderIsntJudged()
    {
        var work = store.Add(Provider.Claude, "work");
        const string home = @"\\nowhere.invalid\users\ann";
        var opener = new TerminalOpener(store, _ => @"X:\omnigraft.exe") { Find = () => [Cmd], Start = started.Add, Home = home };
        opener.Open(work);
        opener.SignIn(work);
        Assert.Equal([home, home], started.Select(s => s.WorkingDirectory));
        Assert.Contains("No terminal was opened", Assert.Throws<GraftException>(() => opener.Open(work, home)).Message);
    }

    [Fact]
    public void NoTerminalOpensForAnAccountThatIsErasedOrRemoved()
    {
        var work = store.Add(Provider.Claude, "work");
        var opener = Opener(Cmd);
        var erasing = new EraseWork(store, 1, 0, _ => { }, () => new(_ => false, _ => null, _ => null, _ => new("T:", 1L << 40, 0, new HashSet<string>())));
        Assert.Contains("erasing", Assert.Throws<GraftException>(() => opener.Open(work)).Message);
        Assert.Contains("erasing", Assert.Throws<GraftException>(() => opener.SignIn(work)).Message);
        opener.Open(Account.Default(Provider.Claude));
        Assert.Single(started);
        erasing.Over();
        opener.Open(work);
        store.Remove(work, deleteData: false);
        Assert.Contains("isn’t in the list", Assert.Throws<GraftException>(() => opener.Open(work)).Message);
        Assert.Equal(2, started.Count);
    }

    [Fact]
    public void ATerminalThatOpenedIsNoFailureWhenItsFolderCantBeKept()
    {
        var work = store.Add(Provider.Claude, "work");
        var opener = Opener(Cmd);
        opener.Key = "";
        var file = new FileInfo(Path.Combine(store.Root, "terminal.json")) { IsReadOnly = true };
        try { opener.Open(work, root); }
        finally { file.IsReadOnly = false; }
        Assert.Single(started);
        Assert.Empty(opener.Folders);
    }

    [Fact]
    public void OptionsOfARemovedAccountArentSavedInSilence()
    {
        var work = store.Add(Provider.Claude, "work");
        store.Remove(Provider.Claude, "work", deleteData: false);
        Assert.Contains("removed meanwhile", Assert.Throws<GraftException>(() => Opener(Cmd).SaveStart(work, new() { Options = "--verbose" })).Message);
    }

    [Fact]
    public void ATerminalStartsInTheFolderOfItsAccountOrNotAtAll()
    {
        var work = store.Add(Provider.Claude, "work");
        var folder = Directory.CreateDirectory(Path.Combine(root, "project")).FullName;
        var opener = Opener(Cmd);
        opener.Open(work);
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), started[^1].WorkingDirectory);
        opener.SaveStart(work, new() { Folder = folder, Options = "--model secret-model", Variables = [new("MY_VALUE", "secret-1")] });
        opener.Open(work);
        Assert.Equal(folder, started[^1].WorkingDirectory);
        // Nothing the person typed is in the line, nor in the variables of the terminal.
        Assert.DoesNotContain("secret", started[^1].Arguments);
        Assert.DoesNotContain("MY_VALUE", started[^1].Arguments);
        Assert.True(started[^1].UseShellExecute);
        Assert.Empty(opener.Folders);
        opener.Open(work, root);
        Assert.Equal([root], opener.Folders);
        Assert.Equal(3, started.Count);
        Directory.Delete(folder);
        Assert.Contains("isn’t there any more", Assert.Throws<GraftException>(() => opener.Open(work)).Message);
        Assert.Throws<GraftException>(() => opener.Open(work, folder));
        Assert.Throws<GraftException>(() => opener.Open(work, ""));
        Assert.Equal(3, started.Count);
        Assert.Equal([root], opener.Folders);
        opener.ForgetFolders();
        Assert.Empty(opener.Folders);
    }
}
