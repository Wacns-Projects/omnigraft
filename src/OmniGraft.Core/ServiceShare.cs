using System.Buffers.Text;
using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Takes API services to somewhere else and brings them in: from a file of OmniGraft, a link, the settings of Claude Code or the config of Codex. Keys never go out.</summary>
public static class ServiceShare
{
    public const string Link = "omnigraft://service/";
    public const int LongestLink = 8000;
    private const int Version = 1;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private sealed record Shared(int OmniGraftServices, IReadOnlyList<ApiService> Services);

    /// Without the key, the names it gave last, and what only a newer version knows, as that could be anything.
    private static ApiService Bare(ApiService its) => its with { Id = "", Secret = "", Models = [], HiddenModels = [], More = null };

    public static string ToText(IEnumerable<ApiService> services) => JsonSerializer.Serialize(new Shared(Version, [.. services.Select(Bare)]), Json);
    public static string LinkTo(ApiService its) => Link + Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(Bare(its) with { Note = "" }));

    /// Null for anything that isn't one. It comes from a website, so nothing of it counts before the person has seen it.
    public static ApiService? FromLink(string link)
    {
        if (link.Length > LongestLink || !link.StartsWith(Link, StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            var its = JsonSerializer.Deserialize<ApiService>(Base64Url.DecodeFromChars(link.AsSpan(Link.Length).TrimEnd('/')));
            return its is { IsWhole: true } && its.Problem() is null ? Bare(its) : null;
        }
        catch (Exception e) when (e is FormatException or JsonException) { return null; }
    }

    /// Those in a file. A key comes along where the other tool had it as plain text.
    public static IReadOnlyList<(ApiService Service, ServiceSecret Secret)> Read(string text)
    {
        var found = (text.TrimStart('\uFEFF').TrimStart().StartsWith('{') ? OfJson(text) : OfCodex(text)).Where(s => s.Service.Problem() is null && ApiService.ProblemOf(s.Secret) is null).Take(ApiServices.Most).ToList();
        return found.Count > 0 ? found : throw new GraftException(Phrase.Of("No API service was found in this file. OmniGraft reads its own file, the settings.json of Claude Code and the config.toml of Codex."));
    }

    private static List<(ApiService Service, ServiceSecret Secret)> OfJson(string text)
    {
        JsonElement its;
        try { its = StrictJson.Parse(Encoding.UTF8.GetBytes(text.TrimStart('\uFEFF'))); }
        catch (Exception e) when (StrictJson.IsDamage(e)) { return []; }
        if (its.Field(nameof(Shared.OmniGraftServices)) is not null)
        {
            try { return [.. (its.Deserialize<Shared>()?.Services ?? []).Where(s => s is { IsWhole: true }).Select(s => (Bare(s), ServiceSecret.None))]; }
            catch (JsonException) { return []; }
        }
        string Env(string name) => its.Field("env") is { ValueKind: JsonValueKind.Object } env ? env.Field(name).Text()?.Trim() ?? "" : "";
        var address = Env(SavedKeys.Address).TrimEnd('/');
        if (address.Length == 0) return [];
        return [(new ApiService
        {
            Name = NameOf(address), ClaudeAddress = address, Model = Env("ANTHROPIC_MODEL"), Opus = Env("ANTHROPIC_DEFAULT_OPUS_MODEL"), Sonnet = Env("ANTHROPIC_DEFAULT_SONNET_MODEL"), Haiku = Env("ANTHROPIC_DEFAULT_HAIKU_MODEL"),
            KeyInHeader = Env(SavedKeys.Token).Length == 0 && Env(SavedKeys.Key).Length > 0,
        }, new ServiceSecret(Env(SavedKeys.Token) is { Length: > 0 } token ? token : Env(SavedKeys.Key), ApiService.HeadersIn(Env(SavedKeys.Headers)) ?? []))];
    }

    private static List<(ApiService Service, ServiceSecret Secret)> OfCodex(string text)
    {
        if (Toml.Parse(text) is not { } its || its.GetValueOrDefault("model_providers") is not Dictionary<string, object> all) return [];
        static string Word(Dictionary<string, object> of, string name) => (of.GetValueOrDefault(name) as string)?.Trim() ?? "";
        return [.. all.Where(p => p.Value is Dictionary<string, object>).Select(p =>
        {
            var one = (Dictionary<string, object>)p.Value;
            var headers = (one.GetValueOrDefault("http_headers") as Dictionary<string, object> ?? []).Where(h => h.Value is string).Select(h => new ServiceHeader(h.Key, (string)h.Value)).ToList();
            return (new ApiService { Name = Word(one, "name") is { Length: > 0 } name ? name : p.Key, OpenAiAddress = Word(one, "base_url").TrimEnd('/'), CodexModel = Word(its, "model_provider") == p.Key ? Word(its, "model") : "" }, new ServiceSecret(Word(one, "experimental_bearer_token"), headers));
        })];
    }

    private static string NameOf(string address) => Uri.TryCreate(address, UriKind.Absolute, out var its) ? its.Host : address;
}
