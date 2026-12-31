using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// What an assistant can do beyond reading, and that it can do none of it until the person allowed it.
public sealed class McpControlTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    private readonly AccountStore store;
    private readonly List<(string Command, string? Input)> ran = [];
    private (int, string) answers = (0, "");
    private IReadOnlyList<Agent> sessions = [];
    public McpControlTests() { store = new(root); store.Add(Provider.Claude, "work"); store.Add(Provider.Kimi, "moon"); }
    public void Dispose() => Files.DeleteTree(root);

    private void Set(string json) => File.WriteAllText(Path.Combine(root, "settings.json"), json);
    private void Allow() => Set("""{"ControlByPrograms":true,"AcceptedRisks":["Control"]}""");
    private IReadOnlyList<McpTool> Tools => new McpControl(root, store.Saved, _ => sessions, (words, input, _) => { ran.Add((string.Join('|', words), input)); return Task.FromResult(answers); }).Tools;
    private async Task<JsonElement> Do(string tool, string arguments = "{}") =>
        JsonSerializer.Deserialize<JsonElement>(await Tools.Single(t => t.Name == tool).Run(JsonSerializer.Deserialize<JsonElement>(arguments), default));
    private async Task<string> Refused(string tool, string arguments = "{}") => (await Assert.ThrowsAsync<McpProblem>(() => Do(tool, arguments))).Message;
    private const string Work = """{"app":"claude","account":"work"}""";

    [Theory]
    [InlineData("""{"ControlByPrograms":true,"AcceptedRisks":["Control"]}""", true)]
    [InlineData("""{"ControlByPrograms":true}""", false)]
    [InlineData("""{"ControlByPrograms":true,"AcceptedRisks":["Unattended",3]}""", false)]
    [InlineData("""{"AcceptedRisks":["Control"]}""", false)]
    [InlineData("""{"ControlByPrograms":"yes","AcceptedRisks":["Control"]}""", false)]
    [InlineData("damaged", false)]
    public void Only_what_was_turned_on_and_accepted_counts(string json, bool on)
    {
        Set(json);
        Assert.Equal(on, McpControl.IsOn(root));
    }

    [Fact]
    public async Task Turned_off_while_it_runs_nothing_works_any_more()
    {
        Allow();
        Assert.True((await Do("open_account", Work)).GetProperty("done").GetBoolean());
        Set("{}");
        foreach (var tool in new[] { "open_account", "close_account", "prefer_account" }) Assert.Contains("turned this off", await Refused(tool, Work));
        Assert.Contains("turned this off", await Refused("get_sessions"));
        Assert.Equal("open|claude|work", Assert.Single(ran).Command);
    }

    [Fact]
    public async Task Each_does_what_the_command_does_and_says_no_path_when_that_refuses()
    {
        Allow();
        await Do("close_account", Work);
        await Do("prefer_account", """{"app":"kimi","account":"moon"}""");
        Assert.Equal(["close|claude|work", "prefer|kimi|moon"], ran.Select(r => r.Command));
        answers = (1, @"C:\Users\made-up is in use");
        Assert.DoesNotContain("made-up", await Refused("open_account", Work));
        Assert.Contains("no such account", await Refused("open_account", """{"app":"claude","account":"--quit"}"""));
        Assert.Equal("account is missing.", await Refused("open_account", """{"app":"claude"}"""));
        // Only in a terminal.
        Assert.Contains("must be one of", await Refused("open_account", """{"app":"kimi","account":"moon"}"""));
        Assert.True(Tools.Single(t => t.Name == "close_account").Describe()["annotations"]!["destructiveHint"]!.GetValue<bool>());
        Assert.All(Tools.Where(t => t.Name != "get_sessions"), t => Assert.False(t.Describe()["annotations"]!["readOnlyHint"]!.GetValue<bool>()));
    }

    [Fact]
    public async Task An_agent_that_is_asked_only_reads_and_its_answer_comes_back()
    {
        Allow();
        answers = (0, """{"done":true,"text":"Made-up answer","session":"x","seconds":1}""");
        string Ask(string folder, string prompt) => JsonSerializer.Serialize(new { app = "claude", account = "work", folder, prompt });
        var said = await Do("ask_agent", Ask(root, "--edit\nSay hello"));
        Assert.Equal((true, "Made-up answer"), (said.GetProperty("done").GetBoolean(), said.GetProperty("answer").GetString()));
        Assert.Equal(($"ask|claude|work|--folder|{root}|--minutes|10|--json", "--edit\nSay hello"), Assert.Single(ran));
        Assert.Contains("folder", await Refused("ask_agent", Ask("made-up", "Hello")));
        Assert.Contains("command", await Refused("ask_agent", Ask(root, "/login")));
        answers = (1, "");
        Assert.Contains("couldn't be started", await Refused("ask_agent", Ask(root, "Hello")));
        Assert.Equal(2, ran.Count);
    }

    [Fact]
    public async Task Sessions_say_neither_what_they_are_about_nor_where_they_work()
    {
        Allow();
        sessions = [new(store.Saved().Single(a => a.Name == "work"), "secret-id", AgentState.Waiting, DateTimeOffset.Now) { WaitingFor = "secret question", Folder = @"C:\secret" }];
        var said = await Do("get_sessions");
        Assert.DoesNotContain("secret", said.GetRawText());
        var its = Assert.Single(said.GetProperty("sessions").EnumerateArray());
        Assert.Equal(("Claude", "work", "waiting"), (its.GetProperty("app").GetString(), its.GetProperty("name").GetString(), its.GetProperty("state").GetString()));
    }
}
