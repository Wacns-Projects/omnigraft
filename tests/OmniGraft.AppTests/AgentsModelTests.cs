using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class AgentsModelTests
{
    private static readonly DateTimeOffset Noon = new(2030, 5, 14, 12, 0, 0, default);
    private static readonly Account Home = new() { Provider = Provider.Claude, Name = "work", DataDir = @"C:\a", HomeDir = @"C:\b" };
    private readonly FakeBackend backend = new();
    private readonly AgentsModel model;
    private DateTimeOffset now = Noon;

    public AgentsModelTests() => model = new(backend, () => [Home], () => now, default);

    private static Agent One(string id, AgentState state, int minutes = 5, params string[] steps) => new(Home, id, state, Noon.AddMinutes(-minutes))
        { Folder = @"C:\work\shop", Steps = steps, Process = 7, Started = Noon, Chat = new(Home, id, @"C:\b\" + id, "Chat " + id, @"C:\work\shop", Noon) };

    [Fact]
    public async Task RowsStandUnderTheirStateAndStayTheSameWhenTheyMove()
    {
        backend.Sessions = _ => [One("a", AgentState.Waiting) with { WaitingFor = "permission" }, One("b", AgentState.Working, 90, "one", "two"), One("c", AgentState.Working, 0)];
        Assert.Equal("Looking…", model.Status);
        await model.LookAsync();
        Assert.Equal(["Waiting for you", "Working", ""], model.Rows.Select(r => r.Heading));
        Assert.Equal(["5 min", "1 h 30 min", "just now"], model.Rows.Select(r => r.Time));
        Assert.Equal("1 waits for you, 2 are working.", model.Status);
        Assert.Equal("Claude: work · shop · waiting for: permission", model.Rows[0].Detail);
        Assert.Equal("Chat b, Working, 1 h 30 min, Claude work, shop, two", model.Rows[1].Spoken);

        var (chosen, told) = (model.Rows[1], 0);
        model.Told += () => told++;
        model.Selected = chosen;
        await model.LookAsync();
        Assert.Equal(0, told);
        backend.Sessions = _ => [One("b", AgentState.Waiting), One("a", AgentState.Idle)];
        await model.LookAsync();
        Assert.Equal((1, "1 waits for you, 1 has finished."), (told, model.Status));
        Assert.Same(chosen, model.Rows[0]);
        Assert.Same(chosen, model.Selected);

        backend.Sessions = _ => [One("a", AgentState.Idle)];
        await model.LookAsync();
        Assert.Same(model.Rows[0], model.Selected);
    }

    [Fact]
    public async Task OnlyAProgramThatIsKnownIsStoppedAndOnlyAfterAsking()
    {
        backend.Sessions = _ => [One("a", AgentState.Working), One("b", AgentState.Idle) with { Process = 0 }];
        await model.LookAsync();
        await model.StopAsync();
        Assert.Empty(backend.Stopped);
        var asked = "";
        model.Confirm = text => { asked = text; return true; };
        await model.StopAsync();
        Assert.Contains("“Chat a”", asked);
        Assert.Equal(("a", "It was stopped."), (Assert.Single(backend.Stopped).Id, model.Problem));
        backend.StopResult = StopResult.Around;
        await model.StopAsync();
        Assert.StartsWith("OmniGraft was started from this session", model.Problem);
        backend.Stopped.RemoveAt(1);
        model.Selected = model.Rows[1];
        Assert.False(model.CanStop);
        await model.StopAsync();
        Assert.Single(backend.Stopped);
    }

    [Fact]
    public async Task WithoutSessionsItSaysSo()
    {
        Assert.Equal("", model.EmptyText);
        await model.LookAsync();
        Assert.Contains("No session", model.EmptyText);
        Assert.Equal(("", false, false), (model.Status, model.HasSelected, model.CanOpen));
    }

    [Fact]
    public async Task ALookThatFailsKeepsTheRows()
    {
        backend.Sessions = _ => [One("a", AgentState.Working)];
        await model.LookAsync();
        backend.Sessions = _ => throw new IOException("busy");
        await model.LookAsync();
        Assert.Single(model.Rows);
        Assert.NotEqual("1 is working.", model.Status);
        backend.Sessions = _ => [One("a", AgentState.Working)];
        await model.LookAsync();
        Assert.Equal("1 is working.", model.Status);
    }

    [Fact]
    public async Task AWindowThatIsNotFoundIsTold()
    {
        backend.Sessions = _ => [One("a", AgentState.Working), One("b", AgentState.Working) with { Process = 0, Chat = null }];
        await model.LookAsync();
        await model.GoAsync();
        Assert.Equal("Its window wasn’t found. It may run without one.", model.Problem);
        model.Selected = model.Rows[1];
        Assert.False(model.CanOpen);
        await model.GoAsync();
        Assert.StartsWith("It isn’t known which window", model.Problem);
        backend.ShowingSession = a => a.Id == "b";
        await model.GoAsync();
        Assert.Equal("", model.Problem);
    }

    [Fact]
    public async Task NothingChangesAfterItIsClosed()
    {
        backend.Sessions = _ => { model.Close(); return [One("a", AgentState.Working)]; };
        await model.LookAsync();
        await model.LookAsync();
        Assert.Empty(model.Rows);
    }
}
