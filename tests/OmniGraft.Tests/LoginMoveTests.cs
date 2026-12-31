using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class LoginMoveTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    private readonly string usual;

    public LoginMoveTests()
    {
        store = new(temp.At("own"));
        usual = temp.File(AccountFileTests.Auth("acc-1", "r1"), "usual", "auth.json");
    }

    public void Dispose() => temp.Dispose();

    [Fact]
    public void The_login_moves_and_is_never_in_two_places()
    {
        var account = LoginMove.Keep(store, "kept", temp.At("usual"), _ => null);
        Assert.False(File.Exists(usual));
        Assert.Equal("acc-1", CodexLogin.Saved(account.HomeDir!)!.AccountId);
        Assert.Contains(store.All(), a => a.Name == "kept");
    }

    [Fact]
    public void Nothing_is_moved_while_it_is_in_use_or_would_lose_a_key()
    {
        Assert.Equal("Busy.", Assert.Throws<GraftException>(() => LoginMove.Keep(store, "kept", temp.At("usual"), _ => "Busy.")).Message);
        // Codex started just then.
        var looks = 0;
        Assert.Throws<GraftException>(() => LoginMove.Keep(store, "kept", temp.At("usual"), _ => looks++ == 0 ? null : "Busy."));
        File.WriteAllText(usual, AccountFileTests.Auth("acc-1", "r1", outside: ",\"OPENAI_API_KEY\":\"made-up\""));
        Assert.Throws<GraftException>(() => LoginMove.Keep(store, "kept", temp.At("usual"), _ => null));
        Assert.True(File.Exists(usual));
        Assert.DoesNotContain(store.All(), a => a.Name == "kept");
    }
}
