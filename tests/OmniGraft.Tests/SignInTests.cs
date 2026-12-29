using System.Buffers.Text;
using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class SignInTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("og-signin-").FullName;
    public void Dispose() => Files.DeleteTree(_root);

    private void Write(string name, string text)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private SignIn Read(Provider provider) => SignIn.Read(provider, _root, _root);

    private static string Jwt(string payload) => "e30." + Base64Url.EncodeToString(Encoding.UTF8.GetBytes(payload)) + ".sig";

    [Fact]
    public void ChatGpt_email_comes_from_the_id_token()
    {
        Write("auth.json", $$$"""{"OPENAI_API_KEY":null,"tokens":{"refresh_token":"r","id_token":"{{{Jwt("""{"email":"you@example.com"}""")}}}"}}""");
        Assert.Equal(new SignIn(true, "you@example.com"), Read(Provider.ChatGpt));
    }

    private PaidUntil? Paid(string claims)
    {
        Write("auth.json", $$$"""{"tokens":{"refresh_token":"r","id_token":"{{{Jwt(claims)}}}"}}""");
        var signIn = Read(Provider.ChatGpt);
        Assert.Equal((true, "you@example.com"), (signIn.SignedIn, signIn.Email));
        return signIn.Paid;
    }

    private static string Plan(string fields) => $$$"""{"email":"you@example.com","https://api.openai.com/auth":{{{fields}}}}""";

    [Theory]
    [InlineData("\"2030-06-14T10:00:00+00:00\"", "\"2030-05-13T10:00:00Z\"")]
    [InlineData("1907661600", "1904896800")]
    public void ChatGpt_paid_until_may_be_text_or_a_number(string until, string seen) =>
        Assert.Equal(new PaidUntil(new(2030, 6, 14, 10, 0, 0, TimeSpan.Zero), new DateTimeOffset(2030, 5, 13, 10, 0, 0, TimeSpan.Zero)),
            Paid(Plan($$"""{"chatgpt_subscription_active_until":{{until}},"chatgpt_subscription_last_checked":{{seen}}}""")));

    [Theory]
    [InlineData("null")]
    [InlineData("\"lately\"")]
    [InlineData("[1]")]
    public void ChatGpt_paid_until_needs_no_time_of_checking(string seen) =>
        Assert.Equal(new PaidUntil(new(2030, 6, 14, 10, 0, 0, TimeSpan.Zero), null),
            Paid(Plan($$"""{"chatgpt_subscription_active_until":"2030-06-14T10:00:00Z","chatgpt_subscription_last_checked":{{seen}}}""")));

    [Theory]
    [InlineData("null")]
    [InlineData("7")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"chatgpt_subscription_last_checked":"2030-05-13T10:00:00Z"}""")]
    [InlineData("""{"chatgpt_plan_type":"free","chatgpt_subscription_active_until":"2030-06-14T10:00:00Z"}""")]
    [InlineData("""{"chatgpt_subscription_active_until":null}""")]
    [InlineData("""{"chatgpt_subscription_active_until":true}""")]
    [InlineData("""{"chatgpt_subscription_active_until":""}""")]
    [InlineData("""{"chatgpt_subscription_active_until":"soon"}""")]
    [InlineData("""{"chatgpt_subscription_active_until":0}""")]
    [InlineData("""{"chatgpt_subscription_active_until":-5}""")]
    [InlineData("""{"chatgpt_subscription_active_until":1e300}""")]
    [InlineData("""{"chatgpt_subscription_active_until":{"date":1907661600}}""")]
    [InlineData("""{"chatgpt_subscription_active_until":"9999-12-31T23:59:59Z"}""")]
    public void ChatGpt_paid_until_is_left_out_when_it_makes_no_sense(string plan) => Assert.Null(Paid(Plan(plan)));

    [Theory]
    [InlineData("""{"OPENAI_API_KEY":"k"}""", true)]
    [InlineData("""{"tokens":{"refresh_token":"r","id_token":7}}""", true)]
    [InlineData("""{"tokens":{"refresh_token":"","id_token":"a.b.c"},"OPENAI_API_KEY":""}""", false)]
    [InlineData("""{"tokens":null}""", false)]
    [InlineData("{}", false)]
    [InlineData("[]", null)]
    [InlineData("{half", null)]
    [InlineData("", null)]
    public void ChatGpt_login_file_may_be_partial(string text, bool? signedIn)
    {
        Write("auth.json", text);
        Assert.Equal(new SignIn(signedIn, null), Read(Provider.ChatGpt));
    }

    [Fact]
    public void Nothing_saved_means_not_signed_in()
    {
        Assert.Equal(new SignIn(false, null), Read(Provider.ChatGpt));
        Assert.Equal(new SignIn(false, null), Read(Provider.Claude));
        Assert.Equal(new SignIn(null, null), Read(Provider.Antigravity));
    }

    [Fact]
    public void Only_Claude_needs_a_word_before_signing_in()
    {
        Assert.Contains("email", SignIn.Caution(Provider.Claude));
        Assert.Null(SignIn.Caution(Provider.ChatGpt));
        Assert.Null(SignIn.Caution(Provider.Antigravity));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a.b")]
    [InlineData("a.!!!.c")]
    [InlineData("a.bm90IGpzb24.c")]
    public void Malformed_id_tokens_give_no_email(string? jwt) => Assert.Null(SignIn.EmailIn(jwt));

    [Fact]
    public void Id_token_without_an_email_gives_none()
    {
        Assert.Null(SignIn.EmailIn(Jwt("{}")));
        Assert.Null(SignIn.EmailIn(Jwt("""{"email":null}""")));
        Assert.Null(SignIn.EmailIn(Jwt("[]")));
    }

    [Theory]
    [InlineData("""{"oauth:tokenCacheV2":"x"}""", true)]
    [InlineData("""{"oauth:tokenCache":"x"}""", true)]
    [InlineData("""{"oauth:tokenCache":null}""", false)]
    [InlineData("""{"theme":"dark"}""", false)]
    [InlineData("{half", null)]
    public void Claude_is_signed_in_when_a_token_cache_is_saved(string config, bool? signedIn)
    {
        Write("config.json", config);
        Assert.Equal(new SignIn(signedIn, null) { OutOfCommand = signedIn == true }, Read(Provider.Claude));
    }

    [Theory]
    [InlineData("""{"claudeAiOauth":{}}""", null, true, false)]
    [InlineData("""{"claudeAiOauth":{}}""", "{half", false, false)]
    [InlineData("""{"claudeAiOauth":{}}""", """{"oauth:tokenCache":"x"}""", false, false)]
    [InlineData("{half", """{"oauth:tokenCache":"x"}""", false, false)]
    [InlineData("{}", """{"oauth:tokenCache":"x"}""", false, true)]
    public void Claude_command_line_login_counts_and_a_missing_sign_in_is_told_apart(string command, string? app, bool outOfApp, bool outOfCommand)
    {
        Write(".credentials.json", command);
        if (app is not null) Write("config.json", app);
        Assert.Equal(new SignIn(true, null) { OutOfApp = outOfApp, OutOfCommand = outOfCommand }, Read(Provider.Claude));
    }

    [Theory]
    [InlineData("""{"claudeAiOauth":{"refreshTokenExpiresAt":1796904000000}}""", 1796904000000)]
    [InlineData("""{"claudeAiOauth":{"refreshTokenExpiresAt":"soon"}}""", null)]
    [InlineData("""{"claudeAiOauth":{"refreshTokenExpiresAt":0}}""", null)]
    [InlineData("""{"claudeAiOauth":{}}""", null)]
    public void Claude_Code_says_when_its_sign_in_ends(string command, long? end)
    {
        Write(".credentials.json", command);
        Assert.Equal(end, Read(Provider.Claude).Ends?.ToUnixTimeMilliseconds());
    }

    [Theory]
    [InlineData(@".gemini\oauth_token", true)]
    [InlineData(@".gemini\one\two\example-OAuth-Token.json", true)]
    [InlineData(@".gemini\one\two\three\oauth-token", null)]
    [InlineData(@".gemini\oauth-token\settings.json", null)]
    [InlineData(@"oauth-token", null)]
    public void Antigravity_token_file_is_looked_for_nearby(string file, bool? signedIn)
    {
        Write(file, "x");
        Assert.Equal(new SignIn(signedIn, null), Read(Provider.Antigravity));
    }

    [Fact]
    public void Antigravity_search_does_not_follow_links()
    {
        Write(@"elsewhere\oauth-token", "x");
        Directory.CreateDirectory(Path.Combine(_root, ".gemini"));
        Files.CreateJunction(Path.Combine(_root, ".gemini", "link"), Path.Combine(_root, "elsewhere"));
        Assert.Null(Read(Provider.Antigravity).SignedIn);

        Directory.CreateDirectory(Path.Combine(_root, "home"));
        Files.CreateJunction(Path.Combine(_root, "home", ".gemini"), Path.Combine(_root, "elsewhere"));
        Assert.Null(SignIn.Read(Provider.Antigravity, null, Path.Combine(_root, "home")).SignedIn);
    }

    [Fact]
    public void Antigravity_names_its_account()
    {
        const string saved = """{"token":{"access_token":"a","refresh_token":"r"},"auth_method":"consumer","id_token_email":" you@example.com "}""";
        Write(@".gemini\antigravity-cli\antigravity-oauth-token", saved);
        Assert.Equal(new SignIn(true, "you@example.com"), Read(Provider.Antigravity));
        // The usual account's sign-in is in Credential Manager.
        SignIn Usual(string? kept) => SignIn.Read(Account.Default(Provider.Antigravity), name => name == "gemini:antigravity" ? kept : throw new InvalidOperationException(name));
        Assert.Equal(new SignIn(true, "you@example.com"), Usual(saved));
        Assert.Equal(new SignIn(true, "you@example.com"), Usual("go-keyring-base64:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(saved))));
        // Older ones don't name it.
        Assert.Equal(new SignIn(true, null), Usual("""{"token":{"refresh_token":"r"}}"""));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("x")]
    [InlineData("[]")]
    [InlineData("go-keyring-base64:%")]
    [InlineData("""{"token":{},"id_token_email":"you@example.com"}""")]
    public void Without_a_sign_in_Antigravity_can_not_be_told(string? kept) =>
        Assert.Equal(new SignIn(null, null), SignIn.Read(Account.Default(Provider.Antigravity), _ => kept));

    [Fact]
    public void Credential_Manager_is_read_and_a_missing_entry_is_null()
    {
        var name = "omnigraft-test:" + Guid.NewGuid().ToString("N");
        Assert.Null(CredentialManager.Read(name));
        TestCredential.Write(name, "é {}");
        try { Assert.Equal("é {}", CredentialManager.Read(name)); }
        finally { TestCredential.Delete(name); }
    }

    [Fact]
    public void Bad_folders_do_not_throw()
    {
        Assert.Equal(new SignIn(null, null), SignIn.Read(Provider.Claude, null, _root));
    }
}
