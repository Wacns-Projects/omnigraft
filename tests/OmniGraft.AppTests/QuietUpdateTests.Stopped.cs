using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

/// While sessions are being opened.
public sealed partial class QuietUpdateTests
{
    [Fact]
    public async Task It_waits_while_stopped_sessions_are_being_opened()
    {
        SynchronizationContext.SetSynchronizationContext(new OneThread());
        var model = await Start();
        var agents = model.Agents();
        backend.CutOff.Add(StoppedModelTests.One(1));
        await agents.Stopped.LookAsync();
        agents.Stopped.ChooseAll();
        using var opens = new ManualResetEventSlim();
        backend.Continuing = _ => { opens.Wait(); return ""; };
        var opening = agents.Stopped.ContinueAsync();
        await Pass(model, 10);
        Assert.Equal(0, ends);
        opens.Set();
        await opening;
        await Pass(model, 10);
        Assert.Equal(1, ends);
        GC.KeepAlive(agents);
    }
}
