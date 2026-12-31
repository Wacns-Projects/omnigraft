using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ToolAddTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    public ToolAddTests() => store = new(temp.At("own"));
    public void Dispose() => temp.Dispose();
    private ToolShelf Its => new(temp.At("person")) { WhyInUse = _ => null, Recycle = f => File.Move(f, temp.At("bin")) };
    private static string At(Account a, string name) => Path.Combine(TokenRecords.Home(a), name);
    private static JsonObject Servers(string file) => (JsonObject)JsonNode.Parse(File.ReadAllText(file))!["mcpServers"]!;

    [Fact]
    public void A_connected_tool_is_added_from_a_command_an_address_or_the_lines_of_its_maker()
    {
        var (claude, agy, kimi) = (store.Add(Provider.Claude, "c"), store.Add(Provider.Antigravity, "a"), store.Add(Provider.Kimi, "k"));
        Assert.Equal(["files"], Its.AddServers(claude, "npx -y \"@some/files\" C:\\work", "files", "FILES_KEY = a=b\n"));
        var files = Servers(At(claude, ".claude.json"))["files"]!;
        Assert.Equal("""{"command":"npx","args":["-y","@some/files","C:\\work"],"env":{"FILES_KEY":"a=b"},"type":"stdio"}""", files.ToJsonString());
        Its.AddServers(agy, "https://far.test/mcp", "far", "Authorization=Bearer x");
        Assert.Equal("""{"serverUrl":"https://far.test/mcp","headers":{"Authorization":"Bearer x"}}""", Servers(At(agy, @"config\mcp_config.json"))["far"]!.ToJsonString());
        Assert.Equal(["one", "two"], Its.AddServers(kimi, "\"mcpServers\": { \"one\": { \"command\": \"a\" }, \"two\": { \"url\": \"https://b.test\" }, }", "", ""));
        Its.AddServers(claude, "\"C:\\Program Files\\nodejs\\node.exe\" C:\\s.js", "node", "");
        Assert.Equal(@"C:\Program Files\nodejs\node.exe", Servers(At(claude, ".claude.json"))["node"]!["command"]!.GetValue<string>());
        Its.AddServers(claude, """{"mcpServers":{"far":{"serverUrl":"https://far.test/mcp"}}}""", "", "");
        Assert.Equal("""{"url":"https://far.test/mcp","type":"http"}""", Servers(At(claude, ".claude.json"))["far"]!.ToJsonString());
        // All or nothing, and never over another.
        Assert.Throws<GraftException>(() => Its.AddServers(kimi, """{"new":{"command":"a"},"two":{"command":"a"}}""", "", ""));
        Assert.Equal(2, Servers(At(kimi, "mcp.json")).Count);
        foreach (var (text, name, hands) in new[] { ("", "n", ""), ("npx", "", ""), ("npx", "a b", ""), ("ftp://x.test", "n", ""), ("{ nothing", "n", ""), ("{\"a\":1}", "n", ""), ("npx", "n", "secret-without-name") })
            Assert.DoesNotContain("secret", Assert.Throws<GraftException>(() => Its.AddServers(claude, text, name, hands)).Message);
        Assert.False(ToolShelf.CanAdd(store.Add(Provider.ChatGpt, "x"), ToolKind.Server));
    }

    [Fact]
    public void New_skills_commands_and_agents_are_files_that_the_list_finds()
    {
        var (claude, codex, other) = (store.Add(Provider.Claude, "c"), store.Add(Provider.ChatGpt, "x"), store.Add(Provider.Claude, "d"));
        foreach (var kind in new[] { ToolKind.Skill, ToolKind.Command, ToolKind.Agent })
            foreach (var account in new[] { claude, codex })
            {
                var made = Its.Make(account, kind, "tidy-up", "Says: \"tidy\" # up");
                Assert.True(File.Exists(ToolShelf.TextOf(made)));
                Assert.Single(Its.Of(account).Tools, t => t.Kind == kind && t.Name == "tidy-up");
                Assert.Throws<GraftException>(() => Its.Make(account, kind, "tidy-up", "again"));
            }
        Assert.Equal("Says: \"tidy\" # up", Its.Of(codex).Tools.Single(t => t.Kind == ToolKind.Agent).What);
        foreach (var bad in new[] { "", "a b", "..", @"a\b", "con", "A" }) Assert.Throws<GraftException>(() => Its.Make(claude, ToolKind.Skill, bad, "x"));
        File.WriteAllText(At(claude, "CLAUDE.md"), "mine");
        Assert.Equal("mine", File.ReadAllText(Its.Make(claude, ToolKind.Instructions, "", "").Path));

        var command = Its.Of(claude).Tools.Single(t => t.Kind == ToolKind.Command);
        Assert.False(ToolShelf.CanCopy(command, claude, codex));
        Its.Copy(command, claude, other);
        Assert.Throws<GraftException>(() => Its.Copy(command, claude, other));
        Assert.Null(Its.Remove(claude, command));
        Assert.True(File.Exists(temp.At("bin")));
        Assert.Single(Its.Of(other).Tools, t => t.Kind == ToolKind.Command);

        var folder = temp.At("found");
        Directory.CreateDirectory(folder);
        Assert.Throws<GraftException>(() => Its.AddSkill(claude, folder));
        File.WriteAllText(Path.Combine(folder, "SKILL.md"), "---\ndescription: x\n---\n");
        Assert.Equal("found", Its.AddSkill(claude, folder + "\\"));
        Assert.Throws<GraftException>(() => Its.AddSkill(claude, folder));
    }

    private const string Script = """
        while ($null -ne ($l = [Console]::In.ReadLine())) {
          $m = $l | ConvertFrom-Json
          if ($m.method -eq 'initialize') { [Console]::Out.WriteLine('some words'); [Console]::Out.WriteLine('{"jsonrpc":"2.0","method":"notifications/x"}'); [Console]::Out.WriteLine('{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2025-11-25","serverInfo":{"name":"' + $env:ITS_NAME + '"}}}') }
          if ($m.method -eq 'tools/list') { [Console]::Out.WriteLine('{"jsonrpc":"2.0","id":2,"result":{"tools":[{"name":"look"},{"name":"find"}]}}') }
        }
        """;

    [Fact]
    public async Task A_program_is_asked_what_it_offers_and_one_that_ends_or_is_missing_says_so()
    {
        var file = temp.At("its.ps1");
        await File.WriteAllTextAsync(file, Script);
        JsonObject Program(params string[] more) => new() { ["command"] = "powershell", ["args"] = new JsonArray([.. new[] { "-NoProfile", "-ExecutionPolicy", "Bypass" }.Concat(more).Select(a => (JsonNode?)a)]), ["env"] = new JsonObject { ["ITS_NAME"] = "${OMNIGRAFT_NOWHERE:-named}" } };
        var its = await ToolTest.AskAsync(Program("-File", file), default);
        Assert.Equal(("named", "look,find"), (its.Name, string.Join(',', its.Offers)));
        Assert.Contains("ended again", (await Assert.ThrowsAsync<GraftException>(() => ToolTest.AskAsync(Program("-Command", "exit"), default))).Message);
        Assert.Contains("wasn’t found", (await Assert.ThrowsAsync<GraftException>(() => ToolTest.AskAsync(new() { ["command"] = "no-such-program-here" }, default))).Message);
        Assert.Contains("OMNIGRAFT_NOWHERE", (await Assert.ThrowsAsync<GraftException>(() => ToolTest.AskAsync(new() { ["command"] = "${OMNIGRAFT_NOWHERE}" }, default))).Message);
        Assert.Contains("in time", (await Assert.ThrowsAsync<GraftException>(() => ToolTest.AskAsync(Program("-Command", "Start-Sleep 30"), default, patience: TimeSpan.FromSeconds(2)))).Message);
    }

    private sealed class Answers(Func<HttpRequestMessage, string, HttpResponseMessage> give) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken end) => give(request, await request.Content!.ReadAsStringAsync(end));
    }

    [Fact]
    public async Task An_address_is_asked_with_its_keys_and_session()
    {
        using var web = new HttpClient(new Answers((request, text) =>
        {
            Assert.Equal("Bearer x", request.Headers.Authorization?.ToString());
            if (text.Contains("initialize\"", StringComparison.Ordinal))
            {
                var hello = new HttpResponseMessage { Content = new StringContent("""{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2025-06-18","serverInfo":{"name":"far"}}}""", Encoding.UTF8, "application/json") };
                hello.Headers.Add("Mcp-Session-Id", "s1");
                return hello;
            }
            Assert.Equal(("s1", "2025-06-18"), (request.Headers.GetValues("Mcp-Session-Id").Single(), request.Headers.GetValues("MCP-Protocol-Version").Single()));
            return text.Contains("tools/list", StringComparison.Ordinal) ? new() { Content = new StringContent("event: message\ndata: {\"jsonrpc\":\"2.0\",\"id\":2,\"result\":{\"tools\":[{\"name\":\"look\"}]}}\n\n", Encoding.UTF8, "text/event-stream") } : new(HttpStatusCode.Accepted);
        }));
        JsonObject at = new() { ["url"] = "https://far.test/mcp", ["headers"] = new JsonObject { ["Authorization"] = "Bearer x" } };
        var its = await ToolTest.AskAsync(at, default, web);
        Assert.Equal(("far", "look"), (its.Name, Assert.Single(its.Offers)));
        using var closed = new HttpClient(new Answers((_, _) => new(HttpStatusCode.Unauthorized)));
        Assert.Contains("sign-in", (await Assert.ThrowsAsync<GraftException>(() => ToolTest.AskAsync(at, default, closed))).Message);
    }
}
