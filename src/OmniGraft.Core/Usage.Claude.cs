using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

// Reading Claude's saved login and its usage follows ClaudeCredentials.cs, ClaudeInstallation.cs and
// UsageApi.cs in Claude Graft, (c) 2026 Aaditya Vitthal More, MIT.
public static partial class Usage
{
    internal static readonly string[] ClaudeCacheKeys = ["oauth:tokenCacheV2", "oauth:tokenCache"];

    private static readonly HttpClient ClaudeHttp =
        new(Internet.Handler(InternetUse.Limits)) { Timeout = TimeSpan.FromSeconds(10) };

    // When Claude last refused a saved login, by its hash. Kept in memory only.
    private static readonly ConcurrentDictionary<string, DateTimeOffset> RefusedLogins = new();

    /// Not a record, so that nothing prints the value by accident.
    internal sealed class ClaudeToken(string value, DateTimeOffset expires, bool readsUsage, string? plan, string? organisation = null, string? person = null)
    {
        public string Value => value;
        public DateTimeOffset Expires => expires;
        public bool ReadsUsage => readsUsage;
        public string? Plan => plan;
        /// Only to compare. Never shown, saved or sent; only a mark of it is saved.
        public string? Organisation => organisation;
        /// The account, which only some versions of the app name. The same goes for it.
        public string? Person => person;
        public string Hash => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }

    internal static string DefaultClaudeHome =>
        Launcher.ChosenHome("CLAUDE_CONFIG_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");

    internal static string DefaultClaudeData() => ClaudeDataFolder(
        Apps.FindDesktop(Provider.Claude)?.AppUserModelId?.Split('!')[0], Apps.Roaming, Apps.Local);

    /// Family is null when Claude isn't installed as a Windows package.
    internal static string ClaudeDataFolder(string? family, string roaming, string local)
    {
        var plain = Path.Combine(roaming, "Claude");
        if (family is null) return plain;
        // Windows gives a packaged app a private AppData, and newer versions moved out of it again.
        // An emptied folder can stay behind at the old place.
        return new[]
        {
            Path.Combine(local, "Claude-Data", family.ToLowerInvariant()),
            Path.Combine(local, "Packages", family, "LocalCache", "Roaming", "Claude"),
            plain,
        }.FirstOrDefault(f => File.Exists(Path.Combine(f, "Local State")) && File.Exists(Path.Combine(f, "config.json"))) ?? plain;
    }

    /// Take is given the hash of the token. Asks once, whatever the answer. A login that was refused is only remembered, so that the next reading can use the other one.
    internal static async Task<UsageReport> ReadClaudeAsync(Account account, string dataDir, string homeDir, HttpClient http,
        DateTimeOffset now, Action<string> take, CancellationToken cancel, ConcurrentDictionary<string, DateTimeOffset> refused)
    {
        ClaudeToken token;
        string source;
        try { (token, source) = FindClaudeToken(dataDir, homeDir, now, account.ReadFrom, refused); }
        // The usual words tell the person to open the account, which OmniGraft doesn't do here.
        catch (GraftException) when (account.LimitsOnly) { throw new GraftException(Phrase.Of("The Claude sign-in in this folder has expired or can't be used to read limits.") + " " + UseItsTool); }
        take(token.Hash);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.anthropic.com/api/oauth/usage");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Value);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Add("anthropic-beta", "oauth-2025-04-20");
        try
        {
            using var response = await http.SendAsync(request, cancel);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                throw new BusyException(Phrase.Of("Claude is getting too many usage checks. Wait a few minutes, then try again."), WaitAsked(response.Headers.RetryAfter, now));
            if (response.StatusCode == HttpStatusCode.Unauthorized) refused[token.Hash] = now;
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                && await response.Content.ReadAsStringAsync(cancel) is var said && JsonFields.Parse(said).Field("error") is { } its
                && BlockedAccounts.Find(Provider.Claude, $"{its.Field("message").Text()} {its.Field("details").Field("error_code").Text()}") is { } blocked) throw blocked;
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.PaymentRequired)
            {
                var (code, unpaid, notAllowed) = WhyRefused(await response.Content.ReadAsStringAsync(cancel));
                if (unpaid) throw new UnpaidException(Phrase.Of("The payment for this Claude subscription is overdue, so Claude doesn't report its limits. Pay the open invoice on claude.ai, in Settings under Billing."), code);
                if (notAllowed) throw new RefusedException(NotAllowedText, code);
                throw new RefusedException(code is null ? Phrase.Of($"Claude couldn't report usage (error {(int)response.StatusCode}). Try again later.")
                    : Phrase.Of($"Claude couldn't report usage (error {(int)response.StatusCode}, {code}). Try again later."), code);
            }
            if (response.StatusCode != HttpStatusCode.OK)
                throw new GraftException(response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized when account.LimitsOnly => Phrase.Of("Claude didn't accept the sign-in in this folder.") + " " + UseItsTool,
                    HttpStatusCode.Unauthorized => $"{(source == LimitSource.App ? Phrase.Of("Claude didn't accept the Claude app's saved login.") : Phrase.Of("Claude didn't accept Claude Code's saved login."))} {Renew(source)}",
                    var status => Phrase.Of($"Claude couldn't report usage (error {(int)status}). Try again later."),
                });
            refused.TryRemove(token.Hash, out _);
            var body = await response.Content.ReadAsStringAsync(cancel);
            return new(ParseClaude(body), token.Plan) { Spending = ParseClaudeSpending(body), Source = source, Who = Figures.Mark(account, token.Organisation), ReadAs = new(Whose(token.Person, token.Organisation), token.Hash[..16]) };
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new GraftException(Phrase.Of("Claude took too long to report usage. Try again in a moment."));
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            throw new GraftException(Phrase.Of("Claude couldn't be reached. Check your internet connection."));
        }
    }

    /// The short name Claude gives a refusal, else its kind. The sentence is only looked at for these two reasons and never shown, as it could name somebody.
    private static (string? Code, bool Unpaid, bool NotAllowed) WhyRefused(string body)
    {
        var error = JsonFields.Parse(body).Field("error");
        var (reason, kind, words) = (Plain(error.Field("details").Field("error_code").Text()), Plain(error.Field("type").Text()), error.Field("message").Text() ?? "");
        return (reason ?? kind, reason == "subscription_past_due" || kind == "billing_error"
            || new[] { "past due", "overdue" }.Any(w => words.Contains(w, StringComparison.OrdinalIgnoreCase)),
            reason == "oauth_not_allowed_for_organization" || words.Contains("OAuth authentication is currently not allowed for this organization", StringComparison.OrdinalIgnoreCase));

        static string? Plain(string? code) => code is { Length: > 0 and <= 60 } && code.All(c => c is >= 'a' and <= 'z' or '_') ? code : null;
    }

    /// Claude doesn't say why. Reports name a plan that ended, no seat in a team, and an admin who doesn't allow it, so these are only things to check.
    public static string NotAllowedText => Phrase.Of("Claude's service doesn't allow this sign-in to read limits for its organization. Check on claude.ai that the plan is still active. If it belongs to a team or company, ask its admin whether you have a seat and may use Claude Code.");

    private static string UseItsTool => Phrase.Of("Use the tool the folder belongs to once, then try again.");

    /// The access tokens an account has, by their hashes. Only to compare in memory: never shown or sent. Of the one in use, ReadGate saves a part.
    internal static IReadOnlySet<string> ClaudeLogins(Account account)
    {
        var (dataDir, homeDir) = (account.DataDir ?? DefaultClaudeData(), account.HomeDir ?? DefaultClaudeHome);
        return DesktopTokens(dataDir, out _).Append(CommandLineToken(JsonFields.ReadFile(Path.Combine(homeDir, ".credentials.json"))))
            .OfType<ClaudeToken>().Select(t => t.Hash).ToHashSet();
    }

    /// The hash of the login the next reading would use, or null when there is none.
    internal static string? ClaudeLoginInUse(Account account)
    {
        try { return FindClaudeToken(account.DataDir ?? DefaultClaudeData(), account.HomeDir ?? DefaultClaudeHome, DateTimeOffset.UtcNow, account.ReadFrom, RefusedLogins).Token.Hash; }
        catch (GraftException) { return null; }
    }

    /// At most a day, so that a wrong answer can't stop the checks for good. Zero says nothing useful.
    internal static TimeSpan? WaitAsked(RetryConditionHeaderValue? asked, DateTimeOffset now)
    {
        var wait = asked?.Delta ?? asked?.Date - now;
        return wait > TimeSpan.Zero ? TimeSpan.FromTicks(Math.Min(wait.Value.Ticks, TimeSpan.TicksPerDay)) : null;
    }

    /// An access token that still works, and whose it is: the desktop app's, else the command line's, unless one of them was chosen.
    /// One that Claude refused comes after one it didn't. With both refused, the one refused first gets another try.
    /// Refresh tokens are never used. Each works once, so using one would sign Claude out.
    internal static (ClaudeToken Token, string Source) FindClaudeToken(string dataDir, string homeDir, DateTimeOffset now,
        string? from, ConcurrentDictionary<string, DateTimeOffset> refused)
    {
        from = LimitSource.Known(from);
        var unreadable = false;
        var desktop = from == LimitSource.Command ? [] : InUse(DesktopTokens(dataDir, out unreadable), () => NewestOrganisation(dataDir));
        var commandLine = from == LimitSource.App ? null : CommandLineToken(JsonFields.ReadFile(Path.Combine(homeDir, ".credentials.json")));
        var usable = new[] { (Token: Best(desktop, now), Source: LimitSource.App), (Token: Best(commandLine is null ? [] : [commandLine], now), Source: LimitSource.Command) }
            .Where(t => t.Token is not null).Select(t => (Token: t.Token!, t.Source))
            .OrderBy(t => refused.GetValueOrDefault(t.Token.Hash)).ToList();
        if (usable.Count > 0) return usable[0];
        // Opening that Claude again would give it the same rights.
        if (desktop.Count > 0 && !desktop.Any(t => t.ReadsUsage))
            throw new GraftException(Phrase.Of("The Claude app's saved login can't be used to read limits.") + " " + (from is null
                ? Phrase.Of("Use Claude Code once as this account, so that its sign-in can be used instead.")
                : Phrase.Of("Choose another sign-in to read this account's limits with.")));
        if (from is not null)
        {
            var isApp = from == LimitSource.App;
            throw new GraftException(
                desktop.Count > 0 || commandLine is not null ? $"{(isApp ? Phrase.Of("The Claude app's saved login has expired.") : Phrase.Of("Claude Code's saved login has expired."))} {Renew(from)}"
                : unreadable ? $"{(isApp ? Phrase.Of("The Claude app's saved login can't be read.") : Phrase.Of("Claude Code's saved login can't be read."))} {Renew(from)}"
                : from == LimitSource.App ? Phrase.Of("The Claude app isn't signed in as this account. Open it and sign in, or choose another sign-in to read its limits with.")
                : Phrase.Of("Claude Code isn't signed in as this account. Sign in there, or choose another sign-in to read its limits with."));
        }
        throw new GraftException(
            desktop.Count > 0 || commandLine is not null ? Phrase.Of("This account's saved Claude login has expired. Open that Claude once to refresh it, then try again.")
            : unreadable ? Phrase.Of("This account's saved Claude login can't be read. Open that Claude once, then try again.")
            : Phrase.Of("This Claude account isn't signed in. Open it and sign in first."));
    }


    private static string Renew(string source) => source == LimitSource.App
        ? Phrase.Of("Open that Claude once to refresh it, then try again.") : Phrase.Of("Use Claude Code once as this account to refresh it, then try again.");

    // Two minutes, so that it doesn't run out on the way.
    internal static ClaudeToken? Best(IEnumerable<ClaudeToken> tokens, DateTimeOffset now) =>
        tokens.Where(t => t.ReadsUsage && t.Expires > now.AddMinutes(2)).MaxBy(t => t.Expires);

    // Seen in Claude Graft's code, not in Anthropic's documents. So the logins are narrowed down only when one of them is
    // for the organisation in use. One that has expired or can't read limits still counts, or another organisation's would be shown instead.
    internal static List<ClaudeToken> InUse(List<ClaudeToken> tokens, Func<string?> newest)
    {
        // One that names no organisation may be for another.
        if (Organisations(tokens).Count < 2 || newest() is not { } organisation) return tokens;
        var matching = tokens.Where(t => string.Equals(t.Organisation, organisation, StringComparison.OrdinalIgnoreCase)).ToList();
        return matching.Count > 0 ? matching : tokens;
    }

    private static List<string?> Organisations(List<ClaudeToken> tokens) =>
        tokens.Select(t => t.Organisation).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static string? NewestOrganisation(string dataDir) =>
        JsonFields.ReadFile(Path.Combine(dataDir, "plan-usage-history.json")).Field("samples").Items()
            .Where(s => s.Field("t").Number() is not null).OrderByDescending(s => s.Field("t").Number()).Select(s => s.Field("org").Text()).FirstOrDefault();

    /// A mark of the organisation whose limits the Claude app's login gives, as in UsageReport.Who. Looks only on this PC,
    /// so that it is known even when the service can't be asked. Null when it can't be told, or that login isn't to be used.
    public static string? OrganisationMark(Account account) =>
        account.Provider != Provider.Claude || account.Paused || TokenPlaces.IsGone(account) || LimitSource.Known(account.ReadFrom) == LimitSource.Command ? null
            : OrganisationMark(account, account.DataDir ?? DefaultClaudeData(), DateTimeOffset.UtcNow);

    internal static string? OrganisationMark(Account account, string dataDir, DateTimeOffset now)
    {
        var tokens = InUse(DesktopTokens(dataDir, out _), () => NewestOrganisation(dataDir));
        return Figures.Mark(account, Organisations(tokens) is [var only] ? only : Best(tokens, now)?.Organisation);
    }

    /// Both sign-ins of an entry, whichever its limits are read with. Null for one whose checks are off, as it isn't compared.
    public static ClaudeLogins? ClaudeLoginsOf(Account account) => account.Provider != Provider.Claude || account.Paused || TokenPlaces.IsGone(account) ? null
        : ClaudeLoginsOf(account.DataDir ?? DefaultClaudeData(), account.HomeDir ?? DefaultClaudeHome);

    internal static ClaudeLogins ClaudeLoginsOf(string dataDir, string homeDir)
    {
        var tokens = InUse(DesktopTokens(dataDir, out var unreadable), () => NewestOrganisation(dataDir));
        var command = CommandLineToken(JsonFields.ReadFile(Path.Combine(homeDir, ".credentials.json")));
        var people = tokens.Select(t => (Person: t.Person?.ToUpperInvariant(), Organisation: t.Organisation?.ToUpperInvariant())).Distinct().ToList();
        // With logins of several people, nothing says for sure which one the limits are read with.
        var app = people.Count == 1 ? new ClaudeLogin(Whose(people[0].Person, people[0].Organisation), tokens.MaxBy(t => t.Expires)!.Hash[..16])
            : people.Count > 1 || unreadable ? new(null, null) : null;
        return new(app, command is null ? null : new(null, command.Hash[..16]));
    }

    // Anything but two IDs could be a word that is the same for everybody.
    internal static string? Whose(string? person, string? organisation) => Guid.TryParse(person, out var who) && Guid.TryParse(organisation, out var where)
        ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{who}|{where}")))[..16] : null;

    private static List<ClaudeToken> DesktopTokens(string dataDir, out bool unreadable)
    {
        unreadable = false;
        var config = JsonFields.ReadFile(Path.Combine(dataDir, "config.json"));
        if (ClaudeCacheKeys.Select(k => config.Field(k).Text()).FirstOrDefault(v => v is not null) is not { } sealedCache) return [];
        byte[]? plain = null;
        try
        {
            if (SafeStorageKey(JsonFields.ReadFile(Path.Combine(dataDir, "Local State"))) is { } key)
                plain = Decrypt(Convert.FromBase64String(sealedCache), key);
            unreadable = plain is null;
            return plain is null ? [] : ParseTokenCache(plain);
        }
        catch (Exception e) when (e is FormatException or CryptographicException or JsonException)
        {
            unreadable = true;
            return [];
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    // "DPAPI" and then the key, which Windows unlocks for the signed-in person only.
    private static byte[]? SafeStorageKey(JsonElement? localState)
    {
        if (localState.Field("os_crypt").Field("encrypted_key").Text() is not { } text) return null;
        var wrapped = Convert.FromBase64String(text);
        return wrapped.AsSpan().StartsWith("DPAPI"u8)
            ? ProtectedData.Unprotect(wrapped[5..], null, DataProtectionScope.CurrentUser) : null;
    }

    // Chromium's format: "v10", a 12-byte nonce, the text, a 16-byte tag.
    internal static byte[]? Decrypt(byte[] data, byte[] key)
    {
        if (data.Length < 31 || !data.AsSpan().StartsWith("v10"u8)) return null;
        var plain = new byte[data.Length - 31];
        using var gcm = new AesGcm(key, 16);
        gcm.Decrypt(data.AsSpan(3, 12), data.AsSpan(15, plain.Length), data.AsSpan(^16), plain);
        return plain;
    }

    /// Each entry also holds a refresh token, which is left alone.
    internal static List<ClaudeToken> ParseTokenCache(ReadOnlySpan<byte> json)
    {
        var root = JsonSerializer.Deserialize<JsonElement>(json);
        var tokens = new List<ClaudeToken>();
        if (root.ValueKind != JsonValueKind.Object) return tokens;
        foreach (var entry in root.EnumerateObject())
            if (Token(entry.Value.Field("token"), entry.Value.Field("expiresAt"), ReadsUsage(entry.Name), ClaudePlan(entry.Value), OrganisationIn(entry.Name), PersonIn(entry.Name)) is { } token)
                tokens.Add(token);
        return tokens;
    }

    internal static ClaudeToken? CommandLineToken(JsonElement? credentials)
    {
        var login = credentials.Field("claudeAiOauth");
        return Token(login.Field("accessToken"), login.Field("expiresAt"), true, ClaudePlan(login));
    }

    private static string? ClaudePlan(JsonElement? login)
    {
        var plan = login.Field("subscriptionType").Text()?.ToLowerInvariant() switch
        {
            "free" => "Free", "pro" => "Pro", "max" => "Max", "team" => "Team", "enterprise" => "Enterprise", _ => null,
        };
        var size = Regex.Match(login.Field("rateLimitTier").Text() ?? "", "max_([0-9]{1,3}x)$");
        return plan == "Max" && size.Success ? $"Max {size.Groups[1].Value}" : plan;
    }

    private static ClaudeToken? Token(JsonElement? value, JsonElement? expires, bool readsUsage, string? plan, string? organisation = null, string? person = null) =>
        // Anything else can't go in a header, and the error for trying could quote it.
        value.Text() is { } text && text.All(c => c is > ' ' and < '\x7f')
            && expires.Number() is >= 0 and <= 253402300799999 and var milliseconds
            ? new(text, DateTimeOffset.FromUnixTimeMilliseconds((long)milliseconds), readsUsage, plan, organisation, person) : null;

    // "client:organisation:https://host", with "acct:account|" before it in some versions.
    private static string? OrganisationIn(string name) =>
        Regex.Match(name, @"^(?:acct:[^|]*\|)?[^:|]+:([^:|]+):https://") is { Success: true } match ? match.Groups[1].Value : null;

    private static string? PersonIn(string name) => Regex.Match(name, @"^acct:([^|]+)\|") is { Success: true } match ? match.Groups[1].Value : null;

    // An entry's name ends in "https://host:scope scope". One that names no host gets the benefit of the doubt,
    // but a token from another host must never be sent to this one.
    private static bool ReadsUsage(string name)
    {
        if (!name.Contains("://")) return true;
        var match = Regex.Match(name, @"https://api\.anthropic\.com/?(?::(?!\d)(?<scopes>[^/]*))?$", RegexOptions.IgnoreCase);
        var scopes = match.Groups["scopes"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return match.Success && (scopes.Length == 0 || scopes.Contains("user:profile"));
    }

    /// Null when extra usage is off and nothing is left over. An answer that can't be read costs only this line.
    internal static Spending? ParseClaudeSpending(string body)
    {
        var root = JsonFields.Parse(body);
        var (spend, extra) = (root.Field("spend"), root.Field("extra_usage"));
        var places = extra.Field("decimal_places").Number() ?? 2;
        Money? Old(string name) => Amount(extra.Field(name).Number(), places, extra.Field("currency").Text());
        var balance = New(spend.Field("balance"));
        if (balance is { Amount: 0 }) balance = null;
        var on = (spend.Field("enabled") ?? extra.Field("is_enabled")) is { ValueKind: JsonValueKind.True };
        var spent = on ? New(spend.Field("used")) ?? Old("used_credits") : null;
        return spent is null && balance is null ? null : new(spent, spent is null ? null : New(spend.Field("limit")) ?? Old("monthly_limit"), balance);

        // Whole numbers of the smallest coin, with the number of decimals beside them.
        static Money? New(JsonElement? money) => Amount(money.Field("amount_minor").Number(), money.Field("exponent").Number() ?? 2, money.Field("currency").Text());
        static Money? Amount(double? minor, double places, string? currency) =>
            minor is >= 0 and < 1e15 && places is >= 0 and <= 8 && currency is { Length: 3 }
                ? new((decimal)minor.Value / (decimal)Math.Pow(10, (int)places), currency.ToUpperInvariant()) : null;
    }

    internal static IReadOnlyList<Limit> ParseClaude(string body)
    {
        if (JsonFields.Parse(body) is not { ValueKind: JsonValueKind.Object } root) throw Unreadable();
        var limits = new List<Limit>();
        foreach (var (field, name, length) in new[] { ("five_hour", "5-hour", TimeSpan.FromHours(5)), ("seven_day", "Weekly", TimeSpan.FromDays(7)) })
        {
            // Missing or null means the plan has no such limit. Anything else unreadable must not look like that.
            if (root.Field(field) is not { } window) continue;
            var used = window.Field("utilization").Number() ?? throw Unreadable();
            limits.Add(LimitFromUsed(name, used, window.Field("resets_at").Date(), length));
        }
        foreach (var limit in root.Field("limits").Items())
            if (limit.Field("kind").Text() == "weekly_scoped"
                && limit.Field("scope").Field("model").Field("display_name").Text() is { } model
                && (limit.Field("percent").Number() ?? limit.Field("utilization").Number()) is { } used)
                limits.Add(LimitFromUsed($"{model} weekly", used, limit.Field("resets_at").Date(), TimeSpan.FromDays(7)) with { Extra = true, Covers = model });
        return limits.Count > 0 ? limits : throw new GraftException(Phrase.Of("Claude didn't report any limits for this account."));

        static GraftException Unreadable() => new(Phrase.Of("Claude's usage answer has changed and can't be read. Check for an OmniGraft update."));
    }
}
