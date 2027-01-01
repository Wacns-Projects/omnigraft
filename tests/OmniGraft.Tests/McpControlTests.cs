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
        Assert.All(Tools.Where(t => t.Name is not ("get_sessions" or "get_own_agents")), t => Assert.False(t.Describe()["annotations"]!["readOnlyHint"]!.GetValue<bool>()));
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
    public async Task Files_are_changed_only_after_both_warnings_and_what_was_asked_is_noted()
    {
        Allow();
        answers = (0, """{"done":true,"text":"Changed it"}""");
        var ask = JsonSerializer.Serialize(new { app = "claude", account = "work", folder = root, prompt = "Fix it", may_change = "yes" });
        Assert.Contains("doesn't allow", await Refused("ask_agent", ask));
        Assert.Empty(ran);
        Set("""{"ControlByPrograms":true,"ChangesByPrograms":true,"AcceptedRisks":["Control","Change"]}""");
        await Do("ask_agent", ask);
        Assert.Equal($"ask|claude|work|--folder|{root}|--edit|--minutes|10|--json", Assert.Single(ran).Command);
        var noted = Assert.Single(new AskedWorks(root).Load());
        Assert.Equal(("Fix it", true, PlannedEnd.Done, "Changed it"), (noted.Asked, noted.MayChange, noted.Ended, noted.Said));
    }

    [Fact]
    public async Task An_own_agent_is_asked_with_its_role_and_an_assistant_is_not_shown()
    {
        Allow();
        var home = store.Saved().Single(a => a.Name == "work");
        var its = new OwnAgent(Guid.NewGuid(), "Tester", new(Figures.KeyOf(home), home.Created), root, "You only test.") { MayChange = true, Model = "small" };
        new OwnAgents(root).Save([its, its with { Id = Guid.NewGuid(), Name = "Secretary", IsAssistant = true }]);
        var shown = Assert.Single((await Do("get_own_agents")).GetProperty("agents").EnumerateArray());
        Assert.Equal(("Tester", false), (shown.GetProperty("name").GetString(), shown.GetProperty("may_change").GetBoolean()));
        answers = (0, """{"done":true,"text":"Fine"}""");
        await Do("ask_own_agent", """{"agent":"tester","prompt":"Look at it"}""");
        Assert.Equal($"ask|claude|work|--folder|{root}|--model|small|--minutes|10|--json", ran[0].Command);
        Assert.Contains("You only test.", ran[0].Input);
        Assert.EndsWith("Look at it", ran[0].Input);
        Assert.Contains("no such agent", await Refused("ask_own_agent", """{"agent":"Secretary","prompt":"x"}"""));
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
