using System.Diagnostics;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// A conversation that was copied to another account is at both, and counts once in a sum over them.
public sealed class TokenCopiesTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    public void Dispose() => Files.DeleteTree(root);

    private static TokenUse Use(ulong id, long output, string project = @"C:\work\shop") => new(DateTimeOffset.UnixEpoch, "claude-opus-5-6", project, "s", 0, 0, 0, 0, output) { Id = id };

    [Fact]
    public void Every_reply_is_kept_once_with_its_fuller_count()
    {
        var once = TokenCopies.Once([("a", Use(1, 10)), ("a", Use(0, 5)), ("b", Use(1, 30, @"D:\else")), ("b", Use(2, 7)), ("b", Use(0, 5)), ("c", Use(2, 6))]);
        Assert.Equal([("a", 30L, @"C:\work\shop"), ("a", 5, @"C:\work\shop"), ("b", 7, @"C:\work\shop"), ("b", 5, @"C:\work\shop")], once.Select(u => (u.From, u.Use.Total, u.Use.Project)));
    }

    /// An account, and an added folder of the same name with one of its two replies and one of its own.
    private AccountStore Made()
    {
        var store = new AccountStore(root);
        var folder = Path.Combine(root, "old pc", "work", ".claude");
        void Write(string home, params string[] ids)
        {
            var file = Path.Combine(Directory.CreateDirectory(Path.Combine(home, "projects", "p")).FullName, "chat.jsonl");
            File.WriteAllLines(file, ids.Select(id => JsonSerializer.Serialize(new
            {
                type = "assistant", cwd = @"C:\work\shop", timestamp = "2030-05-14T09:00:00Z", requestId = "r" + id, sessionId = "chat",
                message = new { id = "m" + id, model = "claude-opus-5-6", usage = new { input_tokens = 100, output_tokens = 0 } },
            })));
        }
        Write(store.Add(Provider.Claude, "work").HomeDir!, "1", "2");
        Write(folder, "2", "3");
        TokenChoices.Change(root, c => c with { Places = [new(Provider.Claude, "work", folder)] });
        return store;
    }

    /// Always with a name, or it would count this PC's own.
    private async Task<string> Run(params string[] more)
    {
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "omnigraft.exe"), ["tokens", "claude", "work", .. more])
        {
            CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, Environment = { ["OMNIGRAFT_HOME"] = root },
        })!;
        var (answer, problem) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
        await process.WaitForExitAsync();
        Assert.Equal("", await problem);
        return await answer;
    }

    [Fact]
    public async Task The_command_adds_a_copied_reply_up_once_and_says_why_the_accounts_are_more()
    {
        Made();
        var table = await Run();
        Assert.Matches(@"(?m)^Total +300 ", table);
        Assert.Contains("The accounts add up to more than the total, because a copied conversation counts at each account that has it, and once in the total.", table);
        foreach (var by in new[] { "--by-model", "--by-project", "--by-day" })
        {
            Assert.Equal(300, Assert.Single(JsonDocument.Parse(await Run(by, "--json")).RootElement.EnumerateArray()).GetProperty("total").GetInt64());
            Assert.DoesNotContain("add up to more", await Run(by));
        }
        // Every reply of each.
        Assert.Equal(1 + 4, (await Run("--csv")).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public async Task An_assistant_is_told_the_same()
    {
        var store = Made();
        var log = new TokenLog(root, store: store);
        foreach (var account in store.Saved().Concat(TokenPlaces.Accounts(TokenChoices.Load(root), store.Saved()))) log.Update(account);
        var tools = new McpAnswers(root, () => new(2030, 5, 14, 12, 0, 0, TimeSpan.Zero), _ => false, _ => Task.FromResult<IReadOnlyList<ServiceFault>?>([]), store.Saved).Tools;
        async Task<JsonElement> Ask(string by)
        {
            var output = new MemoryStream();
            var lines = $$$$"""{"jsonrpc":"2.0","id":0,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"stand-in","version":"1"}}}""" + "\n"
                + $$$$"""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"get_tokens","arguments":{"period":"all","by":"{{{{by}}}}"}}}""";
            await new McpServer(tools, "Only reads.", TimeSpan.FromSeconds(30)).RunAsync(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(lines)), output);
            var last = System.Text.Encoding.UTF8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries)[^1];
            return JsonDocument.Parse(JsonDocument.Parse(last).RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!).RootElement;
        }
        static long[] Groups(JsonElement said) => [.. said.GetProperty("groups").EnumerateArray().Select(g => g.GetProperty("totalTokens").GetInt64())];
        var accounts = await Ask("account");
        Assert.Equal(300, accounts.GetProperty("total").GetProperty("totalTokens").GetInt64());
        Assert.Equal([200, 200], Groups(accounts));
        Assert.StartsWith("The accounts add up to more than the total", accounts.GetProperty("note").GetString());
        foreach (var by in new[] { "model", "app", "day" })
        {
            var said = await Ask(by);
            Assert.Equal([300], Groups(said));
            Assert.False(said.TryGetProperty("note", out _));
        }
    }
}
