using System.Text.Json.Nodes;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>The limits that Grok writes into its own log, made up after the shape in its maker's source. Grok isn't started and nothing is asked.</summary>
[Collection(ProcessEnvironment.Name)]
public sealed class GrokLimitsTests : IDisposable
{
    private const string Secret = "made-up-secret", Before = "made-up-secret-of-before", Kims = "made-up-key-of-kim";
    private static readonly DateTimeOffset Now = new(2030, 5, 14, 10, 0, 0, TimeSpan.Zero);
    private readonly ScratchFolder temp = new();
    private readonly Func<InternetChoice> before = Internet.Choice;
    private readonly Account account;
    private DateTimeOffset now = Now;

    public GrokLimitsTests()
    {
        // Whatever is read here comes from the files alone.
        Internet.Choice = () => new() { Offline = true };
        account = new() { Provider = Provider.Grok, Name = "work", DataDir = temp.Folder("home"), HomeDir = temp.Folder("home"), Created = Now.AddDays(-9) };
        SignInAs("you@example.com");
    }

    public void Dispose() { Internet.Choice = before; temp.Dispose(); }

    private void SignInAs(string email, string key = Secret) => temp.File(new JsonObject
    {
        ["https://auth.x.ai/x"] = new JsonObject { ["key"] = key, ["auth_mode"] = "oidc", ["create_time"] = Now.AddHours(-9).ToString("O"), ["user_id"] = "u-1", ["email"] = email, ["refresh_token"] = Secret },
    }.ToJsonString(), "home", "auth.json");

    private static JsonObject Period(string type, double start, double end) => new() { ["type"] = type, ["start"] = Now.AddDays(start).ToString("O"), ["end"] = Now.AddDays(end).ToString("O") };
    private static JsonObject Weekly(JsonNode? used) => new() { ["creditUsagePercent"] = used, ["currentPeriod"] = Period("USAGE_PERIOD_TYPE_WEEKLY", -4, 3), ["onDemandCap"] = new JsonObject { ["val"] = 5000 }, ["prepaidBalance"] = new JsonObject { ["val"] = -1200 }, ["historyLen"] = 0 };
    private static string Line(DateTimeOffset at, JsonObject? config, string? tier = "SuperGrok", string says = "billing: fetched credits config", int pid = 7) =>
        Says(pid, says, new() { ["config"] = config, ["onDemandEnabled"] = null, ["subscriptionTier"] = tier }, at);
    private static string Says(int? pid, string says, JsonObject? about = null, DateTimeOffset? at = null, string from = "shell") => new JsonObject
    {
        ["ts"] = (at ?? Now.AddHours(-8)).ToString("yyyy-MM-ddTHH:mm:ss.fffZ"), ["src"] = from, ["pid"] = pid, ["ver"] = "0.2.5", ["lvl"] = "info", ["msg"] = says, ["ctx"] = about,
    }.ToJsonString();

    // What Grok writes about its sign-in, with the last 12 characters of a key.
    private static string End(string key) => key[^12..];
    private static string Manager(int pid, string inline = "(unset)") => Says(pid, "AuthManager::new", new() { ["GROK_AUTH"] = inline });
    private static string Loaded(int pid, string? key) => Says(pid, "AuthManager::new auth.json load result", new() { ["read"] = "ok", ["found"] = key is not null, ["key_prefix"] = key is null ? null : End(key) });
    private static string Ready(int pid) => Says(pid, "process resource limits", new());
    /// Grok starts and finds this key in auth.json.
    private static string[] Starts(string? key, int pid = 7) => [Manager(pid), Loaded(pid, key), Ready(pid)];
    private static string Written(int pid, string key) => Says(pid, "auth update disk written", new() { ["rt_prefix"] = End(Before), ["key_prefix"] = End(key) });
    private static string Renewed(int pid, string? old, string key) => Says(pid, "auth.refresh.success", new() { ["old_key_prefix"] = old is null ? null : End(old), ["new_key_prefix"] = End(key), ["key_changed"] = true });
    private static string[] Renews(int pid, string? old, string key, params string[] asks) => [Says(pid, "oidc refresh enter"), .. asks.Select(a => Says(pid, a, new())), Written(pid, key), Renewed(pid, old, key)];
    private const string Asks = "oidc refresh attempting idp";

    private void LogAll(params IEnumerable<string> lines) => temp.File(string.Join("\n", lines) + "\n", "home", "logs", "unified.jsonl");
    /// The lines of a Grok that started with the sign-in that is there.
    private void Log(params string[] lines) => LogAll([.. Starts(Secret), .. lines]);

    private ReadGate Gate => new(temp.At("gate"), () => now);
    private Task<UsageReport> Read() => Usage.ReadAsync(account, Gate, []);
    private async Task<string> Nothing()
    {
        var why = (await Assert.ThrowsAsync<NotNotedException>(Read)).Message;
        foreach (var key in new[] { Secret, Before, Kims }) Assert.DoesNotContain(End(key), why);
        // Looking into the log is a reading too, whatever came of it.
        await Assert.ThrowsAsync<TooSoonException>(Read);
        Directory.Delete(temp.At("gate", "checks"), true);
        return why;
    }

    [Fact]
    public async Task The_weekly_limit_is_read_from_the_log_as_of_when_it_was_written_also_offline()
    {
        Log(Line(Now.AddMinutes(-20), Weekly(37.5)));
        var read = await Read();
        Assert.Equal([new("Weekly", 62.5, Now.AddDays(3), TimeSpan.FromDays(7))], read.Limits);
        Assert.Equal((Now.AddMinutes(-20), "SuperGrok"), (read.AsOf, read.Plan));
        // What the amounts of money mean isn't sure enough to show them.
        Assert.Null(read.Spending);
        Assert.Contains("once a minute", (await Assert.ThrowsAsync<TooSoonException>(Read)).Message);
    }

    [Theory]
    [InlineData("USAGE_PERIOD_TYPE_MONTHLY", "Monthly")]
    [InlineData("USAGE_PERIOD_TYPE_OTHER", "Usage")]
    public async Task The_limit_has_the_name_and_length_of_its_period(string type, string name)
    {
        Log(Line(Now, new() { ["creditUsagePercent"] = 100, ["currentPeriod"] = Period(type, -10, 20) }, tier: null));
        var read = await Read();
        Assert.Equal([new(name, 0, Now.AddDays(20), TimeSpan.FromDays(30))], read.Limits);
        Assert.Null(read.Plan);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"12\"")]
    [InlineData("-3")]
    [InlineData("250")]
    public async Task A_share_that_is_missing_or_makes_no_sense_is_never_shown_as_zero(string used)
    {
        // Not the older one either, which may be of the week before.
        Log(Line(Now.AddMinutes(-9), Weekly(20)), Line(Now, Weekly(JsonNode.Parse(used))));
        Assert.Contains("doesn't say how much", await Nothing());
        Log(Line(Now, null));
        Assert.Contains("doesn't say how much", await Nothing());
    }

    [Fact]
    public async Task A_period_that_does_not_say_when_it_ends_is_not_shown()
    {
        Log(Line(Now, new() { ["creditUsagePercent"] = 40 }));
        Assert.Contains("doesn't say how much", await Nothing());
    }

    [Fact]
    public async Task The_newest_whole_line_of_the_right_kind_counts()
    {
        Log("""cut","msg":"billing: fetched credits config"}""", Line(Now.AddHours(-2), Weekly(10)), Line(Now.AddHours(-1), Weekly(30)),
            Line(Now, Weekly(90), says: "somebody wrote billing: fetched credits config"), "[]", "{}", Line(Now, Weekly(99))[..80]);
        // Grok can be writing at this moment.
        using var held = new FileStream(temp.At("home", "logs", "unified.jsonl"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        var read = await Read();
        Assert.Equal((70, Now.AddHours(-1)), (read.Limits.Single().Remaining, read.AsOf));
    }

    // Whose an answer is. The log has no name beside it, so every key that is named from the start of that Grok up to its answer must be of this sign-in.

    private async Task Unclear(params IEnumerable<string> lines)
    {
        LogAll(lines);
        var why = await Nothing();
        Assert.Contains("Close", why);
        Assert.Contains("use Grok once", why);
    }
    private async Task Shows(double left, params IEnumerable<string> lines)
    {
        LogAll(lines);
        Assert.Equal(left, (await Read()).Limits.Single().Remaining);
        now = now.AddMinutes(1);
    }

    [Fact]
    public async Task Somebody_else_who_signs_in_never_gets_the_figures_of_before()
    {
        string[] before = [.. Starts(Secret), Line(Now.AddHours(-2), Weekly(30))];
        await Shows(70, before);
        Assert.NotNull(LastReading.Of(account, Gate));
        SignInAs("kim@example.com", Kims);
        Assert.Null(LastReading.Of(account, Gate));
        await Unclear(before);
        Assert.Null(LastReading.Of(account, Gate));
        // A Grok that was open before goes on with its own key, also after it has looked at the new one for something else.
        string[] later = [.. before, Written(9, Kims), Line(Now.AddMinutes(-9), Weekly(40))];
        await Unclear(later);
        later = [.. later, Manager(7), Loaded(7, Kims), Line(Now.AddMinutes(-8), Weekly(41))];
        await Unclear(later);
        // A new one shows its own, and the old one still changes nothing.
        later = [.. later, .. Starts(Kims, 11), Line(Now.AddMinutes(-7), Weekly(5), pid: 11), Line(Now.AddMinutes(-6), Weekly(42))];
        await Shows(95, later);
    }

    [Fact]
    public async Task A_Grok_whose_start_was_cut_off_the_log_proves_nothing()
    {
        var answer = Line(Now.AddMinutes(-3), Weekly(30));
        await Unclear(answer);
        await Unclear(Loaded(7, Secret), answer);
        // It read the file for something else.
        await Unclear(Line(Now.AddHours(-1), Weekly(20)), Manager(7), Loaded(7, Secret), answer);
        await Unclear(Ready(7), Manager(7), Loaded(7, Secret), answer);
        // Of another Grok, or not from Grok's own part.
        await Unclear([.. Starts(Secret, 8), answer]);
        await Unclear([.. Starts(Secret), Says(null, "billing: fetched credits config", new() { ["config"] = Weekly(30) })]);
        LogAll([.. Starts(Secret), answer.Replace("\"shell\"", "\"grok-pager\"")]);
        Assert.Contains("There are no figures", await Nothing());
    }

    [Fact]
    public async Task Whoever_renews_their_sign_in_keeps_the_figures()
    {
        string[] lines = [.. Starts(Before), Line(Now.AddHours(-2), Weekly(30))];
        await Unclear(lines);
        lines = [.. lines, .. Renews(7, Before, Secret, Asks)];
        await Shows(70, lines);
        await Shows(65, [.. lines, Line(Now.AddMinutes(-2), Weekly(35))]);
        // Twice, and by another window, whose key this one then takes over.
        await Shows(60, [.. Starts(Kims), Line(Now.AddHours(-3), Weekly(40)), .. Starts(Kims, 8), .. Renews(8, Kims, Before, Asks), .. Renews(8, Before, Secret, Asks)]);
        await Shows(55, [.. Starts(Kims), .. Starts(Kims, 8), .. Renews(8, Kims, Secret, Asks), Says(7, "auth: pick_up_sibling_token adopted", new() { ["adopted_key_prefix"] = End(Secret), ["prev_key_prefix"] = End(Kims) }), Line(Now, Weekly(45))]);
    }

    [Fact]
    public async Task A_key_that_was_only_taken_over_is_no_renewal()
    {
        string[] start = [.. Starts(Kims), Line(Now.AddHours(-2), Weekly(30))];
        await Unclear([.. start, .. Renews(7, Kims, Secret, "oidc refresh: sibling refreshed, adopting valid disk AT")]);
        await Unclear([.. start, .. Renews(7, Kims, Secret, Asks, "oidc refresh: disk has valid AT, adopting instead of consuming RT")]);
        await Unclear([.. start, .. Renews(7, Kims, Secret, Asks, "oidc refresh retrying with disk token")]);
        await Unclear([.. start, .. Renews(7, Kims, Secret)]);
        await Unclear([.. start, .. Renews(7, null, Secret, Asks)]);
        // Another Grok with this number had asked, and ended before the answer. This one got its key from a command of the person, which is written down without a question.
        await Unclear([.. start, Says(7, Asks), .. Starts(Kims), Written(7, Secret), Renewed(7, Kims, Secret)]);
        // An old window can renew the key of the new sign-in, which it finds in the file.
        await Unclear([.. start, Written(9, Before), .. Renews(7, Before, Secret, Asks), Line(Now, Weekly(50))]);
    }

    [Fact]
    public async Task A_process_number_that_Windows_uses_again_is_another_Grok()
    {
        string[] before = [.. Starts(Kims), Line(Now.AddHours(-2), Weekly(30))];
        await Shows(80, [.. before, .. Starts(Secret), Line(Now, Weekly(20))]);
        await Unclear([.. Starts(Secret), .. Starts(Kims), Line(Now, Weekly(20))]);
    }

    [Fact]
    public async Task A_key_that_the_log_does_not_name_counts_as_somebody_elses()
    {
        var answer = Line(Now, Weekly(20));
        // Given in a variable.
        await Unclear(Manager(7, "(set)"), Ready(7), answer);
        await Unclear([.. Starts(Secret), Manager(7, "(set)"), answer]);
        await Unclear(Manager(7), Loaded(7, null), Ready(7), answer);
        await Unclear([.. Starts(Secret), Says(7, "auth update skipped disk write (read failed)", new()), answer]);
        await Unclear([.. Starts(Secret), Says(7, "auth update disk write failed", new()), answer]);
        // The file was changed by something that writes nothing down.
        var swapped = Says(7, "auth hot-swapped from disk", new() { ["key_len"] = 40 });
        await Unclear([.. Starts(Secret), swapped, answer]);
        await Shows(80, [.. Starts(null), Written(9, Secret), swapped, answer]);
        await Unclear([.. Starts(null), Written(9, Secret), swapped, swapped, answer]);
    }

    [Theory]
    [InlineData("""{"x":{"key":"made-up-secret","auth_mode":"oidc","email":"you@example.com"}}""", true)]
    [InlineData("""{"x":{"key":"made-up-secret","auth_mode":"another","email":"you@example.com"}}""", false)]
    public async Task A_kind_of_sign_in_that_is_not_known_shows_nothing(string saved, bool isKnown)
    {
        temp.File(saved, "home", "auth.json");
        Log(Line(Now, Weekly(30)));
        if (isKnown) { Assert.Equal(70, (await Read()).Limits.Single().Remaining); return; }
        // Using Grok again would change nothing, so nobody is told to.
        var why = (await Assert.ThrowsAsync<NotNotedException>(Read)).Message;
        Assert.Contains("doesn't know the kind of sign-in", why);
        Assert.DoesNotContain("use Grok", why);
    }

    [Theory]
    [InlineData("oidc")]
    [InlineData("external")]
    [InlineData("api_key")]
    public async Task A_sign_in_that_names_nobody_shows_nothing_and_never_the_figures_of_before(string mode)
    {
        Log(Line(Now, Weekly(30)));
        var watch = new LimitWatch(TimeSpan.FromMinutes(5), a => Usage.ReadAsync(a, Gate, []), a => LastReading.Of(a, Gate), () => now);
        async Task<WatchedLimits> Look() { now = now.AddMinutes(1); return (await watch.LookAsync([account])).Single(); }
        Assert.Equal(70, (await Look()).Reading!.Limits.Single().Remaining);
        // Nothing would tell when somebody else signs in after this one, not even within the minutes until the next look.
        foreach (var key in new[] { Secret, Kims })
        {
            temp.File(new JsonObject { ["x"] = new JsonObject { ["key"] = key, ["auth_mode"] = mode } }.ToJsonString(), "home", "auth.json");
            LogAll([.. Starts(key), Line(now, Weekly(30))]);
            var its = await Look();
            Assert.Null(its.Reading);
            Assert.Contains("doesn't say whose it is", its.Problem);
        }
        Assert.False(Figures.AreOf(account, SignIn.Read(account), Figures.Mark(account, "you@example.com")));
    }

    [Fact]
    public async Task Nothing_is_known_before_Grok_was_used_after_a_reset_or_with_a_wrong_clock()
    {
        Assert.Contains("Use Grok once", await Nothing());
        Log("");
        Assert.Contains("Use Grok once", await Nothing());
        Log(Line(Now.AddMinutes(5), Weekly(30)));
        Assert.Contains("Use Grok once", await Nothing());
        Log(Line(Now.AddDays(-5), new() { ["creditUsagePercent"] = 80, ["currentPeriod"] = Period("USAGE_PERIOD_TYPE_WEEKLY", -8, -1) }));
        Assert.Contains("has reset since", await Nothing());
    }

    [Theory]
    [InlineData("SUBSCRIPTION_TIER_X", null)]
    [InlineData("you@example.com", null)]
    [InlineData(" SuperGrok Heavy ", "SuperGrok Heavy")]
    public async Task Only_a_plan_with_a_name_for_people_is_shown(string tier, string? plan)
    {
        Log(Line(Now, Weekly(1), tier));
        Assert.Equal(plan, (await Read()).Plan);
    }

    [Fact]
    public async Task Old_figures_are_saved_with_their_own_time_and_never_count_as_enough()
    {
        Log(Line(Now.AddHours(-3), Weekly(10)));
        var read = await Read();
        Assert.Equal(Now.AddHours(-3), LastReading.Of(account, Gate)!.Read);
        var its = LastReading.From(read, Now);
        Assert.Equal(Quota.Unknown, QuotaCheck.Of(its, 20, null, TimeSpan.FromMinutes(15), null, Now).Result);
        var check = QuotaCheck.Of(its, 20, null, TimeSpan.FromHours(4), null, Now);
        Assert.Equal(Quota.Enough, check.Result);
        Assert.Contains("Read at ", check.Why);
    }

    [Fact]
    public async Task A_view_shows_old_figures_with_their_time_and_does_not_look_again_at_once()
    {
        Log(Line(Now.AddHours(-3), Weekly(10)));
        var asked = 0;
        var watch = new LimitWatch(TimeSpan.FromMinutes(5), a => { asked++; return Usage.ReadAsync(a, Gate, []); }, a => LastReading.Of(a, Gate), () => now);
        for (var i = 0; i < 3; i++, now = now.AddMinutes(1))
        {
            var its = (await watch.LookAsync([account])).Single();
            Assert.Equal((Now.AddHours(-3), 90, null), (its.Reading!.Read, its.Reading.Limits.Single().Remaining, its.Problem));
        }
        Assert.Equal(1, asked);
    }

    [Fact]
    public async Task A_view_keeps_the_reason_why_there_are_no_figures()
    {
        var watch = new LimitWatch(TimeSpan.FromMinutes(5), a => Usage.ReadAsync(a, Gate, []), a => LastReading.Of(a, Gate), () => now);
        foreach (var byHand in new[] { false, false, true, false })
        {
            Assert.Contains("Use Grok once", (await watch.LookAsync([account], byHand)).Single().Problem);
            now = now.AddSeconds(25);
        }
        Log(Line(now, Weekly(10)));
        now = now.AddMinutes(1);
        Assert.Equal(90, (await watch.LookAsync([account])).Single().Reading!.Limits.Single().Remaining);
    }

    [Fact]
    public void The_command_says_beside_the_table_of_when_the_figures_are()
    {
        Assert.Null(LimitText.AsOf(new([]), Now));
        Assert.Equal($"these figures are from {LimitText.When(Now.AddHours(-3), Now)}, when they were last written down on this PC. They get newer when the app is used.", LimitText.AsOf(new([]) { AsOf = Now.AddHours(-3) }, Now));
    }

    [Fact]
    public void The_limits_of_Kimi_still_cannot_be_read()
    {
        Assert.False(AppParts.HasLimits(Provider.Kimi));
        Assert.True(AppParts.HasLimits(Provider.Grok));
        // Nothing else has come with it.
        Assert.False(AppParts.HasStatusLine(Provider.Grok) || AppParts.HasDesktop(Provider.Grok) || AppParts.HasPage(Provider.Grok));
    }
}
