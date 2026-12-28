using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>Kimi Code and Grok Build, with made-up commands and folders. Nothing of theirs is started.</summary>
[Collection(ProcessEnvironment.Name)]
public sealed class KimiGrokTests : IDisposable
{
    // Made up, and searched for in everything that is said or saved.
    private const string Secret = "made-up-secret";
    public static TheoryData<Provider> Both => [Provider.Kimi, Provider.Grok];

    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    private readonly Dictionary<string, string?> before = [];
    private readonly List<string> said = [];
    public KimiGrokTests() => store = new(temp.At("store"));

    public void Dispose()
    {
        foreach (var (name, value) in before) Environment.SetEnvironmentVariable(name, value);
        temp.Dispose();
    }

    private void Set(string name, string? value)
    {
        before.TryAdd(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, value);
    }

    private LaunchPlan PlanFor(Account account, params string[] args) => Launcher.TerminalPlan(account, @"C:\made up\tool.exe", args, new(store.Root), said.Add);

    // Who they are.

    [Theory, MemberData(nameof(Both))]
    public void Nothing_about_them_is_taken_from_another_app(Provider app)
    {
        var others = new[] { Provider.Claude, Provider.ChatGpt, Provider.Antigravity };
        string?[] Of(Provider p) => [Providers.Label(p), Providers.Key(p), Apps.CliName(p), Apps.OwnPlace(p), Commands.InstallLine(p), Commands.Page(p), Commands.Maker(p), Commands.NpmPackage(p), Commands.WinGetId(p),
            ServiceStatus.MakerOf(p), TokenRecords.Home(Account.Default(p)), Apps.Missing(p).Message];
        var known = others.Append(app == Provider.Kimi ? Provider.Grok : Provider.Kimi).SelectMany(Of).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(Of(app).OfType<string>(), known.Contains);
        Assert.Equal(app, Providers.Parse(Providers.Key(app)));
        Assert.Null(ServiceStatus.PageOf(app));
        Assert.Null(ServiceStatus.AddressOf(app));
    }

    [Theory, MemberData(nameof(Both))]
    public void There_is_no_desktop_app_to_open_find_or_measure(Provider app)
    {
        Assert.Null(Apps.FindDesktop(app));
        Assert.Contains("terminal", Assert.Throws<GraftException>(() => Apps.RequireDesktop(app)).Message);
        Assert.Empty(Space.UsualOf(app).Data);
        Assert.Equal([Files.Full(TokenRecords.Home(Account.Default(app)))], Space.UsualOf(app).Homes);
        Assert.False(Space.IsOpen(Account.Default(app), [new(1, @"C:\Antigravity\Antigravity.exe", "Antigravity.exe")], 1, _ => true));
    }

    // The command.

    private string Exe(params string[] parts) => temp.File("MZ", parts);
    private string? Find(Provider app, string? grokHome = null, params string[] path) => KimiGrok.FindCli(app, temp.At("me"), grokHome, string.Join(';', path));

    [Fact]
    public void The_official_kimi_is_found_and_the_older_one_of_that_name_is_not()
    {
        // Kimi's former command, written in Python, doesn't know KIMI_CODE_HOME and would mix the accounts.
        Exe("me", ".local", "bin", "kimi.exe");
        Assert.Null(Find(Provider.Kimi, null, temp.At("me", ".local", "bin")));
        Exe("npm", "kimi.cmd");
        Assert.Null(Find(Provider.Kimi, null, temp.At("npm")));
        var script = temp.File("", "npm", "node_modules", "@moonshot-ai", "kimi-code", "dist", "main.mjs");
        Assert.Equal(script, Find(Provider.Kimi, null, temp.At("me", ".local", "bin"), temp.At("npm")));
        var own = Exe("me", ".kimi-code", "bin", "kimi.exe");
        Assert.Equal(own, Find(Provider.Kimi, null, temp.At("npm")));
    }

    [Fact]
    public void The_official_grok_is_found_and_another_one_of_that_name_is_not()
    {
        // Another project's grok also puts itself into .grok, with no program beside it.
        var own = Exe("me", ".grok", "bin", "grok.exe");
        temp.File("{}", "me", ".grok", "user-settings.json");
        Exe("elsewhere", "grok.exe");
        Assert.Null(Find(Provider.Grok, null, temp.At("me", ".grok", "bin"), temp.At("elsewhere")));
        var package = Exe("WinGet", "Packages", "xAI.GrokBuild_Microsoft.Winget.Source_8wekyb3d8bbwe", "grok.exe");
        Assert.Equal(package, Find(Provider.Grok, null, temp.At("elsewhere"), Path.GetDirectoryName(package)!));
        Exe("me", ".grok", "bin", "agent.exe");
        Assert.Equal(own, Find(Provider.Grok));
    }

    [Theory]
    [InlineData("agent.exe")]
    [InlineData("agent-host.exe")]
    [InlineData("grok-1.0.116.exe")]
    public void Grok_is_known_by_what_its_maker_puts_beside_it(string beside)
    {
        var own = Exe("chosen", "bin", "grok.exe");
        Assert.Null(Find(Provider.Grok, temp.At("chosen")));
        Exe("chosen", "bin", beside);
        Assert.Equal(own, Find(Provider.Grok, temp.At("chosen")));
        // A relative path would run whatever is in the current folder.
        Assert.Null(Find(Provider.Grok, "chosen"));
    }

    [Fact]
    public void Another_grok_or_kimi_on_the_PATH_is_never_used()
    {
        foreach (var name in new[] { "agy.exe", "grok.exe", "kimi.exe" }) Exe("tools", name);
        Set("PATH", temp.At("tools"));
        Set("GROK_HOME", null);
        Assert.Null(Apps.FindCli(Provider.Kimi));
        Assert.Null(Apps.FindCli(Provider.Grok));
        // Nor listed as a copy that could be updated or removed.
        Assert.Empty(Commands.Find(Provider.Kimi, temp.At("tools")));
        Assert.Empty(Commands.Find(Provider.Grok, temp.At("tools")));
    }

    /// pnpm keeps the package elsewhere, and its script leads there. Written as pnpm's scripts are.
    [Theory]
    [InlineData(@"%~dp0\global\5\node_modules")]
    [InlineData(@"%~dp0\..\pnpm\global\5\.pnpm\@moonshot-ai+kimi-code@2.1.0\node_modules")]
    [InlineData(null)]
    public void Kimi_from_pnpm_is_found_through_its_script(string? place)
    {
        var bin = temp.Folder("pnpm");
        var to = $@"{place ?? temp.At("else where", "node_modules")}\@moonshot-ai\kimi-code\dist\main.mjs";
        var cmd = temp.File($"@SETLOCAL\r\n@IF EXIST \"%~dp0\\node.exe\" (\r\n  \"%~dp0\\node.exe\"  \"{to}\" %*\r\n) ELSE (\r\n  @SET PATHEXT=%PATHEXT:;.JS;=;%\r\n  node  \"{to}\" %*\r\n)\r\n", "pnpm", "kimi.cmd");
        // It leads nowhere yet.
        Assert.Null(Find(Provider.Kimi, null, bin));
        var script = Path.GetFullPath(to.Replace("%~dp0", bin));
        Directory.CreateDirectory(Path.GetDirectoryName(script)!);
        File.WriteAllText(script, "");
        Assert.Equal(script, Find(Provider.Kimi, null, bin));
        Assert.True(KimiGrok.IsOfficial(Provider.Kimi, cmd, temp.At("me"), null));
        Set("PATH", bin);
        Assert.Equal([(cmd, true)], Commands.Find(Provider.Kimi, bin).Select(c => (c.File, c.OmniGraftUses)));
        File.WriteAllText(cmd, $"node \"{to.Replace("@moonshot-ai", "@somebody")}\" %*");
        Assert.Null(Find(Provider.Kimi, null, bin));
    }

    /// The older kimi can be in the same folder as the official one's script, as with uv and pnpm in one folder.
    [Fact]
    public void Another_kimi_beside_the_official_script_is_never_used()
    {
        var script = temp.File("", "bin", "node_modules", "@moonshot-ai", "kimi-code", "dist", "main.mjs");
        Exe("bin", "kimi.cmd");
        var other = Exe("bin", "kimi.exe");
        Assert.Equal(script, Find(Provider.Kimi, null, temp.At("bin")));
        Assert.False(KimiGrok.IsOfficial(Provider.Kimi, other, temp.At("me"), null));
        Set("PATH", temp.At("bin"));
        // Windows would start the other one, so the official one is listed by its script.
        Assert.Contains((script, true), Commands.Find(Provider.Kimi, temp.At("bin")).Select(c => (c.File, c.OmniGraftUses)));
        Assert.DoesNotContain(Commands.Find(Provider.Kimi, temp.At("bin")), c => c.File == other);
    }

    [Fact]
    public void Kimi_from_npm_starts_with_Node_and_without_a_shell()
    {
        var script = temp.File("", "npm", "node_modules", "@moonshot-ai", "kimi-code", "dist", "main.mjs");
        Set("PATH", temp.Folder("nothing"));
        Assert.Contains("Node", Assert.Throws<GraftException>(() => Launcher.CliPlan(Account.Default(Provider.Kimi), script, ["login"])).Message);
        var node = Exe("node", "node.exe");
        Set("PATH", temp.At("node"));
        var plan = Launcher.CliPlan(Account.Default(Provider.Kimi), script, ["login"]);
        Assert.Equal((node, script, "login"), (plan.Exe, plan.Arguments[0], plan.Arguments[1]));
        // The one beside npm's own commands goes first, as in npm's script.
        var beside = Exe("npm", "node.exe");
        Assert.Equal(beside, Launcher.CliPlan(Account.Default(Provider.Kimi), script, []).Exe);
    }

    // Starting as an account.

    [Theory]
    [InlineData(Provider.Kimi, "KIMI_CODE_HOME", "GROK_HOME")]
    [InlineData(Provider.Grok, "GROK_HOME", "KIMI_CODE_HOME")]
    public void Each_account_gets_its_own_folder_and_nothing_of_the_person_moves(Provider app, string its, string other)
    {
        var account = store.Add(app, "work");
        var plan = PlanFor(account);
        Assert.Equal(account.HomeDir, plan.Environment[its]);
        Assert.Null(plan.Environment.GetValueOrDefault(other));
        Assert.DoesNotContain("USERPROFILE", plan.Environment.Keys);
        Assert.DoesNotContain("HOME", plan.Environment.Keys);
        Assert.Empty(said);
        // Its updater would put another copy into the folder of the account.
        if (app == Provider.Grok) Assert.Equal("1", plan.Environment["GROK_DISABLE_AUTOUPDATER"]);
    }

    [Theory]
    [InlineData(Provider.Grok, "GROK_AUTH")]
    [InlineData(Provider.Grok, "GROK_AUTH_PATH")]
    [InlineData(Provider.Grok, "GROK_LEADER_SOCKET")]
    [InlineData(Provider.Grok, "XAI_API_KEY")]
    [InlineData(Provider.Kimi, "KIMI_CODE_OAUTH_HOST")]
    [InlineData(Provider.Kimi, "KIMI_CODE_BASE_URL")]
    [InlineData(Provider.Kimi, "KIMI_MODEL_API_KEY")]
    public void A_variable_that_mixes_accounts_is_left_out_and_said(Provider app, string name)
    {
        Set(name, Secret);
        var account = store.Add(app, "work");
        var plan = PlanFor(account, "x");
        Assert.True(plan.Environment.ContainsKey(name) && plan.Environment[name] is null);
        Assert.StartsWith(name, Assert.Single(said));
        Assert.DoesNotContain(Secret, said[0]);
        // The app's own account is the person's, with all that they set for it.
        said.Clear();
        Assert.False(PlanFor(Account.Default(app)).Environment.ContainsKey(name));
        Assert.Empty(said);
        // Another app's account neither needs it gone nor says so.
        Assert.False(PlanFor(store.Add(Provider.Claude, "c")).Environment.ContainsKey(name));
        Assert.Empty(said);
        // Nor can it be given to an account by hand, while others may have it.
        Assert.NotNull(StartVariables.Problem(name, app));
        Assert.Null(StartVariables.Problem(name, Provider.Claude));
    }

    [Theory]
    [InlineData(Provider.Grok, "GROK_EXTRA_CA_BUNDLE")]
    [InlineData(Provider.Grok, "GROK_TELEMETRY_ENABLED")]
    [InlineData(Provider.Kimi, "KIMI_DISABLE_TELEMETRY")]
    [InlineData(Provider.Kimi, "KIMI_SHELL_PATH")]
    public void What_says_nothing_about_the_account_stays(Provider app, string name)
    {
        Set(name, "1");
        Assert.False(PlanFor(store.Add(app, "work")).Environment.ContainsKey(name));
        Assert.Empty(said);
        Assert.Null(StartVariables.Problem(name, app));
    }

    [Fact]
    public void A_folder_the_person_chose_counts_for_the_usual_account_unless_it_is_one_of_ours()
    {
        Set("OMNIGRAFT_HOME", store.Root);
        foreach (var (app, name) in new[] { (Provider.Kimi, "KIMI_CODE_HOME"), (Provider.Grok, "GROK_HOME") })
        {
            Set(name, temp.Folder("chosen"));
            Assert.Equal(temp.At("chosen"), TokenRecords.Home(Account.Default(app)));
            Assert.False(PlanFor(Account.Default(app)).Environment.ContainsKey(name));
            Assert.Equal(name, Launcher.LostHome(Account.Default(app), n => n == name ? @"D:\a" : null, _ => null));
            Set(name, store.Add(app, "work").HomeDir);
            Assert.EndsWith(app == Provider.Kimi ? ".kimi-code" : ".grok", TokenRecords.Home(Account.Default(app)));
            Assert.True(PlanFor(Account.Default(app)).Environment.TryGetValue(name, out var value) && value is null);
            Set(name, null);
        }
    }

    // Signed in or not.

    private SignIn Read(Provider app) => SignIn.Read(app, null, temp.At("home"));
    private void Write(string text, params string[] name) => temp.File(text, ["home", .. name]);

    [Fact]
    public void Kimi_is_signed_in_with_a_whole_credential_and_says_no_name()
    {
        Assert.Equal(new(false, null), Read(Provider.Kimi));
        Write("{}", "credentials", "mcp", "x.json");
        Write($$"""{"access_token":"{{Secret}}","refresh_token":"{{Secret}}"}""", "credentials", "kimi-code.json.tmp.12");
        Assert.Equal(new(false, null), Read(Provider.Kimi));
        Write($$"""{"access_token":"{{Secret}}","refresh_token":"{{Secret}}","expires_at":1}""", "credentials", "kimi-code.json");
        Assert.Equal(new(true, null), Read(Provider.Kimi));
        Write("""{"access_token":"","refresh_token":"","revoked_reason_code":"x"}""", "credentials", "kimi-code.json");
        Assert.Equal(new(false, null), Read(Provider.Kimi));
        Write($$"""{"access_token":"{{Secret}}","refresh_token":"{{Secret}}"}""", "credentials", "kimi-code-env-0a1b.json");
        Assert.Equal(new(true, null), Read(Provider.Kimi));
    }

    [Fact]
    public void Kimi_with_a_key_in_its_settings_or_a_torn_file_cant_be_told()
    {
        Write("[models]\nname = \"x\"\n# api_key = \"\"\napi_key = \"\"", "config.toml");
        Assert.Equal(new(false, null), Read(Provider.Kimi));
        Write($"[providers.x]\napi_key = \"{Secret}\"", "config.toml");
        Assert.Equal(new(null, null), Read(Provider.Kimi));
        File.Delete(temp.At("home", "config.toml"));
        Write("{\"access_token\":\"" + Secret, "credentials", "kimi-code.json");
        Assert.Equal(new(null, null), Read(Provider.Kimi));
    }

    private static string Grok(string scope, string mode, string more = "") => $$"""{ "{{scope}}": { "key": "{{Secret}}", "auth_mode": "{{mode}}"{{more}} } }""";

    [Theory]
    [InlineData("https://auth.x.ai/x", "oidc", true)]
    [InlineData("https://auth.x.ai/x", "external", true)]
    [InlineData("xai::api_key", "api_key", true)]
    // Grok itself passes over these and asks for a new sign-in.
    [InlineData("https://accounts.x.ai/sign-in", "web_login", false)]
    [InlineData("https://accounts.x.ai/sign-in", "grok", false)]
    public void Grok_is_signed_in_with_a_record_that_it_takes(string scope, string mode, bool isSignedIn)
    {
        Write(Grok(scope, mode, ",\"email\":\"you@example.com\""), "auth.json");
        Assert.Equal(new(isSignedIn, isSignedIn ? "you@example.com" : null), Read(Provider.Grok));
    }

    [Fact]
    public void The_folder_of_another_grok_is_no_sign_in()
    {
        Assert.Equal(new(false, null), Read(Provider.Grok));
        Write($$"""{"apiKey":"{{Secret}}"}""", "user-settings.json");
        Write("{}", "workspace-trust.json");
        Assert.Equal(new(false, null), Read(Provider.Grok));
        Write("{}", "auth.json");
        Assert.Equal(new(false, null), Read(Provider.Grok));
        Write($$"""{ "tokens": { "refresh_token": "{{Secret}}" } }""", "auth.json");
        Assert.Equal(new(null, null), Read(Provider.Grok));
        Write("{\"x\":{\"key\":\"" + Secret, "auth.json");
        Assert.Equal(new(null, null), Read(Provider.Grok));
    }

    // What isn't there yet.

    [Fact]
    public async Task The_limits_of_Kimi_are_refused_before_anything_is_asked()
    {
        const Provider app = Provider.Kimi;
        var account = store.Add(app, "work");
        temp.File($$"""{"access_token":"{{Secret}}","refresh_token":"{{Secret}}"}""", Path.GetRelativePath(temp.Root, account.HomeDir!), "credentials", "kimi-code.json");
        Assert.True(SignIn.Read(account).SignedIn);
        using var http = new HttpClient(new Refuses());
        var why = await Assert.ThrowsAsync<GraftException>(() => Usage.ReadAsync(account, new(temp.At("gate")), http));
        Assert.Contains("can't read the limits of " + Providers.Label(app), why.Message);
        // Not even a minute is taken for it.
        Assert.False(Directory.Exists(temp.At("gate", "checks")));
    }

    private sealed class Refuses : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => throw new InvalidOperationException("Nothing may be asked.");
    }

    [Theory, MemberData(nameof(Both))]
    public void Files_that_look_like_those_of_other_apps_are_not_counted_or_shown(Provider app)
    {
        var account = store.Add(app, "work");
        temp.File("{}", Path.GetRelativePath(temp.Root, account.HomeDir!), "projects", "x", "a.jsonl");
        temp.File("{}", Path.GetRelativePath(temp.Root, account.HomeDir!), "sessions", "2026", "rollout-a.jsonl");
        Assert.Empty(TokenRecords.Files(account));
        Assert.False(TokenLog.HasChats(account));
        Assert.Empty(ChatFiles.List(account, default).Chats);
        Assert.Empty(new AgentWatch().Look([account, Account.Default(app)], default));
        Assert.False(ChatResume.CanCopy(app));
        Assert.Null(StatusLineSetup.FileOf(account));
        var hooks = new HookFile(store, @"C:\made up\omnigraft.exe", HookFile.InstanceOf(store.Root));
        Assert.Throws<GraftException>(() => hooks.Lines(account, HookKind.Ask));
        Assert.Throws<GraftException>(() => OwnBrowser.Site(app));
    }

    [Theory, MemberData(nameof(Both))]
    public async Task An_agent_is_told_that_nothing_is_known_and_never_zero(Provider app)
    {
        store.Add(app, "work");
        var tools = new McpAnswers(store.Root, () => DateTimeOffset.Now, _ => false, _ => Task.FromResult<IReadOnlyList<ServiceFault>?>([]), store.Saved).Tools;
        async Task<string?> Problem(string name, string about) =>
            Assert.Single((await tools.Single(t => t.Name == name).Look(new Dictionary<string, string>(), default))[about]!.AsArray())!["problem"]?.ToString();
        Assert.Contains(app == Provider.Grok ? "Nobody is signed in" : "OmniGraft can't", await Problem("get_limits", "accounts"));
        Assert.Equal("Not counted yet.", await Problem("get_tokens", "counted"));
        new TokenLog(store.Root, store: store).Update(store.Saved().Single(a => a.Name == "work"));
        Assert.Null(await Problem("get_tokens", "counted"));
        // It was used just now, and saved no counts.
        temp.File("{}\n", Path.GetRelativePath(temp.Root, store.Saved().Single(a => a.Name == "work").HomeDir!), "sessions", "w", "s", app == Provider.Grok ? "updates.jsonl" : "agents/main/wire.jsonl");
        new TokenLog(store.Root, store: store).Update(store.Saved().Single(a => a.Name == "work"));
        Assert.Contains("isn't known", await Problem("get_tokens", "counted"));
        Assert.DoesNotContain("counted yet", tools.Single(t => t.Name == "get_tokens").About);
    }

    [Fact]
    public async Task What_Grok_marks_as_too_low_is_at_least_that_much()
    {
        var account = store.Add(Provider.Grok, "work");
        var home = Path.GetRelativePath(temp.Root, account.HomeDir!);
        temp.File("""{"info":{"id":"s","cwd":"C:\\work\\shop"}}""", home, "sessions", "w", "s", "summary.json");
        temp.File("""{"turns":[{"turnNumber":1,"endedAt":"2030-05-14T12:00:00Z","usageIsIncomplete":true,"modelUsage":{"grok-4.6":{"inputTokens":100000,"outputTokens":50,"modelCalls":1}}}]}""", home, "sessions", "w", "s", "usage.json");
        async Task<string> Said(params string[] more)
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "omnigraft.exe"), ["tokens", "grok", "work", .. more])
            {
                CreateNoWindow = true, RedirectStandardOutput = true, Environment = { ["OMNIGRAFT_HOME"] = store.Root },
            })!;
            var answer = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            return answer;
        }
        var table = await Said();
        Assert.Contains("$0.20+", table);
        Assert.Contains("Grok marked some of these counts as too low", table);
        Assert.Contains("don't save the use of everything that was stopped", table);
        Assert.DoesNotContain("no known price", table);
        Assert.True(JsonDocument.Parse(await Said("--json")).RootElement[0].GetProperty("isAtLeast").GetBoolean());

        var tools = new McpAnswers(store.Root, () => DateTimeOffset.Now, _ => false, _ => Task.FromResult<IReadOnlyList<ServiceFault>?>([]), store.Saved).Tools;
        var its = tools.Single(t => t.Name == "get_tokens");
        var total = (await its.Look(new Dictionary<string, string> { ["period"] = "all" }, default))["total"]!;
        Assert.Equal((true, true, null), ((bool?)total["tokensAreAtLeast"], (bool?)total["costIsAtLeast"], total["tokensWithoutPrice"]));
        Assert.Contains("'tokensAreAtLeast'", its.About);
    }

    /// Whoever reads such a line looks for the own app in it.
    [Theory]
    [InlineData("The apps are called `", "`claude`", "`chatgpt`", "`antigravity`", "`kimi`", "`grok`")]
    [InlineData("- Run the `claude`", "`codex`", "`agy`", "`kimi`", "`grok`")]
    [InlineData("- Find every copy of `claude`", "`codex`", "`agy`", "`kimi`", "`grok`")]
    [InlineData("| `omnigraft commands`", "`claude`", "`codex`", "`agy`", "`kimi`", "`grok`")]
    [InlineData("| `omnigraft login claude work`", "`claude`", "`codex`", "`kimi`", "`grok`")]
    [InlineData("- Count the tokens ", "Claude Code", "Codex", "Antigravity", "Kimi Code", "Grok Build")]
    [InlineData("- List the past conversations", "Claude Code", "Codex", "Antigravity", "Kimi Code", "Grok Build")]
    [InlineData("- To count tokens, it reads", "Claude Code", "Codex", "Antigravity", "Kimi Code", "Grok Build")]
    [InlineData("- **Conversations** reads", "Claude Code", "Codex", "Antigravity", "Kimi Code", "Grok Build")]
    [InlineData("  Helper agents open", "that started them")]
    public void The_readme_names_every_app_that_has_it(string begin, params string[] names)
    {
        var line = Assert.Single(File.ReadLines(Readme()), l => l.StartsWith(begin, StringComparison.Ordinal));
        Assert.All(names, n => Assert.Contains(n, line));
    }

    private static string Readme([System.Runtime.CompilerServices.CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "README.md");

    /// The real command, for made-up accounts. Never without a name, or it would count this PC's own.
    [Theory, MemberData(nameof(Both))]
    public async Task The_command_counts_their_tokens(Provider app)
    {
        var home = Path.GetRelativePath(temp.Root, store.Add(app, "work").HomeDir!);
        if (app == Provider.Kimi) temp.File("""{"type":"usage.record","model":"kimi-code/k3","usage":{"inputOther":1000,"output":50,"inputCacheRead":0,"inputCacheCreation":0},"time":1905000000000}""" + "\n", home, "sessions", "w", "s", "agents", "main", "wire.jsonl");
        else
        {
            temp.File("""{"info":{"id":"s","cwd":"C:\\work\\shop"}}""", home, "sessions", "w", "s", "summary.json");
            temp.File("""{"turns":[{"turnNumber":1,"endedAt":"2030-05-14T12:00:00Z","modelUsage":{"grok-4.6":{"inputTokens":1000,"outputTokens":50,"modelCalls":1}}}]}""", home, "sessions", "w", "s", "usage.json");
        }
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "omnigraft.exe"), ["tokens", Providers.Key(app), "work", "--by-model", "--json"])
        {
            CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, Environment = { ["OMNIGRAFT_HOME"] = store.Root },
        })!;
        var (answer, problem) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
        await process.WaitForExitAsync();
        Assert.Equal("", await problem);
        var its = Assert.Single(JsonDocument.Parse(await answer).RootElement.EnumerateArray());
        Assert.Equal((app == Provider.Kimi ? "kimi-code/k3" : "grok-4.6", 1050L, 0L), (its.GetProperty("name").GetString(), its.GetProperty("total").GetInt64(), its.GetProperty("tokensWithoutPrice").GetInt64()));
    }

    // Who has neither of them gets the answers of 0.7.32.

    private void HasNeither()
    {
        foreach (var name in new[] { "GROK_HOME", "KIMI_CODE_HOME" }) Set(name, temp.Folder("nobody", name));
        Set("PATH", temp.Folder("nothing"));
    }

    [Fact]
    public void Usage_lists_Grok_only_for_who_has_it()
    {
        HasNeither();
        store.Add(Provider.Claude, "work");
        Provider[] others = [Provider.Claude, Provider.ChatGpt, Provider.Antigravity];
        Assert.Equal([Provider.Claude, .. others], UsageAnswer.Listed(store.All(), null).Select(a => a.Provider).Order());
        Assert.Empty(UsageAnswer.Listed(store.All(), Provider.Grok));
        Assert.Equal("The command of Grok Build, 'grok', wasn't found on this PC, and there is no account of it.", UsageAnswer.WhyNone(store.All(), Provider.Grok));
        // As in 0.7.32, also where Claude itself isn't installed.
        foreach (Provider? app in others.Select(p => (Provider?)p).Prepend(null)) Assert.StartsWith("Usage checks are off", UsageAnswer.WhyNone(store.All(), app));
        // With all others off there is nothing to look at, and nothing that could fail.
        Assert.Empty(UsageAnswer.Listed(store.All().Select(a => others.Contains(a.Provider) ? a with { Paused = true } : a), null));
        temp.File(Grok("https://auth.x.ai/x", "oidc"), "nobody", "GROK_HOME", "auth.json");
        Assert.Equal([Provider.Claude, .. others, Provider.Grok], UsageAnswer.Listed(store.All(), null).Select(a => a.Provider).Order());
        Assert.True(Assert.Single(UsageAnswer.Listed(store.All(), Provider.Grok)).IsDefault);
        Assert.StartsWith("Usage checks are off", UsageAnswer.WhyNone(store.All(), Provider.Grok));
        // One that the person added is always there.
        HasNeither();
        File.Delete(temp.At("nobody", "GROK_HOME", "auth.json"));
        store.Add(Provider.Grok, "side");
        Assert.Equal("side", Assert.Single(UsageAnswer.Listed(store.All(), Provider.Grok)).Name);
    }

    [Fact]
    public void The_json_of_other_apps_has_the_same_fields_as_before()
    {
        var now = new DateTimeOffset(2030, 5, 14, 10, 0, 0, TimeSpan.Zero);
        JsonObject Json(UsageReport report) => JsonSerializer.SerializeToNode(UsageAnswer.Of(Account.Default(Provider.Claude), report, null, now), new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })!.AsObject();
        Limit week = new("Weekly", 10, now.AddDays(3), TimeSpan.FromDays(7));
        var its = Json(new([week], "Max"));
        Assert.Equal("app name plan team source savedResets credits unlimitedCredits extraUsageSpent extraUsageAllowed stopped limits error", string.Join(" ", its.Select(p => p.Key)));
        Assert.Equal("name remainingPercent resets runsOut", string.Join(" ", its["limits"]![0]!.AsObject().Select(p => p.Key)));
        Assert.Equal(("claude", "Max", false, 10.0), ((string?)its["app"], (string?)its["plan"], (bool)its["team"]!, (double)its["limits"]![0]!["remainingPercent"]!));
        Assert.NotNull(its["limits"]![0]!["runsOut"]);
        // Written down long ago: with its time, and without an end that would be over by now.
        its = Json(new([week with { Resets = now.AddHours(1) }]) { AsOf = now.AddDays(-2) });
        Assert.Equal(now.AddDays(-2), (DateTimeOffset)its["asOf"]!);
        Assert.Null(its["limits"]![0]!["runsOut"]);
    }

    [Fact]
    public async Task An_agent_hears_of_them_only_from_who_has_them()
    {
        HasNeither();
        var tools = new McpAnswers(store.Root, () => DateTimeOffset.Now, p => AppParts.HasDesktop(p), _ => Task.FromResult<IReadOnlyList<ServiceFault>?>([]), store.All).Tools;
        var its = (await tools.Single(t => t.Name == "get_limits").Look(new Dictionary<string, string>(), default))["accounts"]!.AsArray();
        Assert.Equal(["Claude", "ChatGPT", "Antigravity"], its.Select(a => a!["app"]!.ToString()));
    }

    [Fact]
    public void An_agent_is_told_of_which_app_nothing_can_be_known()
    {
        Assert.Contains("can't read the limits of Kimi yet, so never say that it has none left", McpAnswers.Instructions);
        Assert.DoesNotContain("tokens of Kimi", McpAnswers.Instructions);
        Assert.Contains("only when Grok is used", McpAnswers.Instructions);
        var limits = new McpAnswers(store.Root, () => DateTimeOffset.Now, _ => false, _ => Task.FromResult<IReadOnlyList<ServiceFault>?>([]), store.Saved).Tools.Single(t => t.Name == "get_limits");
        Assert.Contains("Claude, ChatGPT/Codex, Antigravity and Grok accounts", limits.About);
        Assert.Contains("Those of Kimi can't be read yet", limits.About);
    }

    [Fact]
    public void Kimi_is_signed_in_at_the_site_that_was_chosen()
    {
        Assert.Equal(["login", "--region", "mainland-cn"], KimiGrok.SignInWith(Provider.Kimi, "mainland-cn"));
        Assert.Equal(["login", "--device-auth"], KimiGrok.SignInWith(Provider.Grok, "mainland-cn"));
        temp.File("mainland-cn\n", "kimi", "region");
        Assert.Equal("mainland-cn", KimiGrok.RegionIn(temp.At("kimi")));
        // Only what is known gets into a command.
        temp.File("global --x", "kimi", "region");
        Assert.Null(KimiGrok.RegionIn(temp.At("kimi")));
        Assert.Null(KimiGrok.RegionIn(temp.At("none")));
    }

    [Theory, MemberData(nameof(Both))]
    public void The_usual_account_has_a_folder_to_show_before_there_is_one(Provider app) =>
        Assert.EndsWith(app == Provider.Kimi ? ".kimi-code" : ".grok", AccountFolder.Usual(new([], [KimiGrok.FolderOf(app, @"C:\x")]), _ => false));

    /// Nothing of theirs is open but the command, and it would write its sign-in anew into a folder that is gone.
    [Theory, MemberData(nameof(Both))]
    public void The_files_of_an_account_stay_while_its_command_runs(Provider app)
    {
        var home = store.Add(app, "work").HomeDir!;
        var variable = AppParts.HomeVariable(app);
        var running = RunningCommands.FoldersIn($"PATH=x\0{variable}={home}\0\0");
        Assert.Equal([home], running);
        var busy = new AccountStore(store.Root) { CommandsNow = () => [new(Apps.CliName(app), running)] };
        Assert.Contains("runs as this account", Assert.Throws<GraftException>(() => busy.Remove(app, "work", deleteData: true)).Message);
        Assert.True(Directory.Exists(home));
        new AccountStore(store.Root) { CommandsNow = () => [new(Apps.CliName(app), [home + "-2"])] }.Remove(app, "work", deleteData: true);
        Assert.False(Directory.Exists(home));
    }

    /// Those that lists of other tools name.
    [Theory]
    [InlineData(Provider.Kimi, "KIMI_API_KEY KIMI_CODE_BASE_URL KIMI_CODE_OAUTH_HOST KIMI_CODE_OAUTH_KEY KIMI_CODE_CUSTOM_HEADERS KIMI_CODE_HOME KIMI_MODEL_NAME")]
    [InlineData(Provider.Grok, "GROK_AUTH GROK_AUTH_PATH GROK_LEADER_SOCKET GROK_DEPLOYMENT_KEY GROK_AUTH_PROVIDER_COMMAND GROK_CODE_XAI_API_KEY XAI_API_KEY GROK_HOME")]
    public void What_would_answer_for_another_account_is_known(Provider app, string names) => Assert.All(names.Split(' '), n => Assert.True(KimiGrok.Overrides(app, n)));

    // Options.

    [Theory]
    [InlineData(Provider.Kimi, "-S x")]
    [InlineData(Provider.Kimi, "-r x")]
    [InlineData(Provider.Kimi, "-c")]
    [InlineData(Provider.Kimi, "--session=x")]
    [InlineData(Provider.Grok, "-r x")]
    [InlineData(Provider.Grok, "-c")]
    [InlineData(Provider.Grok, "-s x")]
    [InlineData(Provider.Grok, "--fork-session")]
    public void An_option_that_picks_a_conversation_is_refused(Provider app, string text) => Assert.NotNull(StartOptions.Of(app, text).Problem);

    [Theory]
    [InlineData(Provider.Kimi, "-y")]
    [InlineData(Provider.Kimi, "--auto")]
    [InlineData(Provider.Kimi, "--yes")]
    [InlineData(Provider.Kimi, "--auto-approve")]
    [InlineData(Provider.Grok, "--always-approve")]
    [InlineData(Provider.Grok, "--permission-mode auto")]
    [InlineData(Provider.Grok, "--allow x")]
    [InlineData(Provider.Grok, "--sandbox devbox")]
    [InlineData(Provider.Grok, "--xai-api-base-url x")]
    [InlineData(Provider.Grok, "--cli-chat-proxy-base-url x")]
    public void An_option_that_ends_questions_or_leads_elsewhere_gets_a_warning(Provider app, string text) => Assert.NotNull(StartOptions.Of(app, text).Warning);

    [Theory]
    [InlineData(Provider.Kimi, "-m x --add-dir y")]
    [InlineData(Provider.Kimi, "--plan")]
    [InlineData(Provider.Grok, "-m x")]
    [InlineData(Provider.Grok, "--permission-mode plan")]
    [InlineData(Provider.Grok, "--sandbox read-only")]
    public void Other_options_dont(Provider app, string text) => Assert.Equal((null, null), (StartOptions.Of(app, text).Problem, StartOptions.Of(app, text).Warning));

    [Fact]
    public void Both_can_start_so_that_they_only_plan()
    {
        Assert.Equal(["--plan"], StartOptions.Of(Provider.Kimi, "", "plan").Arguments);
        Assert.Equal(["--permission-mode", "plan"], StartOptions.Of(Provider.Grok, "", "plan").Arguments);
    }

    // Health.

    private static HealthSources Pc(Func<Provider, AppCheck> app) => new()
    {
        App = app, Root = () => "", Added = () => [], All = () => [], Variables = () => [], HasRoom = (_, _) => true, Ask = (_, _) => throw new HttpRequestException(), UsesProxy = _ => false,
        Now = () => DateTimeOffset.UnixEpoch, StartIsBlocked = () => false, OfOrganisation = () => ([], []), AtMost = TimeSpan.FromSeconds(20),
    };

    [Theory, MemberData(nameof(Both))]
    public void The_health_check_expects_no_desktop_app(Provider app)
    {
        var name = app == Provider.Kimi ? "Kimi Code" : "Grok Build";
        var its = HealthCheck.App(Pc(p => new(p, null, null, null, @"C:\made up\tool.exe", "1.2.3")) with { Added = () => [store.Add(app, "work")] }, app);
        Assert.Equal((HealthLevel.Fine, $"{name} is installed", $"Found: command {Apps.CliName(app)} 1.2.3."), (its.Level, its.Title, its.Meaning));
        its = HealthCheck.App(Pc(p => new(p, null, null, null, null, null)), app);
        Assert.Equal((HealthLevel.Fine, $"The command of {name} wasn't found"), (its.Level, its.Title));
    }

    [Theory]
    [InlineData(Provider.Grok, "GROK_AUTH")]
    [InlineData(Provider.Grok, "XAI_API_KEY")]
    [InlineData(Provider.Kimi, "KIMI_MODEL_API_KEY")]
    public void The_health_check_finds_a_key_that_stands_in_for_a_sign_in(Provider app, string name)
    {
        var pc = Pc(p => new(p, null, null, null, p == app ? @"C:\made up\tool.exe" : null, null)) with { Variables = () => [(KeyScope.User, name)] };
        var its = Assert.Single(HealthCheck.Keys(pc));
        Assert.Equal(HealthLevel.WorthKnowing, its.Level);
        Assert.Contains(name, its.Title);
        Assert.Contains(Apps.CliName(app), its.Meaning, StringComparison.OrdinalIgnoreCase);
        // Nobody who doesn't use the app is told of it.
        Assert.Equal(HealthLevel.Fine, Assert.Single(HealthCheck.Keys(pc with { App = p => new(p, null, null, null, null, null) })).Level);
    }

    // Tab.

    [Fact]
    public void Tab_offers_their_accounts_and_tags()
    {
        foreach (var app in new[] { Provider.Kimi, Provider.Grok }) store.Describe(app, store.Add(app, "work").Name, "client", null, false, null);
        store.Describe(Provider.Grok, "default", "mine", null, false, null);
        var known = TabCompletion.Accounts(store.Root, withTags: true);
        Assert.Equal(["default", "work"], known.Where(k => k.App == Provider.Kimi).Select(k => k.Name));
        Assert.Equal(["client"], known.Single(k => k is { App: Provider.Grok, Name: "work" }).Tags);
        Assert.Equal(["mine"], known.Single(k => k is { App: Provider.Grok, Name: "default" }).Tags);
    }
}
