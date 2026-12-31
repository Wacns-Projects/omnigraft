using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>The files in which the commands of Claude, Kimi and Grok keep a sign-in, to take it to another PC. Only the parts that are the sign-in, and none for another service than the maker's own.</summary>
internal static partial class SavedLogins
{
    private const int Longest = 256 * 1024;

    /// The place in the folder of the account, or null for an app whose sign-in can't go along.
    public static string? FileOf(Provider app) => app switch { Provider.Claude => ".credentials.json", Provider.Grok => "auth.json", Provider.Kimi => @"credentials\kimi-code.json", _ => null };
    public static string? PathIn(Provider app, string home) => FileOf(app) is { } file ? Path.Combine(home, file) : null;

    /// Null when nobody is signed in there.
    public static JsonObject? Read(Provider app, string home) =>
        PathIn(app, home) is { } file && new FileInfo(file) is { Exists: true, Length: <= Longest } && JsonFields.ReadFile(file) is { } its ? Part(app, its) : null;

    /// What is written of a sign-in, whoever hands it over. Null when it is none.
    public static JsonObject? Part(Provider app, JsonElement its)
    {
        if (its.ValueKind != JsonValueKind.Object) return null;
        if (app == Provider.Claude)
            return its.Field("claudeAiOauth") is { ValueKind: JsonValueKind.Object } login && Usage.CommandLineToken(its) is not null ? new() { ["claudeAiOauth"] = JsonObject.Create(login) } : null;
        if (app == Provider.Kimi) return Has(its, "access_token") && Has(its, "refresh_token") ? JsonObject.Create(its) : null;
        if (app != Provider.Grok) return null;
        var kept = new JsonObject();
        foreach (var one in its.EnumerateObject().Where(p => OfXai().IsMatch(p.Name) && p.Value.ValueKind == JsonValueKind.Object && p.Value.Field("auth_mode").Text() == "oidc" && Has(p.Value, "key"))) kept[one.Name] = JsonObject.Create(one.Value);
        return kept.Count > 0 ? kept : null;
    }

    public static byte[] Bytes(JsonObject login) => Encoding.UTF8.GetBytes(login.ToJsonString());
    private static bool Has(JsonElement its, string name) => its.Field(name).Text() is { Length: > 0 };

    /// Named by the address of the service that gave it.
    [GeneratedRegex(@"\Ahttps://([a-z0-9-]+\.)?x\.ai([/:]|\z)", RegexOptions.CultureInvariant)] private static partial Regex OfXai();
}
