using System.Buffers;
using System.Buffers.Text;
using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>A kind of key or password. Company is the name of the one it belongs to, or "".</summary>
public sealed record SecretKind(string Key, string Company = "")
{
    /// For people.
    public string Name => Key switch
    {
        "anthropic" or "openrouter" or "openai" or "xai" or "google" or "sendgrid" => Phrase.Of($"{Company} API key"),
        "sk" => Phrase.Of("API key that begins with sk-"),
        "stripe" => Phrase.Of($"{Company} live key"),
        "slack-webhook" or "discord-webhook" => Phrase.Of($"{Company} webhook address"),
        "telegram" => Phrase.Of($"{Company} bot token"),
        "vault" => Phrase.Of("HashiCorp Vault token"),
        "azure" => Phrase.Of("Azure access key"),
        "aws" => Phrase.Of($"{Company} secret access key"),
        "jwt" => Phrase.Of("Sign-in token (JWT)"),
        "private-key" => Phrase.Of("Private key"),
        "url-password" => Phrase.Of("Password in an address"),
        "password" => Phrase.Of("Password"),
        "named-key" => Phrase.Of("Key or token named as such"),
        _ => Phrase.Of($"{Company} token"),
    };
}

/// <summary>Where a secret is in a text. Value is the part that has to stay secret, and Shown all that anybody may see of it. What comes next is looked at from Next.</summary>
internal readonly record struct SecretMatch(SecretKind Kind, Range Value, string Shown, int Next);

/// <summary>Finds keys and passwords by the way they look. Few false alarms count more here than finding everything. Each rule takes a run of allowed
/// characters of limited length after a fixed beginning, and never goes back, so no text can make it slow.</summary>
internal static class SecretRules
{
    /// What stands for the hidden part. Always as long, because the length tells something too.
    public const string Dots = "••••••";

    private const string Digits = "0123456789", Letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
    private static readonly SearchValues<char>
        Plain = SearchValues.Create(Letters + Digits), Hex = SearchValues.Create(Digits + "abcdefABCDEF"), Word = SearchValues.Create(Letters + Digits + "_"),
        Dashed = SearchValues.Create(Letters + Digits + "_-"), Dotted = SearchValues.Create(Letters + Digits + "_-."), Base64 = SearchValues.Create(Letters + Digits + "+/="),
        Path = SearchValues.Create(Letters + Digits + "_-/"), Telegram = SearchValues.Create(Letters + Digits + "_-:"), Loose = SearchValues.Create(Letters + Digits + "_-.+/=~"),
        Space = SearchValues.Create(" \t");

    /// Begins with one of Starts, and goes on with Least to Most of these characters. Shows says how many of them may be seen.
    private sealed record Rule(SecretKind Kind, string[] Starts, SearchValues<char> Of, int Least, int Most)
    {
        public int Shows { get; init; } = 3;
        /// Whether it has the parts of one. What has them and doesn't fit is an example, or one that is no longer of use.
        public Func<string, bool> HasParts { get; init; } = _ => true;
        public Func<string, bool> Fits { get; init; } = body => !LooksMadeUp(body);
    }

    private static Rule Token(string key, string company, string starts, SearchValues<char> of, int least, int most) => new(new(key, company), starts.Split(' '), of, least, most);

    /// The beginnings are from what the makers publish, whose page is above each group. Where they give no length, it is one that nothing else has.
    private static readonly Rule[] Tokens =
    [
        // platform.claude.com/docs/en/api/admin-api, platform.openai.com/docs/api-reference/admin-api-keys, openrouter.ai/docs, docs.x.ai, huggingface.co/docs/hub/security-tokens
        Token("anthropic", "Anthropic", "sk-ant-", Dashed, 40, 250),
        Token("openrouter", "OpenRouter", "sk-or-v1-", Hex, 64, 64),
        Token("openai", "OpenAI", "sk-proj- sk-svcacct- sk-admin-", Dashed, 40, 250),
        // Several AI services give out keys like this, some with their own name after it.
        Token("sk", "", "sk-", Dashed, 32, 200) with { Fits = its => !LooksMadeUp(its) && !IsWords(its) && its.Count(char.IsAsciiDigit) > 2 },
        Token("xai", "xAI", "xai-", Plain, 40, 120),
        Token("huggingface", "Hugging Face", "hf_oauth_ hf_", Plain, 30, 100),
        // docs.cloud.google.com/docs/authentication/api-keys
        Token("google", "Google", "AIza", Dashed, 35, 35),
        // docs.github.com/en/authentication/keeping-your-account-and-data-secure/about-authentication-to-github
        Token("github", "GitHub", "ghp_ gho_ ghu_ ghr_", Plain, 36, 251),
        Token("github", "GitHub", "ghs_", Dotted, 36, 2000),
        Token("github", "GitHub", "github_pat_", Word, 40, 251),
        // docs.gitlab.com/security/tokens
        Token("gitlab", "GitLab", "glpat- gloas- gldt- glrt- glrtr- glcbt- glptt- glft- glimt- glagent- glwt- glsoat- glffct-", Dotted, 20, 300),
        // docs.npmjs.com/about-access-tokens, docs.pypi.org/api
        Token("npm", "npm", "npm_", Plain, 36, 36),
        Token("pypi", "PyPI", "pypi-", Dashed, 85, 1000),
        // docs.stripe.com/keys. Those for tests and those that may be public aren't secret.
        Token("stripe", "Stripe", "sk_live_ rk_live_ sk_org_live_", Word, 20, 250),
        // docs.slack.dev/authentication/tokens, docs.slack.dev/messaging/sending-messages-using-incoming-webhooks
        Token("slack", "Slack", "xoxb- xoxp- xapp- xwfp- xoxe.xapp- xoxe.xoxp-", Dashed, 24, 400),
        Token("slack-webhook", "Slack", "hooks.slack.com/services/", Path, 30, 100) with { Shows = 0 },
        // docs.discord.com/developers/resources/webhook, core.telegram.org/bots/api. A token of Telegram by itself is found by IsBot and InBot.
        Token("discord-webhook", "Discord", "discord.com/api/webhooks/ discordapp.com/api/webhooks/", Path, 60, 150) with { Shows = 0, Fits = its => its.IndexOf('/') is > 10 and var cut && !LooksMadeUp(its[(cut + 1)..]) },
        Token("telegram", "Telegram", "api.telegram.org/bot", Telegram, 38, 70) with { Shows = 0, Fits = its => its.IndexOf(':') is >= 6 and <= 14 and var cut && !LooksMadeUp(its[(cut + 1)..]) },
        // developers.cloudflare.com/fundamentals/api/get-started/token-formats, vercel.com/changelog, docs.sentry.io/account/auth-tokens
        Token("cloudflare", "Cloudflare", "cfk_ cfut_ cfat_", Plain, 40, 64),
        Token("vercel", "Vercel", "vcp_ vci_ vca_ vcr_ vck_", Plain, 24, 100),
        Token("sentry", "Sentry", "sntryu_", Hex, 64, 64),
        Token("sentry", "Sentry", "sntrys_ sntrym_", SearchValues.Create(Letters + Digits + "+/=_-"), 60, 1000),
        // developer.hashicorp.com/vault/docs/concepts/tokens, www.twilio.com/docs/sendgrid
        Token("vault", "", "hvs. hvb. hvr.", Dashed, 24, 400),
        Token("sendgrid", "SendGrid", "SG.", Dotted, 66, 66) with { HasParts = its => its[22] == '.' },
        // learn.microsoft.com/azure/storage/common/storage-configure-connection-string. The well-known key of the emulator is in it.
        Token("azure", "Microsoft Azure", "AccountKey=", Base64, 88, 88) with { Shows = 0, Fits = its => its.EndsWith("==") && !its.StartsWith("Eby8vdM02xNO") && !LooksMadeUp(its) },
        Token("azure", "Microsoft Azure", "SharedAccessKey=", Base64, 44, 44) with { Shows = 0, Fits = its => its.EndsWith('=') && !LooksMadeUp(its) },
        // www.rfc-editor.org/rfc/rfc7519
        Token("jwt", "", "eyJ", Dotted, 60, 8000) with { Shows = 0, HasParts = its => its.Count(c => c == '.') == 2, Fits = StillSignsIn },
    ];

    private static readonly SecretKind
        Aws = new("aws", "AWS"), Block = new("private-key"), InAddress = new("url-password"),
        Password = new("password"), Named = new("named-key"), Bot = Tokens.First(t => t.Kind.Key == "telegram").Kind;

    /// All kinds, for the help and the tests.
    public static IReadOnlyList<SecretKind> Kinds { get; } = [.. Tokens.Select(t => t.Kind).Append(Aws).Append(Block).Append(InAddress).Append(Password).Append(Named).DistinctBy(k => k.Key)];

    private const string BlockStart = "-----BEGIN ", Address = "://", AwsId = "AKIA", BotSecret = ":AA";
    private static readonly string[] Passwords = ["password", "passwd", "passphrase", "pwd"], AwsNames = ["secret_access_key", "secretaccesskey"],
        Keys = ["api_key", "apikey", "api-key", "secret_key", "secretkey", "secret-key", "secret", "access_token", "accesstoken", "access-token", "auth_token", "authtoken", "auth-token",
            "refresh_token", "refreshtoken", "refresh-token", "bot_token", "bottoken", "bot-token", "private_token", "private-token", "storage_key", "bearer"];

    private delegate SecretMatch? Look(string text, int at, int after);

    /// Those with the longest beginning first, so that the maker's own comes before one that several have.
    private static readonly (string Start, StringComparison How, Look Look)[] All =
    [
        .. Tokens.SelectMany(t => t.Starts.Select(s => (s, StringComparison.Ordinal, (Look)((text, at, after) => InToken(t, s, text, at, after))))).OrderByDescending(t => t.s.Length),
        (BlockStart, StringComparison.Ordinal, InBlock), (Address, StringComparison.Ordinal, InUrl), (AwsId, StringComparison.Ordinal, BesideId), (BotSecret, StringComparison.Ordinal, InBot),
        .. AwsNames.Select(n => (n, StringComparison.OrdinalIgnoreCase, (Look)((text, at, after) => AfterName(text, at, after, Aws)))),
        .. Passwords.Select(n => (n, StringComparison.OrdinalIgnoreCase, (Look)((text, at, after) => AfterName(text, at, after, Password)))),
        .. Keys.Select(n => (n, StringComparison.OrdinalIgnoreCase, (Look)((text, at, after) => AfterName(text, at, after, Named)))),
    ];
    private static readonly ILookup<char, (string Start, StringComparison How, Look Look)> ByLetter = All.ToLookup(a => char.ToLowerInvariant(a.Start[0]));
    private static readonly SearchValues<string> Starts = SearchValues.Create([.. All.Select(a => a.Start)], StringComparison.OrdinalIgnoreCase);
    private static readonly int LongestStart = All.Max(a => a.Start.Length);

    public static List<SecretMatch> In(string text)
    {
        var found = new List<SecretMatch>();
        for (var from = 0; from < text.Length && text.AsSpan(from).IndexOfAny(Starts) is >= 0 and var next;)
        {
            var at = from + next;
            from = at + 1;
            foreach (var (start, how, look) in ByLetter[char.ToLowerInvariant(text[at])])
                if (string.Compare(text, at, start, 0, start.Length, how) == 0 && look(text, at, at + start.Length) is { } match)
                {
                    found.Add(match);
                    from = Math.Max(from, match.Next);
                    break;
                }
        }
        return found;
    }

    /// The text with every secret that is found hidden.
    public static string Masked(string text)
    {
        var (shown, from) = (new StringBuilder(), 0);
        foreach (var match in In(text))
        {
            var (start, length) = match.Value.GetOffsetAndLength(text.Length);
            if (start < from) continue;
            shown.Append(Between(from, start)).Append(Dots);
            from = start + length;
        }
        return from == 0 ? text : shown.Append(Between(from, text.Length)).ToString();

        // One find can hide another that began in it and goes on behind it.
        string Between(int from, int to) => from == 0 || from == to ? text[from..to] : Masked(text[from..to]);
    }

    /// What two finds of one secret have in common. The lines of a private key can be numbered, indented or have \n between them.
    public static string Same(SecretKind kind, string value)
    {
        const int leastLine = 20;
        if (kind != Block) return value;
        var key = new StringBuilder();
        var body = value.Replace("\\n", "\n").Replace("\\r", "\r").AsSpan();
        for (var i = 0; i < body.Length;)
        {
            var run = Run(body[i..], Base64, body.Length);
            if (run >= leastLine) key.Append(body.Slice(i, run));
            i += run + 1;
        }
        return key.ToString();
    }

    /// The beginnings by which the makers' own keys are known.
    internal static IEnumerable<string> Beginnings => Tokens.SelectMany(t => t.Starts);

    /// <summary>JSON that is itself a text can still have a slash with a backslash before it, or a character as its number. Nothing is found in such a text, so it is searched as it was meant.</summary>
    public static string Undone(string text)
    {
        if (!text.Contains("\\/") && !text.Contains("\\u")) return text;
        var (its, from) = (new StringBuilder(text.Length), 0);
        while (text.AsSpan(from).IndexOf('\\') is >= 0 and var next)
        {
            its.Append(text, from, next);
            var at = from + next;
            var end = at + 1;
            // JSON in JSON in JSON has several.
            while (end < text.Length && text[end] == '\\') end++;
            if (end < text.Length && text[end] == '/') { its.Append('/'); from = end + 1; }
            else if (end + 4 < text.Length && text[end] == 'u' && ushort.TryParse(text.AsSpan(end + 1, 4), System.Globalization.NumberStyles.AllowHexSpecifier, null, out var code) && code is >= ' ' and < 127 or '\n' or '\r' or '\t')
            {
                its.Append((char)code);
                from = end + 5;
            }
            else { its.Append(text, at, end - at); from = end; }
        }
        return its.Append(text, from, text.Length - from).ToString();
    }

    /// Whether a line of a file can have one, from its bytes. It may be wrong the other way round.
    public static bool MayHold(ReadOnlySpan<byte> line)
    {
        const int block = 8192;
        var whole = line;
        var chars = ArrayPool<char>.Shared.Rent(block);
        try
        {
            while (true)
            {
                var now = Math.Min(block, line.Length);
                // Each byte becomes one character, which is right for plain letters.
                Encoding.Latin1.GetChars(line[..now], chars);
                if (chars.AsSpan(0, now).ContainsAny(Starts)) return true;
                if (now == line.Length) break;
                line = line[(now - LongestStart + 1)..];
            }
        }
        finally { ArrayPool<char>.Shared.Return(chars); }
        // JSON is allowed to write a slash with a backslash, and any character as its number.
        if (whole.IndexOf("\\/"u8) >= 0) return true;
        while (whole.IndexOf("\\u"u8) is >= 0 and var at)
        {
            whole = whole[(at + 2)..];
            if (whole.Length >= 4 && Utf8Parser.TryParse(whole[..4], out ushort code, out var read, 'x') && read == 4 && code is > ' ' and < 127 and not ('<' or '>' or '&' or '\'' or '"' or '`')) return true;
        }
        return false;
    }

    // The rules.

    private static SecretMatch? InToken(Rule rule, string start, string text, int at, int after)
    {
        if (BodyOf(rule, text, at, after) is not { } body || !rule.Fits(body)) return null;
        var end = after + body.Length;
        return new(rule.Kind, at..end, start + body[..rule.Shows] + Dots, end);
    }

    /// What comes after the beginning, when it is as long as it should be and has the right parts.
    private static string? BodyOf(Rule rule, string text, int at, int after)
    {
        const int dots = 3;
        if (!BeginsHere(text, at)) return null;
        var end = after + Run(text.AsSpan(after), rule.Of, rule.Most + dots + 1);
        if (end < text.Length && text[end] == '_') return null;
        // At the end of a sentence.
        while (end > after && text[end - 1] == '.') end--;
        // A longer one is something else, such as a picture as text.
        if (end - after > rule.Most || end - after < rule.Least) return null;
        var body = text[after..end];
        return rule.HasParts(body) ? body : null;
    }

    /// The number of a bot, and what it signs in with. Those that BotFather gives out go on with AA, which makes them known without a name.
    private static SecretMatch? InBot(string text, int at, int after)
    {
        const int longest = 60;
        var from = at;
        while (from > 0 && at - from <= 14 && char.IsAsciiDigit(text[from - 1])) from--;
        if (!BeginsHere(text, from) && !text.AsSpan(0, from).EndsWith("bot")) return null;
        var end = at + 1 + Run(text.AsSpan(at + 1), Dashed, longest);
        return IsBot(text[from..end]) ? new(Bot, from..end, Dots, end) : null;
    }

    private static bool IsBot(string value) => value.IndexOf(':') is >= 6 and <= 14 and var cut && !value.AsSpan(0, cut).ContainsAnyExceptInRange('0', '9')
        && value.Length - cut - 1 is >= 30 and <= 50 && Run(value.AsSpan(cut + 1), Dashed, 60) == value.Length - cut - 1 && !LooksMadeUp(value[(cut + 1)..]);

    /// Not in the middle of a word. A line break can be written as \n there.
    private static bool BeginsHere(string text, int at) =>
        at == 0 || !(char.IsAsciiLetterOrDigit(text[at - 1]) || text[at - 1] is '_' or '-') || at > 1 && text[at - 2] == '\\' && text[at - 1] is 'n' or 'r' or 't';

    private static int Run(ReadOnlySpan<char> text, SearchValues<char> of, int most)
    {
        text = text[..Math.Min(most, text.Length)];
        return text.IndexOfAnyExcept(of) is >= 0 and var end ? end : text.Length;
    }

    private static SecretMatch? InBlock(string text, int at, int after)
    {
        const int longestLabel = 40, longest = 16_000, soon = 400, leastRun = 40;
        var label = text.AsSpan(after, Math.Min(longestLabel, text.Length - after));
        if (label.IndexOf("-----") is not (> 0 and var ends) || !label[..ends].Contains("PRIVATE KEY", StringComparison.Ordinal)) return null;
        var begin = after + ends + 5;
        var body = text.AsSpan(begin, Math.Min(longest, text.Length - begin));
        if (body.IndexOf("-----END") is >= 0 and var close) body = body[..close];
        // Two blocks can follow each other when the end of the first was cut off.
        else if (body.IndexOf(BlockStart) is >= 0 and var other) body = body[..other];
        for (var i = 0; i < Math.Min(soon, body.Length);)
        {
            var run = Run(body[i..], Base64, longest);
            // Real ones have long rows of the same letter, so only dots or crosses in place of a key are left out.
            if (run >= leastRun) return body.Slice(i, leastRun).ToArray().Distinct().Count() < 9 ? null : new(Block, begin..(begin + body.Length), $"{BlockStart}{label[..ends]}-----{Dots}", begin + body.Length);
            i += run + 1;
        }
        return null;
    }

    private static SecretMatch? InUrl(string text, int at, int after)
    {
        const int longest = 400, longestScheme = 20;
        var from = at;
        while (from > 0 && at - from < longestScheme && (char.IsAsciiLetterOrDigit(text[from - 1]) || text[from - 1] is '+' or '-' or '.')) from--;
        if (at - from < 2) return null;
        var rest = text.AsSpan(after, Math.Min(longest, text.Length - after));
        if (rest.IndexOfAny(" \t\r\n\"'<>/?#\\`,") is >= 0 and var end) rest = rest[..end];
        if (rest.LastIndexOf('@') is not (> 0 and var cut) || rest[..cut].IndexOf(':') is not (>= 0 and var colon)) return null;
        var (user, value, host) = (rest[..colon].ToString(), rest[(colon + 1)..cut].ToString(), rest[(cut + 1)..].ToString());
        if (host.IndexOf(':') is >= 0 and var port) host = host[..port];
        // Only one on this PC or in a container, or of an example, can be reached by such a name.
        if (!host.Contains('.') || host.StartsWith("127.") || host == "0.0.0.0" || host.Contains("example", StringComparison.OrdinalIgnoreCase)) return null;
        if (value.Equals(user, StringComparison.OrdinalIgnoreCase) || !IsPassword(value, quoted: true)) return null;
        var start = after + colon + 1;
        if (IsOfMaker(text, start)) return null;
        return new(InAddress, start..(start + value.Length), $"{text[from..at]}{Address}{Dots}", start + value.Length);
    }

    /// The ID isn't secret, but the secret stands close to it in the file AWS gives out.
    private static SecretMatch? BesideId(string text, int at, int after)
    {
        const int restOfId = 16, near = 160, length = 40;
        if (!BeginsHere(text, at) || Run(text.AsSpan(after), Plain, restOfId + 1) != restOfId) return null;
        for (var i = after + restOfId; i < Math.Min(text.Length, after + restOfId + near);)
        {
            var run = Run(text.AsSpan(i), Base64, 200);
            if (run == length && IsAwsSecret(text.Substring(i, run))) return new(Aws, i..(i + run), text[at..(after + 3)] + Dots, i + run);
            // An equals sign before the value belongs to its name.
            i += run > length && text.AsSpan(i, run).IndexOf('=') is >= 0 and var sign && sign < run - 1 ? sign + 1 : run + 1;
        }
        return null;
    }

    private static bool IsAwsSecret(string value) => value.Any(char.IsAsciiLetterUpper) && value.Any(char.IsAsciiLetterLower) && value.Any(char.IsAsciiDigit) && !value.Contains('=') && !LooksMadeUp(value) && !HasExampleWord(value);

    private static SecretMatch? AfterName(string text, int at, int after, SecretKind kind)
    {
        if (ValueAt(text, at, after) is not { } where) return null;
        var value = text[where];
        // The rule of its maker knows better whether it is one.
        if (IsOfMaker(text, where.Start.Value)) return null;
        if (kind == Named && IsBot(value)) return new(Bot, where, Dots, where.End.Value);
        var quoted = text[where.Start.Value - 1] is '"' or '\'' or '`';
        var fits = kind == Password ? IsPassword(value, quoted) : kind == Aws ? value.Length == 40 && IsAwsSecret(value) : IsKey(value);
        return fits ? new(kind, where, Dots, where.End.Value) : null;
    }

    /// What is given to a name: name = value, "name": "value", --name value, or Bearer value. Null when nothing is, such as in password_hash.
    private static Range? ValueAt(string text, int at, int after)
    {
        const int longest = 2100, spaces = 4, longestOption = 40;
        var i = after;
        bool Skip(char c) { if (i >= text.Length || text[i] != c) return false; i++; return true; }
        void SkipSpaces() => i += Run(text.AsSpan(i), Space, spaces);
        // JSON that is in a text has a backslash before each quote.
        bool SkipQuote(out char quote)
        {
            quote = '\0';
            var next = i < text.Length && text[i] == '\\' ? i + 1 : i;
            if (next >= text.Length || text[next] is not ('"' or '\'' or '`')) return false;
            (quote, i) = (text[next], next + 1);
            return true;
        }

        // Such as --password or --db-password, or -Password in PowerShell.
        var word = at;
        while (word > 0 && at - word < longestOption && (char.IsAsciiLetterOrDigit(text[word - 1]) || text[word - 1] is '-' or '_')) word--;
        // The command of AWS that saves a key has its name without a sign: aws configure set <name> <value>.
        var isOption = word < at && text[word] == '-' || at - word == 4 && text.AsSpan(Math.Max(0, word - 4), Math.Min(4, word)).SequenceEqual("set ");
        var isBearer = string.Compare(text, at, "bearer", 0, 6, StringComparison.OrdinalIgnoreCase) == 0;
        SkipQuote(out _);
        var before = i;
        SkipSpaces();
        if (Skip(':')) Skip('=');
        else if (Skip('=')) { if (Skip('=')) return null; Skip('>'); }
        else if (!(isOption || isBearer) || i == before) return null;
        SkipSpaces();
        SkipQuote(out var quoted);
        var rest = text.AsSpan(i, Math.Min(longest, text.Length - i));
        var end = quoted != '\0' ? rest.IndexOfAny(quoted, '\r', '\n') : rest.IndexOfAny(" \t\r\n\"'`,;<>&|)]}");
        if (end < 0) end = rest.Length;
        if (end > 0 && quoted != '\0' && rest[end - 1] == '\\') end--;
        // At the end of a sentence.
        while (quoted == '\0' && end > 0 && rest[end - 1] is '.' or ':') end--;
        return end == 0 ? null : i..(i + end);
    }

    /// Whether a rule of a maker knows what is there, also when that isn't one that counts.
    private static bool IsOfMaker(string text, int at)
    {
        foreach (var token in Tokens)
            foreach (var start in token.Starts)
                if (string.CompareOrdinal(text, at, start, 0, start.Length) == 0 && BodyOf(token, text, at, at + start.Length) is not null) return true;
        return string.CompareOrdinal(text, at, BlockStart, 0, BlockStart.Length) == 0;
    }

    /// Of a value that is called a password. Most that are written down are examples, names of something else, or code.
    private static bool IsPassword(string value, bool quoted)
    {
        if (value.Length is < 8 or > 128 || !value.Any(char.IsAsciiDigit) || !value.Any(char.IsLetter)) return false;
        if (value[0] is '$' or '%' or '{' or '[' or '<' or '(' or '/' or '\\' or '~' or '.' or '@' or '&' || value.Length > 2 && value[1] == ':' && value[2] is '\\' or '/') return false;
        if (value.Any(char.IsWhiteSpace) || value.Any(char.IsControl) || value.Contains('•') || value.Contains('…')) return false;
        if (value.Contains("${") || value.Contains("{{") || value.Contains("$(") || value.Contains("**") || value.Contains("..") || value.Contains("://")) return false;
        // Without quotes it can be code: a call, a field, or a name with parts.
        if (!quoted && (value.AsSpan().ContainsAny("()[]{}\\") || value.Contains('.') && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_'))) return false;
        return !HasExampleWord(value) && !LooksMadeUp(value) && !IsWords(value);
    }

    private static bool IsKey(string value) => value.Length is >= 20 and <= 2000 && Run(value, Loose, value.Length) == value.Length && value.Any(char.IsAsciiDigit) && value.Any(char.IsAsciiLetter)
        && !(value.Contains('/') && !(value.Any(char.IsAsciiLetterUpper) && value.Any(char.IsAsciiLetterLower))) && value[0] is not ('/' or '.' or '~')
        && !HasExampleWord(value) && !LooksMadeUp(value) && !IsWords(value);

    /// Such as my-long-token-name-2: long parts of nothing but small letters, and hardly a digit.
    private static bool IsWords(string value)
    {
        var (small, longest) = (0, 0);
        foreach (var c in value) longest = Math.Max(longest, small = char.IsAsciiLetterLower(c) ? small + 1 : 0);
        return longest >= (value.Length > 100 ? 16 : 9) || value.Count(char.IsAsciiDigit) < 3 && value.AsSpan().ContainsAny("-_.") && value.Length >= 16 && !value.Any(char.IsAsciiLetterUpper);
    }

    private static readonly SearchValues<string> Examples = SearchValues.Create(
        ["password", "passwd", "passwort", "passphrase", "passw0rd", "p@ss", "p4ss", "pass1", "pwd", "secret", "s3cret", "s3cr3t", "example", "sample", "changeme", "change-me", "change_me", "your", "dummy", "fake", "test",
         "demo", "mock", "xxx", "placeholder", "redacted", "hidden", "masked", "removed", "replace", "insert", "1234", "abc123", "abcdef", "qwerty", "letmein", "hunter2", "foobar", "foo", "admin", "default", "welcome",
         "null", "undefined", "none", "username", "guest", "postgres", "mysql", "process.env", "environ", "getenv", "token", "apikey", "api_key", "api-key", "pk_live", "sha256", "bcrypt", "argon", "correct"],
        StringComparison.OrdinalIgnoreCase);
    /// In a long key such short words come about by chance.
    private static bool HasExampleWord(string value) => value.Length <= 100 && value.AsSpan().ContainsAny(Examples);

    /// Nobody draws lots that way: hardly any different characters, the same one many times, or a piece of the alphabet.
    private static bool LooksMadeUp(ReadOnlySpan<char> value)
    {
        const int row = 6;
        var (same, up, down) = (1, 1, 1);
        var kinds = 0;
        var seen = new HashSet<char>();
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            seen.Add(c);
            kinds |= char.IsAsciiDigit(c) ? 1 : char.IsAsciiLetterUpper(c) ? 2 : char.IsAsciiLetterLower(c) ? 4 : 0;
            if (i == 0) continue;
            var step = c - value[i - 1];
            (same, up, down) = (step == 0 ? same + 1 : 1, step == 1 ? up + 1 : 1, step == -1 ? down + 1 : 1);
            if (same >= row || up >= row || down >= row) return true;
        }
        // One kind of characters only is a name or a number.
        return seen.Count < Math.Min(9, value.Length / 2 + 1) || kinds is 0 or 1 or 2 or 4 || value.ContainsAny(Obvious);
    }
    private static readonly SearchValues<string> Obvious = SearchValues.Create(["example", "placeholder", "changeme", "your_", "your-", "xxxx", "dummy"], StringComparison.OrdinalIgnoreCase);
    private static bool LooksMadeUp(string value) => LooksMadeUp(value.AsSpan());

    /// Whether somebody could still use it: signed, not past its time, and not one that is meant to be public.
    private static bool StillSignsIn(string body)
    {
        var parts = ("eyJ" + body).Split('.');
        if (parts.Length != 3 || parts[2].Length < 20 || LooksMadeUp(parts[2])) return false;
        try
        {
            using var head = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[0]));
            using var says = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[1]));
            var (first, claims) = (head.RootElement, says.RootElement);
            if (first.ValueKind != JsonValueKind.Object || claims.ValueKind != JsonValueKind.Object || first.Field("alg").Text() is null or "none") return false;
            if (claims.TryGetProperty("exp", out var ends) && ends.ValueKind == JsonValueKind.Number && ends.TryGetDouble(out var at) && at < DateTimeOffset.UtcNow.ToUnixTimeSeconds()) return false;
            // The one on jwt.io, which is copied everywhere, and the key that Supabase wants in web pages.
            return claims.Field("name").Text() != "John Doe" && claims.Field("role").Text() != "anon";
        }
        catch (Exception e) when (e is JsonException or FormatException) { return false; }
    }
}
