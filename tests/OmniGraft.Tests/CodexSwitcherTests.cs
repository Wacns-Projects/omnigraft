using Xunit;
using OmniGraft.Core;

namespace OmniGraft.Tests;

public sealed class CodexSwitcherTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("og-switcher").FullName;
    public void Dispose() => Directory.Delete(_root, true);

    private void Write(string json)
    {
        Directory.CreateDirectory(Path.Combine(_root, "Codex Account Switcher"));
        File.WriteAllText(Path.Combine(_root, "Codex Account Switcher", "accounts.json"), json);
    }

    [Fact]
    public void OffersEveryAccountButTheActiveOnes()
    {
        Write("""
            {"accounts":[
              {"id":"A","provider":"codex","displayName":"Main","email":"main@example.com"},
              {"id":"B","provider":"codex","displayName":"jo.work@example.com","email":"jo.work@example.com"},
              {"id":"C","displayName":"Old entry"},
              {"id":"D","provider":"antigravity","displayName":"Active"},
              {"id":"E","provider":"antigravity","displayName":"","email":"lab@example.com"},
              {"id":"F","provider":"something-new","displayName":"X"},
              {"displayName":"no id"}, null],
             "activeAccountID":"a","activeAntigravityAccountID":"D"}
            """);
        Assert.Equal(
        [
            new(Provider.ChatGpt, "jo.work", "codex-switcher:B"),
            new(Provider.ChatGpt, "Old entry", "codex-switcher:C"),
            new(Provider.Antigravity, "lab", "codex-switcher:E"),
        ], CodexSwitcher.Find(_root));
    }

    [Fact]
    public void NothingInstalledIsAnEmptyList() => Assert.Empty(CodexSwitcher.Find(_root));

    [Theory, InlineData("{"), InlineData("null"), InlineData("[]")]
    public void AnUnreadableListIsSaidSo(string json)
    {
        Write(json);
        Assert.Throws<GraftException>(() => CodexSwitcher.Find(_root));
    }

    [Fact]
    public void AnAccountIsImportedOnceEvenAfterARename()
    {
        var store = new AccountStore(Path.Combine(_root, "home"));
        store.Add(Provider.ChatGpt, "work", "codex-switcher:B");
        store.Rename(Provider.ChatGpt, "work", "office");
        Assert.Equal("codex-switcher:B", Assert.Single(store.Saved()).Source);
        Assert.Throws<GraftException>(() => store.Add(Provider.ChatGpt, "work", "codex-switcher:B"));
    }
}
