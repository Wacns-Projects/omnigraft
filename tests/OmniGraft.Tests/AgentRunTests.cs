using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// A prompt without a window. No agent runs here: only what it is started with, and how its answer is read.
public sealed class AgentRunTests
{
    [Theory]
    [InlineData(Provider.Claude, """{"type":"result","subtype":"success","is_error":false,"result":"Made-up answer","session_id":"0b8b2a0e-1111-4222-8333-444455556666"}""", false)]
    [InlineData(Provider.Claude, """[{"type":"system","session_id":"x"},{"type":"assistant","message":{}},{"type":"result","is_error":false,"result":"Made-up answer"}]""", false)]
    [InlineData(Provider.Claude, """{"type":"result","subtype":"success","is_error":true,"result":"Made-up answer"}""", true)]
    [InlineData(Provider.Antigravity, """{"conversation_id":"0b8b2a0e-1111-4222-8333-444455556666","status":"SUCCESS","response":"Made-up answer"}""", false)]
    [InlineData(Provider.Antigravity, """{"status":"ERROR","response":"","error":"Made-up answer"}""", true)]
    [InlineData(Provider.ChatGpt, "{\"type\":\"thread.started\",\"thread_id\":\"0b8b2a0e-1111-4222-8333-444455556666\"}\nnot json\n{\"type\":\"item.completed\",\"item\":{\"type\":\"reasoning\",\"text\":\"x\"}}\n{\"type\":\"item.completed\",\"item\":{\"type\":\"agent_message\",\"text\":\"Made-up answer\"}}\n", false)]
    [InlineData(Provider.ChatGpt, "{\"type\":\"turn.failed\",\"error\":{\"message\":\"Made-up answer\"}}", true)]
    [InlineData(Provider.Kimi, "{\"role\":\"assistant\",\"content\":\"Made-up answer\"}\n{\"role\":\"assistant\",\"content\":\"on the way\",\"tool_calls\":[{}]}", false)]
    [InlineData(Provider.Grok, "Made-up answer\n", false)]
    public void The_answer_is_read_from_what_each_app_prints(Provider app, string output, bool failed)
    {
        var (text, _, hasFailed) = AgentRun.Read(app, output);
        Assert.Equal(("Made-up answer", failed), (text, hasFailed));
    }

    [Fact]
    public void Without_leave_nothing_is_started_that_could_change_a_file()
    {
        foreach (var app in Enum.GetValues<Provider>())
        {
            var words = string.Join(' ', AgentRun.Arguments(app, "made-up prompt", mayChange: false));
            Assert.DoesNotContain("accept", words);
            Assert.DoesNotContain("write", words);
            Assert.DoesNotContain("dangerously", string.Join(' ', AgentRun.Arguments(app, "made-up prompt", mayChange: true)));
            // It would be seen in the list of programs.
            Assert.Equal(!AgentRun.ReadsPrompt(app), words.Contains("made-up prompt"));
        }
        // Rules that the person or the folder set would allow more.
        var claude = AgentRun.Arguments(Provider.Claude, "x", mayChange: false);
        Assert.Equal(["--tools", "Read,Glob,Grep", "--strict-mcp-config", "--setting-sources", "user"], claude.SkipWhile(a => a != "--tools"));
        Assert.DoesNotContain("--tools", AgentRun.Arguments(Provider.Claude, "x", mayChange: true));
        Assert.NotNull(AgentRun.WhyNot(Account.Default(Provider.Kimi), "x", mayChange: false));
        Assert.Null(AgentRun.WhyNot(Account.Default(Provider.Kimi), "x", mayChange: true));
        Assert.NotNull(AgentRun.WhyNot(Account.Default(Provider.Claude), " /usage", mayChange: false));
        Assert.NotNull(AgentRun.WhyNot(Account.Default(Provider.Claude), " ", mayChange: false));
    }
}
