using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class ClaimLineTests
{
    private static readonly Account Home = new() { Provider = Provider.Claude, Name = "work", DataDir = @"X:\a", HomeDir = @"X:\b" };
    private static Chat Talk(DateTimeOffset last) => new(Home, "s-1", @"X:\b\1", "The cart", @"X:\shop", last);
    private static ChatText Text() => new(
    [
        new(StepKind.Prompt, null, "", "Fix it.", new("x", 0, 0)), new(StepKind.Command, null, "Bash", "npm test", new("x", 1, 0)) { Call = "a" },
        new(StepKind.Result, null, "", "", new("x", 2, 0)) { Call = "a", Failed = true }, new(StepKind.Reply, null, "", "All tests pass. I pushed it.", new("x", 3, 0)),
    ], false);

    [Fact]
    public async Task The_chosen_session_is_read_once_after_each_turn()
    {
        SynchronizationContext.SetSynchronizationContext(new OneThread());
        var (reads, last, state) = (0, AppTests.Now, AgentState.Idle);
        var backend = new FakeBackend { Reading = _ => { reads++; return Text(); } };
        backend.Sessions = _ => [new(Home, "s-1", state, AppTests.Now) { Chat = Talk(last) }];
        var model = new AgentsModel(backend, () => [Home], () => AppTests.Now, default);
        async Task Look() { await model.LookAsync(); await model.ClaimsRead; }
        await Look();
        Assert.Equal(["Tests pass: Failed", "Changes are pushed: Not seen in the commands"], model.Claims.Select(c => c.Line));
        // One leads to the command, and the other to what was said.
        Assert.Equal([1, 3], model.Claims.Select(c => (int)c.Place.Offset));
        await Look();
        Assert.Equal(1, reads);
        state = AgentState.Working;
        await Look();
        Assert.False(model.HasClaims);
        (state, last) = (AgentState.Idle, last.AddMinutes(1));
        await Look();
        Assert.Equal((2, true), (reads, model.HasClaims));
        backend.Reading = _ => throw new IOException("Locked");
        last = last.AddMinutes(1);
        await Look();
        Assert.False(model.HasClaims);
        model.Close();
    }
}

public sealed partial class TokensWindowTests
{
    [Fact]
    public void A_button_of_the_conversation_lists_what_it_says_it_did() => OnWindowThread(async () =>
    {
        var chat = new Chat(new() { Provider = Provider.Claude, Name = "work", DataDir = @"X:\a", HomeDir = @"X:\b" }, "s-1", @"X:\b\1", "The cart", @"X:\shop", AppTests.Now);
        var reply = new ChatStep(StepKind.Reply, null, "", "I pushed it.", new("x", 1, 0));
        var model = new ChatModel(new FakeBackend { Reading = _ => new([new(StepKind.Prompt, null, "", "Fix it.", new("x", 0, 0)), reply], false) }, chat, "", null, () => AppTests.Now);
        var window = new ChatWindow(model);
        window.Show();
        var button = (System.Windows.Controls.Button)window.FindName("ClaimsButton");
        await Eventually(() => button.IsVisible);
        var item = Assert.Single(window.MenuOfClaims(button).Items.Cast<System.Windows.Controls.MenuItem>());
        Assert.Equal("Changes are pushed: Not seen in the commands", item.Header);
        item.RaiseEvent(new(System.Windows.Controls.MenuItem.ClickEvent));
        await Eventually(() => model.Selected?.Step.Place == reply.Place);
        window.Close();
    });
}
