using System.Net;
using System.Net.Sockets;
using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// Nothing here leaves this PC: the only proxy there is runs in the test itself.
[Collection(ProcessEnvironment.Name)]
public sealed class InternetTests : IDisposable
{
    private const string Secret = "made up: päss";
    private readonly ScratchFolder temp = new();
    private readonly Func<InternetChoice> before = Internet.Choice;
    public void Dispose() { Internet.Choice = before; temp.Dispose(); }

    /// Answers every request itself with 200, and notes what it was asked and by whom.
    private sealed class Proxy : IDisposable
    {
        private readonly TcpListener its = new(IPAddress.Loopback, 0);
        public List<(string To, string? Sign)> Asked { get; } = [];
        public string? Wants { get; init; }
        public string Address => $"127.0.0.1:{((IPEndPoint)its.LocalEndpoint).Port}";
        public Proxy() { its.Start(); _ = RunAsync(); }
        public void Dispose() => its.Stop();

        private async Task RunAsync()
        {
            try { while (true) _ = AnswerAsync(await its.AcceptTcpClientAsync()); }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException) { }
        }

        private async Task AnswerAsync(TcpClient client)
        {
            using var end = client;
            using var read = new StreamReader(client.GetStream(), Encoding.ASCII);
            while (await read.ReadLineAsync() is { } first)
            {
                string? sign = null;
                while (await read.ReadLineAsync() is { Length: > 0 } line)
                    if (line.StartsWith("Proxy-Authorization: Basic ", StringComparison.OrdinalIgnoreCase)) sign = Encoding.UTF8.GetString(Convert.FromBase64String(line[27..]));
                lock (Asked) Asked.Add((first.Split(' ')[1], sign));
                var refused = Wants is not null && sign != Wants;
                await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(refused ? "HTTP/1.1 407 No\r\nProxy-Authenticate: Basic realm=\"x\"\r\nContent-Length: 0\r\n\r\n" : "HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nok"));
            }
        }
    }

    private static InternetChoice Own(string address, string user = "", string password = "") => new() { Proxy = ProxyUse.Own, Address = address, User = user, Password = ProxyPassword.Hide(password, address, user) };

    [Fact]
    public async Task While_offline_nothing_is_sent_and_the_reason_is_said_also_by_a_client_that_was_used_before()
    {
        using var proxy = new Proxy();
        var now = Own(proxy.Address);
        using var http = new HttpClient(Internet.Handler(InternetUse.Limits, choice: () => now));
        Assert.Equal("ok", await http.GetStringAsync("http://a.invalid/"));
        now = now with { Offline = true };
        Assert.Equal(InternetChoice.IsOffline, (await Assert.ThrowsAsync<OfflineException>(() => http.GetStringAsync("http://a.invalid/"))).Message);
        now = now with { Offline = false };
        Assert.Equal("ok", await http.GetStringAsync("http://a.invalid/"));
        Assert.Equal(2, proxy.Asked.Count);
    }

    [Fact]
    public async Task Another_proxy_name_or_password_counts_from_the_next_request_on()
    {
        using var first = new Proxy { Wants = $"kim:{Secret}" };
        using var second = new Proxy();
        var now = Own(first.Address, "kim", "an old one");
        using var http = new HttpClient(Internet.Handler(InternetUse.Limits, choice: () => now));
        Assert.Equal(HttpStatusCode.ProxyAuthenticationRequired, (await http.GetAsync("http://a.invalid/")).StatusCode);
        now = Own(first.Address, "kim", Secret);
        Assert.Equal("ok", await http.GetStringAsync("http://a.invalid/"));
        Assert.Equal($"kim:{Secret}", first.Asked[^1].Sign);
        var asked = first.Asked.Count;
        now = Own(second.Address);
        Assert.Equal("ok", await http.GetStringAsync("http://b.invalid/"));
        Assert.Equal((asked, ("http://b.invalid/", (string?)null)), (first.Asked.Count, Assert.Single(second.Asked)));
    }

    [Fact]
    public async Task An_exception_goes_past_the_proxy_and_without_a_proxy_nothing_goes_there()
    {
        using var proxy = new Proxy();
        var now = Own(proxy.Address) with { Except = "other.example, *.invalid" };
        using var http = new HttpClient(Internet.Handler(InternetUse.Limits, choice: () => now));
        // There is no such site, so only the proxy could have answered.
        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetStringAsync("http://a.invalid/"));
        now = Own(proxy.Address) with { Proxy = ProxyUse.None };
        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetStringAsync("http://a.invalid/"));
        Assert.Empty(proxy.Asked);
    }

    [Fact]
    public async Task An_own_proxy_that_cannot_be_used_lets_nothing_past()
    {
        using var proxy = new Proxy();
        foreach (var bad in new[] { Own(""), Own("ftp://a:1"), Own(proxy.Address) with { Except = "http://a/b" }, Own(proxy.Address, "kim", Secret) with { User = "sam" }, Own(proxy.Address) with { Password = "damaged" } })
        {
            using var http = new HttpClient(Internet.Handler(InternetUse.Limits, choice: () => bad));
            await Assert.ThrowsAsync<OfflineException>(() => http.GetStringAsync("http://a.invalid/"));
        }
        Assert.Empty(proxy.Asked);
    }

    [Theory]
    [InlineData("proxy.example.com:8080", "http://proxy.example.com:8080")]
    [InlineData(" http://proxy:80/ ", "http://proxy:80")]
    [InlineData("socks5://127.0.0.1:1080", "socks5://127.0.0.1:1080")]
    [InlineData("[::1]:8080", "http://[::1]:8080")]
    [InlineData("", null)]
    [InlineData("proxy.example.com", null)]
    [InlineData("https://proxy:8080", null)]
    [InlineData("kim:hunter@proxy:8080", null)]
    [InlineData("proxy:8080/file", null)]
    [InlineData("proxy:99999", null)]
    [InlineData("a b:80", null)]
    public void An_address_is_taken_only_whole_and_without_a_password(string typed, string? expected)
    {
        var (its, problem) = OwnProxy.Read(typed);
        Assert.Equal((expected, expected is null), (its is null ? null : OwnProxy.Text(its), problem is not null));
        if (expected is not null) Assert.Equal(expected, OwnProxy.Text(OwnProxy.Read(expected).Its!));
        Assert.DoesNotContain("hunter", problem ?? "");
    }

    [Theory]
    [InlineData("example.com", "example.com", true)]
    [InlineData("example.com", "a.example.com", false)]
    [InlineData("*.example.com", "a.b.Example.com", true)]
    [InlineData(".example.com", "a.example.com", true)]
    [InlineData("*.example.com", "badexample.com", false)]
    [InlineData("10.*", "10.1.2.3", true)]
    [InlineData("a*a", "a", false)]
    [InlineData("a*b*c", "a1b2c", true)]
    [InlineData("a*b*b", "ab", false)]
    [InlineData("*", "anything", true)]
    [InlineData("x.example;y.example", "y.example", true)]
    public void Exceptions_are_names_with_or_without_stars(string typed, string host, bool passes)
    {
        Assert.Null(OwnProxy.ProblemOfExceptions(typed));
        Assert.Equal(passes, new OwnProxy(new("http://p:1"), OwnProxy.Exceptions(typed), null).IsBypassed(new($"https://{host}/")));
    }

    [Fact]
    public void The_password_is_for_one_address_and_name_and_is_in_no_text()
    {
        var its = Own("p:1", "kim", Secret);
        Assert.Null(its.Refusal);
        Assert.Equal(Secret, ProxyPassword.Reveal(its));
        Assert.Equal((null, null), (ProxyPassword.Reveal(its with { Address = "q:1" }), ProxyPassword.Reveal(its with { User = "sam" })));
        Assert.Equal(ProxyPassword.Unreadable, (its with { Address = "q:1" }).Refusal);
        foreach (var text in new[] { $"{its}", its.Password }) Assert.DoesNotContain(Secret, text);
        Assert.DoesNotContain("kim", $"{its}");
        Assert.Equal("", ProxyPassword.Hide("", "p:1", "kim"));
    }

    [Fact]
    public void The_command_goes_by_the_settings_of_the_app_and_asks_nothing_while_they_cannot_be_read()
    {
        Assert.Null(InternetChoice.In(temp.Root).Refusal);
        temp.File("""{"Theme":"Dark"}""", "settings.json");
        Assert.Null(InternetChoice.In(temp.Root).Refusal);
        temp.File("""{"Offline":true}""", "settings.json");
        Assert.Equal(InternetChoice.IsOffline, InternetChoice.In(temp.Root).Refusal);
        temp.File("""{"ProxyUse":"Own","ProxyAddress":"http://p:1","ProxyExcept":"a.example","ProxyUser":"kim","ProxyPassword":""}""", "settings.json");
        Assert.Equal(new InternetChoice { Proxy = ProxyUse.Own, Address = "http://p:1", Except = "a.example", User = "kim" }, InternetChoice.In(temp.Root));
        // The app writes this for as long as nobody has chosen.
        temp.File("""{"Theme":"Dark","Offline":null}""", "settings.json");
        Assert.Equal(InternetChoice.Unknown, InternetChoice.In(temp.Root).Refusal);
        foreach (var damaged in new[] { "{", "[]" })
        {
            temp.File(damaged, "settings.json");
            Assert.Equal(InternetChoice.Unknown, InternetChoice.In(temp.Root).Refusal);
        }
        using var held = new FileStream(temp.At("settings.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(InternetChoice.Unknown, InternetChoice.In(temp.Root).Refusal);
    }

    [Fact]
    public async Task Offline_no_limits_are_read_also_not_through_the_command_of_an_app()
    {
        Internet.Choice = () => new() { Offline = true };
        // Grok's are in a file on this PC, so its test is offline as a whole: GrokLimitsTests.
        foreach (var app in Enum.GetValues<Provider>().Where(a => AppParts.HasLimits(a) && !AppParts.LimitsAreHere(a)))
            Assert.Equal(InternetChoice.IsOffline, (await Assert.ThrowsAsync<OfflineException>(async () =>
                await Usage.ReadAsync(new Account { Provider = app, Name = "a", DataDir = temp.Folder("d"), HomeDir = temp.Folder("h") }, new(temp.Root), []))).Message);
        // Not a page that couldn't be read, or somebody would look for a fault.
        await Assert.ThrowsAsync<OfflineException>(() => ServiceStatus.ReadAsync(Provider.Claude, default));
    }

    [Fact]
    public async Task The_health_check_asks_nothing_while_offline_and_says_why()
    {
        var asked = 0;
        HealthSources pc = HealthSources.OfThisPc(() => new(temp.Root)) with { Ask = (_, _) => { asked++; throw new HttpRequestException(); } };
        var its = await HealthCheck.ConnectionAsync(pc with { Choice = () => new() { Offline = true } });
        Assert.Equal(("OmniGraft is set to stay offline", HealthLevel.WorthKnowing, HealthPlace.Internet, 0), (its.Title, its.Level, its.Step!.Place, asked));
        its = await HealthCheck.ConnectionAsync(pc with { Choice = () => Own("p:1") });
        Assert.Equal((HealthPlace.Internet, true), (its.Step!.Place, asked > 0));
        Assert.Contains("your own proxy", its.Meaning);
        its = await HealthCheck.ConnectionAsync(pc with { Choice = () => new() { Proxy = ProxyUse.None }, UsesProxy = _ => true });
        Assert.DoesNotContain("proxy", its.Meaning);
        its = await HealthCheck.ConnectionAsync(pc with { Choice = () => Own("p:1"), Ask = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)) });
        Assert.Equal(("The internet connection works", HealthLevel.Fine), (its.Title, its.Level));
        Assert.Contains("through your own proxy", its.Meaning);
    }

    [Fact]
    public async Task The_test_of_the_connection_says_of_each_site_which_way_it_went()
    {
        const string gitHub = "github.com";
        async Task<HealthFinding> Of(string except, Func<string, HttpStatusCode?> answer) => await HealthCheck.ConnectionAsync(HealthSources.OfThisPc(() => new(temp.Root)) with
        {
            Choice = () => Own("p:1") with { Except = except }, Variables = () => [], UsesProxy = _ => false,
            Ask = (to, _) => answer(to.Host) is { } code ? Task.FromResult(new HttpResponseMessage(code)) : Task.FromException<HttpResponseMessage>(new HttpRequestException(HttpRequestError.ConnectionError)),
        });
        var its = await Of(gitHub, _ => HttpStatusCode.OK);
        Assert.Equal((HealthLevel.Fine, "status.claude.com and status.openai.com answered through your own proxy, and github.com without it. Your sign-ins weren't used."), (its.Level, its.Meaning));
        // Nothing was asked through the proxy, so nobody may believe that it works.
        its = await Of("*", _ => HttpStatusCode.OK);
        Assert.Equal("status.claude.com, status.openai.com and github.com answered without your own proxy, as they are among its exceptions. This says nothing about the proxy. Your sign-ins weren't used.", its.Meaning);
        // An exception that answers doesn't make a proxy good that refuses.
        its = await Of(gitHub, host => host == gitHub ? HttpStatusCode.OK : HttpStatusCode.ProxyAuthenticationRequired);
        Assert.Equal((HealthLevel.NeedsYou, "The proxy lets nothing through", HealthPlace.Internet), (its.Level, its.Title, its.Step?.Place));
        Assert.Contains("github.com answered without it", its.Meaning);
        its = await Of(gitHub, host => host == gitHub ? null : HttpStatusCode.ProxyAuthenticationRequired);
        Assert.Equal("The proxy lets nothing through", its.Title);
        // One that can't be reached at all.
        its = await Of(gitHub, host => host == gitHub ? HttpStatusCode.OK : null);
        Assert.Equal(("status.claude.com and status.openai.com can't be reached", HealthPlace.Internet), (its.Title, its.Step?.Place));
        Assert.Contains("through your own proxy", its.Meaning);
        // Without a proxy in its way, a site that fails is no matter of the proxy.
        its = await Of(gitHub, host => host == gitHub ? null : HttpStatusCode.OK);
        Assert.Equal(("github.com can't be reached", null), (its.Title, its.Step));
        its = await Of("*", _ => null);
        Assert.DoesNotContain("your own proxy", its.Meaning);
    }
}
