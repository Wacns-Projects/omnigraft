using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OmniGraft.Core;

/// <summary>A ChatGPT login as Codex keeps it in auth.json. Read from a file that can come from anyone, so only what
/// Codex needs is taken over. A plain class, because a record would print the login wherever it is turned into text.</summary>
internal sealed class CodexLogin
{
    /// OpenAI's own, as in Codex's source. A login of another service would be renewed there.
    private const string Issuer = "https://auth.openai.com", Client = "app_EMoamEEZ73f0CkXaXp7hrann", Mode = "chatgpt";
    private const int LongestFile = 256 * 1024;
    private const int LongestToken = 32 * 1024;

    private string idToken = "", accessToken = "", refreshToken = "", accountId = "", renewed = "";
    /// Codex makes it up at each sign-in and keeps it when the login is renewed. Older logins have none.
    private string? owner;
    private bool names;

    /// Only what the file says: nobody checked it.
    public string? Email { get; private init; }
    public string AccountId => accountId;
    public string? Allowance => SignIn.AllowanceOf(accountId, Email);

    private CodexLogin() { }

    /// Throws a GraftException that never holds anything out of the file.
    public static CodexLogin Parse(JsonElement auth)
    {
        var tokens = auth.Field("tokens");
        string? One(string name) => tokens.Field(name).Text();
        var mode = auth.Field("auth_mode").Text();
        if (mode is not null && mode != Mode || mode is null && auth.Field("personal_access_token").Text() is not null
            || tokens is null && auth.Field("OPENAI_API_KEY").Text() is not null)
            throw new GraftException(Phrase.Of("This login uses an API key or an access token. OmniGraft can only bring the login of a ChatGPT account."));
        if (One("id_token") is not { } id || One("access_token") is not { } access || One("refresh_token") is not { } refresh || One("account_id") is not { } account
            || !new[] { id, access, refresh, account }.All(IsPlain)
            || !DateTimeOffset.TryParse(auth.Field("last_refresh").Text(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var last))
            throw new GraftException(Phrase.Of("There is no complete ChatGPT login in it. Sign in once instead."));
        var from = tokens.Field("oauth_provenance");
        if (from is { ValueKind: not JsonValueKind.Null } && (from.Field("issuer").Text() != Issuer || from.Field("client_id").Text() != Client))
            throw new GraftException(Phrase.Of("This login was made for another service than OpenAI’s own sign-in, so it wasn’t brought."));
        var its = SignIn.Claims(id);
        if (its is null || its.Field("https://api.openai.com/auth").Field("chatgpt_account_id").Text() is { } named && named != account)
            throw new GraftException(Phrase.Of("The parts of this login don’t belong together, so it wasn’t brought."));
        return new()
        {
            idToken = id, accessToken = access, refreshToken = refresh, accountId = account, names = from is { ValueKind: not JsonValueKind.Null },
            renewed = last.UtcDateTime.ToString("O", CultureInfo.InvariantCulture), owner = One("login_owner_id") is { } o && IsPlain(o) ? o : null,
            Email = AccountFile.Plain(its.Field("email").Text() ?? "") is { Length: > 0 and <= 254 } email ? email : null,
        };
    }

    public static CodexLogin Read(string file)
    {
        try { return Parse(StrictJson.Read(file, LongestFile)); }
        catch (Exception e) when (StrictJson.IsDamage(e)) { throw new GraftException(Phrase.Of("The login can’t be read. Sign in once instead.")); }
    }

    private static bool IsPlain(string text) => text.Length is > 0 and <= LongestToken && text.All(c => c is > ' ' and < '\x7f');

    /// The file Codex reads, made anew: a copy could hold more logins, or the address of a server.
    public JsonObject ToJson()
    {
        var tokens = new JsonObject { ["id_token"] = idToken, ["access_token"] = accessToken, ["refresh_token"] = refreshToken, ["account_id"] = accountId };
        if (names) tokens["oauth_provenance"] = new JsonObject { ["issuer"] = Issuer, ["client_id"] = Client };
        if (owner is not null) tokens["login_owner_id"] = owner;
        return new() { ["auth_mode"] = Mode, ["OPENAI_API_KEY"] = null, ["tokens"] = tokens, ["last_refresh"] = renewed };
    }

    public static string FileIn(string home) => Path.Combine(home, "auth.json");

    /// Never over another login, only over the older copy of this one that was looked at. The commands ChatGPT runs must not
    /// be able to read it, not even at first.
    public void Write(string home, string? root = null, CodexLogin? older = null)
    {
        static GraftException Kept() => new(Phrase.Of("There is a login already, so it was kept."));
        var file = FileIn(home);
        if (root is not null) CodexSandbox.Protect(root);
        if (older is null ? File.Exists(file) : Saved(home)?.refreshToken != older.refreshToken) throw Kept();
        // Another program can sign in at this very moment. Windows then refuses the second one.
        try { Files.WriteAtomic(file, System.Text.Encoding.UTF8.GetBytes(ToJson().ToJsonString(new() { WriteIndented = true })), replace: older is not null); }
        catch (IOException) when (older is null && File.Exists(file)) { throw Kept(); }
        CodexSandbox.LockLogin(home);
    }

    /// The login in a home folder, or null when there is none that can be read.
    public static CodexLogin? Saved(string home)
    {
        try { return Read(FileIn(home)); }
        catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// Whether this can be what became of the other one after it was moved: the same person's, renewed later, and not known to be another sign-in.
    public bool CanFollow(CodexLogin other) => other.accountId == accountId && Email is not null && other.Email == Email && other.refreshToken != refreshToken
        && string.CompareOrdinal(renewed, other.renewed) > 0 && (owner is null || other.owner is null || owner == other.owner);

    /// Older logins don't say it, and then two sign-ins of one person look the same.
    public bool SurelyFollows(CodexLogin other) => CanFollow(other) && owner is not null && owner == other.owner;

    /// Whether a home folder holds this login, or an older or newer copy of it. Two that are used would sign one of them out.
    public bool IsIn(string home)
    {
        var file = FileIn(home);
        if (!File.Exists(file)) return false;
        if (JsonFields.ReadFile(file) is not { ValueKind: JsonValueKind.Object } auth) throw new IOException();
        var tokens = auth.Field("tokens");
        return tokens.Field("refresh_token").Text() == refreshToken || owner is not null && tokens.Field("login_owner_id").Text() == owner;
    }

    /// Null when there is none, or it can't be read.
    public static string? AllowanceIn(string home)
    {
        var tokens = JsonFields.ReadFile(FileIn(home)).Field("tokens");
        return SignIn.AllowanceOf(tokens.Field("account_id").Text(), SignIn.EmailIn(tokens.Field("id_token").Text()));
    }

    public bool IsSame(CodexLogin other) => other.refreshToken == refreshToken || owner is not null && other.owner == owner;

    /// The account that uses this login already.
    public Account? UserOf(IEnumerable<Account> accounts, IReadOnlyList<string> usualHomes) => accounts.Where(a => a.Provider == Provider.ChatGpt).FirstOrDefault(a =>
    {
        try { return a.HomeDir is { } home ? IsIn(home) : usualHomes.Any(IsIn); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"The login of ChatGPT ({a.Name}) can’t be read, so OmniGraft can’t tell whether this is the same one. Try again in a moment."));
        }
    });
}
