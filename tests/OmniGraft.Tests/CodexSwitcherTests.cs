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
            new(Provider.ChatGpt, "jo.work", "codex-switcher:B", FromEmail: true),
            new(Provider.ChatGpt, "Old entry", "codex-switcher:C"),
            new(Provider.Antigravity, "lab", "codex-switcher:E", FromEmail: true),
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

    private const string Id = "3F2504E0-4F89-11D3-9A0C-0305E82C3301";

    private (CodexSwitcher.Login Login, Account Account, string DefaultHome) Saved(string auth, string usual = "usual")
    {
        Write($$"""{"accounts":[{"id":"{{Id}}","provider":"codex","displayName":"work","accountID":"acc"}]}""");
        var folder = Directory.CreateDirectory(Path.Combine(_root, "Codex Account Switcher", "accounts", Id)).FullName;
        File.WriteAllText(Path.Combine(folder, "auth.json"), auth);
        var home = Directory.CreateDirectory(Path.Combine(_root, "usual")).FullName;
        File.WriteAllText(Path.Combine(home, "auth.json"), Auth("other", usual));
        var login = Assert.Single(CodexSwitcher.Find(_root));
        return (login, new AccountStore(Path.Combine(_root, "home")).Add(Provider.ChatGpt, "work", login.Source), home);
    }

    private static string Auth(string account, string refresh) =>
        AccountFileTests.Auth(account, refresh);

    [Fact]
    public void ALoginIsBroughtOnceAndTheSwitchersCopyIsKept()
    {
        var (login, account, home) = Saved(Auth("acc", "mine"));
        CodexSwitcher.BringLogin(login, account, [home], [Account.Default(Provider.ChatGpt), account], Path.Combine(_root, "home"));
        var target = Path.Combine(account.HomeDir!, "auth.json");
        Assert.Contains("\"refresh_token\": \"mine\"", File.ReadAllText(target));
        Assert.Equal(Auth("acc", "mine"), File.ReadAllText(login.File!));
        Assert.True(SignIn.Read(account).SignedIn);
        File.WriteAllText(target, "newer");
        Assert.Throws<GraftException>(() => CodexSwitcher.BringLogin(login, account, [home], [Account.Default(Provider.ChatGpt), account], Path.Combine(_root, "home")));
        Assert.Equal("newer", File.ReadAllText(target));
    }

    [Theory]
    [InlineData("acc", "usual")]     // the one the usual ChatGPT uses
    [InlineData("someone", "mine")]  // another account's
    [InlineData("acc", "")]
    public void ALoginThatCouldDoHarmIsNotBrought(string id, string refresh)
    {
        var (login, account, home) = Saved(Auth(id, refresh));
        Assert.Throws<GraftException>(() => CodexSwitcher.BringLogin(login, account, [home], [Account.Default(Provider.ChatGpt), account], Path.Combine(_root, "home")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(account.HomeDir!));
        Assert.Equal(Auth("other", "usual"), File.ReadAllText(Path.Combine(home, "auth.json")));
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
