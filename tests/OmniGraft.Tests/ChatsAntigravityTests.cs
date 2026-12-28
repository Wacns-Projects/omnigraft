using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ChatsAntigravityTests : IDisposable
{
    private const string Command = "antigravity-cli", App = "antigravity";
    private const string Columns = "conversation_id text, title text, preview text, last_modified_time datetime, workspace_uris text, app_data_dir text, nesting_depth integer";
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-antigravity-chats-" + Guid.NewGuid().ToString("N"));
    private readonly Account account;

    // With both folders set, nothing of this PC is read.
    public ChatsAntigravityTests()
    {
        account = new() { Provider = Provider.Antigravity, Name = "work", DataDir = Path.Combine(root, "data"), HomeDir = Path.Combine(root, "home") };
        Directory.CreateDirectory(account.HomeDir!);
    }
    public void Dispose() => Files.DeleteTree(root);

    private static string Id(int number) => $"00000000-0000-4000-8000-{number:000000000000}";
    private string At(string place, params string[] more) => Path.Combine([account.HomeDir!, ".gemini", place, .. more]);
    private static string Logs(string brain) => Path.Combine(brain, ".system_generated", "logs");

    private static string Line(int number, string type, object? content = null, params (string Name, object? Value)[] more)
    {
        var line = new Dictionary<string, object?> { ["step_index"] = number, ["source"] = "MODEL", ["type"] = type, ["status"] = "DONE", ["created_at"] = $"2030-05-14T10:{number:00}:00Z" };
        if (content is not null) line["content"] = content;
        foreach (var (name, value) in more) line[name] = value;
        return JsonSerializer.Serialize(line) + "\n";
    }

    private static string Asked(int number, string prompt) => Line(number, "USER_INPUT",
        $"<USER_REQUEST>\n{prompt}\n</USER_REQUEST>\n<ADDITIONAL_METADATA>\nA file is open.\n</ADDITIONAL_METADATA>\n<USER_SETTINGS_CHANGE>\nAnother model.\n</USER_SETTINGS_CHANGE>");
    private static string Done(int number, string text, params (string, object?)[] more) =>
        Line(number, "GENERIC", $"Created At: 2030-05-14T10:00:00+02:00\nCompleted At: 2030-05-14T10:00:01+02:00\n{text}", more);
    private static object Call(string name, object args) => new { name, args };

    private string Save(int id, string text, string place = Command, string name = "transcript_full.jsonl")
    {
        var file = Path.Combine(Logs(At(place, "brain", Id(id))), name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    private static string Row(int id, string title = "", string preview = "", string time = "2030-05-14 12:00:00.1234567+02:00", string folders = """["file:///C:/work/web%20shop"]""", string place = Command, int depth = 0) =>
        $"INSERT INTO conversation_summaries VALUES ('{Id(id)}', '{title}', '{preview}', '{time}', '{folders}', '{place}', {depth})";

    private string Database(string place, params string[] rows) => Database(place, Columns, rows);
    private string Database(string place, string columns, string[] rows)
    {
        var file = At(place, "conversation_summaries.db");
        Directory.CreateDirectory(At(place));
        Assert.Equal(0, sqlite3_open_v2(Encoding.UTF8.GetBytes(file + '\0'), out var connection, 6, 0));
        try { foreach (var sql in rows.Prepend($"CREATE TABLE conversation_summaries ({columns})")) Assert.Equal(0, sqlite3_exec(connection, Encoding.UTF8.GetBytes(sql + '\0'), 0, 0, 0)); }
        finally { sqlite3_close_v2(connection); }
        return file;
    }

    [DllImport("winsqlite3.dll")] private static extern int sqlite3_open_v2(byte[] file, out nint connection, int flags, nint system);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_exec(nint connection, byte[] sql, nint use, nint data, nint error);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_close_v2(nint connection);

    private IReadOnlyList<Chat> Chats() => ChatFiles.List(account, default).Chats;
    private static IReadOnlyList<ChatStep> Read(Chat chat) => ChatFiles.Read(chat, new Progress<double>(), default).Steps;

    private IReadOnlyList<ChatStep> Steps(params string[] lines)
    {
        Save(1, string.Concat(lines));
        return Read(Assert.Single(Chats()));
    }

    [Fact]
    public void AChatHasWhatTheDatabaseSaysAboutIt()
    {
        var file = Save(1, Asked(0, "Why is the total wrong?"));
        Database(Command, Row(1, "The total", "Why is"));
        var chat = Assert.Single(Chats());
        Assert.Equal((Id(1), "The total", @"C:\work\web shop", file), (chat.Id, chat.Title, chat.Folder, chat.File));
        Assert.Equal(new DateTimeOffset(2030, 5, 14, 10, 0, 0, TimeSpan.Zero).AddTicks(1234567), chat.Last);
        Assert.Equal(new DateTimeOffset(2030, 5, 14, 10, 0, 0, TimeSpan.Zero), chat.Started);
        Assert.Equal(new FileInfo(file).Length, chat.Size);
        Assert.Null(chat.OnlyRead);
    }

    [Fact]
    public void AChatInBothDatabasesIsListedOnceAndItsTextIsFound()
    {
        Save(1, Asked(0, "Hello"));
        Database(Command, Row(1, preview: "Hello"));
        Database(App, Row(1, "Greeting", "Hello", time: "2030-05-15 12:00:00+00:00"));
        var chat = Assert.Single(Chats());
        Assert.Equal(("Greeting", 15), (chat.Title, chat.Last.Day));
        Assert.Equal("Hello", Assert.Single(Read(chat)).Text);
    }

    [Theory]
    [InlineData(Command, App)]
    [InlineData(App, Command)]
    public void TheNewestDatabaseGivesTheTitleAndTheFolder(string older, string newer)
    {
        Database(older, Row(1, "Old", time: "2030-05-14 12:00:00+00:00"));
        Database(newer, Row(1, "New", time: "2030-05-15 12:00:00+00:00", folders: """["file:///C:/new"]"""));
        var chat = Assert.Single(Chats());
        Assert.Equal(("New", @"C:\new"), (chat.Title, chat.Folder));
    }

    [Theory]
    [InlineData(App)]
    [InlineData("")]
    [InlineData("..")]
    [InlineData(@"C:\\elsewhere\\antigravity-ide")]
    public void TheTextIsFoundWhereverTheDatabaseSaysItIs(string place)
    {
        Save(1, Asked(0, "Hello"));
        Database(App, Row(1, "Greeting", place: place));
        Assert.Single(Read(Assert.Single(Chats())));
    }

    [Fact]
    public void TheTextCanBeInAnotherFolderThatTheDatabaseNames()
    {
        Save(1, Asked(0, "Hello"), "antigravity-ide");
        Database(App, Row(1, "Greeting", place: "antigravity-ide"));
        Assert.Single(Read(Assert.Single(Chats())));
    }

    [Theory]
    [InlineData("Title", "Preview", "Title")]
    [InlineData("", "Preview\n  of two lines", "Preview of two lines")]
    [InlineData("", "", "The first prompt")]
    public void TheTitleIsTheBestThereIs(string title, string preview, string expected)
    {
        Save(1, Line(0, "SYSTEM_MESSAGE", "Be kind.") + Asked(1, "The first\nprompt") + Asked(2, "The second"));
        Database(Command, Row(1, title, preview));
        Assert.Equal(expected, Assert.Single(Chats()).Title);
    }

    [Fact]
    public void ALongTitleIsCut()
    {
        Database(Command, Row(1, new string('a', 198) + "😀 and more"));
        Assert.Equal(new string('a', 198) + "…", Assert.Single(Chats()).Title);
    }

    [Theory]
    [InlineData("""["file:///c%3A/work/c%23/"]""", @"c:\work\c#")]
    [InlineData("""["file:///C:/work/c#","file:///C:/other"]""", @"C:\work\c#")]
    [InlineData("""["vscode-remote://wsl/home/me","file:///C:/other"]""", @"C:\other")]
    [InlineData("""["file://server/share"]""", "")]
    [InlineData("[]", "")]
    [InlineData("nonsense", "")]
    [InlineData("", "")]
    public void TheFolderComesFromItsAddress(string saved, string expected)
    {
        Database(Command, Row(1, folders: saved));
        Assert.Equal(expected, Assert.Single(Chats()).Folder);
    }

    [Fact]
    public void AChatWithoutATextIsListedAndHasNoSteps()
    {
        Database(Command, Row(1, "Gone"), Row(2, "Empty", time: "2030-05-13 12:00:00+00:00"));
        Directory.CreateDirectory(At(Command, "brain", Id(2)));
        var chats = Chats();
        Assert.Equal(["Gone", "Empty"], chats.Select(c => c.Title));
        Assert.All(chats, c => Assert.Empty(Read(c)));
        Assert.Equal(At(Command, "brain", Id(2)), chats[1].File);
    }

    [Fact]
    public void TheShortenedTextIsUsedWhenItIsTheOnlyOne()
    {
        Save(1, Asked(0, "Short"), name: "transcript.jsonl");
        Assert.Equal("Short", Assert.Single(Read(Assert.Single(Chats()))).Text);
        Save(1, Asked(0, "Whole"));
        Assert.Equal("Whole", Assert.Single(Read(Assert.Single(Chats()))).Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithoutADatabaseTheFoldersAreListed(bool broken)
    {
        var file = Save(1, Asked(0, "Hello"));
        File.SetLastWriteTimeUtc(file, new(2030, 5, 16, 0, 0, 0, DateTimeKind.Utc));
        Directory.CreateDirectory(At(Command, "brain", Id(2)));
        Directory.CreateDirectory(At(Command, "brain", "scratch"));
        if (broken) File.WriteAllText(At(Command, "conversation_summaries.db"), new string('x', 5000));
        // The other database is fine and knows one of them.
        Database(App, Row(2, "Known", time: "2030-05-14 12:00:00+00:00"));
        var chats = Chats();
        Assert.Equal([("Hello", 16), ("Known", 14)], chats.Select(c => (c.Title, c.Last.Day)));
    }

    [Fact]
    public void AnotherVersionOfTheDatabaseGivesWhatItHas()
    {
        Save(1, Asked(0, "Hello"));
        Database(Command, "conversation_id text, title text", [$"INSERT INTO conversation_summaries VALUES ('{Id(1)}', 'Greeting')"]);
        var chat = Assert.Single(Chats());
        Assert.Equal(("Greeting", "", File.GetLastWriteTimeUtc(chat.File)), (chat.Title, chat.Folder, chat.Last.UtcDateTime));
    }

    [Fact]
    public void ADatabaseWithoutTheTableLeavesTheFolders()
    {
        Save(1, Asked(0, "Hello"));
        Database(Command, "other text", ["ALTER TABLE conversation_summaries RENAME TO something_else"]);
        Assert.Equal("Hello", Assert.Single(Chats()).Title);
    }

    [Fact]
    public void HelperAgentsAreLeftOutAlsoWhenOnlyTheirFolderIsSeen()
    {
        Save(1, Asked(0, "Help"));
        Save(2, Asked(0, "Hello"));
        Database(App, Row(1, "Helper", depth: 1), Row(2, "Chat"));
        Assert.Equal("Chat", Assert.Single(Chats()).Title);
    }

    [Fact]
    public void AnIdThatIsAPathLeadsNowhere()
    {
        Directory.CreateDirectory(Logs(At("outside")));
        File.WriteAllText(Path.Combine(Logs(At("outside")), "transcript_full.jsonl"), Asked(0, "Secret"));
        Database(Command, Row(1, "Odd").Replace(Id(1), @"..\..\outside"));
        Assert.Empty(Read(Assert.Single(Chats())));
    }

    private static string Sent(int number, int input, int cache, int output, string? model = null, string type = "PLANNER_RESPONSE") =>
        Line(number, type, "Text", [("input_tokens", input), ("cache_read_tokens", cache), ("output_tokens", output), .. model is null ? Array.Empty<(string, object?)>() : [("model", model)]]);

    [Fact]
    public void TokensAreCountedOnceForEveryRequest()
    {
        Assert.False(TokenLog.HasChats(account));
        var text = Asked(0, "Go") + Sent(1, 100, 0, 10) + Done(2, "one") + Sent(3, 20, 100, 5, "gemini-3-pro") + Sent(4, 7, 200, 3, type: "CHECKPOINT") + "{broken \"input_tokens\"\n" + Sent(5, 0, 0, 0);
        Save(1, text);
        Save(1, text, name: "transcript.jsonl");
        Save(1, text, App);
        // A helper's tokens were used too, and so were those of a chat without the longer record.
        Save(2, Sent(1, 1000, 0, 0), name: "transcript.jsonl");
        Database(Command, Row(1), Row(2, depth: 1));
        Assert.True(TokenLog.HasChats(account));
        var uses = new TokenLog(root).Update(account).Uses;
        Assert.Equal([(100L, 0L, 10L, "", Id(1)), (1000, 0, 0, "", Id(2)), (20, 100, 5, "gemini-3-pro", Id(1)), (7, 200, 3, "", Id(1))],
            uses.OrderBy(u => u.At).ThenBy(u => u.Input).Select(u => (u.Input, u.CacheRead, u.Output, u.Model, u.Session)));
        Assert.All(uses, u => Assert.Equal(@"C:\work\web shop", u.Project));
    }

    [Fact]
    public void TheSizeOfAChatIsThatOfItsLastReply()
    {
        Save(1, Asked(0, "Go") + Sent(1, 100, 50, 10) + Sent(2, 7, 200, 3, type: "CHECKPOINT") + Sent(3, 20, 60, 5));
        var its = ChatFiles.Read(Assert.Single(Chats()), new Progress<double>(), default).Memory!;
        Assert.Equal((85, null, 1, 160), (its.Tokens, its.Window, its.Shortened, its.Before));
        Save(1, Asked(0, "Go"));
        Assert.Null(ChatFiles.Read(Assert.Single(Chats()), new Progress<double>(), default).Memory);
    }

    [Fact]
    public void TokensInAFolderThatOnlyTheDatabaseNamesAreCounted()
    {
        Save(1, Sent(1, 100, 0, 10), "antigravity-ide");
        Database(App, Row(1, place: "antigravity-ide"));
        Assert.True(TokenLog.HasChats(account));
        Assert.Equal(100, Assert.Single(new TokenLog(root).Update(account).Uses).Input);
    }

    [Fact]
    public void HelpersAreFoundByTheirParent()
    {
        string Helper(int id, string parent, string title, string agent = "") => $"INSERT INTO conversation_summaries VALUES ('{Id(id)}', '{title}', 'What it was asked', '2030-05-14 12:0{id}:00', '', '{Command}', 1, '{parent}', '{agent}')";
        Database(Command, Columns + ", parent_conversation_id text, agent_name text",
            [Row(1, "Main").Replace(", 0)", ", 0, '', '')"), Helper(3, Id(2), ""), Helper(2, Id(1).ToUpperInvariant(), "Look around", "research"), Helper(4, Id(1), "Without a record"), Helper(5, Id(9), "Of another"),
                // One that names itself must not go round for ever.
                Helper(6, Id(6), "Loop")]);
        foreach (var id in new[] { 1, 2, 3, 5, 6 }) Save(id, Asked(0, "Go") + Sent(1, 100, 0, id));
        var chat = Assert.Single(Chats());
        var helpers = ChatFiles.Helpers(chat, [], default);
        Assert.Equal([(Id(2), "Look around", "research"), (Id(3), "What it was asked", "")], helpers.Select(h => (h.Id, h.Title, h.Helper!.Kind)));
        Assert.All(helpers, h => Assert.NotNull(h.OnlyRead));
        Assert.Equal(Id(3), Assert.Single(ChatFiles.Helpers(helpers[0], [], default)).Id);
        Assert.Empty(ChatFiles.Helpers(helpers[1], [], default));
        Assert.Equal(2, Read(helpers[0]).Count);
        long? tokens = null;
        ChatFiles.CountHelpers([helpers[0]], (_, use) => tokens = use?.Tokens, default);
        Assert.Equal(102, tokens);
    }

    [Fact]
    public void TheSearchForSecretsReadsHelpers()
    {
        string Made(char last) => "gh" + "p_" + string.Concat(Enumerable.Range(0, 35).Select(i => (char)(i * 7 % 26 + (i % 3 == 0 ? 'A' : 'a')))) + last;
        string Helper(int id, int of) => $"INSERT INTO conversation_summaries VALUES ('{Id(id)}', 'Look', '', '2030-05-14 12:00:00.1234567+02:00', '[]', '{Command}', 1, '{Id(of)}')";
        Database(Command, Columns + ", parent_conversation_id text", [Row(1, "Shop")[..^1] + ", '')", Helper(2, 1), Helper(3, 2)]);
        Save(1, Asked(0, "Go"));
        Save(2, Asked(0, "Go") + Done(1, Made('2')));
        Save(3, Asked(0, "Go") + Done(1, Made('3')));
        var all = new List<SecretHit>();
        Assert.Equal(default, SecretSearch.Find([], Chats(), SecretMarks.New(), hits => { lock (all) all.AddRange(hits); }, new Progress<double>(), default));
        Assert.Equal([Id(2), Id(3)], all.Select(h => h.Chat.Id).Order());
        Assert.All(all, h => Assert.Equal((Id(1), "Shop"), (h.Of?.Id, h.Title)));
    }

    [Fact]
    public void AFolderThatIsKnownOnlyLaterIsFilledInAndNeverLost()
    {
        var log = new TokenLog(root);
        string Project() => log.Update(account).Uses.Select(u => u.Project).Distinct().Single();
        Save(1, Sent(1, 100, 0, 10));
        Assert.Equal("", Project());
        var list = Database(Command, Row(1));
        Assert.Equal(@"C:\work\web shop", Project());
        File.WriteAllText(list, "not a database");
        Assert.Equal(@"C:\work\web shop", Project());
        Save(1, Sent(1, 100, 0, 10) + Sent(2, 5, 100, 10));
        Assert.Equal(@"C:\work\web shop", Project());
        Assert.Equal(2, new TokenLog(root).Saved(account).Uses.Count);
    }

    [Fact]
    public void ACommandContinuesItInAnyFolderAsBefore()
    {
        var here = Directory.CreateDirectory(Path.Combine(root, "web shop")).FullName;
        Database(Command, Row(1, "Here", folders: $"""["{new Uri(here).AbsoluteUri}"]"""), Row(2, "Nowhere", folders: "[]"));
        Save(1, Asked(0, "Why?"));
        Save(2, Asked(0, "Without a folder"));
        // Its command finds a conversation from anywhere. The third is one that OmniGraft doesn't see.
        foreach (var id in new[] { 1, 2, 3 })
            foreach (var folder in new[] { here, root })
                Assert.Equal(Id(id), ChatResume.ForCommand(account, Id(id), Id(id), folder).Id);
    }

    [Fact]
    public void AnAntigravityAccountDoesNotKeepOtherFoldersFromBeingAdded()
    {
        var folder = Path.Combine(account.HomeDir!, "old", ".claude");
        Directory.CreateDirectory(Path.Combine(folder, "projects"));
        Assert.Null(TokenPlaces.UserOf(folder, [account]));
        Assert.False(TokenPlaces.IsUsable(new(Provider.Antigravity, "typed", folder)));
        Assert.EndsWith(".gemini", TokenRecords.Home(Account.Default(Provider.Antigravity)));
    }

    [Fact]
    public void ALinkToAnotherAccountIsNotFollowed()
    {
        Save(1, Asked(0, "Hello"));
        var other = account with { HomeDir = Path.Combine(root, "other") };
        Directory.CreateDirectory(other.HomeDir!);
        Files.CreateJunction(Path.Combine(other.HomeDir!, ".gemini"), Path.Combine(account.HomeDir!, ".gemini"));
        Assert.Empty(ChatFiles.List(other, default).Chats);
        // The usual account's own folder may have been moved that way.
        Assert.Single(AntigravityChats.List(Account.Default(Provider.Antigravity), other.HomeDir!, default).Chats);
        Files.CreateJunction(At(Command, "brain", Id(2)), At(Command, "brain", Id(1)));
        Assert.Single(Chats());
        Database(Command, Row(2, "Linked"));
        Assert.Empty(Read(Assert.Single(Chats())));
    }

    [Fact]
    public void ATextThatIsLockedIsCountedAndTheChatStays()
    {
        var file = Save(1, Asked(0, "Hello"));
        Database(Command, Row(1, "Greeting"), Row(2, "Other"));
        using var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
        var list = ChatFiles.List(account, default);
        Assert.Equal((2, 1), (list.Chats.Count, list.Unreadable));
    }

    [Fact]
    public void NothingIsWritten()
    {
        Save(1, Asked(0, "Hello"));
        Database(Command, Row(1));
        Dictionary<string, (long, DateTime)> Everything() => new DirectoryInfo(root).EnumerateFiles("*", SearchOption.AllDirectories).ToDictionary(f => f.FullName, f => (f.Length, f.LastWriteTimeUtc));
        var before = Everything();
        Read(Assert.Single(Chats()));
        Assert.Equal(before, Everything());
    }

    [Fact]
    public void OnlyWhatThePersonTypedIsAPrompt()
    {
        var steps = Steps(Asked(0, "What does </USER_REQUEST> mean?"), Line(1, "USER_INPUT", "Without tags"), Line(2, "USER_INPUT", "<USER_REQUEST>\nNot closed"), Asked(3, " "));
        Assert.Equal(["What does </USER_REQUEST> mean?", "Without tags", "Not closed"], steps.Select(s => s.Text));
        Assert.All(steps, s => Assert.Equal(StepKind.Prompt, s.Kind));
        Assert.Equal(new DateTimeOffset(2030, 5, 14, 10, 1, 0, TimeSpan.Zero), steps[1].At);
    }

    [Fact]
    public void AnAnswerIsItsThoughtsItsTextAndItsCommandsWithTheirResults()
    {
        var steps = Steps(
            Line(4, "PLANNER_RESPONSE", "I look.", ("thinking", "Hmm."), ("tool_calls", new[]
            {
                Call("run_command", new { WaitMsBeforeAsync = 500, CommandLine = "npm test", toolSummary = "Run the tests" }),
                Call("edit_file", new { Path = @"C:\work\a.ts", Target = "old\nlines\n", Replacement = "new" }),
                Call("write_file", new { Path = @"C:\work\b.ts", Content = "", Overwrite = true }),
                Call("read_file", new { Path = @"C:\work\c.ts", StartLine = 3 }),
            })),
            Done(5, "Command exited with code 1.\nOutput:\n2 failed"), Done(6, "Made 1 replacement"), Done(7, "Created file."), Done(8, "Command exited with code 0."));
        Assert.Equal(
        [
            (StepKind.Thinking, "", "Hmm.", "", false), (StepKind.Reply, "", "I look.", "", false),
            (StepKind.Command, "run_command", "npm test\nWaitMsBeforeAsync: 500\ntoolSummary: Run the tests", "5", false),
            (StepKind.Change, @"C:\work\a.ts", "- old\n- lines\n+ new", "6", false),
            (StepKind.Change, @"C:\work\b.ts", "", "7", false),
            (StepKind.Command, "read_file", "Path: C:\\work\\c.ts\nStartLine: 3", "8", false),
            (StepKind.Result, "", "Command exited with code 1.\nOutput:\n2 failed", "5", true),
            (StepKind.Result, "", "Made 1 replacement", "6", false), (StepKind.Result, "", "Created file.", "7", false),
            (StepKind.Result, "", "Command exited with code 0.", "8", false),
        ], steps.Select(s => (s.Kind, s.Name, s.Text, s.Call, s.Failed)));
        Assert.Equal([@"C:\work\b.ts", @"C:\work\a.ts"], MadeFilesTests.Of(steps));
    }

    [Theory]
    [InlineData("DONE", 1, false)]
    [InlineData(null, 1, false)]
    [InlineData("CANCELED", 0, true)]
    [InlineData("CANCELLED", 0, true)]
    [InlineData("INTERRUPTED", 0, true)]
    [InlineData("RUNNING", 0, false)]
    [InlineData("WAITING_FOR_USER", 0, false)]
    public void OnlyAChangeThatIsDoneMadeAFile(string? status, int made, bool failed)
    {
        var steps = Steps(Line(4, "PLANNER_RESPONSE", null, ("tool_calls", new[] { Call("edit_file", new { Path = @"C:\work\a.ts", Target = "a", Replacement = "b" }) })), Done(5, "The step", ("status", status)));
        Assert.Equal((made, failed), (MadeFilesTests.Of(steps).Length, steps[^1].Failed));
    }

    /// The question before a change is a part of the step, and can wait for the person.
    [Fact]
    public void AFileWasWrittenWhenItsStepWasCompleted()
    {
        static string Edit(int number, string file) => Line(number, "PLANNER_RESPONSE", null, ("tool_calls", new[] { Call("edit_file", new { Path = file, Target = "a", Replacement = "b" }) }));
        Save(1, Edit(1, @"C:\work\a.ts") + Line(2, "GENERIC", "Created At: 2030-05-14T10:02:00Z\nCompleted At: 2030-05-14T10:02:40Z\nMade 1 replacement")
            + Edit(3, @"C:\work\b.ts") + Line(4, "GENERIC", "Created At: 2030-05-14T10:04:00Z\nCompleted At: 2030-99-99\nMade 1 replacement"));
        var text = ChatFiles.Read(Assert.Single(Chats()), new Progress<double>(), default);
        Assert.Equal(["10:04:00", "10:02:40"], text.Made.Select(f => $"{f.Written:HH:mm:ss}"));
        Assert.Equal("10:02:00", $"{text.Steps[1].At:HH:mm:ss}");
    }

    [Fact]
    public void ACommandThatRunsOnOrFailsSaysSo()
    {
        var steps = Steps(
            Line(1, "GENERIC", "Created At: 2030-05-14T10:00:00+02:00\nTool is running as a background task", ("status", "RUNNING")),
            Done(2, "Encountered error: no such file", ("status", "ERROR"), ("error", "no such file")),
            Line(3, "GENERIC", null, ("status", "ERROR"), ("error", "refused")));
        Assert.Equal([("Tool is running as a background task", false), ("Encountered error: no such file", true), ("refused", true)], steps.Select(s => (s.Text, s.Failed)));
    }

    /// As a command has them that went on for a while.
    [Fact]
    public void TimesThatAreThereTwiceDoNotHideAFailure()
    {
        const string times = "Created At: 2030-05-14T10:00:00+02:00\nCompleted At: 2030-05-14T10:00:01+02:00\n";
        var steps = Steps(Done(1, times + "Command exited with code 1.\n\nFailed"), Done(2, times + "Command exited with code 0."), Done(3, "Created At: yesterday\nis what the file says"),
            Done(4, $"The tool's output was truncated.\n\nThe rest is in a file.\n{times}Command exited with code 2.\n\nFailed"), Done(5, "The tool's output was truncated.\n\nThe rest is in a file.\nCommand exited with code 0."));
        Assert.Equal([("Command exited with code 1.\n\nFailed", true), ("Command exited with code 0.", false), ("Created At: yesterday\nis what the file says", false),
            ("The tool's output was truncated.\n\nThe rest is in a file.\nCommand exited with code 2.\n\nFailed", true), ("The tool's output was truncated.\n\nThe rest is in a file.\nCommand exited with code 0.", false)], steps.Select(s => (s.Text, s.Failed)));
    }

    [Fact]
    public void ANameThatIsHalfACharacterDoesNotStopTheChat()
    {
        var steps = Steps(Line(0, "PLANNER_RESPONSE", null, ("tool_calls", new[] { Call("ask", new { odd = 1, rest = 2 }) })).Replace("\"odd\"", "\"\\ud83d\""), Done(1, "Done"));
        Assert.Equal("Done", steps[^1].Text);
        Assert.Contains("rest: 2", steps[0].Text);
    }

    [Fact]
    public void TheRestIsANoteAndLinesWithoutAMeaningArePassedOver()
    {
        var steps = Steps(Line(0, "SYSTEM_MESSAGE", "A task ended."), "{broken\n", "[1]\n", "{}\n", Line(1, "CHECKPOINT", "So far"), Line(2, "SOMETHING_NEW", "New"), Line(3, "SOMETHING_NEW"),
            Line(4, "PLANNER_RESPONSE", 5, ("tool_calls", "none"), ("media", 1)));
        Assert.Equal([(StepKind.Note, "Added by the app", "A task ended."), (StepKind.Note, "Shortened here", "So far"), (StepKind.Note, "Added by the app", "New"), (StepKind.Reply, "", "5")],
            steps.Select(s => (s.Kind, s.Name, s.Text)));
    }

    [Fact]
    public void AStepIsFoundAgainByItsPlaceWithItsWholeText()
    {
        var longer = new string('x', 5000);
        Save(1, Asked(0, "Go") + Line(1, "PLANNER_RESPONSE", null, ("tool_calls", new[] { Call("search_web", new { query = "a" }), Call("run_command", new { CommandLine = longer }) })) + Done(2, "one") + Done(3, longer));
        var chat = Assert.Single(Chats());
        var steps = Read(chat);
        Assert.Equal([0, 0, 1, 0, 0], steps.Select(s => s.Place.Part));
        Assert.Equal((true, true), (steps[2].IsCut, steps[4].IsCut));
        Assert.Equal(["Go", "query: a", longer, "one", longer], steps.Select(s => ChatFiles.Step(chat, s.Place)));
        Assert.All(steps, s => Assert.Equal(s.Place, ChatLink.To(chat, s.Place)!.PlaceIn(chat)));
    }

    [Fact]
    public void APictureIsOnlyReadFromWhereAntigravityKeepsThem()
    {
        static object Media(string path, string kind = "image/png") => new { mime_type = kind, uri = "file:///" + path.Replace('\\', '/').Replace(" ", "%20") };
        static string Made(string path, byte content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, [content]);
            return path;
        }
        var brain = At(Command, "brain", Id(1));
        var media = Path.Combine(Logs(brain), "media");
        var picture = Made(Path.Combine(media, "step 1.png"), 1);
        var linked = Path.Combine(Logs(At(Command, "brain", Id(2))), "media");
        Made(Path.Combine(root, "elsewhere", "a.png"), 2);
        Directory.CreateDirectory(Path.GetDirectoryName(linked)!);
        Files.CreateJunction(linked, Path.Combine(root, "elsewhere"));
        string[] refused =
        [
            Made(Path.Combine(root, "outside.png"), 3), Path.Combine(media, @"..\..\..\..\..\..\..\..\outside.png"), Path.Combine(media, "gone.png"),
            Made(Path.Combine(brain, "scratch", "work.png"), 4), Made(Path.Combine(media, "notes.txt"), 5), Made(Path.Combine(media, "deeper", "a.png"), 6), Path.Combine(linked, "a.png"),
        ];
        Save(1, Done(1, "Showing", ("media", refused.Select(r => Media(r)).Prepend(Media(picture)).Append(Media(picture, "video/mp4")))));
        var chat = Chats().Single(c => c.Id == Id(1));
        var steps = Read(chat);
        // The video isn't a picture.
        Assert.Equal(Enumerable.Repeat(StepKind.Picture, 1 + refused.Length).Prepend(StepKind.Result), steps.Select(s => s.Kind));
        Assert.Equal([1], ChatFiles.Picture(chat, steps[1].Place));
        Assert.All(steps.Where(s => s != steps[1]), s => Assert.Null(ChatFiles.Picture(chat, s.Place)));
    }
}
