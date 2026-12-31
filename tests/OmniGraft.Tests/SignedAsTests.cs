using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class SignedAsTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    public void Dispose() => temp.Dispose();

    private static Account One(Provider app) => new() { Provider = app, Name = "work", DataDir = @"X:\work", HomeDir = @"X:\work" };

    [Fact]
    public void Who_is_signed_in_is_told_by_the_account_and_never_by_a_guess()
    {
        Assert.Equal([new("", "TEAM|YOU@EXAMPLE.COM")], Signed.Of(One(Provider.ChatGpt), new(true, "you@example.com") { Allowance = "team|YOU@EXAMPLE.COM" }));
        // The same address can be in several workspaces.
        Assert.Empty(Signed.Of(One(Provider.ChatGpt), new(true, "you@example.com")));
        Assert.Equal([new("", "YOU@EXAMPLE.COM")], Signed.Of(One(Provider.Grok), new(true, "you@example.com")));
        Assert.Empty(Signed.Of(One(Provider.Grok), new(true, null)));
        Assert.Empty(Signed.Of(One(Provider.Grok), new(false, "you@example.com")));
        var both = new ClaudeAccounts(SavedLogin.Works, SavedLogin.RanOut) { AppWho = "a", Owner = new("b@example.com", null) { Who = "b" } };
        Assert.Equal([new(LimitSource.App, "a"), new(LimitSource.Command, "b")], Signed.Of(One(Provider.Claude), new(true, null) { Accounts = both }));
        // The file can still name somebody after the sign-in is gone.
        Assert.Equal([new(LimitSource.App, "a")], Signed.Of(One(Provider.Claude), new(true, null) { Accounts = both with { Command = SavedLogin.None } }));
    }

    [Fact]
    public void They_are_kept_and_a_damaged_file_counts_as_none()
    {
        var people = new SignedAs(temp.Root);
        Assert.Empty(people.Load());
        people.Save(new Dictionary<string, KnownPeople> { [@"X:\work"] = new(DateTimeOffset.UnixEpoch, new Dictionary<string, string> { [""] = "ABCD1234" }) });
        var its = people.Load()[@"X:\work"];
        Assert.Equal((DateTimeOffset.UnixEpoch, "ABCD1234"), (its.Created, its.Marks[""]));
        foreach (var text in new[] { "{", "[]", "{\"x\":null}", "{\"x\":{}}" })
        {
            File.WriteAllText(Path.Combine(temp.Root, SignedAs.FileName), text);
            Assert.Empty(people.Load());
        }
    }
}
