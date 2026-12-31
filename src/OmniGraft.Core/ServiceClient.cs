using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>What came of asking a service for its models. Without a list it still answered.</summary>
public sealed record ServiceCheck(TimeSpan Took, IReadOnlyList<string>? Models);
public sealed record ServiceReply(string Text, TimeSpan Took);

/// <summary>Asks an API service, only when the person says so. A key goes to the addresses of its own service only, and never along to another one.</summary>
public static class ServiceClient
{
    private const int Longest = 8 << 20;
    private static readonly HttpClient Web = new(Internet.Handler(InternetUse.Services, connect: TimeSpan.FromSeconds(10))) { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly TimeSpan Short = TimeSpan.FromSeconds(20), Long = TimeSpan.FromSeconds(90);

    /// Its list of models, which costs nothing. Some give it without a key too, so an answer doesn't prove that the key is good.
    public static async Task<ServiceCheck> CheckAsync(ApiService its, CancellationToken cancel = default, HttpClient? web = null)
    {
        Require(its);
        var watch = Stopwatch.StartNew();
        using var request = Request(HttpMethod.Get, ListOf(its), its, its.Reveal());
        var (code, body) = await SendAsync(request, its, Short, cancel, web);
        var took = watch.Elapsed;
        if (code is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed) return new(took, null);
        RefuseUnlessFine(code, its);
        return new(took, ModelsIn(body));
    }

    /// How long each host takes, without the key. Null where one doesn't answer.
    public static async Task<IReadOnlyList<(string Host, TimeSpan? Took)>> SpeedsAsync(ApiService its, CancellationToken cancel = default, HttpClient? web = null)
    {
        Require(its);
        Internet.Require();
        var hosts = its.OtherHosts.Prepend(ApiService.Origin(new(its.Addresses[0]))).ToList();
        // Only the first address moves, so that is the one to ask.
        var asked = its.OpenAiAddress.Length > 0 && ApiService.Origin(new(its.OpenAiAddress)) != hosts[0] ? its with { OpenAiAddress = "" } : its;
        // One after the other, as they would slow each other down.
        var all = new List<(string, TimeSpan?)>();
        foreach (var host in hosts)
        {
            TimeSpan? best = null;
            // The first one also has the connection to make.
            for (var i = 0; i < 2; i++)
            {
                var watch = Stopwatch.StartNew();
                using var request = Request(HttpMethod.Get, ListOf(asked.At(host)), its, ServiceSecret.None);
                try { await SendAsync(request, its, Short, cancel, web); }
                catch (GraftException e) when (e is not OfflineException) { break; }
                if (best is null || watch.Elapsed < best) best = watch.Elapsed;
            }
            all.Add((host, best));
        }
        return all;
    }

    public static async Task<string> BalanceAsync(ApiService its, CancellationToken cancel = default, HttpClient? web = null)
    {
        Require(its);
        if (its.Balance is not { } where) throw new GraftException(Phrase.Of("This service has no address for its balance."));
        using var request = Request(HttpMethod.Get, where.Address, its, its.Reveal());
        var (code, body) = await SendAsync(request, its, Short, cancel, web);
        RefuseUnlessFine(code, its);
        return BalanceIn(body, where) ?? throw new GraftException(Phrase.Of($"{its.Name} answered, but without the field {where.Field}."));
    }

    /// Sends one short question, which costs a little.
    public static async Task<ServiceReply> AskAsync(ApiService its, string model, string question, CancellationToken cancel = default, HttpClient? web = null)
    {
        Require(its);
        if (model.EndsWith("[1m]", StringComparison.OrdinalIgnoreCase)) model = model[..^4];
        if (!ApiService.IsModel(model)) throw new GraftException(Phrase.Of("Choose a model first."));
        var asClaude = its.ClaudeAddress.Length > 0 && (its.OpenAiAddress.Length == 0 || Bare(its.CodexModel) != model);
        using var request = Request(HttpMethod.Post, asClaude ? its.ClaudeAddress + "/v1/messages" : its.OpenAiAddress + "/responses", its, its.Reveal());
        request.Content = new StringContent(asClaude ? JsonSerializer.Serialize(new { model, max_tokens = 500, messages = new[] { new { role = "user", content = question } } })
            : JsonSerializer.Serialize(new { model, max_output_tokens = 500, input = question, store = false }), Encoding.UTF8, "application/json");
        var watch = Stopwatch.StartNew();
        var (code, body) = await SendAsync(request, its, Long, cancel, web);
        var took = watch.Elapsed;
        RefuseUnlessFine(code, its);
        return new(TextIn(body) is { Length: > 0 } text ? text : throw new GraftException(Phrase.Of($"{its.Name} answered without a text.")), took);
    }

    private static string Bare(string model) => model.EndsWith("[1m]", StringComparison.OrdinalIgnoreCase) ? model[..^4] : model;
    private static string ListOf(ApiService its) => its.OpenAiAddress.Length > 0 ? its.OpenAiAddress + "/models" : its.ClaudeAddress + "/v1/models";
    private static void Require(ApiService its) { if (its.Problem() is { } wrong) throw new GraftException(wrong); }

    private static HttpRequestMessage Request(HttpMethod method, string address, ApiService its, ServiceSecret secret)
    {
        var request = new HttpRequestMessage(method, address);
        request.Headers.Add("User-Agent", "OmniGraft");
        request.Headers.Add("Accept", "application/json");
        if (secret.Key.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret.Key);
        if (secret.Key.Length > 0 && its.KeyInHeader) request.Headers.TryAddWithoutValidation("x-api-key", secret.Key);
        if (its.ClaudeAddress.Length > 0) request.Headers.Add("anthropic-version", "2023-06-01");
        foreach (var header in secret.Headers) request.Headers.TryAddWithoutValidation(header.Name, header.Value);
        return request;
    }

    private static async Task<(HttpStatusCode Code, byte[] Body)> SendAsync(HttpRequestMessage request, ApiService its, TimeSpan most, CancellationToken cancel, HttpClient? web)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(most);
        try
        {
            using var answer = await (web ?? Web).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            await using var stream = await answer.Content.ReadAsStreamAsync(limit.Token);
            using var body = new MemoryStream();
            var part = new byte[1 << 16];
            for (int read; (read = await stream.ReadAsync(part, limit.Token)) > 0;)
            {
                if (body.Length + read > Longest) throw new GraftException(Phrase.Of($"The answer of {its.Name} is too long."));
                body.Write(part, 0, read);
            }
            return (answer.StatusCode, body.ToArray());
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new GraftException(Phrase.Of($"{its.Name} didn’t answer in time.")); }
        catch (Exception e) when (e is HttpRequestException or IOException) { throw new GraftException(Phrase.Of($"{its.Name} can’t be reached. Check the address and your connection.")); }
    }

    /// Nothing of the answer is repeated, as some services put parts of the key in it.
    private static void RefuseUnlessFine(HttpStatusCode code, ApiService its)
    {
        if ((int)code is >= 200 and < 300) return;
        throw new GraftException((int)code switch
        {
            401 or 403 => Phrase.Of($"{its.Name} doesn’t accept the key."),
            402 => Phrase.Of($"{its.Name} says there is no credit left."),
            400 or 404 or 422 => Phrase.Of($"{its.Name} doesn’t know this address or model."),
            429 => Phrase.Of($"{its.Name} asks to wait, as there were too many requests or a limit is reached."),
            >= 300 and < 400 => Phrase.Of($"{its.Name} leads to another address, which OmniGraft doesn’t follow with a key. Type that address instead."),
            >= 500 => Phrase.Of($"{its.Name} has a fault right now."),
            _ => Phrase.Of($"{its.Name} refused with code {((int)code).ToString(CultureInfo.InvariantCulture)}."),
        });
    }

    internal static IReadOnlyList<string>? ModelsIn(byte[] body)
    {
        if (Parsed(body)?.Field("data") is not { ValueKind: JsonValueKind.Array } all) return null;
        return [.. all.EnumerateArray().Select(m => m.Field("id").Text()).OfType<string>().Where(ApiService.IsModel).Distinct().Order(StringComparer.OrdinalIgnoreCase).Take(2000)];
    }

    internal static string? BalanceIn(byte[] body, ServiceBalance where)
    {
        if (Parsed(body) is not { } its) return null;
        var parts = where.Field.Split(" - ").Select(f => Number(At(its, f.Trim()))).ToList();
        if (parts.Any(p => p is null)) return null;
        var left = parts[0]!.Value - parts.Skip(1).Sum(p => p!.Value);
        var unit = where.Unit.Contains('.') ? At(its, where.Unit).Text() ?? "" : where.Unit;
        return $"{MessageNumbers.Money(left)} {new string([.. unit.Where(char.IsLetter).Take(12)])}".Trim();
    }

    private static decimal? Number(JsonElement? its) => its is { ValueKind: JsonValueKind.Number } n && n.TryGetDecimal(out var number) ? number
        : decimal.TryParse(its.Text(), NumberStyles.Number, CultureInfo.InvariantCulture, out var written) ? written : null;

    /// By names and places with dots between them, as balance_infos.0.total_balance.
    private static JsonElement? At(JsonElement its, string path)
    {
        JsonElement? at = its;
        foreach (var name in path.Split('.'))
            at = at is { ValueKind: JsonValueKind.Array } list && int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var i) ? i < list.GetArrayLength() ? list[i] : null : at.Field(name);
        return at;
    }

    internal static string TextIn(byte[] body)
    {
        if (Parsed(body) is not { } its) return "";
        // Of Claude's kind the text is in content, of OpenAI's in output with content of its own. What it thought before isn't the answer.
        IEnumerable<JsonElement> parts = its.Field("content") is { ValueKind: JsonValueKind.Array } own ? own.EnumerateArray()
            : its.Field("output") is { ValueKind: JsonValueKind.Array } output ? output.EnumerateArray().Where(o => o.Field("type").Text() == "message").SelectMany(o => o.Field("content") is { ValueKind: JsonValueKind.Array } c ? [.. c.EnumerateArray()] : Array.Empty<JsonElement>()) : [];
        var text = string.Concat(parts.Where(p => p.Field("type").Text() is "text" or "output_text").Select(p => p.Field("text").Text())).Trim();
        return text.Length > 2000 ? text[..2000] + "…" : text;
    }

    private static JsonElement? Parsed(byte[] body)
    {
        try { return StrictJson.Parse(body); }
        catch (Exception e) when (StrictJson.IsDamage(e)) { return null; }
    }
}
