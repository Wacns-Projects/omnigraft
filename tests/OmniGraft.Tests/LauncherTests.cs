using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>For tests that change variables of the whole process.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessEnvironment { public const string Name = "process environment"; }

[Collection(ProcessEnvironment.Name)]
public sealed class LauncherTests : IDisposable
{
    private const string Data = @"C:\graft 100%\é\data", Home = @"C:\graft 100%\é\home";
    private static readonly Apps.Desktop Packaged = new(@"C:\Program Files\WindowsApps\x\app\x.exe", "Family_id!App");
    private static readonly Apps.Desktop Plain = new(@"C:\apps\x.exe", null);

    private static readonly string[] Removed =
        ["ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "ANTHROPIC_BASE_URL", "ANTHROPIC_CUSTOM_HEADERS",
         "OPENAI_API_KEY", "OPENAI_BASE_URL", "OPENAI_ORGANIZATION", "GEMINI_API_KEY", "GOOGLE_API_KEY",
         "GOOGLE_APPLICATION_CREDENTIALS", "GOOGLE_GEMINI_BASE_URL", "ELECTRON_RUN_AS_NODE", "CLAUDECODE",
         "CLAUDE_CONFIG_DIR", "CLAUDE_CODE_OAUTH_TOKEN", "claude_test_x", "CODEX_HOME", "CODEX_API_KEY",
         "CODEX_ELECTRON_USER_DATA_PATH", "AGY_TEST_X", "ANTIGRAVITY_TEST_X", "JETSKI_TEST_X"];
    private static readonly string[] Kept =
        ["CLAUDE_CODE_GIT_BASH_PATH", "CODEX_CA_CERTIFICATE", "CLAUDE_TEST_CA_CERTS", "NODE_EXTRA_CA_CERTS", "OMNIGRAFT_TEST_X"];

    private readonly ScratchFolder _temp = new();
    private readonly Dictionary<string, string?> _before = [];

    public LauncherTests()
    {
        foreach (var name in Removed.Concat(Kept)) Set(name, "from outside");
        // Given a value, so that the plans don't depend on this PC's own config files.
        Set("GIT_CONFIG_GLOBAL", @"C:\mine\gitconfig");
        Set("NPM_CONFIG_USERCONFIG", @"C:\mine\npmrc");
    }

    private void Set(string name, string? value)
    {
        _before.TryAdd(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, value);
    }

    public void Dispose()
    {
        foreach (var (name, value) in _before) Environment.SetEnvironmentVariable(name, value);
        _temp.Dispose();
    }

    [Fact]
    public void Leaving_the_folder_frees_it_and_keeps_the_place_of_the_accounts()
    {
        var (folder, home) = (Environment.CurrentDirectory, Environment.GetEnvironmentVariable("OMNIGRAFT_HOME"));
        var program = _temp.Folder("program");
        try
        {
            Environment.CurrentDirectory = program;
            Environment.SetEnvironmentVariable("OMNIGRAFT_HOME", "accounts");
            Assert.Throws<IOException>(() => Directory.Move(program, program + "2"));
            Launcher.LeaveFolder();
            Assert.Equal((Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Path.Combine(program, "accounts")), (Environment.CurrentDirectory, AccountStore.DefaultRoot));
            Directory.Move(program, program + "2");
        }
        finally
        {
            Environment.CurrentDirectory = folder;
            Environment.SetEnvironmentVariable("OMNIGRAFT_HOME", home);
        }
    }

    [Fact]
    public void A_folder_added_for_its_limits_is_left_out_while_the_usual_Claude_uses_it()
    {
        Set("CLAUDE_CONFIG_DIR", null);
        var folder = _temp.Folder(".claude-work");
        File.WriteAllText(Path.Combine(folder, ".credentials.json"), "{}");
        var store = new AccountStore(_temp.At("omnigraft"));
        store.Watch(folder, _ => new HashSet<string>());
        Assert.Contains(store.All(), a => a.LimitsOnly);
        Set("CLAUDE_CONFIG_DIR", folder);
        Assert.DoesNotContain(store.All(), a => a.LimitsOnly);
        Assert.Single(store.Saved());
    }

    private static Account Extra(Provider provider) =>
        new() { Provider = provider, Name = "work", DataDir = Data, HomeDir = Home };

    /// Checks the plan and the variables the program would really get.
    private static void HasOnly(LaunchPlan plan, params (string Name, string Value)[] expected)
    {
        Assert.Equal(expected.OrderBy(e => e.Name), plan.Environment.Where(e => e.Value is not null)
            .Select(e => (e.Key, e.Value!)).OrderBy(e => e.Key));
        var final = Launcher.StartInfo(plan).Environment;
        foreach (var name in Removed.Where(n => !expected.Any(e => e.Name == n))) Assert.False(final.ContainsKey(name), name);
        foreach (var name in Kept) Assert.Equal("from outside", final[name]);
        foreach (var (name, value) in expected) Assert.Equal(value, final[name]);
    }

    [Fact]
    public void ClaudePlans()
    {
        var desktop = Launcher.DesktopPlan(Extra(Provider.Claude), Packaged);
        HasOnly(desktop, ("CLAUDE_CONFIG_DIR", Home));
        Assert.Equal(["--user-data-dir=" + Data], desktop.Arguments);
        Assert.Equal(Packaged.AppUserModelId, desktop.AppUserModelId);
        Assert.Null(Launcher.DesktopPlan(Extra(Provider.Claude), Plain).AppUserModelId);
        HasOnly(Launcher.CliPlan(Extra(Provider.Claude), "claude.exe", []), ("CLAUDE_CONFIG_DIR", Home));
    }

    [Fact]
    public void ChatGptPlans()
    {
        var desktop = Launcher.DesktopPlan(Extra(Provider.ChatGpt), Packaged);
        HasOnly(desktop, ("CODEX_HOME", Home), ("CODEX_ELECTRON_USER_DATA_PATH", Data));
        Assert.Equal(["--user-data-dir=" + Data], desktop.Arguments);
        Assert.Null(desktop.AppUserModelId); // Activation would lose the variables.
        HasOnly(Launcher.CliPlan(Extra(Provider.ChatGpt), "codex.exe", []), ("CODEX_HOME", Home));
    }

    [Theory]
    [InlineData(64, 'x', false)]
    [InlineData(65, 'x', true)]
    [InlineData(64, 'é', true)] // It counts bytes, not letters.
    public void CodexDoesWithoutItsServerWhenThatCouldNotStart(int length, char letter, bool without)
    {
        string[] args = ["resume", "x"];
        var codex = Extra(Provider.ChatGpt) with { HomeDir = @"C:\".PadRight(length, letter) };
        Assert.Equal(without ? ["-c", "features.daemon_auto_start=false", .. args] : args, Launcher.ForTerminal(codex, args));
        Assert.Equal(args, Launcher.ForTerminal(codex with { Provider = Provider.Claude }, args));
    }

    [Fact]
    public void AntigravityPlans()
    {
        (string, string)[] expected = [("USERPROFILE", Home), ("HOME", Home), ("AGY_CLI_FORCE_FILE_TOKEN_STORAGE", "1")];
        var desktop = Launcher.DesktopPlan(Extra(Provider.Antigravity), Plain);
        HasOnly(desktop, expected);
        Assert.Equal(["--user-data-dir=" + Data], desktop.Arguments);
        var cli = Launcher.CliPlan(Extra(Provider.Antigravity), "agy.exe", []);
        HasOnly(cli, expected);
        Assert.Equal(@"C:\mine\gitconfig", Launcher.StartInfo(cli).Environment["GIT_CONFIG_GLOBAL"]);
        Assert.Equal(@"C:\mine\npmrc", Launcher.StartInfo(cli).Environment["NPM_CONFIG_USERCONFIG"]);
    }

    [Theory]
    [InlineData(Provider.Claude)]
    [InlineData(Provider.ChatGpt)]
    [InlineData(Provider.Antigravity)]
    public void DefaultAccountsAreNotRedirected(Provider provider)
    {
        var desktop = Launcher.DesktopPlan(Account.Default(provider), Packaged);
        HasOnly(desktop);
        Assert.Empty(desktop.Arguments);
        Assert.Equal(Packaged.AppUserModelId, desktop.AppUserModelId);

        var cli = Launcher.CliPlan(Account.Default(provider), "x.exe", ["--help"]);
        Assert.Empty(cli.Environment);
        Assert.Equal(["--help"], cli.Arguments);
    }

    [Theory]
    [InlineData(Provider.Claude)]
    [InlineData(Provider.ChatGpt)]
    [InlineData(Provider.Antigravity)]
    public void AnAccountsTerminalDoesNotRedirectOtherAccounts(Provider provider)
    {
        // As in a terminal inside an Antigravity account that was itself started from others.
        Set("OMNIGRAFT_HOME", _temp.Root);
        var home = _temp.At("profiles", "antigravity", "other", "home");
        foreach (var name in new[] { "USERPROFILE", "HOME", "CLAUDE_CONFIG_DIR", "CODEX_HOME", "CODEX_ELECTRON_USER_DATA_PATH" }) Set(name, home);
        Set("AGY_CLI_FORCE_FILE_TOKEN_STORAGE", "1");
        var real = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        foreach (var account in new[] { Account.Default(provider), Extra(provider) })
        foreach (var plan in new[] { Launcher.DesktopPlan(account, Plain), Launcher.CliPlan(account, "x.exe", []) })
        {
            var final = Launcher.StartInfo(plan).Environment;
            Assert.DoesNotContain(home, final.Values);
            var moved = provider == Provider.Antigravity && !account.IsDefault;
            Assert.Equal(moved ? Home : real, final["USERPROFILE"]);
            Assert.Equal(moved, final.ContainsKey("AGY_CLI_FORCE_FILE_TOKEN_STORAGE"));
        }
    }

    [Fact]
    public void CommandArgumentsAreKeptAsGiven()
    {
        string[] args = ["exec", "say \"hi there\"", "", @"C:\a b\", "100%", "é", "--", "&calc"];
        var plan = Launcher.CliPlan(Extra(Provider.ChatGpt), "codex.exe", args);
        Assert.Equal(args, Launcher.StartInfo(plan).ArgumentList);
    }

    [Theory]
    [InlineData(@"C:\plain\data")]
    [InlineData(@"C:\with spaces\data dir")]
    [InlineData(@"C:\100%TEMP%\é 日本\data")]
    [InlineData(@"C:\with spaces\")]
    public void ActivationArgumentsReadBackAsOneArgument(string folder)
    {
        var plan = Launcher.DesktopPlan(Extra(Provider.Claude) with { DataDir = folder }, Packaged);
        var args = CommandLine.Parse("claude.exe " + Launcher.ActivationArguments(plan));
        Assert.Equal(["claude.exe", "--user-data-dir=" + folder], args);
    }

    [Fact]
    public void CommandsAreFoundFromInsideAnAntigravityAccount()
    {
        var agy = _temp.File("", "local", "agy", "bin", "agy.exe");
        Set("LOCALAPPDATA", _temp.At("local"));
        Set("USERPROFILE", _temp.At("work", "home"));
        Assert.Equal(agy, Apps.FindCli(Provider.Antigravity));
    }

    [Fact]
    public void CodexComesWithTheChatGptAppButAnInstalledCommandGoesFirst()
    {
        Set("LOCALAPPDATA", _temp.At("local"));
        Set("PATH", _temp.Folder("tools"));
        var old = _temp.File("", "local", "OpenAI", "Codex", "bin", "a1", "codex.exe");
        var current = _temp.File("", "local", "OpenAI", "Codex", "bin", "0b", "codex.exe");
        // Not every folder there has it.
        _temp.File("", "local", "OpenAI", "Codex", "bin", "ff", "rg.exe");
        File.SetLastWriteTimeUtc(old, new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(current, new(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(current, Apps.FindCli(Provider.ChatGpt));
        var own = _temp.File("", "tools", "codex.exe");
        Assert.Equal(own, Apps.FindCli(Provider.ChatGpt));
        // The app saved the sign-in, and an old command may not understand it.
        Assert.Equal(current, Apps.FindCodexForLimits(appInstalled: true));
        // Left behind by an app that was removed.
        Assert.Equal(own, Apps.FindCodexForLimits(appInstalled: false));
        File.Delete(own);
        Assert.Equal(current, Apps.FindCodexForLimits(appInstalled: false));
        // For the check that isn't an installed command.
        Assert.Null(Apps.FindCli(Provider.ChatGpt, appInstalled: false));
    }

    [Theory]
    [InlineData("codex", "node_modules", "@openai", "codex", "node_modules", "@openai")]
    [InlineData("bin", "node_modules", "@openai")]
    public void CodexFromNpmIsFound(string last, params string[] folders)
    {
        Set("LOCALAPPDATA", _temp.At("local"));
        Set("PATH", _temp.Folder("npm"));
        var (cpu, machine) = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? ("arm64", "aarch64") : ("x64", "x86_64");
        var exe = _temp.File("", ["npm", .. folders, "codex-win32-" + cpu, "vendor", machine + "-pc-windows-msvc", last, "codex.exe"]);
        // Left behind by an npm that was removed.
        Assert.NotEqual(exe, Apps.FindCli(Provider.ChatGpt));
        _temp.File("", "npm", "codex.cmd");
        Assert.Equal(exe, Apps.FindCli(Provider.ChatGpt));
    }

    /// npm brings the kind that Node was made for, and an ARM PC can have a Node for x64.
    [Fact]
    public void OnAnArmPcCodexFromNpmCanBeTheOneForX64()
    {
        string Exe(string cpu, string machine) => _temp.File("", "npm", "node_modules", "@openai", "codex-win32-" + cpu, "vendor", machine + "-pc-windows-msvc", "bin", "codex.exe");
        _temp.File("", "npm", "codex.cmd");
        var x64 = Exe("x64", "x86_64");
        Assert.Equal(x64, Apps.CodexOfNpm(_temp.At("npm"), System.Runtime.InteropServices.Architecture.Arm64));
        var arm = Exe("arm64", "aarch64");
        Assert.Equal((arm, x64), (Apps.CodexOfNpm(_temp.At("npm"), System.Runtime.InteropServices.Architecture.Arm64), Apps.CodexOfNpm(_temp.At("npm"), System.Runtime.InteropServices.Architecture.X64)));
    }

    [Fact]
    public void AMissingCommandSaysWhereToGetIt()
    {
        Set("LOCALAPPDATA", _temp.At("local"));
        Set("PATH", "");
        var missing = Assert.Throws<GraftException>(() => Apps.Cli(Provider.Antigravity)).Message;
        Assert.Contains("'agy' command isn't installed", missing);
        Assert.Contains("antigravity.google/download", missing);
    }

    [Fact]
    public void ClaudeFoldersAreFoundFromInsideAnAntigravityAccount()
    {
        Set("APPDATA", _temp.At("roaming"));
        Set("LOCALAPPDATA", _temp.At("local"));
        Set("USERPROFILE", _temp.At("work", "home"));
        _temp.File("""[{"name":"Work","folder":"Claude-Work"},{"name":"Home","folder":"Claude-Home"}]""", "roaming", "ClaudeGraft", "shortcuts.json");
        _temp.File("{}", "roaming", "Claude-Work", "Local State");
        _temp.File("{}", "local", "Claude-Data", "Claude-Home", "Local State");
        Assert.Equal([_temp.At("roaming", "Claude-Work"), _temp.At("local", "Claude-Data", "Claude-Home")],
            ClaudeGraft.Find().Select(p => p.DataDir));
        Assert.StartsWith(_temp.Root, Usage.DefaultClaudeData());
    }

    [Fact]
    public void CommandsAreNotTakenFromARelativeFolder()
    {
        var agy = _temp.File("", "tools é", "agy.exe");
        Set("LOCALAPPDATA", _temp.At("local"));
        // Made here because no relative path leads to a temp folder on another drive.
        var here = Directory.CreateDirectory("tools-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllText(Path.Combine(here.FullName, "agy.exe"), "");
            Set("PATH", here.Name);
            Assert.Null(Apps.FindCli(Provider.Antigravity));
        }
        finally { here.Delete(true); }
        Set("PATH", $"C:\\none;;\"{_temp.At("tools é")}\"");
        Assert.Equal(agy, Apps.FindCli(Provider.Antigravity));
    }

    private Account Saved(Provider provider) => new()
    {
        Provider = provider, Name = "work", DataDir = _temp.At("work", "data"), HomeDir = _temp.At("work", "home"),
    };

    [Fact]
    public void AntigravitySharesOnlyTheListedHomeFolders()
    {
        foreach (var name in new[] { ".ssh", ".config", "Documents", ".gemini", ".codex", ".claude", "AppData", "Other" })
            _temp.File(name, "real home", name, "file.txt");
        var account = Saved(Provider.Antigravity);
        // This one the profile already has for itself.
        var own = _temp.File("own", "work", "home", ".config", "own.txt");

        for (var i = 0; i < 2; i++)
        {
            Launcher.Prepare(account, _temp.At("real home"));
            Assert.Equal([".config", ".ssh", "Documents"],
                Directory.GetFileSystemEntries(account.HomeDir!).Select(e => Path.GetFileName(e)!).Order(StringComparer.Ordinal));
            Assert.Equal(".ssh", File.ReadAllText(Path.Combine(account.HomeDir!, ".ssh", "file.txt")));
            Assert.Equal("own", File.ReadAllText(own));
            Assert.False(File.Exists(Path.Combine(account.HomeDir!, ".config", "file.txt")));
        }
    }

    [Fact]
    public void AMovedDesktopAndDocumentsAreLinkedWhereTheyAre()
    {
        Set("OMNIGRAFT_HOME", _temp.At("omnigraft"));
        _temp.File("cloud", "OneDrive", "Documents", "file.txt");
        _temp.File("home", "real home", "Desktop", "file.txt");
        var inside = _temp.Folder("omnigraft", "Desktop");
        Assert.Empty(Launcher.MovedFolders("", _temp.At("missing")));
        var moved = Launcher.MovedFolders(inside, _temp.At("OneDrive", "Documents"));
        var account = Saved(Provider.Antigravity);
        Launcher.Prepare(account, _temp.At("real home"), moved);
        Assert.Equal("cloud", File.ReadAllText(Path.Combine(account.HomeDir!, "Documents", "file.txt")));
        Assert.Equal("home", File.ReadAllText(Path.Combine(account.HomeDir!, "Desktop", "file.txt")));
    }

    [Fact]
    public void AFolderThePersonChoseIsTheDefaultAccounts()
    {
        Set("OMNIGRAFT_HOME", _temp.At("omnigraft"));
        var codex = _temp.Folder("codex");
        _temp.File("""{"OPENAI_API_KEY":"made-up"}""", "codex", "auth.json");
        Set("CODEX_HOME", codex);
        Set("CLAUDE_CONFIG_DIR", _temp.At("claude"));
        var start = Usage.CodexStart(Account.Default(Provider.ChatGpt), "codex.exe").Environment;
        Assert.Equal(codex, start["CODEX_HOME"]);
        Assert.False(start.ContainsKey("OPENAI_API_KEY"));
        Assert.Equal(new SignIn(true, null), SignIn.Read(Account.Default(Provider.ChatGpt)));
        Assert.Equal(_temp.At("claude"), Usage.DefaultClaudeHome);
        // The app may still use the one in the home folder.
        Assert.Equal(2, Launcher.UsualCodexHomes.Count);
        Assert.Equal([codex, .. Launcher.UsualCodexHomes.Skip(1)], Space.UsualOf(Provider.ChatGpt).Homes);
        Assert.Equal([_temp.At("claude")], Space.UsualOf(Provider.Claude).Homes);
        Assert.Equal(Home, Usage.CodexStart(Extra(Provider.ChatGpt), "codex.exe").Environment["CODEX_HOME"]);

        foreach (var other in new[] { _temp.At("omnigraft", "profiles", "chatgpt", "work", "home"), "relative", "" })
        {
            Set("CODEX_HOME", other);
            Assert.Null(Launcher.ChosenHome("CODEX_HOME"));
            Assert.False(Usage.CodexStart(Account.Default(Provider.ChatGpt), "codex.exe").Environment.ContainsKey("CODEX_HOME"));
        }
    }

    [Fact]
    public void NothingIsSaidBeforeClaudeOpensAsItsAppUsesNoSavedKey()
    {
        Assert.Null(Launcher.Warning(Account.Default(Provider.Claude)));
        Assert.Null(Launcher.Warning(Extra(Provider.Claude)));
        Assert.Null(Launcher.Warning(Extra(Provider.Antigravity)));
    }

    [Fact]
    public void SignInFoldersAreNeverShared() =>
        Assert.Empty(Launcher.SharedHomeFolders.Intersect([".gemini", ".codex", ".claude", ".omnigraft", "AppData"], StringComparer.OrdinalIgnoreCase));

    [Fact]
    public void SeveralOpensAtOnceCanAllPrepare()
    {
        foreach (var name in Launcher.SharedHomeFolders) _temp.File(name, "real home", name, "file.txt");
        for (var round = 0; round < 10; round++)
        {
            var account = Saved(Provider.Antigravity) with { HomeDir = _temp.At("home" + round) };
            Parallel.For(0, 4, _ => Launcher.Prepare(account, _temp.At("real home")));
            Assert.All(Launcher.SharedHomeFolders,
                name => Assert.Equal(name, File.ReadAllText(Path.Combine(account.HomeDir!, name, "file.txt"))));
        }
    }

    [Theory]
    [InlineData(Provider.Claude)]
    [InlineData(Provider.ChatGpt)]
    public void OtherAppsShareNothing(Provider provider)
    {
        _temp.Folder("real home", ".ssh");
        var account = Saved(provider);
        Launcher.Prepare(account, _temp.At("real home"));
        Assert.True(Directory.Exists(account.DataDir));
        Assert.Empty(Directory.GetFileSystemEntries(account.HomeDir!));
    }

    [Fact]
    public void PreparingADefaultAccountDoesNothing()
    {
        Launcher.Prepare(Account.Default(Provider.Antigravity), _temp.Folder("real home", ".ssh"));
        Assert.Equal([_temp.At("real home")], Directory.GetFileSystemEntries(_temp.Root));
    }

    [Fact]
    public void AMissingImportedFolderIsNotMadeAgain()
    {
        var account = Saved(Provider.Claude) with { Imported = true };
        Assert.Throws<GraftException>(() => Launcher.Prepare(account, _temp.Root));
        Assert.False(Path.Exists(account.DataDir));
    }
}
