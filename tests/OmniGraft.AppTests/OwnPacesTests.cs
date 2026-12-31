using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class OwnPacesTests
{
    public OwnPacesTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    [Fact]
    public async Task One_account_is_read_less_often_and_another_only_by_hand()
    {
        var (backend, at) = (new FakeBackend(), AppTests.Now);
        var model = new MainModel(backend, () => at);
        await model.LoadAsync();
        await model.RefreshAsync(true);
        var rows = model.Rows.Where(r => r.HasReadableLimits && !r.Account.Paused).Take(3).ToList();
        var (usual, rare, never) = (rows[0], rows[1], rows[2]);
        model.ChoosePace(rare, 60);
        model.ChoosePace(never, Settings.OnlyByHand);
        Assert.Equal((10, 60, 0), (model.PaceOf(usual), model.PaceOf(rare), model.PaceOf(never)));
        var (first, second, third) = (usual.LastTried, rare.LastTried, never.LastRead);
        at += TimeSpan.FromMinutes(11);
        await model.RefreshDueAsync();
        Assert.NotEqual(first, usual.LastTried);
        Assert.Equal(second, rare.LastTried);
        at += TimeSpan.FromMinutes(50);
        await model.RefreshDueAsync();
        await model.WindowShownAsync();
        Assert.NotEqual(second, rare.LastTried);
        // Nobody asks its service, also not when the window comes up.
        Assert.Equal(third, never.LastRead);
        model.ChoosePace(rare, null);
        Assert.Null(model.OwnPaceOf(rare));
        Assert.Single(model.Settings.OwnPaces);
    }
}
