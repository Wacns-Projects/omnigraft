using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class AgentGuardTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-guard-" + Guid.NewGuid().ToString("N"));
    private readonly AgentGuard guard;
    private readonly string file;
    private DateTimeOffset now = DateTimeOffset.UtcNow;
    private long? free = 100L << 30;
    private int number;

    public AgentGuardTests()
    {
        Directory.CreateDirectory(root);
        guard = new(() => now, _ => free);
        file = Path.Combine(root, "a.jsonl");
    }
    public void Dispose() => Directory.Delete(root, true);

    private static readonly GuardRules Everything = new(true, ["rm -rf"], true, 5);
    private Provider app = Provider.Claude;
    private DateTimeOffset? failed;
    private List<string> Look(GuardRules? rules = null)
    {
        var home = new Account { Provider = app, Name = "work", DataDir = root, HomeDir = root };
        var agent = new Agent(home, "a", AgentState.Working, null) { Chat = new(home, "a", file, "Chat", root, now), Failed = failed };
        return guard.Look([agent], rules ?? Everything, default).Select(w => w.Text).ToList();
    }

    private void Add(string type, object content, object? usage = null) => File.AppendAllText(file, JsonSerializer.Serialize(new
        { type, uuid = $"u{++number}", timestamp = now, cwd = root, isSidechain = false, requestId = $"r{number}", message = new { id = $"m{number}", role = type, model = "claude-opus-4-1", content, usage } }) + "\n");
    private void Ran(string command, bool failed = false)
    {
        Add("assistant", new[] { new { type = "tool_use", id = $"c{number}", name = "Bash", input = new { command } } });
        Add("user", new[] { new { type = "tool_result", tool_use_id = $"c{number - 1}", content = "done", is_error = failed } });
    }

    [Theory]
    [InlineData("cat .env", ".env")]
    [InlineData(@"type C:\work\.env.local", ".env.local")]
    [InlineData("cat ~/.ssh/id_ed25519", "id_ed25519")]
    [InlineData("""openssl -in "server.pem" """, "server.pem")]
    [InlineData("cat ~/.aws/credentials", "credentials")]
    [InlineData("cat /home/me/.claude/.credentials.json", ".credentials.json")]
    [InlineData("git commit -m 'How credentials are kept'", null)]
    [InlineData("cp .env.example x", null)]
    [InlineData("node -e 'process.env.HOME'", null)]
    [InlineData("cat id_rsa.pub", null)]
    [InlineData("grep credentials_test src", null)]
    [InlineData("vi src/auth.jsonc", null)]
    public void FilesWithSecretsAreKnownByName(string command, string? secret) => Assert.Equal(secret is null ? [] : [secret], AgentGuard.SecretsIn(command));

    [Fact]
    public void OnlyWhatIsNewIsLookedAtAndEachIsToldOnce()
    {
        Ran("cat .env && rm -rf old");
        File.SetCreationTimeUtc(file, now.UtcDateTime.AddHours(-1));
        Assert.Empty(Look());
        Ran("cat .env");
        Ran("cat .env");
        Assert.Equal(["named the file .env, which can hold secrets"], Look());
        Ran("RM -RF build; cat .env");
        Assert.Equal(["“rm -rf” is in a command it ran"], Look());
        Assert.Empty(Look());
    }

    [Fact]
    public void ANewConversationIsLookedAtFromItsBeginning()
    {
        guard.Look([], Everything, default);
        now += TimeSpan.FromSeconds(4);
        Ran("cat .env");
        File.SetCreationTimeUtc(file, now.UtcDateTime);
        Assert.Single(Look());
    }

    [Fact]
    public void WhatIsWrittenIntoAFileIsNotLookedAt()
    {
        Add("user", "Go");
        Look();
        Add("assistant", new[] { new { type = "tool_use", id = "x", name = "Write", input = new { file_path = @"C:\work\notes.md", content = "never rm -rf the .env" } } });
        Assert.Empty(Look());
        Add("assistant", new[] { new { type = "tool_use", id = "y", name = "Write", input = new { file_path = @"C:\work\.env", content = "A=1" } } });
        Assert.Single(Look());
    }

    private void Codex(object payload, string type = "response_item") => File.AppendAllText(file, JsonSerializer.Serialize(new { type, timestamp = now, payload }) + "\n");

    [Fact]
    public void AnOlderRecordOfCodexNamesFilesInThePatchAndHowACommandEndedAboveItsOutput()
    {
        app = Provider.ChatGpt;
        Codex(new { id = "a", cwd = root }, "session_meta");
        Assert.Empty(Look());
        Codex(new { type = "custom_tool_call", name = "apply_patch", call_id = "p", input = "*** Begin Patch\n*** Update File: notes.md\n@@\n+never rm -rf id_rsa\n+*** Add File: old.pem\n*** End Patch" });
        Assert.Empty(Look());
        Codex(new { type = "custom_tool_call", name = "apply_patch", call_id = "q", input = "*** Begin Patch\n*** Add File: web/.env\n+A=1\n*** Update File: a.txt\n*** Move to: key.pem\n*** End Patch" });
        Assert.Equal(["named the file .env, which can hold secrets", "named the file key.pem, which can hold secrets"], Look());

        string[] ends = ["Exit code: 1\nWall time: 0.1 seconds\nOutput:\nno", "Wall time: 0.1 seconds\nExit code: 1\nOutput:\nno", "Chunk ID: 1f\nWall time: 0.1 seconds\nProcess exited with code 2\nOutput:\nno"];
        void Ends(string output) => Codex(new { type = "function_call_output", call_id = "c", output });
        for (var i = 0; i < 4; i++) Ends(ends[i % 3]);
        // What the command itself said is no sign of how it ended.
        Ends("Wall time: 0.1 seconds\nExit code: 0\nOutput:\nExit code: 1");
        Ends("Wall time: 0.1 seconds\nOutput:\nExit code: 1");
        for (var i = 0; i < 4; i++) Ends(ends[i % 3]);
        Assert.Empty(Look());
        Ends(ends[1]);
        Assert.Equal(["5 commands in a row failed"], Look());
    }

    [Fact]
    public void What_Grok_spent_is_in_the_file_beside_its_conversation()
    {
        app = Provider.Grok;
        File.WriteAllText(file, "");
        Assert.Empty(Look());
        now += TimeSpan.FromMinutes(10);
        // Dear enough at any price that is known.
        File.WriteAllText(Path.Combine(root, "usage.json"), JsonSerializer.Serialize(new { turns = new[] { new { turnNumber = 1, endedAt = now.AddMinutes(-1), modelUsage = new Dictionary<string, object> { ["grok-4.6"] = new { inputTokens = 90_000_000, outputTokens = 90_000_000, modelCalls = 1 } } } } }));
        Assert.StartsWith("used tokens worth more than $5", Assert.Single(Look()));
        Assert.Empty(Look());
    }

    /// Its conversation doesn't have it.
    [Fact]
    public void A_turn_of_Grok_that_failed_is_told_once()
    {
        app = Provider.Grok;
        File.WriteAllText(file, "");
        // Before anybody looked, which is no news.
        failed = now.AddMinutes(-1);
        Assert.Empty(Look());
        failed = now += TimeSpan.FromMinutes(1);
        Assert.Equal(["stopped with an error"], Look());
        Assert.Empty(Look());
        failed = null;
        Assert.Empty(Look());
        failed = now += TimeSpan.FromMinutes(1);
        Assert.Empty(Look(Everything with { Runaway = false }));
        // Whoever turns it on later isn't told of what was.
        Assert.Empty(Look());
    }

    [Fact]
    public void ManyFailuresInARowAreToldOnce()
    {
        Add("user", "Go");
        Look();
        for (var i = 0; i < 4; i++) Ran("npm test", true);
        Ran("ls");
        for (var i = 0; i < 4; i++) Ran("npm test", true);
        Assert.Empty(Look());
        for (var i = 0; i < 9; i++) Ran("npm test", true);
        Assert.Equal(["5 commands in a row failed"], Look());
    }

    [Fact]
    public void ALineThatIsHalfWrittenIsReadLater()
    {
        Add("user", "Go");
        Look();
        Ran("cat .env");
        var all = File.ReadAllText(file);
        File.WriteAllText(file, all[..^300]);
        Look();
        File.WriteAllText(file, all);
        Look();
        Ran("cat .netrc");
        Assert.Equal(["named the file .netrc, which can hold secrets"], Look());
    }

    [Fact]
    public void WhatItCostsInAnHourIsCounted()
    {
        Add("user", "Go");
        // Older than an hour.
        now -= TimeSpan.FromHours(2);
        Add("assistant", "Done", new { input_tokens = 0, output_tokens = 1_000_000 });
        now += TimeSpan.FromHours(2);
        Assert.Empty(Look());
        var changed = File.GetLastWriteTimeUtc(file);
        Add("assistant", "Done", new { input_tokens = 0, output_tokens = 1_000_000 });
        // As when both are written at almost the same moment.
        File.SetLastWriteTimeUtc(file, changed);
        // Not counted at every look.
        Assert.Empty(Look());
        now += TimeSpan.FromMinutes(6);
        Assert.Equal(["used tokens worth more than $5 within an hour, at API prices"], Look());
        Add("assistant", "Done", new { input_tokens = 0, output_tokens = 1_000_000 });
        now += TimeSpan.FromMinutes(6);
        Assert.Empty(Look());
    }

    [Fact]
    public void AFullDiskIsToldAgainOnlyAfterThereWasRoom()
    {
        Add("user", "Go");
        free = 1L << 30;
        Assert.Equal(["the disk has less than 2 GB left"], Look());
        free = 3L << 30;
        Assert.Empty(Look());
        free = 1L << 30;
        Assert.Empty(Look());
        free = 9L << 30;
        Look();
        free = 1L << 30;
        Assert.Single(Look());
    }

    [Fact]
    public void NothingIsSaidOfWhatIsNotWanted()
    {
        Add("user", "Go");
        var none = new GuardRules(false, [], false, 0);
        Look(none);
        free = 0;
        for (var i = 0; i < 6; i++) Ran("rm -rf .env", true);
        Assert.Empty(Look(none));
    }
}
