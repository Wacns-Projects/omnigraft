using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class AccountBinTests
{
    public AccountBinTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private readonly FakeBackend backend = new();
    private static readonly BinnedAccount Gone = new(new() { Provider = Provider.Claude, Name = "old_one", DataDir = @"X:\old\data", HomeDir = @"X:\old\home" }, AppTests.Now.AddDays(-1), false);

    private async Task<MainModel> Loaded()
    {
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        return model;
    }

    [Fact]
    public async Task Files_go_for_good_only_when_that_was_chosen()
    {
        var model = await Loaded();
        var row = model.Rows.First(r => r.Name == "work");
        backend.Removing = _ => throw new BinRefusedException("It is full.");
        Assert.Contains("It is full.", await model.RemoveAsync(row, deleteFiles: true));
        Assert.True(row.IsBinRefused);
        backend.Removing = _ => throw new GraftException("It is open.");
        Assert.Contains("It is open.", await model.RemoveAsync(row, deleteFiles: true));
        Assert.False(row.IsBinRefused);
        backend.Removing = _ => { };
        Assert.Null(await model.RemoveAsync(row, deleteFiles: true));
        Assert.Equal(false, backend.RemovedForGood);
        Assert.Null(await model.RemoveAsync(row, deleteFiles: true, forGood: true));
        Assert.Equal(true, backend.RemovedForGood);
    }

    [Fact]
    public async Task One_in_the_bin_can_be_brought_back_and_says_what_goes_wrong()
    {
        backend.InBin.Add(Gone);
        var storage = (await Loaded()).Storage;
        await storage.LookIntoBinAsync();
        var line = Assert.Single(storage.Binned);
        Assert.Equal("Claude (old__one)", line.Name);
        backend.BringBackProblem = new GraftException("The bin was emptied.");
        Assert.Null(await storage.BringBackAsync(line));
        Assert.Contains("The bin was emptied.", line.Answer);
        Assert.True(line.IsFree);
        backend.BringBackProblem = null;
        Assert.Equal("Claude (old_one)", await storage.BringBackAsync(line));
        Assert.False(storage.HasBinned);
    }
}
