using System.Text.Json;
using System.Text.Json.Nodes;

namespace OmniGraft.Core;

/// <summary>Codex through a server of its own that only this conversation uses, never the one all its windows share (learn.chatgpt.com/docs/app-server), seen and tried with 0.180.0 on 1 January 2027.</summary>
internal sealed class CodexLive(ILiveWire wire, LiveStart start) : RpcLive(wire, start, namesVersion: false)
{
    private IReadOnlyList<(LiveOption Model, IReadOnlyList<LiveOption> Levels, string Usual)> models = [];
    private readonly Dictionary<string, JsonElement> changes = [];
    private string model = "", thinking = "", turn = "";
    private bool isChosen;

    protected override async Task OpenAsync(CancellationToken cancel)
    {
        await CallAsync("initialize", new() { ["clientInfo"] = Us }, cancel);
        await NotifyAsync("initialized", []);
        var all = await CallAsync("model/list", [], cancel);
        models = [.. all.Field("data").Items().Where(m => m.Field("model").Text() is not null && m.Field("hidden") is not { ValueKind: JsonValueKind.True }).Select(m => (
            new LiveOption(m.Field("model").Text()!, m.Field("displayName").Text() ?? m.Field("model").Text()!, m.Field("description").Text() ?? ""),
            (IReadOnlyList<LiveOption>)[.. m.Field("supportedReasoningEfforts").Items().Where(l => l.Field("reasoningEffort").Text() is not null).Select(l => new LiveOption(l.Field("reasoningEffort").Text()!, l.Field("reasoningEffort").Text()!, l.Field("description").Text() ?? ""))],
            m.Field("defaultReasoningEffort").Text() ?? ""))];

        var about = new JsonObject { ["cwd"] = Start.Folder, ["approvalPolicy"] = Start.Mode == LiveMode.Ask ? "untrusted" : "on-request", ["sandbox"] = Start.Mode == LiveMode.ReadOnly ? "read-only" : "workspace-write" };
        if (Start.Model.Length > 0) about["model"] = Start.Model;
        if (Start.Instructions.Length > 0) about["developerInstructions"] = Start.Instructions;
        if (Start.Session is { } id) about["threadId"] = id;
        if (Start.Session is not null) about["excludeTurns"] = true;
        var its = await CallAsync(Start.Session is null ? "thread/start" : Start.AsCopy ? "thread/fork" : "thread/resume", about, cancel);
        if (its.Field("thread").Field("id").Text() is not { } session || !ChatResume.IsId(session)) throw new GraftException(Phrase.Of("Codex began no conversation."));
        (model, thinking, isChosen) = (its.Field("model").Text() ?? Start.Model, Start.Thinking.Length > 0 ? Start.Thinking : its.Field("reasoningEffort").Text() ?? "", Start.Thinking.Length > 0);
        Tell(new LiveNamed(session));
        Offer();
    }

    private void Offer()
    {
        if (models.Count == 0) return;
        var its = models.FirstOrDefault(m => m.Model.Id == model);
        // One of the person's own config, which the list doesn't have.
        var all = its.Model is null && model.Length > 0 ? models.Select(m => m.Model).Prepend(new(model, model)) : models.Select(m => m.Model);
        Tell(new LiveOffer([new(LiveChoiceKind.Model, model, [.. all]), .. its.Levels is { Count: > 0 } levels ? [new LiveChoice(LiveChoiceKind.Thinking, levels.Any(l => l.Id == thinking) ? thinking : its.Usual, levels)] : Array.Empty<LiveChoice>()]));
    }

    /// Goes along with the next message, from where it counts for all that follow.
    public override Task ChooseAsync(LiveChoiceKind kind, string id)
    {
        if (kind == LiveChoiceKind.Model) (model, thinking) = (id, models.FirstOrDefault(m => m.Model.Id == id).Levels is { } levels && levels.Any(l => l.Id == thinking) ? thinking : "");
        else thinking = id;
        isChosen = true;
        Offer();
        return Task.CompletedTask;
    }

    protected override async Task WriteAsync(string text, IReadOnlyList<string> pictures)
    {
        var about = new JsonObject { ["threadId"] = Session, ["input"] = new JsonArray([new JsonObject { ["type"] = "text", ["text"] = text }, .. pictures.Select(p => new JsonObject { ["type"] = "localImage", ["path"] = p })]) };
        if (isChosen && model.Length > 0) about["model"] = model;
        if (isChosen && thinking.Length > 0) about["effort"] = thinking;
        var answer = await BeginCallAsync("turn/start", about, inOrder: true);
        _ = answer.ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully) turn = t.Result.Field("turn").Field("id").Text() ?? turn;
            else if (t.Exception?.InnerException is LiveRefusal no) Tell(new LiveEnded(LiveEnd.Failed, no.Message));
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    protected override async Task InterruptAsync()
    {
        // It was told to begin, and hasn't said yet which turn that is.
        for (var tries = 0; turn.Length == 0 && tries < 50 && IsWorking; tries++) await Task.Delay(100, Over);
        if (turn.Length > 0) Watch(await BeginCallAsync("turn/interrupt", new() { ["threadId"] = Session, ["turnId"] = turn }));
    }

    protected override void Told(string method, JsonElement? about)
    {
        // Helpers have threads of their own, which are told here as well.
        if (about.Field("threadId").Text() is { } its && Session is not null && its != Session) return;
        switch (method)
        {
            case "turn/started": turn = about.Field("turn").Field("id").Text() ?? ""; if (!IsStopping) Tell(new LiveBegan()); break;
            case "item/agentMessage/delta" when about.Field("delta").Text() is { } said: Tell(new LiveSaid(about.Field("itemId").Text() ?? "", StepKind.Reply, said, IsWhole: false)); break;
            case "item/reasoning/summaryTextDelta" when about.Field("delta").Text() is { } thought: Tell(new LiveSaid($"{about.Field("itemId").Text()}/{about.Field("summaryIndex").Number()}", StepKind.Thinking, thought, IsWhole: false)); break;
            case "item/started" or "item/completed" when about.Field("item") is { } item: Done(item, isOver: method == "item/completed"); break;
            case "serverRequest/resolved" when about.Field("requestId") is { } id: Unask(id.GetRawText()); break;
            case "thread/tokenUsage/updated" when about.Field("tokenUsage") is { } use && use.Field("last").Field("totalTokens").Number() is > 0 and < 1e12 and var tokens:
                Tell(new LiveFilled((long)tokens, use.Field("modelContextWindow").Number() is > 0 and < 1e12 and var room ? (long)room : 0));
                break;
            case "turn/completed":
                (turn, var status) = ("", about.Field("turn").Field("status").Text());
                changes.Clear();
                Tell(new LiveEnded(status == "failed" ? LiveEnd.Failed : status == "interrupted" ? LiveEnd.Stopped : LiveEnd.Done, status == "failed" ? about.Field("turn").Field("error").Field("message").Text() ?? "" : ""));
                break;
        }
    }

    private void Done(JsonElement item, bool isOver)
    {
        var (call, failed) = (item.Field("id").Text() ?? "", item.Field("status").Text() is "failed" or "declined");
        void Step(StepKind kind, string name, string text) => Tell(new LiveStep(New(kind, name, text, call) with { Failed = kind == StepKind.Result && failed }));
        switch (item.Field("type").Text())
        {
            case "agentMessage" or "plan" when isOver && item.Field("text").Text() is { } said: Tell(new LiveSaid(call, StepKind.Reply, said, IsWhole: true)); break;
            case "reasoning" when isOver:
                foreach (var (part, i) in item.Field("summary").Items().Select((p, i) => (((JsonElement?)p).Text(), i))) if (part is not null) Tell(new LiveSaid($"{call}/{i}", StepKind.Thinking, part, IsWhole: true));
                break;
            case "commandExecution":
                failed |= isOver && item.Field("exitCode").Number() is not (null or 0);
                if (!isOver) Step(StepKind.Command, "", CommandOf(item)); else Step(StepKind.Result, "", CodexChats.Whole(item.Field("aggregatedOutput")));
                break;
            case "fileChange":
                changes[call] = item;
                if (isOver && failed) Step(StepKind.Result, "", "");
                foreach (var (change, i) in item.Field("changes").Items().Select((c, i) => (c, i)))
                    Tell(new LiveStep(New(StepKind.Change, change.Field("path").Text() ?? "", change.Field("diff").Text() ?? "", $"{call}/{i}") with { Failed = failed, Deletes = change.Field("kind").Field("type").Text() == "delete" }));
                break;
            case "mcpToolCall":
                if (!isOver) Step(StepKind.Command, $"{item.Field("server").Text()}.{item.Field("tool").Text()}", CodexChats.Asked(item.Field("arguments")));
                else Step(StepKind.Result, "", item.Field("error").Field("message").Text() ?? string.Join("\n", item.Field("result").Field("content").Items().Select(c => c.Field("text").Text()).Where(t => t is not null)));
                break;
            case "webSearch" when isOver: Step(StepKind.Command, "web.search", item.Field("query").Text() ?? ""); break;
            case "collabAgentToolCall" when !isOver: Step(StepKind.Command, item.Field("tool").Text() ?? "", item.Field("prompt").Text() ?? ""); break;
            case "contextCompaction" when isOver: Step(StepKind.Note, ChatStep.Shortened, ""); break;
        }
    }

    /// Without the shell that was only started for it.
    private static string CommandOf(JsonElement item) => item.Field("commandActions").Items().Select(a => a.Field("command").Text()).ToList() is [{ } only] ? only : item.Field("command").Text() ?? "";

    private static readonly LiveAnswer[] Once = [new("accept", LiveAnswerKind.Allow), new("decline", LiveAnswerKind.Deny)];

    protected override bool Asked(string id, string method, JsonElement? about)
    {
        var (folder, reason, isOfHelper) = (about.Field("cwd").Text() ?? "", about.Field("reason").Text() ?? "", about.Field("threadId").Text() != Session);
        LiveAnswer[] Answers(string more) => [Once[0], new("acceptForSession", LiveAnswerKind.AllowMore, more), Once[1]];
        switch (method)
        {
            case "item/commandExecution/requestApproval":
                // The whole line that runs, with its shell, and where else it may reach.
                var command = new JsonObject { ["command"] = about.Field("command").Text() ?? "" };
                if (about.Field("networkApprovalContext") is { } net) command["network"] = Node(net);
                if (about.Field("additionalPermissions") is { } more) command["additional_permissions"] = Node(more);
                if (command["command"]!.GetValue<string>().Length == 0 && command.Count == 1) return false;
                Ask(new(id, "Bash", Element(command), Answers(Phrase.Of("Allow for this conversation"))) { Folder = folder, Reason = reason, IsOfHelper = isOfHelper });
                return true;
            case "item/fileChange/requestApproval":
                if (!changes.TryGetValue(about.Field("itemId").Text() ?? "", out var its)) return false;
                var files = new JsonObject();
                foreach (var change in its.Field("changes").Items()) files[change.Field("path").Text() ?? "?"] = $"{change.Field("kind").Field("type").Text()}\n{change.Field("diff").Text()}";
                if (about.Field("grantRoot").Text() is { } root) files["grant_root"] = root;
                if (files.Count == 0) return false;
                Ask(new(id, "apply_patch", Element(files), Answers(Phrase.Of("Allow for this conversation"))) { Folder = Start.Folder, Reason = reason, IsOfHelper = isOfHelper });
                return true;
            case "item/tool/requestUserInput": return AskPerson(id, about.Field("questions"));
            default: return false;
        }
    }

    /// The IDs its answers go by, for the words that are shown.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Dictionary<string, string>> persons = new();

    private bool AskPerson(string id, JsonElement? questions)
    {
        var (shown, ids) = (new JsonArray(), new Dictionary<string, string>());
        foreach (var its in questions.Items())
        {
            // A secret would stand in the conversation, and words without a choice have no place to be written here.
            if (its.Field("isSecret") is { ValueKind: JsonValueKind.True } || its.Field("question").Text() is not { } question || its.Field("id").Text() is not { } key || its.Field("options") is not { ValueKind: JsonValueKind.Array } options || !ids.TryAdd(question, key)) return false;
            shown.Add(new JsonObject { ["question"] = question, ["header"] = its.Field("header").Text(), ["options"] = Node(options) });
        }
        if (shown.Count == 0) return false;
        persons[id] = ids;
        Ask(new(id, "AskUserQuestion", Element(new JsonObject { ["questions"] = shown }), [new("answer", LiveAnswerKind.Allow)]) { Folder = Start.Folder });
        return true;
    }

    protected override bool Refused(string id, string method)
    {
        if (method is not ("item/commandExecution/requestApproval" or "item/fileChange/requestApproval")) return false;
        Watch(AnswerAsync(id, new() { ["decision"] = "cancel" }));
        return true;
    }

    protected override Task ReplyAsync(LiveQuestion question, LiveAnswer answer, string say, IReadOnlyDictionary<string, string>? answers) =>
        !persons.TryRemove(question.Id, out var ids) ? AnswerAsync(question.Id, new() { ["decision"] = answer.Id })
        : AnswerAsync(question.Id, new() { ["answers"] = new JsonObject([.. (answers ?? new Dictionary<string, string>()).Where(a => ids.ContainsKey(a.Key)).Select(a => KeyValuePair.Create(ids[a.Key], (JsonNode?)new JsonObject { ["answers"] = new JsonArray(a.Value) }))]) });
}
