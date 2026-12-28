using System.Text;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>Records in the form that the public source of Kimi Code 2.11.1 and Grok Build 1.0.45 writes. All names and numbers are made up.</summary>
public sealed class KimiGrokTokensTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly Account kimi, grok;
    private readonly TokenLog log;

    public KimiGrokTokensTests()
    {
        Account Made(Provider p) => new() { Provider = p, Name = "work", DataDir = temp.At(p + "-data"), HomeDir = temp.At(p + "-home") };
        (kimi, grok, log) = (Made(Provider.Kimi), Made(Provider.Grok), new(temp.At("store")));
    }

    public void Dispose() => temp.Dispose();

    private static readonly long Noon = new DateTimeOffset(2030, 5, 14, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    private static string Usage(int second, long other, long output, long? read = 0, long written = 0, string model = "kimi-code/k3", string? scope = "turn", string? source = null, string? agent = "main")
    {
        var usage = new Dictionary<string, object> { ["inputOther"] = other, ["output"] = output, ["inputCacheCreation"] = written };
        if (read is { } r) usage["inputCacheRead"] = r;
        if (source is not null) usage["source"] = source;
        var line = new Dictionary<string, object> { ["type"] = "usage.record", ["model"] = model, ["usage"] = usage, ["time"] = Noon + second * 1000L };
        if (scope is not null) line["usageScope"] = scope;
        if (agent is not null) line["agentId"] = agent;
        return JsonSerializer.Serialize(line) + "\n";
    }

    private string Wire(string session, string text, string agent = "main", string? cwd = @"C:\work\shop", string workspace = "ws1")
    {
        if (cwd is not null) temp.File(JsonSerializer.Serialize(new { title = "my secret title", lastPrompt = "my secret words", cwd }), "Kimi-home", "sessions", workspace, session, "state.json");
        return temp.File(text, "Kimi-home", "sessions", workspace, session, "agents", agent, "wire.jsonl");
    }

    private static object Counts(long input, long output, long cached = 0, long written = 0, long reasoning = 0, long calls = 1) => new
    {
        inputTokens = input, outputTokens = output, cachedReadTokens = cached, cacheCreationTokens = written, reasoningTokens = reasoning, totalTokens = input + output, modelCalls = calls, costUsdTicks = 990_000_000_000,
    };

    private static object Turn(int number, params (string Model, object Counts)[] models) => new
    {
        turnNumber = number, endedAt = $"2030-05-14T12:{number:00}:00.123456789+00:00", inputTokens = 77_777, outputTokens = 7_777, modelCalls = 1, turnCount = 1,
        primaryModelId = models[0].Model, modelUsage = models.ToDictionary(m => m.Model, m => m.Counts),
    };

    private string Session(string id, object[] turns, string? kind = null, string cwd = @"C:\work\shop", string? source = null, string folder = "C%3A%5Cwork%5Cshop")
    {
        temp.File(JsonSerializer.Serialize(new { info = new { id, cwd }, session_summary = "my secret title", session_kind = kind, source_workspace_dir = source }), "Grok-home", "sessions", folder, id, "summary.json");
        // The sum of the session stands beside its turns, and must not be added to them.
        return temp.File(JsonSerializer.Serialize(new { sessionId = id, updatedAt = "2030-05-14T13:00:00Z", session = Counts(9_999_999, 9_999), turns }, new JsonSerializerOptions { WriteIndented = true }), "Grok-home", "sessions", folder, id, "usage.json");
    }

    // Kimi.

    [Fact]
    public void Kimi_saves_each_request_and_all_kinds_of_them_count()
    {
        Wire("s1", """{"type":"metadata","protocol_version":"1.4"}""" + "\n" + Usage(1, 100, 5, 2000, 30) + Usage(2, 40, 6, null, scope: null, agent: null)
            // Not a running total: such a request shortened the conversation.
            + Usage(3, 700, 80, scope: "session") + Usage(4, 9, 1, scope: "prediction"));
        var uses = log.Update(kimi).Uses;
        Assert.Equal([(100L, 2000L, 30L, 5L), (40, 0, 0, 6), (700, 0, 0, 80), (9, 0, 0, 1)], uses.Select(u => (u.Input, u.CacheRead, u.CacheWrite, u.Output)));
        Assert.All(uses, u => Assert.Equal(("kimi-code/k3", @"C:\work\shop", "s1", 0L, false), (u.Model, u.Project, u.Session, u.CacheWriteLong, u.Fast)));
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(Noon + 1000), uses[0].At);
    }

    [Fact]
    public void What_Kimi_only_guessed_from_a_text_is_left_out()
    {
        Wire("s1", Usage(1, 100, 5) + Usage(2, 5000, 50, source: "estimated") + Usage(3, 6000, 60, source: "partial"));
        Assert.Equal(105, Assert.Single(log.Update(kimi).Uses).Total);
    }

    [Fact]
    public void Kimis_helpers_belong_to_their_conversation_and_a_fork_repeats_nothing()
    {
        Wire("s1", Usage(1, 100, 5) + Usage(2, 200, 6));
        Wire("s1", Usage(3, 300, 7, agent: "agent-0"), "agent-0");
        // A fork begins with the lines of the other, with their old times, also in another folder.
        Wire("s2", Usage(1, 100, 5) + Usage(2, 200, 6) + Usage(9, 900, 9), cwd: @"D:\other", workspace: "ws2");
        var uses = log.Update(kimi).Uses;
        Assert.Equal([("s1", 105L, @"C:\work\shop"), ("s1", 206L, @"C:\work\shop"), ("s1", 307L, @"C:\work\shop"), ("s2", 909L, @"D:\other")], uses.Select(u => (u.Session, u.Total, u.Project)));
        // The same after a start, when only the saved counts are there.
        Assert.Equal(uses, new TokenLog(temp.At("store")).Saved(kimi).Uses);
    }

    [Fact]
    public void Of_a_growing_Kimi_record_only_the_new_lines_are_read()
    {
        var path = Wire("s1", Usage(1, 100, 5) + Usage(2, 200, 6));
        Assert.Equal(2, log.Update(kimi).Uses.Count);
        // A change before the end is not seen, as nothing is read there again.
        var text = File.ReadAllText(path);
        File.WriteAllText(path, text.Replace("\"inputOther\":100", "\"inputOther\":111") + Usage(3, 300, 7) + Usage(4, 400, 8).TrimEnd('\n')[..40]);
        Assert.Equal([105L, 206L, 307L], log.Update(kimi).Uses.Select(u => u.Total));
        // The half line was not lost.
        File.WriteAllText(path, text + Usage(3, 300, 7) + Usage(4, 400, 8));
        Assert.Equal([105L, 206L, 307L, 408L], log.Update(kimi).Uses.Select(u => u.Total));
        // Repaired by the app, with other lines before the end: all of it is read again.
        File.WriteAllText(path, Usage(7, 70, 7) + Usage(8, 80, 8) + new string(' ', 4000) + "\n");
        Assert.Equal([77L, 88L], log.Update(kimi).Uses.Select(u => u.Total));
    }

    [Fact]
    public void Damaged_lines_and_impossible_numbers_of_Kimi_are_passed_over()
    {
        Wire("s1", "{\"type\":\"usage.record\",\"usage\":{\n" + "\0\0\0\n" + "\"usage.record\"\n" + """{"type":"usage.record","model":7,"usage":"x","time":1}""" + "\n"
            + """{"type":"usage.record","model":"m","usage":{"inputOther":5,"output":1,"inputCacheCreation":0}}""" + "\n"
            + """{"type":"usage.record","model":"m","usage":{"inputOther":5,"output":1,"inputCacheCreation":0},"time":1e300}""" + "\n"
            + """{"type":"message","content":"{\"type\":\"usage.record\",\"usage\":{\"output\":5}}","time":1905000000000}""" + "\n"
            + Usage(1, -5, 7) + Usage(2, 100, 5));
        Assert.Equal([7L, 105L], log.Update(kimi).Uses.Select(u => u.Total));
    }

    [Fact]
    public void An_older_Kimi_names_the_folder_only_in_the_record()
    {
        Wire("s1", """{"type":"config.update","cwd":"C:\\work\\shop","time":1}""" + "\n" + Usage(1, 100, 5), cwd: null);
        Wire("s2", """{"type":"message","cwd":"C:\\wrong"}""" + "\n" + """{"type":"profile.bind","environmentDisclosure":{"cwd":"C:\\work\\site"}}""" + "\n" + Usage(2, 100, 5), cwd: null);
        Wire("s3", Usage(3, 100, 5), cwd: null);
        Assert.Equal([@"C:\work\shop", @"C:\work\site", ""], log.Update(kimi).Uses.Select(u => u.Project));
    }

    [Fact]
    public void A_folder_that_Kimi_names_later_is_that_of_the_earlier_replies_too()
    {
        var path = Wire("s1", Usage(1, 100, 5), cwd: null);
        Assert.Equal("", Assert.Single(log.Update(kimi).Uses).Project);
        Wire("s1", File.ReadAllText(path) + Usage(2, 200, 6));
        Assert.All(log.Update(kimi).Uses, u => Assert.Equal(@"C:\work\shop", u.Project));
    }

    [Fact]
    public void The_folder_is_looked_up_again_while_it_is_unknown_and_nothing_is_counted_again_for_it()
    {
        var wire = Wire("s1", Usage(1, 100, 5), cwd: null);
        var usage = Session("g1", [Turn(1, ("grok-4.6", Counts(1000, 50)))], cwd: "");
        string Project(Account account) => Assert.Single(log.Update(account).Uses).Project;
        Assert.Equal(("", ""), (Project(kimi), Project(grok)));
        // A description without a folder is looked at once, and nothing is written for it after that.
        var state = temp.File("{}", "Kimi-home", "sessions", "ws1", "s1", "state.json");
        Assert.Equal("", Project(kimi));
        var counts = Directory.GetFiles(temp.At("store", "tokens")).ToDictionary(f => f, File.GetLastWriteTimeUtc);
        Assert.Equal(("", ""), (Project(kimi), Project(grok)));
        Assert.All(counts, c => Assert.Equal(c.Value, File.GetLastWriteTimeUtc(c.Key)));

        File.WriteAllText(state, JsonSerializer.Serialize(new { cwd = @"C:\work\shop" }));
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(usage)!, "summary.json"), JsonSerializer.Serialize(new { info = new { id = "g1", cwd = @"C:\work\site" } }));
        foreach (var file in new[] { state, Path.Combine(Path.GetDirectoryName(usage)!, "summary.json") }) File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(1));
        // The records themselves can't be opened now.
        using (new FileStream(wire, FileMode.Open, FileAccess.Read, FileShare.None))
        using (new FileStream(usage, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal((@"C:\work\shop", @"C:\work\site"), (Project(kimi), Project(grok)));
        Assert.Equal(@"C:\work\shop", Assert.Single(log.Saved(kimi).Uses).Project);
    }

    [Fact]
    public void A_description_that_was_in_use_is_read_at_the_next_look()
    {
        Wire("s1", Usage(1, 100, 5));
        using (new FileStream(temp.At("Kimi-home", "sessions", "ws1", "s1", "state.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal("", Assert.Single(log.Update(kimi).Uses).Project);
        Assert.Equal(@"C:\work\shop", Assert.Single(log.Update(kimi).Uses).Project);
    }

    /// Before 0.7.34 a count of the two was written down without looking for anything.
    [Fact]
    public void An_empty_count_of_an_older_OmniGraft_is_none_for_Kimi_and_Grok_and_stays_one_for_the_others()
    {
        var claude = new Account { Provider = Provider.Claude, Name = "work", DataDir = temp.At("Claude-data"), HomeDir = temp.Folder("Claude-home") };
        Wire("s1", Usage(1, 100, 5));
        Session("g1", [Turn(1, ("grok-4.6", Counts(1000, 50)))]);
        foreach (var account in new[] { claude, kimi, grok }) log.Update(account);
        var files = Directory.GetFiles(temp.At("store", "tokens"));
        Assert.Equal(3, files.Length);
        // The form of version 1: the mark, the version, two times, no words and no files.
        foreach (var file in files) File.WriteAllBytes(file, [.. "OGTK"u8, .. BitConverter.GetBytes(1), .. BitConverter.GetBytes(0L), .. BitConverter.GetBytes(DateTime.UtcNow.Ticks), .. BitConverter.GetBytes(0), .. BitConverter.GetBytes(0)]);
        Assert.NotNull(log.Look(claude)!.Counted);
        Assert.All([kimi, grok], a => Assert.Null(log.Look(a)!.Counted));
        Assert.Equal((105L, 1050L), (log.Update(kimi).Uses.Sum(u => u.Total), log.Update(grok).Uses.Sum(u => u.Total)));
        // It wasn't damaged.
        Assert.Equal(files, Directory.GetFiles(temp.At("store", "tokens")));
        Assert.All([kimi, grok], a => Assert.NotNull(log.Look(a)!.Counted));
    }

    [Fact]
    public void Use_without_counts_is_known_to_be_there()
    {
        Assert.Null(log.Update(grok).LastUse);
        var at = new DateTime(2030, 5, 14, 12, 0, 0, DateTimeKind.Utc);
        // Grok before 1.0.14, or one whose only turn was stopped.
        File.SetLastWriteTimeUtc(temp.File("{}", "Grok-home", "sessions", "w", "g1", "updates.jsonl"), at);
        File.SetLastWriteTimeUtc(Wire("s1", "{}\n"), at);
        Assert.Equal((at, at), (log.Update(grok).LastUse?.UtcDateTime, log.Update(kimi).LastUse?.UtcDateTime));
        Assert.Equal((at, at), (log.Look(grok)!.LastUse?.UtcDateTime, log.Look(kimi)!.LastUse?.UtcDateTime));
    }

    // Grok.

    [Fact]
    public void Groks_turns_count_and_not_the_sum_beside_them()
    {
        Session("g1", [Turn(1, ("grok-4.6", Counts(1000, 50, cached: 600, written: 100, reasoning: 40))), Turn(2, ("grok-4.6", Counts(500, 20)), ("grok-4.5", Counts(300, 10)))]);
        var uses = log.Update(grok).Uses;
        // What the cache read and wrote is part of the input, and thinking part of the output.
        Assert.Equal([("grok-4.6", 300L, 600L, 100L, 50L), ("grok-4.5", 300, 0, 0, 10), ("grok-4.6", 500, 0, 0, 20)],
            uses.OrderBy(u => u.At).ThenBy(u => u.Input).Select(u => (u.Model, u.Input, u.CacheRead, u.CacheWrite, u.Output)));
        Assert.All(uses, u => Assert.Equal(("g1", @"C:\work\shop"), (u.Session, u.Project)));
        Assert.Equal(new DateTimeOffset(2030, 5, 14, 12, 1, 0, TimeSpan.Zero), uses[0].At.AddTicks(-(uses[0].At.Ticks % TimeSpan.TicksPerSecond)));
    }

    /// Grok saves only what all requests of a turn used together, and a price can depend on the size of one.
    [Fact]
    public void A_turn_of_Grok_is_shared_out_over_its_requests_and_no_token_is_lost()
    {
        Session("g1", [Turn(1, ("grok-4.6", Counts(300_001, 100, cached: 200_000, calls: 3)))]);
        var uses = log.Update(grok).Uses;
        Assert.Equal((3, 100_001L, 200_000L, 100L), (uses.Count, uses.Sum(u => u.Input), uses.Sum(u => u.CacheRead), uses.Sum(u => u.Output)));
        Assert.All(uses, u => Assert.InRange(u.Prompt, 99_999, 100_002));
        // As one request of 300 thousand it would cost twice as much.
        Assert.Equal((100_001 * 2 + 200_000 * 0.5 + 100 * 6) / 1e6, uses.Sum(u => Prices.Cost(u)!.Value), 9);
    }

    [Fact]
    public void A_wrong_number_of_requests_fills_no_memory()
    {
        Session("g1", [Turn(1, ("grok-4.6", Counts(1000, 50, calls: 900_000_000_000))), Turn(2, ("grok-4.6", Counts(1000, 50, calls: 0)))]);
        var uses = log.Update(grok).Uses;
        Assert.InRange(uses.Count, 2, 20_000);
        Assert.Equal(2100, uses.Sum(u => u.Total));
    }

    [Fact]
    public void A_fork_of_Grok_repeats_nothing_and_its_helpers_are_in_the_turns_of_the_chat()
    {
        object one = Turn(1, ("grok-4.6", Counts(1000, 50, calls: 2))), two = Turn(2, ("grok-4.6", Counts(2000, 60)));
        Session("g1", [one, two]);
        Session("g2", [one, two, Turn(3, ("grok-4.6", Counts(3000, 70)))], "fork", @"D:\copy", folder: "D%3A%5Ccopy");
        foreach (var kind in new[] { "subagent", "subagent_fork", "subagent_resume" }) Session(kind, [Turn(7, ("grok-4.6", Counts(5000 + kind.Length, 80)))], kind);
        var uses = log.Update(grok).Uses;
        Assert.Equal(1050 + 2060 + 3070, uses.Sum(u => u.Total));
        Assert.Equal(3070, uses.Where(u => u.Session == "g2").Sum(u => u.Total));
        Assert.All(uses.Where(u => u.Session == "g1"), u => Assert.Equal(@"C:\work\shop", u.Project));
    }

    [Fact]
    public void A_worktree_of_Grok_belongs_to_its_project()
    {
        Session("g1", [Turn(1, ("grok-4.6", Counts(1000, 50)))], "worktree", @"C:\somewhere\copy-1", @"C:\work\shop");
        Assert.Equal(@"C:\work\shop", Assert.Single(log.Update(grok).Uses).Project);
    }

    /// Without it nobody can tell a helper from a conversation, and a helper would count twice.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{\"info\":")]
    [InlineData("[]")]
    [InlineData("{}")]
    public void Without_the_description_of_a_session_of_Grok_its_old_counts_stay(string? broken)
    {
        var usage = Session("g1", [Turn(1, ("grok-4.6", Counts(1000, 50)))]);
        var summary = Path.Combine(Path.GetDirectoryName(usage)!, "summary.json");
        var good = File.ReadAllText(summary);
        Assert.Equal(1050, log.Update(grok).Uses.Sum(u => u.Total));
        Session("g1", [Turn(1, ("grok-4.6", Counts(1000, 50))), Turn(2, ("grok-4.6", Counts(2000, 60)))]);
        if (broken is null) File.Delete(summary); else File.WriteAllText(summary, broken);
        Assert.Equal(1050, log.Update(grok).Uses.Sum(u => u.Total));
        // Tried again as soon as it can be read, though the counts themselves are as before.
        File.WriteAllText(summary, good);
        Assert.Equal(3110, log.Update(grok).Uses.Sum(u => u.Total));
    }

    /// Grok says so when helpers were still at work, or their use wasn't added.
    [Theory]
    [InlineData("""{"turnNumber":2,"endedAt":"2030-05-14T12:02:00Z","usageIsIncomplete":true,"modelUsage":{"grok-4.6":{"inputTokens":60,"outputTokens":6,"modelCalls":2}}}""", true)]
    [InlineData("""{"turnNumber":2,"endedAt":"2030-05-14T12:02:00Z","modelUsage":{"grok-4.6":{"inputTokens":60,"outputTokens":6,"modelCalls":2,"usageIsIncomplete":true}}}""", true)]
    [InlineData("""{"turnNumber":2,"endedAt":"2030-05-14T12:02:00Z","usageIsIncomplete":false,"modelUsage":{"grok-4.6":{"inputTokens":60,"outputTokens":6,"modelCalls":2}}}""", false)]
    public void A_turn_that_Grok_marks_as_too_low_stays_marked(string turn, bool isLow)
    {
        var usage = Session("g1", []);
        File.WriteAllText(usage, """{"turns":[{"turnNumber":1,"endedAt":"2030-05-14T12:01:00Z","modelUsage":{"grok-4.6":{"inputTokens":50,"outputTokens":5}}},""" + turn + "]}");
        // Also after it was saved and read again.
        foreach (var uses in new[] { log.Update(grok).Uses, new TokenLog(temp.At("store")).Saved(grok).Uses })
        {
            Assert.Equal([false, isLow, isLow], uses.Select(u => u.IsLow));
            Assert.All(uses, u => Assert.False(u.Fast));
            var (all, first) = (TokenSum.Of(uses), TokenSum.Of(uses.Take(1)));
            Assert.Equal((121L, isLow, false), (all.Total, all.IsLow, first.IsLow));
            Assert.Equal((isLow, isLow), ((first + all).IsLow, (all + first).IsLow));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"turns\":[{\"turnNumber\":1,")]
    public void Half_a_file_of_Grok_takes_no_counts_away(string broken)
    {
        var usage = Session("g1", [Turn(1, ("grok-4.6", Counts(1000, 50)))]);
        Assert.Equal(1050, log.Update(grok).Uses.Sum(u => u.Total));
        File.WriteAllText(usage, broken);
        Assert.Equal(1050, log.Update(grok).Uses.Sum(u => u.Total));
    }

    [Fact]
    public void A_form_of_Grok_that_nobody_knows_counts_as_nothing()
    {
        var usage = Session("g1", []);
        foreach (var text in new[] { "[]", "7", """{"session":{"inputTokens":5000,"outputTokens":5}}""", """{"session":{"inputTokens":5000},"turns":{"1":{"inputTokens":5}}}""", """{"turns":[7,null,{"turnNumber":1},{"endedAt":"no date","inputTokens":5}]}""" })
        {
            File.WriteAllText(usage, text);
            Assert.Empty(log.Update(grok).Uses);
        }
        // Without the models one by one, the turn itself names its main one.
        File.WriteAllText(usage, """{"turns":[{"turnNumber":1,"endedAt":"2030-05-14T12:00:00Z","inputTokens":50,"outputTokens":5,"primaryModelId":"grok-4.5"}]}""");
        Assert.Equal(("grok-4.5", 55L), Assert.Single(log.Update(grok).Uses) is var use ? (use.Model, use.Total) : default);
        // Half of a character in a name.
        File.WriteAllText(usage, """{"turns":[{"turnNumber":1,"endedAt":"2030-05-14T12:00:00Z","modelUsage":{"\ud800":{"inputTokens":60,"outputTokens":6}}}]}""");
        Assert.Equal(("", 66L), Assert.Single(log.Update(grok).Uses) is var odd ? (odd.Model, odd.Total) : default);
    }

    // Both.

    [Fact]
    public void Only_their_own_records_are_looked_at_and_never_through_a_link()
    {
        Wire("s1", Usage(1, 100, 5));
        Session("g1", [Turn(1, ("grok-4.6", Counts(1000, 50)))]);
        temp.File(Usage(2, 200, 6), "Kimi-home", "sessions", "ws1", "s1", "tasks", "wire.jsonl");
        temp.File(Usage(3, 200, 6), "Kimi-home", "wire.jsonl");
        temp.File(File.ReadAllText(temp.At("Grok-home", "sessions", "C%3A%5Cwork%5Cshop", "g1", "usage.json")).Replace("12:01", "12:09"), "Grok-home", "sessions", "usage.json");
        temp.File(Usage(5, 5000, 5), "elsewhere", "s9", "agents", "main", "wire.jsonl");
        Files.CreateJunction(temp.At("Kimi-home", "sessions", "ws9"), temp.At("elsewhere"));
        Assert.Equal((105L, 1050L), (log.Update(kimi).Uses.Sum(u => u.Total), log.Update(grok).Uses.Sum(u => u.Total)));
        Assert.True(TokenLog.HasChats(kimi) && TokenLog.HasChats(grok));
        // Its whole folder is another account's.
        var linked = new Account { Provider = Provider.Kimi, Name = "linked", DataDir = temp.At("x"), HomeDir = temp.At("linked-home") };
        Files.CreateJunction(linked.HomeDir!, kimi.HomeDir!);
        Assert.Empty(log.Update(linked).Uses);
    }

    [Fact]
    public void A_record_in_use_is_read_and_one_that_is_held_back_keeps_its_counts()
    {
        var wire = Wire("s1", Usage(1, 100, 5));
        var usage = Session("g1", [Turn(1, ("grok-4.6", Counts(1000, 50)))]);
        using (new FileStream(wire, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        using (new FileStream(usage, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            Assert.Equal((105L, 1050L), (log.Update(kimi).Uses.Sum(u => u.Total), log.Update(grok).Uses.Sum(u => u.Total)));
        File.AppendAllText(wire, Usage(2, 200, 6));
        Session("g1", [Turn(1, ("grok-4.6", Counts(1000, 50))), Turn(2, ("grok-4.6", Counts(2000, 60)))]);
        using (new FileStream(wire, FileMode.Open, FileAccess.Read, FileShare.None))
        using (new FileStream(usage, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal((105L, 1050L), (log.Update(kimi).Uses.Sum(u => u.Total), log.Update(grok).Uses.Sum(u => u.Total)));
        Assert.Equal((311L, 3110L), (log.Update(kimi).Uses.Sum(u => u.Total), log.Update(grok).Uses.Sum(u => u.Total)));
    }

    [Fact]
    public void What_they_deleted_still_counts_and_a_moved_session_counts_once()
    {
        Wire("s1", Usage(1, 100, 5));
        Session("g1", [Turn(1, ("grok-4.6", Counts(1000, 50)))]);
        log.Update(kimi); log.Update(grok);
        Directory.Move(temp.At("Kimi-home", "sessions", "ws1"), temp.At("Kimi-home", "sessions", "ws2"));
        Directory.Move(temp.At("Grok-home", "sessions", "C%3A%5Cwork%5Cshop"), temp.At("Grok-home", "sessions", "moved"));
        Assert.Equal((105L, 1050L), (log.Update(kimi).Uses.Sum(u => u.Total), log.Update(grok).Uses.Sum(u => u.Total)));
        Directory.Delete(temp.At("Kimi-home", "sessions"), true);
        Directory.Delete(temp.At("Grok-home", "sessions"), true);
        Assert.Equal((105L, 1050L), (log.Update(kimi).Uses.Sum(u => u.Total), log.Update(grok).Uses.Sum(u => u.Total)));
        // Neither deletes conversations by itself, so nothing is said to be missing.
        Assert.Equal(DateTimeOffset.MinValue, log.Update(grok).Whole);
    }

    [Fact]
    public void Nothing_that_was_said_or_named_is_kept()
    {
        Wire("s1", """{"type":"message","content":"my secret words"}""" + "\n" + Usage(1, 100, 5).Replace("\"type\"", "\"note\":\"my secret words\",\"type\""));
        Session("g1", [Turn(1, ("grok-4.6", Counts(1000, 50)))]);
        Assert.Equal((1, 1), (log.Update(kimi).Uses.Count, log.Update(grok).Uses.Count));
        var kept = Directory.GetFiles(temp.At("store", "tokens"));
        Assert.Equal(2, kept.Length);
        Assert.All(kept, f => Assert.DoesNotContain("secret", Encoding.UTF8.GetString(File.ReadAllBytes(f))));
    }

    [Theory]
    [InlineData("grok-4.7", 2, 0.5, 2, 6)]
    [InlineData("grok-4.6", 2, 0.5, 2, 6)]
    [InlineData("grok-4.5", 2, 0.3, 2, 6)]
    [InlineData("grok-4.3", 1.25, 0.2, 1.25, 2.5)]
    [InlineData("kimi-k3.2-flash", 0.3, 0.006, 0.3, 1.2)]
    [InlineData("kimi-code/k3.2-flash", 0.3, 0.006, 0.3, 1.2)]
    [InlineData("kimi-k3.1-pro", 2, 0.2, 2, 10)]
    [InlineData("kimi-code/k3.1-pro", 2, 0.2, 2, 10)]
    [InlineData("kimi-code/k3.1-pro-highspeed", 4, 0.2, 4, 20)]
    [InlineData("kimi-code/k3", 3, 0.3, 3, 15)]
    [InlineData("kimi-k3", 3, 0.3, 3, 15)]
    [InlineData("kimi-k2.7-code", 0.95, 0.19, 0.95, 4)]
    public void Their_models_have_the_prices_of_the_makers(string model, double input, double read, double write, double output)
    {
        double Of(long i = 0, long r = 0, long w = 0, long o = 0) => Prices.Cost(new(DateTimeOffset.UnixEpoch, model, "", "", i, r, w, 0, o))!.Value;
        Assert.Equal(new[] { input, read, write, output }.Select(p => Math.Round(p / 10, 9)), new[] { Of(100_000), Of(r: 100_000), Of(w: 100_000), Of(o: 100_000) }.Select(p => Math.Round(p, 9)));
        // From 200 thousand on, xAI doubles the whole request. Kimi has one price.
        var step = model.StartsWith("grok") ? 2 : 1;
        Assert.Equal((199_999 * input + 1000 * output) / 1e6, Of(199_999, o: 1000), 9);
        Assert.Equal((200_000 * input + 1000 * output) * step / 1e6, Of(200_000, o: 1000), 9);
    }

    /// These follow a plan or another model from time to time, or are in no list. A similar name is no reason to guess.
    [Theory]
    [InlineData("kimi-code/k3-256k")]
    [InlineData("kimi-code/kimi-for-coding")]
    [InlineData("kimi-code/kimi-for-coding-highspeed")]
    [InlineData("kimi-for-coding")]
    [InlineData("k3")]
    [InlineData("grok-build")]
    [InlineData("grok-4.6-build")]
    public void A_name_without_a_price_of_its_own_gets_none(string model) => Assert.Null(Prices.For(model));
}
