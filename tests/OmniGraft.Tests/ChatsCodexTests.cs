using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

[Collection("Language")]
public sealed class ChatsCodexTests : IDisposable
{
    private const string Shop = @"C:\work\shop";
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-codex-chats-" + Guid.NewGuid().ToString("N"));
    private readonly Account account;

    public ChatsCodexTests()
    {
        account = new() { Provider = Provider.ChatGpt, Name = "work", DataDir = Path.Combine(root, "data"), HomeDir = Path.Combine(root, "home") };
        Directory.CreateDirectory(account.HomeDir);
    }
    public void Dispose() => Directory.Delete(root, true);

    private static string Id(int number) => $"00000000-0000-7000-8000-{number:000000000000}";
    private static string Json(object value) => JsonSerializer.Serialize(value) + "\n";
    private static readonly DateTimeOffset Noon = new(2030, 5, 14, 12, 0, 0, default);

    // Lines are counted from the first one of the chat, as Codex does.
    private int ordinal;
    private string Line(string type, object payload) => Json(new { timestamp = Noon.AddMinutes(ordinal), ordinal = ordinal++, type, payload });
    private string Event(string type, params (string Name, object? Value)[] more) => Line("event_msg", With(type, more));
    private string Item(string type, params (string Name, object? Value)[] more) => Event("item_completed", ("thread_id", "t"), ("item", With(type, [("id", "call-1"), .. more])));
    private string Sent(string type, params (string Name, object? Value)[] more) => Line("response_item", With(type, more));
    private static Dictionary<string, object?> With(string type, (string Name, object? Value)[] more)
    {
        var all = new Dictionary<string, object?> { ["type"] = type };
        foreach (var (name, value) in more) all[name] = value;
        return all;
    }

    private string Meta(int id, params (string Name, object? Value)[] more)
    {
        var meta = new Dictionary<string, object?> { ["id"] = Id(id), ["timestamp"] = Noon, ["cwd"] = Shop, ["source"] = "vscode", ["history_mode"] = "paginated", ["git"] = new { branch = "main" } };
        foreach (var (name, value) in more) meta[name] = value;
        return Line("session_meta", meta);
    }
    private string User(string text) => Item("UserMessage", ("content", new[] { new { type = "text", text } }));
    private string Reply(string text) => Item("AgentMessage", ("content", new[] { new { type = "Text", text } }), ("phase", "final_answer"));
    private static (string, object?) Base(int id, long end, long offset) => ("history_base", new { thread_id = Id(id), end_ordinal_exclusive = end, end_byte_offset = offset });

    private KeptChats Kept => new(Path.Combine(root, "own"), Files.DeleteTree);
    private IReadOnlyList<Chat> Merged() => Kept.Merge(account, ChatFiles.List(account, default), default).Chats;
    private static string[] Texts(Chat chat) => ChatFiles.Read(chat, new Progress<double>(), default).Steps.Select(s => s.Text).ToArray();

    [Fact]
    public void ANewCopyLeavesNothingOfTheOldOne()
    {
        var file = Save(1, Meta(1) + User("One"));
        Kept.Keep(Assert.Single(Merged()), default);
        // It went on and was archived.
        var text = File.ReadAllText(file) + User("Two");
        File.Delete(file);
        file = Save(Name(1), text, "archived_sessions");
        Assert.False(Assert.Single(Merged()).HasCopy);
        Kept.Keep(Assert.Single(Merged()), default);
        Assert.True(Assert.Single(Merged()).HasCopy);
        File.Delete(file);
        var copy = Assert.Single(Merged());
        Assert.True(copy.IsKeptCopy);
        Assert.Equal(["One", "Two"], Texts(copy));
        Kept.Forget(copy);
        Assert.Empty(Merged());
    }

    [Fact]
    public void CopiesNeverDependOnEachOther()
    {
        var before = Meta(1) + User("One");
        Save(1, before);
        Save(2, Meta(2, Base(1, 2, Encoding.UTF8.GetByteCount(before))) + User("Two"), minute: 1);
        var both = Merged();
        Assert.Equal(2, both.Count);
        foreach (var chat in both) Kept.Keep(chat, default);
        Directory.Delete(Path.Combine(account.HomeDir!, "sessions"), true);
        Assert.Equal(2, Merged().Count);
        Kept.Forget(Merged().Single(c => c.Id == Id(1)));
        // The part the other one begins with is still there, and is no conversation of its own.
        Assert.Equal(["One", "Two"], Texts(Assert.Single(Merged())));
    }

    [Fact]
    public void HelpersAreKeptWithTheirChat()
    {
        var text = Meta(1) + User("One") + Item("SubAgentActivity", ("kind", "started"), ("agent_path", "/root/tests"), ("agent_thread_id", Id(7)));
        Save(1, text);
        ordinal = 0;
        Save(7, Meta(7, ("thread_source", "subagent"), ("agent_path", "/root/tests")) + Reply("Done"), minute: 1);
        var chat = Merged().Single(c => c.Id == Id(1));
        IReadOnlyList<Chat> Helpers(Chat of) => ChatFiles.Helpers(of, ChatFiles.Read(of, new Progress<double>(), default).Steps.Select(s => s.Call).ToHashSet(), default);
        Assert.Single(Helpers(chat));
        Kept.Keep(chat, default);
        Directory.Delete(Path.Combine(account.HomeDir!, "sessions"), true);
        Assert.Equal(["Done"], Texts(Assert.Single(Helpers(Merged().Single(c => c.Id == Id(1))))));
    }

    private static string Name(int id, string more = "", int minute = 0) => $"rollout-2030-05-14T12-{minute:00}-00-{Id(id)}{more}.jsonl";
    private string Save(int id, string text, string more = "", int minute = 0) => Save(Name(id, more, minute), text);
    private string Save(string name, string text, string folder = @"sessions\2030\05\14")
    {
        var path = Path.Combine(account.HomeDir!, folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!name.EndsWith(".zst")) File.WriteAllText(path, text);
        else
        {
            using var file = File.Create(path);
            using var packed = new ZstdSharp.CompressionStream(file);
            packed.Write(Encoding.UTF8.GetBytes(text));
        }
        return path;
    }

    /// Makes a database as Codex has it. Only the tests can write one.
    private void Database(params string[] sql)
    {
        Assert.Equal(0, sqlite3_open_v2(Encoding.UTF8.GetBytes(Path.Combine(account.HomeDir!, "state_5.sqlite") + '\0'), out var connection, 6, 0));
        foreach (var one in sql) Assert.Equal(0, sqlite3_exec(connection, Encoding.UTF8.GetBytes(one + '\0'), 0, 0, 0));
        Assert.Equal(0, sqlite3_close_v2(connection));
    }
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_open_v2(byte[] file, out nint connection, int flags, nint system);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_exec(nint connection, byte[] sql, nint use, nint data, nint error);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_close_v2(nint connection);

    private const string Table = "CREATE TABLE threads (id TEXT, rollout_path TEXT, created_at INTEGER, updated_at INTEGER, created_at_ms INTEGER, updated_at_ms INTEGER, "
        + "name TEXT, title TEXT, preview TEXT, cwd TEXT, git_branch TEXT, archived INTEGER, thread_source TEXT, source TEXT)";

    private static string Row(int id, string? name = null, string title = "", string preview = "", string? file = null, DateTimeOffset? updated = null, int archived = 0, string by = "user")
    {
        static string Text(string? text) => text is null ? "NULL" : $"'{text.Replace("'", "''")}'";
        var at = (updated ?? Noon.AddHours(1)).ToUnixTimeMilliseconds();
        return $@"INSERT INTO threads VALUES ('{Id(id)}', '\\?\C:\elsewhere\{file ?? Name(id)}', {Noon.ToUnixTimeSeconds()}, {at / 1000}, {Noon.ToUnixTimeMilliseconds()}, {at}, "
            + $@"{Text(name)}, {Text(title)}, {Text(preview)}, '\\?\{Shop}', 'main', {archived}, '{by}', 'vscode')";
    }

    private void Imported(int id, string source, DateTimeOffset at) => File.WriteAllText(Path.Combine(account.HomeDir!, "external_agent_session_imports.json"),
        Json(new { records = new[] { new { source_path = source, imported_thread_id = Id(id), imported_at = at.ToUnixTimeSeconds() } } }));

    private ChatList List() => ChatFiles.List(account, default);
    private Chat Only() => Assert.Single(List().Chats);
    private static ChatText Read(Chat chat) => ChatFiles.Read(chat, new Progress<double>(), default);
    private static List<string> Texts(ChatText text) => text.Steps.Select(s => s.Text).ToList();
    private IReadOnlyList<ChatStep> Steps(params string[] lines)
    {
        Save(1, Meta(1) + string.Concat(lines));
        return Read(Only()).Steps;
    }
    private static (StepKind, string, string) Seen(ChatStep step) => (step.Kind, step.Name, step.Text);

    [Fact]
    public void AChatIsListedWithWhatTheDatabaseSays()
    {
        var file = Save(1, Meta(1) + User("Why?"));
        Database(Table, Row(1, "Wrong total", "Why is the total wrong?"));
        var chat = Only();
        Assert.Equal((Id(1), file, "Wrong total", Shop, "main"), (chat.Id, chat.File, chat.Title, chat.Folder, chat.Branch));
        Assert.Equal((Noon, Noon.AddHours(1), new FileInfo(file).Length, false, null), (chat.Started, chat.Last, chat.Size, chat.Archived, chat.OnlyRead));
    }

    [Fact]
    public void WithoutADatabaseTheFileHasToDo()
    {
        var file = Save(1, Meta(1) + User("<task-notification>done</task-notification>") + User("Why is\n the total wrong?"));
        File.SetLastWriteTimeUtc(file, Noon.AddDays(1).UtcDateTime);
        var chat = Only();
        Assert.Equal((Id(1), "Why is the total wrong?", Shop, "main"), (chat.Id, chat.Title, chat.Folder, chat.Branch));
        Assert.Equal((Noon, Noon.AddDays(1), false), (chat.Started, chat.Last, chat.Archived));
    }

    [Fact]
    public void ABrokenOrOlderDatabaseIsNoHindrance()
    {
        Save(1, Meta(1) + User("Why?"));
        var file = Path.Combine(account.HomeDir!, "state_5.sqlite");
        File.WriteAllText(file, new string('x', 5000));
        Assert.Equal("Why?", Only().Title);
        File.Delete(file);
        Database("CREATE TABLE other (id TEXT)");
        Assert.Equal("Why?", Only().Title);
        Database("CREATE TABLE threads (id TEXT, rollout_path TEXT, updated_at INTEGER, title TEXT)", $"INSERT INTO threads VALUES ('{Id(1)}', '{Name(1)}', {Noon.AddHours(2).ToUnixTimeSeconds()}, 'Saved')");
        Assert.Equal(("Saved", Noon.AddHours(2), ""), (Only().Title, Only().Last, Only().Folder));
    }

    [Theory]
    [InlineData("Name", "Title", "Preview", "Name")]
    [InlineData(null, "Title", "Preview", "Title")]
    [InlineData("", " ", "Preview", "Preview")]
    [InlineData(null, "<task-notification>x", "<system-reminder>x", "First prompt")]
    [InlineData(null, "", "", "First prompt")]
    public void TheTitleIsTheFirstThatSaysSomething(string? name, string title, string preview, string expected)
    {
        Save(1, Meta(1) + User("First prompt"));
        Database(Table, Row(1, name, title, preview));
        Assert.Equal(expected, Only().Title);
    }

    [Fact]
    public void ALongTitleIsCutToOneLine()
    {
        Save(1, Meta(1));
        Database(Table, Row(1, title: "a\r\n\tb " + new string('x', 30_000)));
        Assert.Equal("a b " + new string('x', 195) + "…", Only().Title);
    }

    [Fact]
    public void ANameIsAlsoFoundWithoutTheDatabase()
    {
        Save(1, Meta(1) + User("Why?"));
        File.WriteAllText(Path.Combine(account.HomeDir!, "session_index.jsonl"),
            Json(new { id = Id(1), thread_name = "Old" }) + "broken\n" + Json(new { id = Id(1), thread_name = "New" }));
        Assert.Equal("New", Only().Title);
    }

    [Fact]
    public void AChatWithOnlyACommandIsNamedAfterIt()
    {
        Save(1, Meta(1) + User("<command-message>review</command-message>\n<command-name>/review</command-name>\n<command-args>12</command-args>"));
        Assert.Equal("/review 12", Only().Title);
        Assert.Equal((StepKind.Note, "Command", "/review 12"), Seen(Assert.Single(Read(Only()).Steps)));
    }

    [Fact]
    public void AgentsThatHelpAnotherChatAreNotListed()
    {
        Save(1, Meta(1, ("thread_source", "subagent")));
        Save(2, Meta(2, ("source", new { subagent = new { thread_spawn = new { depth = 1 } } })));
        Save(3, Meta(3));
        Assert.Equal(Id(3), Only().Id);
        Database(Table, Row(3, by: "subagent"));
        Assert.Equal((0, 0), (List().Chats.Count, List().Unreadable));
    }

    [Fact]
    public void AFileThatCannotBeReadIsCountedAndTheRestIsListed()
    {
        Save(1, Meta(1) + User("Why?"));
        Save(2, "nothing of Codex\n");
        // Only being made.
        Save(3, "");
        Save(4, "{\"timestamp\":");
        var packed = Save(Name(5) + ".zst", "");
        File.WriteAllText(packed, "not packed at all");
        var list = List();
        Assert.Equal(Id(1), Assert.Single(list.Chats).Id);
        Assert.Equal(2, list.Unreadable);
    }

    [Fact]
    public void ARowWithoutAFileIsNoChat()
    {
        Save(1, Meta(1));
        Database(Table, Row(1, "Here"), Row(2, "Gone"));
        Assert.Equal("Here", Only().Title);
    }

    [Fact]
    public void AnUnchangedCopyOfAClaudeChatIsLeftOutWhileTheOriginalIsThere()
    {
        var original = Path.Combine(root, "original.jsonl");
        File.WriteAllText(original, "");
        var file = Save(1, Meta(1) + User("Why?"));
        Imported(1, original, Noon);

        Database(Table, Row(1, "Copy", updated: Noon.AddMinutes(10)));
        Assert.Equal((0, 1), (List().Chats.Count, List().Copies));
        // Gone on with in Codex.
        Database("DELETE FROM threads", Row(1, "Copy", updated: Noon.AddMinutes(11)));
        Assert.Equal((1, 0), (List().Chats.Count, List().Copies));
        // Without the database, the time of the file tells.
        File.Delete(Path.Combine(account.HomeDir!, "state_5.sqlite"));
        File.SetLastWriteTimeUtc(file, Noon.AddMinutes(1).UtcDateTime);
        Assert.Equal((0, 1), (List().Chats.Count, List().Copies));
        File.Delete(original);
        Assert.Equal((1, 0), (List().Chats.Count, List().Copies));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PackedAndArchivedChatsAreReadToo(bool database)
    {
        var file = Save(Name(1) + ".zst", Meta(1) + User("Why?") + Reply("Because."), "archived_sessions");
        if (database) Database(Table, Row(1, title: "Why?", archived: 1));
        var chat = Only();
        Assert.Equal((file, true, "Why?", new FileInfo(file).Length), (chat.File, chat.Archived, chat.Title, chat.Size));
        var text = Read(chat);
        Assert.Equal(["Why?", "Because."], Texts(text));
        Assert.False(text.StartsMidway);
        // A place counts in the unpacked text.
        Assert.Equal("Because.", ChatFiles.Step(chat, text.Steps[1].Place));
    }

    [Fact]
    public void AForkBeginsWithTheChatItCameFrom()
    {
        var before = Meta(1) + User("First");
        var end = ordinal;
        Save(Name(1) + ".zst", before + Reply("Not in the fork"));
        ordinal = end;
        Save(2, Meta(2, ("forked_from_id", Id(1)), Base(1, end, before.Length)) + User("Second"), minute: 1);

        var fork = List().Chats.Single(c => c.Id == Id(2));
        var text = Read(fork);
        Assert.Equal(["First", "Second"], Texts(text));
        Assert.False(text.StartsMidway);
        Assert.Equal(["First", "Second"], text.Steps.Select(s => ChatFiles.Step(fork, s.Place)));
        Assert.Equal(["First", "Not in the fork"], Texts(Read(List().Chats.Single(c => c.Id == Id(1)))));

        File.Delete(Directory.GetFiles(account.HomeDir!, "*.zst", SearchOption.AllDirectories).Single());
        text = Read(Only());
        Assert.Equal(["Second"], Texts(text));
        Assert.True(text.StartsMidway);
    }

    [Fact]
    public void WhatWasTakenBackIsNamedInTheRecord()
    {
        Save(1, Meta(1) + User("One") + User("Two") + Event("thread_rolled_back", ("num_turns", 1)) + Event("thread_rolled_back", ("num_turns", null)) + User("Three"));
        var steps = ChatFiles.Read(Assert.Single(ChatFiles.List(account, default).Chats), new Progress<double>(), default).Steps;
        Assert.Equal([0, 0, 1, 0], steps.Select(s => s.TakesBack));
    }

    [Fact]
    public void OtherRecordsAndBranchesOfAChatAreNamed()
    {
        TakenBack();
        var chat = Assert.Single(ChatFiles.List(account, default).Chats);
        var others = ChatFiles.Sharing(chat, new HashSet<string>(), default);
        Assert.Equal(Directory.GetFiles(account.HomeDir!, "rollout-*", SearchOption.AllDirectories).Length - 1, others.Count);
        Assert.All(others, o => { Assert.Equal(chat.Id, o.Id); Assert.NotEqual(chat.Key, o.Key); Assert.NotNull(o.OnlyRead); Assert.StartsWith("Before it was taken back: ", o.Title); });
        Assert.All(others, o => Assert.NotEmpty(ChatFiles.Read(o, new Progress<double>(), default).Steps));
        // And from there, the newest is named too.
        Assert.Contains(ChatFiles.Sharing(others[0], new HashSet<string>(), default), o => o.File == chat.File && o.Title.StartsWith("After"));

        ordinal = 0;
        Save(8, Meta(8) + User("Base"));
        Save(9, Meta(9, Base(8, 2, 0)) + User("Branch"));
        var list = ChatFiles.List(account, default).Chats;
        Assert.Equal(Id(9), Assert.Single(ChatFiles.Sharing(list.Single(c => c.Id == Id(8)), new HashSet<string>(), default)).Id);
        Assert.Equal(Id(8), Assert.Single(ChatFiles.Sharing(list.Single(c => c.Id == Id(9)), new HashSet<string>(), default)).Id);
    }

    [Fact]
    public void TheSearchForSecretsReadsHelpersAndWhatWasTakenBack()
    {
        string Made(char last) => "gh" + "p_" + string.Concat(Enumerable.Range(0, 35).Select(i => (char)(i * 7 % 26 + (i % 3 == 0 ? 'A' : 'a')))) + last;
        var one = Meta(1) + User("One " + Made('1'));
        var end = ordinal;
        Save(1, one + User("Old " + Made('2')));
        ordinal = end;
        Save(1, Meta(1, Base(1, end, one.Length)) + User("New"), "_" + Id(91), 1);
        ordinal = 0;
        // One of its helpers, one that a helper started, and one whose conversation is gone.
        Save(7, Meta(7, ("thread_source", "subagent"), ("agent_path", "/root/tests"), ("parent_thread_id", Id(1))) + Reply(Made('3')), minute: 2);
        ordinal = 0;
        Save(8, Meta(8, ("thread_source", "subagent"), ("parent_thread_id", Id(7))) + Reply(Made('4')), minute: 3);
        ordinal = 0;
        Save(9, Meta(9, ("thread_source", "subagent"), ("parent_thread_id", Id(50))) + Reply(Made('5')), minute: 4);
        var (all, chats) = (new List<SecretHit>(), ChatFiles.List(account, default).Chats);
        Assert.Equal(default, SecretSearch.Find([], chats, SecretMarks.New(), hits => { lock (all) all.AddRange(hits); }, new Progress<double>(), default));
        Assert.Equal(5, all.Count);
        Assert.All(all, h => Assert.NotNull(ChatFiles.Step(h.Chat, h.Place)));
        // The older version tells only what the conversation has no more.
        Assert.Single(all, h => h.Chat.Version.Length > 0 && h.Chat.Id == Id(1) && !h.IsOfHelper);
        Assert.Equal((3, 2), (all.Count(h => h.IsOfHelper), all.Count(h => h.Of?.Id == Id(1))));
    }

    /// Taken back twice, both times to a place that two of the files have.
    private string[] TakenBack()
    {
        var one = Meta(1) + User("One");
        var two = User("Two");
        var end = ordinal;
        Save(1, one + two + User("Old three") + User("Old four") + User("Old five"));
        ordinal = end;
        var again = Meta(1, Base(1, end, one.Length + two.Length)) + User("New three");
        var second = ordinal;
        Save(1, again + User("Newer four"), "_" + Id(91), 1);
        ordinal = second;
        Save(1, Meta(1, Base(1, second, again.Length)) + User("Newest four"), "_" + Id(92), 2);
        return ["One", "Two", "New three", "Newest four"];
    }

    [Fact]
    public void AChatThatWasTakenBackIsListedOnceAndReadFromAllItsFiles()
    {
        var expected = TakenBack();
        var chat = Only();
        Assert.EndsWith($"_{Id(92)}.jsonl", chat.File);
        var text = Read(chat);
        Assert.Equal(expected, Texts(text));
        Assert.False(text.StartsMidway);
        // A link finds each step again, in whichever file it is.
        Assert.All(text.Steps, s => Assert.Equal(s.Place, ChatLink.Parse(ChatLink.To(chat, s.Place)!.ToString())!.PlaceIn(chat)));
        // Codex goes on in another file when a chat is taken back, and the link was copied before.
        Assert.Equal(text.Steps[0].Place, ChatLink.To(chat with { File = text.Steps[0].Place.File }, text.Steps[0].Place)!.PlaceIn(chat));
        Assert.Equal(3, text.Steps.Select(s => s.Place.File).Distinct().Count());
    }

    [Fact]
    public void TheDatabaseSaysInWhichFileAChatGoesOn()
    {
        TakenBack();
        Database(Table, Row(1, "Chat", file: Name(1, "_" + Id(91), 1)));
        Assert.Equal(["One", "Two", "New three", "Newer four"], Texts(Read(Only())));
    }

    [Fact]
    public void FilesThatNameEachOtherComeToAnEnd()
    {
        ordinal = 5;
        Save(1, Meta(1, Base(2, 9, 0)) + User("One"));
        ordinal = 5;
        Save(2, Meta(2, Base(1, 9, 0)) + User("Two"));
        var text = Read(List().Chats.Single(c => c.Id == Id(1)));
        Assert.Equal(["Two", "One"], Texts(text));
        Assert.True(text.StartsMidway);
    }

    [Fact]
    public void AChatIsFollowedThroughTwentyFiles()
    {
        Save(0, Meta(0) + User("0"));
        for (var i = 1; i <= 21; i++)
        {
            ordinal = i * 2;
            Save(i, Meta(i, Base(i - 1, i * 2, -1)) + User($"{i}"));
        }
        var chats = List().Chats;
        var (enough, tooFar) = (Read(chats.Single(c => c.Id == Id(20))), Read(chats.Single(c => c.Id == Id(21))));
        Assert.Equal((21, false), (enough.Steps.Count, enough.StartsMidway));
        Assert.Equal((21, true), (tooFar.Steps.Count, tooFar.StartsMidway));
    }

    [Fact]
    public void WhatIsSaidIsShownOnceAndNoticesAreNotPrompts()
    {
        var steps = Steps(
            Event("task_started"),
            Sent("message", ("role", "developer"), ("content", new[] { new { type = "input_text", text = "Rules" } })),
            Sent("message", ("role", "user"), ("content", new[] { new { type = "input_text", text = "Why?" } })),
            User("Why?"),
            User("<task-notification>x</task-notification>"),
            User("[Request interrupted by user]"),
            User("<pasted_content>mine</pasted_content>"),
            Item("Reasoning", ("summary_text", Array.Empty<string>()), ("raw_content", Array.Empty<string>())),
            Item("Reasoning", ("summary_text", new[] { "Hm.", "Well." })),
            Sent("message", ("role", "assistant"), ("content", new[] { new { type = "output_text", text = "Because." } })),
            Reply("Because."),
            Item("ContextCompaction"),
            Line("compacted", new { message = "", replacement_history = new[] { new { type = "input_image" } } }),
            Item("SomethingNew", ("text", "?")),
            Event("task_complete"),
            Event("task_complete", ("error", new { message = "The limit was reached." })),
            Event("turn_aborted", ("reason", "interrupted")));
        Assert.Equal([
            (StepKind.Prompt, "", "Why?"),
            (StepKind.Note, "Background task", "<task-notification>x</task-notification>"),
            (StepKind.Note, "Interrupted", "[Request interrupted by user]"),
            (StepKind.Prompt, "", "<pasted_content>mine</pasted_content>"),
            (StepKind.Thinking, "", "Hm.\n\nWell."),
            (StepKind.Reply, "", "Because."),
            (StepKind.Note, "Shortened here", ""),
            (StepKind.Note, "Error", "The limit was reached."),
            (StepKind.Note, "Interrupted", ""),
        ], steps.Select(Seen));
        Assert.Equal(Noon.AddMinutes(3), steps[0].At);
    }

    [Fact]
    public void ToolsHaveACommandAndAResult()
    {
        var steps = Steps(
            Item("CommandExecution", ("command", new[] { @"C:\bin\pwsh.exe", "-Command", "git status" }), ("status", "completed"), ("aggregated_output", "clean"), ("exit_code", 0)),
            Item("CommandExecution", ("command", new[] { "git", "commit", "a b" }), ("status", "failed"), ("aggregated_output", ""), ("exit_code", 1)),
            Item("McpToolCall", ("server", "db"), ("tool", "ask"), ("arguments", new { table = "orders", limit = 2 }), ("status", "completed"), ("result", new { content = new[] { new { type = "text", text = "2 rows" } }, isError = false })),
            Item("McpToolCall", ("server", "db"), ("tool", "ask"), ("status", "failed"), ("error", new { message = "No answer" })),
            Item("Extension", ("kind", "web.search"), ("query", ""), ("action", new { type = "search", queries = new[] { "one", "two" } }), ("results", new[] { new { title = "Page", url = "https://example.com", snippet = "Text" } })),
            Item("Extension", ("kind", "clock.sleep"), ("durationMs", 5)),
            Item("ImageView", ("path", @"C:\a.png")),
            Item("SubAgentActivity", ("kind", "started"), ("agent_path", "/root/tests")));
        Assert.Equal([
            (StepKind.Command, "pwsh", "git status"), (StepKind.Result, "", "clean"),
            (StepKind.Command, "git", "git commit \"a b\""), (StepKind.Result, "", ""),
            (StepKind.Command, "db.ask", "table: orders\nlimit: 2"), (StepKind.Result, "", "2 rows"),
            (StepKind.Command, "db.ask", ""), (StepKind.Result, "", "No answer"),
            (StepKind.Command, "web.search", "one\ntwo"), (StepKind.Result, "", "Page\nhttps://example.com\nText"),
            (StepKind.Command, "view_image", @"C:\a.png"),
            (StepKind.Note, "Helper agent", "started /root/tests"),
        ], steps.Select(Seen));
        Assert.Equal([3, 7], steps.Select((s, i) => (s, i)).Where(s => s.s.Failed).Select(s => s.i));
        Assert.All(steps.Take(11), s => Assert.Equal("call-1", s.Call));
        Assert.Equal((0, 1), (steps[0].Place.Part, steps[1].Place.Part));
    }

    [Fact]
    public void TheSizeOfAChatComesFromItsCounts()
    {
        string Count(int input, int output, int total, int? window = 1000) => Event("token_count", ("info", new { last_token_usage = new { input_tokens = input, cached_input_tokens = input / 2, output_tokens = output, total_tokens = total }, model_context_window = window }));
        Save(1, Meta(1) + User("Go") + Event("token_count", ("info", null)) + Count(100, 10, 110) + Count(100, 10, 110) + Count(150, 20, 170, null));
        var its = Read(Only()).Memory!;
        Assert.Equal((170, 1000, true, 100, 30, 40), (its.Tokens, its.Window, its.HasParts, its.Start, its.Written, its.Added));
        ordinal = 0;
        Save(1, Meta(1) + User("Go") + Count(100, 10, 110) + Count(0, 0, 60, null) + Item("ContextCompaction"));
        its = Read(Only()).Memory!;
        Assert.Equal((60, 1000, false, 1, 110), (its.Tokens, its.Window, its.HasParts, its.Shortened, its.Before));
    }

    [Fact]
    public void SizesInUsageRecordsCountOnceBesideTheOlderForm()
    {
        string Used(int input, int output) => Line("token_usage_record", new { response_id = $"r{input}", usage = new { input_tokens = input, output_tokens = output } });
        Save(1, Meta(1) + User("Go") + Used(100, 10) + Used(150, 20));
        var its = Read(Only()).Memory!;
        Assert.Equal((170, null, true, 100, 30, 40), (its.Tokens, its.Window, its.HasParts, its.Start, its.Written, its.Added));
        ordinal = 0;
        string Count(int input, int output) => Event("token_count", ("info", new { last_token_usage = new { input_tokens = input, output_tokens = output }, model_context_window = 1000 }));
        Save(1, Meta(1) + User("Go") + Used(100, 10) + Count(100, 10) + Count(150, 20) + Used(150, 20));
        its = Read(Only()).Memory!;
        Assert.Equal((170, 1000, true, 100, 30, 40), (its.Tokens, its.Window, its.HasParts, its.Start, its.Written, its.Added));
    }

    [Fact]
    public void OnlyAHelperIsNamedAfterItsAgent()
    {
        Save(1, Meta(1, ("agent_nickname", "Robin")) + User("Go"));
        Assert.Equal("Go", Only().Title);
    }

    [Fact]
    public void AHelperIsFoundByTheStepThatStartedIt()
    {
        Save(1, Meta(1) + User("Go") + Item("SubAgentActivity", ("kind", "started"), ("agent_path", "/root/tests"), ("agent_thread_id", Id(2)))
            + Item("SubAgentActivity", ("kind", "interacted"), ("agent_path", "/root/tests"), ("agent_thread_id", Id(2))));
        ordinal = 0;
        // Its first line, one that was copied, and then its own.
        Save(2, Meta(2, ("thread_source", "subagent"), ("agent_path", "/root/tests"), ("subagent_history_start_ordinal", 2)) + Event("turn_aborted") + Reply("My own work"), minute: 1);
        var chat = Only();
        var calls = Read(chat).Steps.Select(s => s.Call).Where(c => c.Length > 0).ToList();
        Assert.Equal([Id(2)], calls);
        var helper = Assert.Single(ChatFiles.Helpers(chat, calls, default));
        Assert.Equal(("tests", new Helper(Id(2))), (helper.Title, helper.Helper!));
        Assert.Equal(["My own work"], Texts(Read(helper)));
        Assert.Null(ChatLink.To(helper));
        // The chat that started it isn't read as its beginning, and what that one used isn't counted for it.
        ordinal = 0;
        string Used(int input) => Event("token_count", ("info", new { total_token_usage = new { input_tokens = input }, last_token_usage = new { input_tokens = 5 } }));
        Save(2, Meta(2, ("thread_source", "subagent"), ("history_base", new { thread_id = Id(1), end_ordinal_exclusive = 2 }), ("subagent_history_start_ordinal", 4))
            + Line("turn_context", new { model = "gpt-parent" }) + Used(1000) + Line("token_usage_record", new { response_id = "r", usage = new { input_tokens = 7 } })
            + Line("turn_context", new { model = "gpt-own" }) + Reply("My own work") + Used(1040), minute: 1);
        helper = Assert.Single(ChatFiles.Helpers(chat, calls, default));
        Assert.Equal(["My own work"], Texts(Read(helper)));
        HelperUse? use = null;
        ChatFiles.CountHelpers([helper], (_, its) => use = its, default);
        Assert.Equal(new("gpt-own", 40), use);
        // It went on in another file, which begins with the total so far.
        Save($"rollout-2030-05-14T13-00-00-{Id(2)}_{Id(7)}.jsonl", Meta(2, ("thread_source", "subagent"), ("history_base", new { thread_id = Id(2), end_ordinal_exclusive = ordinal }), ("subagent_history_start_ordinal", 4))
            + Reply("And more") + Used(1045));
        helper = Assert.Single(ChatFiles.Helpers(chat, calls, default));
        Assert.Equal(["My own work", "And more"], Texts(Read(helper)));
        ChatFiles.CountHelpers([helper], (_, its) => use = its, default);
        Assert.Equal(45, use!.Tokens);
        Assert.Empty(ChatFiles.Helpers(chat, [Id(1), Id(9), "x"], default));
    }

    [Fact]
    public void WhatOmniGraftAddsIsInTheLanguageAndInEnglishForAFile()
    {
        Phrase.Book = PhraseBook.Made("he", true, t => "~" + t);
        try
        {
            var steps = Steps(
                Item("FileChange", ("status", "completed"), ("changes", new Dictionary<string, object> { [@"C:\a.cs"] = new { type = "update", unified_diff = "-a\n+b\n", move_path = @"C:\b.cs" } })),
                Event("turn_aborted"));
            // Copied and searched as it stands, so no hidden marks are in it.
            Assert.Equal(("~Moved to C:\\b.cs\n-a\n+b\n", "Moved to C:\\b.cs\n-a\n+b\n"), (steps[0].Text, steps[0].EnglishText));
            Assert.StartsWith("~Interrupted", steps[1].Name);
            Assert.Equal("Interrupted", steps[1].EnglishName);
            // Not only for the first one.
            Assert.Equal("~Name", Phrase.Of("Name"));
        }
        finally { Phrase.Book = null; }
    }

    [Fact]
    public void EachChangedFileIsAStep()
    {
        var steps = Steps(
            Item("FileChange", ("status", "completed"), ("changes", new Dictionary<string, object>
            {
                [@"C:\a.cs"] = new { type = "update", unified_diff = "@@ -1 +1 @@\n-a\n+b\n", move_path = @"C:\b.cs" },
                [@"\\?\C:\new.cs"] = new { type = "add", content = "one\ntwo\n" },
                [@"C:\old.cs"] = new { type = "delete", content = "gone" },
            })),
            Item("FileChange", ("status", "failed"), ("stderr", "No such line"), ("changes", new Dictionary<string, object> { [@"C:\a.cs"] = new { type = "add", content = "" } })));
        Assert.Equal([
            (StepKind.Change, @"C:\a.cs", "Moved to C:\\b.cs\n@@ -1 +1 @@\n-a\n+b\n"),
            (StepKind.Change, @"C:\new.cs", "+one\n+two"),
            (StepKind.Change, @"C:\old.cs", "-gone"),
            (StepKind.Change, @"C:\a.cs", ""), (StepKind.Result, "", "No such line"),
        ], steps.Select(Seen));
        Assert.Equal([false, false, false, true, true], steps.Select(s => s.Failed));
        // It needs no answer. What was refused in the end changes nothing.
        Assert.Equal([@"C:\new.cs", @"C:\b.cs"], MadeFilesTests.Of(steps));
    }

    [Fact]
    public void TheFilesOfALongPatchAreAllFound()
    {
        var lines = string.Concat(Enumerable.Repeat("+line\n", 2000));
        Save(1, Meta(1, ("history_mode", null))
            + Sent("custom_tool_call", ("name", "apply_patch"), ("call_id", "d"), ("input", $"*** Begin Patch\n*** Add File: a.cs\n{lines}*** Add File: b.cs\n+x\n*** End Patch"))
            + Sent("custom_tool_call_output", ("call_id", "d"), ("output", "{\"output\":\"Success. Updated the following files:\\nA a.cs\\nA b.cs\\n\",\"metadata\":{\"exit_code\":0}}")));
        var made = Read(Only()).Made;
        Assert.Equal([Shop + @"\b.cs", Shop + @"\a.cs"], made.Select(f => f.Path));
        Assert.Equal(Noon.AddMinutes(2), made[0].Written);
    }

    [Theory]
    [InlineData("paginated")]
    [InlineData("legacy")]
    public void PicturesAreFoundAgain(string mode)
    {
        static object Image(string url) => new { type = "input_image", image_url = url };
        var text = Meta(1, ("history_mode", mode))
            + Sent("message", ("role", "user"), ("content", new[] { new { type = "input_text", text = "Look" }, Image("https://example.com/a.png"), Image("data:image/png;base64,AQID"), Image("data:image/png;base64,BAU=") }))
            + Sent("custom_tool_call_output", ("call_id", "c"), ("output", new[] { Image("data:image/png;base64,Bg==") }));
        Save(1, mode == "legacy" ? text : text + User("Look"));
        var chat = Only();
        var steps = Read(chat).Steps.Where(s => s.Kind == StepKind.Picture).ToList();
        Assert.Equal([true, true, false], steps.Select(s => s.IsSent));
        Assert.Equal(["010203", "0405", "06"], steps.Select(s => Convert.ToHexString(ChatFiles.Picture(chat, s.Place)!)));
        Assert.Equal("Look", chat.Title);
    }

    [Fact]
    public void AFileFromBeforeTheItemsIsReadFromWhatWasSent()
    {
        Save(1, Meta(1, ("history_mode", null))
            + Sent("message", ("role", "user"), ("content", new[] { new { type = "input_text", text = "<environment_context>x</environment_context>" }, new { type = "input_text", text = "Why?" } }))
            + Sent("message", ("role", "developer"), ("content", new[] { new { type = "input_text", text = "Rules" } }))
            + Sent("reasoning", ("summary", new[] { new { type = "summary_text", text = "Hm." } }), ("encrypted_content", "zzz"))
            + Sent("function_call", ("name", "shell"), ("call_id", "c"), ("arguments", "{\"command\":[\"bash\",\"-lc\",\"ls\"],\"workdir\":\"/a\"}"))
            + Sent("function_call_output", ("call_id", "c"), ("output", "{\"output\":\"nothing\",\"metadata\":{\"exit_code\":2}}"))
            + Sent("custom_tool_call", ("name", "apply_patch"), ("call_id", "d"), ("input", "*** Begin Patch"))
            + Sent("custom_tool_call_output", ("call_id", "d"), ("output", new[] { new { type = "input_text", text = "Done" } }))
            + Event("agent_message", ("message", "Because."))
            + Sent("message", ("role", "assistant"), ("content", new[] { new { type = "output_text", text = "Because." } }))
            + Line("compacted", new { message = "So far" }));
        var chat = Only();
        var steps = Read(chat).Steps;
        Assert.Equal([
            (StepKind.Prompt, "", "Why?"),
            (StepKind.Thinking, "", "Hm."),
            (StepKind.Command, "shell", "ls\nworkdir: /a"), (StepKind.Result, "", "nothing"),
            (StepKind.Change, "", "*** Begin Patch"), (StepKind.Result, "", "Done"),
            (StepKind.Reply, "", "Because."),
            (StepKind.Note, "Shortened here", "So far"),
        ], steps.Select(Seen));
        Assert.True(steps[3].Failed);
        Assert.Equal(["c", "c", "d", "d"], steps.Skip(2).Take(4).Select(s => s.Call));
        Assert.Equal("Because.", ChatFiles.Step(chat, steps[6].Place));
    }

    /// A plan was the only item saved then, and its text is also in the reply it was part of.
    [Fact]
    public void APlanInAnOlderFileDoesNotHideTheRest()
    {
        Save(1, Meta(1, ("history_mode", "legacy"))
            + Sent("message", ("role", "user"), ("content", new[] { new { type = "input_text", text = "Plan it" } }))
            + Item("Plan", ("text", "1. Look"))
            + Sent("message", ("role", "assistant"), ("content", new[] { new { type = "output_text", text = "<proposed_plan>1. Look</proposed_plan>" } })));
        Assert.Equal(["Plan it", "<proposed_plan>1. Look</proposed_plan>"], Texts(Read(Only())));
    }

    [Fact]
    public void ANameThatIsHalfACharacterDoesNotStopTheChat()
    {
        var steps = Steps(Item("McpToolCall", ("tool", "ask"), ("arguments", new { odd = 1, rest = 2 })).Replace("\"odd\"", "\"\\ud83d\""),
            Item("FileChange", ("changes", new { odd = new { type = "add", content = "x" } })).Replace("\"odd\"", "\"\\ud83d\""), Reply("Done"));
        Assert.Equal("Done", steps[^1].Text);
        Assert.Contains("rest: 2", steps[0].Text);
    }

    [Fact]
    public void AHalfPackedFileIsNotShownAsIfItWereWhole()
    {
        var packed = Save(Name(1) + ".zst", Meta(1) + string.Concat(Enumerable.Range(0, 20_000).Select(_ => Reply(Guid.NewGuid().ToString()))));
        var chat = Only();
        File.WriteAllBytes(packed, File.ReadAllBytes(packed)[..^1000]);
        Assert.ThrowsAny<Exception>(() => Read(chat));
    }

    [Fact]
    public void OnlyLinesThatCanHoldAStepAreParsed()
    {
        var reader = ChatReader.For(Provider.ChatGpt);
        byte[] sent = Encoding.UTF8.GetBytes(Sent("message", ("role", "user"))), item = Encoding.UTF8.GetBytes(User("Why?"));
        Assert.True(reader.MayHoldSteps(sent));
        reader.Steps(new(Save(1, Meta(1))));
        Assert.False(reader.MayHoldSteps(sent));
        Assert.True(reader.MayHoldSteps(item));
        reader.Steps(new(Save(2, Meta(2, ("history_mode", "legacy")))));
        Assert.True(reader.MayHoldSteps(sent));
    }

    /// The first look at an older file goes through all of it.
    [Fact]
    public void TheFirstLookAtAFileCanBeStopped()
    {
        Save(1, Meta(1, ("history_mode", "legacy")) + Sent("message", ("role", "user"), ("content", new[] { new { type = "input_text", text = "Why?" } })));
        var chat = Only();
        using var stop = new CancellationTokenSource();
        var reader = new CodexChats();
        ChatFiles.EachStep(chat, null, _ => true, null, stop.Token, reader: reader);
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => reader.Steps(new(chat.File)));
    }

    /// Seen by a packed file whose end is missing: it can only be listed when that isn't read.
    [Fact]
    public void ATitleNeedsOnlyTheBeginningOfAnOlderFile()
    {
        var packed = Save(Name(1) + ".zst", Meta(1, ("history_mode", "legacy")) + Sent("message", ("role", "user"), ("content", new[] { new { type = "input_text", text = "Why?" } }))
            + string.Concat(Enumerable.Range(0, 40_000).Select(_ => Sent("message", ("role", "assistant"), ("content", new[] { new { type = "output_text", text = Guid.NewGuid().ToString() } })))));
        File.WriteAllBytes(packed, File.ReadAllBytes(packed)[..^1000]);
        Assert.Equal("Why?", Only().Title);
        Assert.ThrowsAny<Exception>(() => Read(Only()));
    }

    [Fact]
    public void ListingCanBeStopped() => Assert.Throws<OperationCanceledException>(() => ChatFiles.List(account, new(true)));

    [Fact]
    public void NothingIsWritten()
    {
        TakenBack();
        Save(Name(2) + ".zst", Meta(2) + User("Why?"));
        Database("PRAGMA journal_mode = WAL", Table, Row(1, "Chat"));
        Imported(1, "nowhere", Noon);
        var before = All();
        foreach (var chat in List().Chats) Read(chat);
        Assert.Equal(before, All());

        Dictionary<string, string> All() => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToDictionary(f => f, f => File.GetLastWriteTimeUtc(f).Ticks + Convert.ToHexString(File.ReadAllBytes(f)));
    }
}
