using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class AccountFolderTests
{
    [Fact]
    public void An_account_has_a_folder_to_show_whoever_made_it()
    {
        var own = new Account { Provider = Provider.Claude, Name = "work", DataDir = @"X:\claude\work\data", HomeDir = @"X:\claude\work\home" };
        Assert.Equal(@"X:\claude\work", AccountFolder.Of(own));
        // What is beside it belongs to another tool.
        Assert.Equal(@"X:\claude\work\data", AccountFolder.Of(own with { Imported = true }));
        foreach (var app in Enum.GetValues<Provider>()) Assert.True(Path.IsPathFullyQualified(AccountFolder.Of(Account.Default(app))));
    }

    [Fact]
    public void The_apps_own_account_shows_the_first_of_its_folders_that_is_there()
    {
        var usual = new Space.Usual([@"X:\packaged", @"X:\plain"], [@"X:\home"]);
        Assert.Equal(@"X:\plain", AccountFolder.Usual(usual, f => f != @"X:\packaged"));
        Assert.Equal(@"X:\home", AccountFolder.Usual(usual, f => f == @"X:\home"));
        // The message then says which one is missing.
        Assert.Equal(@"X:\packaged", AccountFolder.Usual(usual, _ => false));
    }
}
