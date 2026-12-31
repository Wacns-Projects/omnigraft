using System.Runtime.InteropServices;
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

    private void Data(string[] rows, params string[] parts)
    {
        var file = Path.Combine([home, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        Assert.Equal(0, sqlite3_open_v2(Encoding.UTF8.GetBytes(file + '\0'), out var connection, 6, 0));
        try { foreach (var sql in rows) Assert.Equal(0, sqlite3_exec(connection, Encoding.UTF8.GetBytes(sql + '\0'), 0, 0, 0)); }
        finally { sqlite3_close_v2(connection); }
    }

    [DllImport("winsqlite3.dll")] private static extern int sqlite3_open_v2(byte[] file, out nint connection, int flags, nint system);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_exec(nint connection, byte[] sql, nint use, nint data, nint error);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_close_v2(nint connection);

    [Fact]
    public void Cards_of_CC_Switch_come_by_name_and_services_with_a_key_do_not()
    {
        static string Card(string id, string app, string name, int current = 0) => $"INSERT INTO providers VALUES ('{id}', '{app}', '{name}', '{{\"key\":\"never\"}}', 1, 1, {current})";
        Data(["CREATE TABLE providers (id TEXT, app_type TEXT, name TEXT, settings_config TEXT, sort_index INTEGER, created_at INTEGER, is_current BOOLEAN)",
            Card("claude-official-acct-0123456789abcdef", "claude", "Claude Official (jo@example.com)"), Card("codex-official-acct-0123456789abcdef", "codex", "OpenAI Official (al@example.com)", 1),
            Card("codex-official-acct-1123456789abcdef", "codex", "Studio (EU)"), Card("grokbuild-official-acct-0123456789abcdef", "grokbuild", "Grok Official (kim@example.com)"),
            Card("copilot-official-acct-0123456789abcdef", "copilot", "Other (no@example.com)"), Card("claude-official", "claude", "Claude Official"), Card("my-service", "claude", "A service")], ".cc-switch", "cc-switch.db");
        Assert.Equal([("CC Switch", Provider.Claude, "jo"), ("CC Switch", Provider.ChatGpt, "Studio (EU)"), ("CC Switch", Provider.Grok, "kim")], Find().Select(f => (f.Tool, f.Login.Provider, f.Login.Name)));
        Assert.All(Find(), f => Assert.True(f.Login.File is null && !(f.Login.Name + f.Login.Source).Contains('@')));
        Assert.Equal([true, false, true], Find().Select(f => f.Login.FromEmail));
    }

    [Fact]
    public void Lists_of_Cockpit_Tools_are_read_in_both_forms_and_where_the_person_put_them()
    {
        const string Old = """{"version":"1","current_account_id":"a","accounts":[{"id":"a","email":"now@example.com"},{"id":"b","email":"old@example.com","name":"Jo"}]}""";
        Put(Old, ".cockpit_tools", "accounts.json");
        Put(Old, ".cockpit_tools", "codex_accounts.json");
        Put("""{"accounts":[{"id":"c","email":"cla@example.com"},{"id":"k","email":"api-key-1"}]}""", ".cockpit_tools", "claude_accounts.json");
        Data(["CREATE TABLE summaries (source INTEGER, position INTEGER, account_id TEXT, email TEXT)", "CREATE TABLE account_index_state (singleton INTEGER, state TEXT)",
            """INSERT INTO account_index_state VALUES (1, '{"source":1,"current_id":"x"}')""", "INSERT INTO summaries VALUES (1, 0, 'x', 'used@example.com'), (1, 1, 'y', 'new@example.com'), (0, 0, 'z', 'before@example.com')"], ".cockpit_tools", "codex_accounts.sqlite");
        Assert.Equal([(Provider.Antigravity, "old"), (Provider.ChatGpt, "new"), (Provider.Claude, "cla")], Find().Select(f => (f.Login.Provider, f.Login.Name)));
        Assert.All(Find(), f => Assert.Equal(("Cockpit Tools", true), (f.Tool, f.Login.File is null)));
        // One ID in two lists is two accounts.
        Assert.Equal(3, Find().Select(f => f.Login.Source).Distinct().Count());
        Put("""{"accounts":[{"id":"m","email":"moved@example.com"}]}""", "elsewhere", "accounts.json");
        Put(System.Text.Json.JsonSerializer.Serialize(Path.Combine(home, "elsewhere")), ".cockpit_tools-data-root.json");
        Assert.Equal("moved", Assert.Single(Find()).Login.Name);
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
