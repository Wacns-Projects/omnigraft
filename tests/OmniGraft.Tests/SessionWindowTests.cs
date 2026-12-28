using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class SessionWindowTests
{
    private static nint? Find(Agent agent, bool guesses, params int[] codex) => SessionWindow.Find(agent, guesses, id => id < 100 ? id * 10 : null, () => codex);
    private static readonly Agent Codex = new(Account.Default(Provider.ChatGpt), "id", AgentState.Idle, null);

    [Fact]
    public void The_only_window_of_Codex_is_taken_for_a_session_only_when_a_guess_will_do()
    {
        Assert.Equal((nint)50, Find(Codex, true, 5));
        Assert.Null(Find(Codex, false, 5));
        // Its terminal has no window any more, and another session is open.
        Assert.Null(Find(Codex with { Terminal = 100 }, false, 5));
        Assert.Equal((nint)70, Find(Codex with { Terminal = 7 }, false, 5));
        Assert.Equal((nint)30, Find(Codex with { Process = 3 }, false, 5));
        Assert.Null(Find(Codex, true, 5, 6));
    }

    [Theory]
    [InlineData(Provider.Kimi), InlineData(Provider.Grok)]
    public void The_window_of_Codex_is_never_taken_for_a_session_of_another_app(Provider app)
    {
        var agent = new Agent(Account.Default(app), "id", AgentState.Idle, null);
        Assert.Null(Find(agent, true, 5));
        Assert.Equal((nint)70, Find(agent with { Terminal = 7 }, true, 5));
    }
}
