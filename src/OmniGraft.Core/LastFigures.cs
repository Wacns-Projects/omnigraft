using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OmniGraft.Core;

/// <summary>What was last known about an account's limits. It holds no login and no email address.</summary>
public sealed record Figures(DateTimeOffset Read, DateTimeOffset Created, IReadOnlyList<Limit> Limits)
{
    public string? Plan { get; init; }
    public SavedResets? SavedResets { get; init; }
    public Spending? Spending { get; init; }
    /// The sign-in they were read with, as in UsageReport.
    public string? Source { get; init; }
    /// When the service was last asked, whether or not it answered.
    public DateTimeOffset? Asked { get; init; }
    /// The service asked to be left alone until then.
    public DateTimeOffset? WaitUntil { get; init; }
    /// Tells whether somebody else has signed in since, or another organisation is in use, without saying which.
    public string? Who { get; init; }
    /// The mark that the past readings of the same allowance have.
    public string? WhosePast { get; init; }
    /// The Claude sign-in they were read with, to compare with others on this PC.
    public ClaudeLogin? ReadAs { get; init; }
    /// The reading of which limits were left out here, because they have reset since. Null when none were.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DateTimeOffset? OverOf { get; init; }

    public static string? Mark(Account account, string? who) => string.IsNullOrEmpty(who) ? null
        : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{account.DataDir}|{account.Created:O}|{who.ToUpperInvariant()}")))[..8];

    /// By which the figures of an account are kept: its data folder, or the app's name for its own account.
    public static string KeyOf(Account account) => account.DataDir ?? Providers.Key(account.Provider) + " default";

    /// The mark of whoever is signed in, or null when the sign-in names nobody. Organisation is Usage.OrganisationMark.
    public static string? WhoIs(Account account, SignIn signIn) => signIn.Organisation ?? Mark(account, signIn.Allowance ?? signIn.Email);

    /// A ChatGPT sign-in that names nobody is an API key, which has no plan and shares nothing.
    public static bool IsKey(Account account, SignIn? signIn) => account.Provider == Provider.ChatGpt && signIn is { SignedIn: true, Email: null, Allowance: null };

    /// Whether figures with this mark are of whoever is signed in now. Null when nothing tells: a sign-in can name nobody.
    public static bool? AreOf(Account account, SignIn signIn, string? who)
    {
        if (who is null) return null;
        if (IsKey(account, signIn)) return false;
        // No figures are read with a sign-in of Grok that names nobody.
        if (account.Provider == Provider.Grok && signIn is { SignedIn: true, Email: null, Allowance: null }) return false;
        // Up to 0.3.1, the mark was of the email address alone.
        return WhoIs(account, signIn) is { } now ? who == now || who == Mark(account, signIn.Email) : null;
    }

    /// Whether it is certain that figures are of somebody else than whoever is signed in now, or of another organisation.
    public static bool AreAnothers(Account account, SignIn signIn, string? who, ClaudeLogin? readAs, string? source) =>
        readAs is not null && signIn.Claude?.Of(source) is { } its && its.IsAnother(readAs) || AreOf(account, signIn, who) == false;

    /// The same, or they were read with the sign-in that the person doesn't want used any more.
    public static bool AreLeftOut(Account account, SignIn signIn, string? who, ClaudeLogin? readAs, string? source) =>
        source is not null && LimitSource.Known(account.ReadFrom) is { } from && from != source || AreAnothers(account, signIn, who, readAs, source);

    /// A limit that has reset since says nothing about now.
    public static bool StillHolds(Limit limit, DateTimeOffset read, DateTimeOffset now) =>
        limit.Resets is { } resets ? resets > now : now - read < (limit.Window ?? TimeSpan.FromDays(1));
}

/// <summary>The last figures of every account, in limits.json beside accounts.json, to show at once when the app starts.</summary>
public sealed class LastFigures(string root)
{
    private readonly Lock gate = new();
    private string Place => Path.Combine(root, "limits.json");

    /// By Figures.KeyOf. An unreadable file only means nothing is known yet.
    public IReadOnlyDictionary<string, Figures> Load()
    {
        try
        {
            lock (gate)
                return (JsonSerializer.Deserialize<Dictionary<string, Figures?>>(File.ReadAllText(Place)) ?? [])
                    .Where(f => f.Value?.Limits is { } limits && limits.All(l => l is { Name: not null })).ToDictionary(f => f.Key, f => f.Value!);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return new Dictionary<string, Figures>(); }
    }

    public void Save(IReadOnlyDictionary<string, Figures> figures)
    {
        lock (gate) Files.WriteAtomic(Place, JsonSerializer.Serialize(figures));
    }
}
