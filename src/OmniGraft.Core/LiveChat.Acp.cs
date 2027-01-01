using System.Text.Json;
using System.Text.Json.Nodes;

namespace OmniGraft.Core;

/// <summary>Kimi, Grok and Antigravity, which share the Agent Client Protocol (agentclientprotocol.com, version 1). Kimi 2.12.0 was tried on 1 January 2027, and of the others only the beginning, without an account.</summary>
internal sealed class AcpLive(ILiveWire wire, LiveStart start, Version? least) : RpcLive(wire, start, namesVersion: true)
{
    /// Its kind says that it is for once, and its words that it is for everything (github.com/xai-org/grok-build). Nothing here allows everything.
    private const string Everything = "enable-always-approve";
    private static readonly string[] Unasked = ["yolo", "auto", "bypass", "always-approve"];
    /// Given is what it gave for certain, and Text the newest that it said about it.
    private readonly Dictionary<string, (string Title, string Kind, string Given, string Text)> calls = [];
    private Dictionary<LiveChoiceKind, string> places = [];
    private bool hasWritten;
    private int piece;
    private string last = "";

    protected override async Task OpenAsync(CancellationToken cancel)
    {
        var its = await CallAsync("initialize", new() { ["protocolVersion"] = 1, ["clientCapabilities"] = new JsonObject { ["fs"] = new JsonObject { ["readTextFile"] = false, ["writeTextFile"] = false }, ["terminal"] = false }, ["clientInfo"] = Us }, cancel);
        if (its.Field("protocolVersion").Number() is not 1) throw new GraftException(Phrase.Of($"This version of {Label}’s command talks in a way that OmniGraft doesn’t know."));
        if (least is not null && Version.TryParse(its.Field("agentInfo").Field("version").Text(), out var version) && version < least) throw new GraftException(Phrase.Of($"{Label}’s command is too old for this. Update it to {least} or later."));
        // Only what is signed in already. Any other way would open a browser.
        foreach (var way in new[] { "cached_token", "xai.api_key" })
            if (its.Field("authMethods").Items().Any(m => m.Field("id").Text() == way)) { await CallAsync("authenticate", new() { ["methodId"] = way, ["_meta"] = new JsonObject { ["headless"] = true } }, cancel); break; }

        var can = its.Field("agentCapabilities").Field("sessionCapabilities");
        var about = new JsonObject { ["cwd"] = Start.Folder, ["mcpServers"] = new JsonArray() };
        // Grok's own settings, and those of a project, can say that it asks for nothing, and it tells nobody. This counts before that, as its code shows. Single rules to allow something still count.
        if (Start.Account.Provider == Provider.Grok) about["_meta"] = new JsonObject { ["yoloMode"] = false, ["autoMode"] = false };
        if (Start.Session is { } id) about["sessionId"] = id;
        if (Start.Session is not null && (Start.AsCopy ? can.Field("fork") : can.Field("resume")) is null) throw new GraftException(Start.AsCopy ? Phrase.Of($"{Label} can’t continue a conversation as a copy here.") : Phrase.Of($"{Label} can’t go on with a conversation here."));
        JsonElement? begun;
        try { begun = await CallAsync(Start.Session is null ? "session/new" : Start.AsCopy ? "session/fork" : "session/resume", about, cancel); }
        catch (LiveRefusal no) when (no.Code == -32000) { throw new GraftException(Phrase.Of($"{Label} isn’t signed in with this account. Sign in first.")); }
        if ((begun.Field("sessionId").Text() ?? (Start.AsCopy ? null : Start.Session)) is not { Length: <= 200 } session) throw new GraftException(Phrase.Of($"{Label} began no conversation."));
        Tell(new LiveNamed(session));
        await ModeAsync(begun, cancel);
        foreach (var (kind, value) in new[] { (LiveChoiceKind.Model, Start.Model), (LiveChoiceKind.Thinking, Start.Thinking) })
            if (value.Length > 0 && places.ContainsKey(kind)) Offer((await CallAsync("session/set_config_option", Option(places[kind], value), cancel)).Field("configOptions"));
        hasWritten = Start.Session is not null;
    }

    private JsonObject Option(string id, string value) => new() { ["sessionId"] = Session, ["configId"] = id, ["value"] = value };

    /// What the person set up for the command could be to ask nothing, which mustn't count unseen.
    private async Task ModeAsync(JsonElement? begun, CancellationToken cancel)
    {
        var options = begun.Field("configOptions");
        Offer(options);
        var its = options.Items().FirstOrDefault(o => o.Field("category").Text() == "mode" || o.Field("id").Text() == "mode");
        // The protocol has an older way for the same, which some still use alone.
        var (isOption, older) = (its.ValueKind == JsonValueKind.Object, begun.Field("modes"));
        var (now, all) = isOption ? (its.Field("currentValue").Text() ?? "", its.Field("options").Items().Select(o => o.Field("value").Text() ?? "").ToList())
            : (older.Field("currentModeId").Text() ?? "", older.Field("availableModes").Items().Select(m => m.Field("id").Text() ?? "").ToList());
        if (now.Length == 0 && all.Count == 0 && Start.Account.Provider != Provider.Grok)
        {
            // It can leave this out where it goes on with a conversation. Their guides name the modes, and without a yes to this nothing starts.
            var mine = Start.Mode == LiveMode.ReadOnly ? "plan" : Start.Mode == LiveMode.Edits && Start.Account.Provider == Provider.Antigravity ? "accept-edits" : "default";
            try { Offer((await CallAsync("session/set_config_option", Option("mode", mine), cancel)).Field("configOptions")); return; }
            catch (LiveRefusal) { throw new GraftException(Unknown); }
        }
        string[] wanted = Start.Mode switch { LiveMode.ReadOnly => ["plan"], LiveMode.Edits => ["accept-edits", "acceptEdits", "default"], _ => ["default", "ask"] };
        if (wanted.FirstOrDefault(all.Contains) is { } mode)
        {
            if (mode == now) return;
            if (isOption) Offer((await CallAsync("session/set_config_option", Option(its.Field("id").Text()!, mode), cancel)).Field("configOptions"));
            else await CallAsync("session/set_mode", new() { ["sessionId"] = Session, ["modeId"] = mode }, cancel);
        }
        else if (Start.Mode == LiveMode.ReadOnly) throw new GraftException(Phrase.Of($"{Label} can’t be told to only read here."));
        else if (Unasked.Any(u => now.Contains(u, StringComparison.OrdinalIgnoreCase))) throw new GraftException(Phrase.Of($"{Label} is set up to ask for nothing, and can’t be told otherwise here. Change that in its own settings first."));
        else if (now.Length > 0 || all.Count > 0) throw new GraftException(Unknown);
    }
    private string Unknown => Phrase.Of($"{Label} doesn’t say in a way that OmniGraft knows whether it asks before it does something, so nothing was started.");

    private void Offer(JsonElement? options)
    {
        var (offered, where) = (new List<LiveChoice>(), new Dictionary<LiveChoiceKind, string>());
        foreach (var its in options.Items())
        {
            LiveChoiceKind? kind = its.Field("category").Text() switch { "model" => LiveChoiceKind.Model, "thought_level" => LiveChoiceKind.Thinking, _ => null };
            if (kind is not { } which || its.Field("id").Text() is not { } id || where.ContainsKey(which)) continue;
            // They can be in groups.
            var all = its.Field("options").Items().SelectMany(o => o.Field("options") is { } inside ? ((JsonElement?)inside).Items() : [o]).Where(o => o.Field("value").Text() is not null)
                .Select(o => new LiveOption(o.Field("value").Text()!, o.Field("name").Text() ?? o.Field("value").Text()!, o.Field("description").Text() ?? "")).ToList();
            if (all.Count == 0) continue;
            where[which] = id;
            offered.Add(new(which, its.Field("currentValue").Text() ?? "", all));
        }
        if (offered.Count == 0) return;
        places = where;
        Tell(new LiveOffer(offered));
    }

    public override async Task ChooseAsync(LiveChoiceKind kind, string id)
    {
        if (!places.TryGetValue(kind, out var place)) return;
        Offer((await CallAsync("session/set_config_option", Option(place, id))).Field("configOptions"));
    }

    protected override async Task WriteAsync(string text, IReadOnlyList<string> pictures)
    {
        // There is no place for instructions in the protocol, so they stand before the first message.
        if (!hasWritten && Start.Instructions.Length > 0) text = $"{Start.Instructions}\n\n{text}";
        var about = new JsonObject
        {
            ["sessionId"] = Session,
            ["prompt"] = new JsonArray([.. pictures.Select(p => LivePicture.Of(p)).Select(p => (JsonNode)new JsonObject { ["type"] = "image", ["mimeType"] = p.Type, ["data"] = p.Data }), new JsonObject { ["type"] = "text", ["text"] = text }]),
        };
        last = "";
        var answer = await BeginCallAsync("session/prompt", about, inOrder: true);
        hasWritten = true;
        _ = answer.ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully) Tell(t.Result.Field("stopReason").Text() switch
            {
                "cancelled" => new LiveEnded(LiveEnd.Stopped),
                "refusal" => new LiveEnded(LiveEnd.Failed, Phrase.Of($"{Label} refused this.")),
                "max_tokens" or "max_turn_requests" => new LiveEnded(LiveEnd.Failed, Phrase.Of($"{Label} stopped because its answer became too long.")),
                _ => new LiveEnded(LiveEnd.Done),
            });
            else if (t.Exception?.InnerException is LiveRefusal no) Tell(new LiveEnded(IsStopping ? LiveEnd.Stopped : LiveEnd.Failed, IsStopping ? "" : no.Message));
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    protected override async Task InterruptAsync()
    {
        await NotifyAsync("session/cancel", new() { ["sessionId"] = Session });
        foreach (var id in Unanswered) await AnswerAsync(id, Cancelled);
    }

    protected override void Told(string method, JsonElement? about)
    {
        if (method != "session/update" || about.Field("sessionId").Text() != Session || about.Field("update") is not { } its) return;
        switch (its.Field("sessionUpdate").Text())
        {
            case "agent_message_chunk": Say(StepKind.Reply, its); break;
            case "agent_thought_chunk": Say(StepKind.Thinking, its); break;
            case "tool_call" or "tool_call_update": last = ""; Called(its); break;
            case "config_option_update": Offer(its.Field("configOptions")); break;
            case "usage_update" when its.Field("used").Number() is > 0 and < 1e12 and var used: Tell(new LiveFilled((long)used, its.Field("size").Number() is > 0 and < 1e12 and var size ? (long)size : 0)); break;
        }
    }

    /// Not each of them names the message a part belongs to. Without a name, something else in between begins another one.
    private void Say(StepKind kind, JsonElement its)
    {
        if (its.Field("content").Field("text").Text() is not { } text) return;
        var name = $"{kind}/{its.Field("messageId").Text()}";
        if (last != name) (last, piece) = (name, piece + 1);
        Tell(new LiveSaid($"{name}/{piece}", kind, text, IsWhole: false));
    }

    /// The name and what it was given can come bit by bit, and only the last word is its result.
    private void Called(JsonElement its)
    {
        if (its.Field("toolCallId").Text() is not { } call) return;
        var (title, kind, sure, text) = calls.GetValueOrDefault(call, ("", "", "", ""));
        (title, kind) = (its.Field("title").Text() ?? title, its.Field("kind").Text() ?? kind);
        var isOver = its.Field("status").Text() is "completed" or "failed";
        if (its.Field("rawInput") is { ValueKind: JsonValueKind.Object } input) sure = CodexChats.Asked(input);
        // Once it runs, what it says is what came of it.
        else if (!isOver && its.Field("status").Text() != "in_progress" && TextOf(its.Field("content")) is { Length: > 0 } newer) text = newer;
        var shown = sure.Length > 0 ? sure : text;
        var changed = its.Field("content").Items().Where(c => c.Field("type").Text() == "diff").ToList();
        foreach (var (change, i) in changed.Select((c, i) => (c, i))) Tell(new LiveStep(New(StepKind.Change, change.Field("path").Text() ?? "", Marked(change.Field("oldText").Text(), change.Field("newText").Text()), $"{call}/{i}")));
        if (changed.Count == 0 && (title.Length > 0 || shown.Length > 0)) Tell(new LiveStep(New(StepKind.Command, shown.Length > 0 && title.Contains(shown, StringComparison.Ordinal) ? "" : title, shown, call)));
        calls[call] = (title, kind, sure, text);
        if (!isOver) return;
        Tell(new LiveStep(New(StepKind.Result, "", TextOf(its.Field("content")) is { Length: > 0 } said ? said : changed.Count > 0 ? "" : CodexChats.Asked(its.Field("rawOutput")), call) with { Failed = its.Field("status").Text() == "failed" }));
    }

    private static string TextOf(JsonElement? content) => string.Join("\n", content.Items().Select(c => c.Field("content").Field("text").Text()).Where(t => t is not null));

    private static string Marked(string? old, string? now) => string.Join("\n", new[] { ("- ", old), ("+ ", now) }.Where(p => p.Item2 is not null).Select(p => p.Item1 + p.Item2!.TrimEnd('\n').Replace("\n", "\n" + p.Item1)));

    protected override bool Asked(string id, string method, JsonElement? about)
    {
        if (method != "session/request_permission" || about.Field("sessionId").Text() != Session) return false;
        var its = about.Field("toolCall");
        List<LiveAnswer> answers = [.. about.Field("options").Items().Where(o => o.Field("optionId").Text() is { } option && option != Everything)
            .Select(o => new LiveAnswer(o.Field("optionId").Text()!, o.Field("kind").Text() switch { "allow_once" => LiveAnswerKind.Allow, "allow_always" => LiveAnswerKind.AllowMore, _ => LiveAnswerKind.Deny }, o.Field("name").Text() ?? ""))];
        // Without a way to say no, there is no question that can be shown well.
        if (answers.All(a => a.Kind != LiveAnswerKind.Deny)) return false;
        var call = calls.GetValueOrDefault(its.Field("toolCallId").Text() ?? "");
        // Everything it says about it, as the person has to know what is allowed.
        var given = its.Field("rawInput") is { ValueKind: JsonValueKind.Object } input ? Node(input)!.AsObject() : [];
        void Add(string name, string text) { if (text.Length == 0) return; while (given.ContainsKey(name)) name += " "; given[name] = text; }
        foreach (var change in its.Field("content").Items().Where(c => c.Field("type").Text() == "diff")) Add(change.Field("path").Text() ?? "file", Marked(change.Field("oldText").Text(), change.Field("newText").Text()));
        Add("details", TextOf(its.Field("content")));
        // And what it said before, unless that is there already.
        foreach (var earlier in new[] { call.Given, call.Text }) if (!IsIn(given, earlier ?? "")) Add("details", earlier!);
        var title = its.Field("title").Text() ?? call.Title ?? "";
        if (given.Count == 0 && title.Length == 0) return false;
        if (given.Count == 0) Add("details", title);
        Ask(new(id, title.Length > 0 ? title : its.Field("kind").Text() ?? "?", Element(given), answers) { Folder = Start.Folder });
        return true;
    }

    /// Kimi writes the same once as JSON and once as it is.
    private static bool IsIn(JsonObject given, string text)
    {
        static IEnumerable<string> Words(JsonElement its) => its.ValueKind switch
        {
            JsonValueKind.Object => its.EnumerateObject().SelectMany(p => Words(p.Value)),
            JsonValueKind.Array => its.EnumerateArray().SelectMany(Words),
            JsonValueKind.String => [its.GetString()!],
            _ => [its.GetRawText()],
        };
        if (text.Trim().Length == 0) return true;
        var there = string.Join("\n", Words(Element(given)));
        if (there.Contains(text.Trim(), StringComparison.Ordinal)) return true;
        if (!text.TrimStart().StartsWith('{')) return false;
        try { using var read = JsonDocument.Parse(text); return Words(read.RootElement).All(w => there.Contains(w, StringComparison.Ordinal)); }
        catch (JsonException) { return false; }
    }

    protected override bool Refused(string id, string method)
    {
        if (method != "session/request_permission") return false;
        Watch(AnswerAsync(id, Cancelled));
        return true;
    }

    private static JsonObject Cancelled => new() { ["outcome"] = new JsonObject { ["outcome"] = "cancelled" } };

    protected override Task ReplyAsync(LiveQuestion question, LiveAnswer answer, string say, IReadOnlyDictionary<string, string>? answers) =>
        AnswerAsync(question.Id, new() { ["outcome"] = new JsonObject { ["outcome"] = "selected", ["optionId"] = answer.Id } });
}
