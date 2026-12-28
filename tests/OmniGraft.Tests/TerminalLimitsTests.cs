using System.Diagnostics;
using System.Net;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class TerminalLimitsTests : IDisposable
{
    // Noon here, so that a few hours more or less are still today wherever the test runs.
    private static readonly DateTimeOffset Now = new(new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Local));
    private static readonly TimeSpan Ten = TimeSpan.FromMinutes(10), FiveHours = TimeSpan.FromHours(5), Week = TimeSpan.FromDays(7);
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    public void Dispose() => Files.DeleteTree(root);

    private static LastReading Reading(params Limit[] limits) => new(Now, limits);
    private static Limit Short(double left, double hours = 2) => new("5-hour", left, Now.AddHours(hours), FiveHours);
    private static Limit Weekly(double left) => new("Weekly", left, Now.AddDays(3), Week);

    [Fact]
    public void Enough_is_said_only_when_every_limit_has_it()
    {
        QuotaCheck Ask(LastReading? reading, int least = 20) => QuotaCheck.Of(reading, least, null, Ten, null, Now);
        Assert.Equal(new(Quota.Enough, "5-hour 20% left, Weekly 60% left."), Ask(Reading(Short(20), Weekly(60))));
        Assert.Equal(new(Quota.TooLow, "5-hour 19% left until 14:00."), Ask(Reading(Short(19.9), Weekly(60))));
        Assert.Equal(Quota.TooLow, Ask(Reading(Short(100), Weekly(0)), 1).Result);
        // The account is still of use without one for a single model.
        Assert.Equal(Quota.Enough, Ask(Reading(Short(50), new("Example weekly", 0, null, Week, Extra: true) { Covers = "Example" })).Result);
        Assert.Equal(new(Quota.TooLow, "The workspace has no credits left."), Ask(Reading(Short(90)) with { Stopped = "The workspace has no credits left." }));
    }

    [Fact]
    public void What_is_not_known_is_never_enough()
    {
        QuotaCheck Ask(LastReading? reading, string? only = null, string? problem = "No answer.") => QuotaCheck.Of(reading, 20, only, Ten, problem, Now);
        Assert.Equal(new(Quota.Unknown, "No answer."), Ask(null));
        Assert.Equal(new(Quota.Unknown, "The last figures are from 11:49, which is too old. No answer."), Ask(Reading(Short(90)) with { Read = Now.AddMinutes(-11) }));
        Assert.Equal(new(Quota.Enough, "5-hour 90% left. Read at 11:50."), Ask(Reading(Short(90)) with { Read = Now.AddMinutes(-10) }));
        Assert.Equal(Quota.Unknown, Ask(Reading(Short(90)) with { Read = Now.AddMinutes(1) }).Result);
        Assert.Equal(Quota.Unknown, Ask(Reading()).Result);
        Assert.Equal(Quota.Unknown, Ask(Reading(new Limit("Example weekly", 90, null, Week, Extra: true) { Covers = "Example" })).Result);
        // Reset since: neither the old figure nor a full limit is certain.
        Assert.Equal(new(Quota.Unknown, "5-hour has reset since it was read at 12:00."), Ask(Reading(Short(90, -1), Weekly(90)), problem: null));
        Assert.Equal(Quota.TooLow, Ask(Reading(Short(90, -1), Weekly(5))).Result);
        Assert.Contains("There are: 5-hour, Weekly.", Ask(Reading(Short(90), Weekly(90)), "hourly", null).Why);
        Assert.Equal(Quota.Unknown, Ask(Reading(Short(90)), "weekly").Result);
        Assert.Equal(Quota.TooLow, Ask(Reading(Short(90), Weekly(5)), "weekly").Result);
        Assert.Equal(Quota.Enough, Ask(Reading(Short(90), Weekly(5)), "5-HOUR").Result);
    }

    private static QuotaCheck Ask(UsageReport report, string? only = null) => QuotaCheck.Of(LastReading.From(report, Now), 20, only, Ten, null, Now);

    [Fact]
    public void A_spending_limit_counts()
    {
        var spent = Usage.ParseCodex(JsonSerializer.Deserialize<JsonElement>("""{"rateLimits":{"primary":{"usedPercent":20,"windowDurationMins":300},"individualLimit":{"remainingPercent":3},"spendControlReached":false}}"""));
        Assert.Equal(new(Quota.TooLow, "Personal spending 3% left."), Ask(spent));
    }

    [Fact]
    public void A_limit_without_a_figure_is_not_enough()
    {
        var changed = Usage.ParseCodex(JsonSerializer.Deserialize<JsonElement>("""{"rateLimits":{"primary":{"usedPercent":20,"windowDurationMins":300},"secondary":{"windowDurationMins":10080},"individualLimit":{}}}"""));
        Assert.Equal(new(Quota.Unknown, "No figure that can be read was given for Weekly, Personal spending."), Ask(changed));

        static UsageReport Agy(string other, double left = 0.9) => Usage.ParseAntigravity($$$"""
            {"status":"SUCCESS","command":{"name":"usage","data":{"groups":[{"name":"Example models","buckets":[{"window":"weekly","remaining_fraction":{{{left.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}},{{{other}}}]}]} }}
            """);
        var unread = Agy("""{"window":"5h","remaining_amount":3}""");
        Assert.Equal(new(Quota.Unknown, "No figure that can be read was given for Example 5-hour."), Ask(unread));
        Assert.Equal(Quota.Unknown, Ask(unread, "example 5-HOUR").Result);
        Assert.Equal(Quota.Enough, Ask(unread, "Example weekly").Result);
        Assert.Equal(Quota.TooLow, Ask(Agy("""{"window":"5h"}""", 0.1)).Result);
        Assert.Equal(Quota.Enough, Ask(Agy("""{"window":"5h","disabled":true}""")).Result);
        // It is still known when the answer is used later.
        Assert.Equal(["Example 5-hour"], JsonSerializer.Deserialize<LastReading>(JsonSerializer.Serialize(LastReading.From(unread, Now)))!.Unread);
    }

    [Fact]
    public void An_answer_about_nobody_known_is_not_used_again()
    {
        var account = new AccountStore(root).Add(Provider.Antigravity, "work");
        var gate = new ReadGate(root);
        var folder = Directory.CreateDirectory(Path.Combine(account.HomeDir!, ".gemini")).FullName;
        LastReading? After(string signIn)
        {
            File.WriteAllText(Path.Combine(folder, "oauth-token.json"), signIn);
            LastReading.Save(account, SignIn.Read(account), new([Weekly(90)]), null, gate);
            return LastReading.Of(account, gate);
        }
        Assert.NotNull(After("""{"id_token_email":"a@example.com"}"""));
        Assert.Null(After("{}"));
    }

    /// An account with a made-up login.
    private Account SignedIn(string login = "made-up", string name = "work")
    {
        var store = new AccountStore(root);
        var account = store.Saved().FirstOrDefault(a => a.Name == name) ?? store.Add(Provider.Claude, name);
        File.WriteAllText(Path.Combine(account.HomeDir!, ".credentials.json"),
            $$$"""{"claudeAiOauth":{"accessToken":"{{{login}}}","expiresAt":{{{DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds()}}}}}""");
        return account;
    }

    private Task<UsageReport> Read(Account account, int used, HttpStatusCode status = HttpStatusCode.OK, Func<DateTimeOffset>? clock = null) =>
        Usage.ReadAsync(account, new(root, clock), new HttpClient(new Web(status, $$$"""{"five_hour":{"utilization":{{{used}}},"resets_at":"{{{DateTimeOffset.UtcNow.AddHours(3):O}}}"}}""")));

    [Fact]
    public async Task The_last_answer_is_kept_for_the_same_sign_in_only()
    {
        var account = SignedIn();
        var gate = new ReadGate(root);
        Assert.Null(LastReading.Of(account, gate));
        await Read(account, 25);
        var last = LastReading.Of(account, gate)!;
        Assert.Equal((75, LimitSource.Command), (Assert.Single(last.Limits).Remaining, last.Source));
        Assert.DoesNotContain("made-up", File.ReadAllText(gate.AnswerOf(account, null)));
        Assert.Null(LastReading.Of(account with { ReadFrom = LimitSource.App }, gate));
        Assert.Null(LastReading.Of(account, new(root, () => DateTimeOffset.UtcNow.AddHours(-1))));

        SignedIn("somebody-else");
        Assert.Null(LastReading.Of(account, gate));
        SignedIn();
        Assert.NotNull(LastReading.Of(account, gate));
        File.WriteAllText(gate.AnswerOf(account, null), """{"Limits":[null]}""");
        Assert.Null(LastReading.Of(account, gate));
    }

    [Fact]
    public async Task A_view_asks_only_when_what_is_known_has_become_old()
    {
        var (work, now, asked) = (SignedIn(), Now, new List<DateTimeOffset>());
        LastReading? left = null;
        Exception? fails = null;
        var watch = new LimitWatch(TimeSpan.FromMinutes(5), _ => { asked.Add(now); return fails is null ? Task.FromResult(new UsageReport([new("Weekly", 40, null, Week)])) : Task.FromException<UsageReport>(fails); }, _ => left, () => now);
        async Task<WatchedLimits> Look() => Assert.Single(await watch.LookAsync([work]));

        Assert.Equal(40, (await Look()).Reading!.Limits[0].Remaining);
        for (var i = 0; i < 4; i++) { now = now.AddMinutes(1); await Look(); }
        Assert.Single(asked);
        // The app has read it meanwhile.
        now = now.AddMinutes(1);
        left = new(now.AddMinutes(-1), [new("Weekly", 30, null, Week)]);
        Assert.Equal(30, (await Look()).Reading!.Limits[0].Remaining);
        Assert.Single(asked);

        now = now.AddMinutes(4);
        fails = new GraftException("No answer.");
        var look = await Look();
        Assert.Equal((30, "No answer.", 2), (look.Reading!.Limits[0].Remaining, look.Problem, asked.Count));
        now = now.AddMinutes(4);
        Assert.Equal("No answer.", (await Look()).Problem);
        Assert.Equal(2, asked.Count);

        now = now.AddMinutes(1);
        fails = new BusyException("Busy.", TimeSpan.FromMinutes(20));
        await Look();
        now = now.AddMinutes(19);
        Assert.Equal("Busy.", (await Look()).Problem);
        Assert.Equal(3, asked.Count);
        // Somebody else took the minute, so the next look tries again.
        now = now.AddMinutes(1);
        fails = new TooSoonException("Too soon.", now.AddSeconds(40));
        look = await Look();
        Assert.Equal((30, null), (look.Reading!.Limits[0].Remaining, look.Problem));
        now = now.AddMinutes(1);
        fails = null;
        Assert.Null((await Look()).Problem);
        Assert.Equal(5, asked.Count);
    }

    [Fact]
    public async Task Asked_by_hand_a_view_looks_again_after_a_minute()
    {
        var (work, now, asked, waits) = (SignedIn(), Now, 0, false);
        var watch = new LimitWatch(TimeSpan.FromMinutes(5), _ => { asked++; return waits ? Task.FromException<UsageReport>(new TooSoonException("Later.", now.AddMinutes(4), true)) : Task.FromResult(new UsageReport([new("Weekly", 40, null, Week)])); }, _ => null, () => now);
        async Task<int> After(double minutes, bool byHand) { now = now.AddMinutes(minutes); await watch.LookAsync([work], byHand); return asked; }

        Assert.Equal((1, 1, 1, 2), (await After(0, true), await After(0.5, true), await After(0.4, true), await After(0.2, true)));
        Assert.Equal(2, await After(2, false));
        waits = true;
        Assert.Equal(3, await After(0, true));
        // The service said when.
        Assert.Equal((3, 3, 4), (await After(1.5, true), await After(1.5, true), await After(1.1, true)));
    }

    [Fact]
    public async Task A_view_asks_again_when_the_sign_in_changes()
    {
        var (work, now, asked) = (SignedIn(), Now, 0);
        LastReading? kept = null;
        var isKept = true;
        var watch = new LimitWatch(TimeSpan.FromHours(1), _ =>
        {
            var report = new UsageReport([new("Weekly", 40 - asked++, null, Week)]);
            if (isKept) kept = LastReading.From(report, now);
            return Task.FromResult(report);
        }, _ => kept, () => now);
        async Task<double?> Look() { now = now.AddMinutes(1); return Assert.Single(await watch.LookAsync([work])).Reading?.Limits[0].Remaining; }

        Assert.Equal((40, 40, 1), (await Look(), await Look(), asked));
        // Another login: what was read with the old one isn't used.
        kept = null;
        Assert.Equal((39, 39, 2), (await Look(), await Look(), asked));
        // Where nobody can tell whose it is, the view has only its own answer. It must not ask every minute for that.
        (kept, isKept) = (null, false);
        Assert.Equal((38, 38, 38, 3), (await Look(), await Look(), await Look(), asked));
    }

    [Fact]
    public async Task Checks_turned_off_while_a_view_is_open_stay_off()
    {
        async Task<string> Seen(params bool[] off)
        {
            var (now, seen) = (Now, "");
            var watch = new LimitWatch(TimeSpan.FromMinutes(1), a => { seen += a.Paused ? "named " : "usual "; return Task.FromResult(new UsageReport([Weekly(40)])); }, _ => null, () => now);
            foreach (var its in off) { await watch.LookAsync([new() { Provider = Provider.ChatGpt, Name = "work", Paused = its }]); now = now.AddMinutes(1); }
            return seen.Trim();
        }
        // "usual" are the ones for which ReadAsync looks whether the checks are off now.
        Assert.Equal("named named", await Seen(true, true));
        Assert.Equal("usual usual usual", await Seen(false, true, true));
        Assert.Equal("named usual usual", await Seen(true, false, true));
    }

    [Fact]
    public void A_view_says_something_about_every_account_and_cuts_no_message()
    {
        static string[] Text(params WatchedLimits[] all) => [.. WatchView.Lines(all, a => a.Name).Select(l => l.Text)];
        var account = new Account { Provider = Provider.Claude, Name = "work" };
        Assert.Equal(["Usage checks are off for these accounts."], Text());
        Assert.Equal(["work: no limits are known now."], Text(new WatchedLimits(account, null, null)));
        Assert.Equal(["work: No answer."], Text(new WatchedLimits(account, null, "No answer.")));

        Assert.Equal(["a row tha", "Open that", "Claude", "once,", "abcdefghi", "jkl"], WatchView.Fit([new("a row that is long", IsRow: true), new("Open that Claude once, abcdefghijkl")], 10));
        Assert.Equal(["", "123456789"], WatchView.Fit([new(""), new("123456789")], 10));
    }

    private static string Line(string said, LastReading? last = null, double? columns = null, TokenChoices? choices = null) =>
        StatusLine.Text(JsonSerializer.Deserialize<JsonElement>(said), () => last, choices ?? new(), columns, Now);

    [Fact]
    public void The_line_shows_what_Claude_Code_says()
    {
        var said = $$$"""
            {"cost":{"total_cost_usd":0.424},"rate_limits":{"five_hour":{"used_percentage":23.5,"resets_at":{{{Now.AddHours(1).ToUnixTimeSeconds()}}} },
             "seven_day":{"used_percentage":80,"resets_at":{{{Now.AddDays(3).AddHours(12).ToUnixTimeSeconds()}}} } } }
            """;
        var weekly = $"Weekly 20% left, out by {LimitText.When(Now.AddHours(21), Now)}, resets {LimitText.When(Now.AddDays(3.5), Now)}";
        Assert.Equal($"5-hour 76% left, lasts until 13:00 | {weekly} | $0.42 at API prices", Line(said));
        Assert.Equal($"5-hour 76% left, lasts until 13:00\n{weekly}\n$0.42 at API prices", Line(said, columns: 50));
        Assert.EndsWith(" | 0.85 EUR at API prices", Line(said, choices: new() { Currency = "EUR", Rate = 2 }));
        Assert.Equal("5-hour used up", Line("""{"rate_limits":{"five_hour":{"used_percentage":130}}}"""));
        Assert.Equal("Spend limit 37% left", Line("""{"rate_limits":{"spend_limit":{"used_percentage":62.8,"used_usd":314,"limit_usd":500}}}"""));
    }

    [Fact]
    public void Before_the_first_answer_the_line_shows_the_last_reading_and_says_so()
    {
        var last = Reading(Short(60, 4.9), new("Example weekly", 5, null, Week, Extra: true) { Covers = "Example" }) with { Read = Now.AddMinutes(-5), Source = LimitSource.App };
        Assert.Equal("5-hour 60% left, resets 16:54 | read 11:55 with the Claude app's sign-in", Line("""{"cost":{"total_cost_usd":0}}""", last));
        // An answer and still no limits: not used with a subscription.
        Assert.Equal("$1.00 at API prices", Line("""{"cost":{"total_cost_usd":1}}""", last));
        foreach (var nothing in new[] { "{}", """{"rate_limits":null,"cost":null}""", """{"rate_limits":[],"cost":"a"}""", """{"product":"antigravity","quota":[1]}""" }) Assert.Equal("", Line(nothing));
    }

    [Fact]
    public void The_line_shows_what_agy_says()
    {
        Assert.Equal($"Gemini weekly 93% left, lasts until {LimitText.When(Now.AddDays(6), Now)} | Gemini 5-hour 50% left, resets 17:00 | $0.42 at API prices", Line($$$"""
            {"product":"antigravity","cost":{"total_usd":0.4213},"quota":{"gemini-weekly":{"remaining_fraction":0.9378,"reset_time":"{{{Now.AddDays(6).UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}}}"},
             "gemini-5h":{"remaining_fraction":0.5,"reset_time":"{{{Now.AddHours(5).UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}}}"},"other":{"remaining_amount":3},"off":{"remaining_fraction":1,"disabled":true} } }
            """));
        Assert.Equal("X 31m 100% left", Line("""{"product":"antigravity","quota":{"x\u001b[31m":{"remaining_fraction":1}}}"""));
    }

    [Fact]
    public void The_lines_for_the_settings_fit_the_shell_that_reads_them()
    {
        var accounts = new[] { Account.Default(Provider.Claude), SignedIn(), Account.Default(Provider.Antigravity) };
        var plain = StatusLine.Setup(@"C:\Users\you\cli\omnigraft.exe", accounts);
        Assert.Contains("""  "command": "C:/Users/you/cli/omnigraft.exe statusline" """.TrimEnd(), plain);
        Assert.Contains("""  "command": "C:\\Users\\you\\cli\\omnigraft.exe statusline" """.TrimEnd(), plain);
        Assert.Contains(Path.Combine(accounts[1].HomeDir!, "settings.json"), plain);
        var spaced = StatusLine.Setup(@"C:\Users\A 'b\omnigraft.exe", accounts);
        Assert.Contains("""  "command": "'C:/Users/A '\\''b/omnigraft.exe' statusline" """.TrimEnd(), spaced);
        Assert.Contains("""  "command": "& 'C:\\Users\\A ''b\\omnigraft.exe' statusline" """.TrimEnd(), spaced);
        Assert.Contains("""  "command": "cd /d C:\\Users\\A 'b&& .\\omnigraft.exe statusline" """.TrimEnd(), spaced);
        Assert.Contains("Not possible here", StatusLine.Setup(@"\\server\a b\omnigraft.exe", accounts));
    }

    /// Runs the real command, with no way out to the internet.
    private async Task<(int Code, string Said, string Error)> Command(string line, string? input = null, string? claude = null)
    {
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "omnigraft.exe"), line)
        {
            CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            Environment = { ["OMNIGRAFT_HOME"] = root, ["CLAUDE_CONFIG_DIR"] = claude ?? Path.Combine(root, "nobody"), ["COLUMNS"] = "", ["HTTPS_PROXY"] = "http://127.0.0.1:1", ["ALL_PROXY"] = "http://127.0.0.1:1", ["NO_PROXY"] = "" },
        })!;
        // On this thread, as the status line waits only 4 seconds for it, and with many tests side by side a thread of the pool can come later.
        process.StandardInput.Write(input);
        process.StandardInput.Close();
        var (said, error) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
        await process.WaitForExitAsync();
        return (process.ExitCode, (await said).Trim(), (await error).Trim());
    }

    [Fact]
    public async Task The_check_ends_with_the_codes_in_the_help()
    {
        var account = SignedIn();
        var (code, said, error) = await Command("check claude work --least 20");
        Assert.Equal((4, ""), (code, said));
        Assert.Contains("isn't known", error);
        Assert.Contains("couldn't be reached", error);

        // That took this minute.
        Files.DeleteTree(Path.Combine(root, "checks"));
        await Read(account, 60, clock: () => DateTimeOffset.UtcNow.AddMinutes(-3));
        (code, said, error) = await Command("check claude work --least 40");
        Assert.Equal((0, ""), (code, error));
        Assert.StartsWith("Claude (work) has at least 40% left: 5-hour 40% left. Read at ", said);
        Assert.Equal(3, (await Command("check claude work --least 41")).Code);
        Assert.Equal(4, (await Command("check claude work --least 41 --max-age 2")).Code);
        Assert.Equal(4, (await Command("check claude work --least 1 --limit nothing")).Code);
        Assert.Equal(1, (await Command("check claude nobody --least 20")).Code);
        foreach (var wrong in new[] { "check claude work", "check claude work --least 0", "check claude work --least 101", "check claude work --least 20%", "check claude --least 20", "usage --every 5", "usage --watch --json", "usage --watch --every 0" })
            Assert.Equal((wrong, 2), (wrong, (await Command(wrong)).Code));
    }

    [Fact]
    public async Task The_status_line_always_ends_well()
    {
        Assert.Equal((0, "5-hour 75% left | $2.00 at API prices", ""), await Command("statusline", """{"rate_limits":{"five_hour":{"used_percentage":25}},"cost":{"total_cost_usd":2}}"""));
        foreach (var bad in new[] { "", "no", "[]", "{" }) Assert.Equal((0, "", ""), await Command("statusline", bad));
        Assert.Contains("\"statusLine\"", (await Command("statusline --setup")).Said);
        Assert.False(Directory.Exists(Path.Combine(root, "nobody")));
    }

    [Fact]
    public async Task Before_the_first_answer_the_line_is_about_the_account_that_runs()
    {
        SignedIn(name: "other");
        var work = SignedIn("made-up-too");
        await Read(work, 40);
        Assert.StartsWith("5-hour 60% left", (await Command("statusline", "{}", work.HomeDir)).Said);

        // A folder outside OmniGraft's could also be the one of the usual account.
        var outside = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            File.Copy(Path.Combine(work.HomeDir!, ".credentials.json"), Path.Combine(outside, ".credentials.json"));
            var tool = new AccountStore(root).Watch(outside, _ => new HashSet<string>());
            await Read(SignedIn("made-up-as-well", tool.Name), 70);
            Assert.StartsWith("5-hour 30% left", (await Command("statusline", "{}", tool.HomeDir)).Said);
        }
        finally { Files.DeleteTree(outside); }
    }

    [Fact]
    public async Task The_last_answer_goes_with_the_account()
    {
        await Read(SignedIn(), 25);
        var store = new AccountStore(root);
        var shared = store.Add(Provider.ChatGpt, "team");
        File.WriteAllText(Path.Combine(shared.HomeDir!, "auth.json"),
            $$$"""{"tokens":{"refresh_token":"made-up","account_id":"team","id_token":"e30.{{{System.Buffers.Text.Base64Url.EncodeToString("""{"email":"a@example.com"}"""u8)}}}.sig"}}""");
        LastReading.Save(shared, SignIn.Read(shared), new([Weekly(90)]), null, new(root));
        string[] Answers() => Directory.GetFiles(Path.Combine(root, "checks"), "*.last.json");
        Assert.Equal(2, Answers().Length);
        store.Remove(Provider.Claude, "work", deleteData: false);
        Assert.StartsWith("chatgpt-", Path.GetFileName(Assert.Single(Answers())));
        store.Remove(Provider.ChatGpt, "team", deleteData: true);
        Assert.Empty(Answers());
    }

    [Fact]
    public async Task The_status_line_does_not_wait_for_an_input_that_stays_open()
    {
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "omnigraft.exe"), "statusline")
        {
            CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, Environment = { ["OMNIGRAFT_HOME"] = root },
        })!;
        try
        {
            using var late = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await process.WaitForExitAsync(late.Token);
            Assert.Equal(0, process.ExitCode);
        }
        finally { process.Kill(); }
    }

    [Fact]
    public async Task A_view_in_a_pipe_has_no_codes_for_a_screen()
    {
        await Read(SignedIn(), 60, clock: () => DateTimeOffset.UtcNow.AddMinutes(-1));
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "omnigraft.exe"), "usage claude work --watch")
        {
            CreateNoWindow = true, RedirectStandardOutput = true, Environment = { ["OMNIGRAFT_HOME"] = root, ["HTTPS_PROXY"] = "http://127.0.0.1:1" },
        })!;
        try
        {
            using var late = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var lines = new List<string?>();
            for (var i = 0; i < 4; i++) lines.Add(await process.StandardOutput.ReadLineAsync(late.Token));
            Assert.Matches("^[0-9]{4}-[0-9]{2}-[0-9]{2} [0-9]{2}:[0-9]{2}$", lines[0]);
            Assert.StartsWith("APP     NAME  LIMIT   LEFT  PACE", lines[1]);
            Assert.StartsWith("Claude  work  5-hour  40%", lines[2]);
            Assert.Equal("", lines[3]);
        }
        finally { process.Kill(); }
    }

    private sealed class Web(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }

    [Fact]
    public async Task Ending_the_watch_waits_for_a_reading_that_is_still_going_on()
    {
        var finished = 0;
        Task Finish() { finished++; return Task.CompletedTask; }
        await WatchView.EndedAsync(null, Finish);
        Assert.Equal(1, finished);
        var reading = new TaskCompletionSource();
        var ended = WatchView.EndedAsync(reading.Task, Finish);
        Assert.Equal(1, finished);
        // How it ended doesn't matter any more.
        reading.SetException(new OperationCanceledException());
        await ended.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(2, finished);
    }
}
