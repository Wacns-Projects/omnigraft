using System.Text;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// What a title shows, that no kind is promised and never found, and what is searched beside the steps of a conversation.
public sealed partial class SecretsTests
{
    private static readonly string Weak = "Kx7mQ2vT" + "z9", Token = "gh" + "p_" + Lots(36);
    private static readonly string AwsId = "AK" + "IA" + Lots(16, Plain[26..]);

    /// No piece of a secret that is long enough to help somebody.
    private static void AssertNoPiece(string secret, string said, string about)
    {
        for (var i = 0; i + SecretTitles.Piece <= secret.Length; i++)
            Assert.False(said.Contains(secret.AsSpan(i, SecretTitles.Piece), StringComparison.OrdinalIgnoreCase), $"{about}: {secret} is in {said}");
    }

    [Fact]
    public void A_title_shows_only_what_is_surely_harmless()
    {
        var (long1, aws) = (Lots(40), Lots(38) + "/7");
        (string Title, string[] Hidden)[] titles =
        [
            ($"connect with DB_PASSWORD={Weak}&fLwPq8 please", [Weak, "fLwPq8"]), ($"connect with password: {Weak},fLwPq8}}x please", [Weak, "fLwPq8"]),
            ("password: Welc" + "ome2031! doesn’t work on the server", ["Welcome2031!"]), ("password: Kx7m&Q2vTz9f fails", ["Kx7m&Q2vTz9f"]), ("My password is hunt" + "ergatherer now", ["huntergatherer"]),
            ("the password “correct horse battery” fails", ["correct horse battery"]), ("huntergatherer is the password of the shop", ["huntergatherer"]), ("pw huntergatherer for the shop", ["huntergatherer"]), ("PASS=huntergatherer npm test", ["huntergatherer"]),
            ("mysql -phuntergatherer shop", ["huntergatherer"]), ("login: anna/huntergatherer fails", ["huntergatherer"]), ("Das Passwort huntergatherer geht nicht", ["huntergatherer"]),
            ($"look at postgres://shop:a#b/{Weak}@db.shop.net/x for me", [Weak]), ($"look at https://anna:{Weak}@shop.net please", [Weak]), ($"why does postgres://shop:{Weak[..7]}…", [Weak]),
            ($"Use {Token} here", [Token]), ($"Use {Token[..14]} here", [Token[4..14]]), ($"Use {Token[..9]}…", [Token[4..]]), ($"api_key = {long1} is refused", [long1]), ($"call it with Bearer {long1[..12]} now", [long1]),
            ($"{AwsId} {aws[..30]}…", [aws]), ($"Use {AwsId} {aws} here", [aws]), ($"-----BEGIN PRIVATE{" KEY"}----- {Lots(64)} {Lots(64, seed: "b")}", [Lots(64), Lots(64, seed: "b")]),
            ($"open https://hooks.slack" + $".com/services/T{Lots(8)}/B{Lots(8)}/{Lots(24)} now", [Lots(24)]), ($"why does https:\\/\\/a:{Weak}@shop.net fail", [Weak]), ($"token {123456789}:{Lots(35)} fails", [Lots(35)]),
            ($"curl https://shop.net/a?api_key={Lots(12)}&x=1", [Lots(12)]), ($"run it with --token {Lots(12, Small)} now", [Lots(12, Small)]),
        ];
        Assert.All(titles, t => Assert.All(t.Hidden, h => AssertNoPiece(h, SecretTitles.Clean(t.Title, []), t.Title)));
        foreach (var harmless in new[] { "Fix the search page of the shop", "Update to version 0.8.2 of OmniGraft", "Look at https://shop.net/help/start and README.md", "Why is the GitHub token refused?", "Count the tokens of each day", "Add 12 tests for C# 14", "Reset the password", "Schöne Grüße an das Café" })
            Assert.Equal(harmless, SecretTitles.Clean(harmless, []));
        Assert.Equal("Add a password ••••••", SecretTitles.Clean("Add a password field to the shop", []));
        Assert.Equal("Log in as anna with •••••• and check", SecretTitles.Clean("Log in as anna with huntergatherer and check", ["huntergatherer"]));
        // Hardly anything would be left.
        Assert.Equal("", SecretTitles.Clean(Token, []));
    }

    [Fact]
    public void Titles_are_cleaned_with_what_is_in_helpers_and_in_all_with_the_same_title()
    {
        var word = "kq7rt2" + "lm9xw";
        var title = $"Log in as anna with {word} and check the shop";
        var one = Made("a", title, "Hello", $"DB_PASSWORD={word}");
        Helping("a", Said(Token, 1));
        var branch = Made("b", title, $"Use {Token} here");
        var (hits, _) = Look([one, branch], SecretMarks.New());
        Assert.Equal(3, hits.Count);
        Assert.All(hits, h => AssertNoPiece(word, h.Title, "title"));
        Assert.All(hits, h => Assert.StartsWith("Log in as anna with", h.Title));
    }

    [Fact]
    public void After_a_stop_no_title_is_shown_of_what_wasnt_read_whole()
    {
        using var stop = new CancellationTokenSource();
        var chats = Enumerable.Range(0, 60).Select(i => Made($"c{i}", $"The same shop {i % 2}", Token)).Append(Made("z", "Another shop", Token)).ToList();
        var all = new List<SecretHit>();
        Assert.Throws<OperationCanceledException>(() => SecretSearch.Find([], chats, SecretMarks.New(), hits => { lock (all) all.AddRange(hits); }, new After(stop), stop.Token));
        Assert.All(all, h => Assert.True(h.Title is "" or "The same shop 0" or "The same shop 1" or "Another shop"));
        Assert.Contains(all, h => h.Title.Length == 0);
    }
    private sealed class After(CancellationTokenSource stop) : IProgress<double> { public void Report(double value) { if (value > 0.1) stop.Cancel(); } }

    // Every kind that the texts promise, in each form that is usual.

    private static (string Kind, string Value, string Name)[] Kinds() =>
    [
        .. Real().Where(r => r.Text.StartsWith("Use ")).Select(r => (r.Kind, r.Text[4..^8], "SHOP_VALUE")),
        ("jwt", Jwt(new { sub = "u1", exp = Later }), "SHOP_VALUE"), ("telegram", $"{Lots(9, Digits)}:AA{Lots(33)}", "SHOP_VALUE"), ("telegram", $"{Lots(9, Digits)}:{Lots(35)}", "TELEGRAM_BOT_TOKEN"),
        ("aws", Lots(38) + "/7", "aws_secret_access_key"), ("password", "R7" + Lots(10), "db_password"), ("password", "R7!x" + Lots(10), "DB_PASSWORD"), ("named-key", Lots(32), "shop_api_key"), ("named-key", Lots(32), "CLIENT_SECRET"),
        ("url-password", $"postgres://shop:{Lots(14)}@db.shop-hosting.net:5432/shop", "DATABASE_URL"), ("azure", $"DefaultEndpointsProtocol=https;AccountName=shop;Account" + $"Key={Lots(86)}==;EndpointSuffix=core.windows.net", "STORAGE"),
        // Keys of a maker behind the name of something else, and such as only have the beginning in common.
        ("sk", "sk" + "-kimi-" + Lots(32), "KIMI_API_KEY"), ("sk", "sk" + "-lf-3f9a1c7e-52bd-" + "4e08-9a6d-7c41e2b80f55", "api_key"), ("named-key", $"{Url64("{\"alg\":\"dir\",\"enc\":\"A256GCM\"}")}..{Lots(16)}.{Lots(300, seed: "c")}.{Lots(22)}", "refresh_token"),
    ];
    private static readonly (string Form, Func<string, string, string> Write)[] Forms =
    [
        (".env", (n, v) => $"PORT=80\n{n}={v}\nHOST=x"), (".env with quotes", (n, v) => $"export {n}=\"{v}\""), ("YAML", (n, v) => $"shop:\n  {n}: {v}\n  port: 80"), ("YAML with quotes", (n, v) => $"  {n}: '{v}'"),
        ("JSON", (n, v) => JsonSerializer.Serialize(new Dictionary<string, string> { [n] = v })), ("JSON with escaped slashes", (n, v) => $"{{\"{n}\":\"{v.Replace("/", "\\/")}\"}}"),
        ("JSON of .NET", (n, v) => $"{{\"{n}\":\"{v.Replace("+", "\\u002B").Replace("=", "\\u003d").Replace("&", "\\u0026")}\"}}"), ("JSON in JSON", (n, v) => JsonSerializer.Serialize(JsonSerializer.Serialize(new Dictionary<string, string> { [n] = v }))),
        ("header", (n, v) => $"X-{n.Replace('_', '-')}: {v}\r\nHost: shop.net"), ("command line", (n, v) => $"shop --{n.Replace('_', '-').ToLowerInvariant()} {v} --port 80"), ("command line with =", (n, v) => $"shop --{n.ToLowerInvariant()}='{v}'"),
        ("PowerShell", (n, v) => $"$env:{n} = \"{v}\""), ("address", (n, v) => $"https://shop.net/a?x=1&{n}={v}&y=2"),
    ];
    // Whole addresses and lines of settings aren't put into a header or another address, and the name of an AWS key has no other sign in it. The documentation says so.
    private static bool IsUsual(string kind, string form) => form switch
    {
        "header" or "address" => kind is not ("url-password" or "azure" or "slack-webhook" or "discord-webhook" or "aws"),
        "command line" => kind is not "aws",
        _ => true,
    };

    [Fact]
    public void Each_promised_kind_is_found_in_every_usual_form()
    {
        var kinds = Kinds();
        var missed = (from k in kinds from f in Forms where IsUsual(k.Kind, f.Form) let text = f.Write(k.Name, k.Value)
                      let found = SecretRules.In(SecretRules.Undone(text)).Select(m => m.Kind.Key).ToList() where found is not [var one] || one != k.Kind || !SecretRules.MayHold(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(text)))
                      select $"{k.Kind} as {f.Form}: {string.Join("+", found)}").ToList();
        // Keys behind the word Bearer, and what the command of AWS takes.
        foreach (var (kind, value, _) in kinds.Where(k => k.Kind is not ("password" or "aws" or "url-password" or "azure" or "slack-webhook" or "discord-webhook")))
            if (SecretRules.In($"curl -H 'Authorization: Bearer {value}' https://shop.net").Select(m => m.Kind.Key).ToList() is not [var one] || one != kind) missed.Add($"{kind} as Bearer");
        if (SecretRules.In($"aws configure set aws_secret_access_key {Lots(38)}/7").Count != 1) missed.Add("aws configure");
        var block = Block("OPENSSH PRIVATE" + " KEY", Lines("k"));
        foreach (var text in new[] { block, $"KEY=\"{block.Replace("\n", "\\n")}\"", JsonSerializer.Serialize(new { key = block }), JsonSerializer.Serialize(JsonSerializer.Serialize(new { key = block })), $"key: |\n  {block.Replace("\n", "\n  ")}", $"echo '{block}' > key" })
            if (SecretRules.In(SecretRules.Undone(text)).Select(m => m.Kind.Key).ToList() is not ["private-key"]) missed.Add($"private-key in {text[..8]}");
        Assert.True(missed.Count == 0, string.Join("\n", missed));
        Assert.Equal(SecretRules.Kinds.Select(k => k.Key).Append("private-key").Order().Distinct(), kinds.Select(k => k.Kind).Append("private-key").Order().Distinct());
    }

    [Fact]
    public void Names_that_only_begin_like_a_key_are_left_alone() => Assert.All(new[]
    {
        "sk-" + "loading-spinner-with-a-very-long-class-name-2", "class=\"sk-" + "folding-cube-container-wrapper-item-12 sk-child\"", "api_key = " + Jwt(new { sub = "u1", exp = Before }), "at 12:AA" + Lots(33), "id 123456789:AA" + Lots(12),
        "set password for user1234", "a non-password hunter1234x", "C:\\users\\u0041bc\\/x",
    }, text => Assert.Empty(SecretRules.In(SecretRules.Undone(text))));

    [Fact]
    public void A_key_at_the_end_of_a_sentence_is_whole() => Assert.Equal("sendgrid", Assert.Single(SecretRules.In($"It is S" + $"G.{Lots(22)}.{Lots(43, seed: "b")}.")).Kind.Key);

    // What is saved with a conversation.

    private void Helping(string id, params string[] lines)
    {
        var folder = Path.Combine(root, "projects", "shop", id, "subagents");
        Directory.CreateDirectory(folder);
        File.WriteAllLines(Path.Combine(folder, "agent-1.jsonl"), lines);
    }
    private static string Line(object line) => JsonSerializer.Serialize(line);
    private static void AssertOpens(SecretHit hit) => Assert.NotNull(ChatFiles.Step(hit.Chat, hit.Place));

    [Fact]
    public void Mentioned_files_long_output_and_older_helpers_are_looked_through_too()
    {
        var (key, other, third) = ("sk" + "_live_" + Lots(24), "gl" + "pat-" + Lots(20), "np" + "m_" + Lots(36));
        var chat = Made("a", "Shop", "Why does this fail?");
        File.AppendAllLines(chat.File,
        [
            Line(new { type = "attachment", uuid = "x1", timestamp = "2026-05-01T10:05:00Z", attachment = new { type = "file", filename = ".env", content = new { type = "text", file = new { filePath = ".env", content = $"PORT=80\nSTRIPE_KEY={key}" } } } }),
            Said("Go on", 6),
            Line(new { type = "user", uuid = "x2", isSidechain = true, timestamp = "2026-05-01T10:07:00Z", message = new { role = "user", content = $"It printed {Token}" } }),
            Line(new { type = "user", uuid = "x3", timestamp = "2026-05-01T10:08:00Z", toolUseResult = new { stdout = $"{third}" }, message = new { role = "user", content = new[] { new { type = "tool_result", tool_use_id = "t1", content = @"Too long. Saved to C:\x\tool-results\out1.txt" } } } }),
        ]);
        var results = Path.Combine(Path.ChangeExtension(chat.File, null), "tool-results");
        Directory.CreateDirectory(results);
        File.WriteAllText(Path.Combine(results, "out1.txt"), $"many lines\n{other}\n");
        var (hits, unread) = Look([chat], SecretMarks.New());
        Assert.Equal(0, unread);
        Assert.Equal(["github", "gitlab", "npm", "stripe"], hits.Select(h => h.Kind.Key).Order());
        Assert.All(hits, AssertOpens);
        Assert.Equal(["Why does this fail?", "Go on", "Too long.", "Too long."], new[] { "stripe", "github", "gitlab", "npm" }.Select(k => ChatFiles.Step(chat, hits.Single(h => h.Kind.Key == k).Place)!).Select(t => t.StartsWith("Too long.") ? "Too long." : t));
        Assert.Equal(("attached file", "long output", true), (hits.Single(h => h.Kind.Key == "stripe").Aside, hits.Single(h => h.Kind.Key == "gitlab").Aside, hits.Single(h => h.Kind.Key == "github").IsOfHelper));
        // What the conversation shows is told as that, and counted once.
        File.AppendAllLines(chat.File, [Line(new { type = "user", uuid = "x4", timestamp = "2026-05-01T10:09:00Z", toolUseResult = new { stdout = key }, message = new { role = "user", content = $"The key was {key}" } })]);
        Assert.Equal(("", 1), Look([chat], SecretMarks.New()).Hits.Single(h => h.Kind.Key == "stripe") is var shown ? (shown.Aside, shown.Times) : default);
    }

    [Fact]
    public void Damaged_and_unfinished_lines_are_searched_as_text_and_the_record_counts_as_unread()
    {
        var chat = Made("a", "Shop", "Hello");
        File.AppendAllText(chat.File, Said($"It was {Token}", 2)[..^2] + Said("More", 3) + "\n" + Said("Fine", 4) + "\n");
        var (hits, unread) = Look([chat], SecretMarks.New());
        Assert.Equal((1, "github"), (unread, Assert.Single(hits).Kind.Key));
        AssertOpens(hits[0]);

        File.Delete(chat.File);
        var cut = Made("b", "Shop 2", "Hello");
        File.AppendAllText(cut.File, Said($"It was {Token}", 2)[..^2]);
        // The app may just be writing it.
        Assert.Equal((1, 0), Look([cut], SecretMarks.New()) is var now ? (now.Hits.Count, now.Unread) : default);
        File.SetLastWriteTimeUtc(cut.File, DateTime.UtcNow.AddHours(-1));
        Assert.Equal((1, 1), Look([cut], SecretMarks.New()) is var later ? (later.Hits.Count, later.Unread) : default);
        File.Delete(cut.File);
        // Whole, and only the line break isn't there.
        var whole = Made("c", "Shop 3", "Hello");
        File.AppendAllText(whole.File, Said($"It was {Token}", 2));
        File.SetLastWriteTimeUtc(whole.File, DateTime.UtcNow.AddHours(-1));
        Assert.Equal((1, 0), Look([whole], SecretMarks.New()) is var last ? (last.Hits.Count, last.Unread) : default);
    }

    [Theory]
    [InlineData("{\"type\":\"event", 1), InlineData("{\"type\":\"event\"}", 0), InlineData("  \n ", 0)]
    public void A_record_that_was_cut_off_long_ago_counts_as_unread_whatever_its_last_line_holds(string last, int unread)
    {
        var chat = Made("a", "Shop", "Hello");
        File.AppendAllText(chat.File, last);
        // The app may just be writing it.
        Assert.Equal((0, 0), Look([chat], SecretMarks.New()) is var now ? (now.Hits.Count, now.Unread) : default);
        File.SetLastWriteTimeUtc(chat.File, DateTime.UtcNow.AddHours(-1));
        Assert.Equal((0, unread), Look([chat], SecretMarks.New()) is var later ? (later.Hits.Count, later.Unread) : default);
    }

    [Fact]
    public void Text_in_a_field_named_data_is_looked_at_and_a_picture_is_not()
    {
        // With what looks like a key in it.
        var picture = Convert.ToBase64String(Enumerable.Range(0, 3000).Select(i => (byte)(i * 7)).ToArray());
        foreach (var name in new[] { "data", "image_url" })
        {
            var chat = Made("a", "Shop", "Hello");
            File.AppendAllLines(chat.File, [JsonSerializer.Serialize(new { type = "x", its = new Dictionary<string, string> { [name] = $"/{Token}/{picture}" } })]);
            Assert.Empty(Look([chat], SecretMarks.New()).Hits);
            File.AppendAllLines(chat.File, [JsonSerializer.Serialize(new { type = "x", its = new Dictionary<string, string> { [name] = Token } })]);
            Assert.Equal("github", Assert.Single(Look([chat], SecretMarks.New()).Hits).Kind.Key);
        }
    }

    [Theory]
    [InlineData(@"C:\work\{0}\shop", false), InlineData(@"C:\work\shop\{0}", false), InlineData("/home/ann/{0}/shop", false), InlineData(@"C:\work\my shop", true), InlineData("/home/ann/shop", true)]
    public void A_folder_is_told_only_when_no_part_of_its_path_shows_a_key(string path, bool isTold)
    {
        var folder = string.Format(System.Globalization.CultureInfo.InvariantCulture, path, Token);
        var chat = Made("a", "Shop", $"Use {Token}") with { Folder = folder };
        Assert.Equal(isTold ? folder : "", Assert.Single(Look([chat], SecretMarks.New()).Hits).Folder);
        // Also a key that the conversation doesn't hold itself.
        var other = chat with { Folder = folder.Replace(Token, "np" + "m_" + Lots(36)) };
        Assert.Equal(isTold ? folder : "", Assert.Single(Look([other], SecretMarks.New()).Hits).Folder);
    }

    [Fact]
    public void Escapes_that_are_part_of_a_text_are_undone()
    {
        var key = Lots(42) + "+/" + Lots(42, seed: "b") + "==";
        foreach (var text in new[]
        {
            $"{{\"url\":\"postgres:\\/\\/shop:{Lots(14)}@db.shop.net\\/shop\"}}", $"{{\\\"url\\\":\\\"postgres:\\\\\\/\\\\\\/shop:{Lots(14)}@db.shop.net\\\\\\/shop\\\"}}",
            $"\"https:\\/\\/hooks.slack" + $".com\\/services\\/T{Lots(8)}\\/B{Lots(8)}\\/{Lots(24)}\"", ("\"Account" + $"Key={key}\"").Replace("+", "\\u002B").Replace("=", "\\u003d"),
        })
            Assert.Single(Look([Made("a", "Shop", text)], SecretMarks.New()).Hits);
        Assert.Equal(@"C:\users\ux and a+b=""c"" \n", SecretRules.Undone(@"C:\users\ux and a\u002Bb=\u0022c\u0022 \n"));
    }

    // What can't be read.

    [Fact]
    public void Folders_that_are_gone_are_told()
    {
        Made("0a1b2c3d-0000-4000-8000-000000000003", "", "Hello");
        (int Exit, string Said) Run(bool json, params Account[] accounts)
        {
            var said = new StringWriter();
            return (SecretsCommand.Run(root, accounts, json, said, null), said.ToString());
        }
        var gone = new TokenPlace(Provider.Claude, "old PC", Path.Combine(root, "gone")).ToAccount();
        Assert.Equal(SecretsCommand.Incomplete, Run(false, Home, gone).Exit);
        Assert.Contains("The folder of old PC can't be found now.", Run(false, Home, gone).Said);
        Assert.Equal(SecretsCommand.Clean, Run(false, Home).Exit);
    }

    // By chance.

    /// A made-up key or password, and how it is written: with the beginning its maker gives it, or behind a name. Only the drawn part is secret, as the beginning is always the same.
    internal static (string Written, string Secret) Drawn(Random random)
    {
        string Any(int length, string of) => new(random.GetItems<char>(of, length));
        const string signs = "!#$%&*+,-./:;<=>?@^_|~)]}";
        string Pick(params string[] from) => from[random.Next(from.Length)];
        // One of each, as weak passwords that nothing names can't be told from a word.
        string Password() => string.Concat(random.GetItems<char>(Plain + signs, random.Next(4, 14)).Concat(Any(2, Digits)).Concat(Any(2, Plain[26..52])).Concat(Any(2, Small)).OrderBy(_ => random.Next()));
        switch (random.Next(6))
        {
            case 0: var key = Any(36, Plain); return (Pick("gh" + "p_", "np" + "m_", "sk" + "-", "xai" + "-", "sk" + "-kimi-") + key, key);
            case 1: var word = Password(); return ($"{Pick("password", "DB_PASSWORD", "passwd", "pwd", "Passwort", "--password", "user password")}{Pick(": ", "=", " = ", " ", " is ", ":")}{word}", word);
            case 2: var weak = Any(random.Next(6, 14), Small); return ($"{Pick("password", "pw", "Password", "passphrase")}{Pick(": ", "=", " ", " is ", ": \"")}{weak}", weak);
            case 3: var its = Password().Replace("@", ""); return ($"{Pick("postgres", "https", "mongodb+srv")}://{Pick("anna", "shop")}:{its}@db.shop-hosting.net/shop", its);
            case 4: var aws = Any(38, Plain) + "/7"; return ($"AK{"IA"}{Any(16, Plain[26..])} {aws}", aws);
            default: var long1 = Any(32, Plain); return ($"{Pick("api_key", "SHOP_API_KEY", "client_secret", "access_token", "Bearer")}{Pick(": ", "=", " = ", " ")}{long1}", long1);
        }
    }
    private static readonly string[] Around = ["Fix the shop", "why does", "please", "look at", "fails", "on the server", "and", "the total is wrong", "again.", "with", "Hello,", "(see above)", "deploy", "–", "in the test"];
    internal static string AmongWords(Random random, params string[] written) =>
        string.Join(' ', written.SelectMany(w => random.GetItems(Around, random.Next(0, 4)).Append(w)).Concat(random.GetItems(Around, random.Next(0, 5))));
    /// As the lists of the apps cut a title.
    internal static string Cut(string title, Random random) => title.Length > 40 && random.Next(4) == 0 ? title[..random.Next(30, title.Length)] + "…" : title;

    [Theory]
    [InlineData(Provider.Claude)]
    [InlineData(Provider.Kimi)]
    [InlineData(Provider.Grok)]
    public void By_chance_no_piece_of_a_secret_is_ever_told(Provider app)
    {
        var random = new Random(20261228);
        var (leaks, titles) = (new List<string>(), 0);
        for (var round = 0; round < 40; round++)
        {
            var secrets = new List<string>();
            for (var i = 0; i < 25; i++)
            {
                var drawn = Enumerable.Range(0, 3).Select(_ => Drawn(random)).ToList();
                secrets.AddRange(drawn.Select(d => d.Secret));
                // A find that is certain, so that there is a row with this title.
                Session(app, i, Cut(AmongWords(random, drawn[0].Written, drawn[1].Written), random), AmongWords(random, drawn[1].Written, drawn[2].Written), "gh" + "p_" + new string(random.GetItems<char>(Plain, 36)));
                var others = "gh" + "p_" + new string(random.GetItems<char>(Plain, 36));
                if (i % 5 > 0) continue;
                if (app == Provider.Claude) Helping(SessionId(i), Said(others, 1));
                else if (app == Provider.Kimi) Put(KimiSays(others) + "\n", SessionOf(i), "agents", "agent-0", "wire.jsonl");
                // Saved in pieces, as a reply is.
                else File.AppendAllLines(Path.Combine(SessionOf(i), "updates.jsonl"), [GrokSays(drawn[2].Written[..3]), GrokSays(drawn[2].Written[3..]), GrokSays(" " + others[..9]), GrokSays(others[9..])]);
            }
            var (exit, said) = Command(app: app);
            Assert.Equal(SecretsCommand.Found, exit);
            // JSON has its own way to write some signs.
            using var json = JsonDocument.Parse(Command(json: true, app).Said);
            var told = said + string.Join('\n', json.RootElement.GetProperty("secrets").EnumerateArray().SelectMany(s => s.GetProperty("places").EnumerateArray().Select(p => $"{s.GetProperty("shown")} {p.GetProperty("title")} {p.GetProperty("folder")}")));
            titles += told.Split('\n').Count(l => l.Contains(": Fix the shop", StringComparison.Ordinal));
            foreach (var secret in secrets)
                for (var i = 0; i + SecretTitles.Piece <= secret.Length; i++)
                    if (told.Contains(secret.Substring(i, SecretTitles.Piece), StringComparison.Ordinal)) { leaks.Add($"{secret}: {told.Split('\n').First(l => l.Contains(secret.Substring(i, SecretTitles.Piece)))}"); break; }
            Directory.Delete(Path.Combine(root, app == Provider.Claude ? "projects" : "sessions"), true);
        }
        // Or this would be so because no title is shown at all.
        Assert.InRange(titles, 20, int.MaxValue);
        Assert.True(leaks.Count == 0, $"{leaks.Count} leaks\n{string.Join('\n', leaks.Take(20))}");
    }
}
