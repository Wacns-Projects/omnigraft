using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class OnlinePagesTests : IDisposable
{
    private readonly ScratchFolder _temp = new();
    private readonly AccountStore _store;
    public OnlinePagesTests() => _store = new(_temp.At("store"));
    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Each_account_has_a_folder_of_its_own_and_a_removal_takes_it()
    {
        var work = _store.Add(Provider.Claude, "work");
        var (folder, isNew) = OnlinePages.Prepare(_store, work);
        Assert.True(isNew && Files.IsInside(folder, OwnBrowser.FolderOf(work)) && !OnlinePages.Prepare(_store, work).IsNew);
        var usual = OnlinePages.Prepare(_store, Account.Default(Provider.Claude)).Folder;
        Assert.Equal(Path.Combine(_store.Root, "online", "claude"), usual);
        // Otherwise the browser would try to sign in to Windows with an empty password.
        Assert.All(new[] { folder, usual }, f => Assert.Contains("os_password_blank", File.ReadAllText(Path.Combine(f, "EBWebView", "Local State"))));
        Assert.Throws<GraftException>(() => OnlinePages.Prepare(_store, _store.Add(Provider.Antigravity, "other")));
        Assert.False(OnlinePages.CanHave(work with { LimitsOnly = true }));
    }

    [Theory]
    [InlineData("https://claude.ai/artifacts", "artifacts")]
    [InlineData("https://claude.ai/projects", "projects")]
    [InlineData("https://claude.ai/projects/made-up", "projects")]
    [InlineData("https://claude.ai/artifactsother", null)]
    [InlineData("https://claude.ai/login", null)]
    [InlineData("https://example.com/artifacts", null)]
    public void An_address_tells_its_page(string address, string? page) => Assert.Equal(page, OnlinePages.PageOf(Provider.Claude, new(address)));

    [Theory]
    [InlineData("https://claude.ai/x", true)]
    [InlineData("https://accounts.google.com/o", true)]
    [InlineData("https://www.anthropic.com/", true)]
    [InlineData("http://claude.ai/x", false)]
    [InlineData("https://notclaude.ai/", false)]
    [InlineData("https://claude.ai.example.com/", false)]
    public void Only_windows_of_the_makers_stay_inside(string address, bool stays) => Assert.Equal(stays, OnlinePages.StaysInside(new(address)));

    [Fact]
    public void It_takes_the_way_to_the_internet_that_was_chosen()
    {
        Assert.Equal("", OnlinePages.WayOut(new()));
        Assert.Equal("--no-proxy-server", OnlinePages.WayOut(new() { Proxy = ProxyUse.None }));
        Assert.Equal("--proxy-server=\"http://proxy.example.com:8080\" --proxy-bypass-list=\"a.example;*.b.example\"",
            OnlinePages.WayOut(new() { Proxy = ProxyUse.Own, Address = "proxy.example.com:8080", Except = "a.example, *.b.example" }));
    }
}
