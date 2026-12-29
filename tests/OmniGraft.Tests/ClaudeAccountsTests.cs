using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// Whose the two sign-ins of a Claude entry are, and the reading of the second. Everything is made up and nothing is sent.
public sealed class ClaudeAccountsTests : IDisposable
{
    private const string A = "11111111-1111-1111-1111-111111111111", B = "22222222-2222-2222-2222-222222222222", Own = "88888888-8888-8888-8888-888888888888", Team = "99999999-9999-9999-9999-999999999999";
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    private DateTimeOffset now = DateTimeOffset.UtcNow;
    public void Dispose() => Files.DeleteTree(root);

    private string OwnerFile => Path.Combine(root, ".claude.json");
    private Account Work => new() { Provider = Provider.Claude, Name = "work", DataDir = root, HomeDir = root };
    private ReadGate Gate() => new(root, () => now);
    private ClaudeAccounts Look() => Usage.ClaudeAccountsOf(root, root, OwnerFile, now);

    private void Owner(string? person, string? organisation, string email = "you@work.example", string name = "Studio") => File.WriteAllText(OwnerFile, JsonSerializer.Serialize(new
    {
        numStartups = 3, env = new { SECRET = "made-up" }, projects = new Dictionary<string, object> { ["C:/x"] = new { oauthAccount = new { emailAddress = "wrong@example.com" } } },
        oauthAccount = new { accountUuid = person, organizationUuid = organisation, emailAddress = email, organizationName = name }, last = new[] { 1 },
    }));

    private void Command(string token, int minutes = 60) => File.WriteAllText(Path.Combine(root, ".credentials.json"), JsonSerializer.Serialize(new { claudeAiOauth = new { accessToken = token, refreshToken = "r", expiresAt = now.AddMinutes(minutes).ToUnixTimeMilliseconds() } }));

    /// Sealed the way Claude does it, with a made-up key.
    private void App(params (string? Person, string Organisation, string Token, int Minutes)[] logins)
    {
        byte[] key = RandomNumberGenerator.GetBytes(32), nonce = RandomNumberGenerator.GetBytes(12), tag = new byte[16];
        var plain = JsonSerializer.SerializeToUtf8Bytes(logins.Index().ToDictionary(l => $"{(l.Item.Person is null ? "" : $"acct:{l.Item.Person}|")}client{l.Index}:{l.Item.Organisation}:https://api.anthropic.com:user:profile", l => new { token = l.Item.Token, refreshToken = "r", expiresAt = now.AddMinutes(l.Item.Minutes).ToUnixTimeMilliseconds() }));
        var cipher = new byte[plain.Length];
        using (var gcm = new AesGcm(key, 16)) gcm.Encrypt(nonce, plain, cipher, tag);
        File.WriteAllText(Path.Combine(root, "config.json"), JsonSerializer.Serialize(new Dictionary<string, string> { ["oauth:tokenCacheV2"] = Convert.ToBase64String([.. "v10"u8, .. nonce, .. cipher, .. tag]) }));
        File.WriteAllText(Path.Combine(root, "Local State"), JsonSerializer.Serialize(new { os_crypt = new { encrypted_key = Convert.ToBase64String([.. "DPAPI"u8, .. ProtectedData.Protect(key, null, DataProtectionScope.CurrentUser)]) } }));
    }

    [Fact]
    public void The_state_of_both_is_told_from_the_files()
    {
        Assert.Equal((SavedLogin.None, SavedLogin.None, 0, null), (Look().App, Look().Command, Look().Organisations, Look().Owner));
        App((A, Own, "one", 60), (A, Team, "two", -5));
        Command("three", -1);
        Assert.Equal((SavedLogin.Works, SavedLogin.RanOut, 2), (Look().App, Look().Command, Look().Organisations));
        App((A, Own, "one", -60));
        Assert.Equal((SavedLogin.RanOut, 1), (Look().App, Look().Organisations));
        File.WriteAllText(Path.Combine(root, "config.json"), """{"oauth:tokenCacheV2":"AAAA"}""");
        Assert.Equal(SavedLogin.Unreadable, Look().App);
        Assert.Null(Usage.ClaudeAccountsOf(Work with { Paused = true }));
        Assert.Null(Usage.ClaudeAccountsOf(Account.Default(Provider.ChatGpt)));
    }

    [Fact]
    public void Whose_Claude_Code_is_comes_from_its_own_note_alone()
    {
        Owner(B, Team);
        // Nobody is signed in there now.
        Assert.Null(Look().Owner);
        Command("three");
        Assert.Equal(("you@work.example", "Studio"), (Look().Owner!.Email, Look().Owner!.Organisation));
        Assert.DoesNotContain(B, Look().ToString());
        Assert.DoesNotContain(Team, Look().ToString());
        foreach (var bad in new[] { "", "[]", "{", """{"oauthAccount":null}""", """{"oauthAccount":{}}""", """{"oauthAccount":{"emailAddress":"a\nb"}}""", """{"oauthAccount":7}""", """{"projects":{"oauthAccount":{"emailAddress":"wrong@example.com"}}}""" })
        {
            File.WriteAllText(OwnerFile, bad);
            Assert.Null(Look().Owner);
        }
        File.WriteAllBytes(OwnerFile, [0xEF, 0xBB, 0xBF, .. """{"oauthAccount":{"emailAddress":"you@work.example"}}"""u8]);
        Assert.Equal("you@work.example", Look().Owner!.Email);
    }

    [Fact]
    public void Two_people_or_organisations_are_different_and_nothing_else_is()
    {
        App((A, Own, "one", 60));
        Assert.Null(Look().AreDifferent);
        Command("two");
        Assert.Null(Look().AreDifferent);
        Owner(A.ToUpperInvariant(), Own);
        Assert.False(Look().AreDifferent);
        Owner(B, Own);
        Assert.True(Look().AreDifferent);
        Owner(A, Team);
        Assert.True(Look().AreDifferent);
        // The very same key, whatever an old note says.
        Command("one");
        Assert.False(Look().AreDifferent);
        // Older versions of the app don't name the person, and two can be in one organisation.
        App((null, Own, "one", 60));
        Command("two");
        Owner(B, Own);
        Assert.Null(Look().AreDifferent);
        Owner(B, Team);
        Assert.True(Look().AreDifferent);
    }

    [Fact]
    public async Task The_second_sign_in_has_its_own_minute_and_leaves_no_figures_behind()
    {
        App((A, Own, "one", 60));
        Command("two");
        var web = new Web();
        await Usage.ReadAsync(Work, Gate(), new HttpClient(web));
        var saved = File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(root, "checks"), "*.last.json")));
        var other = await Usage.ReadOtherAsync(Work, LimitSource.Command, Gate(), new HttpClient(web));
        Assert.Equal(["one", "two"], web.Tokens);
        Assert.Equal(LimitSource.Command, other.Source);
        Assert.Equal(saved, File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(root, "checks"), "*.last.json"))));
        // Each of the two once a minute, whoever asks.
        await Assert.ThrowsAsync<TooSoonException>(() => Usage.ReadOtherAsync(Work, LimitSource.Command, Gate(), new HttpClient(web)));
        await Assert.ThrowsAsync<TooSoonException>(() => Usage.ReadAsync(Work, Gate(), new HttpClient(web)));
        Assert.Equal(2, web.Tokens.Count);
        now += TimeSpan.FromMinutes(1);
        await Usage.ReadOtherAsync(Work, LimitSource.Command, Gate(), new HttpClient(web));
        Assert.Equal(3, web.Tokens.Count);
        // All of its files are known when OmniGraft's data is erased or the account is made anew.
        Gate().Forget(Work);
        Assert.DoesNotContain(Directory.GetFiles(Path.Combine(root, "checks")), f => !Path.GetFileName(f).StartsWith("sign-in-"));
    }

    [Fact]
    public async Task A_wait_that_Claude_asks_for_holds_for_both()
    {
        App((A, Own, "one", 60));
        Command("two");
        var (web, busy) = (new Web(), new Web { Status = HttpStatusCode.TooManyRequests, Wait = TimeSpan.FromMinutes(20) });
        await Usage.ReadAsync(Work, Gate(), new HttpClient(web));
        Assert.Equal(TimeSpan.FromMinutes(20), (await Assert.ThrowsAsync<BusyException>(() => Usage.ReadOtherAsync(Work, LimitSource.Command, Gate(), new HttpClient(busy)))).Wait);
        now += TimeSpan.FromMinutes(19);
        Assert.True((await Assert.ThrowsAsync<TooSoonException>(() => Usage.ReadAsync(Work, Gate(), new HttpClient(web)))).ServiceAsked);
        await Assert.ThrowsAsync<TooSoonException>(() => Usage.ReadOtherAsync(Work, LimitSource.Command, Gate(), new HttpClient(web)));
        now += TimeSpan.FromMinutes(1);
        await Assert.ThrowsAsync<BusyException>(() => Usage.ReadAsync(Work, Gate(), new HttpClient(busy)));
        var asked = web.Tokens.Count;
        Assert.True((await Assert.ThrowsAsync<TooSoonException>(() => Usage.ReadOtherAsync(Work, LimitSource.Command, Gate(), new HttpClient(web)))).ServiceAsked);
        Assert.Equal(asked, web.Tokens.Count);
    }

    [Fact]
    public async Task Nothing_is_asked_with_a_sign_in_that_has_run_out_or_is_off()
    {
        App((A, Own, "one", 60));
        Command("two", -1);
        var web = new Web();
        await Assert.ThrowsAsync<GraftException>(() => Usage.ReadOtherAsync(Work, LimitSource.Command, Gate(), new HttpClient(web)));
        Command("two");
        await Assert.ThrowsAsync<GraftException>(() => Usage.ReadOtherAsync(Work, LimitSource.Command, Gate(), new HttpClient(web), isOff: _ => true));
        await Assert.ThrowsAsync<ArgumentException>(() => Usage.ReadOtherAsync(Account.Default(Provider.ChatGpt), LimitSource.Command, Gate(), new HttpClient(web)));
        Assert.Empty(web.Tokens);
    }

    private sealed class Web : HttpMessageHandler
    {
        public List<string> Tokens { get; } = [];
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;
        public TimeSpan? Wait { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Assert.Equal("https://api.anthropic.com/api/oauth/usage", request.RequestUri!.ToString());
            Tokens.Add(request.Headers.Authorization!.Parameter!);
            var answer = new HttpResponseMessage(Status) { Content = new StringContent("""{"five_hour":{"utilization":25}}""") };
            if (Wait is { } wait) answer.Headers.RetryAfter = new RetryConditionHeaderValue(wait);
            return Task.FromResult(answer);
        }
    }
}
