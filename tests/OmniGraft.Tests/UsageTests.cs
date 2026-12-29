using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class UsageTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private const string FiveHourOnly = """{"five_hour":{"utilization":25,"resets_at":"2026-12-22T15:00:00Z"}}""";

    private readonly string _root = Directory.CreateTempSubdirectory("og-usage-").FullName;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _refused = new();
    public void Dispose() => Files.DeleteTree(_root);

    private static JsonElement Json(string text) => JsonSerializer.Deserialize<JsonElement>(text);
    private static string Message(Action act) => Assert.Throws<GraftException>(act).Message;

    // ChatGPT

    [Fact]
    public void Codex_limits_are_named_by_duration()
    {
        var limits = Usage.ParseCodex(Json("""
            {"rateLimits":{"primary":{"usedPercent":99}},
             "rateLimitsByLimitId":{"codex":{
               "primary":{"usedPercent":12.5,"windowDurationMins":300,"resetsAt":1798000000},
               "secondary":{"usedPercent":40,"durationMinutes":10080.0,"resetsAt":null}}}}
            """));
        Assert.Equal([new Limit("5-hour", 87.5, DateTimeOffset.FromUnixTimeSeconds(1798000000), TimeSpan.FromHours(5)), new Limit("Weekly", 60, null, TimeSpan.FromDays(7))], limits.Limits);
    }

    [Theory]
    [InlineData("""{"rateLimitsByLimitId":null,"rateLimits":{"primary":null,"secondary":{"usedPercent":130,"windowDurationMins":10080,"resetsAt":1e30}}}""")]
    [InlineData("""{"rateLimitsByLimitId":{"codex":null},"rateLimits":{"primary":"x","secondary":{"usedPercent":100,"windowDurationMins":10080,"resetsAt":"soon"}}}""")]
    public void Codex_skips_what_it_cannot_read(string result) =>
        Assert.Equal([new Limit("Weekly", 0, null, Week)], Usage.ParseCodex(Json(result)).Limits);

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{"rateLimits":{"primary":{"usedPercent":"12"}}}""")]
    public void Codex_without_limits_is_an_error(string result) =>
        Assert.Contains("any limits", Message(() => Usage.ParseCodex(Json(result))));

    [Theory]
    [InlineData(300d, "5-hour")]
    [InlineData(1440d, "24-hour")]
    [InlineData(90d, "90-minute")]
    [InlineData(10080d, "Weekly")]
    [InlineData(43200d, "30-day")]
    [InlineData(0d, "Usage")]
    [InlineData(null, "Usage")]
    public void Durations_read_naturally(double? minutes, string name) => Assert.Equal(name, Usage.DurationName(minutes));

    [Theory]
    [InlineData("")]
    [InlineData("2026-12-22 INFO starting")]
    [InlineData("[1]")]
    [InlineData("""{"id":2,"result":{}}""")]
    [InlineData("""{"id":"1","result":{}}""")]
    [InlineData("""{"method":"account/updated","params":{}}""")]
    [InlineData("""{"method":"ask","id":1,"params":{}}""")]
    public void Codex_lines_that_are_not_the_answer_are_ignored(string line) => Assert.Null(Usage.CodexAnswer(line, 1));

    [Fact]
    public void Codex_errors_are_not_quoted()
    {
        var message = Message(() => Usage.CodexAnswer("""{"id":1,"error":{"code":-1,"message":"you@example.com refused"}}""", 1));
        Assert.DoesNotContain("example.com", message);
    }

    [Fact]
    public void Codex_runs_with_the_accounts_folder()
    {
        var start = Usage.CodexStart(Account(Provider.ChatGpt), @"C:\Apps\codex.exe");
        Assert.Equal(Path.Combine(_root, "home"), start.Environment["CODEX_HOME"]);
        Assert.Equal("app-server", start.ArgumentList[0]);
        Assert.Contains("cli_auth_credentials_store=\"file\"", start.ArgumentList);
        Assert.False(Usage.CodexStart(Core.Account.Default(Provider.ChatGpt), "codex.exe").Environment.ContainsKey("CODEX_HOME"));
    }

    [Fact]
    public async Task Codex_conversation_works_over_pipes()
    {
        // Fails if the first message starts with a byte order mark, or if a full error pipe blocks the command.
        var limits = await Usage.AskCodexAsync(Script("""
            [Console]::Error.Write('x' * 200000)
            $a = [Console]::In.ReadLine(); if (-not $a.StartsWith('{"method":"initialize"')) { exit 1 }
            [Console]::Out.WriteLine('log line'); [Console]::Out.WriteLine('{"id":0,"result":{}}')
            $b = [Console]::In.ReadLine(); if ($b -notlike '*"initialized"*') { exit 1 }
            $c = [Console]::In.ReadLine(); if ($c -notlike '*account/rateLimits/read*') { exit 1 }
            [Console]::Out.WriteLine('{"method":"note","params":{}}')
            [Console]::Out.WriteLine('{"id":1,"result":{"rateLimits":{"primary":{"usedPercent":10,"windowDurationMins":300}}}}')
            """), TimeSpan.FromSeconds(60), default);
        Assert.Equal("5-hour", Assert.Single(limits.Limits).Name);
    }

    [Fact]
    public async Task A_command_that_stops_early_is_reported() =>
        await Assert.ThrowsAsync<GraftException>(() => Usage.AskCodexAsync(Script("exit 3"), TimeSpan.FromSeconds(60), default));

    [Fact]
    public async Task A_missing_command_is_reported() =>
        await Assert.ThrowsAsync<GraftException>(() =>
            Usage.AskCodexAsync(new ProcessStartInfo(Path.Combine(_root, "none.exe")), TimeSpan.FromSeconds(5), default));

    [Theory]
    // PowerShell can need more than 12 seconds to start on a build server.
    [InlineData("Start-Sleep 120", "too long", 20)]
    [InlineData("exit 0", "stopped", 60)]
    public async Task A_command_is_ended_with_its_children(string then, string expected, int seconds)
    {
        var ids = Path.Combine(_root, "ids");
        var start = Script($$"""
            $child = Start-Process ping.exe -ArgumentList '-n','120','127.0.0.1' -WindowStyle Hidden -PassThru
            [IO.File]::WriteAllText($env:OG_IDS, "$PID $($child.Id)")
            {{then}}
            """);
        start.Environment["OG_IDS"] = ids;
        var error = await Assert.ThrowsAsync<GraftException>(() => Usage.AskCodexAsync(start, TimeSpan.FromSeconds(seconds), default, TimeSpan.FromSeconds(1)));
        Assert.Contains(expected, error.Message);
        // The error comes before the end, which can be late on a slow PC.
        await Usage.FinishAsync().WaitAsync(TimeSpan.FromSeconds(50));
        var (shell, child) = File.ReadAllText(ids).Split(' ') is [var first, var second] ? (int.Parse(first), int.Parse(second)) : default;
        Assert.Equal("", (HasEnded(shell) ? "" : "PowerShell still runs. ") + (HasEnded(child) ? "" : "ping still runs."));
    }

    [Fact]
    public async Task A_slow_command_may_finish_saving_after_the_timeout()
    {
        var saved = Path.Combine(_root, "saved");
        var start = Script("""
            while ($null -ne [Console]::In.ReadLine()) { }
            Start-Sleep 15
            [Console]::Out.Write('x' * 200000)
            [IO.File]::WriteAllText($env:OG_SAVED, 'new login')
            """);
        start.Environment["OG_SAVED"] = saved;
        var watch = Stopwatch.StartNew();
        await Assert.ThrowsAsync<GraftException>(() => Usage.AskCodexAsync(start, TimeSpan.FromSeconds(3), default));
        // Long before it is done, also on a slow PC.
        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(13));
        Assert.False(File.Exists(saved));
        // As the omnigraft command does before it exits.
        await Usage.FinishAsync().WaitAsync(TimeSpan.FromSeconds(50));
        Assert.True(File.Exists(saved));
    }

    [Fact]
    public async Task Cancelling_is_not_reported_as_a_timeout()
    {
        using var cancel = new CancellationTokenSource(500);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Usage.AskCodexAsync(Script("Start-Sleep 60"), TimeSpan.FromSeconds(60), cancel.Token, TimeSpan.Zero));
    }

    // Antigravity

    private const string AntigravityAnswer = """
        {"status":"SUCCESS","response":"...","command":{"name":"usage","data":{"groups":[
          {"name":"Gemini Models","buckets":[
            {"id":"gemini-weekly","window":"weekly","remaining_fraction":0.5,"reset_time":"2026-12-29T08:48:35Z"},
            {"id":"gemini-5h","window":"5h","remaining_fraction":0.25,"reset_time":"nonsense"}]},
          {"name":"Claude and GPT models","buckets":[
            {"id":"3p-weekly","window":"weekly","remaining_fraction":1,"reset_time":"1970-01-01T00:00:00Z"},
            {"id":"3p-5h","window":"5h","remaining_fraction":null}, null]},
          {"name":"Empty","buckets":null}, 7]}}}
        """;

    [Fact]
    public void Antigravity_limits_carry_their_group() => Assert.Equal(
        [new Limit("Gemini weekly", 50, new(2026, 12, 29, 8, 48, 35, TimeSpan.Zero), Week) { Covers = "Gemini Models" }, new Limit("Gemini 5-hour", 25, null, FiveHours) { Covers = "Gemini Models" },
         new Limit("Claude and GPT weekly", 100, null, Week) { Covers = "Claude and GPT models" }],
        Usage.ParseAntigravity(AntigravityAnswer).Limits);

    [Theory]
    [InlineData("")]
    [InlineData("you@example.com is not signed in")]
    [InlineData("""{"status":"ERROR","response":"you@example.com"}""")]
    [InlineData("""{"status":"SUCCESS","response":"you@example.com"}""")]
    [InlineData("""{"status":"SUCCESS","command":{"name":"help","data":{}}}""")]
    [InlineData("""{"status":"SUCCESS","command":{"name":"usage","data":null}}""")]
    [InlineData("""{"status":"SUCCESS","command":{"name":"usage","data":{"groups":[]}}}""")]
    public void Antigravity_answers_without_usage_are_errors(string output) =>
        Assert.DoesNotContain("example.com", Message(() => Usage.ParseAntigravity(output)));

    [Fact]
    public void Antigravity_gets_the_slash_command_unchanged()
    {
        var start = Usage.AntigravityStart(Account(Provider.Antigravity), @"C:\Apps\agy.exe");
        Assert.Equal(["-p", "/usage", "--output-format", "json", "--print-timeout", "20s"], start.ArgumentList);
        Assert.Equal(@"C:\Apps\agy.exe", start.FileName);
        Assert.False(start.UseShellExecute);
        Assert.Equal("true", start.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"]);
        Assert.Equal(Path.Combine(_root, "home"), start.Environment["USERPROFILE"]);
    }

    [Fact]
    public async Task Antigravity_output_is_read_with_input_closed()
    {
        var report = await Usage.AskAntigravityAsync(Script($$"""
            [void][Console]::In.ReadToEnd()
            [Console]::Out.Write('{{AntigravityAnswer.ReplaceLineEndings(" ")}}')
            """), TimeSpan.FromSeconds(60), () => { }, default);
        Assert.Equal(3, report.Limits.Count);
    }

    /// So it can't open the browser to sign in, which it does by starting another program.
    [Fact]
    public async Task Antigravity_cannot_start_another_program_while_it_is_asked()
    {
        var (started, tried) = (Path.Combine(_root, "started"), Path.Combine(_root, "tried"));
        var report = await Usage.AskAntigravityAsync(Script($$"""
            try { & $env:ComSpec /c "echo x> {{started}}" } catch { [IO.File]::WriteAllText('{{tried}}', 'x') }
            [Console]::Out.Write('{{AntigravityAnswer.ReplaceLineEndings(" ")}}')
            """), TimeSpan.FromSeconds(60), () => { }, default);
        Assert.Equal(3, report.Limits.Count);
        Assert.True(File.Exists(tried));
        Assert.False(File.Exists(started));
    }

    [Fact]
    public async Task Antigravity_that_wants_a_new_sign_in_is_not_waited_for()
    {
        var clock = Stopwatch.StartNew();
        var error = (await Assert.ThrowsAsync<GraftException>(() => Usage.AskAntigravityAsync(Script("""
            [Console]::Error.WriteLine('Authentication required. Please visit the URL to log in:')
            [Console]::Error.WriteLine('  https://example.com/you@example.com')
            Start-Sleep 90
            """), TimeSpan.FromSeconds(80), () => { }, default))).Message;
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60));
        Assert.Contains("internet", error);
        Assert.DoesNotContain("example.com", error);
    }

    [Fact]
    public void Starters_of_package_managers_are_known()
    {
        var exe = Path.Combine(_root, "agy.exe");
        Assert.False(OneProgram.IsStarter(exe));
        File.WriteAllText(Path.Combine(_root, "agy.shim"), "");
        Assert.True(OneProgram.IsStarter(exe));
        Assert.True(OneProgram.IsStarter(@"C:\ProgramData\chocolatey\bin\agy.exe"));
    }

    [Fact]
    public async Task Antigravity_that_answers_a_question_is_not_asked_again_until_it_is_updated()
    {
        var command = Path.Combine(_root, "agy.cmd");
        var asked = Path.Combine(_root, "asked");
        File.WriteAllText(command, $$"""@echo x>>"{{asked}}" & @echo {"status":"SUCCESS","response":"hello"}""");
        var error = "";
        var taken = 0;
        for (var i = 0; i < 2; i++) error = await Ask();
        // Nor does it cost the minute.
        Assert.Equal(1, taken);
        Assert.Contains("Update it", error);
        Assert.Single(File.ReadAllLines(asked));
        File.SetLastWriteTimeUtc(command, DateTime.UtcNow.AddMinutes(1));
        await Ask();
        Assert.Equal(2, File.ReadAllLines(asked).Length);

        async Task<string> Ask() => (await Assert.ThrowsAsync<GraftException>(() => Usage.AskAntigravityAsync(
            new ProcessStartInfo(command) { UseShellExecute = false }, TimeSpan.FromSeconds(60), () => taken++, default))).Message;
    }

    // Claude

    [Fact]
    public void Claude_reports_what_is_left_per_model_too()
    {
        var limits = Usage.ParseClaude("""
            {"five_hour":{"utilization":25.5,"resets_at":"2026-12-22T15:00:00+00:00"},
             "seven_day":{"utilization":120,"resets_at":1798000000},
             "limits":[null,{"kind":"session","percent":1},
               {"kind":"weekly_scoped","scope":{"model":null},"percent":1},
               {"kind":"weekly_scoped","scope":{"model":{"display_name":"Example"}},"percent":"1"},
               {"kind":"weekly_scoped","scope":{"model":{"display_name":"Example"}},"percent":30,"resets_at":null}]}
            """);
        Assert.Equal([new Limit("5-hour", 74.5, new(2026, 12, 22, 15, 0, 0, TimeSpan.Zero), FiveHours),
            new Limit("Weekly", 0, DateTimeOffset.FromUnixTimeSeconds(1798000000), Week), new Limit("Example weekly", 70, null, Week, Extra: true) { Covers = "Example" }], limits);
    }

    [Fact]
    public void Claude_plan_without_a_five_hour_limit() =>
        Assert.Equal([new Limit("Weekly", 90, null, Week)], Usage.ParseClaude("""{"five_hour":null,"seven_day":{"utilization":10}}"""));

    [Theory]
    [InlineData("")]
    [InlineData("<html>")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"five_hour":{"utilization":null},"seven_day":{"utilization":10}}""")]
    [InlineData("""{"five_hour":"soon","seven_day":{"utilization":10}}""")]
    public void Unreadable_Claude_answers_are_errors(string body) => Message(() => Usage.ParseClaude(body));

    [Fact]
    public void Token_cache_skips_bad_entries_and_picks_the_longest_lasting()
    {
        var tokens = Usage.ParseTokenCache(Encoding.UTF8.GetBytes($$"""
            {"a:b:https://api.anthropic.com:user:inference user:profile":{"token":"good","refreshToken":"r","expiresAt":{{Ms(60)}} },
             "a:b:https://api.anthropic.com:user:inference":{"token":"wrong-scope","expiresAt":{{Ms(900)}} },
             "sooner":{"token":"sooner","expiresAt":{{Ms(30)}} },
             "old":{"token":"old","expiresAt":{{Ms(1)}} },
             "1":null,"2":[],"3":{"token":null,"expiresAt":1},"4":{"token":"x"},"5":{"token":"x","expiresAt":"1"},
             "6":{"token":"x","expiresAt":1e300},"7":{"token":"line\nbreak","expiresAt":{{Ms(999)}} } }
            """));
        Assert.Equal(4, tokens.Count);
        Assert.Equal("good", Usage.Best(tokens, Now)!.Value);
        Assert.Null(Usage.Best(tokens, Now.AddHours(1)));
        Assert.Empty(Usage.ParseTokenCache("[]"u8));
    }

    [Theory]
    [InlineData("acct:a|client:https://api.anthropic.com:user:profile", true)]
    [InlineData("client https://api.anthropic.com", true)]
    [InlineData("entry", true)]
    [InlineData("client https://api.other.example:user:profile", false)]
    [InlineData("client https://api.anthropic.com.other.example:user:profile", false)]
    [InlineData("client https://api.anthropic.com:8443:user:profile", false)]
    [InlineData("client http://api.anthropic.com:user:profile", false)]
    [InlineData("client https://api.other.example", false)]
    public void A_token_from_another_host_is_never_sent(string name, bool used)
    {
        var cache = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object> { [name] = new { token = "t", expiresAt = Ms(60) } });
        Assert.Equal(used, Usage.Best(Usage.ParseTokenCache(cache), Now) is not null);
    }

    [Fact]
    public async Task Claude_usage_is_read_with_the_desktop_token()
    {
        WriteDesktopLogin("desktop-token", 60);
        WriteCommandLineLogin("cli-token", 600);
        var web = new Web(HttpStatusCode.OK, FiveHourOnly);
        var limits = await ReadClaude(web);
        Assert.Equal(75, Assert.Single(limits.Limits).Remaining);
        Assert.Equal("Bearer desktop-token", web.Authorization);
        Assert.Equal("https://api.anthropic.com/api/oauth/usage", web.Address);
    }

    [Fact]
    public async Task Claude_falls_back_to_the_command_lines_token()
    {
        WriteDesktopLogin("desktop-token", 1);
        WriteCommandLineLogin("cli-token", 60);
        var web = new Web(HttpStatusCode.OK, FiveHourOnly);
        await ReadClaude(web);
        Assert.Equal("Bearer cli-token", web.Authorization);
    }

    [Fact]
    public void Claude_logins_that_cannot_be_used_say_why()
    {
        Assert.Contains("isn't signed in", FindError());
        File.WriteAllText(Path.Combine(_root, "config.json"), """{"oauth:tokenCacheV2":"bm90IGEgY2FjaGU="}""");
        Assert.Contains("can't be read", FindError());
        WriteDesktopLogin("desktop-token", -5);
        Assert.Contains("expired", FindError());
        // A changed byte fails the tag check.
        var path = Path.Combine(_root, "config.json");
        var data = Convert.FromBase64String(Json(File.ReadAllText(path)).GetProperty("oauth:tokenCacheV2").GetString()!);
        data[20] ^= 1;
        File.WriteAllText(path, JsonSerializer.Serialize(new Dictionary<string, string> { ["oauth:tokenCacheV2"] = Convert.ToBase64String(data) }));
        Assert.Contains("can't be read", FindError());

        string FindError() => Message(() => Usage.FindClaudeToken(_root, _root, Now, null, _refused));
    }

    [Fact]
    public async Task Claude_is_read_with_the_sign_in_that_was_chosen_and_no_other()
    {
        WriteDesktopLogin("desktop-token", 60);
        WriteCommandLineLogin("cli-token", 60);
        foreach (var (from, token, source) in new[] { ("command", "cli-token", "command"), ("app", "desktop-token", "app"), ("browser", "desktop-token", "app"), (null, "desktop-token", "app") })
        {
            var web = new Web(HttpStatusCode.OK, FiveHourOnly);
            Assert.Equal(source, (await ReadClaude(web, from)).Source);
            Assert.Equal(("Bearer " + token, 1), (web.Authorization, web.Requests));
        }
        WriteDesktopLogin("desktop-token", -5);
        Assert.Contains("Claude app's saved login has expired", Error("app"));
        File.Delete(Path.Combine(_root, "config.json"));
        Assert.Contains("Claude app isn't signed in", Error("app"));
        WriteCommandLineLogin("cli-token", -5);
        Assert.Contains("Claude Code's saved login has expired", Error("command"));
        File.Delete(Path.Combine(_root, ".credentials.json"));
        WriteDesktopLogin("desktop-token", 60);
        Assert.Contains("Claude Code isn't signed in", Error("command"));

        string Error(string from) => Message(() => Usage.FindClaudeToken(_root, _root, Now, from, _refused));
    }

    [Fact]
    public async Task A_refused_Claude_login_costs_one_request_and_the_next_reading_uses_the_other()
    {
        WriteDesktopLogin("desktop-token", 60);
        WriteCommandLineLogin("cli-token", 60);
        Assert.Equal("Bearer desktop-token", await Asked(HttpStatusCode.Unauthorized));
        Assert.Equal("Bearer cli-token", await Asked(HttpStatusCode.OK, 1));
        Assert.Equal("Bearer cli-token", await Asked(HttpStatusCode.Unauthorized, 2));
        // Both were refused, which may pass: they take turns, one a reading.
        Assert.Equal("Bearer desktop-token", await Asked(HttpStatusCode.Unauthorized, 3));
        Assert.Equal("Bearer cli-token", await Asked(HttpStatusCode.Unauthorized, 4));
        Assert.Equal("Bearer desktop-token", await Asked(HttpStatusCode.OK, 5));
        Assert.Equal("Bearer desktop-token", await Asked(HttpStatusCode.OK, 6));
        // A choice is kept to, refused or not.
        Assert.Equal("Bearer cli-token", await Asked(HttpStatusCode.Unauthorized, 7, "command"));
        Assert.Equal("Bearer cli-token", await Asked(HttpStatusCode.Unauthorized, 8, "command"));
        // A login that was renewed is a new one.
        await Asked(HttpStatusCode.Unauthorized, 9);
        WriteDesktopLogin("renewed-token", 60);
        Assert.Equal("Bearer renewed-token", await Asked(HttpStatusCode.OK, 10));
        Assert.DoesNotContain(_refused.Keys, k => k.Contains("token"));
    }

    [Fact]
    public async Task Trouble_other_than_a_refused_login_does_not_change_which_one_is_used()
    {
        WriteDesktopLogin("desktop-token", 60);
        WriteCommandLineLogin("cli-token", 60);
        foreach (var web in new[] { new Web(HttpStatusCode.TooManyRequests, ""), new Web(HttpStatusCode.InternalServerError, ""),
            new Web(0, "", new HttpRequestException("x")), new Web(0, "", new TaskCanceledException()) })
        {
            await Assert.ThrowsAnyAsync<GraftException>(() => ReadClaude(web));
            Assert.Equal(1, web.Requests);
        }
        Assert.Equal("Bearer desktop-token", await Asked(HttpStatusCode.OK));
    }

    [Fact]
    public async Task Claude_limits_are_those_of_the_organisation_in_use()
    {
        // The other one lasts longer, which used to decide.
        WriteDesktopLogins(Login("org-a", 30, "pro"), Login("org-b", 600, "team"));
        WriteCommandLineLogin("cli-token", 900);
        WriteHistory("""{"samples":[{"t":3,"org":"ORG-A"},{"t":1,"org":"org-b"},{"org":"org-b"},7,{"t":2,"org":"org-b"}]}""");
        var web = new Web(HttpStatusCode.OK, FiveHourOnly);
        var report = await ReadClaude(web);
        Assert.Equal(("Bearer org-a-token", 1, "Pro", "app"), (web.Authorization, web.Requests, report.Plan, report.Source));
        // Refused, it gives way to Claude Code's sign-in, and never to the other organisation's.
        Assert.Equal("Bearer org-a-token", await Asked(HttpStatusCode.Unauthorized, 1));
        Assert.Equal("Bearer cli-token", await Asked(HttpStatusCode.OK, 2));
        Assert.Equal("Bearer org-a-token", await Asked(HttpStatusCode.OK, 3, "app"));
        Assert.Equal("Bearer cli-token", await Asked(HttpStatusCode.OK, 4, "command"));
    }

    [Fact]
    public async Task An_expired_login_of_the_organisation_in_use_is_not_replaced_by_another_organisations()
    {
        WriteDesktopLogins(Login("org-a", -5, "pro"), Login("org-b", 600, "team"));
        WriteHistory("""{"samples":[{"t":1,"org":"org-a"}]}""");
        foreach (var from in new[] { null, "app" })
        {
            var web = new Web(HttpStatusCode.OK, FiveHourOnly);
            var error = (await Assert.ThrowsAsync<GraftException>(() => ReadClaude(web, from))).Message;
            Assert.Contains("has expired", error);
            Assert.DoesNotContain("org-", error);
            Assert.Equal(0, web.Requests);
        }
        // As with one organisation, Claude Code's sign-in is next when none was chosen.
        WriteCommandLineLogin("cli-token", 60);
        Assert.Equal("Bearer cli-token", await Asked(HttpStatusCode.OK));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"samples":[]}""")]
    [InlineData("""{"samples":[{"t":1,"org":"another-form"}]}""")]
    [InlineData("""{"samples":[{"t":1,"org":"org-a"},{"t":2}]}""")]
    public async Task Without_a_login_for_a_known_organisation_the_longest_lasting_is_used(string? history)
    {
        WriteDesktopLogins(Login("org-a", 30, "pro"), Login("org-b", 600, "team"), NoLimits("org-c"));
        if (history is not null) WriteHistory(history);
        Assert.Equal("Bearer org-b-token", await Asked(HttpStatusCode.OK));
    }

    [Fact]
    public async Task A_login_that_cannot_read_limits_is_not_replaced_by_another_organisations()
    {
        WriteDesktopLogins(NoLimits("org-c"), Login("org-b", 600, "team"));
        WriteHistory("""{"samples":[{"t":1,"org":"org-c"}]}""");
        foreach (var (from, instead) in new[] { (null, "Use Claude Code once"), ("app", "Choose another sign-in") })
        {
            var web = new Web(HttpStatusCode.OK, FiveHourOnly);
            var error = (await Assert.ThrowsAsync<GraftException>(() => ReadClaude(web, from))).Message;
            Assert.Contains("can't be used to read limits. " + instead, error);
            Assert.DoesNotContain("org-", error);
            Assert.Equal(0, web.Requests);
        }
        WriteCommandLineLogin("cli-token", 60);
        Assert.Equal("Bearer cli-token", await Asked(HttpStatusCode.OK));
    }

    [Theory]
    [InlineData(false, "org-a", "ORG-A")]
    [InlineData(false, null, null)]
    [InlineData(true, "org-a", "org-b")]
    [InlineData(true, "org-a", null)]
    public void The_organisation_in_use_is_looked_up_only_when_the_logins_may_differ(bool looks, params string?[] organisations)
    {
        var looked = false;
        var tokens = organisations.Select(o => new Usage.ClaudeToken("t", Now, true, null, o)).ToList();
        Assert.Equal(tokens, Usage.InUse(tokens, () => { looked = true; return null; }));
        Assert.Equal(looks, looked);
    }

    [Fact]
    public async Task A_report_and_a_look_on_this_PC_mark_the_same_organisation_without_naming_it()
    {
        var account = Account(Provider.Claude);
        string? Mark() => Usage.OrganisationMark(account, _root, Now);
        async Task<string?> Read(string? from = null) => (await ReadClaude(new Web(HttpStatusCode.OK, FiveHourOnly), from)).Who;
        Assert.Null(Mark());
        WriteDesktopLogin("desktop-token", 60);
        Assert.Equal((null, null), (Mark(), await Read()));

        WriteDesktopLogins(Login("org-a", 30, "pro"), Login("org-b", 600, "team"));
        WriteHistory("""{"samples":[{"t":1,"org":"org-a"}]}""");
        var a = Mark();
        Assert.Equal(Figures.Mark(account, "org-a"), a);
        Assert.Equal(a, await Read());
        WriteHistory("""{"samples":[{"t":1,"org":"org-a"},{"t":2,"org":"org-b"}]}""");
        var b = Mark();
        Assert.Equal(Figures.Mark(account, "org-b"), b);
        Assert.Equal(b, await Read());
        // Without that file it is the one whose login is used.
        WriteHistory("[]");
        Assert.Equal((b, b), (Mark(), await Read()));
        // It is known even when that login can't be used.
        WriteDesktopLogins(Login("org-a", -5, "pro"), Login("org-b", 600, "team"));
        WriteHistory("""{"samples":[{"t":3,"org":"org-a"}]}""");
        Assert.Equal(a, Mark());
        // Claude Code's sign-in says nothing about it.
        WriteCommandLineLogin("cli-token", 60);
        Assert.Null(await Read("command"));
        Assert.Null(Usage.OrganisationMark(account with { DataDir = _root, ReadFrom = "command" }));
        Assert.Null(Usage.OrganisationMark(account with { DataDir = _root, Paused = true }));
        Assert.Equal(Figures.Mark(account with { DataDir = _root }, "org-a"), Usage.OrganisationMark(account with { DataDir = _root }));
    }

    [Theory]
    [InlineData("client:org:https://api.anthropic.com:user:profile", "org")]
    [InlineData("acct:a|client:org:https://api.anthropic.com:user:profile", "org")]
    [InlineData("acct:a|client:https://api.anthropic.com:user:profile", null)]
    [InlineData("a:b:org:https://api.anthropic.com", null)]
    [InlineData("client:https://api.anthropic.com", null)]
    [InlineData("entry", null)]
    public void The_organisation_is_read_only_from_a_name_in_the_known_form(string name, string? organisation)
    {
        var cache = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object> { [name] = new { token = "t", expiresAt = Ms(60) } });
        Assert.Equal(organisation, Assert.Single(Usage.ParseTokenCache(cache)).Organisation);
    }

    [Fact]
    public void Two_Claude_sign_ins_are_the_same_only_when_that_is_certain()
    {
        const string A = "11111111-1111-1111-1111-111111111111", B = "22222222-2222-2222-2222-222222222222", Team = "99999999-9999-9999-9999-999999999999";
        var place = 0;
        ClaudeLogins Look(string? command, params (string? Person, string? Organisation, string Token)[] app)
        {
            foreach (var file in new[] { ".credentials.json", "config.json" }) File.Delete(Path.Combine(_root, file));
            if (command is not null) WriteCommandLineLogin(command, 60);
            if (app.Length > 0) WriteDesktopLogins(app.Select(a => ($"{(a.Person is null ? "" : $"acct:{a.Person}|")}client{place++}:{(a.Organisation is null ? "" : a.Organisation + ":")}https://api.anthropic.com:user:profile", a.Token, 60, (string?)null)).ToArray());
            return Usage.ClaudeLoginsOf(_root, _root);
        }
        ClaudeLogin App(params (string?, string?, string)[] app) => Look(null, app).App!;

        var own = App((A, Team, "one"));
        // A renewed token is still theirs, and so are two of one person.
        Assert.True(own.IsSame(App((A.ToUpperInvariant(), Team, "two"))));
        Assert.True(own.IsSame(App((A, Team, "two"), (A, Team, "three"))));
        // In a team, each person has an allowance of their own. A person can be in two teams.
        Assert.True(own.IsAnother(App((B, Team, "two"))) && own.IsAnother(App((A, B, "two"))));
        // The organisation alone, words instead of IDs and logins of two people say too little.
        foreach (var unknown in new[] { App((null, Team, "two")), App((A, null, "two")), App((A, Team, "two"), (B, Team, "three")) })
            Assert.False(own.IsSame(unknown) || own.IsAnother(unknown) || unknown.Who is not null);
        Assert.Null(App(("default", "default", "two")).Who);
        // Claude Code names nobody. Only the very same token is certain.
        Assert.True(own.IsSame(Look("one").Command!));
        Assert.False(own.IsSame(Look("two").Command!));
        Assert.Equal(new(null, null), Look(null));
        Assert.DoesNotContain(A, own.ToString());

        var account = Account(Provider.Claude) with { DataDir = _root, HomeDir = _root };
        Look("one", (A, Team, "two"));
        Assert.True(own.IsSame(Usage.ClaudeLoginsOf(account)!.App!));
        Assert.Null(Usage.ClaudeLoginsOf(account with { Paused = true }));
    }

    [Fact]
    public async Task A_report_says_which_Claude_sign_in_it_was_really_read_with()
    {
        const string A = "11111111-1111-1111-1111-111111111111", Team = "99999999-9999-9999-9999-999999999999";
        void App(string person, string token) => WriteDesktopLogins(($"acct:{person}|client:{Team}:https://api.anthropic.com:user:inference user:profile", token, 60, null));
        App(A, "one");
        var before = Usage.ClaudeLoginsOf(_root, _root).App!;
        Assert.Equal(before, (await ReadClaude(new Web(HttpStatusCode.OK, FiveHourOnly))).ReadAs);
        // Another person of the same organisation, after the look.
        App(Team, "two");
        Assert.True((await ReadClaude(new Web(HttpStatusCode.OK, FiveHourOnly))).ReadAs!.IsAnother(before));
        File.Delete(Path.Combine(_root, "config.json"));
        WriteCommandLineLogin("three", 60);
        Assert.Equal(Usage.ClaudeLoginsOf(_root, _root).Command, (await ReadClaude(new Web(HttpStatusCode.OK, FiveHourOnly))).ReadAs);
    }

    private static (string Name, string Token, int Minutes, string? Plan) Login(string organisation, int minutes, string plan) =>
        ($"client:{organisation}:https://api.anthropic.com:user:inference user:profile", organisation + "-token", minutes, plan);

    private static (string Name, string Token, int Minutes, string? Plan) NoLimits(string organisation) =>
        ($"client:{organisation}:https://api.anthropic.com:user:inference", organisation + "-token", 900, "max");

    private void WriteHistory(string json) => File.WriteAllText(Path.Combine(_root, "plan-usage-history.json"), json);

    /// The login that one reading used.
    private async Task<string?> Asked(HttpStatusCode status, int minute = 0, string? from = null)
    {
        var web = new Web(status, FiveHourOnly);
        try { await ReadClaude(web, from, Now.AddMinutes(minute)); }
        catch (GraftException e) when (status != HttpStatusCode.OK) { Assert.DoesNotContain("token", e.Message); }
        Assert.Equal(1, web.Requests);
        return web.Authorization;
    }

    [Fact]
    public void Codex_limits_for_one_kind_of_work_are_marked_as_extra()
    {
        var report = Usage.ParseCodex(Json("""
            {"accountId":"acc","rateLimits":{},"rateLimitsByLimitId":{
             "codex":{"primary":{"usedPercent":10,"windowDurationMins":300},"credits":{"hasCredits":true,"unlimited":false,"balance":"1234.5"},
                      "individualLimit":{"limit":"100","used":"40","remainingPercent":60,"resetsAt":1798000000},"rateLimitReachedType":"workspace_member_credits_depleted"},
             "code_review":{"limitName":null,"primary":{"usedPercent":25,"windowDurationMins":10080}},
             "x1":{"limitName":"Codex Spark","primary":{"usedPercent":100,"windowDurationMins":300},"secondary":null},
             "odd":7}}
            """));
        Assert.Equal([("5-hour", 90, false), ("Code review weekly", 75, true), ("Codex Spark 5-hour", 0, true), ("Personal spending", 60, true)],
            report.Limits.Select(l => (l.Name, l.Remaining, l.Extra)));
        Assert.Equal([null, "Code review", "Codex Spark", null], report.Limits.Select(l => l.Covers));
        Assert.Equal(new Spending(Balance: new(1234.5m, null)), report.Spending);
        Assert.Equal(("acc", "The workspace has no credits left."), (report.Allowance, report.Stopped));
    }

    [Fact]
    public void Codex_limits_never_share_a_name_and_none_is_listed_twice()
    {
        var same = Usage.ParseCodex(Json("""
            {"rateLimitsByLimitId":{"codex":{"primary":{"usedPercent":1,"windowDurationMins":300}},
             "a_two":{"limitName":"Spark","primary":{"usedPercent":3,"windowDurationMins":300}},
             "a_one":{"limitName":"Spark","primary":{"usedPercent":2,"windowDurationMins":300}}}}
            """));
        Assert.Equal(["5-hour 99", "Spark 5-hour 98", "Spark 5-hour (A two) 97"], same.Limits.Select(l => $"{l.Name} {l.Remaining}"));
        Assert.Equal([null, "Spark", "Spark"], same.Limits.Select(l => l.Covers));
        var other = Usage.ParseCodex(Json("""
            {"rateLimits":{"limitId":"new","primary":{"usedPercent":1,"windowDurationMins":300}},
             "rateLimitsByLimitId":{"new":{"primary":{"usedPercent":1,"windowDurationMins":300}}}}
            """));
        Assert.Equal("5-hour", Assert.Single(other.Limits).Name);
    }

    [Theory]
    [InlineData("""{"hasCredits":false,"unlimited":false,"balance":"0"}""", false)]
    [InlineData("""{"hasCredits":true,"unlimited":false,"balance":"lots"}""", false)]
    [InlineData("""{"hasCredits":true,"unlimited":false,"balance":null}""", false)]
    [InlineData("""{"hasCredits":false,"unlimited":true,"balance":null}""", true)]
    [InlineData("null", false)]
    public void Codex_credits_show_only_when_there_are_some(string credits, bool unlimited)
    {
        var report = Usage.ParseCodex(Json("""{"rateLimits":{"primary":{"usedPercent":1},"credits":""" + credits + "}}"));
        Assert.Equal(unlimited ? new Spending(Unlimited: true) : null, report.Spending);
        Assert.Null(report.Stopped);
    }

    [Fact]
    public void Claude_extra_usage_is_read_in_its_own_currency()
    {
        const string old = """ "extra_usage":{"is_enabled":ON,"monthly_limit":5000,"used_credits":420,"currency":"USD","decimal_places":2}""";
        Assert.Equal(new Spending(new(4.2m, "USD"), new(50, "USD")), Usage.ParseClaudeSpending("{" + old.Replace("ON", "true") + "}"));
        Assert.Null(Usage.ParseClaudeSpending("{" + old.Replace("ON", "false") + "}"));
        // The newer part of the answer goes first. A balance shows even with extra usage off.
        Assert.Equal(new Spending(new(1500, "JPY"), new(9000, "JPY")), Usage.ParseClaudeSpending("{" + old.Replace("ON", "false")
            + ""","spend":{"enabled":true,"used":{"amount_minor":1500,"currency":"JPY","exponent":0},"limit":{"amount_minor":9000,"currency":"JPY","exponent":0},"balance":null}}"""));
        Assert.Equal(new Spending(Balance: new(5, "USD")), Usage.ParseClaudeSpending("""{"spend":{"enabled":false,"used":{"amount_minor":1,"currency":"USD"},"balance":{"amount_minor":500,"currency":"USD","exponent":2}}}"""));
        foreach (var odd in new[] { "{}", "[]", "", """{"spend":7,"extra_usage":"x"}""", """{"spend":{"enabled":true,"used":{"amount_minor":-5,"currency":"USD","exponent":99}}}""" })
            Assert.Null(Usage.ParseClaudeSpending(odd));
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, "too many")]
    [InlineData(HttpStatusCode.Unauthorized, "Use Claude Code once")]
    [InlineData(HttpStatusCode.Redirect, "302")]
    [InlineData(HttpStatusCode.InternalServerError, "500")]
    public async Task Claude_refusals_are_plain_and_quote_nothing(HttpStatusCode status, string expected)
    {
        WriteCommandLineLogin("cli-token", 60);
        var error = await Assert.ThrowsAnyAsync<GraftException>(() => ReadClaude(new Web(status, "you@example.com")));
        Assert.Contains(expected, error.Message);
        Assert.DoesNotContain("example.com", error.Message);
        Assert.DoesNotContain("cli-token", error.Message);
    }

    [Fact]
    public async Task ClaudeSaysThatThePaymentIsOverdue()
    {
        static string Refusal(string code) => """{"type":"error","error":{"type":"permission_error","message":"For you@example.com.","details":{"error_code":"CODE"}}}""".Replace("CODE", code);
        WriteCommandLineLogin("cli-token", 60);
        Assert.Contains("overdue", (await Assert.ThrowsAsync<UnpaidException>(() => ReadClaude(new Web(HttpStatusCode.Forbidden, Refusal("subscription_past_due"))))).Message);
        // It can also come without the code.
        foreach (var words in new[] { "Your subscription payment is past due. Please pay your overdue invoice to restore access.", "Payment overdue." })
            await Assert.ThrowsAsync<UnpaidException>(() => ReadClaude(new Web(HttpStatusCode.Forbidden, $$$"""{"type":"error","error":{"type":"permission_error","message":"{{{words}}}"}}""")));
        await Assert.ThrowsAsync<UnpaidException>(() => ReadClaude(new Web(HttpStatusCode.PaymentRequired, """{"error":{"type":"billing_error","message":"x"}}""")));
        // Any other reason is only named, and only when it is a plain code.
        Assert.Contains("(error 403, something_else)", (await Assert.ThrowsAnyAsync<GraftException>(() => ReadClaude(new Web(HttpStatusCode.Forbidden, Refusal("something_else"))))).Message);
        foreach (var body in new[] { Refusal("you@example.com"), Refusal("") })
            Assert.Contains("(error 403, permission_error)", (await Assert.ThrowsAnyAsync<GraftException>(() => ReadClaude(new Web(HttpStatusCode.Forbidden, body)))).Message);
        foreach (var body in new[] { "[]", "", "past due", """{"error":"subscription_past_due"}""" })
            Assert.Contains("(error 403).", (await Assert.ThrowsAnyAsync<GraftException>(() => ReadClaude(new Web(HttpStatusCode.Forbidden, body)))).Message);
    }

    /// The code tells who refuses and what, but not why, so nothing is said about a payment.
    [Theory]
    [InlineData("oauth_not_allowed_for_organization", "For you@example.com.", "oauth_not_allowed_for_organization")]
    [InlineData("", "OAuth authentication is currently not allowed for this organization.", "permission_error")]
    public async Task A_sign_in_that_its_organization_may_not_use_is_told_in_plain_words(string code, string words, string logged)
    {
        WriteCommandLineLogin("cli-token", 60);
        var web = new Web(HttpStatusCode.Forbidden, """{"type":"error","error":{"type":"permission_error","message":"WORDS","details":{"error_code":"CODE"}}}""".Replace("CODE", code).Replace("WORDS", words));
        var error = await Assert.ThrowsAsync<RefusedException>(() => ReadClaude(web));
        Assert.StartsWith("Claude's service doesn't allow this sign-in to read limits for its organization.", error.Message);
        Assert.Contains("ask its admin", error.Message);
        foreach (var not in new[] { "403", "overdue", "invoice", "again later", "example.com", "cli-token" }) Assert.DoesNotContain(not, error.Message);
        Assert.Equal(logged, error.Code);
    }

    [Fact]
    public async Task Claude_out_of_reach_or_slow_is_reported()
    {
        WriteCommandLineLogin("cli-token", 60);
        Assert.Contains("reached", (await Assert.ThrowsAsync<GraftException>(() =>
            ReadClaude(new Web(0, "", new HttpRequestException("x"))))).Message);
        Assert.Contains("too long", (await Assert.ThrowsAsync<GraftException>(() =>
            ReadClaude(new Web(0, "", new TaskCanceledException())))).Message);
    }

    [Fact]
    public void Packaged_Claude_folder_is_the_first_with_a_profile_in_it()
    {
        string roaming = Path.Combine(_root, "r"), local = Path.Combine(_root, "l");
        var plain = Path.Combine(roaming, "Claude");
        var moved = Path.Combine(local, "Claude-Data", "claude_x");
        var redirected = Path.Combine(local, "Packages", "Claude_X", "LocalCache", "Roaming", "Claude");
        Assert.Equal(plain, Usage.ClaudeDataFolder("Claude_X", roaming, local));
        Directory.CreateDirectory(moved);
        File.WriteAllText(Path.Combine(moved, "config.json"), "{}");
        Fill(redirected);
        Assert.Equal(redirected, Usage.ClaudeDataFolder("Claude_X", roaming, local));
        Fill(moved);
        Assert.Equal(moved, Usage.ClaudeDataFolder("Claude_X", roaming, local));
        Assert.Equal(plain, Usage.ClaudeDataFolder(null, roaming, local));

        static void Fill(string folder)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "config.json"), "{}");
            File.WriteAllText(Path.Combine(folder, "Local State"), "{}");
        }
    }

    [Fact]
    public void ChatGpt_says_the_plan_and_the_saved_resets()
    {
        const string limits = """ "rateLimits":{"planType":"PLAN","primary":{"usedPercent":1}} """;
        var report = Usage.ParseCodex(Json("{" + limits.Replace("PLAN", "plus") + """
            ,"rateLimitResetCredits":{"availableCount":3,"credits":[
              {"id":"a","status":"redeemed","expiresAt":1700000000},{"id":"b","status":"available","expiresAt":null},
              {"id":"c","status":"available","expiresAt":1799000000},{"id":"d","status":"available","expiresAt":1798000000}]}}
            """));
        Assert.Equal("Plus", report.Plan);
        Assert.Equal(new SavedResets(3, DateTimeOffset.FromUnixTimeSeconds(1798000000)), report.SavedResets);
        foreach (var none in new[] { "null", "{}", """{"availableCount":0,"credits":[]}""", """{"availableCount":-1}""" })
            Assert.Null(Usage.ParseCodex(Json("{" + limits + $$""","rateLimitResetCredits":{{none}}}""")).SavedResets);
        // None is something else than not known.
        foreach (var (given, count) in new (string, int?)[] { ("null", null), ("{}", null), ("""{"availableCount":0,"credits":[]}""", 0), ("""{"availableCount":-1}""", null), ("""{"availableCount":2}""", 2) })
            Assert.Equal(count, Usage.ParseCodex(Json("{" + limits + $$""","rateLimitResetCredits":{{given}}}""")).SavedCount);
        Assert.Equal(new SavedResets(2, null), Usage.ParseCodex(Json("{" + limits + ""","rateLimitResetCredits":{"availableCount":2,"credits":null}}""")).SavedResets);
    }

    [Theory]
    [InlineData("enterprise_cbp_automation", "Enterprise")]
    [InlineData("self_serve_business_prolite", "Business")]
    [InlineData("business", "Enterprise")]
    [InlineData("team", "Business")]
    [InlineData("pro", "Pro 200")]
    [InlineData("unknown", null)]
    [InlineData(null, null)]
    public void A_plan_without_a_plain_name_is_left_out(string? type, string? name) => Assert.Equal(name, Usage.ChatGptPlan(type));

    [Theory]
    [InlineData(""" "subscriptionType":"max","rateLimitTier":"default_claude_max_20x" """, "Max 20x")]
    [InlineData(""" "subscriptionType":"max" """, "Max")]
    [InlineData(""" "subscriptionType":"pro","rateLimitTier":"default_claude_ai" """, "Pro")]
    [InlineData(""" "subscriptionType":"something new" """, null)]
    [InlineData(""" "subscriptionType":7 """, null)]
    public void Claude_plan_comes_with_the_login_that_is_used(string fields, string? plan)
    {
        var tokens = Usage.ParseTokenCache(Encoding.UTF8.GetBytes($$"""
            {"a":{"token":"used","expiresAt":{{Ms(60)}},{{fields}} },"b":{"token":"older","expiresAt":{{Ms(30)}},"subscriptionType":"free"} }
            """));
        Assert.Equal(plan, Usage.Best(tokens, Now)!.Plan);
    }

    [Fact]
    public async Task CodexHasEndedWhenAnAnswerAboutAConversationIsMissing()
    {
        var file = Path.Combine(_root, "late.txt");
        // It greets, and goes on with what it was asked after nobody waits any more. PowerShell can take too long to start on a busy PC.
        ProcessStartInfo Server(string[] _) => new("cmd.exe", $"/d /s /c \"echo {{\"id\":0,\"result\":{{}}}}& findstr x >nul & ping -n 3 127.0.0.1 >nul & echo done>\"{file}\"\"") { UseShellExecute = false };
        var problem = await Assert.ThrowsAsync<GraftException>(() => Usage.WithCodexAsync(Server, TimeSpan.FromSeconds(3), "refused", ask => ask("thread/delete", new { })));
        Assert.Contains("too long", problem.Message);
        Assert.True(File.Exists(file), "Codex was still at it.");
    }

    // Helpers

    private static readonly TimeSpan FiveHours = TimeSpan.FromHours(5), Week = TimeSpan.FromDays(7);

    private Account Account(Provider provider) => new()
        { Provider = provider, Name = "work", DataDir = Path.Combine(_root, "data"), HomeDir = Path.Combine(_root, "home") };

    private static long Ms(int minutes) => Now.AddMinutes(minutes).ToUnixTimeMilliseconds();

    /// Stands in for a vendor's command.
    private static ProcessStartInfo Script(string text) => new("powershell.exe")
    {
        UseShellExecute = false,
        ArgumentList = { "-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(text)) },
    };

    private static bool HasEnded(int id)
    {
        try { using var process = Process.GetProcessById(id); return process.WaitForExit(5000); }
        catch (ArgumentException) { return true; }
    }

    private Task<UsageReport> ReadClaude(Web web, string? from = null, DateTimeOffset? now = null) =>
        Usage.ReadClaudeAsync(Account(Provider.Claude) with { ReadFrom = from }, _root, _root, new HttpClient(web), now ?? Now, _ => { }, default, _refused);

    private void WriteCommandLineLogin(string token, int minutes) => File.WriteAllText(Path.Combine(_root, ".credentials.json"),
        $$$"""{"claudeAiOauth":{"accessToken":"{{{token}}}","refreshToken":"r","expiresAt":{{{Ms(minutes)}}}}}""");

    private void WriteDesktopLogin(string token, int minutes) => WriteDesktopLogins(("entry", token, minutes, null));

    /// Sealed the way Claude does it, with a made-up key.
    private void WriteDesktopLogins(params (string Name, string Token, int Minutes, string? Plan)[] logins)
    {
        byte[] key = RandomNumberGenerator.GetBytes(32), nonce = RandomNumberGenerator.GetBytes(12), tag = new byte[16];
        var plain = JsonSerializer.SerializeToUtf8Bytes(logins.ToDictionary(l => l.Name,
            l => new { token = l.Token, refreshToken = "r", expiresAt = Ms(l.Minutes), subscriptionType = l.Plan }));
        var cipher = new byte[plain.Length];
        using (var gcm = new AesGcm(key, 16)) gcm.Encrypt(nonce, plain, cipher, tag);
        byte[] sealedCache = [.. "v10"u8, .. nonce, .. cipher, .. tag];
        byte[] wrapped = [.. "DPAPI"u8, .. ProtectedData.Protect(key, null, DataProtectionScope.CurrentUser)];
        File.WriteAllText(Path.Combine(_root, "config.json"),
            JsonSerializer.Serialize(new Dictionary<string, string> { ["oauth:tokenCacheV2"] = Convert.ToBase64String(sealedCache) }));
        File.WriteAllText(Path.Combine(_root, "Local State"),
            JsonSerializer.Serialize(new { os_crypt = new { encrypted_key = Convert.ToBase64String(wrapped) } }));
    }

    private sealed class Web(HttpStatusCode status, string body, Exception? error = null) : HttpMessageHandler
    {
        public string? Authorization, Address;
        public int Requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Requests++;
            if (error is not null) throw error;
            Authorization = request.Headers.Authorization?.ToString();
            Address = request.RequestUri?.ToString();
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }
}
