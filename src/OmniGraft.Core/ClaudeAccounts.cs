using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>What can be told of a saved sign-in without asking anybody. One that has run out is renewed by its own program, which still counts as signed in.</summary>
public enum SavedLogin { None, Works, RanOut, Unreadable }

/// <summary>Whose account Claude Code says it uses. The marks only compare entries on this PC and can't be turned back. Never saved, logged or sent.</summary>
public sealed record ClaudeOwner(string? Email, string? Organisation)
{
    /// As ClaudeLogin.Who.
    public string? Who { get; init; }
    public string? OrganisationMark { get; init; }

    private const long Largest = 64 << 20;

    /// Claude Code writes this down when somebody signs in. Null when it says nothing. Of the file, which can hold much else, only this one field is kept.
    internal static ClaudeOwner? Read(string file)
    {
        byte[] all = [];
        try
        {
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (stream.Length > Largest) return null;
                all = new byte[stream.Length];
                stream.ReadExactly(all);
            }
            var json = all.AsSpan();
            var reader = new Utf8JsonReader(json.StartsWith("\uFEFF"u8) ? json[3..] : json);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var isIt = reader.ValueTextEquals("oauthAccount"u8);
                reader.Read();
                if (!isIt) { reader.Skip(); continue; }
                return Of(JsonElement.ParseValue(ref reader));
            }
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return null; }
        finally { CryptographicOperations.ZeroMemory(all); }
    }

    private static ClaudeOwner? Of(JsonElement its)
    {
        var (person, organisation) = (its.Field("accountUuid").Text(), its.Field("organizationUuid").Text());
        var owner = new ClaudeOwner(Line(its.Field("emailAddress").Text()), Line(its.Field("organizationName").Text())) { Who = Usage.Whose(person, organisation), OrganisationMark = MarkOf(organisation) };
        return owner is { Email: null, Organisation: null, Who: null } ? null : owner;
    }

    /// It is shown, so it has to be one line of a sensible length.
    private static string? Line(string? text) => text?.Trim() is { Length: > 0 and <= 200 } line && !line.Any(char.IsControl) ? line : null;

    internal static string? MarkOf(string? organisation) => Guid.TryParse(organisation, out var id) ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"organisation|{id}")))[..16] : null;
}

/// <summary>Both sign-ins of a Claude entry: whether they are there, and whose they are as far as the files on this PC say.</summary>
public sealed record ClaudeAccounts(SavedLogin App, SavedLogin Command)
{
    /// The organisations the app has saved a sign-in for.
    public int Organisations { get; init; }
    /// Marks of the one it uses, as those of ClaudeOwner.
    public string? AppWho { get; init; }
    public string? AppOrganisation { get; init; }
    public ClaudeOwner? Owner { get; init; }
    /// Both have the very same key.
    public bool IsOneLogin { get; init; }

    /// Whether the two use up different allowances. Null when it can't be told.
    public bool? AreDifferent => App == SavedLogin.None || Command == SavedLogin.None ? null : IsOneLogin ? false
        : AppWho is not null && Owner?.Who is { } who ? AppWho != who
        : AppOrganisation is not null && Owner?.OrganisationMark is { } mark && AppOrganisation != mark ? true : null;
}

public static partial class Usage
{
    /// Null for one whose checks are off, as ClaudeLoginsOf.
    public static ClaudeAccounts? ClaudeAccountsOf(Account account) => account.Provider != Provider.Claude || account.Paused || TokenPlaces.IsGone(account) ? null
        : ClaudeAccountsOf(account.DataDir ?? DefaultClaudeData(), account.HomeDir ?? DefaultClaudeHome, OwnerFileOf(account), DateTimeOffset.UtcNow);

    /// Beside the folder where nobody chose another one, and inside it otherwise.
    private static string UsualOwnerFile => OwnerFileIn(Launcher.ChosenHome("CLAUDE_CONFIG_DIR") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    internal static string OwnerFileOf(Account account) => account.HomeDir is null ? UsualOwnerFile : OwnerFileIn(account.HomeDir);
    private static string OwnerFileIn(string folder) => Path.Combine(folder, ".claude.json");

    internal static ClaudeAccounts ClaudeAccountsOf(string dataDir, string homeDir, string ownerFile, DateTimeOffset now)
    {
        var all = DesktopTokens(dataDir, out var unreadable);
        var used = InUse(all, () => NewestOrganisation(dataDir));
        var command = CommandLineToken(JsonFields.ReadFile(Path.Combine(homeDir, ".credentials.json")));
        var organisation = Organisations(used) is [{ } only] ? only : null;
        var person = used.Select(t => t.Person).Distinct(StringComparer.OrdinalIgnoreCase).ToList() is [{ } one] ? one : null;
        return new(unreadable ? SavedLogin.Unreadable : State(all), command is null ? SavedLogin.None : State([command]))
        {
            Organisations = Organisations(all).Count(o => o is not null), AppWho = Whose(person, organisation), AppOrganisation = ClaudeOwner.MarkOf(organisation),
            // What it wrote about somebody who has signed out says nothing.
            Owner = command is null ? null : ClaudeOwner.Read(ownerFile), IsOneLogin = command is not null && all.Any(t => t.Value == command.Value),
        };

        SavedLogin State(List<ClaudeToken> tokens) => tokens.Count == 0 ? SavedLogin.None : tokens.Any(t => t.Expires > now) ? SavedLogin.Works : SavedLogin.RanOut;
    }

    /// The limits of the sign-in of a Claude entry that its own reading left out, for somebody else than the first. It has its own minute, so that neither keeps the other from being read.
    /// Nothing of it is saved. When Claude asks to wait, both wait.
    public static Task<UsageReport> ReadOtherAsync(Account account, string source, ReadGate gate, CancellationToken cancel = default) => EraseWork.IsUnderWay(gate.Root) ? throw new GraftException(Phrase.Of("OmniGraft is erasing its data, so no usage is read now. If it isn’t, quit OmniGraft and open it again.")) : ReadOtherOnlineAsync(account, source, gate, cancel);

    private static Task<UsageReport> ReadOtherOnlineAsync(Account account, string source, ReadGate gate, CancellationToken cancel)
    {
        Internet.Require();
        return ReadOtherAsync(account, source, gate, ClaudeHttp, cancel, a => new AccountStore(gate.Root).All().Any(now => now.Paused && now.Provider == a.Provider && (a.IsDefault ? now.IsDefault : !now.IsDefault && Files.Same(now.DataDir!, a.DataDir!))));
    }

    internal static async Task<UsageReport> ReadOtherAsync(Account account, string source, ReadGate gate, HttpClient http, CancellationToken cancel = default, Func<Account, bool>? isOff = null)
    {
        if (account.Provider != Provider.Claude || account.LimitsOnly || LimitSource.Known(source) is null) throw new ArgumentException("Only an entry of Claude has a second sign-in.", nameof(source));
        // While the first has to wait, so does this one.
        gate.RequireNoWait(account);
        try { return await ReadAsync(account with { ReadFrom = source }, gate.Second, http, cancel, isOff: isOff); }
        catch (BusyException e)
        {
            gate.Refused(account, e.Wait);
            throw;
        }
    }
}
