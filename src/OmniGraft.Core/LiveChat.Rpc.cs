using System.Text.Json;
using System.Text.Json.Nodes;

namespace OmniGraft.Core;

/// <summary>The commands that talk in JSON-RPC 2.0, one message a line. Each side asks the other with numbers of its own.</summary>
internal abstract class RpcLive(ILiveWire wire, LiveStart start, bool namesVersion) : LiveChat(wire, start)
{
    private readonly Dictionary<long, TaskCompletionSource<JsonElement?>> asked = [];
    /// The ID of a question as it came, which can be a number or a text.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, JsonNode> questions = new();
    private long next;

    /// Those that have no answer yet.
    protected ICollection<string> Unanswered => questions.Keys;

    private JsonObject Line() => namesVersion ? new() { ["jsonrpc"] = "2.0" } : [];

    protected static JsonObject Us => new() { ["name"] = "omnigraft", ["title"] = "OmniGraft", ["version"] = typeof(RpcLive).Assembly.GetName().Version?.ToString(3) ?? "1" };

    /// Sends it, and gives what will be the answer.
    /// <param name="inOrder">What follows on the answer comes before the next line is read. It must not wait for anything.</param>
    protected async Task<Task<JsonElement?>> BeginCallAsync(string method, JsonObject about, bool inOrder = false)
    {
        var (id, answer) = (Interlocked.Increment(ref next), new TaskCompletionSource<JsonElement?>(inOrder ? TaskCreationOptions.None : TaskCreationOptions.RunContinuationsAsynchronously));
        lock (asked) asked[id] = answer;
        Over.Register(() => answer.TrySetCanceled());
        var line = Line();
        (line["method"], line["id"], line["params"]) = (method, id, about);
        await PutAsync(line);
        return answer.Task;
    }

    protected async Task<JsonElement?> CallAsync(string method, JsonObject about, CancellationToken cancel) => await (await BeginCallAsync(method, about)).WaitAsync(cancel);

    protected async Task<JsonElement?> CallAsync(string method, JsonObject about)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Over);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        return await CallAsync(method, about, limit.Token);
    }

    protected Task NotifyAsync(string method, JsonObject about)
    {
        var line = Line();
        (line["method"], line["params"]) = (method, about);
        return PutAsync(line);
    }

    private protected override void Take(JsonElement line)
    {
        if (line.Field("method").Text() is { } method)
        {
            if (!line.TryGetProperty("id", out var its) || its.ValueKind is not (JsonValueKind.Number or JsonValueKind.String)) { Told(method, line.Field("params")); return; }
            var key = its.GetRawText();
            questions[key] = Node(its)!;
            // Never an approval for what isn't known, nor for what comes after the person stopped it.
            if (IsStopping ? !Refused(key, method) : !Asked(key, method, line.Field("params"))) _ = RefuseAsync(key).ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
            return;
        }
        if (line.Field("id").Number() is not { } number) return;
        TaskCompletionSource<JsonElement?>? waits;
        lock (asked) asked.Remove((long)number, out waits);
        if (line.Field("error") is { } error) waits?.TrySetException(new LiveRefusal((int)(error.Field("code").Number() ?? 0), AgentRun.LastLine(error.Field("message").Text() ?? "")));
        else waits?.TrySetResult(line.Field("result"));
    }

    protected abstract void Told(string method, JsonElement? about);
    /// False when it can't be shown or answered here.
    protected abstract bool Asked(string id, string method, JsonElement? about);
    /// Answers with a no in its own words, if it has some.
    protected virtual bool Refused(string id, string method) => false;

    protected Task AnswerAsync(string id, JsonObject result)
    {
        if (!questions.TryRemove(id, out var its)) return Task.CompletedTask;
        var line = Line();
        (line["id"], line["result"]) = (its, result);
        return PutAsync(line);
    }

    private Task RefuseAsync(string id)
    {
        if (!questions.TryRemove(id, out var its)) return Task.CompletedTask;
        var line = Line();
        (line["id"], line["error"]) = (its, new JsonObject { ["code"] = -32601, ["message"] = "OmniGraft can't answer this." });
        return PutAsync(line);
    }

    /// Follows a call whose answer only ends the turn.
    protected static void Watch(Task task) => task.ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
}

/// <summary>A command that answered with an error.</summary>
internal sealed class LiveRefusal(int code, string said) : GraftException(said.Length > 0 ? said : Phrase.Of("The command refused this."))
{
    public int Code => code;
}
