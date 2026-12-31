using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

[Collection("Language")]
public sealed class PreferredAccountsTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    private readonly PreferredAccounts preferred;
    private readonly Account work, home;

    public PreferredAccountsTests()
    {
        store = new(temp.At("store"));
        preferred = new(store);
        (work, home) = (store.Add(Provider.Claude, "work"), store.Add(Provider.Claude, "home"));
    }
    public void Dispose() => temp.Dispose();

    [Fact]
    public void ItIsUsedWhereNoFolderDecides()
    {
        var projects = new ProjectFolders(store);
        Assert.Null(preferred.Of(Provider.Claude));
        preferred.Choose(home);
        preferred.Choose(work);
        Assert.True(preferred.Is(work));
        Assert.False(preferred.Is(home));
        Assert.Equal((work, null), projects.For(Provider.Claude, temp.Root));
        Assert.Throws<GraftException>(() => projects.For(Provider.ChatGpt, temp.Root));
        var client = temp.Folder("client");
        projects.Tie(home, client);
        Assert.Equal(home, projects.For(Provider.Claude, client).Account);
        Assert.True(preferred.Clear(Provider.Claude));
        Assert.False(preferred.Clear(Provider.Claude));
        Assert.Null(preferred.Of(Provider.Claude));
        Assert.False(File.Exists(Path.Combine(store.Root, PreferredAccounts.FileName)));
    }

    [Fact]
    public void ItFollowsANewNameAndIsNeverReplacedByAnother()
    {
        preferred.Choose(work);
        store.Rename(Provider.Claude, "work", "job");
        Assert.Equal("job", preferred.Of(Provider.Claude)!.Name);
        store.Remove(Provider.Claude, "job", deleteData: false);
        Assert.Contains("'job'", Assert.Throws<GraftException>(() => preferred.Of(Provider.Claude)).Message);
        temp.File("[{]", "store", PreferredAccounts.FileName);
        Assert.Contains("can’t be read", Assert.Throws<GraftException>(() => preferred.Of(Provider.Claude)).Message);
    }
}
