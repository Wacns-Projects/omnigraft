using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class AwakeTests
{
    private static readonly Account Home = new() { Provider = Provider.Claude, Name = "work", DataDir = @"C:\a", HomeDir = @"C:\b" };
    private readonly FakeBackend backend = new();
    private readonly List<bool> saved = [];
    private readonly Awake awake;
    private DateTimeOffset now = new(2030, 5, 14, 12, 0, 0, default);

    public AwakeTests()
    {
        SynchronizationContext.SetSynchronizationContext(new OneThread());
        awake = new(backend, () => [Home], () => now, saved.Add, default);
    }

    private Agent One(AgentState state, DateTimeOffset? written = null) => new(Home, "a", state, now.AddHours(-9)) { Written = written ?? now };

    private async Task Look(params Agent[] agents)
    {
        // While one look runs, another one isn't begun.
        await awake.Begun;
        backend.Sessions = _ => agents;
        await awake.LookAsync();
    }

    [Fact]
    public async Task ATimeEndsByItself()
    {
        awake.Choice = 2;
        Assert.Equal(1, backend.Awake);
        Assert.StartsWith("The PC stays awake until", awake.Status);
        now = now.AddMinutes(119);
        await awake.LookAsync();
        Assert.Equal((1, 2), (backend.Awake, awake.Choice));
        now = now.AddMinutes(1);
        await awake.LookAsync();
        Assert.Equal((0, Awake.No, ""), (backend.Awake, awake.Choice, awake.Status));
        Assert.DoesNotContain(true, saved);
    }

    [Fact]
    public async Task ItIsAwakeOnlyWhileAnAgentWorks()
    {
        awake.Choice = Awake.WhileWorking;
        await Look(One(AgentState.Working), One(AgentState.Waiting));
        Assert.Equal((1, "The PC stays awake while 1 agent works."), (backend.Awake, awake.Status));
        // A look that fails changes nothing.
        backend.Sessions = _ => throw new IOException();
        await awake.LookAsync();
        Assert.Equal(1, backend.Awake);
        await Look(One(AgentState.Idle), One(AgentState.Waiting), One(AgentState.Unknown));
        Assert.Equal((0, "No agent is working, so the PC can go to sleep."), (backend.Awake, awake.Status));
        // It asks, and may go on meanwhile.
        await Look(One(AgentState.Waiting) with { Otherwise = AgentState.Working });
        Assert.Equal(1, backend.Awake);
        await Look(One(AgentState.Waiting) with { Otherwise = AgentState.Unknown });
        Assert.Equal(0, backend.Awake);
        // One that is stuck.
        await Look(One(AgentState.Working, now - Awake.Silent));
        Assert.Equal(0, backend.Awake);
        await Look(One(AgentState.Working));
        awake.Choice = Awake.No;
        Assert.Equal((0, ""), (backend.Awake, awake.Status));
        Assert.Equal([true, false], saved);
        await awake.LookAsync();
        Assert.Equal(0, backend.Awake);
    }

    [Fact]
    public void WhenWindowsRefusesItIsOffAndSaysWhy()
    {
        backend.AwakeProblem = new System.ComponentModel.Win32Exception(5);
        awake.Choice = 1;
        Assert.Equal(Awake.No, awake.Choice);
        Assert.NotEqual("", awake.Status);
    }

    [Fact]
    public async Task TheChoiceIsThereAgainAfterARestart()
    {
        var model = new MainModel(backend, () => now);
        await model.LoadAsync();
        model.StayAwake();
        Assert.Equal(Awake.No, model.Awake.Choice);
        model.Awake.Choice = Awake.WhileWorking;
        Assert.True(model.Settings.AwakeForAgents);
        model = new(backend, () => now);
        model.StayAwake();
        Assert.Equal(Awake.WhileWorking, model.Awake.Choice);
        // Without conversations nothing reads them, and there is no window to turn it off in.
        model.ShowConversations = false;
        Assert.Equal((Awake.No, false), (model.Awake.Choice, model.Settings.AwakeForAgents));
    }

    [Fact]
    public void WindowsTakesTheRequest() => new PowerRequest("A test").Dispose();
}
