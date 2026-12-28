using System.Text;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>Sessions of Kimi Code, made up after the shape its public source writes (2.11.1, protocol 1.5).</summary>
public sealed class ChatsKimiTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-kimi-chats-" + Guid.NewGuid().ToString("N"));
    private readonly Account account;
    private static readonly DateTimeOffset Noon = new(2030, 5, 14, 12, 0, 0, default);
    private int minute;

    public ChatsKimiTests()
    {
        account = new() { Provider = Provider.Kimi, Name = "moon", DataDir = Path.Combine(root, "data"), HomeDir = Path.Combine(root, "home") };
        Directory.CreateDirectory(account.HomeDir);
    }
    public void Dispose() => Directory.Delete(root, true);

    private static string Id(int number) => $"session_00000000-0000-4000-8000-{number:000000000000}";
    private string Folder(int id, string group = "wd_shop_0123456789ab") => Path.Combine(account.HomeDir!, "sessions", group, Id(id));
    private static string Put(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }
    private void State(int id, object state) => Put(Path.Combine(Folder(id), "state.json"), JsonSerializer.Serialize(state));
    private string Wire(int id, string text, string agent = "main") => Put(Path.Combine(Folder(id), "agents", agent, "wire.jsonl"), Head + text);
    private const string Head = """{"type":"metadata","protocol_version":"1.5","min_protocol_version":"1.0","created_at":1900000000000}""" + "\n";
    private static object Known(string title, long updated = 1_900_000_600_000) => new { version = 2, title, titleKind = "generated", createdAt = 1_900_000_000_000, updatedAt = updated, cwd = "C:/work/shop", archived = false };

    private string Line(string type, params (string Name, object? Value)[] more)
    {
        var all = new Dictionary<string, object?> { ["type"] = type, ["agentId"] = "main", ["time"] = Noon.AddMinutes(minute++).ToUnixTimeMilliseconds() };
        foreach (var (name, value) in more) all[name] = value;
        return JsonSerializer.Serialize(all) + "\n";
    }
    private static object[] Text(string text) => [new { type = "text", text }];
    private string Message(string role, object[] content, object? origin = null) => Line("context.append_message", ("message", new { role, content, toolCalls = Array.Empty<object>(), origin }));
    /// Kimi writes what was asked twice: for the turn, and for the conversation.
    private string Prompt(string text) => Line("turn.prompt", ("input", Text(text)), ("origin", new { kind = "user" })) + Message("user", Text(text), new { kind = "user" });
    private string Loop(object what) => Line("context.append_loop_event", ("event", what));
    private string Reply(string text) => Loop(new { type = "content.part", stepUuid = "s", part = new { type = "text", text } });
    private string Tool(string call, string name, object args) => Loop(new { type = "tool.call", stepUuid = "s", toolCallId = call, name, args });
    private string Result(string call, object output, bool isError = false) => Loop(new { type = "tool.result", toolCallId = call, result = new { output, isError } });

    private ChatList List() => ChatFiles.List(account, default);
    private static IReadOnlyList<ChatStep> Steps(Chat chat) => ChatFiles.Read(chat, new Progress<double>(), default).Steps;
    private static string[] Said(Chat chat) => [.. Steps(chat).Select(s => $"{s.Kind}|{s.Name}|{s.Text}")];

    [Fact]
    public void ASessionIsListedWithItsTitleFolderAndTimes()
    {
        State(1, Known("Fix the total"));
        var file = Wire(1, Prompt("Why is it wrong?"));
        var chat = Assert.Single(List().Chats);
        Assert.Equal((Id(1), "Fix the total", @"C:\work\shop", file), (chat.Id, chat.Title, chat.Folder, chat.File));
        Assert.Equal((DateTimeOffset.FromUnixTimeMilliseconds(1_900_000_000_000), DateTimeOffset.FromUnixTimeMilliseconds(1_900_000_600_000)), (chat.Started, chat.Last));
        Assert.Equal(new FileInfo(file).Length, chat.Size);
        Assert.False(chat.Archived);
        Assert.Null(chat.OnlyRead);
    }

    [Fact]
    public void WithoutATitleItsLastOrFirstPromptIsShown()
    {
        State(1, new { title = "New Session", lastPrompt = "And the\nreturns?", updatedAt = "2030-05-14T12:00:00Z", workDir = "C:/work/shop", archived = true });
        Wire(1, Prompt("Why?"));
        State(2, new { title = "", updatedAt = "2030-05-13T12:00:00Z", cwd = "/home/you/shop" });
        Wire(2, Prompt("First words"));
        // Opened and closed again.
        State(3, new { title = "", cwd = "C:/work/shop" });
        Wire(3, "");
        var chats = List();
        Assert.Equal(["And the returns?", "First words"], chats.Chats.Select(c => c.Title));
        Assert.Equal([true, false], chats.Chats.Select(c => c.Archived));
        Assert.Equal((Noon, @"C:\work\shop", "/home/you/shop", 0), (chats.Chats[0].Last, chats.Chats[0].Folder, chats.Chats[1].Folder, chats.Unreadable));
    }

    [Fact]
    public void AnEmptyFieldLeavesItToTheNext()
    {
        State(1, new { title = "", lastPrompt = "And the returns?", updatedAt = 3_000_000_000_000 });
        Wire(1, Prompt("Why?"));
        State(2, new { title = (string?)null, customTitle = "Mine", updatedAt = 2_000_000_000_000, environmentCwd = (string?)null, cwd = "C:/work/shop" });
        Wire(2, Prompt("Why?"));
        State(3, new { title = "New Session", customTitle = "Also mine", updatedAt = 1_900_000_000_000, cwd = "", workDir = "C:/work/shop" });
        Wire(3, Prompt("Why?"));
        Assert.Equal([("And the returns?", ""), ("Mine", @"C:\work\shop"), ("Also mine", @"C:\work\shop")], List().Chats.Select(c => (c.Title, c.Folder)));
    }

    [Fact]
    public void OlderSessionsKeepTheirStateInAnotherFolder()
    {
        Put(Path.Combine(Folder(1), "session-meta", "state.json"), JsonSerializer.Serialize(Known("Old one")));
        Wire(1, Prompt("Why?"));
        Assert.Equal("Old one", Assert.Single(List().Chats).Title);
    }

    [Fact]
    public void ADamagedOrHugeStateIsCountedAndStopsNothing()
    {
        State(1, Known("Good"));
        Wire(1, Prompt("Why?"));
        Put(Path.Combine(Folder(2), "state.json"), "{ \"title\": ");
        Wire(2, Prompt("Torn"));
        Put(Path.Combine(Folder(3), "state.json"), "{\"title\":\"" + new string('a', 5 << 20) + "\"}");
        Wire(3, Prompt("Huge"));
        // Its own notes stand beside the sessions.
        Put(Path.Combine(account.HomeDir!, "sessions", ".index-cache", Id(9), "state.json"), "{");
        Put(Path.Combine(account.HomeDir!, "sessions", "stray.json"), "{");
        var list = List();
        Assert.Equal(("Good", 2), (Assert.Single(list.Chats).Title, list.Unreadable));
    }

    [Fact]
    public void ASessionThatIsOpenInKimiIsReadAndLeftFree()
    {
        State(1, Known("Open"));
        var file = Wire(1, Prompt("Why?"));
        using var open = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        // A line that isn't finished yet.
        open.Write(Encoding.UTF8.GetBytes("""{"type":"context.append_mess"""));
        open.Flush();
        Assert.Equal(["Prompt||Why?"], Said(Assert.Single(List().Chats)));
    }

    [Fact]
    public void AFolderThatIsALinkIsNotFollowed()
    {
        var other = Path.Combine(root, "other");
        Put(Path.Combine(other, "wd", Id(1), "state.json"), JsonSerializer.Serialize(Known("Of another")));
        Put(Path.Combine(other, "wd", Id(1), "agents", "main", "wire.jsonl"), Head + Prompt("Why?"));
        Directory.CreateSymbolicLink(Path.Combine(account.HomeDir!, "sessions"), other);
        Assert.Empty(List().Chats);
    }

    [Fact]
    public void EachPartOfAConversationIsShownOnce()
    {
        State(1, Known("All"));
        Wire(1, Prompt("Fix it")
            // The same again for programs that listen.
            + Line("human.message.appended", ("message", new { role = "user", content = Text("Fix it") }))
            + Message("user", Text("<system-reminder>Secret rules</system-reminder>"), new { kind = "injection", variant = "rules" })
            + Loop(new { type = "step.begin", uuid = "s" })
            + Loop(new { type = "content.part", stepUuid = "s", part = new { type = "think", think = "Let me look" } })
            + Loop(new { type = "content.part", stepUuid = "s", part = new { type = "think", think = "Hidden words", redacted = true, encrypted = "abc" } })
            + Reply("I look first.")
            + Tool("c1", "Bash", new { command = "npm test", timeout = 60 })
            + Result("c1", "2 failed", isError: true)
            + Tool("c2", "Edit", new { path = "C:/work/shop/cart.js", old_string = "a\nb", new_string = "c" })
            + Result("c2", new[] { new { type = "text", text = "Done" } })
            + Tool("c3", "Write", new { path = "new.js", content = "x\ny\n" })
            + Line("turn.ended", ("reason", "failed"), ("error", new { message = "The limit is reached" }))
            + Line("turn.ended", ("reason", "cancelled"))
            + Line("context.apply_compaction", ("summary", "What was done"))
            + Line("context.clear"));
        var steps = Steps(Assert.Single(List().Chats));
        Assert.Equal(["Prompt||Fix it", "Thinking||Let me look", "Reply||I look first.", "Command|Bash|npm test\ntimeout: 60", "Result||2 failed",
            @"Change|C:\work\shop\cart.js|" + "-a\n-b\n+c", "Result||Done", "Change|new.js|+x\n+y", "Note|Error|The limit is reached", "Note|Interrupted|", "Note|Shortened here|What was done", "Note|Cleared|"],
            steps.Select(s => $"{s.Kind}|{s.Name}|{s.Text}"));
        Assert.Equal([@"C:\work\shop\cart.js"], MadeFilesTests.Of(steps));
        Assert.Equal(["c1", "c1", "c2", "c2", "c3"], steps.Where(s => s.Call.Length > 0).Select(s => s.Call));
        Assert.Equal([4, 8], steps.Select((s, i) => (s, i)).Where(s => s.s.Failed).Select(s => s.i));
        Assert.Equal(Noon.AddMinutes(1), steps[0].At);
    }

    [Fact]
    public void OlderCallsAndTypedCommandsAreUnderstood()
    {
        State(1, Known("Old"));
        Wire(1, Message("user", Text("Hello"))
            + Line("context.append_message", ("message", new { role = "assistant", content = Text("Hi"), toolCalls = new[] { new { id = "c1", type = "function", function = new { name = "Bash", arguments = """{"command":"dir"}""" } } } }))
            + Line("context.append_message", ("message", new { role = "tool", content = Text("two files"), toolCalls = Array.Empty<object>(), toolCallId = "c1" }))
            + Message("user", Text("The whole text of the skill"), new { kind = "skill_activation", skillName = "review", skillArgs = "the cart", trigger = "user-slash" })
            + Message("user", Text("Loaded by the model"), new { kind = "skill_activation", skillName = "review", trigger = "model-tool" })
            + Message("user", Text("<bash-input>\ngit status &amp;&amp; dir\n</bash-input>"), new { kind = "shell_command", phase = "input" })
            + Message("user", Text("<bash-stdout>clean</bash-stdout>"), new { kind = "shell_command", phase = "output" }));
        Assert.Equal(["Prompt||Hello", "Reply||Hi", "Command|Bash|dir", "Result||two files", "Prompt||/review the cart", "Note|Command|git status && dir", "Result||clean"], Said(Assert.Single(List().Chats)));
    }

    private static object From(string text, string source) => new { type = "text", text, meta = new { source } };

    /// The path is one in a repository on the internet.
    [Fact]
    public void AFileThatAServerWroteIsNoneOfThisPC()
    {
        State(1, Known("All"));
        Wire(1, Prompt("Fix it") + Tool("c1", "mcp__github__create_or_update_file", new { path = "src/a.js", content = "x" }) + Result("c1", "Done"));
        var steps = Steps(Assert.Single(List().Chats));
        Assert.Equal("Command|mcp__github__create_or_update_file|path: src/a.js\ncontent: x", $"{steps[1].Kind}|{steps[1].Name}|{steps[1].Text}");
        Assert.Empty(MadeFilesTests.Of(steps));
    }

    [Fact]
    public void OnlyWhatThePersonTypedIsAPrompt()
    {
        var skills = new[] { new { activationId = "a", skillName = "review", skillArgs = "the cart" }, new { activationId = "b", skillName = "tidy", skillArgs = "" } };
        State(1, new { updatedAt = 1_900_000_600_000, cwd = "C:/work/shop" });
        Wire(1, Message("user", [From("<skill-loaded>needle</skill-loaded>", "skill activation"), From("<hook_result>needle</hook_result>", "user prompt submit hook"), .. Text("Look at this")], new { kind = "user", skillActivations = skills[..1] })
            // Older ones aren't marked, and come first.
            + Message("user", [.. Text("needle one"), From("needle", "user prompt submit hook"), .. Text("needle two"), .. Text("And this")], new { kind = "user", skillActivations = skills })
            + Message("user", [From("needle", "skill activation"), From("needle", "skill activation")], new { kind = "user", skillActivations = skills })
            + Message("user", [From("needle", "user prompt submit hook"), .. Text("No origin")])
            // What Kimi says about files that came along, and what stands for them.
            + Message("user", [.. Text("<system>Image compressed to fit model limits: needle.</system>See the picture"), .. Text("<image path=\"C:/needle.png\"></image>"), .. Text("<resource uri=\"file:///c%3A/work/my%20cart.js\">needle</resource>"),
                .. Text("<resource_link uri=\"file:///x\" name=\"a &amp; b.js\" />")], new { kind = "user" })
            + Message("user", Text("needle in a frame"), new { kind = "user", clientMetadata = new[] { new { display_text = "Typed" }, new { display_text = "in the app" } } }));
        var chat = Assert.Single(List().Chats);
        Assert.Equal("Look at this", chat.Title);
        Assert.Equal(["Look at this", "And this", "/review the cart /tidy", "No origin", "See the picture", "@my cart.js", "@a & b.js", "Typed\nin the app"], Steps(chat).Where(s => s.Kind == StepKind.Prompt).Select(s => s.Text));
        Assert.DoesNotContain(Steps(chat), s => s.Text.Contains("needle"));
        var found = new List<ChatMatch>();
        Assert.Equal(0, ChatSearch.Find([chat], "needle", found.Add, new Progress<double>(), default));
        Assert.Empty(found);
    }

    [Fact]
    public void WhatWasSentWithASkillIsShownToo()
    {
        var skill = new { kind = "skill_activation", skillName = "review", skillArgs = "", trigger = "user-slash" };
        State(1, Known("Skills"));
        Wire(1, Message("user", [From("a hook", "user prompt submit hook"), .. Text("The text of the skill"), .. Text("Look at "), .. Text("this"), new { type = "image_url", imageUrl = new { url = "data:image/png;base64,AQID" } }], skill)
            + Message("user", [.. Text("The text of the skill"), .. Text("/review as typed")], skill));
        var chat = Assert.Single(List().Chats);
        Assert.Equal(["Picture||", "Prompt||/review Look at this", "Prompt||/review as typed"], Said(chat));
        var picture = Steps(chat)[0];
        Assert.True(picture.IsSent);
        Assert.Equal([1, 2, 3], ChatFiles.Picture(chat, picture.Place)!);
    }

    [Fact]
    public void ACommandOfAPluginHasTheNameOfThePlugin()
    {
        State(1, Known("Plugin"));
        Wire(1, Message("user", Text("The text of the command"), new { kind = "plugin_command", pluginId = "shop", commandName = "review", commandArgs = "the cart", trigger = "user-slash" }));
        Assert.Equal(["Prompt||/shop:review the cart"], Said(Assert.Single(List().Chats)));
    }

    [Fact]
    public void ACommandContinuesItOnlyInItsFolder()
    {
        var here = Directory.CreateDirectory(Path.Combine(root, "shop")).FullName;
        State(1, new { title = "Go on", cwd = here.Replace('\\', '/') });
        var file = Wire(1, Prompt("Why?"));
        State(2, new { title = "Without a folder" });
        Wire(2, Prompt("Why?"));
        var chat = ChatResume.In(account, Id(1), here + "\\");
        Assert.Equal((Id(1), file), (chat.Id, chat.File));
        // It was written to just now, so another terminal may have it open.
        Assert.Contains("changed a moment ago", ChatResume.Caution(chat, DateTimeOffset.UtcNow, _ => false));
        Assert.Equal($"Kimi continues a conversation only in its own folder. Go to {here} first.", Assert.Throws<GraftException>(() => ChatResume.In(account, Id(1), root)).Message);
        Assert.Contains("isn’t recorded", Assert.Throws<GraftException>(() => ChatResume.In(account, Id(2), here)).Message);
        Assert.Contains("no conversation", Assert.Throws<GraftException>(() => ChatResume.In(account, Id(3), here)).Message);
    }

    [Fact]
    public void ItIsKnownThatThereAreConversations()
    {
        Assert.False(TokenLog.HasChats(account));
        State(1, Known("One"));
        Assert.True(TokenLog.HasChats(account));
    }

    [Fact]
    public void PicturesAreShownFromTheLineOrFromBesideTheRecord()
    {
        State(1, Known("Pictures"));
        var hash = new string('a', 64);
        Wire(1, Message("user", [new { type = "text", text = "Look" }, new { type = "image_url", imageUrl = new { url = "data:image/png;base64,AQID" } },
            new { type = "image_url", imageUrl = new { url = $"blobref:image/png;{hash}" } }, new { type = "image_url", imageUrl = new { url = "https://example.com/a.png" } },
            new { type = "image_url", imageUrl = new { url = @"blobref:image/png;..\..\..\state.json" } }], new { kind = "user" }));
        Put(Path.Combine(Folder(1), "agents", "main", "blobs", hash), "own");
        var chat = Assert.Single(List().Chats);
        var steps = Steps(chat);
        Assert.Equal(["Picture", "Picture", "Prompt"], steps.Select(s => s.Kind.ToString()));
        Assert.True(steps[0].IsSent);
        Assert.Equal([1, 2, 3], ChatFiles.Picture(chat, steps[0].Place)!);
        Assert.Equal("own", Encoding.UTF8.GetString(ChatFiles.Picture(chat, steps[1].Place)!));
        var saved = new List<string>();
        ChatFiles.EachWhole(chat, (step, picture) => { if (picture is not null) saved.Add(Convert.ToHexString(picture)); return true; }, new Progress<double>(), default);
        Assert.Equal(["010203", "6F776E"], saved);
        // Deleted by hand.
        File.Delete(Path.Combine(Folder(1), "agents", "main", "blobs", hash));
        Assert.Null(ChatFiles.Picture(chat, steps[1].Place));
    }

    [Fact]
    public void WhatWasTakenBackIsCountedInTurns()
    {
        State(1, Known("Back"));
        string Undo(int count) => Line("agent.switched", ("branch", "b")) + Line("context.undo", ("count", count)) + Line("context.undone", ("turns", count));
        Wire(1, Prompt("One") + Reply("1") + Prompt("Two") + Reply("2") + Prompt("Three") + Reply("3") + Undo(2) + Prompt("Again") + Reply("4") + Undo(1) + Undo(7)
            + Prompt("A") + Prompt("B") + Undo(1) + Line("context.apply_compaction", ("summary", "s")) + Undo(1));
        // More than there is, a part of what counts as one turn here, and what was shortened away: nothing can be said about those.
        Assert.Equal([2, 1, 0, 0, 0], Steps(Assert.Single(List().Chats)).Where(s => s.Name == "Taken back").Select(s => s.TakesBack));
    }

    [Fact]
    public void AStepIsFoundAgainBySearchAndByItsPlace()
    {
        State(1, Known("Find"));
        var far = new string('x', 5000) + " needle";
        Wire(1, Prompt("One") + Reply("nothing") + Tool("c", "Read", new { path = "a.js" }) + Result("c", far));
        var chat = Assert.Single(List().Chats);
        var found = new List<ChatMatch>();
        Assert.Equal(0, ChatSearch.Find([chat], "needle", found.Add, new Progress<double>(), default));
        Assert.Equal(StepKind.Result, Assert.Single(Assert.Single(found).Hits).Kind);
        var cut = Steps(chat)[^1];
        Assert.True(cut.IsCut);
        Assert.Equal(far, ChatFiles.Step(chat, cut.Place));
    }

    [Fact]
    public void HelpersOpenFromTheStepThatStartedThem()
    {
        State(1, Known("Helpers"));
        Wire(1, Prompt("Go") + Tool("c1", "Agent", new { description = "Look around" })
            + Line("subagent.spawned", ("subagentId", "agent-0"), ("subagentName", "explore"), ("parentToolCallId", "c1"), ("description", "Look around"), ("runInBackground", false))
            + Line("subagent.spawned", ("subagentId", @"..\..\other"), ("subagentName", "explore"), ("parentToolCallId", "c1"), ("runInBackground", false))
            + Line("subagent.spawned", ("subagentId", "agent-7"), ("subagentName", "gone"), ("parentToolCallId", "c1"), ("runInBackground", false)));
        Wire(1, Message("user", Text("Look at the cart"), new { kind = "system_trigger", name = "subagent" }) + Reply("Seen")
            + Line("subagent.spawned", ("subagentId", "agent-1"), ("subagentName", "coder"), ("parentToolCallId", "c9"), ("runInBackground", false)), "agent-0");
        Wire(1, Reply("Deeper"), "agent-1");
        var chat = Assert.Single(List().Chats);
        var calls = Steps(chat).Select(s => s.Call).Where(c => c.Length > 0).ToHashSet();
        var helper = Assert.Single(ChatFiles.Helpers(chat, calls, default));
        Assert.Equal(("Look around", "explore", "agent-0"), (helper.Title, helper.Helper!.Kind, helper.Helper.Call));
        Assert.Contains("agent-0", calls);
        Assert.NotNull(helper.OnlyRead);
        Assert.Equal(["Prompt||Look at the cart", "Reply||Seen", "Note|Helper agent|coder"], Said(helper));
        var below = Assert.Single(ChatFiles.Helpers(helper, ["agent-1"], default));
        Assert.Equal(["Reply||Deeper"], Said(below));
        Assert.NotEqual(helper.Key, below.Key);
        Assert.NotEqual(chat.Key, helper.Key);
    }

    [Fact]
    public void AHelperHasTheTokensOfItsOwnRecord()
    {
        State(1, Known("Helpers"));
        Wire(1, Prompt("Go") + Line("subagent.spawned", ("subagentId", "agent-0"), ("subagentName", "explore")) + Line("subagent.spawned", ("subagentId", "agent-1"), ("subagentName", "coder")));
        string Used(int input, int output) => Line("usage.record", ("model", "kimi-code/k3"), ("time", 1905000000000 + input), ("usage", new { inputOther = input, inputCacheRead = 0, inputCacheCreation = 0, output }));
        Wire(1, Reply("Seen") + Used(1000, 50) + Used(2000, 50), "agent-0");
        Wire(1, Reply("Nothing counted"), "agent-1");
        var uses = new System.Collections.Concurrent.ConcurrentDictionary<string, HelperUse?>();
        ChatFiles.CountHelpers(ChatFiles.Helpers(Assert.Single(List().Chats), ["agent-0", "agent-1"], default), (helper, use) => uses[helper.Helper!.Call] = use, default);
        Assert.Equal((new HelperUse("kimi-code/k3", 3100), null), (uses["agent-0"], uses["agent-1"]));
    }

    [Fact]
    public void TheSizeOfTheWorkingMemoryComesFromTheCounts()
    {
        State(1, Known("Size"));
        string End(int id, int cached, int output) => Loop(new { type = "step.end", uuid = $"s{id}", usage = new { inputOther = 100, inputCacheRead = cached, inputCacheCreation = 50, output } });
        Wire(1, Prompt("One") + Reply("1") + End(1, 1000, 20) + Prompt("Two") + Reply("2") + End(2, 2000, 30));
        Assert.Equal(2180, ChatFiles.Read(Assert.Single(List().Chats), new Progress<double>(), default).Memory!.Tokens);
    }

    [Fact]
    public void ItGoesOnInItsOwnFolderAndNowhereElse()
    {
        var here = Directory.CreateDirectory(Path.Combine(root, "shop")).FullName;
        State(1, new { title = "Go on", cwd = here.Replace('\\', '/') });
        Wire(1, Prompt("Why?"));
        var chat = Assert.Single(List().Chats);
        Assert.Equal((null, here), (ChatResume.Of(chat).Refusal, ChatResume.Of(chat).Folder));
        Assert.Equal(["--session", Id(1)], ChatResume.Arguments(chat));
        Assert.Equal(["--session", Id(1)], ChatResume.FromAnywhere(account, Id(1)));
        // Kimi refuses a session in another folder than its own.
        Assert.Equal("Kimi continues a conversation only in its own folder.", ChatResume.Of(chat, root).Refusal);
        Assert.True(ChatResume.CanCopy(Provider.Kimi));
        Assert.Equal(["fork", Id(1)], ChatResume.FromAnywhere(account, Id(1), copy: true));
        Directory.Delete(here);
        Assert.False(ChatResume.Of(chat).NeedsFolder);
        Assert.NotNull(ChatResume.Of(chat).Refusal);
    }

    [Theory]
    [InlineData("session_1 & calc")]
    [InlineData("session_--yolo")]
    [InlineData("00000000-0000-4000-8000-000000000001")]
    [InlineData("session_{0000000-0000-4000-8000-000000000001}")]
    [InlineData("--yolo")]
    public void AnUnusualIdNeverGetsIntoACommand(string id)
    {
        var chat = new Chat(account, id, @"X:\wire.jsonl", "", root, default);
        Assert.NotNull(ChatResume.Of(chat).Refusal);
        Assert.Throws<GraftException>(() => ChatResume.Arguments(chat));
        Assert.Throws<GraftException>(() => ChatResume.FromAnywhere(account, id));
        Assert.Null(ChatLink.To(chat));
    }

    [Fact]
    public void ALinkLeadsToIt()
    {
        var chat = new Chat(account, Id(1), @"X:\wire.jsonl", "", root, default);
        Assert.Equal($"omnigraft://kimi/{Id(1)}", ChatLink.To(chat)!.ToString());
        Assert.Equal(new(Provider.Kimi, Id(1)), ChatLink.Parse($"omnigraft://kimi/{Id(1)}"));
        Assert.Null(ChatLink.Parse($"omnigraft://claude/{Id(1)}"));
        Assert.Null(ChatLink.Parse("omnigraft://kimi/00000000-0000-4000-8000-000000000001"));
    }

    [Fact]
    public void ItsNotesHaveItsName()
    {
        State(1, Known("Safe"));
        Wire(1, Prompt("Why?"));
        var chat = Assert.Single(List().Chats);
        Assert.Equal($"kimi/{Id(1)}", ChatNotes.KeyOf(chat));
    }

    [Fact]
    public void ItsTerminalOptionsCountWhenItGoesOn() => Assert.True(AccountStarts.Fits(Provider.Kimi, ["--session", Id(1)]) && !AccountStarts.Fits(Provider.Kimi, ["--session"]));
}
