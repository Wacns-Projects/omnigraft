using System.Buffers.Text;
using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Until when a plan is paid, and when the service last looked, if that is known. Both are as old as the saved sign-in.</summary>
public sealed record PaidUntil(DateTimeOffset Until, DateTimeOffset? Checked);

/// <summary>Whether an account is signed in, and as whom. Null means it can't be told.</summary>
public sealed record SignIn(bool? SignedIn, string? Email)
{
    private static readonly SignIn Unknown = new(null, null);

    /// Null when the saved sign-in doesn't say.
    public PaidUntil? Paid { get; init; }

    /// Usage.OrganisationMark, where it was asked for.
    public string? Organisation { get; init; }

    /// The ChatGPT account and the person, as they share out one allowance: a workspace gives one to each person in it,
    /// and an email address can be in several workspaces. Only to compare entries with. Never shown, and saved only as ReadGate.CodeOf.
    public string? Allowance { get; init; }

    /// Tells the workspaces of one ChatGPT sign-in apart: the plan and the end of its ID. The sign-in holds no name of it.
    public (string Plan, string End)? Workspace { get; init; }

    /// Usage.ClaudeLoginsOf, where it was asked for.
    public ClaudeLogins? Claude { get; init; }

    /// Usage.ClaudeAccountsOf, where it was asked for.
    public ClaudeAccounts? Accounts { get; init; }

    /// Which of a Claude account's two sign-ins is missing, while the other one is there.
    public bool OutOfApp { get; init; }
    public bool OutOfCommand { get; init; }

    /// When the sign-in of a command runs out for good, if it says so. Until then the command renews it by itself.
    public DateTimeOffset? Ends { get; init; }

    /// Reads only what is saved on this PC. Never throws.
    public static SignIn Read(Account account) => Read(account, CredentialManager.Read);

    internal static SignIn Read(Account account, Func<string, string?> kept)
    {
        try
        {
            // On a drive that isn't connected, nobody has signed out.
            if (TokenPlaces.IsGone(account)) return Unknown;
            if (GrokBot.Is(account)) return GrokBot.SignInOf(account.HomeDir!);
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return account.Provider switch
            {
                Provider.ChatGpt => Read(account.Provider, null, account.HomeDir ?? Launcher.ChosenHome("CODEX_HOME") ?? Path.Combine(home, ".codex")),
                Provider.Claude => Read(account.Provider, account.DataDir ?? Usage.DefaultClaudeData(),
                    account.HomeDir ?? Usage.DefaultClaudeHome),
                Provider.Kimi or Provider.Grok => Read(account.Provider, null, TokenRecords.Home(account)),
                _ => account.HomeDir is { } own ? Read(account.Provider, null, own) : UsualAntigravity(kept(AntigravityEntry)),
            };
        }
        catch (Exception) { return Unknown; }
    }

    /// What to know before signing in to an extra account, or null.
    // Google, company and emailed-link sign-ins come back as a claude:// link, which Windows gives to one
    // registered Claude, whichever asked. See ClaudeLinks.cs in Claude Graft, (c) 2026 Aaditya Vitthal More, MIT.
    public static string? Caution(Provider provider) => provider == Provider.Claude
        ? Phrase.Of("Sign in with your email address and the code Claude emails you, not with Google, your company or an emailed link: those finish in the browser, which can sign in your usual Claude instead.")
        : null;

    /// What to ask before an app opens in which somebody is about to sign in with that risk, or null.
    public static string? Question(Account account, SignIn? now) => account is { IsDefault: false, LimitsOnly: false } && now is { SignedIn: false } or { OutOfApp: true } && Caution(account.Provider) is { } caution
        // It names no account, as names can be hidden.
        ? $"{Phrase.Of("Nobody is signed in to this app yet, and one way to do it is risky.")} {caution}" : null;

    /// The same, for the folders given.
    internal static SignIn Read(Provider provider, string? dataDir, string homeDir)
    {
        try
        {
            return provider switch
            {
                Provider.ChatGpt => ChatGpt(Path.Combine(homeDir, "auth.json")),
                Provider.Claude => OfClaude(dataDir!, homeDir),
                Provider.Kimi or Provider.Grok => KimiGrok.SignInOf(provider, homeDir),
                _ => Antigravity(Path.Combine(homeDir, ".gemini")),
            };
        }
        catch (Exception) { return Unknown; }
    }

    internal static SignIn OfCodexIn(string home) => ChatGpt(Path.Combine(home, "auth.json"));
    private static SignIn ChatGpt(string file)
    {
        if (!File.Exists(file)) return new(false, null);
        if (JsonFields.ReadFile(file) is not { ValueKind: JsonValueKind.Object } auth) return Unknown;
        var tokens = auth.Field("tokens");
        var signedIn = tokens.Field("refresh_token").Text() is not null || auth.Field("OPENAI_API_KEY").Text() is not null;
        if (!signedIn) return new(false, null);
        var claims = Claims(tokens.Field("id_token").Text());
        var email = claims.Field("email").Text();
        return new(true, email) { Paid = PaidIn(claims), Allowance = AllowanceOf(tokens.Field("account_id").Text(), email),
            Workspace = claims.Field("https://api.openai.com/auth").Field("chatgpt_plan_type").Text() is { Length: > 0 and < 40 } plan && tokens.Field("account_id").Text() is { Length: > 8 } id ? (plan, id[^4..]) : null };
    }

    /// The IDs of the person and the account signed in there, to compare them with others on this PC. Null when unknown.
    internal static (string? Person, string? Account) WhoOfCodex(Account account)
    {
        var tokens = JsonFields.ReadFile(Path.Combine(TokenRecords.Home(account), "auth.json")).Field("tokens");
        var its = Claims(tokens.Field("id_token").Text()).Field("https://api.openai.com/auth");
        return ((its.Field("chatgpt_user_id") ?? its.Field("user_id")).Text(), tokens.Field("account_id").Text());
    }

    /// Null unless both are known, as it takes both to tell.
    public static string? AllowanceOf(string? accountId, string? email) =>
        accountId is { Length: > 0 } && email is { Length: > 0 } ? $"{accountId}|{email.ToUpperInvariant()}" : null;

    // Seen in other projects' code, not in OpenAI's documents, so it may be missing or change.
    private static PaidUntil? PaidIn(JsonElement? claims)
    {
        var plan = claims.Field("https://api.openai.com/auth");
        return plan.Field("chatgpt_plan_type").Text() != "free" && Day("chatgpt_subscription_active_until") is { } until ? new(until, Day("chatgpt_subscription_last_checked")) : null;

        // The last year there is can't be moved to every time zone.
        DateTimeOffset? Day(string name) => plan.Field(name).Date() is { Year: < 9999 } date ? date : null;
    }

    internal static string? EmailIn(string? jwt) => Claims(jwt).Field("email").Text();

    /// A JWT's middle part. The signature isn't checked: this is only for labels.
    internal static JsonElement? Claims(string? jwt)
    {
        if (jwt?.Split('.') is not [_, var payload, _]) return null;
        try { return JsonFields.Parse(Encoding.UTF8.GetString(Base64Url.DecodeFromChars(payload))); }
        catch (FormatException) { return null; }
    }

    /// Claude Code writes it in milliseconds, since a version of 2026.
    private static DateTimeOffset? EndOf(JsonElement? login) => login.Field("refreshTokenExpiresAt").Number() is > 0 and < 253402300799999 and var end ? DateTimeOffset.FromUnixTimeMilliseconds((long)end) : null;

    private static SignIn OfClaude(string dataDir, string homeDir)
    {
        var (commandFile, appFile) = (Path.Combine(homeDir, ".credentials.json"), Path.Combine(dataDir, "config.json"));
        var hasCommandFile = File.Exists(commandFile);
        // Null when a file is there but can't be read.
        static bool? Has(string file, IEnumerable<string> names) => !File.Exists(file) ? false
            : JsonFields.ReadFile(file) is { ValueKind: JsonValueKind.Object } saved ? names.Any(n => saved.Field(n) is not null) : null;
        var (command, app) = (Has(commandFile, ["claudeAiOauth"]), Has(appFile, Usage.ClaudeCacheKeys));
        bool? signedIn = hasCommandFile ? true : app;
        return new(signedIn, null) { OutOfApp = signedIn == true && app == false, OutOfCommand = signedIn == true && command == false, Ends = command == true ? EndOf(JsonFields.ReadFile(commandFile).Field("claudeAiOauth")) : null };
    }

    // The names and the form follow AntigravityCredential.swift in Codex Account Switcher, (c) 2026 liuzhao1225, MIT.
    private const string AntigravityEntry = "gemini:antigravity", Encoded = "go-keyring-base64:";

    /// The usual account's sign-in is in Credential Manager. Only whether it is there and its email address are kept.
    private static SignIn UsualAntigravity(string? saved)
    {
        if (saved?.StartsWith(Encoded, StringComparison.Ordinal) == true) saved = Encoding.UTF8.GetString(Convert.FromBase64String(saved[Encoded.Length..]));
        var entry = JsonFields.Parse(saved ?? "");
        var token = entry.Field("token");
        return (token.Field("refresh_token") ?? token.Field("access_token")).Text() is { Length: > 0 }
            ? new(true, AntigravityEmail(entry)) : Unknown;
    }

    private static string? AntigravityEmail(JsonElement? saved) => saved.Field("id_token_email").Text()?.Trim() is { Length: > 0 } email ? email : null;

    private static SignIn Antigravity(string folder)
    {
        var info = new DirectoryInfo(folder);
        if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return Unknown;
        var found = info.EnumerateFiles("*", new EnumerationOptions
        {
            RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        }).Where(f => f.Name.Contains("oauth", StringComparison.OrdinalIgnoreCase)
            && f.Name.Contains("token", StringComparison.OrdinalIgnoreCase)).ToList();
        // Another version may use another name, so not finding one proves nothing.
        return found.Count > 0 ? new(true, found.Select(f => AntigravityEmail(JsonFields.ReadFile(f.FullName))).FirstOrDefault(e => e is not null)) : Unknown;
    }
}
