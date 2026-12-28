using System.Globalization;
using System.Net;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>A fault that a maker reports on its own status page and that isn't over. The title is plain text, already shortened.
/// MayBeFixed: the maker has put in a fix and is watching it.</summary>
public sealed record ServiceFault(string Title, string Impact, DateTimeOffset? Since, bool MayBeFixed);

/// <summary>The public status pages of the makers. A request holds nothing about the person or their accounts.</summary>
public static partial class ServiceStatus
{
    private const int TitleLength = 120;

    private static readonly HttpClient Web = new(Internet.Handler(InternetUse.Faults, decompress: DecompressionMethods.All))
        { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 1 << 22 };

    /// The page for people, the only address that is ever opened. Null for Antigravity: Google's public pages cover its edition for enterprises only.
    public static string? PageOf(Provider app) => app switch { Provider.Claude => "https://status.claude.com", Provider.ChatGpt => "https://status.openai.com", Provider.Kimi => "https://status.moonshot.cn", Provider.Grok => "https://status.x.ai", _ => null };

    /// What is asked. OpenAI has no list of only the faults that aren't over.
    public static string? AddressOf(Provider app) => app switch
    {
        Provider.Claude or Provider.Kimi => PageOf(app) + "/api/v2/incidents/unresolved.json", Provider.ChatGpt => PageOf(app) + "/api/v2/incidents.json", Provider.Grok => PageOf(app) + "/feed.xml", _ => null,
    };

    /// Those with a page that can be read.
    public static IReadOnlyList<Provider> Apps { get; } = [.. Enum.GetValues<Provider>().Where(a => AddressOf(a) is not null)];

    public static string MakerOf(Provider app) => app switch { Provider.Claude => "Anthropic", Provider.ChatGpt => "OpenAI", Provider.Antigravity => "Google", _ => Commands.Maker(app) };

    /// Null when the page can't be read or there is none. With throwsOffline, no connection is an HttpRequestException instead, for a caller that then tries again soon. While OmniGraft is offline, it is an OfflineException.
    public static Task<IReadOnlyList<ServiceFault>?> ReadAsync(Provider app, CancellationToken cancel, bool throwsOffline = false) => ReadAsync(app, Web, cancel, throwsOffline);

    internal static async Task<IReadOnlyList<ServiceFault>?> ReadAsync(Provider app, HttpClient http, CancellationToken cancel, bool throwsOffline = false)
    {
        if (AddressOf(app) is not { } address) return null;
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.Add("User-Agent", "OmniGraft");
        try
        {
            using var response = await http.SendAsync(request, cancel);
            return response.StatusCode == HttpStatusCode.OK ? Parse(app, await response.Content.ReadAsStringAsync(cancel)) : null;
        }
        catch (HttpRequestException e) when (throwsOffline && e.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError) { throw; }
        // InvalidDataException: a damaged compressed answer.
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or InvalidOperationException || e is OperationCanceledException && !cancel.IsCancellationRequested) { return null; }
    }

    /// The gravest first, and of those the newest. Null when this isn't such a list.
    internal static IReadOnlyList<ServiceFault>? Parse(Provider app, string text) => (app == Provider.Grok ? ParseFeed(text) : ParseIncidents(app, text))?
        .OrderBy(f => Array.IndexOf(Impacts, f.Impact)).ThenByDescending(f => f.Since).ToList();

    private static List<ServiceFault>? ParseIncidents(Provider app, string text)
    {
        try
        {
            using var read = JsonDocument.Parse(text);
            return read.RootElement.GetProperty("incidents").EnumerateArray().Where(i => IsForAccounts(app, i)).Select(Fault).OfType<ServiceFault>().ToList();
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    /// OpenAI leaves this at errors that people do meet, so it only means that no impact was set.
    public const string NoImpact = "none";
    private static readonly string[] Impacts = ["critical", "major", "minor", NoImpact];

    private static ServiceFault? Fault(JsonElement incident)
    {
        var status = Text(incident, "status");
        // Left out are what is over and planned maintenance.
        if (!IsOpen(status) || Text(incident, "impact") is not { } impact || !Impacts.Contains(impact)) return null;
        return new(Short(Text(incident, "name") ?? ""), impact, Time(Text(incident, "started_at") ?? Text(incident, "created_at")), status == Watching);
    }

    private const string Watching = "monitoring";
    private static bool IsOpen(string? state) => state is "investigating" or "identified" or Watching;
    private static DateTimeOffset? Time(string? text) => DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null;

    /// Anthropic and Moonshot AI name the parts a fault is in. One only in Claude at other companies, for governments or for programs doesn't touch the accounts here.
    /// OpenAI names no parts, and its titles are no safe guide, so faults of its API are kept.
    private static bool IsForAccounts(Provider app, JsonElement incident)
    {
        if (!incident.TryGetProperty("components", out var parts) || parts.ValueKind != JsonValueKind.Array || parts.GetArrayLength() == 0) return true;
        string[] others = app == Provider.Kimi ? ["Open API", "Open Platform Portal"] : ["on AWS", "Microsoft Foundry", "Google Cloud", "Cloud Platforms", "for Government", "Claude Console", "Claude API"];
        return parts.EnumerateArray().Any(p => Text(p, "name") is not { } name || !others.Any(o => name.Contains(o, StringComparison.OrdinalIgnoreCase)));
    }

    private static string? Text(JsonElement its, string name) => its.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string Short(string title)
    {
        title = AccountFile.Plain(string.Join(' ', title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        return new StringInfo(title) is { LengthInTextElements: > TitleLength } much ? much.SubstringByTextElements(0, TitleLength - 1).TrimEnd() + "…" : title;
    }
}
