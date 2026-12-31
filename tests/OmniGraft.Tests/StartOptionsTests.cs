using System.Diagnostics;
using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class StartOptionsTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    private readonly AccountStarts starts;
    private readonly Account work;
    public StartOptionsTests()
    {
        store = new(temp.At("store"));
        starts = new(store.Root);
        work = store.Add(Provider.Claude, "work");
    }
    public void Dispose() => temp.Dispose();

    private string Saved => Path.Combine(store.Root, "starts.json");
    private static readonly string PowerShell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
    private LaunchPlan PlanFor(Account account, params string[] args) => Launcher.TerminalPlan(account, PowerShell, args, starts, said.Add);
    private readonly List<string> said = [];

    /// Starts a real program that only says what it was given. Nothing of the vendors runs.
    private string[] Tell(LaunchPlan plan, params string[] names)
    {
        var script = temp.At("tell.ps1");
        File.WriteAllText(script, "[Console]::OutputEncoding = New-Object Text.UTF8Encoding $false\r\n[Environment]::GetCommandLineArgs() | Select-Object -Skip 6 | ForEach-Object { \"arg $_\" }\r\n"
            + string.Concat(names.Select(n => $"\"{n} $([Environment]::GetEnvironmentVariable('{n}'))\"\r\n")), Encoding.UTF8);
        var start = Launcher.StartInfo(plan);
        foreach (var (word, i) in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script }.Select((w, i) => (w, i))) start.ArgumentList.Insert(i, word);
        (start.RedirectStandardOutput, start.RedirectStandardInput, start.CreateNoWindow, start.StandardOutputEncoding) = (true, true, true, Encoding.UTF8);
        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        var text = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
    }

    /// Only what begins with a line is an option. The second letter of a value says nothing.
    [Theory]
    [InlineData(Provider.Grok, "-m grok")]
    [InlineData(Provider.Grok, "--model grok-code --cwd src")]
    [InlineData(Provider.Grok, "--rules ask")]
    [InlineData(Provider.Kimi, "--add-dir src")]
    [InlineData(Provider.Kimi, "-m ACE")]
    [InlineData(Provider.Kimi, "-m by")]
    public void The_value_of_an_option_is_not_taken_for_a_short_option(Provider app, string text)
    {
        var its = StartOptions.Of(app, text);
        Assert.Null(its.Problem);
        Assert.Null(its.Warning);
        Assert.Equal(text.Split(' '), its.Arguments);
        // The short ones themselves are still recognised.
        Assert.Contains("chooses a conversation", StartOptions.Of(app, "-r").Problem);
        Assert.Contains("chooses a conversation", StartOptions.Of(app, text + " -c").Problem);
    }

    [Fact]
    public void WhatIsTypedReachesTheCommandAsItIs()
    {
        starts.Save(work, new() { Options = """--add-dir "C:\a b\\" --x "say \"hi\" & calc" --y=100%PATH%^ --z ;calc;$HOME`n|<>'""", Variables = [new("MY_VALUE", "a & b %PATH% \"q\" $x `n;^")] });
        string[] typed = ["--add-dir", @"C:\a b\", "--x", "say \"hi\" & calc", "--y=100%PATH%^", "--z", ";calc;$HOME`n|<>'"];
        var plan = PlanFor(work);
        Assert.Equal(typed, plan.Arguments);
        Assert.Equal([.. typed.Select(a => "arg " + a), "MY_VALUE a & b %PATH% \"q\" $x `n;^"], Tell(plan, "MY_VALUE"));
        Assert.Equal("""claude --add-dir 'C:\a b\' --x 'say "hi" & calc' '--y=100%PATH%^' --z ';calc;$HOME`n|<>'''""", AccountStarts.Preview(work, starts.Look(work)));
    }

    [Fact]
    public void VariablesReachOnlyTheCommandOfThatAccount()
    {
        var other = store.Add(Provider.Claude, "other");
        starts.Save(work, new() { Options = "--verbose", Variables = [new("MY_VALUE", "secret-1")] });
        Assert.Equal("secret-1", PlanFor(work).Environment["MY_VALUE"]);
        Assert.Equal(work.HomeDir, PlanFor(work).Environment["CLAUDE_CONFIG_DIR"]);
        Assert.False(PlanFor(other).Environment.ContainsKey("MY_VALUE"));
        Assert.Empty(PlanFor(other).Arguments);
        // What reads usage or a version, and what signs in, says nothing about them.
        Assert.False(Launcher.CliPlan(work, "claude.exe", []).Environment.ContainsKey("MY_VALUE"));
        Assert.False(Launcher.TerminalPlan(work, "claude.exe", [], null, said.Add).Environment.ContainsKey("MY_VALUE"));
        Assert.Null(Environment.GetEnvironmentVariable("MY_VALUE"));
    }

    [Fact]
    public void ConversationsThatGoOnGetTheOptionsAndOtherArgumentsStandAlone()
    {
        const string id = "0b7f8a52-3c1d-4f7e-9a55-1c2d3e4f5a6b";
        var codex = store.Add(Provider.ChatGpt, "code");
        starts.Save(work, new() { Options = "--verbose", Variables = [new("MY_VALUE", "1")] });
        starts.Save(codex, new() { Options = "-m fast" });
        Assert.Equal(["--resume", id, "--verbose"], PlanFor(work, "--resume", id).Arguments);
        Assert.Equal(["--resume", id, "--fork-session", "--verbose"], PlanFor(work, "--resume", id, "--fork-session").Arguments);
        // Behind the ID, or an option could take the word “resume” for its value.
        Assert.Equal(["resume", id, "-m", "fast"], PlanFor(codex, "resume", id).Arguments.SkipWhile(a => a != "resume"));
        Assert.Equal(["fork", id, "-m", "fast"], PlanFor(codex, "fork", id).Arguments.SkipWhile(a => a != "fork"));
        foreach (var args in new string[][] { ["mcp", "list"], ["--model", "opus"], ["auth", "login"], ["-p", "hello"] })
        {
            Assert.Equal(args, PlanFor(work, args).Arguments);
            Assert.False(PlanFor(work, args).Environment.ContainsKey("MY_VALUE"));
        }
    }

    [Theory]
    [InlineData("anthropic_auth_token")]
    [InlineData("OPENAI_API_KEY")]
    [InlineData("AZURE_OPENAI_API_KEY")]
    [InlineData("GEMINI_API_KEY")]
    [InlineData("GOOGLE_CLOUD_PROJECT")]
    [InlineData("CLAUDE_CONFIG_DIR")]
    [InlineData("CLAUDE_CODE_USE_BEDROCK")]
    [InlineData("CODEX_HOME")]
    [InlineData("UserProfile")]
    [InlineData("HOME")]
    [InlineData("Path")]
    [InlineData("OMNIGRAFT_HOME")]
    [InlineData("A=B")]
    [InlineData("A\n")]
    [InlineData("")]
    public void VariablesThatChooseWhoPaysAreRefusedAndLeftOut(string name)
    {
        Assert.Throws<GraftException>(() => starts.Save(work, new() { Variables = [new(name, "secret-2")] }));
        Assert.False(File.Exists(Saved));
        // Put into the file by hand.
        starts.Save(work, new() { Variables = [new("MY_VALUE", "secret-2")] });
        File.WriteAllText(Saved, File.ReadAllText(Saved).Replace("\"MY_VALUE\"", System.Text.Json.JsonSerializer.Serialize(name)));
        var plan = PlanFor(work);
        Assert.DoesNotContain("secret-2", plan.Environment.Values);
        Assert.Contains(name, Assert.Single(said));
        Assert.DoesNotContain("secret-2", said[0]);
    }

    [Theory]
    [InlineData("ANTHROPIC_MODEL")]
    [InlineData("CLAUDE_CODE_EFFORT_LEVEL")]
    [InlineData("HTTPS_PROXY")]
    [InlineData("NODE_EXTRA_CA_CERTS")]
    public void OtherVariablesAreFine(string name) => Assert.Null(StartVariables.Problem(name));

    [Fact]
    public void ValuesStayHidden()
    {
        starts.Save(work, new() { Options = "--verbose", Variables = [new("MY_VALUE", "secret-3")] });
        Assert.DoesNotContain("secret-3", File.ReadAllText(Saved));
        var look = starts.Look(work);
        Assert.Null(Assert.Single(look.Variables).Value);
        Assert.DoesNotContain("secret-3", starts.Load(work).ToString() + starts.Load(work).Variables[0]);
        // What was only looked at can be saved again and keeps the value.
        starts.Save(work, look with { Options = "" });
        Assert.Equal("secret-3", starts.Load(work).Variables[0].Value);
        Assert.Throws<GraftException>(() => starts.Save(work, look with { Variables = [new("NEW", null)] }));
        var rules = new FileInfo(Saved).GetAccessControl();
        Assert.True(rules.AreAccessRulesProtected);
        File.WriteAllText(Saved, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(Saved), "\"Secret\": \"[^\"]*\"", "\"Secret\": \"AAAA\""));
        Assert.Contains("MY_VALUE", Assert.Throws<GraftException>(() => PlanFor(work)).Message);
    }

    [Fact]
    public void ExportsLeaveThemOut()
    {
        starts.Save(work, new() { Folder = Directory.CreateDirectory(temp.At("my-folder")).FullName, Options = "--my-option", Variables = [new("MY_VALUE", "secret-5")] });
        var file = temp.At("accounts.omnigraft-accounts");
        AccountFile.Save(store, file, [work], null, replace: false);
        var text = File.ReadAllText(file);
        Assert.Contains("work", text);
        foreach (var part in new[] { "my-folder", "my-option", "MY_VALUE", "secret-5" }) Assert.DoesNotContain(part, text);
    }

    [Fact]
    public void OptionsStayWithTheirAccountAndGoWithIt()
    {
        starts.Save(work, new() { Options = "--verbose" });
        starts.Save(Account.Default(Provider.Claude), new() { Options = "--debug" });
        store.Rename(Provider.Claude, "work", "job");
        Assert.Equal("--verbose", starts.Look(store.Find(Provider.Claude, "job")).Options);
        Assert.Equal("--debug", starts.Look(store.Find(Provider.Claude, "default")).Options);
        // An older version knows only this file.
        Assert.DoesNotContain("--verbose", File.ReadAllText(Path.Combine(store.Root, "accounts.json")));
        store.Remove(Provider.Claude, "job", deleteData: false);
        Assert.DoesNotContain("--verbose", File.ReadAllText(Saved));
        Assert.Contains("--debug", File.ReadAllText(Saved));
        // Nor does one that is made in its folder later get them.
        Assert.True(starts.Look(work with { Created = work.Created.AddTicks(1) }).IsEmpty);
    }

    [Fact]
    public void AFileThatCantBeReadStartsNothingAndIsKept()
    {
        File.WriteAllText(Saved, "{ broken");
        Assert.Throws<GraftException>(() => PlanFor(work));
        Assert.Throws<GraftException>(() => starts.Save(work, new() { Options = "--verbose" }));
        Assert.Equal("{ broken", File.ReadAllText(Saved));
        // Whoever types arguments of their own isn't kept from it.
        Assert.Equal(["mcp"], PlanFor(work, "mcp").Arguments);
        store.Remove(Provider.Claude, "work", deleteData: false);
    }

    [Theory]
    [InlineData(Provider.Claude, "\"open")]
    [InlineData(Provider.Claude, "--a -- b")]
    [InlineData(Provider.Claude, "mcp list")]
    [InlineData(Provider.Claude, "-")]
    [InlineData(Provider.Claude, "--a\n--b")]
    [InlineData(Provider.Claude, "--continue")]
    [InlineData(Provider.Claude, "--resume=x")]
    [InlineData(Provider.Claude, "-c")]
    [InlineData(Provider.Claude, "-pc")]
    [InlineData(Provider.Claude, "--session-id x")]
    [InlineData(Provider.Claude, "--rc")]
    [InlineData(Provider.ChatGpt, "--last")]
    [InlineData(Provider.Antigravity, "-conversation=x")]
    [InlineData(Provider.Antigravity, "-c")]
    [InlineData(Provider.Antigravity, "--conversation x")]
    public void OptionsThatCantWorkAreRefused(Provider app, string text)
    {
        Assert.NotNull(StartOptions.Of(app, text).Problem);
        Assert.Throws<GraftException>(() => starts.Save(Account.Default(app), new() { Options = text }));
    }

    [Theory]
    [InlineData(Provider.Claude, "--dangerously-skip-permissions")]
    [InlineData(Provider.Claude, "--allow-dangerously-skip-permissions")]
    [InlineData(Provider.Claude, "--permission-mode bypassPermissions")]
    [InlineData(Provider.Claude, "--permission-mode=acceptEdits")]
    [InlineData(Provider.Claude, "--model x --permission-mode \"dontAsk\"")]
    [InlineData(Provider.Claude, "--permission-mode")]
    [InlineData(Provider.Claude, "--allowedTools Bash")]
    [InlineData(Provider.Claude, "--allowed-tools=Bash")]
    [InlineData(Provider.Claude, "--settings x.json")]
    [InlineData(Provider.ChatGpt, "--yolo")]
    [InlineData(Provider.ChatGpt, "--dangerously-bypass-approvals-and-sandbox")]
    [InlineData(Provider.ChatGpt, "--approve-for-me")]
    [InlineData(Provider.ChatGpt, "-a never")]
    [InlineData(Provider.ChatGpt, "-anever")]
    [InlineData(Provider.ChatGpt, "--ask-for-approval=never")]
    [InlineData(Provider.ChatGpt, "-s danger-full-access")]
    [InlineData(Provider.ChatGpt, "-sdanger-full-access")]
    [InlineData(Provider.ChatGpt, "-c approval_policy=never")]
    [InlineData(Provider.ChatGpt, "--config=sandbox_mode=x")]
    [InlineData(Provider.ChatGpt, "-cmodel_provider=other")]
    [InlineData(Provider.ChatGpt, "-p other")]
    [InlineData(Provider.ChatGpt, "--oss")]
    [InlineData(Provider.Antigravity, "--mode accept-edits")]
    [InlineData(Provider.Antigravity, "-mode accept-edits")]
    [InlineData(Provider.Antigravity, "-mode=auto")]
    [InlineData(Provider.Antigravity, "-settings x.json")]
    public void OptionsThatLoosenPermissionsWarn(Provider app, string text)
    {
        var options = StartOptions.Of(app, text);
        Assert.Null(options.Problem);
        Assert.NotNull(options.Warning);
    }

    [Theory]
    [InlineData(Provider.Claude, "--model sonnet --verbose")]
    [InlineData(Provider.Claude, "--permission-mode plan")]
    [InlineData(Provider.Antigravity, "-mode plan -model=x")]
    [InlineData(Provider.ChatGpt, "-m x -s read-only -a on-request -c model_reasoning_effort=high")]
    public void OtherOptionsDont(Provider app, string text) => Assert.Equal((null, null), (StartOptions.Of(app, text).Problem, StartOptions.Of(app, text).Warning));

    [Fact]
    public void NoLevelThatIsOfferedLoosensAnything()
    {
        foreach (var app in Enum.GetValues<Provider>())
            foreach (var (key, _, arguments) in StartOptions.LevelsOf(app))
            {
                var typed = string.Join(' ', arguments.Select(a => a.Contains('"') ? $"\"{a.Replace("\"", "\\\"")}\"" : a));
                Assert.Equal(arguments, StartOptions.Of(app, typed).Arguments);
                // Whoever types settings is told to look at them, whatever they say.
                if (arguments[0] != "--settings") Assert.Null(StartOptions.Of(app, typed).Warning);
                Assert.Null(StartOptions.Of(app, "", key).Warning);
                Assert.Equal([.. arguments, "--x"], StartOptions.Of(app, "--x", key).Arguments);
                Assert.NotNull(StartOptions.Of(app, typed, key).Problem);
            }
        Assert.NotNull(StartOptions.Of(Provider.Claude, "--dangerously-skip-permissions", "plan").Problem);
        // Each says both the mode and what asks, whatever Antigravity's own settings say.
        foreach (var level in new[] { "ask", "each", "plan" })
        {
            var settings = System.Text.Json.JsonDocument.Parse(StartOptions.Of(Provider.Antigravity, "", level).Arguments[1]).RootElement;
            Assert.Equal((level == "plan" ? "plan" : "", level == "each" ? "strict" : "request-review"), (settings.GetProperty("agentMode").GetString(), settings.GetProperty("toolPermission").GetString()));
        }
        Assert.NotNull(StartOptions.Of(Provider.Antigravity, "--settings x.json", "plan").Problem);
        // One of a newer version isn't quietly left out.
        Assert.NotNull(StartOptions.Of(Provider.Claude, "", "strictest").Problem);
    }

    [Fact]
    public void AnExportHasNoneOfIt()
    {
        starts.Save(work, new() { Options = "--verbose-secret", Variables = [new("MY_VALUE", "x")] });
        var file = temp.At("accounts.omnigraft");
        AccountFile.Save(store, file, store.Saved(), null, false, _ => false, []);
        var text = File.ReadAllText(file);
        Assert.Contains("work", text);
        Assert.DoesNotContain("verbose-secret", text);
        Assert.DoesNotContain("MY_VALUE", text);
    }

    [Fact]
    public void AFolderThatATerminalCantStartInIsExplained()
    {
        var file = temp.File("x", "a file");
        Assert.Null(StartFolder.Problem(temp.Root));
        Assert.Null(StartFolder.Problem(temp.Root[..3]));
        Assert.Contains("isn’t there any more", StartFolder.Problem(temp.At("gone")));
        Assert.Contains("is a file", StartFolder.Problem(file));
        Assert.Contains("on the network", StartFolder.Problem(@"\\nowhere.invalid\share"));
        Assert.Contains("on the network", StartFolder.Problem("//nowhere.invalid/share"));
        Assert.Contains("inside Linux", StartFolder.Problem(@"\\wsl$\Ubuntu\home"));
        Assert.Contains("inside Linux", StartFolder.Problem(@"\\wsl.localhost\Ubuntu\home"));
        Assert.Contains("whole path", StartFolder.Problem("projects"));
        Assert.Contains("whole path", StartFolder.Problem(@"C:projects"));
        Assert.Contains("whole path", StartFolder.Problem(@"\projects"));
        var free = "ZYXWVUTSRQPONMLKJIHGFED".First(c => !Directory.Exists(c + @":\") && DriveInfo.GetDrives().All(d => d.Name[0] != c));
        // Also said where nobody wanted to open one.
        Assert.Equal($"Drive {free}: isn’t there now.", StartFolder.Problem(free + @":\projects"));
        Assert.Contains("Nothing was saved", Assert.Throws<GraftException>(() => starts.Save(work, new() { Folder = temp.At("gone") })).Message);
    }

    [Fact]
    public void AFolderThatIsAwayKeepsNothingElseFromBeingSaved()
    {
        var folder = Directory.CreateDirectory(temp.At("usb")).FullName;
        starts.Save(work, new() { Folder = folder, Options = "--verbose" });
        Directory.Delete(folder);
        starts.Save(work, starts.Look(work) with { Options = "" });
        Assert.Equal((folder, ""), (starts.Look(work).Folder, starts.Look(work).Options));
    }

    [Fact]
    public void ALevelOfANewerVersionIsKeptAndStartsNothing()
    {
        starts.Save(work, new() { Options = "--verbose", Level = "plan" });
        File.WriteAllText(Saved, File.ReadAllText(Saved).Replace("\"plan\"", "\"strictest\""));
        starts.Save(work, starts.Look(work) with { Options = "--debug" });
        Assert.Equal(("strictest", "--debug"), (starts.Look(work).Level, starts.Look(work).Options));
        Assert.Contains("newer version", Assert.Throws<GraftException>(() => PlanFor(work)).Message);
        Assert.Throws<GraftException>(() => starts.Save(work, starts.Look(work) with { Level = "another" }));
    }

    [Theory]
    [InlineData("one\r\ntwo")]
    [InlineData("one\n")]
    [InlineData("one\u2028two")]
    public void AValueWithLineBreaksIsRefused(string value)
    {
        Assert.Contains("line breaks", StartVariables.ProblemOfValue(value));
        Assert.Throws<GraftException>(() => starts.Save(work, new() { Variables = [new("MY_VALUE", value)] }));
    }

    [Fact]
    public void OnlyAnAppsOwnAccountNeedsTheFolderThatOmniGraftWasGiven()
    {
        var (claude, codex) = (Account.Default(Provider.Claude), Account.Default(Provider.ChatGpt));
        Func<string, string?> Is(string name, string? value) => n => n == name ? value : null;
        var none = Is("", null);
        Assert.Equal("CLAUDE_CONFIG_DIR", Launcher.LostHome(claude, Is("CLAUDE_CONFIG_DIR", @"D:\b"), none));
        Assert.Equal("CLAUDE_CONFIG_DIR", Launcher.LostHome(claude, none, Is("CLAUDE_CONFIG_DIR", @"D:\b")));
        Assert.Equal("CODEX_HOME", Launcher.LostHome(codex, Is("CODEX_HOME", @"D:\b"), Is("CODEX_HOME", @"D:\c")));
        Assert.Null(Launcher.LostHome(codex, Is("CODEX_HOME", @"D:\b"), Is("CODEX_HOME", @"d:\B\")));
        Assert.Null(Launcher.LostHome(codex, Is("CLAUDE_CONFIG_DIR", @"D:\b"), none));
        Assert.Null(Launcher.LostHome(work, Is("CLAUDE_CONFIG_DIR", @"D:\b"), none));
        // Started from a terminal of an account: the command never gets that one.
        Assert.Null(Launcher.LostHome(claude, Is("CLAUDE_CONFIG_DIR", Path.Combine(AccountStore.DefaultRoot, "profiles", "x")), none));
    }

    [Fact]
    public void TheHelpSaysWhenTheOptionsAreAdded()
    {
        Assert.Contains("when you give no arguments", Help.Text);
        Assert.Contains("--resume <id>", Help.Text);
    }

    [Fact]
    public void TheLastFoldersAreFewAndNewestFirst()
    {
        foreach (var name in new[] { "a", "b", "c", "d", "e", "f", "B" }) TerminalChoice.Change(store.Root, c => c.With(@"C:\" + name));
        TerminalChoice.Change(store.Root, c => c with { Terminal = "from-a-newer-version" });
        Assert.Equal([@"C:\B", @"C:\f", @"C:\e", @"C:\d", @"C:\c"], TerminalChoice.Load(store.Root).Folders);
        Assert.Equal("from-a-newer-version", TerminalChoice.Load(store.Root).Terminal);
        File.WriteAllText(Path.Combine(store.Root, "terminal.json"), "[]");
        Assert.Throws<GraftException>(() => TerminalChoice.Change(store.Root, c => c.With(@"C:\x")));
        Assert.Equal("[]", File.ReadAllText(Path.Combine(store.Root, "terminal.json")));
        Assert.Equal("", TerminalChoice.Load(temp.At("empty")).Terminal);
    }
}
