using System.Text.Json;
using System.Threading.Channels;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// Conversations with an agent, without one: the lines have the shapes that the makers' commands were seen to send, with made-up words.
public sealed class LiveChatTests
{
    private const string Id = "0c35bf18-2312-4376-bf0a-6496f485b24d";

    /// Answers what it is asked by the rules given, and keeps what was written.
    private sealed class FakeWire(Func<JsonElement, IEnumerable<string>> answers) : ILiveWire
    {
        private readonly Channel<string> lines = Channel.CreateUnbounded<string>();
        public List<JsonElement> Written { get; } = [];
        public string LastWords { get; set; } = "";
        public void Says(params string[] said) { foreach (var line in said) lines.Writer.TryWrite(line); }
        public async Task<string?> ReadAsync(CancellationToken cancel) { try { return await lines.Reader.ReadAsync(cancel); } catch (ChannelClosedException) { return null; } }
        public Task WriteAsync(string line, CancellationToken cancel)
        {
            var its = JsonDocument.Parse(line).RootElement;
            lock (Written) Written.Add(its);
            Says([.. answers(its)]);
            return Task.CompletedTask;
        }
        public void End() => lines.Writer.TryComplete();
        public void Dispose() => End();
        public JsonElement Last(Func<JsonElement, bool> which) { lock (Written) return Written.Last(which); }
        public bool Has(Func<JsonElement, bool> which) { lock (Written) return Written.Any(which); }
    }

    private sealed class Heard
    {
        private readonly List<LiveEvent> all = [];
        public void Add(LiveEvent its) { lock (all) all.Add(its); }
        public IReadOnlyList<T> Of<T>() { lock (all) return [.. all.OfType<T>()]; }
        public async Task<T> Until<T>(Func<T, bool>? which = null)
        {
            for (var i = 0; i < 1000; i++) { if (Of<T>().Where(e => which?.Invoke(e) != false).ToList() is [.., var last]) return last; await Task.Delay(10); }
            throw new TimeoutException(typeof(T).Name);
        }
    }

    private static string Text(JsonElement its, params string[] path) { foreach (var name in path) its = its.GetProperty(name); return its.ValueKind == JsonValueKind.String ? its.GetString()! : its.GetRawText(); }
    private static bool Is(JsonElement its, string name, string value) => its.TryGetProperty(name, out var has) && has.ValueKind == JsonValueKind.String && has.GetString() == value;

    private static async Task<(LiveChat Chat, FakeWire Wire, Heard Heard)> Open(Provider app, Func<JsonElement, IEnumerable<string>> answers, Func<LiveStart, LiveStart>? with = null)
    {
        var (wire, heard) = (new FakeWire(answers), new Heard());
        var start = new LiveStart(new Account { Provider = app, Name = "made-up" }, @"X:\made-up");
        var chat = LiveChats.Of(wire, with?.Invoke(start) ?? start);
        await chat.BeginAsync(heard.Add, TimeSpan.FromSeconds(20), default);
        return (chat, wire, heard);
    }

    // Claude

    private static IEnumerable<string> ClaudeAnswers(JsonElement its)
    {
        if (!Is(its, "type", "control_request")) yield break;
        var models = Is(its.GetProperty("request"), "subtype", "initialize") ? """{"models":[{"value":"default","displayName":"Made-up 1","supportedEffortLevels":["low","high"]},{"value":"small","displayName":"Made-up 2"}]}""" : "{}";
        yield return $$$"""{"type":"control_response","response":{"subtype":"success","request_id":"{{{Text(its, "request_id")}}}","response":{{{models}}}}}""";
    }

    private static string Streamed(string its) => $$"""{"type":"stream_event","event":{{its}},"session_id":"{{Id}}","parent_tool_use_id":null}""";
    private static string Init => $$"""{"type":"system","subtype":"init","session_id":"{{Id}}"}""";
    private const string AsksToRun = """{"type":"control_request","request_id":"q-1","request":{"subtype":"can_use_tool","tool_name":"Bash","input":{"command":"echo a> made.txt"},"permission_suggestions":[{"type":"addRules","rules":[{"toolName":"Bash","ruleContent":"echo *"}],"behavior":"allow","destination":"localSettings"}]}}""";

    [Fact]
    public async Task Claude_says_its_reply_bit_by_bit_and_then_whole()
    {
        var (chat, wire, heard) = await Open(Provider.Claude, ClaudeAnswers);
        await using var _ = chat;
        Assert.Equal(["Made-up 1", "Made-up 2"], heard.Of<LiveOffer>()[0].Choices[0].Options.Select(o => o.Name));
        await chat.SendAsync("hi");
        Assert.True(chat.IsWorking);
        await Assert.ThrowsAsync<GraftException>(() => chat.SendAsync("again"));
        wire.Says(Init, Streamed("""{"type":"message_start","message":{"id":"m1","usage":{"input_tokens":10,"cache_read_input_tokens":5}}}"""), Streamed("""{"type":"content_block_start","index":0}"""),
            Streamed("""{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Hello "}}"""),
            """{"type":"assistant","message":{"id":"m1","role":"assistant","content":[{"type":"text","text":"Hello from here."}]},"parent_tool_use_id":null,"uuid":"u-1"}""",
            """{"type":"assistant","message":{"id":"m9","role":"assistant","content":[{"type":"text","text":"Not for here."}]},"parent_tool_use_id":"t-0","uuid":"u-2"}""",
            """{"stop_reason":"end_turn","type":"result","subtype":"success","is_error":false,"result":"Hello from here."}""");
        Assert.Equal(LiveEnd.Done, (await heard.Until<LiveEnded>()).How);
        Assert.Equal([new("m1/0", StepKind.Reply, "Hello ", false), new("m1/0", StepKind.Reply, "Hello from here.", true)], heard.Of<LiveSaid>());
        Assert.Equal((Id, 15L, false), (chat.Session, heard.Of<LiveFilled>()[0].Tokens, chat.IsWorking));
    }

    [Theory]
    [InlineData("allow")]
    [InlineData("more")]
    [InlineData("deny")]
    public async Task Claude_does_only_what_was_answered_and_just_what_it_asked_for(string answer)
    {
        var (chat, wire, heard) = await Open(Provider.Claude, ClaudeAnswers);
        await using var _ = chat;
        await chat.SendAsync("write it");
        wire.Says(Init, AsksToRun);
        var asked = (await heard.Until<LiveAsked>()).Question;
        Assert.Equal(("Bash", "echo a> made.txt"), (asked.Tool, Text(asked.Input, "command")));
        Assert.Contains("Bash(echo *)", asked.Answers.Single(a => a.Kind == LiveAnswerKind.AllowMore).Name);
        Assert.False(await chat.AnswerAsync(asked.Id, "anything else"));
        Assert.False(wire.Has(l => Is(l, "type", "control_response")));
        Assert.True(await chat.AnswerAsync(asked.Id, answer, "Not now."));
        // Only once.
        Assert.False(await chat.AnswerAsync(asked.Id, "allow"));
        var sent = wire.Last(l => Is(l, "type", "control_response")).GetProperty("response").GetProperty("response");
        Assert.Equal(answer == "deny" ? "deny" : "allow", Text(sent, "behavior"));
        if (answer == "deny") Assert.Equal("Not now.", Text(sent, "message")); else Assert.Equal("""{"command":"echo a> made.txt"}""", Text(JsonDocument.Parse(Text(sent, "updatedInput").Replace("\\u003E", ">")).RootElement));
        Assert.Equal(answer == "more", sent.TryGetProperty("updatedPermissions", out var rules));
        // It is never written into a file of the person.
        if (answer == "more") Assert.Equal("session", Text(rules[0], "destination"));
    }

    [Fact]
    public async Task What_Claude_asks_that_is_not_known_is_refused_and_a_question_can_be_taken_back()
    {
        var (chat, wire, heard) = await Open(Provider.Claude, ClaudeAnswers);
        await using var _ = chat;
        wire.Says("""{"type":"control_request","request_id":"q-0","request":{"subtype":"something_new"}}""", AsksToRun, """{"type":"control_cancel_request","request_id":"q-1"}""");
        Assert.Equal("q-1", (await heard.Until<LiveUnasked>()).Id);
        Assert.Equal("error", Text(wire.Last(l => Is(l, "type", "control_response")), "response", "subtype"));
        Assert.False(await chat.AnswerAsync("q-1", "allow"));
    }

    [Fact]
    public async Task Claude_gets_the_answers_of_the_person_by_the_words_of_the_question()
    {
        var (chat, wire, heard) = await Open(Provider.Claude, ClaudeAnswers);
        await using var _ = chat;
        wire.Says("""{"type":"control_request","request_id":"q-2","request":{"subtype":"can_use_tool","tool_name":"AskUserQuestion","input":{"questions":[{"question":"Which?","options":[{"label":"A"},{"label":"B"}]}]}}}""");
        var asked = (await heard.Until<LiveAsked>()).Question;
        Assert.True(asked.IsForPerson);
        await chat.AnswerAsync(asked.Id, "allow", answers: new Dictionary<string, string> { ["Which?"] = "B" });
        Assert.Equal("B", Text(wire.Last(l => Is(l, "type", "control_response")), "response", "response", "updatedInput", "answers", "Which?"));
    }

    [Fact]
    public async Task A_stopped_turn_is_no_failure_and_takes_its_questions_back()
    {
        var (chat, wire, heard) = await Open(Provider.Claude, ClaudeAnswers);
        await using var _ = chat;
        await chat.SendAsync("slow");
        wire.Says(Init, AsksToRun);
        await heard.Until<LiveAsked>();
        await chat.StopAsync();
        Assert.Equal("q-1", heard.Of<LiveUnasked>()[0].Id);
        Assert.Equal("interrupt", Text(wire.Last(l => Is(l, "type", "control_request")), "request", "subtype"));
        wire.Says("""{"type":"result","subtype":"error_during_execution","is_error":true}""");
        Assert.Equal(new LiveEnded(LiveEnd.Stopped), await heard.Until<LiveEnded>());
    }

    [Fact]
    public async Task Another_model_and_level_count_from_then_on()
    {
        var (chat, wire, heard) = await Open(Provider.Claude, ClaudeAnswers);
        await using var _ = chat;
        await chat.ChooseAsync(LiveChoiceKind.Thinking, "high");
        Assert.Equal("high", Text(wire.Last(l => Is(l, "type", "control_request")), "request", "settings", "effortLevel"));
        Assert.Equal("high", heard.Of<LiveOffer>()[^1].Choices[1].Now);
        await chat.ChooseAsync(LiveChoiceKind.Model, "small");
        // That one has no levels.
        Assert.Equal("small", Assert.Single(heard.Of<LiveOffer>()[^1].Choices).Now);
    }

    [Fact]
    public async Task A_command_that_ends_says_why_and_closes_its_questions()
    {
        var (chat, wire, heard) = await Open(Provider.Claude, ClaudeAnswers);
        await chat.SendAsync("hi");
        wire.Says(AsksToRun);
        await heard.Until<LiveAsked>();
        wire.LastWords = "Not signed in.";
        wire.End();
        Assert.Equal("Not signed in.", (await heard.Until<LiveClosed>()).Say);
        Assert.Equal(LiveEnd.Failed, heard.Of<LiveEnded>()[0].How);
        Assert.Single(heard.Of<LiveUnasked>());
        Assert.False(await chat.AnswerAsync("q-1", "allow"));
        await chat.DisposeAsync();
    }

    [Fact]
    public async Task One_that_never_begins_is_closed()
    {
        var wire = new FakeWire(_ => []) { LastWords = "" };
        var chat = LiveChats.Of(wire, new(new() { Provider = Provider.Claude, Name = "made-up" }, @"X:\made-up"));
        var e = await Assert.ThrowsAsync<GraftException>(() => chat.BeginAsync(_ => { }, TimeSpan.FromMilliseconds(100), default));
        Assert.Contains("in time", e.Message);
    }

    [Fact]
    public void Claude_reads_a_folders_own_settings_only_when_it_is_trusted()
    {
        var start = new LiveStart(new() { Provider = Provider.Claude, Name = "made-up" }, @"X:\made-up");
        Assert.Contains("--strict-mcp-config", ClaudeLive.Arguments(start, false));
        Assert.DoesNotContain("--strict-mcp-config", ClaudeLive.Arguments(start with { TrustsFolder = true }, false));
        foreach (var mode in Enum.GetValues<LiveMode>()) Assert.DoesNotContain("bypass", string.Join(' ', ClaudeLive.Arguments(start with { Mode = mode }, false)), StringComparison.OrdinalIgnoreCase);
        Assert.Throws<GraftException>(() => ClaudeLive.Arguments(start with { Instructions = "x & y" }, isScript: true));
        Assert.Equal(["--resume", Id, "--fork-session"], ClaudeLive.Arguments(start with { Session = Id, AsCopy = true }, false).SkipWhile(a => a != "--resume"));
    }

    [Theory]
    [InlineData("--help", "")]
    [InlineData(Id, "a b")]
    public void An_id_or_model_that_could_be_read_as_something_else_is_refused(string session, string model) =>
        Assert.NotNull(LiveChats.WhyNot(new LiveStart(new() { Provider = Provider.Claude, Name = "made-up" }, Path.GetTempPath()) { Session = session, Model = model }));

    // Codex

    private static IEnumerable<string> CodexAnswers(JsonElement its)
    {
        if (!its.TryGetProperty("id", out var id) || !its.TryGetProperty("method", out var method)) yield break;
        Assert.False(its.TryGetProperty("jsonrpc", out _));
        yield return $$"""{"id":{{id}},"result":{{method.GetString() switch
        {
            "model/list" => """{"data":[{"id":"m","model":"made-1","displayName":"Made 1","defaultReasoningEffort":"low","supportedReasoningEfforts":[{"reasoningEffort":"low"},{"reasoningEffort":"high"}]},{"id":"h","model":"made-0","hidden":true}]}""",
            "thread/start" or "thread/resume" => $$$"""{"thread":{"id":"{{{Id}}}"},"model":"made-1","reasoningEffort":"low"}""",
            "turn/start" => """{"turn":{"id":"turn-1","status":"inProgress"}}""",
            _ => "{}",
        }}}}""";
    }

    private static string Told(string method, string rest) => $$$"""{"method":"{{{method}}}","params":{"threadId":"{{{Id}}}",{{{rest}}}}}""";

    [Fact]
    public async Task Codex_tells_of_a_command_its_result_and_the_end()
    {
        var (chat, wire, heard) = await Open(Provider.ChatGpt, CodexAnswers);
        await using var _ = chat;
        Assert.Equal((Id, "untrusted"), (chat.Session, Text(wire.Last(l => Is(l, "method", "thread/start")), "params", "approvalPolicy")));
        Assert.Equal("Made 1", Assert.Single(heard.Of<LiveOffer>()[0].Choices[0].Options).Name);
        await chat.ChooseAsync(LiveChoiceKind.Thinking, "high");
        await chat.SendAsync("write it");
        Assert.Equal("high", Text(wire.Last(l => Is(l, "method", "turn/start")), "params", "effort"));
        const string Command = """ "item":{"type":"commandExecution","id":"c-1","command":"pwsh -Command 'echo a'","commandActions":[{"type":"unknown","command":"echo a"}]""";
        wire.Says(Told("turn/started", """ "turn":{"id":"turn-1"}"""), Told("item/started", Command + "}"),
            $$$"""{"method":"item/commandExecution/requestApproval","id":0,"params":{"threadId":"{{{Id}}}","itemId":"c-1","command":"pwsh -Command 'echo a'","cwd":"X:\\made-up"}}""");
        var asked = (await heard.Until<LiveAsked>()).Question;
        Assert.Equal("pwsh -Command 'echo a'", Text(asked.Input, "command"));
        Assert.True(await chat.AnswerAsync(asked.Id, "accept"));
        Assert.Equal("""{"id":0,"result":{"decision":"accept"}}""", wire.Last(l => l.TryGetProperty("result", out var _)).GetRawText());
        wire.Says(Told("item/completed", Command + ""","aggregatedOutput":"a","exitCode":1,"status":"completed"}"""), Told("item/agentMessage/delta", """ "itemId":"a-1","delta":"Do" """),
            Told("item/completed", """ "item":{"type":"agentMessage","id":"a-1","text":"Done."}"""), Told("turn/completed", """ "turn":{"id":"turn-1","status":"completed"}"""));
        Assert.Equal(LiveEnd.Done, (await heard.Until<LiveEnded>()).How);
        Assert.Equal([(StepKind.Command, "echo a", "c-1", false), (StepKind.Result, "a", "c-1", true)], heard.Of<LiveStep>().Select(s => (s.Step.Kind, s.Step.Text, s.Step.Call, s.Step.Failed)));
        Assert.Equal(new LiveSaid("a-1", StepKind.Reply, "Done.", true), heard.Of<LiveSaid>()[^1]);
    }

    [Fact]
    public async Task What_Codex_asks_that_cannot_be_shown_is_refused()
    {
        var (chat, wire, _) = await Open(Provider.ChatGpt, CodexAnswers);
        await using var __ = chat;
        wire.Says("""{"method":"item/fileChange/requestApproval","id":7,"params":{"itemId":"never-told"}}""", """{"method":"something/new","id":"x","params":{}}""",
            """{"method":"item/tool/requestUserInput","id":8,"params":{"questions":[{"id":"k","question":"Your key?","isSecret":true,"options":[{"label":"A"}]}]}}""");
        for (var i = 0; i < 500 && !wire.Has(l => l.TryGetProperty("error", out var _) && l.GetProperty("id").GetRawText() == "8"); i++) await Task.Delay(10);
        Assert.Equal(3, wire.Written.Count(l => l.TryGetProperty("error", out var _)));
    }

    [Fact]
    public async Task Codex_is_stopped_by_the_id_of_its_turn()
    {
        var (chat, wire, heard) = await Open(Provider.ChatGpt, CodexAnswers, s => s with { Session = Id });
        await using var _ = chat;
        Assert.True(wire.Has(l => Is(l, "method", "thread/resume")));
        await chat.SendAsync("slow");
        await chat.StopAsync();
        Assert.Equal("turn-1", Text(wire.Last(l => Is(l, "method", "turn/interrupt")), "params", "turnId"));
        wire.Says(Told("turn/completed", """ "turn":{"id":"turn-1","status":"interrupted"}"""));
        Assert.Equal(LiveEnd.Stopped, (await heard.Until<LiveEnded>()).How);
    }

    // Kimi, Grok and Antigravity

    private const string KimiId = "session_" + Id;
    private static string Options(string mode) => $$"""[{"id":"model","category":"model","currentValue":"a","options":[{"value":"a","name":"Made A"}]},{"id":"thinking","category":"thought_level","currentValue":"on","options":[{"value":"off","name":"Off"},{"value":"on","name":"On"}]},{"id":"mode","category":"mode","currentValue":"{{mode}}","options":[{"value":"default"},{"value":"plan"},{"value":"yolo"}]}]""";

    private static Func<JsonElement, IEnumerable<string>> AcpAnswers(string version = "9.0.0", string mode = "default", string? begin = null) => its =>
    {
        if (!its.TryGetProperty("id", out var id) || !its.TryGetProperty("method", out var method) || method.GetString() == "session/prompt") return [];
        Assert.Equal("2.0", Text(its, "jsonrpc"));
        var result = method.GetString() switch
        {
            "initialize" => $$$$"""{"protocolVersion":1,"agentInfo":{"name":"x","version":"{{{{version}}}}"},"agentCapabilities":{"sessionCapabilities":{"resume":{}}},"authMethods":[{"id":"login"}]}""",
            "session/new" when begin is not null => null,
            "session/new" => $$"""{"sessionId":"{{KimiId}}","configOptions":{{Options(mode)}}}""",
            "session/set_config_option" => $$"""{"configOptions":{{Options("default")}}}""",
            _ => "{}",
        };
        return [result is null ? $$"""{"jsonrpc":"2.0","id":{{id}},"error":{{begin}}}""" : $$"""{"jsonrpc":"2.0","id":{{id}},"result":{{result}}}"""];
    };

    private static string Update(string its) => $$$"""{"jsonrpc":"2.0","method":"session/update","params":{"sessionId":"{{{KimiId}}}","update":{{{its}}}}}""";
    private static string Permission(string options) => $$$$"""{"jsonrpc":"2.0","id":0,"method":"session/request_permission","params":{"sessionId":"{{{{KimiId}}}}","options":[{{{{options}}}}],"toolCall":{"toolCallId":"1:c","title":"Bash"}}}""";

    [Fact]
    public async Task Kimi_tells_of_a_command_bit_by_bit()
    {
        var (chat, wire, heard) = await Open(Provider.Kimi, AcpAnswers());
        await using var _ = chat;
        await chat.SendAsync("write it");
        wire.Says(Update("""{"sessionUpdate":"usage_update","used":15,"size":262144}"""),
            Update("""{"sessionUpdate":"tool_call","toolCallId":"1:c","title":"Bash","kind":"execute","status":"pending","content":[{"type":"content","content":{"type":"text","text":"echo a"}}]}"""),
            Permission("""{"optionId":"approve_once","name":"Approve once","kind":"allow_once"},{"optionId":"enable-always-approve","name":"Never ask again","kind":"allow_once"},{"optionId":"reject","name":"Reject","kind":"reject_once"}"""));
        var asked = (await heard.Until<LiveAsked>()).Question;
        Assert.Equal(["approve_once", "reject"], asked.Answers.Select(a => a.Id));
        Assert.Equal("echo a", Text(asked.Input, "details"));
        Assert.False(await chat.AnswerAsync(asked.Id, "enable-always-approve"));
        Assert.True(await chat.AnswerAsync(asked.Id, "reject"));
        Assert.Equal("reject", Text(wire.Last(l => l.TryGetProperty("result", out var _)), "result", "outcome", "optionId"));
        var prompt = wire.Last(l => Is(l, "method", "session/prompt"));
        wire.Says(Update("""{"sessionUpdate":"tool_call_update","toolCallId":"1:c","title":"Running: echo a","status":"in_progress","rawInput":{"command":"echo a"}}"""),
            Update("""{"sessionUpdate":"tool_call_update","toolCallId":"1:c","status":"failed","content":[{"type":"content","content":{"type":"text","text":"Was not run."}}]}"""),
            Update("""{"sessionUpdate":"agent_message_chunk","messageId":"m","content":{"type":"text","text":"After "}}"""), Update("""{"sessionUpdate":"agent_message_chunk","messageId":"m","content":{"type":"text","text":"that."}}"""),
            $$$"""{"jsonrpc":"2.0","id":{{{prompt.GetProperty("id")}}},"result":{"stopReason":"end_turn"}}""");
        Assert.Equal(LiveEnd.Done, (await heard.Until<LiveEnded>()).How);
        Assert.Single(heard.Of<LiveSaid>().Select(s => s.Id).Distinct());
        var last = heard.Of<LiveStep>()[^1].Step;
        Assert.Equal((StepKind.Result, "Was not run.", true, "1:c"), (last.Kind, last.Text, last.Failed, last.Call));
        Assert.Contains("echo a", heard.Of<LiveStep>()[^2].Step.Text);
        Assert.Equal(new LiveFilled(15, 262144), heard.Of<LiveFilled>()[0]);
    }

    [Fact]
    public async Task Stopping_answers_what_is_still_open()
    {
        var (chat, wire, heard) = await Open(Provider.Kimi, AcpAnswers());
        await using var _ = chat;
        await chat.SendAsync("slow");
        wire.Says(Permission("""{"optionId":"approve_once","kind":"allow_once"},{"optionId":"reject","kind":"reject_once"}"""));
        await heard.Until<LiveAsked>();
        await chat.StopAsync();
        Assert.True(wire.Has(l => Is(l, "method", "session/cancel")));
        Assert.Equal("cancelled", Text(wire.Last(l => l.TryGetProperty("result", out var _)), "result", "outcome", "outcome"));
        wire.Says($$$"""{"jsonrpc":"2.0","id":{{{wire.Last(l => Is(l, "method", "session/prompt")).GetProperty("id")}}},"result":{"stopReason":"cancelled"}}""");
        Assert.Equal(LiveEnd.Stopped, (await heard.Until<LiveEnded>()).How);
    }

    [Fact]
    public async Task A_command_set_up_to_ask_nothing_is_told_to_ask()
    {
        var (chat, wire, _) = await Open(Provider.Kimi, AcpAnswers(mode: "yolo"));
        await using var __ = chat;
        Assert.Equal("default", Text(wire.Last(l => Is(l, "method", "session/set_config_option")), "params", "value"));
    }

    private static Func<JsonElement, IEnumerable<string>> Older(string now, string ids) => its => Is(its, "method", "session/new")
        ? [$$$$"""{"jsonrpc":"2.0","id":{{{{its.GetProperty("id")}}}},"result":{"sessionId":"{{{{KimiId}}}}","modes":{"currentModeId":"{{{{now}}}}","availableModes":[{{{{string.Join(",", ids.Split(' ').Select(i => "{\"id\":\"" + i + "\"}"))}}}}]}}}"""] : AcpAnswers()(its);

    [Fact]
    public async Task The_older_way_to_tell_how_freely_it_works_counts_too()
    {
        var (chat, wire, _) = await Open(Provider.Antigravity, Older("yolo", "default yolo"));
        await using var __ = chat;
        Assert.Equal("default", Text(wire.Last(l => Is(l, "method", "session/set_mode")), "params", "modeId"));
        Assert.Contains("nothing was started", (await Assert.ThrowsAnyAsync<GraftException>(() => Open(Provider.Antigravity, Older("swift", "swift careful")))).Message);
    }

    [Fact]
    public async Task One_that_tells_no_mode_has_to_agree_to_ask()
    {
        Func<JsonElement, IEnumerable<string>> Silent(bool agrees) => its => Is(its, "method", "session/new") ? [$$$"""{"jsonrpc":"2.0","id":{{{its.GetProperty("id")}}},"result":{"sessionId":"{{{KimiId}}}"}}"""]
            : !agrees && Is(its, "method", "session/set_config_option") ? [$$$"""{"jsonrpc":"2.0","id":{{{its.GetProperty("id")}}},"error":{"code":-32602,"message":"Made-up no"}}"""] : AcpAnswers()(its);
        var (chat, wire, _) = await Open(Provider.Antigravity, Silent(true), s => s with { Mode = LiveMode.Edits });
        await using var __ = chat;
        Assert.Equal("accept-edits", Text(wire.Last(l => Is(l, "method", "session/set_config_option")), "params", "value"));
        Assert.Contains("nothing was started", (await Assert.ThrowsAnyAsync<GraftException>(() => Open(Provider.Kimi, Silent(false)))).Message);
    }

    [Fact]
    public async Task Grok_asks_whatever_its_settings_say()
    {
        var (chat, wire, _) = await Open(Provider.Grok, AcpAnswers());
        await using var __ = chat;
        var about = wire.Last(l => Is(l, "method", "session/new"));
        Assert.Equal(("false", "false"), (Text(about, "params", "_meta", "yoloMode"), Text(about, "params", "_meta", "autoMode")));
    }

    [Fact]
    public async Task A_question_has_the_newest_and_all_that_was_said_about_it()
    {
        var (chat, wire, heard) = await Open(Provider.Kimi, AcpAnswers());
        await using var _ = chat;
        await chat.SendAsync("go");
        string Said(string text, string kind) => Update($$$"""{"sessionUpdate":"{{{kind}}}","toolCallId":"1:c","title":"Bash","status":"pending","content":[{"type":"content","content":{"type":"text","text":"{{{text}}}"}}]}""");
        wire.Says(Said("echo a", "tool_call"), Said("echo a && del b", "tool_call_update"), Permission("""{"optionId":"y","kind":"allow_once"},{"optionId":"n","kind":"reject_once"}"""));
        Assert.Equal("echo a && del b", Text((await heard.Until<LiveAsked>()).Question.Input, "details"));
        // What was said before isn't lost when the question itself says something else, and isn't there twice when it is the same as JSON.
        wire.Says(Permission("""{"optionId":"y","kind":"allow_once"},{"optionId":"n","kind":"reject_once"}""").Replace("\"title\":\"Bash\"", "\"title\":\"Bash\",\"rawInput\":{\"why\":\"to tidy up\"}").Replace("\"id\":0", "\"id\":1"));
        Assert.Contains("del b", (await heard.Until<LiveAsked>(a => a.Question.Input.TryGetProperty("why", out var _))).Question.Input.GetRawText());
        // Each piece has a place of its own.
        wire.Says(Said("del b", "tool_call").Replace("1:c", "2:c"), Update("""{"sessionUpdate":"tool_call_update","toolCallId":"2:c","status":"pending","rawInput":{"run":"first"}}"""),
            Permission("""{"optionId":"y","kind":"allow_once"},{"optionId":"n","kind":"reject_once"}""").Replace("\"title\":\"Bash\"", "\"title\":\"Bash\",\"content\":[{\"type\":\"content\",\"content\":{\"type\":\"text\",\"text\":\"third\"}}]").Replace("\"id\":0", "\"id\":3").Replace("1:c", "2:c"));
        var all = (await heard.Until<LiveAsked>(a => a.Question.Input.GetRawText().Contains("third"))).Question.Input.GetRawText();
        Assert.True(all.Contains("first") && all.Contains("del b"), all);
        wire.Says(Said("{\\\"command\\\":\\\"echo c\\\"}", "tool_call_update"), Permission("""{"optionId":"y","kind":"allow_once"},{"optionId":"n","kind":"reject_once"}""").Replace("\"title\":\"Bash\"", "\"title\":\"Bash\",\"rawInput\":{\"run\":\"echo c\"}").Replace("\"id\":0", "\"id\":2"));
        Assert.Single((await heard.Until<LiveAsked>(a => a.Question.Input.TryGetProperty("run", out var _))).Question.Input.EnumerateObject());
    }

    [Theory]
    [InlineData("1.0.0", null, "9.9")]
    [InlineData("9.0.0", """{"code":-32000,"message":"Authentication required"}""", "signed in")]
    [InlineData("9.0.0", """{"code":-32603,"message":"Made-up trouble"}""", "Made-up trouble")]
    public async Task It_says_why_it_cannot_begin(string version, string? begin, string why)
    {
        var e = await Assert.ThrowsAnyAsync<GraftException>(() => Open(Provider.Kimi, AcpAnswers(version, begin: begin)));
        Assert.Contains(why == "9.9" ? "2.12.0" : why, e.Message);
    }

    [Fact]
    public async Task What_the_agent_is_told_first_stands_before_the_first_message_only()
    {
        var (chat, wire, heard) = await Open(Provider.Kimi, AcpAnswers(), s => s with { Instructions = "Be brief." });
        await using var _ = chat;
        await chat.SendAsync("one");
        JsonElement Prompt() => wire.Last(l => Is(l, "method", "session/prompt"));
        Assert.Equal("Be brief.\n\none", Prompt().GetProperty("params").GetProperty("prompt")[0].GetProperty("text").GetString());
        wire.Says($$$"""{"jsonrpc":"2.0","id":{{{Prompt().GetProperty("id")}}},"result":{"stopReason":"end_turn"}}""");
        await heard.Until<LiveEnded>();
        await chat.SendAsync("two");
        Assert.Equal("two", Prompt().GetProperty("params").GetProperty("prompt")[0].GetProperty("text").GetString());
    }
}
