using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// Every secret here is made up while the test runs, so that no text in this file looks like one.
public sealed partial class SecretsTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-secrets-" + Guid.NewGuid().ToString("N"));
    public SecretsTests() => Directory.CreateDirectory(root);
    public void Dispose() => Directory.Delete(root, true);

    private const string Digits = "0123456789", Small = "abcdefghijklmnopqrstuvwxyz", Hex = Digits + "abcdef", Plain = Small + "ABCDEFGHIJKLMNOPQRSTUVWXYZ" + Digits;

    /// As if lots were drawn, but always the same.
    private static string Lots(int length, string of = Plain, string seed = "a")
    {
        var text = new StringBuilder();
        for (var i = 0; text.Length < length; i++)
            foreach (var b in SHA256.HashData(Encoding.UTF8.GetBytes(seed + i))) if (text.Length < length) text.Append(of[b % of.Length]);
        return text.ToString();
    }
    private static string Url64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string Jwt(object claims, string alg = "HS256") => $"{Url64(JsonSerializer.Serialize(new { alg, typ = "JWT" }))}.{Url64(JsonSerializer.Serialize(claims))}.{Lots(43)}";
    private static string Block(string kind, string body) => $"-----BEGIN {kind}-----\n{body}\n-----END {kind}-----";
    private static string Lines(string seed) => string.Join('\n', Enumerable.Range(0, 8).Select(i => Lots(64, seed: seed + i)));

    private static readonly long Later = DateTimeOffset.UtcNow.AddDays(3).ToUnixTimeSeconds(), Before = DateTimeOffset.UtcNow.AddDays(-3).ToUnixTimeSeconds();

    /// The kind, the text, and what has to stay secret in it.
    private static IEnumerable<(string Kind, string Text, string Secret)> Real()
    {
        (string, string, string) Token(string kind, string start, string rest) => (kind, $"Use {start}{rest} for it.", rest);
        yield return Token("anthropic", "sk-" + "ant-api03-", Lots(93) + "AA");
        yield return Token("openrouter", "sk-" + "or-v1-", Lots(64, Hex));
        yield return Token("openai", "sk-" + "proj-", Lots(120));
        yield return Token("sk", "sk" + "-", Lots(48));
        yield return Token("xai", "xai" + "-", Lots(80));
        // These have no digits.
        yield return Token("huggingface", "hf" + "_", Lots(34, Plain[..52]));
        yield return Token("google", "AI" + "za", Lots(35));
        foreach (var start in "ghp gho ghu ghr".Split(' ')) yield return Token("github", start + "_", Lots(36));
        yield return Token("github", "gh" + "s_", Lots(36));
        yield return Token("github", "github" + "_pat_", Lots(22) + "_" + Lots(59, seed: "b"));
        yield return Token("gitlab", "gl" + "pat-", Lots(20));
        yield return Token("npm", "np" + "m_", Lots(36));
        yield return Token("pypi", "pyp" + "i-", Lots(150));
        yield return Token("stripe", "sk" + "_live_", Lots(24));
        yield return Token("slack", "xox" + "b-", $"{Lots(12, Digits)}-{Lots(12, Digits, "b")}-{Lots(24)}");
        yield return Token("slack-webhook", "https://hooks.slack" + ".com/services/", $"T{Lots(8)}/B{Lots(8, seed: "b")}/{Lots(24, seed: "c")}");
        yield return Token("discord-webhook", "https://discord" + ".com/api/webhooks/", $"{Lots(18, Digits)}/{Lots(68)}");
        yield return Token("telegram", "https://api.telegram" + ".org/bot", $"{Lots(9, Digits)}:{Lots(35)}");
        yield return Token("cloudflare", "cf" + "ut_", Lots(48));
        yield return Token("vercel", "vc" + "p_", Lots(56));
        yield return Token("sentry", "sntry" + "u_", Lots(64, Hex));
        yield return Token("vault", "hv" + "s.", Lots(90));
        yield return Token("sendgrid", "S" + "G.", Lots(22) + "." + Lots(43, seed: "b"));
        var key = Lots(86) + "==";
        yield return ("azure", $"DefaultEndpointsProtocol=https;AccountName=shop;Account" + $"Key={key};EndpointSuffix=core.windows.net", key);
        yield return ("jwt", $"cookie {Jwt(new { sub = "u1", exp = Later })}", Lots(43));
        yield return ("private-key", Block("RSA PRIVATE" + " KEY", Lines("k")), Lots(64, seed: "k3"));
        yield return ("private-key", Block("OPENSSH PRIVATE" + " KEY", "b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAB\n" + Lines("o")), Lots(64, seed: "o3"));
        var aws = Lots(38) + "/7";
        yield return ("aws", $"[default]\naws_access_key_id = AK{"IA"}{Lots(16, Plain[26..])}\naws_secret_access_key = {aws}", aws);
        yield return ("aws", $"AK{"IA"}{Lots(16, Plain[26..])},{aws}", aws);
        yield return ("aws", $"\"SecretAccessKey\": \"{aws}\"", aws);
        yield return ("url-password", $"postgres://shop:{Lots(14)}@db.shop-hosting.net:5432/shop", Lots(14));
        foreach (var text in new[] { "password = {0}", "DB_PASSWORD={0}", "\"password\": \"{0}\",", "{{\\\"passwd\\\":\\\"{0}\\\"}}", "Server=sql.shop.net;Uid=shop;Pwd={0};Database=shop", "mysql --password {0} shop", "passphrase: '{0}'", "Password: {0}." })
            yield return ("password", string.Format(text, "R7" + Lots(10)), "R7" + Lots(10));
        foreach (var text in new[] { "SHOP_API_KEY={0}", "client_secret: \"{0}\"", "curl -H 'Authorization: Bearer {0}'", "\"accessToken\":\"{0}\"" })
            yield return ("named-key", string.Format(text, Lots(32)), Lots(32));
    }

    [Fact]
    public void Each_known_kind_is_found_and_never_shown_whole()
    {
        Assert.All(Real(), its =>
        {
            var match = Assert.Single(SecretRules.In(its.Text));
            Assert.Equal(its.Kind, match.Kind.Key);
            Assert.Contains(its.Secret, its.Text[match.Value]);
            // Nobody learns more than three characters of it.
            for (var i = 0; i + 4 <= its.Secret.Length; i++) Assert.DoesNotContain(its.Secret.Substring(i, 4), match.Shown);
            Assert.EndsWith(SecretRules.Dots, match.Shown);
            Assert.DoesNotContain(its.Secret, SecretTitles.Clean(its.Text, []));
        });
        Assert.Equal(SecretRules.Kinds.Select(k => k.Key).Order(), Real().Select(r => r.Kind).Distinct().Order());
    }

    [Fact]
    public void Its_line_in_a_file_is_not_passed_over()
    {
        foreach (var (_, text, _) in Real())
        {
            Assert.True(SecretRules.MayHold(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(text))), text[..4]);
            // As JSON in JSON, and with each slash or character written another way.
            Assert.True(SecretRules.MayHold(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(JsonSerializer.Serialize(text)).Replace("/", "\\/"))), text[..4]);
            Assert.True(SecretRules.MayHold(Encoding.UTF8.GetBytes(string.Concat(text.Select(c => $"\\u{(int)c:x4}")))), text[..4]);
        }
        Assert.False(SecretRules.MayHold("{\"text\":\"Nothing to see \\u003cb\\u003e \\u001b[0m here\"}"u8));
        // The beginning can lie across two blocks.
        for (var i = 8180; i < 8194; i++) Assert.True(SecretRules.MayHold(Encoding.UTF8.GetBytes(new string(' ', i) + "gh" + "p_")));
    }

    [Fact]
    public void Examples_placeholders_and_code_are_left_alone()
    {
        string[] harmless =
        [
            "password = \"changeme123\"", "password: your-password-1", "PASSWORD=${DB_PASSWORD_1}", "password = os.environ['DB_PASS1']", "password = getPassword1()", "password: string1234", "password_hash = \"" + Lots(20) + "\"",
            "password == \"" + Lots(12) + "\"", "if (password != other12)", "password = config.db1.value", "password: '********1a'", "password = <password1>", "password: test1234", "password=hunter2!x", "pwd=/home/shop1/site22", "pwd: C:\\work\\shop12",
            "PWD=~/shop1/site22", "password=$2b$10$" + Lots(40), "password: {{ vault_db1_word }}", "The password is long1 enough", "password: utf8", "password: 12345678", "password: correcthorse", "password = %DB_WORD_1%", "password: \"Type 8 letters\"",
            "sk" + "_test_" + Lots(24), "pk" + "_live_" + Lots(24), "api_key = pk" + "_live_" + Lots(24), "sk-" + "ant-api03-" + new string('x', 90), "gh" + "p_" + new string('a', 36), "gh" + "p_" + Small + Digits, "gh" + "p_" + Lots(20),
            "gh" + "p_" + Lots(12) + "...", "x" + "gh" + "p_" + Lots(36), "AI" + "za" + Lots(80), "np" + "m_" + Lots(36) + "_more", "hf" + "_model_for_text_generation_with_long_name", "api_key: my-very-long-key-name-2", "api_key = projects/shop/keys/main-key-22",
            "apiKey: settings.providers.first1", "secret: kubernetes-tls-secret-0001", "AK" + "IA" + Lots(16, Plain[26..]), "AK" + "IAIOSFODNN7EXAMPLE,wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY",
            Jwt(new { sub = "u1", exp = Before }), Jwt(new { sub = "1234567890", name = "John Doe" }), Jwt(new { role = "anon" }), Jwt(new { sub = "u1" }, "none"), "eyJ" + Lots(80) + "." + Lots(80) + "." + Lots(40),
            Block("PRIVATE" + " KEY", "..."), Block("PUBLIC" + " KEY", Lines("k")), Block("CERTIFICATE", Lines("k")), $"if (text.Contains(\"-----BEGIN PRIVATE{" KEY"}-----\"))", Block("PRIVATE" + " KEY", new string('x', 64)),
            "postgres://postgres:postgres@db.shop.net/shop", $"postgres://shop:{Lots(14)}@localhost/shop", $"postgres://shop:{Lots(14)}@db:5432/shop", $"postgres://shop:{Lots(14)}@db.example.org/shop", "https://user:pass@shop.net", "https://shop.net:8080/a@b", "git@github.com:shop/site.git",
            "Account" + "Key=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==",
        ];
        Assert.All(harmless, text => Assert.Empty(SecretRules.In(text)));
    }

    [Fact]
    public void Hostile_text_takes_no_longer_than_its_length()
    {
        string[] parts = ["eyJ", "sk-", "password=", "password ", "://a:", "://a:b@", "-----BEGIN PRIVATE" + " KEY-----", "-----BEGIN ", "AK" + "IAABCDEFGHIJKLMNOP ", "secret\\\"", "gh" + "p_", "SG.", "eyJ.eyJ", "bearer ", "=", ":AA", "123456789:AA", "\\", "\\/", "\\u00", "--password"];
        var before = Environment.TickCount64;
        foreach (var part in parts)
        {
            var text = string.Concat(Enumerable.Repeat(part, 2_000_000 / part.Length));
            SecretRules.In(SecretRules.Undone(text));
            SecretTitles.Clean(text[..20_000], []);
        }
        Assert.InRange(Environment.TickCount64 - before, 0, 60_000);
    }

    // Conversations.

    private Account Home => new() { Provider = Provider.Claude, Name = "work", DataDir = root, HomeDir = root };
    private static string Said(string text, int minute) => JsonSerializer.Serialize(new { type = "user", uuid = $"u{minute}", timestamp = $"2026-05-01T10:{minute:00}:00Z", message = new { role = "user", content = text } });
    private Chat Made(string id, string title, params string[] texts)
    {
        var file = Path.Combine(root, "projects", "shop", id + ".jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllLines(file, texts.Select(Said));
        return new(Home, id, file, title, @"C:\shop", new(2026, 5, 1, 12, 0, 0, default)) { Size = new FileInfo(file).Length };
    }
    private sealed class Quiet : IProgress<double> { public void Report(double value) { } }
    private static (List<SecretHit> Hits, int Unread) Look(IReadOnlyList<Chat> chats, SecretMarks marks)
    {
        var all = new List<SecretHit>();
        var unread = SecretSearch.Find([], chats, marks, hits => { lock (all) all.AddRange(hits); }, new Quiet(), default);
        return (all, unread.Unread + unread.Links);
    }

    [Fact]
    public void A_secret_is_told_once_for_each_conversation_with_its_first_place()
    {
        var token = "gh" + "p_" + Lots(36);
        var (one, two, none) = (Made("a", $"Use {token} here", "Hello", $"Use {token} here", $"Again {token}"), Made("b", "Other", $"It was {token}"), Made("c", "None", "Nothing"));
        var (hits, unread) = Look([one, two, none], SecretMarks.New());
        Assert.Equal((2, 0), (hits.Count, unread));
        var first = hits.Single(h => h.Chat.Id == "a");
        Assert.Equal((2, StepKind.Prompt, new DateTimeOffset(2026, 5, 1, 10, 1, 0, default)), (first.Times, first.Step, first.At));
        Assert.Contains("Use " + "gh" + "p_", ChatFiles.Step(one, first.Place));
        // The same secret has the same mark, and nothing of what is handed over has more of it.
        Assert.Single(hits.Select(h => h.Mark).Distinct());
        Assert.All(hits, h => Assert.DoesNotContain(token[..10], h.Title + h.Shown + h.Mark + h.Kind));
    }

    [Fact]
    public void Helper_agents_are_looked_through_with_their_conversation()
    {
        var chat = Made("a", "Shop", "Hello");
        var helpers = Path.Combine(root, "projects", "shop", "a", "subagents");
        Directory.CreateDirectory(helpers);
        File.WriteAllText(Path.Combine(helpers, "agent-1.jsonl"), Said("gh" + "p_" + Lots(36), 1) + "\n");
        var hit = Assert.Single(Look([chat], SecretMarks.New()).Hits);
        Assert.Equal(("a", "Shop"), (hit.Of?.Id, hit.Title));
        Assert.NotNull(hit.Chat.Helper);
    }

    [Fact]
    public void The_lines_of_a_private_key_can_be_numbered_and_it_is_still_the_same()
    {
        var key = Block("RSA PRIVATE" + " KEY", Lines("k"));
        var numbered = string.Join('\n', key.Split('\n').Select((l, i) => $"{i + 1,6}→{l}"));
        Assert.Single(Look([Made("a", "", key), Made("b", "", numbered), Made("c", "", key.Replace("\n", "\\n"))], SecretMarks.New()).Hits.Select(h => h.Mark).Distinct());
        Assert.Equal(2, Look([Made("a", "", key), Made("b", "", Block("RSA PRIVATE" + " KEY", Lines("other")))], SecretMarks.New()).Hits.Select(h => h.Mark).Distinct().Count());
    }

    [Fact]
    public void Stopping_ends_the_search()
    {
        using var stop = new CancellationTokenSource();
        var chats = Enumerable.Range(0, 50).Select(i => Made($"c{i}", "", "gh" + "p_" + Lots(36))).ToList();
        Assert.Throws<OperationCanceledException>(() => SecretSearch.Find([], chats, SecretMarks.New(), _ => stop.Cancel(), new Quiet(), stop.Token));
    }

    [Fact]
    public void What_is_harmless_is_known_again_and_its_file_doesnt_tell_the_secret()
    {
        var word = "R7" + Lots(10);
        var chat = Made("a", "", $"password = {word}");
        var store = new HarmlessSecrets(root);
        var marks = store.Load();
        Assert.False(File.Exists(Path.Combine(root, "harmless.json")));
        var mark = Assert.Single(Look([chat], marks).Hits).Mark;
        store.Change(marks, mark, true);
        var again = new HarmlessSecrets(root).Load();
        Assert.Equal([mark], again.Harmless);
        Assert.Equal(mark, Assert.Single(Look([chat], again).Hits).Mark);
        var saved = File.ReadAllText(Path.Combine(root, "harmless.json"));
        Assert.DoesNotContain(word, saved);
        // Not a hash that anybody could try words against.
        Assert.DoesNotContain(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(word)))[..32], saved);
        // Marks of a search with another key mean nothing here.
        Assert.Throws<GraftException>(() => store.Change(SecretMarks.New(), "x", true));
        store.Change(again, mark, false);
        Assert.Empty(store.Load().Harmless);
    }

    [Fact]
    public void A_file_of_marks_that_cant_be_read_is_never_written_over()
    {
        var file = Path.Combine(root, "harmless.json");
        File.WriteAllText(file, "{");
        var store = new HarmlessSecrets(root);
        Assert.Throws<GraftException>(() => store.Load());
        Assert.Throws<GraftException>(() => store.Change(SecretMarks.New(), "x", true));
        Assert.Equal("{", File.ReadAllText(file));
    }

    // The command.

    private (int Exit, string Said) Command(bool json = false, Provider app = Provider.Claude)
    {
        var said = new StringWriter();
        return (SecretsCommand.Run(root, [HomeOf(app)], json, said, null), said.ToString());
    }

    [Fact]
    public void The_command_shows_only_masked_ones_and_tells_scripts_what_it_found()
    {
        var chat = Made("0a1b2c3d-0000-4000-8000-000000000001", "", "Hello");
        Assert.Equal(SecretsCommand.Clean, Command().Exit);
        var token = "gh" + "p_" + Lots(36);
        Made(chat.Id, "", $"Use {token} \u001b[31m here", $"Again {token}");
        var (exit, said) = Command();
        Assert.Equal(SecretsCommand.Found, exit);
        Assert.Contains($"GitHub token: {token[..7]}******", said);
        Assert.Contains($"omnigraft chat claude {chat.Id}", said);
        Assert.Contains("prompt, 2 times", said);
        Assert.DoesNotContain(token[..8], said);
        Assert.DoesNotContain('\u001b', said);

        (exit, said) = Command(json: true);
        Assert.Equal(SecretsCommand.Found, exit);
        Assert.DoesNotContain(token[..8], said);
        using var read = JsonDocument.Parse(said);
        var secret = Assert.Single(read.RootElement.GetProperty("secrets").EnumerateArray());
        Assert.Equal(("github", 2), (secret.GetProperty("kind").GetString(), secret.GetProperty("places")[0].GetProperty("times").GetInt32()));

        var store = new HarmlessSecrets(root);
        var marks = store.Load();
        store.Change(marks, Assert.Single(Look([chat], marks).Hits).Mark, true);
        (exit, said) = Command();
        Assert.Equal(SecretsCommand.Clean, exit);
        Assert.Contains("1 marked as harmless", said);

        // When it isn't known what is harmless, everything is shown.
        File.WriteAllText(Path.Combine(root, "harmless.json"), "{");
        (exit, said) = Command();
        Assert.Equal(SecretsCommand.Found, exit);
        Assert.Contains("isn't known", said);
        Assert.Contains("\"harmless\": null", Command(json: true).Said);
    }

    [Fact]
    public void The_command_tells_scripts_when_not_everything_could_be_read()
    {
        var chat = Made("0a1b2c3d-0000-4000-8000-000000000002", "", "Hello");
        using (File.Open(chat.File, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var (exit, said) = Command();
            Assert.Equal(SecretsCommand.Incomplete, exit);
            Assert.Contains("1 file or folder couldn't be read", said);
        }
        Assert.Equal(SecretsCommand.Clean, Command().Exit);
    }
}
