using System.Text;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>Sessions of Grok Build, made up after the shape its public source writes (1.0.45).</summary>
public sealed class ChatsGrokTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-grok-chats-" + Guid.NewGuid().ToString("N"));
    private readonly Account account;
    private const long Noon = 1_900_000_000;
    private int minute;

    public ChatsGrokTests()
    {
        account = new() { Provider = Provider.Grok, Name = "side", DataDir = Path.Combine(root, "data"), HomeDir = Path.Combine(root, "home") };
        Directory.CreateDirectory(account.HomeDir);
    }
    public void Dispose() => Directory.Delete(root, true);

    private static string Id(int number) => $"00000000-0000-7000-8000-{number:000000000000}";
    private string Folder(int id, string group = "C%3A%5Cwork%5Cshop") => Path.Combine(account.HomeDir!, "sessions", group, Id(id));
    private static string Put(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }
    private void Summary(int id, params (string Name, object? Value)[] more)
    {
        var all = new Dictionary<string, object?>
        {
            ["info"] = new { id = Id(id), cwd = @"C:\work\shop" }, ["session_summary"] = "First words", ["created_at"] = "2030-05-14T11:00:00Z", ["updated_at"] = "2030-05-14T11:30:00Z",
            ["last_active_at"] = "2030-05-14T12:00:00Z", ["num_messages"] = 4, ["head_branch"] = "main",
        };
        foreach (var (name, value) in more) all[name] = value;
        Put(Path.Combine(Folder(id), "summary.json"), JsonSerializer.Serialize(all));
    }
    private string Updates(int id, string text) => Put(Path.Combine(Folder(id), "updates.jsonl"), text);

    private string Line(string tag, params (string Name, object? Value)[] more) => Update("session/update", tag, more);
    private string Own(string tag, params (string Name, object? Value)[] more) => Update("_x.ai/session/update", tag, more);
    private string Update(string method, string tag, (string Name, object? Value)[] more)
    {
        var update = new Dictionary<string, object?> { ["sessionUpdate"] = tag };
        foreach (var (name, value) in more) update[name] = value;
        var at = Noon + 60 * minute++;
        return JsonSerializer.Serialize(new { timestamp = at, method, @params = new { sessionId = Id(1), update, _meta = new { totalTokens = 1000 + minute } } }) + "\n";
    }
    private static object Text(string text) => new { type = "text", text };
    private string Prompt(string text, int? index = null) => Line("user_message_chunk", ("content", Text(text)), ("_meta", index is null ? null : new { promptIndex = index }));
    private string Reply(string text) => Line("agent_message_chunk", ("content", Text(text)));

    private ChatList List() => ChatFiles.List(account, default);
    private static IReadOnlyList<ChatStep> Steps(Chat chat) => ChatFiles.Read(chat, new Progress<double>(), default).Steps;
    private static string[] Said(Chat chat) => [.. Steps(chat).Select(s => $"{s.Kind}|{s.Name}|{s.Text}")];

    [Fact]
    public void ASessionIsListedWithItsTitleFolderBranchAndTimes()
    {
        Summary(1, ("generated_title", " Fix the total "));
        var file = Updates(1, Prompt("Why?"));
        Summary(2, ("generated_title", " "), ("updated_at", "2030-05-13T11:30:00Z"), ("last_active_at", null));
        Updates(2, Prompt("Why?"));
        var chats = List().Chats;
        Assert.Equal(["Fix the total", "First words"], chats.Select(c => c.Title));
        Assert.Equal((Id(1), @"C:\work\shop", "main", file, new FileInfo(file).Length), (chats[0].Id, chats[0].Folder, chats[0].Branch, chats[0].File, chats[0].Size));
        Assert.Equal((new DateTimeOffset(2030, 5, 14, 11, 0, 0, default), new DateTimeOffset(2030, 5, 14, 12, 0, 0, default)), (chats[0].Started, chats[0].Last));
        Assert.Equal(new DateTimeOffset(2030, 5, 13, 11, 30, 0, default), chats[1].Last);
    }

    [Fact]
    public void HelpersHiddenAndEmptySessionsAreNoConversations()
    {
        Summary(1);
        Updates(1, Prompt("Why?"));
        Summary(2, ("session_kind", "subagent"));
        Updates(2, Prompt("Look"));
        Summary(3, ("hidden", true));
        Updates(3, Prompt("Look"));
        Summary(4, ("session_summary", ""), ("num_messages", 0));
        Updates(4, "");
        // A fork begins without messages of its own.
        Summary(5, ("session_summary", ""), ("num_messages", 0), ("parent_session_id", Id(1)), ("session_kind", "fork"), ("last_active_at", "2030-05-10T12:00:00Z"));
        Updates(5, Prompt("From the other"));
        var list = List();
        Assert.Equal([Id(1), Id(5)], list.Chats.Select(c => c.Id));
        Assert.Equal(("From the other", 0), (list.Chats[1].Title, list.Unreadable));
    }

    [Fact]
    public void DamageIsCountedAndWhatGrokKeepsBesideIsLeftAlone()
    {
        Summary(1);
        Updates(1, Prompt("Why?"));
        Put(Path.Combine(Folder(2), "summary.json"), "{ \"info\": ");
        Updates(2, Prompt("Torn"));
        Put(Path.Combine(account.HomeDir!, "sessions", "session_search.sqlite"), "x");
        Put(Path.Combine(account.HomeDir!, "sessions", "C%3A%5Cwork%5Cshop", "prompt_history.jsonl"), "x");
        Put(Path.Combine(account.HomeDir!, "sessions", ".tmp", Id(3), "summary.json"), "{");
        // It has messages, but the file with them is gone.
        Summary(4);
        var list = List();
        Assert.Equal((Id(1), 2), (Assert.Single(list.Chats).Id, list.Unreadable));
    }

    [Fact]
    public void EachPartOfAConversationIsShown()
    {
        Summary(1);
        Updates(1, Prompt("<resume-context>From before</resume-context>Fix it", 0)
            + Line("agent_thought_chunk", ("content", Text("Let me look")))
            + Line("available_commands_update", ("availableCommands", Array.Empty<object>()))
            + Reply("I look first.")
            + Line("tool_call", ("toolCallId", "c1"), ("title", "run_terminal_cmd"), ("kind", "execute"), ("status", "pending"), ("rawInput", new { command = "npm test", timeout = 60 }))
            // The same again with a nicer title, then what comes in while it runs.
            + Line("tool_call_update", ("toolCallId", "c1"), ("title", "Run npm test"), ("rawInput", new { variant = "Bash", command = "npm test" }))
            + Line("tool_call_update", ("toolCallId", "c1"), ("status", "in_progress"), ("content", new[] { new { type = "content", content = Text("1 fai") } }))
            + Line("tool_call_update", ("toolCallId", "c1"), ("status", "failed"), ("content", new[] { new { type = "content", content = Text("1 failed") } }))
            + Line("tool_call", ("toolCallId", "c2"), ("title", "search_replace"), ("rawInput", new { file_path = @"C:\work\shop\cart.js", old_string = "a", new_string = "b" }))
            + Line("tool_call_update", ("toolCallId", "c2"), ("status", "completed"), ("content", new object[] { new { type = "diff", path = "cart.js", oldText = "a", newText = "b" } }), ("rawOutput", "Replaced"))
            + Line("user_message_chunk", ("content", new { type = "text", text = "<frame>stop that</frame>", _meta = new { displayText = "stop that" } }), ("_meta", new { interjection = true }))
            + Line("user_message_chunk", ("content", Text("A task has ended")), ("_meta", new { hostTurn = true }))
            + Line("user_message_chunk", ("content", new { type = "text", text = "git status", _meta = new { bash_command = "git status" } }))
            + Own("auto_compact_completed", ("tokens_before", 9000), ("tokens_after", 500)));
        var steps = Steps(Assert.Single(List().Chats));
        Assert.Equal(["Prompt||Fix it", "Thinking||Let me look", "Reply||I look first.", "Command|run_terminal_cmd|npm test\ntimeout: 60", "Result||1 failed",
            @"Change|C:\work\shop\cart.js|" + "-a\n+b", "Result||Replaced", "Prompt||stop that", "Note|Added by the app|A task has ended", "Note|Command|git status", "Note|Shortened here|"],
            steps.Select(s => $"{s.Kind}|{s.Name}|{s.Text}"));
        Assert.Equal(["c1", "c1", "c2", "c2"], steps.Where(s => s.Call.Length > 0).Select(s => s.Call));
        Assert.True(steps[4].Failed && !steps[6].Failed);
        Assert.Equal([@"C:\work\shop\cart.js"], MadeFilesTests.Of(steps));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(Noon), steps[0].At);
    }

    /// Its other tools for files, which a setting chooses.
    [Fact]
    public void AFileCanBeChangedByLineOrByAPatch()
    {
        string Step(string id, string tool, object input, string status) => Line("tool_call", ("toolCallId", id), ("title", tool), ("rawInput", input))
            + Line("tool_call_update", ("toolCallId", id), ("status", status), ("rawOutput", new { type = "ApplyPatch" }));
        object[] edits = [new { op = "replace", anchor = "2:abc", content = "one\ntwo" }, new { op = "insert_after", anchor = "EOF", content = "end" }];
        Summary(1);
        Updates(1, Prompt("Go", 0) + Step("c1", "hashline_edit", new { file_path = "a.js", edits }, "completed")
            + Step("c2", "hashline_edit", new { file_path = "b.js", edits = JsonSerializer.Serialize(edits) }, "completed")
            + Step("c3", "hashline_edit", new { file_path = "c.js", edits = edits[1] }, "failed")
            + Step("c4", "apply_patch", new { patch = "*** Begin Patch\n*** Add File: d.js\n+x\n*** End Patch" }, "completed")
            + Step("c5", "apply_patch", new { patch = "*** Begin Patch\n*** Add File: e.js\n+x\n*** End Patch" }, "failed")
            + Step("c6", "files__write", new { path = "f.js", content = "x" }, "completed"));
        var steps = Steps(Assert.Single(List().Chats));
        Assert.Equal(["Change|a.js|+one\n+two\n+end", "Change|b.js|+one\n+two\n+end", "Change|c.js|+end", "Change||*** Begin Patch\n*** Add File: d.js\n+x\n*** End Patch",
            "Change||*** Begin Patch\n*** Add File: e.js\n+x\n*** End Patch", "Command|files__write|path: f.js\ncontent: x"], steps.Where(s => s.Kind is StepKind.Change or StepKind.Command).Select(s => $"{s.Kind}|{s.Name}|{s.Text}"));
        Assert.Equal(["d.js", "b.js", "a.js"], MadeFilesTests.Of(steps).Select(f => Path.GetFileName(f)));
    }

    [Fact]
    public void LinesOfOlderVersionsHaveNoCover()
    {
        Summary(1);
        Updates(1, JsonSerializer.Serialize(new { sessionId = Id(1), update = new { sessionUpdate = "user_message_chunk", content = Text("Old") } }) + "\nnot json\n");
        Assert.Equal(["Prompt||Old"], Said(Assert.Single(List().Chats)));
    }

    [Fact]
    public void APictureIsShownFromItsLine()
    {
        Summary(1);
        Updates(1, Line("user_message_chunk", ("content", new { type = "image", data = "AQID", mimeType = "image/png" })) + Prompt("Look"));
        var chat = Assert.Single(List().Chats);
        var picture = Steps(chat)[0];
        Assert.Equal((StepKind.Picture, true), (picture.Kind, picture.IsSent));
        Assert.Equal([1, 2, 3], ChatFiles.Picture(chat, picture.Place)!);
    }

    [Fact]
    public void WhatWasTakenBackIsCountedInTurns()
    {
        string Back(int to) => Own("rewind_marker", ("target_prompt_index", to), ("created_at", "2030-05-14T12:00:00Z"));
        Summary(1);
        Updates(1, Prompt("One", 0) + Reply("1") + Prompt("Two", 1) + Reply("2") + Prompt("Three", 2) + Reply("3") + Back(1) + Prompt("Again", 1) + Reply("4") + Back(5) + Back(0));
        Assert.Equal([2, 0, 2], Steps(Assert.Single(List().Chats)).Where(s => s.Name == "Taken back").Select(s => s.TakesBack));
        // Before Grok numbered them, each run of chunks was a prompt, and a line of any kind ends a run.
        Updates(1, Prompt("One") + Prompt("more") + Reply("1") + Prompt("Two") + Reply("2") + Back(1) + Prompt("A") + Line("plan", ("entries", Array.Empty<object>())) + Prompt("B") + Back(2));
        Assert.Equal([1, 0], Steps(Assert.Single(List().Chats)).Where(s => s.Name == "Taken back").Select(s => s.TakesBack));
    }

    [Fact]
    public void HelpersOpenFromTheStepThatStartedThem()
    {
        Summary(1);
        Updates(1, Prompt("Go") + Own("subagent_spawned", ("subagent_id", "s1"), ("child_session_id", Id(2)), ("subagent_type", "explore"), ("description", "Look around")));
        Put(Path.Combine(Folder(1), "subagents", "s1", "meta.json"), JsonSerializer.Serialize(new { subagent_id = "s1", parent_session_id = Id(1), child_session_id = Id(2), subagent_type = "explore", description = "Look around", prompt = "p", status = "completed", started_at = "2030-05-14T12:01:00Z" }));
        Put(Path.Combine(Folder(1), "subagents", "s2", "meta.json"), "{");
        Put(Path.Combine(Folder(1), "subagents", "s3", "meta.json"), JsonSerializer.Serialize(new { child_session_id = @"..\..\x", description = "Away" }));
        // It worked in another folder.
        Put(Path.Combine(Folder(2, "elsewhere-0123456789abcdef"), "summary.json"), JsonSerializer.Serialize(new { info = new { id = Id(2), cwd = @"C:\work\copy" }, session_summary = "x", session_kind = "subagent", num_messages = 2 }));
        Put(Path.Combine(Folder(2, "elsewhere-0123456789abcdef"), "updates.jsonl"), Prompt("Look at the cart") + Reply("Seen"));
        var chat = Assert.Single(List().Chats);
        var note = Steps(chat)[^1];
        Assert.Equal((StepKind.Note, "Helper agent", "Look around", Id(2)), (note.Kind, note.Name, note.Text, note.Call));
        var helper = Assert.Single(ChatFiles.Helpers(chat, [note.Call], default));
        Assert.Equal(("Look around", "explore", Id(2), Id(2)), (helper.Title, helper.Helper!.Kind, helper.Helper.Call, helper.Id));
        Assert.NotNull(helper.OnlyRead);
        Assert.Equal(["Prompt||Look at the cart", "Reply||Seen"], Said(helper));
    }

    [Fact]
    public void AHelperHasTheTokensOfItsOwnSessionWithoutThoseItBeganWith()
    {
        static object Turn(string at, int input, bool isLow = false) => new { turnNumber = 1, endedAt = at, usageIsIncomplete = isLow, modelUsage = new Dictionary<string, object> { ["grok-4.6"] = new { inputTokens = input, outputTokens = 50, modelCalls = 2 } } };
        Summary(1);
        Updates(1, Prompt("Go"));
        Put(Path.Combine(Folder(1), "subagents", "s1", "meta.json"), JsonSerializer.Serialize(new { subagent_id = "s1", parent_session_id = Id(1), child_session_id = Id(2), subagent_type = "explore", description = "Look", started_at = "2030-05-14T11:00:00Z" }));
        Summary(2, ("session_kind", "subagent_fork"));
        var file = Updates(2, Prompt("Look"));
        var helper = Assert.Single(ChatFiles.Helpers(List().Chats.Single(c => c.Id == Id(1)), [Id(2)], default));
        HelperUse? Count()
        {
            HelperUse? its = new("none", 0);
            ChatFiles.CountHelpers([helper], (_, use) => its = use, default);
            return its;
        }
        // Before version 1.0.14, Grok saved none.
        Assert.Null(Count());
        var usage = Path.Combine(Path.GetDirectoryName(file)!, "usage.json");
        // A copy of another session begins with its turns.
        Put(usage, JsonSerializer.Serialize(new { turns = new[] { Turn("2030-05-14T10:00:00Z", 9000), Turn("2030-05-14T11:05:00Z", 1000) } }));
        Assert.Equal(new HelperUse("grok-4.6", 1050), Count());
        Put(usage, JsonSerializer.Serialize(new { turns = new[] { Turn("2030-05-14T11:05:00Z", 1000, isLow: true) } }));
        Assert.Equal(new HelperUse("grok-4.6", 1050) { IsLow = true }, Count());
    }

    [Fact]
    public void TheSizeOfTheWorkingMemoryComesFromTheCounts()
    {
        Summary(1);
        Updates(1, Prompt("One") + Reply("1"));
        Assert.Equal(1002, ChatFiles.Read(Assert.Single(List().Chats), new Progress<double>(), default).Memory!.Tokens);
        minute = 0;
        Updates(1, Prompt("One") + Reply("1") + Own("auto_compact_completed", ("tokens_before", 1002), ("tokens_after", 500)));
        var memory = ChatFiles.Read(Assert.Single(List().Chats), new Progress<double>(), default).Memory!;
        Assert.Equal((500, 1, 1002), (memory.Tokens, memory.Shortened, memory.Before));
        // Older versions didn't write what it was before.
        foreach (var (before, said) in new (int?, long)[] { (1234, 1234), (null, 1005) })
        {
            minute = 0;
            Updates(1, Prompt("One") + Reply("1") + Own("auto_compact_completed", ("tokens_before", 1002), ("tokens_after", 500)) + Prompt("Two") + Reply("2") + Own("auto_compact_completed", ("tokens_before", before), ("tokens_after", 600)));
            memory = ChatFiles.Read(Assert.Single(List().Chats), new Progress<double>(), default).Memory!;
            Assert.Equal((600, 2, said), (memory.Tokens, memory.Shortened, memory.Before));
        }
    }

    private string Chunk(string text, object? its = null, object? about = null) => Line("user_message_chunk", ("content", new { type = "text", text, _meta = about }), ("_meta", its));

    [Fact]
    public void OnlyWhatThePersonTypedIsAPrompt()
    {
        string Woken(string prompt, string text) => JsonSerializer.Serialize(new { timestamp = Noon, @params = new { update = new { sessionUpdate = "user_message_chunk", content = Text(text) }, _meta = new { promptId = prompt } } }) + "\n";
        Summary(1, ("session_summary", ""));
        string[] apps = ["task-completed-1", "subagent-completed-1", "parent-agent-message-1", "workflow-completed-1", "notifications-1", "goal-summary-1", "goal-classifier-nudge-1", "scheduler-fired-1", "plan-resume-1"];
        Updates(1, string.Concat(apps.Select(a => Woken(a, "needle")))
            + Chunk("needle", new { hideFromScrollback = true, promptIndex = 0 })
            + Chunk("  <system-reminder>needle</system-reminder>") + Chunk("<monitor-event>needle") + Chunk("---") + Chunk("3 monitor events from needle (use x)")
            + Chunk("needle", null, new { displayText = "needle", displayAsCron = true })
            + Woken("parent-message-1", "Sent by the person") + Woken("my-prompt", "Typed")
            + Chunk("needle", null, new { combinedDisplayTexts = new[] { "First", "Second" } })
            // A skill: what was typed, then its text.
            + Chunk("<command-name>review</command-name>\n<command-message>/review</command-message>\n<command-args>the cart</command-args>") + Chunk("needle in the skill")
            + Chunk("<command-name>tidy</command-name>") + Reply("Tidy") + Prompt("After it")
            + Chunk("# /loop -- schedule a needle\n\n## Input\n5m check"));
        var chat = Assert.Single(List().Chats);
        Assert.Equal("Sent by the person", chat.Title);
        string[] typed = ["Sent by the person", "Typed", "First", "Second", "/review the cart", "/tidy", "After it", "/loop 5m check"];
        Assert.Equal(typed, Steps(chat).Where(s => s.Kind == StepKind.Prompt).Select(s => s.Text));
        Assert.Equal(16, Steps(chat).Count(s => (s.Kind, s.Name) == (StepKind.Note, "Added by the app")));
        var found = new List<ChatMatch>();
        Assert.Equal(0, ChatSearch.Find([chat], "needle", found.Add, new Progress<double>(), default));
        Assert.All(Assert.Single(found).Hits, h => Assert.Equal(StepKind.Note, h.Kind));
        // The whole text of a step is found again by its place, also of what belongs to the line before.
        Assert.All(Steps(chat), s => Assert.Equal(s.Text, ChatFiles.Step(chat, s.Place)));
    }

    [Theory]
    [InlineData("<command-name>review</command-name>\n<command-message>/review</command-message>\n<command-args>the cart</command-args>", false, "/review the cart")]
    // Cut off after some words.
    [InlineData("<command-name>review</command-name> <command-message>/review</command-message> <command-args>the cart and", false, "/review the cart and")]
    [InlineData("<system-reminder>\nA goal has been set\n</system-reminder>\n\nBuild a shop", false, "Build a shop")]
    [InlineData("<system-reminder>Only the app", false, "/tidy")]
    // A name that somebody chose stays as it is.
    [InlineData("<command-name>mine</command-name>", true, "<command-name>mine</command-name>")]
    public void ATitleHoldsOnlyWhatWasTyped(string saved, bool isManual, string title)
    {
        // The command is the first line of all.
        Updates(1, Chunk("<command-name>tidy</command-name>") + Chunk("The text of the skill") + Reply("Tidy"));
        foreach (var name in new[] { "generated_title", "session_summary" }.Take(isManual ? 1 : 2))
        {
            Summary(1, ("session_summary", "Other"), (name, saved), ("title_is_manual", isManual));
            var chat = Assert.Single(List().Chats);
            Assert.Equal(title, chat.Title);
            Assert.Equal(["Prompt||/tidy", "Note|Added by the app|The text of the skill", "Reply||Tidy"], Said(chat));
        }
    }

    [Fact]
    public void WhatWasTypedWhileGrokWorkedByItselfIsStillAPrompt()
    {
        string Meanwhile(string text, bool isHidden) => JsonSerializer.Serialize(new { timestamp = Noon, @params = new { update = new { sessionUpdate = "user_message_chunk", content = Text(text), _meta = new { interjection = true, hideFromScrollback = isHidden } }, _meta = new { promptId = "scheduler-fired-1" } } }) + "\n";
        Summary(1);
        Updates(1, Meanwhile("Wait", false) + Meanwhile("From Grok", true) + Meanwhile("<system-reminder>Also from Grok", false)
            // A picture that was sent with a command isn't the text of a skill.
            + Chunk("<command-name>review</command-name>") + Line("user_message_chunk", ("content", new { type = "image", data = "AQID", mimeType = "image/png" })));
        var steps = Steps(Assert.Single(List().Chats));
        Assert.Equal([StepKind.Prompt, StepKind.Note, StepKind.Note, StepKind.Prompt, StepKind.Picture], steps.Select(s => s.Kind));
        Assert.True(steps[^1].IsSent);
    }

    [Fact]
    public void ACommandContinuesItOnlyInItsFolder()
    {
        var here = Directory.CreateDirectory(Path.Combine(root, "shop")).FullName;
        Summary(1, ("info", new { id = Id(1), cwd = here }));
        var file = Updates(1, Prompt("Why?"));
        Assert.Equal(file, ChatResume.In(account, Id(1), here).File);
        Assert.Equal($"Grok continues a conversation only in its own folder. Go to {here} first.", Assert.Throws<GraftException>(() => ChatResume.In(account, Id(1), root)).Message);
        Assert.True(TokenLog.HasChats(account));
    }

    [Fact]
    public void ItGoesOnInItsOwnFolder()
    {
        var here = Directory.CreateDirectory(Path.Combine(root, "shop")).FullName;
        Summary(1, ("info", new { id = Id(1), cwd = here }));
        Updates(1, Prompt("Why?"));
        var chat = Assert.Single(List().Chats);
        Assert.Equal((null, here), (ChatResume.Of(chat).Refusal, ChatResume.Of(chat).Folder));
        Assert.Equal(["--resume", Id(1)], ChatResume.Arguments(chat));
        Assert.Equal(["--resume", Id(1)], ChatResume.FromAnywhere(account, Id(1)));
        Assert.Equal("Grok continues a conversation only in its own folder.", ChatResume.Of(chat, root).Refusal);
        Assert.Equal(["--resume", Id(1), "--fork-session"], ChatResume.FromAnywhere(account, Id(1), copy: true));
        // Grok would look for a title like this.
        Assert.Throws<GraftException>(() => ChatResume.FromAnywhere(account, "Fix the total"));
        Assert.Equal($"omnigraft://grok/{Id(1)}", ChatLink.To(chat)!.ToString());
        Assert.Equal(new(Provider.Grok, Id(1)), ChatLink.Parse($"omnigraft://grok/{Id(1)}"));
        Assert.True(AccountStarts.Fits(Provider.Grok, ["--resume", Id(1)]) && AccountStarts.Fits(Provider.Grok, ["--resume", Id(1), "--fork-session"]));
    }

    [Fact]
    public void WordsAreFoundInWhatWasSaidAndDone()
    {
        Summary(1);
        Updates(1, Prompt("One") + Line("tool_call_update", ("toolCallId", "c"), ("status", "completed"), ("content", new[] { new { type = "content", content = Text("a needle here") } })));
        var found = new List<ChatMatch>();
        Assert.Equal(0, ChatSearch.Find(List().Chats, "needle", found.Add, new Progress<double>(), default));
        Assert.Equal(StepKind.Result, Assert.Single(Assert.Single(found).Hits).Kind);
    }
}
