using System.Diagnostics;
using System.Net;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ReadGateTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    private DateTimeOffset now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    public void Dispose() => Files.DeleteTree(root);

    private ReadGate Gate() => new(root, () => now);
    private static readonly Account Default = Account.Default(Provider.Claude);
    private Account Work => new() { Provider = Provider.Claude, Name = "work", DataDir = Path.Combine(root, "data"), HomeDir = Path.Combine(root, "home") };

    [Fact]
    public void An_account_is_read_once_a_minute_whoever_asks()
    {
        var (app, command) = (Gate(), Gate());
        app.Take(Work);
        now += TimeSpan.FromSeconds(20);
        var refused = Assert.Throws<TooSoonException>(() => command.Take(Work with { Name = "renamed" }));
        Assert.Contains("Try again in 40 seconds", refused.Message);
        // Other accounts have a minute of their own.
        command.Take(Default);
        command.Take(Account.Default(Provider.ChatGpt));
        // Being refused doesn't make the wait longer.
        now += TimeSpan.FromSeconds(40);
        command.Take(Work);
        Assert.Throws<TooSoonException>(() => app.Take(Work));
    }

    [Fact]
    public void A_wait_the_service_asked_for_holds_for_everyone()
    {
        Gate().Take(Work);
        Gate().Refused(Work, TimeSpan.FromMinutes(30));
        // A shorter one doesn't end it.
        Gate().Refused(Work, TimeSpan.FromMinutes(5));
        now += TimeSpan.FromMinutes(29).Add(TimeSpan.FromSeconds(-1));
        var refused = Assert.Throws<TooSoonException>(() => Gate().Take(Work));
        Assert.Equal(now.AddSeconds(61), refused.Until);
        Assert.Contains("Claude asked OmniGraft to wait", refused.Message);
        // Its last minute is still the service's.
        now += TimeSpan.FromSeconds(41);
        refused = Assert.Throws<TooSoonException>(() => Gate().Take(Work));
        Assert.True(refused.ServiceAsked);
        Assert.Contains("Claude asked OmniGraft to wait. Try again in 20 seconds", refused.Message);
        now += TimeSpan.FromSeconds(20);
        Gate().Take(Work);
    }

    [Fact]
    public void Each_refusal_without_a_time_is_a_longer_wait_until_the_service_answers()
    {
        foreach (var minutes in new[] { 5, 10, 20, 40, 60, 60 }) Assert.Equal(minutes, Refuse(null));
        // A time from the service goes first.
        Assert.Equal(3, Refuse(TimeSpan.FromMinutes(3)));
        Gate().Answered(Work);
        Assert.Equal(5, Refuse(null));

        double Refuse(TimeSpan? asked)
        {
            Gate().Take(Work);
            var wait = Gate().Refused(Work, asked);
            now += wait - TimeSpan.FromSeconds(1);
            Assert.True(Assert.Throws<TooSoonException>(() => Gate().Take(Work)).ServiceAsked);
            now += TimeSpan.FromSeconds(1);
            return wait.TotalMinutes;
        }
    }

    [Fact]
    public void A_clock_that_was_set_back_costs_no_more_than_the_wait_itself()
    {
        Gate().Take(Work);
        now -= TimeSpan.FromHours(3);
        var refused = Assert.Throws<TooSoonException>(() => Gate().Take(Work));
        Assert.Equal((now.AddMinutes(1), false), (refused.Until, refused.ServiceAsked));
        Assert.DoesNotContain("asked OmniGraft", refused.Message);
        // Asking again doesn't start it anew.
        now += TimeSpan.FromSeconds(40);
        Assert.Contains("in 20 seconds", Assert.Throws<TooSoonException>(() => Gate().Take(Work)).Message);
        now += TimeSpan.FromSeconds(20);
        Gate().Take(Work);

        Gate().Refused(Work, TimeSpan.FromMinutes(30));
        now -= TimeSpan.FromHours(3);
        Assert.Equal(now.AddMinutes(30), Assert.Throws<TooSoonException>(() => Gate().Take(Work)).Until);
    }

    [Fact]
    public void A_new_account_in_the_folder_of_a_removed_one_has_no_wait()
    {
        var store = new AccountStore(root);
        var old = store.Add(Provider.Claude, "work");
        Gate().Refused(old, TimeSpan.FromHours(12));
        store.Remove(Provider.Claude, "work", deleteData: true);
        var account = store.Add(Provider.Claude, "work");
        Assert.Equal(old.DataDir, account.DataDir);
        Gate().Take(account);

        // Another tool's folder keeps its sign-in, so removing it is no way around a wait.
        var folder = Directory.CreateDirectory(Path.Combine(root, "other")).FullName;
        Gate().Refused(store.Import(Provider.Claude, "tool", folder), TimeSpan.FromHours(12));
        store.Remove(Provider.Claude, "tool", deleteData: false);
        Assert.Throws<TooSoonException>(() => Gate().Take(store.Import(Provider.Claude, "tool", folder)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("oops")]
    [InlineData("null")]
    [InlineData("7")]
    [InlineData("{}")]
    [InlineData("""{"Since":"2026-12-22T12:00:00Z","For":"1.00:00:01","ServiceAsked":true,"Refusals":1}""")]
    [InlineData("""{"Since":"2026-12-22T12:00:00Z","For":"-00:01:00"}""")]
    [InlineData("""{"Since":"2026-12-22T12:00:00Z","For":"00:01:00","Refusals":-1}""")]
    public void A_damaged_time_does_not_stop_the_checks(string text)
    {
        Gate().Take(Work);
        File.WriteAllText(Gate().PathOf(Work), text);
        Gate().Take(Work);
        Assert.Throws<TooSoonException>(() => Gate().Take(Work));
    }

    [Fact]
    public void Two_at_the_same_moment_make_one_reading()
    {
        Gate().Take(Work);
        now += TimeSpan.FromMinutes(5);
        using (new FileStream(Gate().PathOf(Work), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Throws<TooSoonException>(() => Gate().Take(Work));
        Gate().Take(Work);
    }

    [Fact]
    public void Without_a_record_nothing_is_read()
    {
        File.WriteAllText(Path.Combine(root, "checks"), "");
        Assert.Contains("couldn't be saved", Assert.ThrowsAny<GraftException>(() => Gate().Take(Work)).Message);
    }

    /// An account whose made-up login ends in so many minutes.
    private Account SignedIn(int minutes)
    {
        var store = new AccountStore(root);
        var account = store.Saved().FirstOrDefault() ?? store.Add(Provider.Claude, "work");
        File.WriteAllText(Path.Combine(account.HomeDir!, ".credentials.json"),
            $$$"""{"claudeAiOauth":{"accessToken":"made-up","expiresAt":{{{DateTimeOffset.UtcNow.AddMinutes(minutes).ToUnixTimeMilliseconds()}}}}}""");
        return account;
    }

    /// Runs the real command, with no way out to the internet.
    private async Task<string> Command()
    {
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "omnigraft.exe"), "usage claude work")
        {
            CreateNoWindow = true, RedirectStandardError = true,
            Environment = { ["OMNIGRAFT_HOME"] = root, ["HTTPS_PROXY"] = "http://127.0.0.1:1", ["ALL_PROXY"] = "http://127.0.0.1:1", ["NO_PROXY"] = "" },
        })!;
        var said = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.Equal(1, process.ExitCode);
        return said;
    }

    [Fact]
    public async Task The_command_keeps_to_it_and_other_programs_see_its_readings()
    {
        var account = SignedIn(60);
        Assert.Contains("couldn't be reached", await Command());
        var web = new Web(HttpStatusCode.OK);
        await Assert.ThrowsAsync<TooSoonException>(() => Usage.ReadAsync(account, new(root), new HttpClient(web)));
        Assert.Equal(0, web.Requests);
        Assert.Contains("at most once a minute", await Command());
    }

    [Fact]
    public async Task A_login_that_cannot_be_used_does_not_cost_the_minute()
    {
        var account = SignedIn(-5);
        var web = new Web(HttpStatusCode.OK);
        Task<UsageReport> Read() => Usage.ReadAsync(account, Gate(), new HttpClient(web));
        for (var i = 0; i < 2; i++) Assert.Contains("expired", (await Assert.ThrowsAsync<GraftException>(Read)).Message);
        Assert.Equal(0, web.Requests);
        SignedIn(60);
        Assert.Single((await Read()).Limits);
        await Assert.ThrowsAsync<TooSoonException>(Read);
        Assert.Equal(1, web.Requests);
    }

    [Fact]
    public async Task The_app_is_told_the_same_wait_as_the_command()
    {
        var account = SignedIn(60);
        foreach (var minutes in new[] { 5, 10 })
        {
            var web = new Web(HttpStatusCode.TooManyRequests);
            var busy = await Assert.ThrowsAsync<BusyException>(() => Usage.ReadAsync(account, Gate(), new HttpClient(web)));
            Assert.Equal(TimeSpan.FromMinutes(minutes), busy.Wait);
            now += TimeSpan.FromMinutes(minutes);
        }
        await Usage.ReadAsync(account, Gate(), new HttpClient(new Web(HttpStatusCode.OK)));
        now += TimeSpan.FromMinutes(1);
        Assert.Equal(TimeSpan.FromMinutes(5), (await Assert.ThrowsAsync<BusyException>(() =>
            Usage.ReadAsync(account, Gate(), new HttpClient(new Web(HttpStatusCode.TooManyRequests))))).Wait);
    }

    [Fact]
    public async Task ARefusalInBetweenStartsTheWaitsAfresh()
    {
        var account = SignedIn(60);
        foreach (var _ in new int[3])
        {
            var busy = await Assert.ThrowsAsync<BusyException>(() => Usage.ReadAsync(account, Gate(), new HttpClient(new Web(HttpStatusCode.TooManyRequests))));
            Assert.Equal(TimeSpan.FromMinutes(5), busy.Wait);
            now += TimeSpan.FromMinutes(5);
            Assert.Contains("403", (await Assert.ThrowsAnyAsync<GraftException>(() => Usage.ReadAsync(account, Gate(), new HttpClient(new Web(HttpStatusCode.Forbidden))))).Message);
            now += TimeSpan.FromMinutes(1);
        }
    }

    /// Answers without sending anything.
    private sealed class Web(HttpStatusCode status) : HttpMessageHandler
    {
        public int Requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Requests++;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("""{"five_hour":{"utilization":25}}""") });
        }
    }
}
