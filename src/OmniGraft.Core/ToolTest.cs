using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>What a connected tool said about itself, in its own words.</summary>
public sealed record ToolAnswer(string Name, IReadOnlyList<string> Offers);

/// <summary>Asks a connected tool (MCP server) what it offers, once, and ends it again: https://modelcontextprotocol.io/specification/2025-11-25/basic/lifecycle</summary>
internal static class ToolTest
{
    private const int Longest = 4 << 20;
    /// The first start of some gets them from the internet.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);
    private static readonly HttpClient Web = new(Internet.Handler(InternetUse.Tools, connect: TimeSpan.FromSeconds(10))) { Timeout = Timeout.InfiniteTimeSpan };

    private static string Hello => Message(1, "initialize", new() { ["protocolVersion"] = "2025-11-25", ["capabilities"] = new JsonObject(), ["clientInfo"] = new JsonObject { ["name"] = "OmniGraft", ["version"] = "1" } });
    private static string Ready => new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" }.ToJsonString();
    private static string Offers => Message(2, "tools/list", []);
    private static string Message(int id, string method, JsonObject about) => new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = about }.ToJsonString();

    public static async Task<ToolAnswer> AskAsync(JsonObject its, CancellationToken end, HttpClient? web = null, TimeSpan? patience = null)
    {
        using var enough = CancellationTokenSource.CreateLinkedTokenSource(end);
        enough.CancelAfter(patience ?? Patience);
        try
        {
            its = (JsonObject)Filled(its)!;
            var url = ToolShelf.Text(its["url"]) ?? ToolShelf.Text(its["serverUrl"]);
            return url is null ? await OfProgramAsync(its, enough.Token) : await OfAddressAsync(url, its, web ?? Web, enough.Token);
        }
        catch (OperationCanceledException) when (!end.IsCancellationRequested) { throw new GraftException(Phrase.Of("It gave no answer in time.")); }
    }

    /// Claude puts variables of this PC in the place of ${NAME} or ${NAME:-usual}.
    internal static JsonNode? Filled(JsonNode? node) => node switch
    {
        JsonObject all => new JsonObject(all.Select(p => new KeyValuePair<string, JsonNode?>(p.Key, Filled(p.Value)))),
        JsonArray list => new JsonArray([.. list.Select(Filled)]),
        JsonValue value when ToolShelf.Text(value) is { } text => Regex.Replace(text, @"\$\{([A-Za-z_][A-Za-z0-9_]*)(?::-([^}]*))?\}", m =>
            Environment.GetEnvironmentVariable(m.Groups[1].Value) ?? (m.Groups[2].Success ? m.Groups[2].Value : throw new GraftException(Phrase.Of($"It needs the variable {m.Groups[1].Value}, which isn’t set on this PC.")))),
        _ => node?.DeepClone(),
    };

    private static async Task<ToolAnswer> OfProgramAsync(JsonObject its, CancellationToken end)
    {
        var command = ToolShelf.Text(its["command"]) ?? throw new GraftException(Phrase.Of("It has neither a command nor an address."));
        var args = ToolShelf.TextsOf(its["args"]);
        var file = Find(command, Commands.SavedPath()) ?? throw new GraftException(Phrase.Of($"The program “{Path.GetFileName(command)}” wasn’t found on this PC."));
        // Windows reads the words for a script a second time, and signs like these would do something else there.
        if (Path.GetExtension(file).ToLowerInvariant() is ".cmd" or ".bat" && args.Any(a => a.AsSpan().IndexOfAny("&|<>^%\"!\r\n") >= 0)) throw new GraftException(Phrase.Of("Its command has signs that can’t be handed over safely here. Test it in the app itself."));
        var start = new ProcessStartInfo(file, args)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = ToolShelf.Text(its["cwd"]) is { } folder && Directory.Exists(folder) ? folder : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        start.Environment["PATH"] = Commands.SavedPath();
        foreach (var (name, value) in its["env"] as JsonObject ?? []) if (ToolShelf.Text(value) is { } text) start.Environment[name] = text;
        using var process = Begin(start);
        try
        {
            // It can stop when nobody reads this. It can have keys in it, so it isn't shown.
            process.ErrorDataReceived += (_, _) => { };
            process.BeginErrorReadLine();
            var lines = new Queue<char>();
            await Say(Hello);
            var hello = await Answer(1);
            await Say(Ready);
            await Say(Offers);
            return Said(hello, await Answer(2));

            async Task Say(string line)
            {
                try { await process.StandardInput.WriteAsync((line + "\n").AsMemory(), end); await process.StandardInput.FlushAsync(end); }
                catch (IOException) { throw Ended(); }
            }
            async Task<JsonObject> Answer(int id)
            {
                while (await Line() is { } line) if (Mine(line, id) is { } its) return its;
                throw Ended();
            }
            async Task<string?> Line()
            {
                var text = new StringBuilder();
                var some = new char[4096];
                while (true)
                {
                    while (lines.TryDequeue(out var c))
                    {
                        if (c == '\n') return text.ToString();
                        text.Append(c);
                    }
                    if (text.Length > Longest) throw new GraftException(Phrase.Of("Its answer is too long."));
                    var count = await process.StandardOutput.ReadAsync(some, end);
                    if (count == 0) return text.Length > 0 ? text.ToString() : null;
                    foreach (var c in some.AsSpan(0, count)) lines.Enqueue(c);
                }
            }
        }
        finally
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException or NotSupportedException) { }
        }
        static GraftException Ended() => new(Phrase.Of("It started and ended again without an answer. Its command or a key may be wrong."));
    }

    private static Process Begin(ProcessStartInfo start)
    {
        try { return Process.Start(start)!; }
        catch (System.ComponentModel.Win32Exception) { throw new GraftException(Phrase.Of("Windows couldn’t start it.")); }
    }

    /// As a terminal would, but never one that lies in the folder where OmniGraft runs.
    internal static string? Find(string command, string path)
    {
        var endings = Path.HasExtension(command) ? [""] : new[] { ".com", ".exe", ".bat", ".cmd" };
        if (command.AsSpan().IndexOfAny('\\', '/') >= 0) return Path.IsPathFullyQualified(command) ? endings.Select(e => command + e).FirstOrDefault(File.Exists) : null;
        return path.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(f => Environment.ExpandEnvironmentVariables(f.Trim('"', ' '))).Where(Path.IsPathFullyQualified)
            .SelectMany(f => endings.Select(e => Path.Combine(f, command + e))).FirstOrDefault(File.Exists);
    }

    private static async Task<ToolAnswer> OfAddressAsync(string url, JsonObject its, HttpClient web, CancellationToken end)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var at) || at.Scheme is not ("https" or "http")) throw new GraftException(Phrase.Of("The address has to begin with https:// or http://."));
        if (ToolShelf.Text(its["type"]) == "sse") throw new GraftException(Phrase.Of("It uses an older kind of connection that can only be tested in the app itself."));
        string? session = null, version = null;
        var hello = await Ask(Hello, 1) ?? throw Strange();
        version = ToolShelf.Text((hello["result"] as JsonObject)?["protocolVersion"]);
        await Ask(Ready, 0);
        return Said(hello, await Ask(Offers, 2) ?? throw Strange());

        async Task<JsonObject?> Ask(string text, int id)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, at) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
            request.Headers.Accept.Add(new("application/json"));
            request.Headers.Accept.Add(new("text/event-stream"));
            foreach (var key in new[] { "headers", "http_headers" }) foreach (var (name, value) in its[key] as JsonObject ?? []) if (ToolShelf.Text(value) is { } its2) request.Headers.TryAddWithoutValidation(name, its2);
            // The ones of Codex, which name a variable of this PC.
            foreach (var (name, value) in its["env_http_headers"] as JsonObject ?? []) if (ToolShelf.Text(value) is { } from && Environment.GetEnvironmentVariable(from) is { } its3) request.Headers.TryAddWithoutValidation(name, its3);
            if ((ToolShelf.Text(its["bearer_token_env_var"]) ?? ToolShelf.Text(its["bearerTokenEnvVar"])) is { } variable && Environment.GetEnvironmentVariable(variable) is { } token) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (session is not null) request.Headers.TryAddWithoutValidation("Mcp-Session-Id", session);
            if (version is not null) request.Headers.TryAddWithoutValidation("MCP-Protocol-Version", version);
            HttpResponseMessage response;
            try { response = await web.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, end); }
            catch (HttpRequestException) { throw new GraftException(Phrase.Of("Its address couldn’t be reached.")); }
            using (response)
            {
                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new GraftException(Phrase.Of("It answers, but wants a sign-in or another key. Many tools ask for the sign-in in the app the first time they are used."));
                if (!response.IsSuccessStatusCode) throw new GraftException(Phrase.Of($"Its address answered with the error {(int)response.StatusCode}."));
                if (response.Headers.TryGetValues("Mcp-Session-Id", out var given)) session = given.FirstOrDefault();
                if (id == 0) return null;
                try
                {
                    using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(end), Encoding.UTF8);
                    var isStream = response.Content.Headers.ContentType?.MediaType == "text/event-stream";
                    var (all, line, some, count) = (0, new StringBuilder(), new char[4096], 0);
                    while ((count = await reader.ReadAsync(some, end)) > 0)
                    {
                        if ((all += count) > Longest) throw new GraftException(Phrase.Of("Its answer is too long."));
                        foreach (var c in some.AsSpan(0, count).ToArray())
                        {
                            if (!isStream || c is not ('\r' or '\n')) { line.Append(c); continue; }
                            // Each message is on a line of its own, as nobody breaks JSON there.
                            if (line.ToString() is var said && said.StartsWith("data:", StringComparison.Ordinal) && Mine(said[5..], id) is { } mine) return mine;
                            line.Clear();
                        }
                    }
                    var rest = line.ToString();
                    return Mine(rest.StartsWith("data:", StringComparison.Ordinal) ? rest[5..] : rest, id);
                }
                catch (Exception e) when (e is IOException or HttpRequestException) { throw new GraftException(Phrase.Of("Its address couldn’t be reached.")); }
            }
        }
        static GraftException Strange() => new(Phrase.Of("There is something at its address, but it doesn’t answer as a connected tool does."));
    }

    /// Others can be news or questions of its own.
    private static JsonObject? Mine(string line, int id)
    {
        try { return JsonNode.Parse(line) is JsonObject its && its["id"] is JsonValue value && value.TryGetValue<int>(out var number) && number == id && (its.ContainsKey("result") || its.ContainsKey("error")) ? its : null; }
        catch (Exception e) when (e is JsonException or ArgumentException) { return null; }
    }

    private static ToolAnswer Said(JsonObject hello, JsonObject offers)
    {
        if (hello["result"] is not JsonObject about) throw new GraftException(Phrase.Of("It answered with an error."));
        // One without tools can still offer texts, and says so with an error here.
        var names = ((offers["result"] as JsonObject)?["tools"] as JsonArray ?? []).OfType<JsonObject>().Select(t => ToolShelf.Text(t["name"])).OfType<string>();
        return new(Clean(ToolShelf.Text((about["serverInfo"] as JsonObject)?["name"]) ?? ""), [.. names.Take(500).Select(Clean)]);
        static string Clean(string text) => new([.. text.Where(c => !char.IsControl(c)).Take(60)]);
    }
}
