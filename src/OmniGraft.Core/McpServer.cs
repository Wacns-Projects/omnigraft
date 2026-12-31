using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OmniGraft.Core;

/// <summary>Speaks the Model Context Protocol over standard input and output, with tools and nothing else. It serves clients of the newest
/// version, where every request stands by itself, and those that begin with "initialize": https://modelcontextprotocol.io/specification/2026-07-28/basic/versioning</summary>
internal sealed class McpServer(IReadOnlyList<McpTool> tools, string instructions, TimeSpan? grace = null)
{
    internal const string Newest = "2026-07-28";
    // Not 2025-03-26, which asks for several messages in one line.
    private static readonly string[] Older = ["2025-11-25", "2025-06-18"];
    private const int Longest = 1 << 20;
    private const int ParseError = -32700, InvalidRequest = -32600, MethodNotFound = -32601, InvalidParams = -32602, UnsupportedVersion = -32022;
    private const string Meta = "io.modelcontextprotocol/";
    // Names in other alphabets stay readable. This is never put into a web page.
    internal static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly SemaphoreSlim writing = new(1), working = new(1), asking = new(1);
    private readonly Dictionary<string, CancellationTokenSource> calls = [];
    private bool isOlder;

    private sealed class Refusal(int code, string message, JsonObject? about = null) : Exception(message)
    {
        public int Code => code;
        public JsonObject? About => about;
    }

    /// Ends when the input does. With `end` it ends at once, also in the middle of a call.
    public async Task RunAsync(Stream input, Stream output, CancellationToken end = default)
    {
        // Nothing can stop a program from waiting for its input, so that is left behind.
        try { await ServeAsync(input, output, end).WaitAsync(end); }
        catch (OperationCanceledException) when (end.IsCancellationRequested) { }
    }

    private async Task ServeAsync(Stream input, Stream output, CancellationToken end)
    {
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(end);
        var under = new List<Task>();
        await foreach (var line in Lines(input))
        {
            under.RemoveAll(t => t.IsCompleted);
            if (Take(line, output, ended.Token) is { } task) under.Add(task);
        }
        // Whoever closes the input at once after a question may still read the answer.
        try { await Task.WhenAll(under).WaitAsync(grace ?? TimeSpan.FromSeconds(2)); }
        catch (Exception e) when (e is TimeoutException or IOException or ObjectDisposedException) { }
        await ended.CancelAsync();
    }

    /// Reads one message, and answers it at once or in the task that is handed back.
    private Task? Take(byte[]? line, Stream output, CancellationToken ended)
    {
        if (line is null) return Send(output, Error(null, InvalidRequest, "The message is too long"));
        JsonElement message;
        try
        {
            new UTF8Encoding(false, throwOnInvalidBytes: true).GetCharCount(line);
            using var read = JsonDocument.Parse(line);
            message = read.RootElement.Clone();
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException) { return Send(output, Error(null, ParseError, "Parse error")); }

        if (message.ValueKind != JsonValueKind.Object) return Send(output, Error(null, InvalidRequest, "Invalid request"));
        var hasId = message.TryGetProperty("id", out var its);
        // Text() is null also for a string that isn't proper Unicode, which couldn't be written back.
        if (hasId && its.ValueKind != JsonValueKind.Number && message.Field("id").Text() is null && its.GetRawText() != "\"\"") return Send(output, Error(null, InvalidRequest, "The id must be a string or a number"));
        var id = hasId ? its.GetRawText() : null;
        if (message.Field("method").Text() is not { } method)
            // This server asks nothing, so an answer is for nobody.
            return hasId && (message.TryGetProperty("result", out _) || message.TryGetProperty("error", out _)) ? null : Send(output, Error(id, InvalidRequest, "Invalid request"));
        if (id is null) { if (method == "notifications/cancelled") Cancel(message.Field("params").Field("requestId")); return null; }
        if (message.Field("jsonrpc").Text() != "2.0") return Send(output, Error(id, InvalidRequest, "Invalid request"));

        try
        {
            JsonElement? given = message.TryGetProperty("params", out var said) ? said.ValueKind == JsonValueKind.Object ? said : throw new Refusal(InvalidParams, "params must be an object") : null;
            var isNewest = IsNewest(method, given);
            if (method == "tools/call") return CallAsync(id, given, isNewest, output, ended);
            return Send(output, Result(id, Answer(method, given, isNewest), isNewest));
        }
        catch (Refusal e) { return Send(output, Error(id, e.Code, e.Message, e.About)); }
    }

    /// Whether the request is of the newest version. Refuses one that says neither that nor came after "initialize".
    private bool IsNewest(string method, JsonElement? given)
    {
        if (method == "initialize") return false;
        var meta = given.Field("_meta");
        if (meta.Field(Meta + "protocolVersion") is { } version)
        {
            var wanted = ((JsonElement?)version).Text() ?? throw new Refusal(InvalidParams, $"{Meta}protocolVersion must be a string");
            if (wanted != Newest)
                throw new Refusal(UnsupportedVersion, "Unsupported protocol version", new() { ["supported"] = Array([Newest, .. Older]), ["requested"] = wanted });
            if (meta.Field(Meta + "clientCapabilities") is not { ValueKind: JsonValueKind.Object }) throw new Refusal(InvalidParams, $"_meta needs {Meta}clientCapabilities");
            return true;
        }
        if (method == "server/discover" || !isOlder && method != "ping") throw new Refusal(InvalidParams, $"_meta needs {Meta}protocolVersion");
        return false;
    }

    private JsonObject Answer(string method, JsonElement? given, bool isNewest)
    {
        switch (method)
        {
            case "initialize":
                var wanted = given.Field("protocolVersion").Text() ?? throw new Refusal(InvalidParams, "protocolVersion is missing");
                isOlder = true;
                return new() { ["protocolVersion"] = Older.Contains(wanted) ? wanted : Older[0], ["capabilities"] = Capabilities(), ["serverInfo"] = Server(), ["instructions"] = instructions };
            case "server/discover":
                return Kept(new() { ["supportedVersions"] = Array([Newest, .. Older]), ["capabilities"] = Capabilities(), ["instructions"] = instructions });
            case "ping" when !isNewest: return [];
            case "tools/list":
                if (given.Field("cursor") is not null) throw new Refusal(InvalidParams, "There is no further page");
                var list = new JsonObject { ["tools"] = new JsonArray([.. tools.Select(t => t.Describe())]) };
                return isNewest ? Kept(list) : list;
            default: throw new Refusal(MethodNotFound, "Method not found");
        }

        static JsonObject Capabilities() => new() { ["tools"] = new JsonObject() };
        // The tools stay the same as long as this runs.
        static JsonObject Kept(JsonObject answer) { (answer["ttlMs"], answer["cacheScope"]) = (3_600_000, "private"); return answer; }
    }

    private Task CallAsync(string id, JsonElement? given, bool isNewest, Stream output, CancellationToken ended)
    {
        var tool = given.Field("name").Text() is { } name ? tools.FirstOrDefault(t => t.Name == name) ?? throw new Refusal(InvalidParams, "Unknown tool") : throw new Refusal(InvalidParams, "name is missing");
        var arguments = given.Field("arguments");
        if (arguments is { ValueKind: not JsonValueKind.Object }) throw new Refusal(InvalidParams, "arguments must be an object");
        var stop = CancellationTokenSource.CreateLinkedTokenSource(ended);
        lock (calls) if (!calls.TryAdd(id, stop)) { stop.Dispose(); throw new Refusal(InvalidRequest, "This id is in use"); }
        return Task.Run(async () =>
        {
            try
            {
                string text;
                var failed = false;
                // One after the other, so that many questions at once don't keep the PC busy.
                var turn = tool.IsLong ? asking : working;
                await turn.WaitAsync(stop.Token);
                try { text = await tool.Run(arguments, stop.Token); }
                catch (McpProblem e) { (text, failed) = (e.Message, true); }
                // What it says could hold a path.
                catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException)) { (text, failed) = ("OmniGraft couldn't read this. Open OmniGraft to see what is wrong.", true); }
                finally { turn.Release(); }
                stop.Token.ThrowIfCancellationRequested();
                await Send(output, Result(id, new() { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }), ["isError"] = failed }, isNewest));
            }
            // Nobody waits for the answer any more.
            catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException) { }
            finally { lock (calls) calls.Remove(id); stop.Dispose(); }
        }, CancellationToken.None);
    }

    private void Cancel(JsonElement? id)
    {
        if (id is { } its) lock (calls) if (calls.GetValueOrDefault(its.GetRawText()) is { } call) call.Cancel();
    }

    private static JsonObject Server() => new() { ["name"] = "omnigraft", ["title"] = "OmniGraft", ["version"] = typeof(McpServer).Assembly.GetName().Version!.ToString(3) };
    private static JsonArray Array(IEnumerable<string> texts) => new([.. texts.Select(t => (JsonNode)t)]);

    private static JsonObject Result(string id, JsonObject result, bool isNewest)
    {
        if (isNewest) (result["resultType"], result["_meta"]) = ("complete", new JsonObject { [Meta + "serverInfo"] = Server() });
        return new() { ["jsonrpc"] = "2.0", ["id"] = JsonNode.Parse(id), ["result"] = result };
    }

    /// Without an id when it couldn't be read.
    private static JsonObject Error(string? id, int code, string message, JsonObject? about = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };
        if (about is not null) error["data"] = about;
        var answer = new JsonObject { ["jsonrpc"] = "2.0" };
        if (id is not null) answer["id"] = JsonNode.Parse(id);
        answer["error"] = error;
        return answer;
    }

    private async Task Send(Stream output, JsonObject message)
    {
        // Line breaks inside a text are written as \n, so the one at the end is the only one.
        var bytes = Encoding.UTF8.GetBytes(message.ToJsonString(Json) + "\n");
        await writing.WaitAsync();
        try { await output.WriteAsync(bytes); await output.FlushAsync(); }
        finally { writing.Release(); }
    }

    /// The lines that aren't empty. Null stands for one that is too long.
    private static async IAsyncEnumerable<byte[]?> Lines(Stream input)
    {
        var part = new byte[1 << 14];
        using var line = new MemoryStream();
        var (tooLong, isFirst) = (false, true);
        while (true)
        {
            int count;
            // The other side is gone.
            try { count = await input.ReadAsync(part); } catch (IOException) { count = 0; }
            var from = 0;
            while (from < count)
            {
                var at = System.Array.IndexOf(part, (byte)'\n', from, count - from);
                var to = at < 0 ? count : at;
                if (line.Length + to - from > Longest) tooLong = true;
                if (!tooLong) line.Write(part, from, to - from);
                from = to + 1;
                if (at >= 0 && End() is var (has, whole) && has) yield return whole;
            }
            if (count > 0) continue;
            if (End() is var (left, last) && left) yield return last;
            yield break;
        }

        (bool Has, byte[]? Line) End()
        {
            var bytes = line.ToArray().AsSpan();
            if (isFirst && bytes.StartsWith(Encoding.UTF8.Preamble)) bytes = bytes[3..];
            var its = bytes.Trim(" \t\r"u8).ToArray();
            var wasTooLong = tooLong;
            line.SetLength(0);
            (tooLong, isFirst) = (false, false);
            return (wasTooLong || its.Length > 0, wasTooLong ? null : its);
        }
    }
}

/// <summary>Something the assistant can put right or tell the person. The message is sent, so it never holds a path or a name.</summary>
internal sealed class McpProblem(string message) : Exception(message);

/// <summary>A choice of a tool, one of a few words.</summary>
internal sealed record McpChoice(string Name, string About, IReadOnlyList<string> Values)
{
    /// How many letters fit, for a text of the assistant's own.
    public int Longest { get; init; }
    public bool IsNeeded { get; init; }

    public JsonObject Describe()
    {
        var its = new JsonObject { ["type"] = "string", ["description"] = About };
        if (Longest > 0) its["maxLength"] = Longest; else its["enum"] = new JsonArray([.. Values.Select(v => (JsonNode)v)]);
        return its;
    }

    public string Read(string? word) => Longest > 0 ? word is { Length: > 0 } && word.Length <= Longest ? word : throw new McpProblem($"{Name} must be a text of 1 to {Longest} letters.")
        : word is not null && Values.Contains(word) ? word : throw new McpProblem($"{Name} must be one of {string.Join(", ", Values)}.");
}

/// <summary>Something to look up, or to do when the person turned that on.</summary>
/// <param name="IsOnline">Whether it asks a public page.</param>
internal sealed record McpTool(string Name, string Title, string About, IReadOnlyList<McpChoice> Choices, bool IsOnline, Func<IReadOnlyDictionary<string, string>, CancellationToken, Task<JsonObject>> Look)
{
    /// Whether it does something, and whether that can end what somebody works on.
    public bool Changes { get; init; }
    public bool Ends { get; init; }
    /// Others don't wait for it.
    public bool IsLong { get; init; }

    public JsonObject Describe() => new()
    {
        ["name"] = Name, ["title"] = Title, ["description"] = About,
        ["inputSchema"] = new JsonObject
        {
            ["type"] = "object", ["additionalProperties"] = false,
            ["properties"] = new JsonObject(Choices.Select(c => KeyValuePair.Create(c.Name, (JsonNode?)c.Describe()))),
            ["required"] = new JsonArray([.. Choices.Where(c => c.IsNeeded).Select(c => (JsonNode)c.Name)]),
        },
        ["annotations"] = new JsonObject { ["readOnlyHint"] = !Changes, ["destructiveHint"] = Ends, ["idempotentHint"] = !IsLong, ["openWorldHint"] = IsOnline },
    };

    public async Task<string> Run(JsonElement? arguments, CancellationToken cancel)
    {
        var chosen = new Dictionary<string, string>();
        if (arguments is { } given)
            foreach (var one in given.EnumerateObject())
            {
                if (Choices.FirstOrDefault(c => one.NameEquals(c.Name)) is not { } choice)
                    throw new McpProblem(Choices.Count == 0 ? "This tool takes no arguments." : $"This tool takes only {string.Join(", ", Choices.Select(c => c.Name))}.");
                chosen[choice.Name] = choice.Read(((JsonElement?)one.Value).Text());
            }
        if (Choices.FirstOrDefault(c => c.IsNeeded && !chosen.ContainsKey(c.Name)) is { } missing) throw new McpProblem($"{missing.Name} is missing.");
        return (await Look(chosen, cancel)).ToJsonString(McpServer.Json);
    }
}
