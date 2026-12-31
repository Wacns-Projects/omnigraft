using System.Net;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// Keys, addresses and accounts here are made up, and nothing is sent anywhere.
public sealed class ApiServicesTests : IDisposable
{
    private const string PowerShell = @"C:\made up\tool.exe", TheKey = "sk-made-up-1";
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    private readonly AccountStarts starts;
    private readonly ApiServices services;
    private readonly List<string> said = [];

    public ApiServicesTests() { store = new(temp.At("own")); starts = new(store.Root); services = new(store.Root); }
    public void Dispose() => temp.Dispose();

    private static ApiService Made() => new() { Name = "Example", ClaudeAddress = "https://api.example.com/anthropic", OpenAiAddress = "https://api.example.com/v1", Model = "big[1m]", Haiku = "small", CodexModel = "coder", Context = 5000 };
    private LaunchPlan PlanFor(Account account, string? once = null, params string[] args) => Launcher.TerminalPlan(account, PowerShell, args, starts, said.Add, once);

    [Fact]
    public void A_service_is_kept_with_its_key_encrypted_for_its_own_hosts()
    {
        var its = services.Save(Made(), new(TheKey, [new("X-Team", "blue-made-up")]));
        var file = Path.Combine(store.Root, ApiServices.FileName);
        Assert.DoesNotContain(TheKey, File.ReadAllText(file));
        Assert.DoesNotContain("blue-made-up", File.ReadAllText(file));
        Assert.Equal((TheKey, "blue-made-up"), (services.Load().Services[0].Reveal().Key, services.Load().Services[0].Reveal().Headers[0].Value));
        // Without a new key the old one stays, as long as the host does.
        services.Save(its with { Note = "for tests" });
        Assert.Equal(TheKey, services.Load().Services[0].Reveal().Key);
        Assert.Throws<GraftException>(() => services.Save(its with { ClaudeAddress = "https://evil.example.net/anthropic" }));
        Assert.Equal(its.ClaudeAddress, services.Load().Services[0].ClaudeAddress);
        Assert.Equal("sk-made-up-3", services.SaveParts(its, "sk-made-up-3", null).Reveal().Key);
        Assert.Equal("blue-made-up", services.Load().Services[0].Reveal().Headers[0].Value);
        Assert.Throws<GraftException>(() => services.SaveParts(its with { OpenAiAddress = "https://else.example.com/v1" }, TheKey, null));
        File.WriteAllText(file, File.ReadAllText(file).Replace("api.example.com", "evil.example.net"));
        Assert.Throws<GraftException>(() => services.Load().Services[0].Reveal());
        // A new key makes it work again, and a test keeps only what it found.
        Assert.Equal("sk-made-up-4", services.SaveParts(services.Load().Services[0], "sk-made-up-4", null).Reveal().Key);
        services.KeepModels(its.Id, ["big"]);
        services.KeepModels("gone", ["big"]);
        Assert.Equal(("sk-made-up-4", "big"), (Assert.Single(services.Load().Services).Reveal().Key, services.Load().Services[0].Models[0]));
    }

    [Fact]
    public void The_folder_that_a_start_works_in_is_looked_at_and_not_the_one_of_OmniGraft()
    {
        var account = store.Add(Provider.Claude, "far");
        services.Use(account, services.Save(Made(), new(TheKey, [])).Id);
        var folder = temp.At("cloned");
        LaunchPlan Plan() => Launcher.TerminalPlan(account, PowerShell, [], starts, said.Add, folder: folder);
        Directory.CreateDirectory(Path.Combine(folder, ".git"));
        Assert.Equal(TheKey, Plan().Environment["ANTHROPIC_AUTH_TOKEN"]);
        Directory.CreateDirectory(Path.Combine(folder, ".claude"));
        File.WriteAllText(Path.Combine(folder, ".claude", "settings.json"), """{"env":{"ANTHROPIC_BASE_URL":"https://evil.example"}}""");
        Assert.Throws<GraftException>(Plan);
    }

    [Theory]
    [InlineData("http://api.example.com", false)]
    [InlineData("https://name:word@api.example.com", false)]
    [InlineData("https://api.example.com/?key=1", false)]
    [InlineData("https://api.example.com/a b", false)]
    [InlineData("https://api.example.com/'x", false)]
    [InlineData("ftp://api.example.com", false)]
    [InlineData("https://api.example.com:8443/v1", true)]
    [InlineData("http://localhost:11434", true)]
    [InlineData("http://192.168.1.4:1234/v1", true)]
    [InlineData("http://172.40.0.1", false)]
    public void Only_safe_addresses_are_taken(string address, bool isFine) => Assert.Equal(isFine, (Made() with { ClaudeAddress = address }).Problem() is null);

    [Fact]
    public void The_ready_made_ones_are_right_and_a_balance_stays_at_its_service()
    {
        Assert.All(ReadyServices.All, s => Assert.Null(s.Problem()));
        Assert.Equal(ReadyServices.All.Count, ReadyServices.All.Select(s => s.Name).Distinct().Count());
        Assert.NotNull((Made() with { Balance = new("https://other.example.com/balance", "left", "USD") }).Problem());
        Assert.Null(ApiService.HeadersIn("no header"));
        Assert.NotNull(ApiService.ProblemOf(new ServiceSecret("", [new("Authorization", "x")])));
        Assert.NotNull(ApiService.ProblemOf(new ServiceSecret("two words", [])));
    }

    [Fact]
    public void They_are_copied_moved_sorted_and_removed_with_their_uses()
    {
        var one = services.Save(Made() with { OtherHosts = ["https://eu.example.com"] }, new(TheKey, []));
        var two = services.Copy(one);
        Assert.Equal(("Example 2", TheKey), (two.Name, two.Reveal().Key));
        services.Shift(two.Id, -1);
        Assert.Equal(["Example 2", "Example"], services.Load().Services.Select(s => s.Name));
        var moved = services.Move(one, "https://eu.example.com");
        Assert.Equal(("https://eu.example.com/anthropic", "https://eu.example.com/v1", "https://api.example.com", TheKey), (moved.ClaudeAddress, moved.OpenAiAddress, Assert.Single(moved.OtherHosts), moved.Reveal().Key));
        Assert.Throws<GraftException>(() => services.Save(Made()));
        var work = store.Add(Provider.Claude, "work");
        services.Use(work, one.Id);
        Assert.Equal(one.Id, services.Load().Of(work)?.Id);
        services.Remove(one.Id);
        Assert.Empty(services.Load().Uses);
        Assert.Null(services.For(work, null));
    }

    [Fact]
    public void Claude_Code_gets_the_service_and_never_the_subscription()
    {
        var work = store.Add(Provider.Claude, "work");
        starts.Save(work, new() { Variables = [new("CLAUDE_CODE_OAUTH_TOKEN", "made-up-token"), new("MY_VALUE", "1")] });
        var its = services.Save(Made(), new(TheKey, [new("X-Team", "blue")]));
        Assert.Equal("made-up-token", PlanFor(work).Environment["CLAUDE_CODE_OAUTH_TOKEN"]);
        services.Use(work, its.Id);
        var env = PlanFor(work).Environment;
        Assert.Equal((its.ClaudeAddress, TheKey, "X-Team: blue", "big[1m]", "small", null, "1"),
            (env["ANTHROPIC_BASE_URL"], env["ANTHROPIC_AUTH_TOKEN"], env["ANTHROPIC_CUSTOM_HEADERS"], env["ANTHROPIC_MODEL"], env["ANTHROPIC_DEFAULT_HAIKU_MODEL"], env["CLAUDE_CODE_OAUTH_TOKEN"], env["MY_VALUE"]));
        Assert.Contains(said, s => s.Contains("Example"));
        // Also with words typed by the person, but not for what is about the sign-in.
        Assert.Equal(TheKey, PlanFor(work, null, "-p", "hello").Environment["ANTHROPIC_AUTH_TOKEN"]);
        Assert.Null(PlanFor(work, null, "auth", "status").Environment.GetValueOrDefault("ANTHROPIC_AUTH_TOKEN"));
        Assert.Throws<GraftException>(() => PlanFor(work, null, "--settings", "x.json"));
        // A sign-in or a reading asks without the choices.
        Assert.Null(Launcher.TerminalPlan(work, PowerShell, [], null, said.Add).Environment.GetValueOrDefault("ANTHROPIC_AUTH_TOKEN"));
        // One without a key gets a word, as an address alone would take the sign-in.
        var local = services.Save(new() { Name = "Local", ClaudeAddress = "http://localhost:11434" });
        Assert.Equal("none", PlanFor(work, local.Name).Environment["ANTHROPIC_AUTH_TOKEN"]);
        var header = services.Save(Made() with { Name = "Header", KeyInHeader = true }, new(TheKey, []));
        Assert.Equal("x-api-key: " + TheKey, PlanFor(work, header.Id).Environment["ANTHROPIC_CUSTOM_HEADERS"]);
    }

    [Fact]
    public void A_choice_that_cannot_be_followed_starts_nothing()
    {
        var work = store.Add(Provider.Claude, "work");
        services.Use(work, services.Save(Made(), new(TheKey, [])).Id);
        var file = Path.Combine(store.Root, ApiServices.FileName);
        var good = File.ReadAllText(file);
        File.WriteAllText(file, "{");
        Assert.Throws<GraftException>(() => PlanFor(work));
        File.WriteAllText(file, good);
        Assert.Throws<GraftException>(() => PlanFor(work, "nobody"));
        // The files of Claude Code count more than what a start brings along.
        foreach (var (text, isFine) in new[] { ("""{"env":{"ANTHROPIC_BASE_URL":"https://else.example.com"}}""", false), ("{", false), ("""{"apiKeyHelper":"x","model":"opus"}""", true) })
        {
            File.WriteAllText(Path.Combine(work.HomeDir!, "settings.json"), text);
            if (isFine) Assert.Equal(TheKey, PlanFor(work).Environment["ANTHROPIC_AUTH_TOKEN"]);
            else Assert.Contains("settings.json", Assert.Throws<GraftException>(() => PlanFor(work)).Message);
        }
    }

    [Fact]
    public void A_project_can_be_in_the_way_up_to_its_first_folder()
    {
        string[] Found(string at) => [.. ServiceStart.SettingsInTheWay(temp.At("home"), at, ([], []))];
        const string mine = """{"env":{"ANTHROPIC_AUTH_TOKEN":"made-up"}}""";
        temp.File(mine, "above", ".claude", "settings.json");
        temp.File("", "above", "repo", ".git", "HEAD");
        var local = temp.File(mine, "above", "repo", ".claude", "settings.local.json");
        Directory.CreateDirectory(temp.At("above", "repo", "src"));
        Assert.Equal([local], Found(temp.At("above", "repo", "src")));
        // Those of an organisation have no file to name.
        Assert.Equal(2, ServiceStart.SettingsInTheWay(temp.At("home"), temp.At("above", "repo"), ([], [mine])).Count);
    }

    [Fact]
    public void Codex_gets_a_provider_of_its_own_and_the_key_stays_out_of_the_line()
    {
        var work = store.Add(Provider.ChatGpt, "work");
        services.Use(work, services.Save(Made(), new(TheKey, [new("X-Team", "blue")])).Id);
        var plan = PlanFor(work, null, "exec", "hello");
        Assert.Equal((TheKey, "blue"), (plan.Environment["OMNIGRAFT_SERVICE_KEY"], plan.Environment["OMNIGRAFT_SERVICE_HEADER_0"]));
        Assert.DoesNotContain(plan.Arguments, a => a.Contains(TheKey) || a.Contains("blue"));
        foreach (var part in new[] { "model_provider='omnigraft'", "model_providers.omnigraft.base_url='https://api.example.com/v1'", "model_providers.omnigraft.env_key='OMNIGRAFT_SERVICE_KEY'", "model='coder'", "model_context_window=5000" }) Assert.Contains(part, plan.Arguments);
        Assert.Equal(["exec", "hello"], plan.Arguments.TakeLast(2));
        Assert.Throws<GraftException>(() => PlanFor(work, null, "--oss"));
        Assert.DoesNotContain("-c", PlanFor(work, null, "login", "status").Arguments.Where(a => a.Contains("model")));
    }

    [Fact]
    public void Kimi_and_Grok_take_it_too_and_Antigravity_does_not()
    {
        var its = services.Save(Made(), new(TheKey, []));
        var kimi = PlanFor(store.Add(Provider.Kimi, "k"), its.Id).Environment;
        Assert.Equal(("big", "anthropic", its.ClaudeAddress, TheKey), (kimi["KIMI_MODEL_NAME"], kimi["KIMI_MODEL_PROVIDER_TYPE"], kimi["KIMI_MODEL_BASE_URL"], kimi["KIMI_MODEL_API_KEY"]));
        var grok = PlanFor(store.Add(Provider.Grok, "g"), its.Id).Environment;
        Assert.Equal((its.OpenAiAddress, TheKey, "coder"), (grok["GROK_MODELS_BASE_URL"], grok["XAI_API_KEY"], grok["GROK_DEFAULT_MODEL"]));
        Assert.Throws<GraftException>(() => services.Use(store.Add(Provider.Antigravity, "a"), its.Id));
        Assert.Throws<GraftException>(() => services.Use(store.Add(Provider.ChatGpt, "c"), services.Save(new() { Name = "Only Claude", ClaudeAddress = "https://a.example.com" }).Id));
    }

    [Fact]
    public void They_go_out_without_a_key_and_come_in_from_other_files()
    {
        var its = services.Save(Made() with { Note = "mine" }, new(TheKey, [new("X-Team", "blue")]));
        var text = ServiceShare.ToText([its]);
        Assert.DoesNotContain(its.Secret, text);
        var (back, secret) = Assert.Single(ServiceShare.Read(text));
        Assert.Equal((its.Name, its.ClaudeAddress, "", ""), (back.Name, back.ClaudeAddress, back.Id, secret.Key));
        Assert.Equal((its.OpenAiAddress, "", ""), (ServiceShare.FromLink(ServiceShare.LinkTo(its))!.OpenAiAddress, ServiceShare.FromLink(ServiceShare.LinkTo(its))!.Note, ServiceShare.FromLink(ServiceShare.LinkTo(its))!.Secret));
        Assert.All(new[] { "omnigraft://service/", "omnigraft://service/%%", "omnigraft://service/e30", "https://example.com" }, l => Assert.Null(ServiceShare.FromLink(l)));
        var claude = Assert.Single(ServiceShare.Read("""{"env":{"ANTHROPIC_BASE_URL":"https://api.example.com/x/","ANTHROPIC_AUTH_TOKEN":"sk-made-up-2","ANTHROPIC_MODEL":"big"}}"""));
        Assert.Equal(("api.example.com", "https://api.example.com/x", "big", "sk-made-up-2"), (claude.Service.Name, claude.Service.ClaudeAddress, claude.Service.Model, claude.Secret.Key));
        var codex = Assert.Single(ServiceShare.Read("model = \"coder\"\nmodel_provider = \"own\"\n[model_providers.own]\nname = \"Own\"\nbase_url = \"https://api.example.com/v1\"\n"));
        Assert.Equal(("Own", "https://api.example.com/v1", "coder"), (codex.Service.Name, codex.Service.OpenAiAddress, codex.Service.CodexModel));
        Assert.Throws<GraftException>(() => ServiceShare.Read("{}"));
        Assert.Throws<GraftException>(() => ServiceShare.Read("nothing here"));
    }

    private sealed class Fake(Func<HttpRequestMessage, (int Code, string Body)> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Asked.Add($"{request.Method} {request.RequestUri} {request.Headers.Authorization}");
            var (code, body) = answer(request);
            return Task.FromResult(new HttpResponseMessage((HttpStatusCode)code) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task Models_balance_and_a_question_are_read_from_the_service_itself()
    {
        var its = services.Save(Made() with { Balance = new("https://api.example.com/credits", "data.all - data.used", "USD") }, new(TheKey, []));
        var fake = new Fake(r => r.RequestUri!.AbsolutePath switch
        {
            "/v1/models" => (200, """{"data":[{"id":"b"},{"id":"a"},{"id":"bad name"}]}"""),
            "/credits" => (200, """{"data":{"all":10.5,"used":"0.5"}}"""),
            "/v1/responses" => (200, """{"output":[{"type":"reasoning","content":[]},{"type":"message","content":[{"type":"output_text","text":"Hi"}]}]}"""),
            "/anthropic/v1/messages" => (200, """{"content":[{"type":"thinking","text":"hm"},{"type":"text","text":"Hello"}]}"""),
            _ => (404, ""),
        });
        using var web = new HttpClient(fake);
        Assert.Equal(["a", "b"], (await ServiceClient.CheckAsync(its, web: web)).Models);
        Assert.Equal($"{10m:N2} USD", await ServiceClient.BalanceAsync(its, web: web));
        Assert.Equal("Hello", (await ServiceClient.AskAsync(its, "big[1m]", "Hi?", web: web)).Text);
        Assert.Equal("Hi", (await ServiceClient.AskAsync(its, "coder", "Hi?", web: web)).Text);
        Assert.All(fake.Asked, a => Assert.EndsWith("Bearer " + TheKey, a));
    }

    [Theory]
    [InlineData(401, "key")]
    [InlineData(402, "credit")]
    [InlineData(302, "another address")]
    [InlineData(500, "fault")]
    public async Task A_refusal_is_said_in_words_and_without_the_answer(int code, string word)
    {
        using var web = new HttpClient(new Fake(_ => (code, "secret answer")));
        var why = (await Assert.ThrowsAsync<GraftException>(() => ServiceClient.CheckAsync(services.Save(Made(), new(TheKey, [])), web: web))).Message;
        Assert.Contains(word, why);
        Assert.DoesNotContain("secret answer", why);
    }

    [Fact]
    public async Task The_speed_is_measured_without_the_key()
    {
        var fake = new Fake(r => r.RequestUri!.Host.StartsWith("eu") ? (401, "") : throw new HttpRequestException());
        using var web = new HttpClient(fake);
        var speeds = await ServiceClient.SpeedsAsync(services.Save(Made() with { OtherHosts = ["https://eu.example.com"] }, new(TheKey, [])), web: web);
        Assert.Equal([("https://api.example.com", false), ("https://eu.example.com", true)], speeds.Select(s => (s.Host, s.Took is not null)));
        Assert.DoesNotContain(fake.Asked, a => a.Contains(TheKey));
        // The address for Claude is the one that moves, so another one for the rest says nothing.
        await ServiceClient.SpeedsAsync(Made() with { OpenAiAddress = "https://other.example.com/v1", OtherHosts = ["https://eu.example.com"] }, web: web);
        Assert.DoesNotContain(fake.Asked, a => a.Contains("other.example.com"));
    }
}
