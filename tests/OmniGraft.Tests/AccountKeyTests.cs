using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class AccountKeyTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    public void Dispose() => temp.Dispose();

    [Fact]
    public void A_key_goes_along_with_every_start_of_an_added_account_only()
    {
        var (store, starts) = (new AccountStore(temp.At("own")), new AccountStarts(temp.At("own")));
        var account = store.Add(Provider.Claude, "paid");
        starts.Save(account, new() { Variables = [new("CLAUDE_CODE_OAUTH_TOKEN", "made-up"), new("MY_OWN", "x")] });
        var typed = Launcher.TerminalPlan(account, "x", ["-p", "hello"], starts, _ => { });
        Assert.Equal(("made-up", false), (typed.Environment["CLAUDE_CODE_OAUTH_TOKEN"], typed.Environment.ContainsKey("MY_OWN")));
        Assert.Equal("made-up", Launcher.TerminalPlan(account, "x", [], starts, _ => { }).Environment["CLAUDE_CODE_OAUTH_TOKEN"]);
        Assert.DoesNotContain("made-up", File.ReadAllText(temp.At("own", "starts.json")));
        Assert.Throws<GraftException>(() => starts.Save(Account.Default(Provider.Claude), new() { Variables = [new("ANTHROPIC_API_KEY", "x")] }));
        // Where its requests go is still never changed.
        Assert.Throws<GraftException>(() => starts.Save(account, new() { Variables = [new("ANTHROPIC_BASE_URL", "x")] }));
    }
}
