using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class TokensTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-tokens-" + Guid.NewGuid().ToString("N"));
    private readonly Account claude, codex;
    private readonly TokenLog log;

    public TokensTests()
    {
        Account Made(Provider p) => new() { Provider = p, Name = "work", DataDir = Path.Combine(root, p + "-data"), HomeDir = Path.Combine(root, p + "-home") };
        (claude, codex, log) = (Made(Provider.Claude), Made(Provider.ChatGpt), new(root));
    }

    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }

    private static string Reply(string id, long output, string model = "claude-opus-5-6", string at = "2030-05-14T10:00:00Z", string extra = "", string cwd = "C:\\\\work\\\\shop") =>
        $$$$"""{"type":"assistant","cwd":"{{{{cwd}}}}","timestamp":"{{{{at}}}}","requestId":"r-{{{{id}}}}","message":{"id":"m-{{{{id}}}}","model":"{{{{model}}}}","usage":{"input_tokens":10,"cache_creation_input_tokens":300,"cache_read_input_tokens":2000,"output_tokens":{{{{output}}}},"cache_creation":{"ephemeral_5m_input_tokens":100,"ephemeral_1h_input_tokens":200}{{{{extra}}}}}}}""" + "\n";

    private string Claude(string name, string text, string? folder = null)
    {
        var path = Path.Combine(folder ?? Path.Combine(claude.HomeDir!, "projects", "p"), name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private string CodexFile(string text, string name = "rollout-1.jsonl", string folder = "sessions")
    {
        var path = Path.Combine(codex.HomeDir!, folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static string Meta => """{"timestamp":"2030-05-14T10:00:00Z","type":"session_meta","payload":{"cwd":"C:\\work\\shop"}}""" + "\n";
    private static string Counts(long input, long cached, long output) =>
        $$"""{"input_tokens":{{input}},"cached_input_tokens":{{cached}},"cache_write_input_tokens":0,"output_tokens":{{output}},"reasoning_output_tokens":0,"total_tokens":{{input + output}}}""";
    private static string Total(string total, string last, int minute = 1) =>
        $$$$"""{"timestamp":"2030-05-14T10:{{{{minute:00}}}}:00Z","type":"event_msg","payload":{"type":"token_count","info":{"total_token_usage":{{{{total}}}},"last_token_usage":{{{{last}}}}}}}""" + "\n";
    private static string Record(string id, string counts, string model = "gpt-6-sol") =>
        $$$"""{"timestamp":"2030-05-14T10:01:00Z","type":"token_usage_record","payload":{"response_id":"{{{id}}}","model":"{{{model}}}","usage":{{{counts}}}}}""" + "\n";

    [Fact]
    public void AReplySavedInPartsOrInTwoChatsCountsOnce()
    {
        Claude("a.jsonl", Reply("1", 50) + Reply("1", 50) + Reply("2", 7));
        Claude("b.jsonl", Reply("1", 50) + Reply("3", 1));
        var uses = log.Update(claude).Uses;
        Assert.Equal([1, 7, 50], uses.Select(u => u.Output).Order());
        var first = uses.Single(u => u.Output == 50);
        Assert.Equal((10, 2000, 100, 200, "a", @"C:\work\shop"), (first.Input, first.CacheRead, first.CacheWrite, first.CacheWriteLong, first.Session, first.Project));
    }

    /// Runs the real command for a made-up account. Never without its name, or it would count this PC's own chats.
    private async Task<(int Exit, string Said, string Problem)> Command(params string[] args)
    {
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "omnigraft.exe"), ["tokens", "claude", "work", .. args])
        {
            CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, Environment = { ["OMNIGRAFT_HOME"] = root },
        })!;
        var (said, problem) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
        await process.WaitForExitAsync();
        return (process.ExitCode, await said, await problem);
    }

    [Fact]
    public async Task TheCommandCountsOnlyTheChosenDaysModelsAndProjects()
    {
        static string At(int day, int hour, int minute) => new DateTime(2030, 5, day, hour, minute, 0, DateTimeKind.Local).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
        var work = new AccountStore(root).Add(Provider.Claude, "work");
        var folder = Path.Combine(work.HomeDir!, "projects", "p");
        Claude("a.jsonl", Reply("1", 1, at: At(7, 23, 59)) + Reply("2", 2, at: At(8, 0, 0)) + Reply("3", 4, "Other-Model", At(10, 23, 59)) + Reply("4", 8, at: At(11, 0, 0)), folder);
        Claude("b.jsonl", Reply("5", 16, at: At(9, 12, 0), cwd: "D:\\\\other\\\\my shop"), folder);
        Claude("c.jsonl", Reply("6", 0, at: At(9, 12, 0), extra: ""","iterations":[{"type":"advisor_message","output_tokens":32}]""", cwd: ""), folder);
        async Task<long> Output(params string[] args)
        {
            var (exit, said, problem) = await Command([.. args, "--json"]);
            Assert.True(exit == 0, problem);
            return System.Text.Json.JsonDocument.Parse(said).RootElement.EnumerateArray().Sum(g => g.GetProperty("output").GetInt64());
        }
        Assert.Equal(63, await Output());
        Assert.Equal(54, await Output("--from", "2030-05-08", "--to", "2030-05-10"));
        Assert.Equal(62, await Output("--from", "2030-05-08"));
        Assert.Equal(1, await Output("--to", "2030-05-07"));
        Assert.Equal(4, await Output("--model", "other-model"));
        Assert.Equal(36, await Output("--model", "other-model", "--by-model", "--model", "unknown"));
        Assert.Equal(15, await Output("--project", "SHOP"));
        Assert.Equal(31, await Output("--project", "c:/work/shop/", "--project", "my shop"));
        Assert.Equal(32, await Output("--project", "unknown"));
        Assert.Equal(2, await Output("--model", "claude-opus-5-6", "--project", "shop", "--from", "2030-05-08", "--to", "2030-05-10"));
        Assert.Equal(0, await Output("--project", "hop"));

        Assert.Contains("--by-project", (await Command("--project", "hop")).Said);
        Assert.Equal(2, (await Command("--model", "other-model", "--csv")).Said.TrimEnd().Split('\n').Length);
        foreach (var (args, why) in new (string[], string)[]
        {
            (["--from", "08/05/2030"], "--from needs a date like 2026-12-31, not '08/05/2030'."),
            (["--to"], "--to needs a date"),
            (["--from", "2030-05-08", "--from", "2030-05-09"], "Use --from only once."),
            (["--from", "2030-05-08", "--to", "2030-05-07"], "must not be after"),
            (["--week", "--to", "2030-05-07"], "can't be combined with --week"),
            (["--model", "--json"], "--model needs a model name."),
        })
        {
            var (exit, _, problem) = await Command(args);
            Assert.Equal(2, exit);
            Assert.Contains(why, problem);
        }
    }

    [Fact]
    public void AnAdvisorsTokensAreCountedForItsOwnModel()
    {
        Claude("a.jsonl", Reply("1", 50, extra: ""","iterations":[{"type":"message","output_tokens":50},{"type":"advisor_message","model":"claude-fable-5-2","input_tokens":900,"output_tokens":80}]"""));
        Assert.Equal([("claude-fable-5-2", 80L), ("claude-opus-5-6", 50L)], log.Update(claude).Uses.Select(u => (u.Model, u.Output)).Order());
        Assert.All(log.Saved(claude).Uses, u => Assert.Equal(UseOrigin.Unsaid, u.Origin));
    }

    [Fact]
    public void WhatIsNotAReplyIsLeftOut()
    {
        Claude("a.jsonl", Reply("1", 50, model: "<synthetic>") + "not json \"usage\" \"assistant\"\n" + "\n"
            + """{"type":"user","message":{"content":"\"assistant\" \"usage\""}}""" + "\n" + """{"type":"assistant","message":{"usage":null}}""" + "\n");
        Assert.Empty(log.Update(claude).Uses);
    }

    [Fact]
    public void OnlyWhatWasAddedIsReadAndAHalfWrittenLineWaits()
    {
        var next = Reply("2", 7);
        var path = Claude("a.jsonl", Reply("1", 50) + Reply("3", 1) + next[..40]);
        Assert.Equal(2, log.Update(claude).Uses.Count);
        // Changes the part already read, which must not be looked at again.
        var text = File.ReadAllText(path).Replace("\"output_tokens\":50", "\"output_tokens\":99");
        File.WriteAllText(path, text + next[40..]);
        Assert.Equal([1, 7, 50], new TokenLog(root).Update(claude).Uses.Select(u => u.Output).Order());
        Assert.All(log.Saved(claude).Uses, u => Assert.Equal(@"C:\work\shop", u.Project));
    }

    [Fact]
    public void AChatTheAppDeletedStillCountsUntilTheCountIsForgotten()
    {
        var path = Claude("a.jsonl", Reply("1", 50));
        log.Update(claude);
        File.Delete(path);
        Assert.Single(log.Update(claude).Uses);
        log.Forget(claude);
        Assert.Empty(log.Update(claude).Uses);
        log.Forget(claude);
    }

    private static string From(string? origin, string reply) => origin is null ? reply : reply.Replace("{\"type\":\"assistant\"", $"{{\"type\":\"assistant\",\"entrypoint\":\"{origin}\"");

    [Fact]
    public void EachReplyOfClaudeKeepsWhereItWasMadeAndTheOtherChatsItStandsIn()
    {
        // The app's chat was continued in a terminal, and then copied there.
        var text = From("claude-desktop", Reply("1", 40)) + From("local-agent", Reply("2", 40)) + From("cli", Reply("3", 40)) + From("sdk-cli", Reply("4", 40)) + Reply("5", 40);
        Claude("a.jsonl", text);
        Claude("b.jsonl", From("claude-desktop", Reply("1", 40)) + From("cli", Reply("2", 40)));
        foreach (var count in new[] { log.Update(claude), new TokenLog(root).Saved(claude) })
        {
            var uses = count.Uses.OrderBy(u => u.Also is null).ToList();
            Assert.Equal([UseOrigin.App, UseOrigin.Other, UseOrigin.Other, UseOrigin.Other, UseOrigin.Unsaid], count.Uses.Select(u => u.Origin).OrderBy(o => o));
            Assert.Equal(2, uses.Count(u => u.Also is not null));
            Assert.All(uses.Take(2), u => Assert.Equal(["a", "b"], new[] { u.Session, u.Also }.Order()));
        }
        CodexFile(Meta);
        Assert.All(log.Update(codex).Uses, u => Assert.Equal(UseOrigin.Unread, u.Origin));
    }

    [Fact]
    public void ACountOfBeforeTheOriginWasKeptIsCompletedOnceAndOneOfADeletedChatStays()
    {
        var path = Claude("a.jsonl", From("claude-desktop", Reply("1", 40)));
        log.Update(claude);
        void Forget()
        {
            // The last byte has the marks of the last reply, before what 0.10 puts behind it.
            var bytes = TokenDetailsTests.AsOf09(File.ReadAllBytes(Directory.GetFiles(Path.Combine(root, "tokens")).Single()));
            Assert.Equal((byte)UseOrigin.App << 2, bytes[^1]);
            bytes[^1] = 0;
            File.WriteAllBytes(Directory.GetFiles(Path.Combine(root, "tokens")).Single(), bytes);
        }
        Forget();
        Assert.Equal(UseOrigin.App, Assert.Single(new TokenLog(root).Update(claude).Uses).Origin);
        Forget();
        // Read from its start, though it only grew.
        File.AppendAllText(path, From("cli", Reply("2", 40)));
        Assert.Equal([UseOrigin.App, UseOrigin.Other], new TokenLog(root).Update(claude).Uses.Select(u => u.Origin).Order());
        File.WriteAllText(path, From("claude-desktop", Reply("1", 40)));
        new TokenLog(root).Update(claude);
        Forget();
        File.Delete(path);
        Assert.Equal((UseOrigin.Unread, 40L), Assert.Single(new TokenLog(root).Update(claude).Uses) is var kept ? (kept.Origin, kept.Output) : default);
    }

    [Fact]
    public void SubagentsBelongToTheirChatAndCopiesToTheirProject()
    {
        Claude(@"chat\subagents\agent-1.jsonl", Reply("1", 50, cwd: @"C:\\work\\shop\\.claude\\worktrees\\fix-1\\src"));
        var use = Assert.Single(log.Update(claude).Uses);
        Assert.Equal(("chat", @"C:\work\shop"), (use.Session, use.Project));
    }

    [Fact]
    public void TheClaudeAppsOwnAgentsCountButNotTheirAuditFiles()
    {
        var agents = Path.Combine(claude.DataDir!, "local-agent-mode-sessions", "x", "local_1");
        Claude("a.jsonl", Reply("1", 50), Path.Combine(agents, ".claude", "projects", "p"));
        Claude("audit.jsonl", Reply("9", 50), agents);
        Assert.Single(log.Update(claude).Uses);
    }

    [Fact]
    public void ADamagedCountIsMadeAgain()
    {
        Claude("a.jsonl", Reply("1", 50));
        log.Update(claude);
        var file = Assert.Single(Directory.GetFiles(Path.Combine(root, "tokens")));
        var good = TokenDetailsTests.AsOf09(File.ReadAllBytes(file));
        foreach (var bad in new[] { [], good[..(good.Length / 2)], good[..^1], "OGTK"u8.ToArray(), [.. good[..24], 255, 255, 255, 127, .. good[28..]], [.. good[..28], 255, 255, 255, 255, 15, .. good[33..]], Encoding.UTF8.GetBytes("something else entirely") })
        {
            File.WriteAllBytes(file, bad);
            Assert.Empty(log.Saved(claude).Uses);
            Assert.Single(log.Update(claude).Uses);
        }
    }

    [Fact]
    public void AnIndexInUseIsNotReplaced()
    {
        var path = Claude("a.jsonl", Reply("1", 50));
        log.Update(claude);
        File.Delete(path);
        Claude("b.jsonl", Reply("2", 7));
        var file = Assert.Single(Directory.GetFiles(Path.Combine(root, "tokens")));
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.ThrowsAny<IOException>(() => log.Update(claude));
        Assert.Equal(2, log.Update(claude).Uses.Count);
    }

    [Fact]
    public void AChatTheAppStillHasOpenIsCountedAsItGrows()
    {
        var path = CodexFile(Meta);
        using var open = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        for (var n = 1; n < 4; n++)
        {
            open.Write(Encoding.UTF8.GetBytes(Record($"r{n}", Counts(100, 0, n))));
            open.Flush(false);
            Assert.Equal(n, log.Update(codex).Uses.Count);
        }
    }

    [Fact]
    public void AChatWhoseEndWasTakenBackIsReadAgain()
    {
        Claude("a.jsonl", Reply("1", 5) + Reply("2", 6));
        log.Update(claude);
        Claude("a.jsonl", Reply("1", 5) + Reply("3", 70) + Reply("4", 8));
        Assert.Equal([5, 8, 70], log.Update(claude).Uses.Select(u => u.Output).Order());
    }

    [Fact]
    public void ItSaysFromWhenOnNothingIsMissing()
    {
        var time = new DateTimeOffset(2030, 5, 14, 10, 0, 0, TimeSpan.Zero);
        var later = new TokenLog(root, () => time);
        Claude("a.jsonl", Reply("1", 5));
        Assert.Equal(time.AddDays(-30), later.Update(claude).Whole);
        var first = time;
        time = time.AddDays(20);
        Claude("b.jsonl", Reply("2", 5));
        Assert.Equal(first.AddDays(-30), later.Update(claude).Whole);
        Assert.Equal(first.AddDays(-30), later.Saved(claude).Whole);
        // Chats came and went unseen while nobody counted.
        time = time.AddDays(45);
        Assert.Equal(time.AddDays(-30), later.Update(claude).Whole);
        File.WriteAllText(Path.Combine(claude.HomeDir!, "settings.json"), """{"cleanupPeriodDays":365}""");
        later.Forget(claude);
        Assert.Equal(time.AddDays(-365), later.Update(claude).Whole);
        File.WriteAllText(Path.Combine(claude.HomeDir!, "settings.json"), """{"cleanupPeriodDays":99999}""");
        later.Forget(claude);
        Assert.Equal(DateTimeOffset.MinValue, later.Update(claude).Whole);
        // Counted every day, but not used for longer than chats are kept.
        File.Delete(Path.Combine(claude.HomeDir!, "settings.json"));
        later.Forget(claude);
        first = later.Update(claude).Whole;
        for (var day = 0; day < 40; day++)
        {
            time = time.AddDays(1.1);
            Assert.Equal(first, later.Update(claude).Whole);
        }
        CodexFile(Meta + Record("a", Counts(1, 0, 1)));
        Assert.Equal(DateTimeOffset.MinValue, later.Update(codex).Whole);
    }

    [Fact]
    public void AnAccountLinkedToAnothersChatsDoesNotCountThemToo()
    {
        Claude("a.jsonl", Reply("1", 5));
        var other = claude with { Name = "other", HomeDir = Path.Combine(root, "other") };
        Directory.CreateDirectory(other.HomeDir!);
        using var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(other.HomeDir!, "projects")}\" \"{Path.Combine(claude.HomeDir!, "projects")}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        made.WaitForExit();
        Assert.Empty(log.Update(other).Uses);
        Directory.Delete(Path.Combine(other.HomeDir!, "projects"));
    }

    [Fact]
    public void ARemovedAccountLeavesNoCount()
    {
        var store = new AccountStore(root);
        var account = store.Add(Provider.Claude, "gone");
        Claude("a.jsonl", Reply("1", 5), Path.Combine(account.HomeDir!, "projects", "p"));
        Assert.Single(new TokenLog(root).Update(account).Uses);
        store.Remove(Provider.Claude, "gone", deleteData: false);
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "tokens")));
    }

    private sealed class Then(Action action) : IProgress<double> { public void Report(double value) => action(); }

    [Fact]
    public void AnAccountRemovedWhileItIsCountedDoesNotPassItsCountsOn()
    {
        var store = new AccountStore(root);
        var account = store.Add(Provider.Claude, "gone");
        Claude("a.jsonl", Reply("1", 5), Path.Combine(account.HomeDir!, "projects", "p"));
        new TokenLog(root).Update(account, new Then(() => store.Remove(Provider.Claude, "gone", deleteData: true)));
        Assert.False(Directory.Exists(Path.Combine(root, "tokens")) && Directory.EnumerateFiles(Path.Combine(root, "tokens")).Any());
        Assert.Empty(new TokenLog(root).Update(store.Add(Provider.Claude, "gone")).Uses);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAccountTheCommandRemovesDuringACountLeavesNoneThoughItsFilesStay(bool closing)
    {
        var store = new AccountStore(root);
        var account = store.Add(Provider.Claude, "gone");
        Claude("a.jsonl", Reply("1", 5), Path.Combine(account.HomeDir!, "projects", "p"));
        using var closed = new CancellationTokenSource();
        var log = new TokenLog(root, store: store);
        bool Kept() => Directory.Exists(Path.Combine(root, "tokens")) && Directory.EnumerateFiles(Path.Combine(root, "tokens")).Any();
        void Remove() { new AccountStore(root).Remove(Provider.Claude, "gone", deleteData: false); if (closing) closed.Cancel(); }
        try { log.Update(account, new Then(Remove), closed.Token); }
        catch (OperationCanceledException) { }
        Assert.False(Kept());
        // Nor does a window that doesn't know it yet bring them back.
        log.Update(account);
        Assert.False(Kept());
        Assert.True(Directory.Exists(account.HomeDir));
        account = store.Import(Provider.Claude, "kept", Directory.CreateDirectory(Path.Combine(root, "kept")).FullName);
        Claude("a.jsonl", Reply("1", 5), Path.Combine(account.HomeDir!, "projects", "p"));
        log.Update(account);
        Assert.Single(log.Saved(account).Uses);
    }

    [Fact]
    public async Task WhatIsForgottenDuringACountStaysForgotten()
    {
        Claude("a.jsonl", Reply("1", 5));
        using var forgotten = new ManualResetEventSlim();
        var forgetting = Task.CompletedTask;
        log.Update(claude, new Then(() =>
        {
            forgetting = Task.Run(() => { log.Forget(claude); forgotten.Set(); });
            // It has to wait for the count, which writes its file at the end.
            Assert.False(forgotten.Wait(TimeSpan.FromMilliseconds(200)));
        }));
        await forgetting;
        Assert.Empty(log.Saved(claude).Uses);
    }

    [Fact]
    public async Task ACountThatWaitsForAnotherCanBeCancelledAndTheNextOneRuns()
    {
        Claude("a.jsonl", Reply("1", 5));
        using var closed = new CancellationTokenSource();
        using var reading = new ManualResetEventSlim();
        var second = Task.CompletedTask;
        log.Update(claude, new Then(() =>
        {
            second = Task.Run(() => log.Update(claude, new Then(reading.Set), closed.Token));
            Assert.False(reading.Wait(TimeSpan.FromMilliseconds(200)));
            closed.Cancel();
        }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        Assert.Single(log.Update(claude).Uses);
    }

    [Fact]
    public void ErasingTakesEveryCountAndNothingElseAndNothingIsCountedUntilItIsTurnedOn()
    {
        var chat = Claude("a.jsonl", Reply("1", 5));
        CodexFile(Meta + Record("a", Counts(1, 0, 1)));
        TokenChoices.Change(root, _ => new() { Budget = new(80, "USD") });
        log.Update(claude);
        log.Update(codex);
        var folder = Path.Combine(root, "tokens");
        foreach (var name in new[] { "claude-0.bin", "claude-1.bin.damaged", "claude-2.bin.0.tmp", "notes.txt" }) File.WriteAllText(Path.Combine(folder, name), "x");
        log.EraseAll();
        Assert.Equal("notes.txt", Path.GetFileName(Assert.Single(Directory.GetFiles(folder))));
        Assert.Equal((true, new Money(80, "USD")), (TokenChoices.Load(root).Off, TokenChoices.Load(root).Budget));
        Assert.Contains("\"m-1\"", File.ReadAllText(chat));
        // Another copy of OmniGraft knows it too.
        Assert.Equal(TokenLog.IsOff, Assert.Throws<GraftException>(() => new TokenLog(root).Update(claude)).Message);
        // The page by the name it has in the menu.
        Assert.EndsWith("under Usage and cost.", TokenLog.IsOff);
        Assert.Single(Directory.GetFiles(folder));
        // Nor while the file can't be read, which may say so.
        var choices = Path.Combine(root, "tokens.json");
        File.WriteAllText(choices, "{");
        Assert.Contains(choices, Assert.Throws<GraftException>(() => log.Update(claude)).Message);
        Assert.Contains(choices, Assert.Throws<GraftException>(log.EraseAll).Message);
        File.Delete(choices);
        Assert.Single(log.Update(claude).Uses);
    }

    [Fact]
    public void ACountOfAnotherProgramLeavesNothingAfterErasing()
    {
        Claude("a.jsonl", Reply("1", 5));
        new TokenLog(root).Update(claude, new Then(log.EraseAll));
        Assert.Empty(log.Saved(claude).Uses);
        Assert.False(Directory.Exists(Path.Combine(root, "tokens")) && Directory.EnumerateFiles(Path.Combine(root, "tokens")).Any());
    }

    [Fact]
    public async Task ErasingStopsACountThatRunsInsteadOfWaitingForIt()
    {
        Claude("a.jsonl", Reply("1", 5));
        for (var i = 0; i < 40; i++) Claude($"b{i}.jsonl", Reply($"b{i}", 5));
        var (read, erasing) = (0, Task.CompletedTask);
        var stopped = Assert.Throws<GraftException>(() => log.Update(claude, new Then(() =>
        {
            if (Interlocked.Increment(ref read) > 1) return;
            erasing = Task.Run(log.EraseAll);
            for (var i = 0; !TokenChoices.Load(root).Off; i++) { Assert.True(i < 1000); Thread.Sleep(5); }
            // It is told right after that is saved. Without it, this would go on to the last chat.
            Assert.False(erasing.Wait(TimeSpan.FromMilliseconds(100)));
        })));
        Assert.Equal(TokenLog.IsOff, stopped.Message);
        await erasing;
        Assert.InRange(read, 1, 40);
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "tokens")));
        TokenChoices.Change(root, now => now with { Off = false });
        Assert.Equal(41, log.Update(claude).Uses.Count);
    }

    [Fact]
    public void WhatAnInterruptedErasingLeftIsDeletedButNothingWhileCountingIsOn()
    {
        Claude("a.jsonl", Reply("1", 5));
        log.Update(claude);
        log.FinishErasing();
        Assert.Single(log.Saved(claude).Uses);
        TokenChoices.Change(root, now => now with { Off = true });
        new TokenLog(root).FinishErasing();
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "tokens")));
    }

    [Fact]
    public void WhatCannotBeErasedIsSaidAndCountingIsStillOff()
    {
        Claude("a.jsonl", Reply("1", 5));
        log.Update(claude);
        using (new FileStream(Directory.GetFiles(Path.Combine(root, "tokens"))[0], FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal("Counting is off, but 1 file couldn't be erased. Try again.", Assert.Throws<GraftException>(log.EraseAll).Message);
        Assert.True(TokenChoices.Load(root).Off);
        log.EraseAll();
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "tokens")));
    }

    [Fact]
    public async Task TheCommandSaysThatCountingIsOff()
    {
        new AccountStore(root).Add(Provider.Claude, "work");
        log.EraseAll();
        var (exit, said, problem) = await Command("--json");
        Assert.Equal((1, ""), (exit, said));
        Assert.Contains("Counting is off", problem);
    }

    /// A folder of an old PC, with a chat of each app.
    private (string Claude, string Codex) Old(string id = "9", long output = 9)
    {
        var (one, two) = (Path.Combine(root, "Old PC", ".claude"), Path.Combine(root, "Old PC", ".codex"));
        Claude("old.jsonl", Reply(id, output), Path.Combine(one, "projects", "p"));
        Claude("rollout-9.jsonl", Meta + Record("z", Counts(1, 0, 1)), Path.Combine(two, "sessions", "2030"));
        return (one, two);
    }

    private void Link(string link, string to)
    {
        using var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{to}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        made.WaitForExit();
        Assert.True(Files.IsLink(link));
    }

    private TokenPlace Add(string folder, params Account[] accounts)
    {
        var (provider, real) = TokenPlaces.Look(folder);
        return TokenChoices.Change(root, now => TokenPlaces.With(now, provider, real, accounts)).Places[^1];
    }

    [Fact]
    public void AFolderWithoutAnAccountIsRecognisedNamedAndCountedByItself()
    {
        Claude("a.jsonl", Reply("1", 5));
        var (one, two) = Old();
        Assert.Equal((Provider.Claude, "old-pc"), (Add(one, claude, codex).Provider, TokenChoices.Load(root).Places[0].Name));
        Assert.Equal((Provider.ChatGpt, "old-pc"), (Add(two, claude, codex).Provider, TokenChoices.Load(root).Places[1].Name));
        var places = TokenPlaces.Accounts(TokenChoices.Load(root), [claude, codex]);
        Assert.Equal([9, 1], places.Select(p => Assert.Single(log.Update(p).Uses).Output));
        Assert.Equal(5, Assert.Single(log.Update(claude).Uses).Output);
        Assert.All(places, p => Assert.False(p.IsDefault));

        TokenChoices.Change(root, now => TokenPlaces.Renamed(now, now.Places[0], "attic", [claude]));
        Assert.Equal("attic", TokenChoices.Load(root).Places[0].Name);
        foreach (var bad in new[] { "work", "default", "", "a b" })
            Assert.Throws<GraftException>(() => TokenChoices.Change(root, now => TokenPlaces.Renamed(now, now.Places[0], bad, [claude])));
        TokenChoices.Change(root, now => TokenPlaces.Without(now, now.Places[0]));
        Assert.Equal(Provider.ChatGpt, Assert.Single(TokenChoices.Load(root).Places).Provider);
    }

    [Fact]
    public void AFolderIsNeverCountedTwice()
    {
        Claude("a.jsonl", Reply("1", 5));
        Claude("b.jsonl", Reply("2", 5), Path.Combine(claude.HomeDir!, "backup", "projects", "p"));
        Claude("c.jsonl", Reply("3", 5), Path.Combine(root, "projects", "p"));
        Claude("d.jsonl", Reply("4", 5), Path.Combine(claude.DataDir!, "local-agent-mode-sessions", "x", ".claude", "projects", "p"));
        var (one, _) = Old();
        Add(one, claude);
        var linked = Path.Combine(root, "linked");
        Link(linked, Path.Combine(root, "Old PC"));
        try
        {
            foreach (var twice in new[] { claude.HomeDir!, claude.HomeDir!.ToUpperInvariant() + "\\", Path.Combine(claude.HomeDir!, "backup"), root, Path.Combine(claude.DataDir!, "local-agent-mode-sessions", "x", ".claude"),
                one, Path.Combine(linked, ".claude") })
                Assert.Contains("counted already", Assert.Throws<GraftException>(() => Add(twice, claude)).Message);
            Assert.Single(TokenChoices.Load(root).Places);
            // Nor when an account begins to use it, or the file was changed by hand.
            var user = claude with { Name = "later", HomeDir = Path.Combine(linked, ".claude") };
            Assert.Empty(TokenPlaces.Accounts(TokenChoices.Load(root), [user]));
            TokenChoices.Change(root, now => now with { Places = [.. now.Places, new(Provider.Claude, "again", Path.Combine(linked, ".claude"))] });
            Assert.Equal("old-pc", Assert.Single(TokenPlaces.Accounts(TokenChoices.Load(root), [claude])).Name);
        }
        finally { Directory.Delete(linked); }
        Assert.True(TokenPlaces.SharesCounts(new(Provider.Claude, "x", claude.HomeDir!), [claude]));
        Assert.False(TokenPlaces.SharesCounts(new(Provider.Claude, "x", one), [claude]));
    }

    [Theory]
    [InlineData(@"\\server.example.com\share\.claude")]
    [InlineData(@"\\?\C:\old\.claude")]
    [InlineData("//server.example.com/share/.claude")]
    [InlineData(@"old\.claude")]
    [InlineData("")]
    public void AFolderElsewhereIsRefusedAndAFileThatNamesOneIsNotUsed(string folder)
    {
        Assert.StartsWith("Only folders on this PC", Assert.Throws<GraftException>(() => TokenPlaces.Look(folder)).Message);
        TokenChoices.Change(root, _ => new() { Places = [new(Provider.Claude, "x", folder)] });
        Assert.Throws<GraftException>(() => TokenChoices.Load(root));
    }

    [Fact]
    public void AFolderWithoutChatsIsRefused()
    {
        // Many a folder has one called projects.
        Claude("data.jsonl", "{}", Path.Combine(root, "code", "projects"));
        Claude("log.jsonl", "{}", Path.Combine(root, "code", "sessions"));
        foreach (var none in new[] { Path.Combine(root, "code"), Path.Combine(root, "nowhere") })
            Assert.StartsWith("No chats of Claude Code or Codex", Assert.Throws<GraftException>(() => TokenPlaces.Look(none)).Message);
    }

    [Fact]
    public void AFolderTakenOffTheListDuringItsCountLeavesNone()
    {
        var place = Add(Old().Claude);
        var log = new TokenLog(root, store: new(root));
        Assert.Single(log.Update(place.ToAccount()).Uses);
        Assert.Single(log.Saved(place.ToAccount()).Uses);
        log.Forget(place.ToAccount());
        log.Update(place.ToAccount(), new Then(() => TokenChoices.Change(root, now => TokenPlaces.Without(now, place))));
        Assert.Empty(log.Saved(place.ToAccount()).Uses);
    }

    [Fact]
    public void ChatsAreLookedForWhereTheAppKeepsThem()
    {
        Assert.False(TokenLog.HasChats(claude));
        Claude("a.jsonl", Reply("1", 5));
        CodexFile(Meta);
        Assert.True(TokenLog.HasChats(claude) && TokenLog.HasChats(codex));
        Assert.False(TokenLog.HasChats(claude with { Provider = Provider.Antigravity }));
    }

    [Fact]
    public void AFolderThatCannotBeFoundKeepsItsCounts()
    {
        var place = Add(Old().Claude).ToAccount();
        Assert.Single(log.Update(place).Uses);
        Directory.Move(Path.Combine(root, "Old PC"), Path.Combine(root, "away"));
        Assert.True(TokenPlaces.IsGone(place));
        Assert.False(TokenPlaces.IsGone(claude));
        Assert.Single(log.Update(place).Uses);
        Assert.Single(log.Saved(place).Uses);
    }

    [Fact]
    public async Task TheCommandCountsAFolderByItsName()
    {
        new AccountStore(root).Add(Provider.Claude, "work");
        Claude("rollout.jsonl", Reply("1", 5), Path.Combine(root, "work", "projects", "p"));
        TokenChoices.Change(root, _ => new() { Places = [new(Provider.Claude, "attic", Path.Combine(root, "work"))] });
        async Task<(int, string, string)> Attic()
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "omnigraft.exe"), ["tokens", "claude", "attic"])
            {
                CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, Environment = { ["OMNIGRAFT_HOME"] = root },
            })!;
            var (said, problem) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
            await process.WaitForExitAsync();
            return (process.ExitCode, await said, await problem);
        }
        var (exit, said, problem) = await Attic();
        Assert.True(exit == 0, problem);
        Assert.Contains("Claude (attic, added folder)", said);
        // An account can get the same name later. Neither is left out.
        var same = new AccountStore(root).Add(Provider.Claude, "attic");
        Claude("a.jsonl", Reply("2", 5), Path.Combine(same.HomeDir!, "projects", "p"));
        (exit, said, _) = await Attic();
        Assert.Equal((0, true, true), (exit, said.Contains("Claude (attic, added folder)"), said.Contains("Claude (attic) ")));
        new AccountStore(root).Remove(Provider.Claude, "attic", deleteData: true);
        Directory.Move(Path.Combine(root, "work"), Path.Combine(root, "away"));
        (exit, said, problem) = await Attic();
        Assert.Equal(0, exit);
        Assert.Contains("Claude (attic, added folder)", said);
        Assert.Contains("isn't there now", problem);
    }

    [Fact]
    public void NothingOfAChatButNumbersAndNamesIsKept()
    {
        Claude("a.jsonl", """{"type":"user","message":{"content":"my secret words"}}""" + "\n" + Reply("1", 50, extra: ""","note":"my secret words" """));
        log.Update(claude);
        Assert.DoesNotContain("secret", Encoding.UTF8.GetString(File.ReadAllBytes(Directory.GetFiles(Path.Combine(root, "tokens"))[0])));
    }

    [Fact]
    public void CodexRepeatsItsLastReplySoTheRunningTotalCounts()
    {
        CodexFile(Meta + Total(Counts(1000, 600, 20), Counts(1000, 600, 20)) + Total(Counts(1000, 600, 20), Counts(1000, 600, 20), 2)
            + Total(Counts(3000, 2000, 50), Counts(2000, 1400, 30), 3));
        var uses = log.Update(codex).Uses;
        Assert.Equal([(400L, 600L, 20L), (600L, 1400L, 30L)], uses.Select(u => (u.Input, u.CacheRead, u.Output)));
        Assert.All(uses, u => Assert.Equal(("", @"C:\work\shop"), (u.Model, u.Project)));
    }

    [Fact]
    public void ACodexChatThatContinuesAnotherDoesNotCountThatOneAgain()
    {
        CodexFile(Meta + Total(Counts(9000, 0, 500), Counts(1000, 0, 20)));
        Assert.Equal(1020, Assert.Single(log.Update(codex).Uses).Total);
    }

    [Fact]
    public void ACodexReplySavedByItselfIsNotCountedTwiceAndNamesItsModel()
    {
        CodexFile(Meta + Total(Counts(100, 0, 1), Counts(100, 0, 1))
            // The total leaves the first of these out, and is repeated before it moves on.
            + Record("a", Counts(500, 0, 9)) + Record("b", Counts(1000, 0, 20)) + Total(Counts(100, 0, 1), Counts(100, 0, 1), 2)
            + Total(Counts(1100, 0, 21), Counts(1000, 0, 20), 3));
        Assert.Equal([("", 101L), ("gpt-6-sol", 509L), ("gpt-6-sol", 1020L)], log.Update(codex).Uses.Select(u => (u.Model, u.Total)).Order());
    }

    [Fact]
    public void ACodexGuessAtTheSizeOfAChatIsNotUse()
    {
        CodexFile(Meta + Total(Counts(0, 0, 0).Replace("\"total_tokens\":0", "\"total_tokens\":40208"), Counts(0, 0, 0)));
        Assert.Empty(log.Update(codex).Uses);
    }

    [Fact]
    public void ACodexChatCountsOnceWhenItIsCompressedAndArchived()
    {
        var text = Meta + Total(Counts(1000, 0, 20), Counts(1000, 0, 20));
        var plain = CodexFile(text);
        Assert.Single(log.Update(codex).Uses);
        var packed = Path.Combine(codex.HomeDir!, "archived_sessions", "rollout-1.jsonl.zst");
        Directory.CreateDirectory(Path.GetDirectoryName(packed)!);
        using (var file = File.Create(packed))
        using (var stream = new ZstdSharp.CompressionStream(file)) stream.Write(Encoding.UTF8.GetBytes(text));
        Assert.Single(log.Update(codex).Uses);
        File.Delete(plain);
        Assert.Single(log.Update(codex).Uses);
        log.Forget(codex);
        Assert.Equal(1020, Assert.Single(log.Update(codex).Uses).Total);
        File.WriteAllText(packed, "not compressed at all");
        Assert.Single(log.Update(codex).Uses);
    }

    [Fact]
    public void LongLinesAreReadWhole()
    {
        Claude("a.jsonl", Reply("1", 50, extra: $",\"x\":\"{new string('y', 3 << 20)}\"") + Reply("2", 7));
        Assert.Equal(2, log.Update(claude).Uses.Count);
    }

    private static TokenUse Use(string model, long input = 0, long read = 0, long write = 0, long hour = 0, long output = 0, bool fast = false) =>
        new(DateTimeOffset.UnixEpoch, model, "", "", input, read, write, hour, output, fast);

    [Fact]
    public void CostFollowsThePriceList()
    {
        Assert.Equal(4 + 0.2 + 5 + 8 + 20, Prices.Cost(Use("claude-opus-5-6", 1_000_000, 1_000_000, 1_000_000, 1_000_000, 1_000_000))!.Value, 6);
        Assert.Equal(8 + 40, Prices.Cost(Use("claude-opus-5-6", 1_000_000, output: 1_000_000, fast: true))!.Value, 6);
        Assert.Equal(Prices.Cost(Use("claude-haiku-4-5", 1000)), Prices.Cost(Use("claude-haiku-4-5-20251001", 1000)));
        Assert.Equal(Prices.Cost(Use("claude-opus-4-6", 1000)), Prices.Cost(Use("claude-opus-4-6[1m]", 1000)));
        Assert.Null(Prices.Cost(Use("")));
        Assert.Null(Prices.Cost(Use("claude-opus-9")));
    }

    [Fact]
    public void ALongRequestCostsMoreAsAWhole()
    {
        Assert.Equal(0.01 + 0.0005, Prices.Cost(Use("claude-haiku-5-5", 100_000, output: 1000))!.Value, 9);
        Assert.Equal((1 * 0.5 + 100_000 * 0.05 + 1000 * 2.5) / 1e6, Prices.Cost(Use("claude-haiku-5-5", 1, 100_000, output: 1000))!.Value, 9);
        Assert.Equal((272_001 * 4 + 1000 * 15) / 1e6, Prices.Cost(Use("gpt-6-sol", 272_001, output: 1000))!.Value, 9);
    }

    [Fact]
    public void ASumSaysWhatHasNoPriceAndWhatTheCacheSaved()
    {
        var sum = TokenSum.Of([Use("claude-opus-5-6", read: 1_000_000), Use("unknown", 30, output: 12)]);
        Assert.Equal((1_000_042, 42, 2), (sum.Total, sum.Unpriced, sum.Replies));
        Assert.Equal((0.2, 3.8), (Math.Round(sum.Cost, 6), Math.Round(sum.Saved, 6)));
        Assert.Null(TokenSum.Of([]).Reused);
    }

    [Fact]
    public void ASpreadsheetGetsPlainText()
    {
        var csv = TokenExport.Csv([(claude, Use("claude-opus-5-6", 1_000_000) with { Project = "=cmd()", Session = "a,\"b\"" })]);
        Assert.Contains(",Claude,work,claude-opus-5-6,'=cmd(),\"a,\"\"b\"\"\",1000000,0,0,0,4,no,,,,,\r\n", csv);
        Assert.StartsWith("time,app,account,model,project,chat,input,cache_read,cache_write,output,cost_usd,is_at_least,helper,branch,pull_request,tools,seconds\r\n", csv);
        // The app itself marked it as too low, and another reply has no price.
        Assert.EndsWith(",1000000,0,0,0,4,yes,,,,,\r\n", TokenExport.Csv([(claude, Use("claude-opus-5-6", 1_000_000) with { IsLow = true })]));
        Assert.EndsWith(",1000000,0,0,0,,no,,,,,\r\n", TokenExport.Csv([(claude, Use("unknown", 1_000_000))]));
    }

    private static TokenChoices Own(string model, OwnPrice price, params (string Name, string As)[] same) =>
        new() { Prices = new Dictionary<string, OwnPrice> { [model] = price }, SameAs = same.ToDictionary(s => s.Name, s => s.As) };

    [Fact]
    public void AnOwnPriceComesBeforeTheListAndAModelCanCostTheSameAsAnother()
    {
        var table = new PriceTable(Own("gpt-6-sol", new(1, 2, 3, 4, 5), ("in-house", "claude-opus-5-6"), ("follows", "gpt-6-sol"), ("chain", "in-house"), ("claude-opus-5", "gone")));
        Assert.Equal([1, 2, 3, 4, 5], new[] { Use("gpt-6-sol", 200_000), Use("gpt-6-sol", read: 200_000), Use("gpt-6-sol", write: 200_000), Use("gpt-6-sol", hour: 200_000), Use("gpt-6-sol", output: 200_000) }
            .Select(u => Math.Round(Prices.Cost(u, table)!.Value * 5, 6)));
        // The rules of the list for long prompts and fast mode stay.
        Assert.Equal(272_001 * 2 / 1e6, Prices.Cost(Use("gpt-6-sol", 272_001), table)!.Value, 9);
        Assert.Equal(8, Prices.Cost(Use("IN-HOUSE-20300514", 1_000_000, fast: true), table)!.Value, 6);
        Assert.Equal(0.2, Prices.Cost(Use("follows", 200_000), table)!.Value, 6);
        Assert.Equal(((double?)null, null, null), (Prices.Cost(Use("chain", 1), table), Prices.Cost(Use("claude-opus-5", 1), table), Prices.Cost(Use("other", 1), table)));
        // Nothing of it stays behind.
        Assert.Equal(0.4, Prices.Cost(Use("gpt-6-sol", 200_000))!.Value, 6);
        Assert.Equal(0.4, Prices.Cost(Use("gpt-6-sol", 200_000), new(new()))!.Value, 6);
    }

    [Fact]
    public void OwnPricesAreKeptInAFileThatIsNeverReplacedWhenItCannotBeRead()
    {
        Assert.Equal(0, TokenChoices.Load(root).Changes);
        TokenChoices.Change(root, _ => Own("in-house", new(1.25, 0, 0, 0, 5), ("in-house", "x"), ("b", "gpt-6-sol")));
        var read = TokenChoices.Load(root);
        Assert.Equal((new OwnPrice(1.25, 0, 0, 0, 5), "gpt-6-sol", 2), (read.Prices["in-house"], read.SameAs["b"], read.Changes));

        var file = Path.Combine(root, "tokens.json");
        // Only what was chosen, because it can be put right by hand.
        Assert.DoesNotContain(nameof(TokenChoices.Changes), File.ReadAllText(file));
        File.WriteAllText(file, """{ "Prices": { "Claude-Opus-5-6[1m]": { "Input": 1, "CacheRead": 1, "CacheWrite": 1, "CacheWriteLong": 1, "Output": 1 } } }""");
        Assert.Equal("claude-opus-5-6", Assert.Single(TokenChoices.Load(root).Prices).Key);
        // A change is made to what is in the file now.
        TokenChoices.Change(root, now => now with { SameAs = new Dictionary<string, string> { ["b"] = "gpt-6-sol" } });
        Assert.Equal(("claude-opus-5-6", "b"), (Assert.Single(TokenChoices.Load(root).Prices).Key, Assert.Single(TokenChoices.Load(root).SameAs).Key));
        string Price(string output) => $$"""{ "Prices": { "a": { "Input": 1, "CacheRead": 1, "CacheWrite": 1, "CacheWriteLong": 1{{output}} } } }""";
        foreach (var bad in new[] { "{", "null", """{ "Prices": null }""", """{ "Prices": { "a": null } }""", """{ "SameAs": { "a": null } }""", Price(""), Price(", \"Output\": -1"), Price(", \"Output\": 100000"),
            """{ "Currency": "euro" }""", """{ "Currency": null }""", """{ "Currency": "EUR", "Rate": 0 }""", """{ "Rate": -1 }""",
            """{ "Budget": { "Amount": 0, "Currency": "USD" } }""", """{ "Budget": { "Amount": 5, "Currency": null } }""", """{ "Budget": { "Amount": 5 } }""", """{ "Budget": { "Amount": 1000000000000, "Currency": "USD" } }""" })
        {
            File.WriteAllText(file, bad);
            Assert.Contains(file, Assert.Throws<GraftException>(() => TokenChoices.Load(root)).Message);
            Assert.Throws<GraftException>(() => TokenChoices.Change(root, _ => new()));
            Assert.Equal(bad, File.ReadAllText(file));
        }
    }

    [Fact]
    public void AnotherCurrencyChangesWhatIsShownAndNotTheFigures()
    {
        // A file from before there was a choice.
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "tokens.json"), """{ "Prices": {} }""");
        Assert.Equal(("USD", 5.0), (TokenChoices.Load(root).Currency, TokenChoices.Load(root).Convert(5)));
        Assert.Equal((null, true), (TokenChoices.Load(root).Budget, TokenChoices.Load(root).TellBudget));
        TokenChoices.Change(root, _ => Own("a", new(1, 1, 1, 1, 1)) with { Currency = "SAR", Rate = 3.75, RateSet = new(2030, 5, 14), Budget = new(80.5m, "SAR"), TellBudget = false });
        var read = TokenChoices.Load(root);
        Assert.Equal(("SAR", new DateOnly(2030, 5, 14), 7.5, 1), (read.Currency, read.RateSet, read.Convert(2), read.Changes));
        Assert.Equal((new Money(80.5m, "SAR"), false), (read.Budget, read.TellBudget));
        Assert.Equal(1, TokenSum.Of([Use("a", 1_000_000)], new(read)).Cost, 6);
        Assert.EndsWith(",1000000,0,0,0,1,no,,,,,\r\n", TokenExport.Csv([(claude, Use("a", 1_000_000))], new(read)));
    }

    [Fact]
    public void ASpreadsheetHasTheOwnPrices() =>
        Assert.EndsWith(",1000000,0,0,0,7,no,,,,,\r\n", TokenExport.Csv([(claude, Use("in-house", 1_000_000))], new(Own("in-house", new(7, 0, 0, 0, 0)))));
}
