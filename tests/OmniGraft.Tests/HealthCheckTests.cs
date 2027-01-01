using System.Net;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class HealthCheckTests : IDisposable
{
    private const string Secret = "sk-made-up-secret";
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
    private readonly ScratchFolder temp = new();
    public void Dispose() => temp.Dispose();

    private static AppCheck There(Provider app) => new(app, @"C:\apps\app.exe", "1.2.3", null, @"C:\apps\tool.exe", "4.5.6");
    private static AppCheck Gone(Provider app) => new(app, null, null, null, null, null);
    private Account Made(string name, Provider app = Provider.Claude) => new() { Provider = app, Name = name, DataDir = temp.At(name), HomeDir = temp.At(name, "home") };
    private static Task<HttpResponseMessage> Answers(HttpStatusCode status = HttpStatusCode.OK, DateTimeOffset? at = null) => Task.FromResult(new HttpResponseMessage(status) { Headers = { Date = at ?? Now } });

    /// A PC on which nothing is wrong, and nothing is real.
    private HealthSources Pc() => new()
    {
        App = There, Root = () => temp.At("own"), Added = () => [], All = () => [], Variables = () => [], HasRoom = (_, _) => true,
        Ask = (_, _) => Answers(), UsesProxy = _ => false, Now = () => Now, StartIsBlocked = () => false, OfOrganisation = () => ([], []), AtMost = TimeSpan.FromSeconds(20),
    };

    private static async Task<List<HealthFinding>> Wrong(HealthSources pc) => (await HealthCheck.RunAsync(pc)).Findings.Where(f => f.Level != HealthLevel.Fine).ToList();

    [Fact]
    public async Task A_PC_without_a_problem_has_only_fine_findings_and_no_steps()
    {
        var result = await HealthCheck.RunAsync(Pc());
        Assert.False(result.WasStopped);
        Assert.All(result.Findings, f => Assert.Equal((HealthLevel.Fine, null), (f.Level, f.Step)));
        Assert.Contains(result.Findings, f => f.Title == "The clock of this PC is right");
    }

    [Fact]
    public async Task An_app_that_is_not_installed_matters_only_with_accounts_of_it()
    {
        var pc = Pc() with { App = p => p == Provider.Antigravity ? Gone(p) : There(p) };
        Assert.Empty(await Wrong(pc));
        var found = Assert.Single(await Wrong(pc with { Added = () => [Made("a", Provider.Antigravity), Made("b", Provider.Antigravity), Made("c")] }));
        Assert.Equal((HealthLevel.NeedsYou, HealthPlace.Commands), (found.Level, found.Step!.Place));
        Assert.StartsWith("2 added accounts", found.Meaning);
    }

    [Fact]
    public async Task An_app_that_is_gone_matters_for_added_accounts_also_when_its_command_is_there()
    {
        var pc = Pc() with { App = p => There(p) with { Desktop = null, DesktopVersion = null } };
        Assert.Empty(await Wrong(pc));
        var found = Assert.Single(await Wrong(pc with { Added = () => [Made("a", Provider.ChatGpt)] }));
        Assert.Equal((HealthLevel.WorthKnowing, "The app of ChatGPT isn't there"), (found.Level, found.Title));
        Assert.StartsWith("1 added account can't be opened in it", found.Meaning);
    }

    [Theory]
    [InlineData(KeyScope.User, HealthPlace.Variables)]
    [InlineData(KeyScope.Machine, HealthPlace.AllVariables)]
    [InlineData(KeyScope.Process, HealthPlace.ByHand)]
    public async Task A_saved_key_is_named_with_where_it_is(KeyScope scope, HealthPlace leads)
    {
        // Every program also has what Windows saved, which is no finding of its own.
        var pc = Pc() with { Variables = () => [(scope, "anthropic_api_key"), (KeyScope.Process, "ANTHROPIC_API_KEY"), (KeyScope.User, "PATH")] };
        var found = Assert.Single(await Wrong(pc));
        Assert.Contains("ANTHROPIC_API_KEY", found.Title);
        Assert.Equal((HealthLevel.WorthKnowing, leads), (found.Level, found.Step!.Place));
        // What is open keeps it, OmniGraft too, so deleting it isn't all.
        Assert.Contains("quit OmniGraft", found.Step.Tell);
        Assert.Contains("quit OmniGraft", found.Step.Beside, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("terminal", found.Step.Beside);
        // The window says it too, when the button fails.
        Assert.DoesNotContain("this terminal", found.Step.Tell);
        if (scope == KeyScope.Process) Assert.Contains("after OmniGraft started", found.Meaning);
        if (scope == KeyScope.Machine) Assert.Contains("Choose Environment Variables", found.Step.Beside);
        // Without the tool, nothing uses it.
        Assert.Empty(await Wrong(pc with { App = p => p == Provider.Claude ? Gone(p) : There(p) }));
    }

    [Fact]
    public async Task Keys_of_both_tools_are_told_apart()
    {
        var found = await Wrong(Pc() with { Variables = () => [(KeyScope.User, "OPENAI_API_KEY"), (KeyScope.User, "CODEX_API_KEY"), (KeyScope.User, "ANTHROPIC_AUTH_TOKEN")] });
        Assert.Equal(["Windows has ANTHROPIC_AUTH_TOKEN saved for you", "Windows has CODEX_API_KEY saved for you"], found.Select(f => f.Title));
        Assert.Contains("runs that ask you nothing, such as codex exec", found[1].Meaning);
        // Codex doesn't sign in with that one, and other programs need it.
        Assert.Empty(await Wrong(Pc() with { Variables = () => [(KeyScope.User, "OPENAI_API_KEY")] }));
        Assert.StartsWith("Codex uses CODEX_ACCESS_TOKEN instead", Assert.Single(await Wrong(Pc() with { Variables = () => [(KeyScope.User, "CODEX_ACCESS_TOKEN")] })).Meaning);
    }

    [Theory]
    [InlineData("ANTHROPIC_API_KEY", true)]
    [InlineData("ANTHROPIC_AUTH_TOKEN", true)]
    [InlineData("ANTHROPIC_BASE_URL", true)]
    // The documentation doesn't say it of these.
    [InlineData("CLAUDE_CODE_OAUTH_TOKEN", false)]
    [InlineData("ANTHROPIC_CUSTOM_HEADERS", false)]
    [InlineData("CLAUDE_CODE_USE_BEDROCK", false)]
    public async Task What_the_Claude_app_leaves_alone_is_said_only_where_it_is_documented(string name, bool isSaid)
    {
        var found = Assert.Single(await Wrong(Pc() with { Added = () => [Made("work")], Variables = () => [(KeyScope.User, name)] }));
        Assert.Equal(isSaid, found.Meaning.Contains("The Claude app doesn't use"));
        Assert.DoesNotContain("added account", found.Meaning);
    }

    [Theory]
    [InlineData("a cloud provider", "CLAUDE_CODE_USE_BEDROCK")]
    [InlineData("a cloud provider", "CLAUDE_CODE_USE_VERTEX")]
    [InlineData("a cloud provider", "CLAUDE_CODE_USE_FOUNDRY")]
    [InlineData("a cloud provider", "CLAUDE_CODE_USE_ANTHROPIC_AWS")]
    [InlineData("an Anthropic profile", "ANTHROPIC_PROFILE")]
    [InlineData("an organisation", "ANTHROPIC_FEDERATION_RULE_ID", "ANTHROPIC_ORGANIZATION_ID")]
    [InlineData("another address", "ANTHROPIC_BASE_URL", "ANTHROPIC_AUTH_TOKEN")]
    public async Task What_a_company_sets_up_is_named_and_nobody_is_told_to_delete_it(string does, params string[] names)
    {
        foreach (var scope in new[] { KeyScope.User, KeyScope.Machine })
        {
            var found = Assert.Single(await Wrong(Pc() with { Variables = () => names.Select(n => (scope, n)).ToList() }));
            Assert.All(names, n => Assert.Contains(n, found.Title));
            Assert.Contains(does, found.Meaning);
            Assert.Equal(HealthPlace.ByHand, found.Step!.Place);
            Assert.DoesNotContain("delete", found.Meaning + found.Step.Tell + found.Step.Beside, StringComparison.OrdinalIgnoreCase);
        }
        // Also in a file of Claude Code.
        temp.File($$"""{ "env": { {{string.Join(", ", names.Select(n => $"\"{n}\": \"1\""))}} } }""", "work", "home", "settings.json");
        var inFile = Assert.Single(await Wrong(Pc() with { All = () => [Made("work")] }));
        Assert.Contains(names[0], inFile.Title);
        Assert.DoesNotContain("take the line out", inFile.Step!.Tell);
    }

    [Fact]
    public async Task Half_of_a_pair_and_a_provider_that_is_off_stand_in_for_nothing()
    {
        Assert.Empty(await Wrong(Pc() with { Variables = () => [(KeyScope.User, "ANTHROPIC_ORGANIZATION_ID")] }));
        // How each row of the documentation switches one off.
        foreach (var off in new[] { "0", "false", "no", "OFF", "", " " }) Assert.All(SavedKeys.Providers, p => Assert.False(SavedKeys.Counts(p, off)));
        Assert.All(SavedKeys.Providers, p => Assert.True(SavedKeys.Counts(p, "1")));
        var values = new Dictionary<string, object?> { ["CLAUDE_CODE_USE_BEDROCK"] = "0", ["claude_code_use_vertex"] = "False", ["CLAUDE_CODE_USE_FOUNDRY"] = "1", ["ANTHROPIC_API_KEY"] = "  ", ["CODEX_API_KEY"] = "0" };
        Assert.Equal(["CLAUDE_CODE_USE_FOUNDRY", "CODEX_API_KEY"], SavedKeys.Filled(values.Keys, n => values[n]));
    }

    [Fact]
    public async Task What_an_organisation_sets_for_Claude_Code_is_found_without_its_values()
    {
        var file = temp.File($$"""{ "apiKeyHelper": "{{Secret}}" }""", "managed", "managed-settings.json");
        var pc = Pc() with { All = () => [Made("work")], OfOrganisation = () => ([file, temp.At("managed", "none.json")], [$$"""{ "env": { "ANTHROPIC_BASE_URL": "{{Secret}}" } }"""]) };
        var found = Assert.Single(await Wrong(pc));
        Assert.Equal(("Your organisation's settings for Claude Code have ANTHROPIC_BASE_URL and apiKeyHelper", HealthPlace.ByHand, 0), (found.Title, found.Step!.Place, found.Accounts.Count));
        Assert.DoesNotContain(Secret, found.ToString());
        Assert.StartsWith("Claude Code can use apiKeyHelper instead", found.Meaning);
        // So the window offers no assistant there.
        Assert.True(found.IsNearKeys);
        // What is sent to one account, as Claude Code keeps it.
        temp.File("""{ "env": { "CLAUDE_CODE_USE_VERTEX": "1" } }""", "work", "home", "remote-settings.json");
        found = Assert.Single(await Wrong(pc with { OfOrganisation = () => ([], []) }));
        Assert.Equal(("Your organisation's settings for Claude Code have CLAUDE_CODE_USE_VERTEX", "work"), (found.Title, Assert.Single(found.Accounts).Name));
        File.Delete(temp.At("work", "home", "remote-settings.json"));
        Assert.Equal("Your organisation's settings for Claude Code couldn't be checked for keys", Assert.Single(await Wrong(pc with { OfOrganisation = () => ([], ["{ broken"]) })).Title);
    }

    [Fact]
    public async Task A_file_that_is_held_or_denied_is_not_called_fine_and_not_damaged()
    {
        temp.File("{}", "own", "settings.json");
        temp.File("[]", "own", "tags.json");
        using (new FileStream(temp.At("own", "tags.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        using (Denied.Reading(temp.At("own", "settings.json")))
        {
            var found = await Wrong(Pc());
            Assert.Equal(["OmniGraft's settings can't be read", "A file of OmniGraft can't be read"], found.Select(f => f.Title));
            Assert.Contains("no right to read settings.json", found[0].Meaning);
            Assert.Contains("Another program is using tags.json", found[1].Meaning);
            Assert.All(found, f => Assert.DoesNotContain("damaged", f.ToString()));
            Assert.DoesNotContain("replaces", found[0].Meaning);
        }
        Assert.Empty(await Wrong(Pc()));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.Found)]
    public async Task A_block_page_proves_a_connection_but_is_no_answer(HttpStatusCode status)
    {
        async Task<HttpResponseMessage> Blocked() { var its = await Answers(status); its.Headers.Location = new("https://block.example/page"); return its; }
        var result = await HealthCheck.RunAsync(Pc() with { Ask = (_, _) => Blocked() });
        var found = Assert.Single(result.Of(HealthLevel.WorthKnowing));
        Assert.Equal("status.claude.com, status.openai.com and github.com didn't answer as expected", found.Title);
        Assert.Contains("updates", found.Meaning);
        Assert.Contains("faults of ChatGPT", found.Meaning);
        Assert.Empty(result.Of(HealthLevel.NeedsYou));
        Assert.DoesNotContain(result.Findings, f => f.Title == "The internet connection works");
        // Its time is as good as any.
        Assert.Contains(result.Findings, f => f.Title == "The clock of this PC is right");
    }

    [Fact]
    public async Task GitHub_answers_by_leading_on_to_its_newest_version()
    {
        async Task<HttpResponseMessage> Leads() { var its = await Answers(HttpStatusCode.Found); its.Headers.Location = new("https://github.com/made-up/download/v1/releases.win.json"); return its; }
        Assert.Empty(await Wrong(Pc() with { Ask = (to, _) => to.Host == "github.com" ? Leads() : Answers() }));
        Assert.Contains("ChatGPT", Assert.Single(await Wrong(Pc() with { Ask = (to, _) => to.Host == "status.openai.com" ? Leads() : to.Host == "github.com" ? Leads() : Answers() })).Meaning);
    }

    [Fact]
    public async Task Where_requests_go_is_not_called_a_key()
    {
        var found = Assert.Single(await Wrong(Pc() with { Variables = () => [(KeyScope.User, "ANTHROPIC_BASE_URL"), (KeyScope.User, "ANTHROPIC_CUSTOM_HEADERS")] }));
        Assert.Contains("another address", found.Meaning);
        Assert.DoesNotContain("instead of your sign-in", found.Meaning);
    }

    [Fact]
    public async Task Every_list_of_OmniGraft_is_looked_at()
    {
        foreach (var name in Core.OwnFiles.Lists.Except(["accounts.json", "more-accounts.json"]))
        {
            Assert.Equal(OwnKind.Lists, Core.OwnFiles.KindOf([name], default, default));
            var file = temp.File("nothing", "own", name);
            Assert.Contains(name, Assert.Single(await Wrong(Pc())).Meaning);
            File.Delete(file);
        }
    }

    [Fact]
    public async Task A_variable_with_nothing_in_it_is_no_key()
    {
        var values = new Dictionary<string, object?> { ["ANTHROPIC_API_KEY"] = "", ["CODEX_API_KEY"] = Secret, ["GONE"] = null };
        Assert.Equal(["CODEX_API_KEY"], SavedKeys.Filled(values.Keys, n => values[n]));
        // Some empty a key there, so that Claude Code doesn't use the one of Windows.
        temp.File("""{ "env": { "ANTHROPIC_API_KEY": "" } }""", "work", "home", "settings.json");
        Assert.Empty(await Wrong(Pc() with { All = () => [Made("work")] }));
    }

    [Fact]
    public async Task A_key_in_the_settings_of_an_account_is_found_without_its_value()
    {
        var file = temp.File($$"""{ "env": { "ANTHROPIC_API_KEY": "{{Secret}}", "OTHER": "x" }, "apiKeyHelper": "{{Secret}}" }""", "work", "home", "settings.json");
        temp.File("""{ "env": { "OTHER": "x" } }""", "free", "home", "settings.json");
        temp.File("{ broken", "bad", "home", "settings.json");
        var wrong = await Wrong(Pc() with { All = () => [Made("free"), Made("bad"), Made("work"), Made("none")] });
        Assert.Equal(("The settings of a Claude account couldn't be checked for keys", "bad"), (wrong[0].Title, Assert.Single(wrong[0].Accounts).Name));
        var found = wrong[1];
        Assert.Equal(2, wrong.Count);
        Assert.Equal(("work", file, HealthPlace.File), (Assert.Single(found.Accounts).Name, found.File, found.Step!.Place));
        Assert.Contains("ANTHROPIC_API_KEY and apiKeyHelper", found.Title);
        Assert.DoesNotContain(Secret, found.ToString());
        // The name can be hidden, so it is in no text.
        Assert.DoesNotContain("work", found.Title + found.Meaning + found.Step.Tell);
    }

    [Fact]
    public async Task Damaged_files_of_OmniGraft_are_found_and_left_as_they_are()
    {
        temp.File("{ broken", "own", "settings.json");
        temp.File("{}", "own", "marks.json");
        temp.File("nothing", "own", "tags.json");
        var found = await Wrong(Pc() with { Added = () => throw new GraftException("C:\\Users\\jane is damaged") });
        Assert.Equal(["The list of accounts can't be read", "OmniGraft's settings can't be read", "A file of OmniGraft can't be read"], found.Select(f => f.Title));
        Assert.Contains("tags.json", found[2].Meaning);
        Assert.All(found, f => Assert.Equal(HealthPlace.OwnFolder, f.Step!.Place));
        Assert.DoesNotContain("jane", string.Concat(found));
        Assert.Equal("{ broken", File.ReadAllText(temp.At("own", "settings.json")));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("3")]
    public async Task Settings_that_are_JSON_but_no_settings_are_not_called_fine(string text)
    {
        // OmniGraft starts with the original settings then, as with a broken file.
        temp.File(text, "own", "settings.json");
        // A list belongs in this one.
        temp.File("[]", "own", "tags.json");
        var found = Assert.Single(await Wrong(Pc()));
        Assert.Equal((HealthLevel.NeedsYou, "OmniGraft's settings can't be read"), (found.Level, found.Title));
        Assert.Contains("copy that file first", found.Meaning);
    }

    [Fact]
    public async Task Terminal_options_that_cannot_be_read_need_the_person_as_no_account_starts_there()
    {
        // JSON, but not what belongs there.
        temp.File("{}", "own", "starts.json");
        temp.File("nothing", "own", "terminal.json");
        temp.File("nothing", "own", "short-commands.json");
        var found = await Wrong(Pc());
        Assert.Equal([(HealthLevel.NeedsYou, "The terminal options of your accounts can't be read"), (HealthLevel.WorthKnowing, "2 files of OmniGraft can't be read")], found.Select(f => (f.Level, f.Title)));
        Assert.Contains("starts.json", found[0].Meaning);
        Assert.Contains("short-commands.json", found[1].Meaning);
    }

    [Fact]
    public async Task Nothing_is_called_fine_that_was_not_looked_at()
    {
        static HealthFinding Fine(HealthResult its) => its.Findings.Single(f => f.Title == "No saved key stands in for a sign-in");
        var pc = Pc() with { Variables = () => [(KeyScope.User, "CODEX_API_KEY")], App = p => p == Provider.ChatGpt ? Gone(p) : There(p) };
        Assert.Contains("CODEX_API_KEY is set", Fine(await HealthCheck.RunAsync(pc)).Meaning);
        Assert.DoesNotContain("Claude", Fine(await HealthCheck.RunAsync(Pc() with { App = p => p == Provider.Claude ? Gone(p) : There(p) })).Meaning);
        var linux = Made("linux") with { DataDir = @"\\wsl.localhost\Made-up\home\you\.claude", HomeDir = @"\\wsl.localhost\Made-up\home\you\.claude" };
        Assert.Contains("Linux", Fine(await HealthCheck.RunAsync(Pc() with { All = () => [linux] })).Meaning);
        Assert.Contains((await HealthCheck.RunAsync(Pc() with { All = () => throw new GraftException("jane") })).Of(HealthLevel.WorthKnowing), f => f.Title == "The settings of Claude Code couldn't be checked for keys");
    }

    [Theory]
    [InlineData("https_proxy", KeyScope.User, HealthPlace.Variables)]
    [InlineData("ALL_PROXY", KeyScope.Machine, HealthPlace.AllVariables)]
    public async Task A_proxy_out_of_a_variable_is_not_blamed_on_the_settings_of_Windows(string name, KeyScope scope, HealthPlace leads)
    {
        var pc = Pc() with { Variables = () => [(KeyScope.Process, name), (scope, name)], UsesProxy = _ => true };
        foreach (var why in new[] { HttpRequestError.ConnectionError, HttpRequestError.ProxyTunnelError })
        {
            var found = Assert.Single(await Wrong(pc with { Ask = (_, _) => throw new HttpRequestException(why) }));
            Assert.Equal(leads, found.Step!.Place);
            Assert.Contains(name.ToUpperInvariant(), found.Meaning);
            Assert.DoesNotContain("Windows sends", found.Meaning);
        }
    }

    [Fact]
    public async Task A_proxy_only_for_plain_addresses_turns_off_that_of_Windows()
    {
        var pc = Pc() with { Variables = () => [(KeyScope.Process, "HTTP_PROXY")], Ask = (_, _) => throw new HttpRequestException(HttpRequestError.ConnectionError) };
        var found = Assert.Single(await Wrong(pc));
        Assert.Equal(HealthPlace.Network, found.Step!.Place);
        Assert.Contains("HTTP_PROXY is set", found.Meaning);
        Assert.DoesNotContain("HTTP_PROXY", Assert.Single(await Wrong(pc with { Variables = () => [] })).Meaning);
    }

    [Theory]
    [InlineData(100, HealthLevel.NeedsYou)]
    [InlineData(500, HealthLevel.WorthKnowing)]
    public async Task Little_space_leads_to_Storage(int megabytes, HealthLevel level)
    {
        var found = Assert.Single(await Wrong(Pc() with { HasRoom = (_, needed) => (long)megabytes << 20 >= needed }));
        Assert.Equal((level, HealthPlace.Storage), (found.Level, found.Step!.Place));
    }

    [Fact]
    public async Task A_start_that_Windows_blocks_is_worth_knowing() =>
        Assert.Equal(HealthPlace.StartupApps, Assert.Single(await Wrong(Pc() with { StartIsBlocked = () => true })).Step!.Place);

    [Theory]
    [InlineData(HttpRequestError.NameResolutionError, false, HealthPlace.Network)]
    [InlineData(HttpRequestError.ConnectionError, false, HealthPlace.Network)]
    [InlineData(HttpRequestError.ConnectionError, true, HealthPlace.Proxy)]
    [InlineData(HttpRequestError.ProxyTunnelError, true, HealthPlace.Proxy)]
    [InlineData(HttpRequestError.SecureConnectionError, false, HealthPlace.Clock)]
    public async Task Without_a_connection_the_step_fits_the_reason(HttpRequestError why, bool proxy, HealthPlace leads)
    {
        var found = Assert.Single(await Wrong(Pc() with { Ask = (_, _) => throw new HttpRequestException(why, "proxy.jane.example"), UsesProxy = _ => proxy }));
        Assert.Equal((HealthLevel.NeedsYou, leads), (found.Level, found.Step!.Place));
        Assert.DoesNotContain("jane", found.ToString());
    }

    [Fact]
    public async Task A_proxy_that_wants_a_sign_in_is_no_answer() =>
        Assert.Equal(HealthPlace.Proxy, Assert.Single(await Wrong(Pc() with { Ask = (_, _) => Answers(HttpStatusCode.ProxyAuthenticationRequired) })).Step!.Place);

    [Fact]
    public async Task One_site_that_is_away_is_not_the_whole_internet()
    {
        var found = Assert.Single(await Wrong(Pc() with { Ask = (to, _) => to.Host == "github.com" ? throw new HttpRequestException(HttpRequestError.ConnectionError) : Answers() }));
        Assert.Equal((HealthLevel.WorthKnowing, "github.com can't be reached"), (found.Level, found.Title));
        Assert.Contains("updates", found.Meaning);
    }

    [Theory]
    [InlineData(4, null)]
    [InlineData(-4, null)]
    [InlineData(7, "7 minutes ahead")]
    [InlineData(-180, "3 hours behind")]
    [InlineData(4320, "3 days ahead")]
    public async Task The_clock_is_compared_with_the_answers(int minutes, string? off)
    {
        var found = await Wrong(Pc() with { Ask = (_, _) => Answers(at: Now.AddMinutes(-minutes)) });
        if (off is null) Assert.Empty(found);
        else Assert.Equal(("The clock of this PC is " + off, HealthPlace.Clock), (Assert.Single(found).Title, found[0].Step!.Place));
    }

    [Fact]
    public void Only_addresses_that_OmniGraft_asks_anyway_are_asked() =>
        Assert.Equal([ServiceStatus.AddressOf(Provider.Claude), ServiceStatus.AddressOf(Provider.ChatGpt), "https://github.com/Wacns-Projects/omnigraft/releases/latest/download/releases.win.json"], HealthCheck.Addresses.Select(a => a.Address.AbsoluteUri));

    [Fact]
    public async Task A_check_that_hangs_or_fails_does_not_hold_the_others()
    {
        using var never = new ManualResetEventSlim();
        var failures = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        // None of them hears that it should end.
        var pc = Pc() with { AtMost = TimeSpan.FromSeconds(3), HasRoom = (_, _) => { never.Wait(); return true; }, StartIsBlocked = () => throw new InvalidOperationException("jane") };
        var result = await HealthCheck.RunAsync(pc, failed: failures.Enqueue).WaitAsync(TimeSpan.FromSeconds(60));
        never.Set();
        Assert.False(result.WasStopped);
        Assert.Equal(["The space on the disk couldn't be checked", "The start with Windows couldn't be checked"], result.Of(HealthLevel.WorthKnowing).Select(f => f.Title));
        Assert.Contains("too long", result.Of(HealthLevel.WorthKnowing)[0].Meaning);
        Assert.Contains(result.Findings, f => f.Title == "The internet connection works");
        Assert.DoesNotContain("jane", string.Concat(result.Findings));
        Assert.Equal(2, failures.Count);
    }

    [Fact]
    public async Task The_checks_run_beside_each_other()
    {
        using var later = new ManualResetEventSlim();
        // The first one is only done when one of the last has begun.
        var pc = Pc() with { App = p => p != Provider.Claude || later.Wait(TimeSpan.FromSeconds(10)) ? There(p) : Gone(p), StartIsBlocked = () => { later.Set(); return false; } };
        Assert.Contains((await HealthCheck.RunAsync(pc)).Findings, f => f.Title == "Claude is installed");
    }

    [Fact]
    public async Task Stopping_keeps_what_was_found()
    {
        using var stop = new CancellationTokenSource();
        var done = 0;
        var result = await HealthCheck.RunAsync(Pc() with { Ask = async (_, cancel) => { await Task.Delay(Timeout.Infinite, cancel); throw new InvalidOperationException(); } },
            count => { done = count; if (count == HealthCheck.Count - 1) stop.Cancel(); }, stop.Token);
        Assert.True(result.WasStopped);
        Assert.Equal((HealthCheck.Count - 1, done), (result.Done, result.Done));
        Assert.Contains(result.Findings, f => f.Title == "Claude is installed");
        Assert.DoesNotContain(result.Findings, f => f.Title.Contains("internet"));
    }
}
