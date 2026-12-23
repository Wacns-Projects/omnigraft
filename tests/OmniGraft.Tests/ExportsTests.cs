using System.IO.Compression;
using System.Text;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>The files are made up after public descriptions of the format.</summary>
public sealed class ExportsTests : IDisposable
{
    private const string First = "00000000-0000-4000-8000-000000000001", Second = "00000000-0000-4000-8000-000000000002", Start = "00000000-0000-4000-8000-000000000000";
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-exports-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> recycled = [];
    private readonly Exports exports;

    public ExportsTests()
    {
        Directory.CreateDirectory(root);
        exports = new(Path.Combine(root, "own"), recycled.Add);
    }

    public void Dispose() { if (Directory.Exists(root)) Files.DeleteTree(root); }

    private static object Said(string id, string sender, string text, int minute, string? after = null, params object[] parts) => after is null
        ? new { uuid = id, sender, text, content = parts, created_at = $"2030-05-14T10:{minute:00}:00Z" }
        : new { uuid = id, sender, text, content = parts, created_at = $"2030-05-14T10:{minute:00}:00Z", parent_message_uuid = after };
    private static object Chat(string id, string name, int minute, params object[] messages) =>
        new { uuid = id, name, created_at = "2030-05-14T10:00:00Z", updated_at = $"2030-05-14T10:{minute:00}:00Z", chat_messages = messages };

    private string Json(string name, params object[] chats) => Text(name, JsonSerializer.Serialize(chats));
    private string Text(string name, string text) { var file = Path.Combine(root, name); File.WriteAllText(file, text); return file; }
    private string Zip(string name, params (string Name, string Text)[] entries)
    {
        var file = Path.Combine(root, name);
        using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
        foreach (var (entry, text) in entries) using (var writer = new StreamWriter(zip.CreateEntry(entry).Open())) writer.Write(text);
        return file;
    }

    private IReadOnlyList<Chat> Open(params string[] files) => ChatFiles.List(exports.Open(files, default).Export, default).Chats;
    private static IReadOnlyList<ChatStep> Steps(Chat chat) => ChatFiles.Read(chat, new Progress<double>(), default).Steps;
    private string Refused(params string[] files)
    {
        var problem = Assert.Throws<GraftException>(() => exports.Open(files, default)).Message;
        Assert.Empty(exports.All());
        // Nothing half done stays.
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(root, "own", "exports")));
        return problem;
    }

    [Fact]
    public void ConversationsOfAZipAreReadWithoutTheRestOfIt()
    {
        var file = Zip("data.zip",
            ("users.json", "not even JSON"), ("__MACOSX/conversations.json", "nor this"),
            ("conversations-000.json", JsonSerializer.Serialize(new[] { Chat(First, "Trip", 5, Said("a", "human", "Where to?", 1), Said("b", "assistant", "Rome.", 2)) })),
            ("in/conversations-001.json", JsonSerializer.Serialize(new[] { Chat(Second, "", 9, Said("c", "human", "Cook\nsoup", 1)), Chat("odd/..\\name", "Odd", 3, Said("d", "human", "Hi", 1)) })));
        var before = File.ReadAllBytes(file);
        var (export, count) = exports.Open([file], default);
        Assert.Equal((3, true, Provider.Claude), (count, export.IsExport, export.Provider));
        var list = ChatFiles.List(export, default);
        Assert.Equal(0, list.Unreadable);
        // One without a name is called by its first prompt.
        Assert.Equal(["Cook soup", "Trip", "Odd"], list.Chats.Select(c => c.Title));
        Assert.Equal([(StepKind.Prompt, "Where to?"), (StepKind.Reply, "Rome.")], Steps(list.Chats[1]).Select(s => (s.Kind, s.Text)));
        Assert.Equal(DateTimeOffset.Parse("2030-05-14T10:05:00Z"), list.Chats[1].Last);
        Assert.All(list.Chats, c => Assert.StartsWith(export.HomeDir!, Path.GetFullPath(c.File)));
        Assert.Equal(before, File.ReadAllBytes(file));

        var hits = new List<ChatMatch>();
        ChatSearch.Find(list.Chats, "rome", m => { lock (hits) hits.Add(m); }, new Progress<double>(), default);
        Assert.Equal(First, Assert.Single(hits).Chat.Id);
    }

    [Fact]
    public void AnExportIsOnlyToRead()
    {
        var chat = Assert.Single(Open(Json("conversations.json", Chat(First, "Trip", 5, Said("a", "human", "Where to?", 1)))));
        Assert.Equal(ExportedChats.OnlyInTheExport, ChatResume.Of(chat).Refusal);
        Assert.False(KeptChats.CanKeep(chat));
        Assert.False(ChatSearch.HasHelpers(chat));
        Assert.Null(ChatResume.WhoLists([chat.Home])(chat));
        // The next start finds it again, and the file isn't needed any more.
        File.Delete(Path.Combine(root, "conversations.json"));
        var again = Assert.Single(new Exports(Path.Combine(root, "own")).All());
        Assert.Equal("Where to?", Assert.Single(Steps(Assert.Single(ChatFiles.List(again, default).Chats))).Text);
    }

    [Fact]
    public void EveryKindOfPartHasAStep()
    {
        var steps = Steps(Assert.Single(Open(Json("conversations.json", Chat(First, "All", 5,
            new { uuid = "a", sender = "human", text = "Look", created_at = "2030-05-14T10:01:00Z", attachments = new[] { new { file_name = "a.txt", extracted_content = "Its text" } }, files = new[] { new { file_name = "b.png" } } },
            Said("b", "assistant", "", 2, null,
                new { type = "thinking", thinking = "Hm" }, new { type = "tool_use", id = "t", name = "search", input = new { query = "x" } },
                new { type = "tool_result", tool_use_id = "t", is_error = true, content = new[] { new { type = "text", text = "Nothing" } } },
                new { type = "token_budget" }, new { type = "injected_prompt_block", text = "Be short" }, new { type = "text", text = "Done" }, new { type = "brand_new", text = "?" }))))));
        Assert.Equal(
        [
            (StepKind.Prompt, "", "Look"), (StepKind.Note, "a.txt", "Its text"), (StepKind.Note, "Not in the export: b.png", ""), (StepKind.Thinking, "", "Hm"), (StepKind.Command, "search", "query: x"),
            (StepKind.Result, "", "Nothing"), (StepKind.Note, "Added by the app", "Be short"), (StepKind.Reply, "", "Done"), (StepKind.Note, "brand_new", "?"),
        ], steps.Select(s => (s.Kind, s.Name, s.Text)));
        Assert.Equal(("t", "t", true), (steps[4].Call, steps[5].Call, steps[5].Failed));
    }

    [Fact]
    public void TheVersionUsedLastComesLast()
    {
        // The first prompt was edited, but the person went back and went on there.
        var steps = Steps(Assert.Single(Open(Json("conversations.json", Chat(First, "Edited", 9,
            Said("a", "human", "One", 1, Start), Said("a2", "assistant", "1", 2, "a"),
            Said("b", "human", "Two", 3, "a2"), Said("b2", "assistant", "2", 4, "b"),
            Said("c", "human", "Two again", 5, "a2"), Said("c2", "assistant", "2 again", 6, "c"),
            Said("d", "human", "Three", 8, "b2"), Said("d2", "assistant", "3", 9, "d"), Said("d3", "assistant", "3, otherwise", 10, "d"))))));
        Assert.Equal(["One", "1", "Two again", "2 again", "Two", "2", "Three", "3", "Another answer to the same prompt", "3, otherwise"], steps.Select(s => s.Text.Length > 0 ? s.Text : s.Name));
        Assert.Equal([Start, "a2", "a2", "b2"], steps.Where(s => s.Kind == StepKind.Prompt).Select(s => s.After));
    }

    [Fact]
    public void MessagesThatNameEachOtherAreNotLost()
    {
        var steps = Steps(Assert.Single(Open(Json("conversations.json", Chat(First, "Round", 9,
            Said("a", "human", "A", 1, "b"), Said("b", "assistant", "B", 2, "a"), Said("c", "human", "C", 3, "c"), Said("d", "human", "D", 4, "missing"))))));
        Assert.Equal(["A", "B", "C", "D"], steps.Select(s => s.Text).Order());
    }

    [Fact]
    public void HalfACharacterAndLineBreaksDoNoHarm()
    {
        var file = Text("conversations.json", "\uFEFF[\r\n {\"uuid\":\"" + First + "\",\"name\":\"Half\",\r\n \"chat_messages\":[\n{\"uuid\":\"a\",\n\"sender\":\"human\",\"text\":\"Broken \\ud83d here\\nnext\"},\n{\"uuid\":\"b\",\"sender\":\"assistant\",\"text\":\"Fine\"}]}]");
        var chat = Assert.Single(Open(file));
        Assert.Equal(3, File.ReadAllLines(chat.File).Length);
        var steps = Steps(chat);
        Assert.Contains("Broken", steps[0].Text);
        Assert.Equal("Fine", steps[1].Text);
    }

    [Fact]
    public void PartsOfOneExportAreOne()
    {
        var older = Json("one.json", Chat(First, "Older", 5, Said("a", "human", "Old", 1)));
        var newer = Json("two.json", Chat(First, "Newer", 9, Said("a", "human", "New", 1)), Chat(Second, "Other", 3, Said("b", "human", "Other", 1)));
        foreach (var files in new[] { new[] { older, newer }, [newer, older] }) Assert.Equal(["Newer", "Other"], Open(files).Select(c => c.Title));
        var names = exports.All().Select(a => a.Name).ToList();
        Assert.Equal(2, names.Distinct().Count());
    }

    [Fact]
    public void WhatIsNoExportIsRefusedWithTheReason()
    {
        const string none = "No conversations of claude.ai were found";
        Assert.Contains("export of ChatGPT", Refused(Text("gpt.json", """[{"id":"1","title":"Hi","mapping":{}}]""")));
        Assert.Contains("only lists the downloads", Refused(Text("manifest.json", """{"version":1,"data_files":[{"category":"conversations"}]}""")));
        Assert.Contains(none, Refused(Text("other.json", """{"a":1}""")));
        Assert.Contains(none, Refused(Text("empty.json", "")));
        Assert.Contains(none, Refused(Text("none.json", "[]")));
        Assert.Contains(none, Refused(Text("plain.txt", "PKnothing")));
        Assert.Contains(none, Refused(Zip("other.zip", ("users.json", "[]"))));
        Assert.Contains("couldn't be opened", Refused(Path.Combine(root, "missing.zip")));
        var whole = JsonSerializer.Serialize(new[] { Chat(First, "Trip", 5, Said("a", "human", "Where to?", 1)), Chat(Second, "Cut", 5, Said("b", "human", new string('x', 200_000), 1)) });
        Assert.Contains("damaged", Refused(Text("cut.json", whole[..^1000])));
    }

    [Fact]
    public void ACancelledOneLeavesNothing()
    {
        var file = Json("conversations.json", Chat(First, "Trip", 5, Said("a", "human", "Where to?", 1)));
        Assert.ThrowsAny<OperationCanceledException>(() => exports.Open([file], new(true)));
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(root, "own", "exports")));
    }

    [Fact]
    public void ClosingTakesOnlyTheRecords()
    {
        var file = Json("conversations.json", Chat(First, "Trip", 5, Said("a", "human", "Where to?", 1)));
        var export = exports.Open([file], default).Export;
        Assert.Throws<GraftException>(() => exports.Close(new() { Provider = Provider.Claude, Name = "work", DataDir = root, HomeDir = root }));
        Assert.Throws<GraftException>(() => exports.Close(new() { Provider = Provider.Claude, Name = "work", DataDir = root, HomeDir = root, IsExport = true }));
        Assert.Empty(recycled);
        exports.Close(export);
        Assert.Equal([export.HomeDir!], recycled);
        Assert.True(File.Exists(file));
    }
}
