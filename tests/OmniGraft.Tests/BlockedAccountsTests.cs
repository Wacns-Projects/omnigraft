using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class BlockedAccountsTests
{
    [Theory]
    [InlineData(Provider.Claude, "This organization has been disabled.", false)]
    [InlineData(Provider.ChatGpt, "401: your OpenAI account has been deactivated, please check your email", false)]
    [InlineData(Provider.Antigravity, "This service has been disabled in this account for violation of Terms of Service.", false)]
    [InlineData(Provider.Antigravity, "403 VALIDATION_REQUIRED https://accounts.google.com/x", true)]
    public void A_blocked_account_is_told_from_the_words(Provider app, string words, bool verifies)
    {
        var its = BlockedAccounts.Find(app, words)!;
        Assert.Equal(verifies, its.IsVerifying);
        Assert.StartsWith("https://", its.Page);
        Assert.DoesNotContain("accounts.google.com", its.Message);
    }

    [Fact]
    public void Other_words_say_nothing_of_it()
    {
        Assert.Null(BlockedAccounts.Find(Provider.Claude, "Your subscription is past due."));
        Assert.Null(BlockedAccounts.Find(Provider.ChatGpt, null));
        Assert.Null(BlockedAccounts.Find(Provider.Kimi, "account has been suspended"));
    }

    [Fact]
    public void Answers_of_the_commands_say_so()
    {
        Assert.Throws<BlockedException>(() => Usage.CodexAnswer("""{"id":3,"error":{"code":-32603,"message":"account_deactivated"}}""", 3));
        Assert.True(Assert.Throws<BlockedException>(() => Usage.ParseAntigravity("""{"status":"ERROR","error":"Verify your account to continue"}""")).IsVerifying);
    }
}
