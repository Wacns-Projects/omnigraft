using System.Text;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ChatsClaudeTests : IDisposable
{
    private const string Shop = @"C:\work\shop";
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-claude-chats-" + Guid.NewGuid().ToString("N"));
    private readonly Account account;

    // With both folders set, nothing of this PC is read.
    public ChatsClaudeTests() => account = new() { Provider = Provider.Claude, Name = "work", DataDir = Path.Combine(root, "data"), HomeDir = Path.Combine(root, "home") };
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }

    private static string Id(int number) => $"00000000-0000-4000-8000-{number:000000000000}";
    private static string Json(object value) => JsonSerializer.Serialize(value) + "\n";

    private static Dictionary<string, object?> Line(string type, int minute, string cwd) =>
        // The type comes after the message, as in real records.
        new() { ["parentUuid"] = null, ["isSidechain"] = false, ["message"] = null, ["type"] = type, ["uuid"] = Guid.NewGuid().ToString(), ["timestamp"] = $"2030-05-14T10:{minute:00}:00Z", ["cwd"] = cwd, ["gitBranch"] = "main" };

    private static string User(object content, int minute = 0, string cwd = Shop, params (string Name, object? Value)[] more)
    {
        var line = Line("user", minute, cwd);
        line["message"] = new { role = "user", content };
        foreach (var (name, value) in more) line[name] = value;
        return Json(line);
    }

    private static string Claude(object content, int minute = 1, string cwd = Shop, params (string Name, object? Value)[] more)
    {
        var line = Line("assistant", minute, cwd);
        line["message"] = new { role = "assistant", model = "claude-opus-5-6", content };
        foreach (var (name, value) in more) line[name] = value;
        return Json(line);
    }

    private static string Queued(object prompt, object? origin, bool meta = false)
    {
        var line = Line("attachment", 2, Shop);
        line.Remove("message");
        var sent = new Dictionary<string, object?> { ["type"] = "queued_command", ["prompt"] = prompt, ["origin"] = origin };
        if (meta) sent["isMeta"] = true;
        line["attachment"] = sent;
        return Json(line);
    }

    private static object Text(string text) => new { type = "text", text };
    private static object Image(params byte[] bytes) => new { type = "image", source = new { type = "base64", media_type = "image/png", data = Convert.ToBase64String(bytes) } };
    private static string Filler(int bytes) => string.Concat(Enumerable.Repeat(Json(new { type = "data-flow-records", text = new string('x', 1000) }), bytes / 1000));

    private string Save(int id, string text, string project = "C--work-shop") => Save(Path.Combine(account.HomeDir!, "projects", project, Id(id) + ".jsonl"), text);
    private static string Save(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private ChatList List() => ChatFiles.List(account, default);
    private Chat Only() => Assert.Single(List().Chats);
    private IReadOnlyList<ChatStep> Steps(string text)
    {
        Save(1, text);
        return ChatFiles.Read(Only(), new Progress<double>(), default).Steps;
    }

    [Fact]
    public void AChatIsListedWithWhatItsRecordSays()
    {
        var file = Save(1, User("Why is the total wrong?") + Claude(new[] { Text("Because.") }, 7) + Json(new { type = "mode", mode = "normal" }));
        File.SetLastWriteTimeUtc(file, new(2031, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var chat = Only();
        Assert.Equal((Id(1), file, "Why is the total wrong?", Shop, "main"), (chat.Id, chat.File, chat.Title, chat.Folder, chat.Branch));
        // The time of the last message and not of the file, which can be written to much later.
        Assert.Equal((new DateTimeOffset(2030, 5, 14, 10, 0, 0, default), new DateTimeOffset(2030, 5, 14, 10, 7, 0, default)), (chat.Started, chat.Last));
        Assert.Equal((new FileInfo(file).Length, false, null, null), (chat.Size, chat.Archived, chat.OnlyRead, chat.ListedBy));
    }

    [Fact]
    public void HelpersAndFilesThatWereSetAsideAreNoChats()
    {
        var text = User("Hello");
        Save(1, text);
        var folder = Path.Combine(account.HomeDir!, "projects", "C--work-shop");
        Save(Path.Combine(folder, Id(1), "subagents", "agent-1.jsonl"), text);
        Save(Path.Combine(folder, Id(1), "subagents", Id(2) + ".jsonl"), text);
        Save(Path.Combine(folder, Id(3) + ".orphaned-1.jsonl"), text);
        Save(Path.Combine(folder, "notes.jsonl"), text);
        Save(Path.Combine(account.HomeDir!, "projects", Id(4) + ".jsonl"), text);
        Assert.Equal(Id(1), Only().Id);
    }

    [Fact]
    public void HelpersAreFoundWithWhatTheyWereFor()
    {
        Save(1, User("Hello"));
        var folder = Path.Combine(account.HomeDir!, "projects", "C--work-shop", Id(1));
        string Work(string task) => User(task, more: ("isSidechain", true)) + Claude("Done").Replace("\"isSidechain\":false", "\"isSidechain\":true");
        void Helper(string name, int minute, object? about, string inside = "")
        {
            var file = Path.Combine(folder, "subagents", inside, $"agent-{name}.jsonl");
            Save(file, Work("Task of " + name));
            File.SetLastWriteTimeUtc(file, new DateTime(2030, 5, 14, 10, minute, 0, DateTimeKind.Utc));
            if (about is not null) File.WriteAllText(Path.ChangeExtension(file, ".meta.json"), JsonSerializer.Serialize(about));
        }
        Helper("b", 2, new { agentType = "Explore", description = "Look around", toolUseId = "call-b" });
        Helper("a", 1, new { agentType = "general-purpose", description = "Fix it", toolUseId = "call-a" });
        Helper("n", 3, new { agentType = "Explore", description = "Nested", toolUseId = "call-n", parentAgentId = "a" });
        Helper("w", 4, new { agentType = "workflow-subagent", description = "Review" }, @"workflows\wf_1");
        Helper("x", 5, null, @"workflows\wf_2");
        Save(Path.Combine(folder, "subagents", "workflows", "wf_1", "journal.jsonl"), "{}\n");
        Directory.CreateDirectory(Path.Combine(folder, "workflows"));
        File.WriteAllText(Path.Combine(folder, "workflows", "wf_1.json"), """{"workflowName":"review-changes"}""");

        var chat = Only();
        var helpers = ChatFiles.Helpers(chat, [], default);
        Assert.Equal([("Fix it", new Helper("call-a", "general-purpose")), ("Look around", new("call-b", "Explore")), ("Nested", new("call-n", "Explore")),
            ("Review", new("wf_1", "", "review-changes")), ("", new("wf_2", "", "Without a name"))], helpers.Select(h => (h.Title, h.Helper!)));
        Assert.Equal(5, helpers.Select(h => h.Key).Append(chat.Key).Distinct().Count() - 1);
        Assert.Equal("Nested", Assert.Single(ChatFiles.Helpers(helpers[0], [], default)).Title);
        Assert.Empty(ChatFiles.Helpers(helpers[3], [], default));

        // Its own lines are those that are left out of a conversation.
        Assert.Equal(["Task of w", "Done"], ChatFiles.Read(helpers[3], new Progress<double>(), default).Steps.Select(s => s.Text));
        Assert.Single(ChatSearch.FindIn(helpers[3], "Task", default));
        Assert.NotNull(ChatResume.Of(helpers[0]).Refusal);
        Assert.Null(ChatLink.To(helpers[0] with { Id = Id(2) }));
    }

    /// Lines with names that can be told apart: "a" is a prompt, "a<b" one that was sent after b, and "|a" says that the chat was shortened.
    private static string Named(params string[] lines) => string.Concat(lines.Select(l => l[0] == '|'
        ? Json(new { parentUuid = (string?)null, type = "system", subtype = "compact_boundary", uuid = l[1..], timestamp = "2020-05-14T10:00:00Z" })
        : l.Split('<') is var its ? User(its[0], 0, Shop, ("uuid", its[0]), ("parentUuid", its.ElementAtOrDefault(1))) : ""));

    private Chat One(int id) => List().Chats.Single(c => c.Id == Id(id));

    [Fact]
    public void AChatThatWentOnInANewFileHasItsBeginning()
    {
        // The new file has the last lines of the old one again, which went on by itself.
        var oldest = Save(1, Named("a", "b", "|c", "d", "e"));
        Save(2, Named("|c", "b", "f", "|g", "h"));
        Save(3, Named("|g", "f", "i"));
        var text = ChatFiles.Read(One(3), new Progress<double>(), default);
        Assert.Equal((false, "a b f i"), (text.StartsMidway, string.Join(' ', text.Steps.Select(s => s.Text))));
        Assert.Equal((oldest, "a"), (text.Steps[0].Place.File, ChatFiles.Step(One(3), text.Steps[0].Place)));
        Assert.Equal("a b f h", string.Join(' ', ChatFiles.Read(One(2), new Progress<double>(), default).Steps.Select(s => s.Text)));
        Assert.Equal("a b d e", string.Join(' ', ChatFiles.Read(One(1), new Progress<double>(), default).Steps.Select(s => s.Text)));
        // Within the conversation it is found, and a search over all looks at each file once.
        Assert.Equal(oldest, Assert.Single(ChatSearch.FindIn(One(3), "a", default)).File);
        var found = new List<Chat>();
        ChatSearch.Find(List().Chats, "a", c => { lock (found) found.Add(c.Chat); }, new Progress<double>(), default);
        Assert.Equal(Id(1), Assert.Single(found).Id);
    }

    [Fact]
    public void HelpersAreSearchedForTheChatTheyWorkedFor()
    {
        Save(1, User("Nothing here"));
        Save(2, User("The total"));
        void Helper(int chat, string name, string text) => Save(Path.Combine(account.HomeDir!, "projects", "C--work-shop", Id(chat), "subagents", "workflows", "wf_1", $"agent-{name}.jsonl"), User(text));
        Helper(1, "a", "Add up the total");
        Helper(1, "b", "Something else");
        Helper(2, "c", "A TOTAL");
        var found = new List<(string Of, string Helper)>();
        // An account that isn't Claude's is passed over.
        var chats = List().Chats.Append(One(1) with { Home = Account.Default(Provider.ChatGpt), File = "none" }).ToList();
        Assert.Equal(0, ChatSearch.FindInHelpers(chats, "total", (of, match) => { lock (found) found.Add((of.Id, Path.GetFileName(match.Chat.File))); }, new Progress<double>(), default));
        Assert.Equal([(Id(1), "agent-a.jsonl"), (Id(2), "agent-c.jsonl")], found.Order());
    }

    [Fact]
    public void HelpersOfAnEarlierPartAreListedIfThatPartStartedThem()
    {
        Save(1, Named("a", "|c", "d"));
        Save(2, Named("|c", "b"));
        foreach (var call in new[] { "one", "two" })
        {
            Save(Path.Combine(account.HomeDir!, "projects", "C--work-shop", Id(1), "subagents", $"agent-{call}.jsonl"), User("Go"));
            Save(Path.Combine(account.HomeDir!, "projects", "C--work-shop", Id(1), "subagents", $"agent-{call}.meta.json"), Json(new { toolUseId = call }));
        }
        Assert.Equal("one", Assert.Single(ChatFiles.Helpers(One(2), ["one"], default)).Helper!.Call);
        Assert.Equal(2, ChatFiles.Helpers(One(1), ["one"], default).Count);
        // It can be stopped, and without calls it doesn't look for the earlier parts at all.
        Assert.ThrowsAny<OperationCanceledException>(() => ChatFiles.Helpers(One(2), ["one"], new(true)));
        Assert.Empty(ChatFiles.Helpers(One(2), [], new(true)));
    }

    [Fact]
    public void AMissingBeginningIsTold()
    {
        Save(1, Named("|c", "b"));
        Save(2, Named("|c", "d"));
        // In another project, and one that only speaks of it.
        Save(3, Named("a", "|c"), "C--other");
        Save(4, User("\"c\""));
        var text = ChatFiles.Read(One(1), new Progress<double>(), default);
        Assert.Equal((true, "b"), (text.StartsMidway, Assert.Single(text.Steps).Text));
        // Shortened later on is no other file.
        Save(5, Named("a", "|c", "b"));
        Assert.False(ChatFiles.Read(One(5), new Progress<double>(), default).StartsMidway);
    }

    [Fact]
    public void ChatsThatShareAPartKnowEachOther()
    {
        Save(1, Named("a", "b", "c"));
        Save(2, Named("a", "b", "d"), "C--other");
        Save(3, Named("x", "a"));
        Save(4, Named("y"));
        Save(5, "");
        string Sharing(int id) => string.Join(' ', ChatFiles.Sharing(One(id), ChatFiles.Read(One(id), new Progress<double>(), default).LineIds, default).Select(c => c.Id[^1]).Order());
        Assert.Equal("2", Sharing(1));
        Assert.Equal("1", Sharing(2));
        Assert.Equal("1 2", Sharing(3));
        Assert.Equal("", Sharing(4));
    }

    [Fact]
    public void ARecordThatHoldsNothingOfItsOwnIsACopy()
    {
        Save(1, Named("a", "b<a", "c<b"));
        Save(2, Named("a", "b<a"));
        Save(3, Named("a", "b<a", "d<b"));
        // The same as 1, but older.
        File.SetLastWriteTimeUtc(Save(4, Named("a", "b<a", "c<b")), new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Save(5, Named("x"));
        Save(6, Named("b"));
        string Copies() => string.Join(' ', List().Chats.Where(c => c.CopyOf is not null).Select(c => c.Id[^1]).Order());
        var alike = List().Chats.Where(c => c.Id[^1] is '1' or '4').ToList();
        Assert.Equal("4", string.Join("", alike.Where(c => c.CopyOf is not null).Select(c => c.Id[^1])));
        Assert.Equal("2 4", Copies());
        Assert.Contains(One(2).CopyOf, new[] { Id(1), Id(3) });
        // It goes on by itself, so it is one no more.
        Save(2, Named("a", "b<a", "e<b"));
        Assert.Equal("4", Copies());
        // Half a line could be a message of its own.
        Save(4, Named("a", "b<a", "c<b") + "{\"type\":\"user\"");
        Assert.Equal("", Copies());
        Save(4, Named("a", "b<a", "c<b"));
        Assert.Equal("4", Copies());
        // A message without a name could be one the other doesn't have.
        Save(4, Named("a", "b<a", "c<b") + User("More", 1, Shop, ("uuid", null)));
        Assert.Equal("", Copies());
    }

    [Fact]
    public void APromptKnowsWhatItWasSentAfter()
    {
        var steps = Steps(Named("a", "b<a", "c<a") + Claude("Yes"));
        Assert.Equal(["", "a", "a", ""], steps.Select(s => s.After));
        // The picture stands before the text it was sent with.
        steps = Steps(User(new[] { Image(1, 2), Text("Like this") }, 1, Shop, ("uuid", "b"), ("parentUuid", "a")));
        Assert.Equal([(StepKind.Picture, ""), (StepKind.Prompt, "a")], steps.Select(s => (s.Kind, s.After)));
    }

    [Fact]
    public void TheSizeOfAChatIsWhatItsLastReplyWasSent()
    {
        string Reply(string id, object usage, string model = "claude-opus-5-6", bool aside = false) =>
            Json(new { type = "assistant", isSidechain = aside, uuid = Guid.NewGuid(), timestamp = "2030-05-14T10:00:00Z", message = new { id, role = "assistant", model, content = new[] { Text("Yes") }, usage } });
        ChatMemory? Memory(string text)
        {
            Save(1, text);
            return ChatFiles.Read(Only(), new Progress<double>(), default).Memory;
        }
        object Used(int input, int read, int written, int output) => new { input_tokens = input, cache_read_input_tokens = read, cache_creation_input_tokens = written, output_tokens = output };
        Assert.Null(Memory(User("Hello")));
        var first = User("Hello") + Reply("1", Used(1, 100, 20, 9));
        Assert.Equal((130, 1_000_000), (Memory(first)!.Tokens, Memory(first)!.Window));
        // Neither a helper's nor the app's own.
        Assert.Equal(130, Memory(first + Reply("2", Used(1, 1, 1, 1), aside: true) + Reply("3", Used(1, 1, 1, 1), "<synthetic>"))!.Tokens);
        // Asked twice for one reply, with advice in between.
        var several = new { input_tokens = 900, output_tokens = 90, iterations = new object[] { new { type = "message", input_tokens = 300, output_tokens = 5 }, new { type = "message", input_tokens = 400, output_tokens = 6 }, new { type = "advisor_message", input_tokens = 200, output_tokens = 7 } } };
        Assert.Equal(406, Memory(first + Reply("2", several))!.Tokens);
        Assert.Equal((null, 130, 1), (Memory(first + User("So far", more: ("isCompactSummary", true))) is var m ? (m!.Tokens, m.Before, m.Shortened) : default));
    }

    [Theory]
    [InlineData("claude-opus-5-6", 1_000_000L)]
    [InlineData("claude-haiku-5-5-20260901", 1_000_000L)]
    [InlineData("claude-haiku-4-5-20251001", 200_000L)]
    [InlineData("claude-opus-4-6", null)]
    [InlineData("claude-opus-9", null)]
    public void OnlyKnownModelsSayHowMuchFits(string model, long? window) => Assert.Equal(window, ClaudeChats.WindowOf(model));

    [Fact]
    public void TheTokensOfAHelperCountEachReplyOnce()
    {
        string Reply(string id, string model, int output) => Json(new { type = "assistant", isSidechain = true, timestamp = "2030-05-14T10:00:00Z", requestId = "r", message = new { id, model, usage = new { input_tokens = 10, output_tokens = output } } });
        var folder = Path.Combine(account.HomeDir!, "projects", "C--work-shop", Id(1), "subagents");
        Save(1, User("Hello"));
        Save(Path.Combine(folder, "agent-a.jsonl"), Reply("1", "small", 5) + Reply("1", "small", 40) + Reply("2", "large", 500));
        Save(Path.Combine(folder, "agent-b.jsonl"), User("Nothing"));
        var uses = new System.Collections.Concurrent.ConcurrentDictionary<string, HelperUse?>();
        var helpers = ChatFiles.Helpers(Only(), [], default).ToList();
        helpers.Add(helpers[0] with { Id = "gone", File = Path.Combine(folder, "agent-gone.jsonl") });
        ChatFiles.CountHelpers(helpers, (h, use) => uses[Path.GetFileName(h.File)] = use, default);
        Assert.Equal(new HelperUse("large", 560), uses["agent-a.jsonl"]);
        Assert.Equal((null, null, 3), (uses["agent-b.jsonl"], uses["agent-gone.jsonl"], uses.Count));
    }

    [Fact]
    public void TheNewestTitleOfTheBestKindIsShown()
    {
        string Custom(string t) => Json(new { type = "custom-title", customTitle = t });
        string Ai(string t) => Json(new { type = "ai-title", aiTitle = t });
        string Last(string t) => Json(new { type = "last-prompt", lastPrompt = t });
        var text = User("First prompt");
        string Title(string more) { text += more; Save(1, text); return Only().Title; }
        Assert.Equal("First prompt", Title(""));
        Assert.Equal("Last prompt", Title(Last("Last\n  prompt")));
        Assert.Equal("Last prompt", Title(Last("<task-notification>done</task-notification>")));
        Assert.Equal("New", Title(Ai("Old") + Ai("New")));
        Assert.Equal("Mine", Title(Custom("Other") + Custom("Mine") + Ai("Newer")));
        Save(Path.Combine(account.DataDir!, "claude-code-sessions", "a", "b", "local_1.json"), Json(new { cliSessionId = Id(1), title = "In the app", isArchived = true }));
        Assert.Equal("In the app", Title(""));
        Assert.True(Only().Archived);
    }

    [Fact]
    public void AnUnreadableListOfTheAppLeavesTheTitlesOfTheRecords()
    {
        Save(1, User("First prompt"));
        Save(Path.Combine(account.DataDir!, "claude-code-sessions", "a", "b", "local_1.json"), "{");
        Assert.Equal("First prompt", Only().Title);
    }

    [Fact]
    public void WhatTheAppAddedIsNoTitle()
    {
        Save(1, User("<system-reminder>be brief</system-reminder>") + User("Not typed", more: ("isMeta", true)) + User("From a task", more: ("origin", new { kind = "task-notification" }))
            + User("<command-name>/clear</command-name>\n<command-args></command-args>") + User("Typed") + User("Later"));
        Assert.Equal("Typed", Only().Title);
    }

    private const string Human = "<message trigger=\"true\" from=\"human\" trust=\"principal\" author-id=\"a > b\" id=\"m1\" sent-at=\"2026-01-01\" mention=\"true\">";
    private static string Wake(string inside) => $"<wake reason=\"mention\" current-time=\"2026-01-01\">\n<project id=\"p1\" type=\"project\">\n{inside}\n</project>\n<system-note>Be brief</system-note>\n</wake>";
    private const string GoesOn = "The usage limit that stopped your last turn has reset. Your transcript above shows what you already did. Continue from there.";

    [Theory]
    [InlineData(Human + "\nWhy is <b>it</b>\n wrong?</message>", "Why is <b>it</b> wrong?")]
    [InlineData("<message from=\"human\" id=\"m0\">Before</message>\n<thread ts=\"1\">" + Human + "Asked</message></thread>", "Asked")]
    [InlineData(Human + "One</message>\n" + Human + "Two</message>", "One Two")]
    [InlineData("<message trigger=\"true\" from=\"agent\" id=\"m2\">Not a person</message>", "Later")]
    [InlineData("<message trigger=\"false\" from=\"human\" id=\"m2\">Not now</message>", "Later")]
    [InlineData("<message trigger=\"true\" from=\"agent\" id=\" from=\">Not a person</message>", "Later")]
    [InlineData(Human + " </message>", "Later")]
    [InlineData("", "Later")]
    public void InAProjectOfTheAppTheTitleIsWhatThePersonWrote(string inside, string title)
    {
        Save(1, User(Wake(inside), more: ("origin", new { kind = "human" })) + User("Later"));
        Assert.Equal(title, Only().Title);
        // Other places that can have the same text.
        foreach (var other in new object[] { new { type = "last-prompt", lastPrompt = Wake(inside) }, new { type = "ai-title", aiTitle = Wake(inside) } })
        {
            Save(1, User("Later") + Json(other));
            Assert.Equal(title, Only().Title);
        }
        Save(1, User("Later"));
        Save(Path.Combine(account.DataDir!, "claude-code-sessions", "a", "b", "local_1.json"), Json(new { cliSessionId = Id(1), title = Wake(inside) }));
        Assert.Equal(title, Only().Title);
    }

    [Fact]
    public void ACutTextOfAProjectStillSaysWhatThePersonWrote()
    {
        string Last(string t) => Json(new { type = "last-prompt", lastPrompt = t });
        var whole = Wake(Human + "Why is the total wrong?</message>");
        Save(1, User("First") + Last(whole[..(whole.IndexOf("total") + 5)]));
        Assert.Equal("Why is the total", Only().Title);
        Save(1, User("First") + Last(whole[..whole.IndexOf(" sent-at")]));
        Assert.Equal("First", Only().Title);
    }

    [Fact]
    public void WhatTheAppSaysToGoOnIsNoTitle()
    {
        Save(1, User(GoesOn) + User("Typed") + Json(new { type = "last-prompt", lastPrompt = GoesOn }));
        Assert.Equal("Typed", Only().Title);
        Assert.Equal([(StepKind.Note, "Added by the app", GoesOn), (StepKind.Prompt, "", "Typed")], Steps(User(GoesOn) + User("Typed")).Select(s => (s.Kind, s.Name, s.Text)));
    }

    [Fact]
    public void WhatTheAppPutsAroundAMessageIsANoteAndNothingIsLost()
    {
        var steps = Steps(User(Wake(Human + "Asked</message>"), more: ("origin", new { kind = "human" })));
        Assert.Equal([(StepKind.Prompt, "", "Asked"), (StepKind.Note, "Added by the app", Wake(Human + "</message>"))], steps.Select(s => (s.Kind, s.Name, s.Text)));
        Assert.Equal((StepKind.Note, Wake("")), Assert.Single(Steps(User(Wake("")))) is var step ? (step.Kind, step.Text) : default);
    }

    [Fact]
    public void ACommandIsTheTitleWhenNothingElseIs()
    {
        Save(1, User("<command-message>review</command-message>\n<command-name>/review</command-name>\n<command-args>12</command-args>"));
        Assert.Equal("/review 12", Only().Title);
    }

    [Theory]
    [InlineData(200, 200)]
    [InlineData(201, 200)]
    [InlineData(100_000, 200)]
    public void ALongTitleIsCut(int length, int shown)
    {
        Save(1, User(new string('a', length)));
        Assert.Equal((shown, length > 200), (Only().Title.Length, Only().Title.EndsWith('…')));
    }

    [Fact]
    public void ATitleIsNotCutWithinACharacter() => Assert.Equal(new string('a', 198) + "…", ClaudeChats.OneLine(new string('a', 198) + "😀 and more"));

    [Fact]
    public void ABigChatIsKnownByItsEnds()
    {
        Save(1, User("First prompt") + Filler(3 << 20) + Claude(new[] { Text("Done.") }, 9) + Json(new { type = "ai-title", aiTitle = "Named" }) + Filler(100_000));
        var chat = Only();
        Assert.Equal(("Named", Shop, 0, 9), (chat.Title, chat.Folder, chat.Started!.Value.Minute, chat.Last.Minute));
    }

    [Fact]
    public void MoreIsReadWhenSomethingIsMissing()
    {
        Save(1, Filler(600_000) + User("First prompt") + Filler(3 << 20) + User("Last one", 9) + Filler(600_000));
        var chat = Only();
        Assert.Equal(("First prompt", Shop, 0, 9), (chat.Title, chat.Folder, chat.Started!.Value.Minute, chat.Last.Minute));
    }

    [Fact]
    public void WithoutAMessageNearTheEndsAllOfItIsRead()
    {
        var file = Save(1, Filler(1_300_000) + User("Too far in", 7) + Filler(1_300_000) + Json(new { type = "ai-title", aiTitle = "Named" }));
        File.SetLastWriteTimeUtc(file, new(2031, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(("Named", Shop, 2030, 7), (Only().Title, Only().Folder, Only().Last.Year, Only().Last.Minute));
    }

    [Fact]
    public void TheLastMessageIsNotTakenFromTheBeginning()
    {
        Save(1, User("First prompt") + Filler(3 << 20) + User("Last one", 9) + Filler(600_000));
        Assert.Equal((0, 9), (Only().Started!.Value.Minute, Only().Last.Minute));
        // Too far from the end to be found, so only the time of the file is left.
        File.SetLastWriteTimeUtc(Save(1, User("First prompt") + User("Last one", 9) + Filler(3 << 20)), new(2031, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal((2030, 2031), (Only().Started!.Value.Year, Only().Last.Year));
    }

    [Fact]
    public void AFileWithoutAMessageIsNoChat()
    {
        // Hooks at the start write the folder before anything is said.
        var hook = Line("attachment", 0, Shop);
        hook["attachment"] = new { type = "hook_success" };
        Save(1, Json(hook));
        Save(2, Json(new { type = "ai-title", aiTitle = "Named" }));
        Save(3, Json(new { type = "user", message = new { content = "Without a time" } }));
        var list = List();
        Assert.Equal((Id(3), 0), (Assert.Single(list.Chats).Id, list.Unreadable));
    }

    /// Such as one with a picture. It is also more than the list reads of a file at first.
    [Fact]
    public void AMessageBiggerThanWhatIsReadOfEachEndIsStillAChat()
    {
        var picture = new object[] { Image(new byte[1_800_000]), Text("What is this?") };
        Save(1, User(picture));
        Save(2, Filler(1_100_000) + User(picture, 5) + Claude(new[] { Text("A cat") }, 6) + Filler(1_100_000));
        var chats = List().Chats;
        Assert.Equal([(Id(2), "What is this?", Shop), (Id(1), "What is this?", Shop)], chats.Select(c => (c.Id, c.Title, c.Folder)));
        Assert.Equal(chats[1].Last.AddMinutes(6), chats[0].Last);
    }

    [Theory]
    [InlineData("C--work-shop", Shop)]
    [InlineData("C--work-shop--claude-worktrees-one-two", @"C:\work\shop\.claude\worktrees\one two")]
    [InlineData("D--moved", @"D:\moved")]
    [InlineData("other", @"D:\moved")]
    public void TheFolderIsTheOneTheChatIsKeptUnder(string directory, string folder)
    {
        Save(1, User("Hello", cwd: @"C:\elsewhere") + Claude(new[] { Text("Hi") }, cwd: Shop) + User("Go on", cwd: @"C:\work\shop\.claude\worktrees\one two")
            + Json(new { type = "relocated", relocatedCwd = @"D:\before" }) + Json(new { type = "relocated", relocatedCwd = @"D:\moved" }), directory);
        Assert.Equal(folder, Only().Folder);
    }

    [Fact]
    public void WithoutAMatchTheFolderIsTheFirst()
    {
        Save(1, User("Hello", cwd: @"C:\elsewhere") + User("Hello", cwd: @"C:\later"), "other");
        Assert.Equal(@"C:\elsewhere", Only().Folder);
    }

    [Fact]
    public void ALongFolderIsKnownByItsBeginning()
    {
        var folder = @"C:\" + new string('a', 250);
        Assert.True(ClaudeChats.IsKeptIn(folder, "C--" + new string('a', 197) + "-1x2y3z"));
        Assert.False(ClaudeChats.IsKeptIn(folder, "C--" + new string('a', 196)));
    }

    [Fact]
    public void ABadFileIsCountedAndTheOthersStay()
    {
        Save(1, User("Hello"));
        Save(2, "no record\n");
        Save(3, "");
        Save(4, User("Half")[..40]);
        using var locked = new FileStream(Save(5, User("Locked")), FileMode.Open, FileAccess.Read, FileShare.None);
        var list = List();
        Assert.Equal((Id(1), 2), (Assert.Single(list.Chats).Id, list.Unreadable));
    }

    [Fact]
    public void AFileTheAppIsWritingIsReadUpToItsLastFinishedLine()
    {
        using var open = new FileStream(Save(1, User("Hello") + "not json\n" + Claude(new[] { Text("Half") }, 5)[..^9]), FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        var chat = Only();
        Assert.Equal(0, chat.Last.Minute);
        Assert.Equal("Hello", Assert.Single(ChatFiles.Read(chat, new Progress<double>(), default).Steps).Text);
    }

    [Fact]
    public void ManyChatsComeNewestFirstAndOneIdOnce()
    {
        for (var i = 0; i < 40; i++) Save(i, User("Chat " + i, i));
        Save(3, User("The copy", 59), "copied");
        var chats = List().Chats;
        Assert.Equal((40, "The copy", "Chat 39"), (chats.Count, chats[0].Title, chats[1].Title));
        Assert.Equal(chats.OrderByDescending(c => c.Last), chats);
    }

    [Fact]
    public void AStoppedListThrows()
    {
        Save(1, User("Hello"));
        Assert.ThrowsAny<OperationCanceledException>(() => ChatFiles.List(account, new(true)));
    }

    [Fact]
    public void ChatsOfTheAppsOwnAgentsCanOnlyBeRead()
    {
        var place = Path.Combine(account.DataDir!, "local-agent-mode-sessions", "a", "b");
        var file = Save(Path.Combine(place, "local_1", ".claude", "projects", "C--work-shop", Id(1) + ".jsonl"), User("Hello"));
        Save(Path.Combine(place, "local_1", "audit.jsonl"), User("Hello"));
        Save(Path.Combine(place, "local_1.json"), Json(new { cliSessionId = Id(1), title = "Tidy up", isArchived = false }));
        var chat = Only();
        Assert.Equal((file, "Tidy up", ClaudeChats.OnlyInTheApp), (chat.File, chat.Title, chat.OnlyRead));
    }

    [Fact]
    public void AReplyGivesItsPartsInOrder()
    {
        var steps = Steps(User("Fix it") + Claude(new object[]
        {
            new { type = "thinking", thinking = "", signature = "s" }, new { type = "thinking", thinking = "Hm", signature = "s" }, Text("I will."),
            new { type = "tool_use", id = "t1", name = "Bash", input = new { description = "Run the tests", command = "npm test", timeout = 5 } }, new { type = "unknown", text = "?" },
        }) + User(new object[] { new { type = "tool_result", tool_use_id = "t1", is_error = true, content = "2 failed" } }));
        Assert.Equal([(StepKind.Prompt, "", "Fix it"), (StepKind.Thinking, "", "Hm"), (StepKind.Reply, "", "I will."),
            (StepKind.Command, "Bash", "npm test\ndescription: Run the tests\ntimeout: 5"), (StepKind.Result, "", "2 failed")], steps.Select(s => (s.Kind, s.Name, s.Text)));
        Assert.Equal(("t1", "t1", true, false), (steps[3].Call, steps[4].Call, steps[4].Failed, steps[3].Failed));
        Assert.Equal([0, 1, 1, 1, 0], steps.Select(s => s.At!.Value.Minute));
        Assert.Equal([0, 0, 1, 2, 0], steps.Select(s => s.Place.Part));
    }

    [Fact]
    public void ChangesShowTheOldAndTheNewLines()
    {
        object Tool(string name, object input) => new { type = "tool_use", id = name, name, input };
        var steps = Steps(Claude(new[]
        {
            Tool("Edit", new { file_path = "a.ts", old_string = "one\ntwo\n", new_string = "three\n", replace_all = false }), Tool("Write", new { file_path = "b.ts", content = "all" }),
            Tool("NotebookEdit", new { notebook_path = "c.ipynb", new_source = "cell" }),
            Tool("MultiEdit", new { file_path = "d.ts", edits = new[] { new { old_string = "1", new_string = "2" }, new { old_string = "3", new_string = "" } } }),
        }));
        Assert.All(steps, s => Assert.Equal(StepKind.Change, s.Kind));
        Assert.Equal([("a.ts", "- one\n- two\n+ three"), ("b.ts", "+ all"), ("c.ipynb", "+ cell"), ("d.ts", "- 1\n+ 2\n- 3")], steps.Select(s => (s.Name, s.Text)));
        // Nobody knows yet whether they were allowed.
        Assert.Empty(MadeFilesTests.Of(steps));
        object Answer(string call, bool isError) => new { type = "tool_result", tool_use_id = call, is_error = isError, content = "x" };
        var more = steps.Concat(Steps(User(new[] { Answer("Edit", false), Answer("Write", true), Answer("NotebookEdit", false) })));
        Assert.Equal([@"C:\work\shop\c.ipynb", @"C:\work\shop\a.ts"], MadeFilesTests.Of(more));
    }

    public static TheoryData<string, StepKind, string> Texts => new()
    {
        { "Hello", StepKind.Prompt, "Hello" },
        { "<div> is not closed", StepKind.Prompt, "<div> is not closed" },
        { "<pasted_content id=\"1\">log</pasted_content> Why?", StepKind.Prompt, "<pasted_content id=\"1\">log</pasted_content> Why?" },
        { "<command-names> are what?", StepKind.Prompt, "<command-names> are what?" },
        { "\n<system-reminder>x</system-reminder>", StepKind.Note, "\n<system-reminder>x</system-reminder>" },
        { "<ci-monitor-event kind=\"a\">x</ci-monitor-event>", StepKind.Note, "<ci-monitor-event kind=\"a\">x</ci-monitor-event>" },
        { "<bash-input>dir</bash-input>", StepKind.Note, "<bash-input>dir</bash-input>" },
        { "[Request interrupted by user]", StepKind.Note, "[Request interrupted by user]" },
        { "<command-name>/clear</command-name>\n <command-message>clear</command-message>\n <command-args></command-args>", StepKind.Note, "/clear" },
        { "<command-message>x</command-message>", StepKind.Note, "<command-message>x</command-message>" },
    };

    [Theory]
    [MemberData(nameof(Texts))]
    public void OnlyWhatWasTypedIsAPrompt(string text, StepKind kind, string shown)
    {
        foreach (var origin in new object?[] { null, new { kind = "human" } })
        {
            var step = Assert.Single(Steps(User(text, more: ("origin", origin))));
            Assert.Equal((kind, shown), (step.Kind, step.Text));
        }
        Assert.Equal(StepKind.Note, Assert.Single(Steps(User(text, more: ("origin", new { kind = "peer" })))).Kind);
        Assert.Equal(StepKind.Note, Assert.Single(Steps(User(text, more: ("isMeta", true)))).Kind);
    }

    [Fact]
    public void OfWhatWasSentMeanwhileOnlyThePersonsIsAPrompt()
    {
        var human = new { kind = "human" };
        var steps = Steps(Queued("Wait", human) + Queued(new[] { Text("Look"), Image(1, 2) }, human) + Queued("Done", new { kind = "task-notification" })
            + Queued("Hi", new { kind = "peer" }, true) + Queued("Hidden", human, true) + Queued("Who?", null));
        Assert.Equal([(StepKind.Prompt, "Wait"), (StepKind.Prompt, "Look"), (StepKind.Picture, ""), (StepKind.Note, "Done"), (StepKind.Note, "Hi"), (StepKind.Note, "Hidden"), (StepKind.Note, "Who?")],
            steps.Select(s => (s.Kind, s.Text)));
        Assert.Equal(["Background task", "Message from another agent"], steps.Skip(3).Take(2).Select(s => s.Name));
    }

    [Fact]
    public void ASummaryAndWordsOfTheAppAreNotes()
    {
        var byApp = Line("assistant", 3, Shop);
        byApp["message"] = new { model = "<synthetic>", content = new[] { Text("The limit is reached") } };
        var steps = Steps(User("So far...", more: ("isCompactSummary", true)) + Json(byApp));
        Assert.Equal([(StepKind.Note, "Shortened here", "So far..."), (StepKind.Note, "Added by the app", "The limit is reached")], steps.Select(s => (s.Kind, s.Name, s.Text)));
    }

    [Fact]
    public void ARepeatedLineAndThoseOfHelpersAreLeftOut()
    {
        var line = User("Once");
        Assert.Equal("Once", Assert.Single(Steps(line + line + User("Helper", more: ("isSidechain", true)))).Text);
    }

    [Fact]
    public void ResultsOfAllShapesAreRead()
    {
        object Result(object? content) => new { type = "tool_result", tool_use_id = "t", content };
        var steps = Steps(User(new[] { Result(new[] { Text("one"), Image(1), Text("two") }), Result(new[] { new { type = "tool_reference", tool_name = "Search" } }), Result(null) })
            + Claude(new object[] { new { type = "advisor_tool_result", tool_use_id = "a", content = new { type = "advisor_tool_result_error", error_code = "busy" } } }));
        Assert.Equal([(StepKind.Result, "one\ntwo", false), (StepKind.Picture, "", false), (StepKind.Result, "Search", false), (StepKind.Result, "", false), (StepKind.Result, "busy", true)],
            steps.Select(s => (s.Kind, s.Text, s.Failed)));
    }

    [Fact]
    public void EveryStepIsFoundAgainByItsPlace()
    {
        var longer = new string('ü', 5000);
        Save(1, User(new[] { Text("Look"), Image(1, 2, 3), Text(longer) }) + Json(new { type = "mode" }) + "\n"
            + User(new object[] { new { type = "tool_result", tool_use_id = "t", content = new[] { Image(4), Text(longer + "end"), Image(5, 6) } } }) + Claude("As a text"));
        var chat = Only();
        var steps = ChatFiles.Read(chat, new Progress<double>(), default).Steps;
        var whole = new List<ChatStep>();
        ChatFiles.EachStep(chat, null, s => { whole.Add(s); return true; }, null, default);
        Assert.Equal(whole.Select(s => s.Text), steps.Select(s => ChatFiles.Step(chat, s.Place)));
        Assert.All(steps, s => Assert.Equal(s.Place, ChatLink.To(chat with { Id = Guid.Empty.ToString() }, s.Place)!.PlaceIn(chat)));
        Assert.Equal([longer, longer + "end"], steps.Where(s => s.IsCut).Select(s => ChatFiles.Step(chat, s.Place)));
        Assert.Equal([[1, 2, 3], [4], [5, 6]], steps.Where(s => s.Kind == StepKind.Picture).Select(s => ChatFiles.Picture(chat, s.Place)!));
        Assert.Null(ChatFiles.Picture(chat, steps[0].Place));
        // All of them on one way through the record, and no further than asked.
        var pictures = new List<byte[]?>();
        ChatFiles.EachWhole(chat, (s, picture) => { pictures.Add(picture); return pictures.Count < steps.Count - 1; }, new Progress<double>(), default);
        Assert.Equal(steps.SkipLast(1).Select(s => s.Kind == StepKind.Picture ? ChatFiles.Picture(chat, s.Place) : null), pictures);
    }

    [Theory]
    [InlineData("""{"type":"data-flow-records","x":{"role":"user"}}""", false)]
    [InlineData("""{"type":"api-request-blob","type2":"assistant"}""", false)]
    [InlineData("""{"type":"attachment","attachment":{"type":"date"}}""", false)]
    [InlineData("""{"parentUuid":null,"type":"system"}""", false)]
    [InlineData("""{"type":"attachment","attachment":{"type":"queued_command"}}""", true)]
    [InlineData("""{"type":"user"}""", true)]
    [InlineData("""{ "type": "user" }""", true)]
    [InlineData("""{"message":{"content":"long"},"type":"assistant"}""", true)]
    public void BookkeepingIsNotParsed(string line, bool may) => Assert.Equal(may, ChatReader.For(Provider.Claude).MayHoldSteps(Encoding.UTF8.GetBytes(line)));

    [Fact]
    public void OddRecordsGiveNothingAndDoNotStopTheRest()
    {
        var half = """{"type":"user","timestamp":5,"message":{"content":"half \ud83d"}}""" + "\n";
        var steps = Steps("[]\n\"user\"\n{\"type\":\"user\"}\n{\"type\":\"user\",\"message\":\"x\"}\n{\"type\":\"assistant\",\"message\":{\"content\":[1,null,{\"type\":\"tool_use\"}]}}\n" + half + User("Hello"));
        Assert.Equal([StepKind.Command, StepKind.Prompt, StepKind.Prompt], steps.Select(s => s.Kind));
        Assert.StartsWith("half", steps[1].Text);
    }

    [Fact]
    public void ANameWithHalfACharacterDoesNotStopTheRest()
    {
        var odd = """{"type":"assistant","message":{"content":[{"type":"tool_use","name":"X","input":{"\ud83d":"x"}}]}}""" + "\n";
        Assert.Equal("Hello", Steps(User("Hello") + odd + User("Go on"))[0].Text);
        Assert.Equal("Go on", Steps(User("Hello") + odd + User("Go on"))[^1].Text);
    }

    [Fact]
    public void NothingIsWritten()
    {
        Save(1, User("Hello") + Claude(new[] { Text("Hi") }));
        Save(2, "no record\n");
        // Asked of each by itself, because Windows is late with the times in a list.
        List<(string, long, DateTime)> Now() => Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
            .Select(f => (f, File.Exists(f) ? new FileInfo(f).Length : 0, File.GetLastWriteTimeUtc(f))).ToList();
        var before = Now();
        ChatFiles.Read(Only(), new Progress<double>(), default);
        Assert.Equal(before, Now());
    }
}
