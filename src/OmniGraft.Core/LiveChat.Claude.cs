using System.Text.Json;
using System.Text.Json.Nodes;

namespace OmniGraft.Core;

/// <summary>Claude Code with lines of JSON both ways, as its maker's own kit starts it (github.com/anthropics/claude-agent-sdk-python, code.claude.com/docs/en/agent-sdk), seen and tried with 2.1.358 on 1 January 2027.</summary>
internal sealed class ClaudeLive(ILiveWire wire, LiveStart start) : LiveChat(wire, start)
{
    private readonly Dictionary<string, TaskCompletionSource<JsonElement?>> asked = [];
    private readonly Func<JsonElement, IEnumerable<ChatStep>> steps = ChatReader.For(Provider.Claude).Steps(new ChatPart(""));
    private IReadOnlyList<(LiveOption Model, IReadOnlyList<string> Levels)> models = [];
    private string model = "", thinking = "", message = "", block = "";
    private int next, loose;
    public override bool HearsWhy => true;

    internal static IReadOnlyList<string> Arguments(LiveStart start, bool isScript)
    {
        // What stands between quotation marks there can still be read as a command by Windows' old command line.
        if (isScript && start.Instructions.Length > 0) throw new GraftException(Phrase.Of("Claude’s command is a script here, which can’t be given instructions safely. Install it as a program."));
        return ["-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose", "--include-partial-messages", "--permission-prompt-tool", "stdio",
            "--permission-mode", start.Mode switch { LiveMode.Edits => "acceptEdits", LiveMode.ReadOnly => "plan", _ => "default" },
            // It runs the hooks and servers of a folder without a question here, so those count only where the person said so.
            .. start.TrustsFolder ? Array.Empty<string>() : ["--setting-sources", "user", "--strict-mcp-config"],
            .. start.Session is { } id ? ["--resume", id, .. start.AsCopy ? ["--fork-session"] : Array.Empty<string>()] : Array.Empty<string>(),
            .. start.Model.Length > 0 ? ["--model", start.Model] : Array.Empty<string>(),
            .. start.Thinking.Length > 0 ? ["--effort", start.Thinking] : Array.Empty<string>(),
            .. start.Instructions.Length > 0 ? ["--append-system-prompt", start.Instructions] : Array.Empty<string>()];
    }

    protected override async Task OpenAsync(CancellationToken cancel)
    {
        var its = await CallAsync(new() { ["subtype"] = "initialize", ["hooks"] = null }, cancel);
        models = [.. its.Field("models").Items().Where(m => m.Field("value").Text() is not null).Select(m => (new LiveOption(m.Field("value").Text()!, m.Field("displayName").Text() ?? m.Field("value").Text()!, m.Field("description").Text() ?? ""),
            (IReadOnlyList<string>)[.. m.Field("supportedEffortLevels").Items().Select(l => ((JsonElement?)l).Text() ?? "").Where(l => l.Length > 0)]))];
        (model, thinking) = (Start.Model.Length > 0 ? Start.Model : models.Count > 0 ? models[0].Model.Id : "", Start.Thinking);
        Offer();
    }

    private void Offer()
    {
        if (models.Count == 0) return;
        var levels = models.FirstOrDefault(m => m.Model.Id == model).Levels ?? [];
        Tell(new LiveOffer([new(LiveChoiceKind.Model, model, [.. models.Select(m => m.Model)]), .. levels.Count > 0 ? [new LiveChoice(LiveChoiceKind.Thinking, levels.Contains(thinking) ? thinking : "", [.. levels.Select(l => new LiveOption(l, l))])] : Array.Empty<LiveChoice>()]));
    }

    private async Task<JsonElement?> CallAsync(JsonObject request, CancellationToken cancel)
    {
        var (id, answer) = ($"omnigraft-{Interlocked.Increment(ref next)}", new TaskCompletionSource<JsonElement?>(TaskCreationOptions.RunContinuationsAsynchronously));
        lock (asked) asked[id] = answer;
        try
        {
            await PutAsync(new() { ["type"] = "control_request", ["request_id"] = id, ["request"] = request });
            return await answer.Task.WaitAsync(cancel);
        }
        finally { lock (asked) asked.Remove(id); }
    }

    protected override Task WriteAsync(string text, IReadOnlyList<string> pictures)
    {
        JsonNode content = pictures.Count == 0 ? text : new JsonArray([.. pictures.Select(p => LivePicture.Of(p)).Select(p => (JsonNode)new JsonObject { ["type"] = "image", ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = p.Type, ["data"] = p.Data } }), new JsonObject { ["type"] = "text", ["text"] = text }]);
        return PutAsync(new() { ["type"] = "user", ["message"] = new JsonObject { ["role"] = "user", ["content"] = content }, ["parent_tool_use_id"] = null });
    }

    protected override Task InterruptAsync() => PutAsync(new() { ["type"] = "control_request", ["request_id"] = $"omnigraft-{Interlocked.Increment(ref next)}", ["request"] = new JsonObject { ["subtype"] = "interrupt" } });

    public override async Task ChooseAsync(LiveChoiceKind kind, string id)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Over);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        if (kind == LiveChoiceKind.Model) { await CallAsync(new() { ["subtype"] = "set_model", ["model"] = id }, limit.Token); model = id; }
        else { await CallAsync(new() { ["subtype"] = "apply_flag_settings", ["settings"] = new JsonObject { ["effortLevel"] = id } }, limit.Token); thinking = id; }
        Offer();
    }

    protected override Task ReplyAsync(LiveQuestion question, LiveAnswer answer, string say, IReadOnlyDictionary<string, string>? answers)
    {
        JsonObject its;
        if (answer.Kind == LiveAnswerKind.Deny) its = new() { ["behavior"] = "deny", ["message"] = say.Length > 0 ? say : "The user denied this in OmniGraft." };
        else
        {
            // What runs is what was asked for.
            var input = Node(question.Input)!.AsObject();
            if (question.IsForPerson) input["answers"] = new JsonObject([.. (answers ?? new Dictionary<string, string>()).Select(a => KeyValuePair.Create(a.Key, (JsonNode?)a.Value))]);
            its = new() { ["behavior"] = "allow", ["updatedInput"] = input };
            if (answer.Kind == LiveAnswerKind.AllowMore && Rule(rules.GetValueOrDefault(question.Id)) is { } rule) its["updatedPermissions"] = new JsonArray(rule);
        }
        rules.Remove(question.Id, out _);
        return PutAsync(new() { ["type"] = "control_response", ["response"] = new JsonObject { ["subtype"] = "success", ["request_id"] = question.Id, ["response"] = its } });
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, JsonElement> rules = new();

    /// The rule it suggests, only for this conversation and never in a file.
    private static JsonObject? Rule(JsonElement? suggested)
    {
        if (suggested.Field("type").Text() != "addRules" || suggested.Field("behavior").Text() != "allow" || Node(suggested.Field("rules")) is not JsonArray { Count: > 0 } its) return null;
        return new() { ["type"] = "addRules", ["rules"] = its, ["behavior"] = "allow", ["destination"] = "session" };
    }

    private static string NameOf(JsonElement rule) => string.Join(Phrase.Comma, rule.Field("rules").Items().Select(r => r.Field("ruleContent").Text() is { } what ? $"{r.Field("toolName").Text()}({what})" : r.Field("toolName").Text()));

    private protected override void Take(JsonElement line)
    {
        // What a helper says belongs to its own record. Only its questions are for the person.
        var isOfHelper = line.Field("parent_tool_use_id").Text() is not null;
        switch (line.Field("type").Text())
        {
            case "control_response":
                var response = line.Field("response");
                TaskCompletionSource<JsonElement?>? waits;
                lock (asked) waits = asked.GetValueOrDefault(response.Field("request_id").Text() ?? "");
                if (response.Field("subtype").Text() == "success") waits?.TrySetResult(response.Field("response"));
                else waits?.TrySetException(new GraftException(Phrase.Of($"Claude said no: {AgentRun.LastLine(response.Field("error").Text() ?? "")}")));
                break;
            case "control_request": Requested(line); break;
            case "control_cancel_request": Unask(line.Field("request_id").Text() ?? ""); break;
            case "system" when line.Field("subtype").Text() == "init":
                if (line.Field("session_id").Text() is { } session && ChatResume.IsId(session)) Tell(new LiveNamed(session));
                if (!IsStopping) Tell(new LiveBegan());
                break;
            case "system" when line.Field("subtype").Text() == "compact_boundary": Tell(new LiveStep(New(StepKind.Note, ChatStep.Shortened, ""))); break;
            case "stream_event" when !isOfHelper: Streamed(line.Field("event")); break;
            case "assistant" when !isOfHelper:
                foreach (var step in steps(line))
                    if (step.Kind is StepKind.Reply or StepKind.Thinking) { Tell(new LiveSaid(block.Length > 0 ? block : $"loose/{loose++}", step.Kind, step.Text, IsWhole: true)); block = ""; }
                    else Tell(new LiveStep(step with { At = DateTimeOffset.Now }));
                break;
            case "user" when !isOfHelper: foreach (var step in steps(line).Where(s => s.Kind is StepKind.Result or StepKind.Picture)) Tell(new LiveStep(step with { At = DateTimeOffset.Now })); break;
            case "result":
                var failed = line.Field("is_error") is { ValueKind: JsonValueKind.True } && !IsStopping;
                Tell(new LiveEnded(IsStopping ? LiveEnd.Stopped : failed ? LiveEnd.Failed : LiveEnd.Done, failed ? line.Field("result").Text() ?? string.Join("\n", line.Field("errors").Items().Select(e => ((JsonElement?)e).Text())) : ""));
                break;
        }
    }

    private void Streamed(JsonElement? its)
    {
        switch (its.Field("type").Text())
        {
            case "message_start": (message, block) = (its.Field("message").Field("id").Text() ?? $"{loose++}", ""); Filled(its.Field("message").Field("usage")); break;
            case "content_block_start": block = $"{message}/{its.Field("index").Number()}"; break;
            case "content_block_delta" when block.Length > 0:
                var delta = its.Field("delta");
                if (delta.Field("text").Text() is { } text) Tell(new LiveSaid(block, StepKind.Reply, text, IsWhole: false));
                else if (delta.Field("thinking").Text() is { } thought) Tell(new LiveSaid(block, StepKind.Thinking, thought, IsWhole: false));
                break;
            case "content_block_stop": block = ""; break;
        }
    }

    private void Filled(JsonElement? usage)
    {
        if (usage is not { } its) return;
        var sent = TokenRecords.Count(its, "input_tokens") + TokenRecords.Count(its, "cache_read_input_tokens") + TokenRecords.Count(its, "cache_creation_input_tokens");
        if (sent > 0) Tell(new LiveFilled(sent, 0));
    }

    private void Requested(JsonElement line)
    {
        var (id, its) = (line.Field("request_id").Text() ?? "", line.Field("request"));
        if (id.Length == 0) return;
        if (its.Field("subtype").Text() != "can_use_tool" || its.Field("tool_name").Text() is not { } tool || its.Field("input") is not { ValueKind: JsonValueKind.Object } input || IsStopping)
        {
            // Never an approval for what isn't known.
            _ = PutAsync(new() { ["type"] = "control_response", ["response"] = new JsonObject { ["subtype"] = "error", ["request_id"] = id, ["error"] = "OmniGraft can't answer this." } }).ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
            return;
        }
        var more = its.Field("permission_suggestions").Items().FirstOrDefault(s => Rule(s) is not null);
        if (more.ValueKind == JsonValueKind.Object) rules[id] = more;
        Ask(new(id, tool, input, [new("allow", LiveAnswerKind.Allow), .. more.ValueKind == JsonValueKind.Object ? [new LiveAnswer("more", LiveAnswerKind.AllowMore, Phrase.Of($"Allow for this conversation: {NameOf(more)}"))] : Array.Empty<LiveAnswer>(), new("deny", LiveAnswerKind.Deny)])
        { Folder = Start.Folder, Reason = its.Field("decision_reason").Text() ?? "", IsOfHelper = its.Field("agent_id").Text() is not null });
    }
}

/// <summary>A picture that goes along with a message.</summary>
internal static class LivePicture
{
    private const long Largest = 20 << 20;
    public static string? TypeOf(string file) => Path.GetExtension(file).ToLowerInvariant() switch { ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".gif" => "image/gif", ".webp" => "image/webp", _ => null };
    public static (string Type, string Data) Of(string file)
    {
        if (TypeOf(file) is not { } type) throw new GraftException(Phrase.Of($"{Path.GetFileName(file)} isn’t a picture that can be sent."));
        try { return new FileInfo(file).Length <= Largest ? (type, Convert.ToBase64String(File.ReadAllBytes(file))) : throw new GraftException(Phrase.Of($"{Path.GetFileName(file)} is too large to send.")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"{Path.GetFileName(file)} can’t be read.")); }
    }
}
