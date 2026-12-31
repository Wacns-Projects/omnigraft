using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class AccountToolsTests : IDisposable
{
    private readonly string home = Directory.CreateTempSubdirectory("og-tools").FullName;
    public void Dispose() => Directory.Delete(home, true);

    private string Put(string text, params string[] parts)
    {
        var file = Path.Combine([home, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    private IReadOnlyList<AccountTools.Found> Find() => AccountTools.Find(home, _ => null, [], []);

    [Fact]
    public void It_finds_what_each_tool_saved_but_not_what_it_uses_now()
    {
        Put("""{"schema_version":4,"active_account_key":"u::1","accounts":[{"account_key":"u::1","email":"a@example.com"},{"account_key":"u::2","email":"jo@example.com","alias":"studio","auth_mode":"chatgpt"},{"account_key":"u::3","alias":"paid","auth_mode":"apikey"}]}""", ".codex", "accounts", "registry.json");
        string FileOf(string key) => Convert.ToBase64String(Encoding.UTF8.GetBytes(key)).TrimEnd('=') + ".auth.json";
        var login = Put("{}", ".codex", "accounts", FileOf("u::2"));
        Put("{}", ".codex", "accounts", FileOf("u::3"));
        var vaulted = Put("{}", ".local", "share", "caam", "vault", "codex", "lab", "auth.json");
        Put("{}", ".local", "share", "caam", "vault", "claude", "_backup_1", ".credentials.json");
        Put("{}", ".local", "share", "caam", "vault", "claude", "home", ".credentials.json");
        Put("""{"activeAccountNumber":1,"accounts":{"1":{"email":"x@example.com"},"2":{"email":"zoe@example.com"},"3":{"alias":"key","kind":"api_key"}}}""", ".claude-swap-backup", "sequence.json");
        Put("""{"active_account_id":"one","accounts":[{"id":"one","name":"A"},{"id":"two","name":"client"}]}""", ".codex-switcher", "accounts.json");
        Assert.Equal(
        [
            ("codex-auth", Provider.ChatGpt, "studio", login), ("codex-auth", Provider.ChatGpt, "paid", null), ("caam", Provider.ChatGpt, "lab", vaulted), ("caam", Provider.Claude, "home", null),
            ("claude-swap", Provider.Claude, "zoe", null), ("codex-switcher", Provider.ChatGpt, "client", null),
        ], Find().Select(f => (f.Tool, f.Login.Provider, f.Login.Name, f.Login.File)));
        // The one that Claude Code uses now is there already as the default account.
        Put("{}", ".claude", ".credentials.json");
        Assert.DoesNotContain(Find(), f => f.Login.Name == "home");
        // The address stays in the other tool.
        Assert.All(Find(), f => Assert.DoesNotContain("@", f.Login.Name + f.Login.Source));
        Assert.True(Find().Single(f => f.Login.Name == "zoe").Login.FromEmail);
    }

    [Fact]
    public void A_damaged_list_hides_no_other()
    {
        Assert.Empty(Find());
        Put("{", ".codex", "accounts", "registry.json");
        Put("""{"accounts":[{"id":"two","name":"client"}]}""", ".codex-switcher", "accounts.json");
        Assert.Equal("client", Assert.Single(Find()).Login.Name);
    }

    [Fact]
    public void A_Google_project_is_saved_beside_the_other_settings()
    {
        var account = new AccountStore(Path.Combine(home, "og")).Add(Provider.Antigravity, "team");
        Assert.Equal(("", "global"), GoogleProject.Of(account));
        var file = StatusLineSetup.FileOf(account)!;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, """{"theme":"dark","gcp":{"other":1}}""");
        GoogleProject.Save(account, " my-project-123 ", "eu");
        Assert.Equal(("my-project-123", "eu"), GoogleProject.Of(account));
        Assert.Contains("\"theme\": \"dark\"", File.ReadAllText(file));
        foreach (var wrong in new[] { "My Project", "123", "a/b", "-abcdef" }) Assert.Throws<GraftException>(() => GoogleProject.Save(account, wrong, "eu"));
        Assert.Throws<GraftException>(() => GoogleProject.Save(account, "my-project-123", "moon"));
        GoogleProject.Save(account, "", "eu");
        Assert.Equal(("", "global"), GoogleProject.Of(account));
        Assert.Contains("other", File.ReadAllText(file));
        File.WriteAllText(file, "{ // mine\n}");
        Assert.Throws<GraftException>(() => GoogleProject.Save(account, "my-project-123", "eu"));
        Assert.Throws<GraftException>(() => GoogleProject.Save(Account.Default(Provider.Antigravity), "my-project-123", "eu"));
    }
}
