using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32.SafeHandles;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>Deleting, restoring and copying made-up sessions of Kimi Code and Grok Build.</summary>
public sealed class SessionChangesTests : IDisposable
{
    private const string Kimis = "wd_shop_a30e31346f13", Groks = "C%3A%5Cwork%5Cshop";
    private static readonly DateTime Then = new(2026, 12, 20, 11, 0, 0, DateTimeKind.Utc);
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-sessions-" + Guid.NewGuid().ToString("N"));
    private readonly DeletedChats deleted;
    private readonly ChatCopies copies;
    private readonly List<string> asked = [], recycled = [];
    /// What is said to each question whether a session is closed, by how many came before.
    private Func<int, bool> isClosed = _ => true;

    public SessionChangesTests()
    {
        Directory.CreateDirectory(root);
        string? Ask(Provider app, string home, IReadOnlyList<string> ids) { asked.Add($"{app} {string.Join(' ', ids)}"); return isClosed(asked.Count - 1) ? null : $"Close {app} everywhere first."; }
        deleted = new(Path.Combine(root, "own"), new(Path.Combine(root, "own"), _ => { }), recycled.Add, _ => false, whyNotClosed: Ask);
        copies = new(whyNotClosed: Ask);
    }
    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Files.DeleteTree(root);
    }

    public static TheoryData<Provider> Both => [Provider.Kimi, Provider.Grok];

    private static string Id(Provider app, int number) => (app == Provider.Kimi ? "session_" : "") + $"00000000-0000-4000-8000-{number:000000000000}";
    private Account Home(Provider app, string name)
    {
        var home = Path.Combine(root, name);
        Directory.CreateDirectory(home);
        return new() { Provider = app, Name = name, DataDir = Path.Combine(root, name + "-data"), HomeDir = home };
    }
    private static string Write(string file, params object[] lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, string.Concat(lines.Select(l => (l as string ?? JsonSerializer.Serialize(l)) + "\n")));
        File.SetLastWriteTimeUtc(file, Then);
        return file;
    }
    private static string Folder(Account of, int id = 1, string? group = null) => Path.Combine(of.HomeDir!, "sessions", group ?? (of.Provider == Provider.Kimi ? Kimis : Groks), Id(of.Provider, id));
    private static string Record(Account of, int id = 1) => Path.Combine(Folder(of, id), of.Provider == Provider.Kimi ? @"agents\main\wire.jsonl" : "updates.jsonl");
    private static string About(Account of, int id = 1) => Path.Combine(Folder(of, id), of.Provider == Provider.Kimi ? "state.json" : "summary.json");

    private static Chat Save(Account of, int id = 1)
    {
        var folder = Folder(of, id);
        if (of.Provider == Provider.Kimi)
        {
            var message = new { type = "context.append_message", agentId = "main", time = 1_900_000_000_000, message = new { role = "user", content = new[] { new { type = "text", text = "Fix it" } }, origin = new { kind = "user" } } };
            Write(Record(of, id), new { type = "metadata", protocol_version = "1.5" }, message);
            Write(Path.Combine(folder, @"agents\agent-0\wire.jsonl"), new { type = "metadata", protocol_version = "1.5" });
            Write(Path.Combine(folder, @"agents\main\blobs\ab"), "picture");
            Write(Path.Combine(folder, @"logs\kimi.log"), "log");
            Write(Path.Combine(folder, "upcoming-goals.json"), "{}");
            Write(About(of, id), new
            {
                version = 2, id = Id(of.Provider, id), title = $"Fix {id}", createdAt = 1_900_000_000_000, updatedAt = 1_900_000_600_000, cwd = "C:/work/shop", archived = true, archivedAt = 1_900_000_700_000, big = 12345678901234567,
                agents = new Dictionary<string, object> { ["main"] = new { homedir = folder.Replace('\\', '/') + "/agents/main", type = "main" }, ["agent-0"] = new { homedir = folder.Replace('\\', '/') + "/agents/agent-0", type = "sub", parentAgentId = "main" } },
                custom = new { goal = "Win", color = "red" }, snapshot = new { organizationInstructions = (string?)null },
            });
        }
        else
        {
            Write(Record(of, id), new { timestamp = 1_900_000_000, method = "session/update", @params = new { sessionId = Id(of.Provider, id), update = new { sessionUpdate = "user_message_chunk", content = new { type = "text", text = "Fix it" } } } });
            Write(Path.Combine(folder, "usage.json"), "{}");
            Write(Path.Combine(folder, @"terminal\1.log"), "log");
            Summary(of, id, null);
        }
        Directory.CreateDirectory(Path.Combine(folder, "empty"));
        return One(of, id);
    }
    private static void Summary(Account of, int id, string? kind, int parent = 1) => Write(About(of, id), new { info = new { id = Id(of.Provider, id), cwd = @"C:\work\shop" }, generated_title = $"Fix {id}", num_messages = 2, updated_at = "2030-05-14T11:30:00Z", session_kind = kind, parent_session_id = kind is null ? null : Id(of.Provider, parent) });
    private static void Helper(Account of, int by, int id)
    {
        Save(of, id);
        Summary(of, id, "subagent", by);
        Name(of, by, id);
    }
    private static void Name(Account of, int by, int id) => Write(Path.Combine(Folder(of, by), "subagents", $"{id}", "meta.json"), new { child_session_id = Id(of.Provider, id) });

    private static Chat One(Account of, int id = 1) => ChatFiles.List(of, default).Chats.Single(c => c.Id == Id(of.Provider, id));
    /// Every file and folder of the accounts, with text and time.
    private Dictionary<string, string> All(params Account[] of) => of.SelectMany(a => Directory.EnumerateFileSystemEntries(a.HomeDir!, "*", SearchOption.AllDirectories))
        .ToDictionary(f => Path.GetRelativePath(root, f), f => Directory.Exists(f) ? "folder" : $"{File.ReadAllText(f)} {File.GetLastWriteTimeUtc(f):o} {File.GetAttributes(f).HasFlag(FileAttributes.ReadOnly)}");
    private static string Texts(Dictionary<string, string> all) => string.Join("\n", all.OrderBy(f => f.Key).Select(f => f.Key + System.Text.RegularExpressions.Regex.Split(f.Value, "20[0-9][0-9]-")[0]));
    private void Delete(Chat chat) => deleted.Delete(chat, [chat.Home], default);
    private Chat Gone(Account of) => Assert.Single(deleted.List([of]));

    /// Why it wasn't deleted, when all is as it was and nothing is kept of it.
    private string Refused(Chat chat)
    {
        var before = All(chat.Home);
        var problem = Assert.Throws<GraftException>(() => Delete(chat)).Message;
        Assert.Equal(before, All(chat.Home));
        Assert.Empty(deleted.List([chat.Home]));
        var place = Path.Combine(root, "own", "deleted");
        Assert.False(Directory.Exists(place) && Directory.EnumerateFileSystemEntries(place).Any());
        return problem;
    }

    [Theory, MemberData(nameof(Both))]
    public void A_deleted_session_comes_back_as_it_was(Provider app)
    {
        var home = Home(app, "home");
        var chat = Save(home);
        Save(home, 2);
        Write(Path.Combine(home.HomeDir!, "config.toml"), "mine");
        File.SetAttributes(About(home), FileAttributes.ReadOnly);
        var before = All(home);
        Assert.True(DeletedChats.CanDelete(chat));
        Delete(chat);
        Assert.False(Directory.Exists(Folder(home)));
        Assert.Equal(before.Where(f => !f.Key.Contains(Id(app, 1))), All(home));
        Assert.All(asked, a => Assert.Equal($"{app} {Id(app, 1)}", a));
        var gone = Gone(home);
        Assert.Equal((chat.Id, "Fix 1", chat.File, chat.Size, true), (gone.Id, gone.Title, gone.File, gone.Size, gone.Deleted!.IsWhole));
        Assert.False(DeletedChats.CanDelete(gone));
        deleted.Restore(gone, default);
        Assert.Equal(Texts(before), Texts(All(home)));
        // Grok can be set to delete old ones by the time of their files.
        Assert.Equal(app == Provider.Kimi, File.GetLastWriteTimeUtc(Record(home)) == Then);
        Assert.Empty(deleted.List([home]));
        Assert.Equal("Fix 1", One(home).Title);
    }

    [Fact]
    public void The_helpers_of_a_Grok_session_go_with_it_and_no_others()
    {
        var home = Home(Provider.Grok, "home");
        Save(home);
        Save(home, 2);
        Helper(home, 1, 11);
        // One that a helper started.
        Helper(home, 11, 12);
        // One that another session names too, one that is no helper, and one of another.
        Helper(home, 1, 13);
        Name(home, 2, 13);
        Save(home, 14);
        Name(home, 1, 14);
        Helper(home, 2, 15);
        Name(home, 1, 99);
        var before = All(home);
        Delete(One(home));
        Assert.Equal([2, 13, 14, 15], Enumerable.Range(1, 20).Where(i => Directory.Exists(Folder(home, i))));
        Assert.Equal($"Grok {Id(Provider.Grok, 1)} {Id(Provider.Grok, 11)} {Id(Provider.Grok, 12)}", asked[0]);
        deleted.Restore(Gone(home), default);
        Assert.Equal(Texts(before), Texts(All(home)));
    }

    /// Grok's own copy of a session has the lines about its helpers, and not the folder that names them.
    [Fact]
    public void A_helper_that_a_copy_of_the_session_shows_stays()
    {
        var home = Home(Provider.Grok, "home");
        Save(home);
        Helper(home, 1, 11);
        Helper(home, 1, 12);
        Save(home, 2);
        File.AppendAllText(Record(home, 2), JsonSerializer.Serialize(new { method = "session/update", @params = new { sessionId = Id(Provider.Grok, 2), update = new { sessionUpdate = "subagent_spawned", child_session_id = Id(Provider.Grok, 11) } } }) + "\n");
        // One that only speaks of it.
        File.AppendAllText(Record(home, 2), JsonSerializer.Serialize(new { text = Id(Provider.Grok, 12) }) + "\n");
        Delete(One(home));
        Assert.Equal([2, 11], Enumerable.Range(1, 20).Where(i => Directory.Exists(Folder(home, i))));
    }

    /// Asked before anything is read, once it is copied, and when nobody can write to it any more.
    [Theory, CombinatorialSessions(3)]
    public void One_that_is_open_or_is_opened_meanwhile_stays(Provider app, int after)
    {
        var chat = Save(Home(app, "home"));
        isClosed = n => n < after;
        Assert.Equal($"OmniGraft can't be sure that this conversation is closed in {app}, so nothing was done. Close {app} everywhere first.", Refused(chat));
        Assert.Equal(after + 1, asked.Count);
    }

    [Theory, CombinatorialSessions(2)]
    public void What_a_program_adds_meanwhile_is_never_lost(Provider app, int after)
    {
        var home = Home(app, "home");
        var chat = Save(home);
        isClosed = n => { if (n == after + 1) Write(Path.Combine(Folder(home), "new.txt"), "new"); return true; };
        Assert.Contains("changed while it was being deleted", Assert.Throws<GraftException>(() => Delete(chat)).Message);
        Assert.Equal("new\n", File.ReadAllText(Path.Combine(Folder(home), "new.txt")));
        Assert.Equal("Fix 1", One(home).Title);
        Assert.True(File.Exists(Record(home)) && Directory.Exists(Path.Combine(Folder(home), "empty")));
        Assert.Empty(deleted.List([home]));
    }

    [Theory, MemberData(nameof(Both))]
    public void One_with_a_file_that_is_held_stays_whole(Provider app)
    {
        var home = Home(app, "home");
        var chat = Save(home);
        var before = Texts(All(home));
        // The last one that would go, and one that can still be read.
        foreach (var file in new[] { About(home), Record(home) })
        {
            using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
                Assert.Contains("Another program uses this conversation", Assert.Throws<GraftException>(() => Delete(chat)).Message);
            Assert.Equal(before, Texts(All(home)));
            Assert.Empty(deleted.List([home]));
        }
    }

    [Theory, MemberData(nameof(Both))]
    public void With_too_little_room_nothing_is_begun(Provider app)
    {
        var home = Home(app, "home");
        var chat = Save(home);
        Huge(Path.Combine(Folder(home), "huge"));
        Assert.Contains("too little room", Assert.Throws<GraftException>(() => Delete(chat)).Message);
        Assert.True(File.Exists(Record(home)));
        var other = Home(app, "other");
        if (app == Provider.Kimi) Assert.Contains("too little room", Assert.Throws<GraftException>(() => copies.Copy(chat, other, default)).Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(other.HomeDir!));
    }

    [Theory, MemberData(nameof(Both))]
    public void Links_are_not_followed(Provider app)
    {
        var home = Home(app, "home");
        var chat = Save(home);
        var outside = Path.Combine(root, "outside");
        Write(Path.Combine(outside, "a.txt"), "mine");
        var link = Path.Combine(Folder(home), "linked");
        Files.CreateJunction(link, outside);
        Assert.Contains("link to another place", Assert.Throws<GraftException>(() => Delete(chat)).Message);
        if (app == Provider.Kimi) Assert.Contains("link to another place", Assert.Throws<GraftException>(() => copies.Copy(chat, Home(app, "other"), default)).Message);
        Directory.Delete(link);
        Delete(chat);
        // The folder of the project became one since.
        var project = Path.GetDirectoryName(Folder(home))!;
        Directory.Delete(project);
        Files.CreateJunction(project, outside);
        Assert.Contains("link to another place", Assert.Throws<GraftException>(() => deleted.Restore(Gone(home), default)).Message);
        Directory.Delete(project);
        Assert.Equal(["a.txt"], Directory.EnumerateFileSystemEntries(outside).Select(Path.GetFileName));
        deleted.Restore(Gone(home), default);
        Assert.Equal("Fix 1", One(home).Title);
    }

    [Theory, MemberData(nameof(Both))]
    public void Restoring_never_writes_over_what_is_newer(Provider app)
    {
        var home = Home(app, "home");
        var chat = Save(home);
        var (record, about) = (File.ReadAllText(Record(home)), File.ReadAllText(About(home)));
        Delete(chat);
        // The app has it open again, or that isn't known.
        Write(Record(home), "{}");
        isClosed = _ => false;
        Assert.Contains("closed in", Assert.Throws<GraftException>(() => deleted.Restore(Gone(home), default)).Message);
        isClosed = _ => true;
        Assert.Contains("has other content", Assert.Throws<GraftException>(() => deleted.Restore(Gone(home), default)).Message);
        Assert.Equal("{}\n", File.ReadAllText(Record(home)));
        Assert.False(File.Exists(About(home)));
        // The same one went on.
        File.WriteAllText(Record(home), record + "{}\n");
        File.WriteAllText(About(home), about.Replace("Fix 1", "Newer"));
        var place = Gone(home).Deleted!.Place;
        // The file about it was written anew, and what it said before is kept.
        var said = Assert.Throws<GraftException>(() => deleted.Restore(Gone(home), default)).Message;
        Assert.Equal($"The conversation is back. One of its files was written anew since and stayed as now. What was deleted of it is in {Path.Combine(place, "older")}. Show > Deleted has it too, until you delete it for good.", said);
        var older = Path.Combine(place, "older", Path.GetRelativePath(home.HomeDir!, About(home)));
        Assert.Equal(about, File.ReadAllText(older));
        Assert.Equal([Path.Combine(place, "deletion.json"), older], Directory.EnumerateFiles(place, "*", SearchOption.AllDirectories).Order());
        // It is listed, and can only be deleted for good.
        var left = Gone(home);
        Assert.Equal((new Deletion(place, left.Deleted!.At, true, Path.Combine(place, "older")), new FileInfo(older).Length, "Fix 1"), (left.Deleted, left.Size, left.Title));
        var now = All(home);
        Assert.Contains("is back already", Assert.Throws<GraftException>(() => deleted.Restore(left, default)).Message);
        Assert.Contains("is back already", Assert.Throws<GraftException>(() => deleted.Complete(left, [home])).Message);
        Assert.Empty(recycled);
        deleted.Forget([left]);
        Assert.Equal([place], recycled);
        Assert.Equal(now, All(home));
        Assert.Equal(record + "{}\n", File.ReadAllText(Record(home)));
        Assert.Equal("Newer", One(home).Title);
        Assert.True(Directory.EnumerateFiles(Folder(home), "*", SearchOption.AllDirectories).Count() > 2);
    }

    [Theory, MemberData(nameof(Both))]
    public void One_that_is_in_another_project_now_is_not_put_beside_it(Provider app)
    {
        var home = Home(app, "home");
        Delete(Save(home));
        var other = Folder(home, 1, "wd_other_0123456789ab");
        Directory.CreateDirectory(other);
        Assert.Contains("Another folder of this account", Assert.Throws<GraftException>(() => deleted.Restore(Gone(home), default)).Message);
        Assert.False(Directory.Exists(Folder(home)));
        Directory.Delete(other);
        deleted.Restore(Gone(home), default);
        Assert.True(File.Exists(About(home)));
    }

    /// The PC stopped when only the last file was still there.
    [Theory, MemberData(nameof(Both))]
    public void An_interrupted_one_is_finished_or_put_back(Provider app)
    {
        var home = Home(app, "home");
        var chat = Save(home);
        var (before, about) = (Texts(All(home)), File.ReadAllText(About(home)));
        void Interrupt()
        {
            Delete(chat);
            var index = Path.Combine(Gone(home).Deleted!.Place, "deletion.json");
            File.WriteAllText(index, File.ReadAllText(index).Replace("\"Deleted\"", "\"Removing\""));
            Write(About(home), about.TrimEnd('\n'));
            Assert.False(Gone(home).Deleted!.IsWhole);
        }
        Interrupt();
        isClosed = _ => false;
        Assert.Contains("closed in", Assert.Throws<GraftException>(() => deleted.Complete(Gone(home), [home])).Message);
        Assert.True(File.Exists(About(home)));
        isClosed = _ => true;
        deleted.Restore(Gone(home), default);
        Assert.Equal(before, Texts(All(home)));
        Interrupt();
        deleted.Complete(Gone(home), [home]);
        Assert.False(File.Exists(About(home)));
        Assert.True(Gone(home).Deleted!.IsWhole);
    }

    /// The PC stopped when the helpers of the record were gone, and the app began new ones.
    [Theory, MemberData(nameof(Both))]
    public void What_was_written_anew_meanwhile_stays_and_so_does_what_was_there(Provider app)
    {
        var home = Home(app, "home");
        var chat = Save(home);
        var (record, side) = (File.ReadAllText(Record(home)), Path.Combine(Folder(home), app == Provider.Kimi ? @"agents\agent-0\wire.jsonl" : "usage.json"));
        var old = File.ReadAllText(side);
        Delete(chat);
        Write(Record(home), record + "{}");
        Write(side, "anew");
        var place = Gone(home).Deleted!.Place;
        Assert.Contains(Path.Combine(place, "older"), Assert.Throws<GraftException>(() => deleted.Restore(Gone(home), default)).Message);
        Assert.Equal(("anew\n", old), (File.ReadAllText(side), File.ReadAllText(Path.Combine(place, "older", Path.GetRelativePath(home.HomeDir!, side)))));
        Assert.True(File.Exists(About(home)));
        Assert.Equal(Path.Combine(place, "older"), Gone(home).Deleted!.Older);
        // With the account it goes too.
        deleted.ForgetAll(home);
        Assert.Equal([place], recycled);
    }

    [Theory, MemberData(nameof(Both))]
    public void Only_what_is_sure_is_offered(Provider app)
    {
        var chat = Save(Home(app, "home"));
        Assert.Equal((true, app == Provider.Kimi, false, false, false), (DeletedChats.CanDelete(chat), ChatCopies.CanCopy(chat), ChatPackages.CanPack(chat), KeptChats.CanKeep(chat), ChatCopies.CanShow(chat)));
        Assert.False(DeletedChats.CanDelete(chat with { File = Path.Combine(chat.Home.HomeDir!, "sessions", "wire.jsonl") }));
        Assert.False(DeletedChats.CanDelete(chat with { Id = Id(app, 2) }));
        Assert.Throws<GraftException>(() => copies.Copy(chat with { Home = Home(Provider.Grok, "grok") }, Home(Provider.Grok, "other"), default));
    }

    private static readonly string Copied = "session_f35510c4-fe47-4b4f-96ff-feff70f1ab18";

    [Fact]
    public void A_copy_for_another_account_has_its_own_ID_everywhere()
    {
        var (home, other) = (Home(Provider.Kimi, "home"), Home(Provider.Kimi, "other"));
        var chat = Save(home);
        File.SetAttributes(Record(home), FileAttributes.ReadOnly);
        var before = All(home);
        Assert.Equal(1, copies.CopyAll([chat], other, default));
        Assert.Equal(before, All(home));
        var folder = Path.Combine(other.HomeDir!, "sessions", Kimis, Copied);
        Assert.Equal([@"agents\agent-0\wire.jsonl", @"agents\main\blobs\ab", @"agents\main\wire.jsonl", "state.json"], Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f)).Order());
        var about = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "state.json")))!;
        Assert.Equal((Copied, chat.Id, false, "Fix 1", 12345678901234567, 1_900_000_600_000), ((string?)about["id"], (string?)about["forkedFrom"], (bool)about["archived"]!, (string?)about["title"], (long)about["big"]!, (long)about["updatedAt"]!));
        Assert.True(about["archivedAt"] is null && about["snapshot"] is null && about["custom"]!["goal"] is null && (string?)about["custom"]!["color"] == "red");
        Assert.InRange((long)about["createdAt"]!, DateTimeOffset.UtcNow.AddMinutes(-5).ToUnixTimeMilliseconds(), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        foreach (var agent in new[] { "main", "agent-0" })
        {
            Assert.Equal($"{folder}/agents/{agent}".Replace('\\', '/'), (string?)about["agents"]![agent]!["homedir"]);
            var (old, copy) = (File.ReadAllLines(Path.Combine(Folder(home), "agents", agent, "wire.jsonl")), File.ReadAllLines(Path.Combine(folder, "agents", agent, "wire.jsonl")));
            Assert.Equal(old, copy[..^1]);
            Assert.StartsWith($$"""{"type":"forked","agentId":"{{agent}}","time":""", copy[^1]);
        }
        // Of the old ID, only where it came from is left.
        Assert.Single(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).SelectMany(File.ReadAllLines).SelectMany(l => l.Split(chat.Id).Skip(1)));
        var copied = Assert.Single(ChatFiles.List(other, default).Chats);
        Assert.Equal((Copied, "Fix 1", false), (copied.Id, copied.Title, copied.Archived));
        Assert.Equal(["sessions"], Directory.EnumerateFileSystemEntries(other.HomeDir!).Select(Path.GetFileName));

        var after = All(home, other);
        Assert.Contains("already has this conversation", Assert.Throws<GraftException>(() => copies.Copy(chat, other, default)).Message);
        Assert.Contains("already has this conversation", Assert.Throws<GraftException>(() => copies.Copy(copied, home, default)).Message);
        Assert.Equal(after, All(home, other));
    }

    private static string Organized(string text) => $"# Organization Instructions\n\nCRITICAL: The following are organization-level instructions.\n\n<organizationInstructions>\n{text}\n</organizationInstructions>";
    private static string Prompt(string type, string prompt) => JsonSerializer.Serialize(new { type, agentId = "main", systemPrompt = prompt, time = 1_900_000_000_001 });
    private static void Instruct(Account of, string? text) => File.WriteAllText(About(of), File.ReadAllText(About(of)).Replace("\"organizationInstructions\":null", "\"organizationInstructions\":" + JsonSerializer.Serialize(text)));

    [Fact]
    public void A_copy_takes_along_neither_instructions_of_the_organization_nor_rights()
    {
        var (home, other) = (Home(Provider.Kimi, "home"), Home(Provider.Kimi, "other"));
        var chat = Save(home);
        Instruct(home, "Say <b> & only our words\n");
        var told = Organized("Say &lt;b&gt; &amp; only our words");
        string[] before =
        [
            Prompt("profile.bind", told + "\n\nYou are Kimi, ü."), Prompt("config.update", "You are Kimi.\n\n" + told), Prompt("llm.request", $"One.\n\n{told}\n\nTwo."), Prompt("profile.bind", "Plain  prompt"),
            """{"type":"permission.set_mode","agentId":"main","mode":"yolo","time":12345678901234567}""",
            """{"type":"permission.record_approval_result","agentId":"main","turnId":1,"toolCallId":"a","toolName":"Bash","action":"run command","sessionApprovalRule":"Bash(rm *)","result":{"decision":"approved","scope":"session"},"time":2}""",
            """{"type":"auto_review.ancestry_recorded","agentId":"main","authorization":[{"text":"Do all"}],"callDecisions":{"a":{"decision":"approved"}},"time":3}""",
            """{"type": "context.append_message", "text": "scope session, yolo"}""",
        ];
        File.AppendAllText(Record(home), string.Concat(before.Select(l => l + "\n")));
        // One that the session doesn't name any more.
        Write(Path.Combine(Folder(home), @"agents\agent-9\wire.jsonl"), new { type = "metadata", protocol_version = "1.5" }, Prompt("profile.bind", told));
        var all = All(home);
        copies.Copy(chat, other, default);
        Assert.Equal(all, All(home));
        var folder = Path.Combine(other.HomeDir!, "sessions", Kimis, Copied);
        var lines = File.ReadAllLines(Path.Combine(folder, @"agents\main\wire.jsonl"));
        // Two from before, and the one that says it is a copy.
        Assert.Equal(before.Length + 3, lines.Length);
        lines = lines[2..^1];
        Assert.Equal(["You are Kimi, ü.", "You are Kimi.\n\n", "One.\n\nTwo.", "Plain  prompt"], lines[..4].Select(l => (string?)JsonNode.Parse(l)!["systemPrompt"]));
        Assert.Equal("""{"type":"permission.set_mode","agentId":"main","mode":"manual","time":12345678901234567}""", lines[4]);
        Assert.Equal("""{"type":"permission.record_approval_result","agentId":"main","turnId":1,"toolCallId":"a","toolName":"Bash","action":"run command","result":{"decision":"approved"},"time":2}""", lines[5]);
        Assert.Equal("""{"type":"auto_review.ancestry_recorded","agentId":"main","authorization":[],"callDecisions":{},"time":3}""", lines[6]);
        Assert.Equal((before[3], before[7]), (lines[3], lines[7]));
        Assert.False(Directory.Exists(Path.Combine(folder, "agents", "agent-9")));
        Assert.DoesNotContain(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories), f => File.ReadAllText(f).Contains("only our words") || f.EndsWith(".tmp"));
    }

    public static TheoryData<string?, string, string> Unsure => new()
    {
        // The instructions are there in a form that isn't known, or not where they should be.
        { "Only our words", Prompt("profile.bind", "You are Kimi. Only our words"), "An organization" },
        { "Only our words", Prompt("profile.bind", "You are Kimi."), "An organization" },
        { "Only our words", Prompt("profile.bind", Organized("Only our words") + " Only our words"), "An organization" },
        { null, Prompt("profile.bind", "<organizationInstructions>\nOther\n</organizationInstructions>"), "An organization" },
        { null, Prompt("config.update", "# Organization Instructions"), "An organization" },
        // Lines that nobody knows here.
        { null, """{"type":"permission.grant","rule":"Bash"}""", "Another version" },
        { null, """{"type":"metadata","protocol_version":"1.6"}""", "Another version" },
        { null, """{"type":"permission.record_approval_result","result":"approved"}""", "Another version" },
        { null, """{"type":"turn.ended","type":"permission.set_mode","mode":"yolo"}""", "Another version" },
        { null, """{"type":"profile.bind","systemPrompt":["a"]}""", "Another version" },
        { null, "{\"type\":", "Another version" },
    };

    [Theory, MemberData(nameof(Unsure))]
    public void What_can_not_surely_be_left_out_is_not_copied(string? told, string line, string why)
    {
        var (home, other) = (Home(Provider.Kimi, "home"), Home(Provider.Kimi, "other"));
        var chat = Save(home);
        if (told is not null) Instruct(home, told);
        File.AppendAllText(Record(home), line + "\n");
        Assert.Contains(why, Assert.Throws<GraftException>(() => copies.Copy(chat, other, default)).Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(other.HomeDir!));
    }

    [Fact]
    public void A_project_has_the_folder_that_Kimi_gives_it()
    {
        Assert.Equal(Kimis, KimiCopy.GroupOf(@"C:\work\shop\"));
        Assert.Equal("wd_mein-b-ro-neu_3b6ae8e2d10c", KimiCopy.GroupOf("C:/Work/Mein  Büro (neu)"));
        Assert.StartsWith("wd_workspace_", KimiCopy.GroupOf("C:/work/ü"));
        Assert.StartsWith("wd_" + new string('a', 40) + "_", KimiCopy.GroupOf("C:/" + new string('a', 50)));
    }

    [Theory]
    [InlineData("\"version\":2", "\"version\":3", "Another version")]
    [InlineData("\"id\":\"session_0", "\"id\":\"session_1", "Another version")]
    [InlineData("\"agent-0\":", "\"../agent-0\":", "Another version")]
    [InlineData("\"agent-0\":", "\"agent-7\":", "isn't whole")]
    [InlineData("\"cwd\":\"C:/work/shop\"", "\"cwd\":\"C:/work/shop/part\"", "under a project")]
    [InlineData("\"version\":2", "\"version\":2,\"environmentId\":\"cloud\"", "under a project")]
    [InlineData("\"version\":2", "\"version\":2,\"version\":2", "Another version")]
    public void One_that_Kimi_would_not_find_again_is_not_copied(string old, string now, string why)
    {
        var (home, other) = (Home(Provider.Kimi, "home"), Home(Provider.Kimi, "other"));
        var chat = Save(home);
        File.WriteAllText(About(home), File.ReadAllText(About(home)).Replace(old, now));
        Assert.Contains(why, Assert.Throws<GraftException>(() => copies.Copy(chat, other, default)).Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(other.HomeDir!));
    }

    [Fact]
    public void A_copy_that_fails_leaves_nothing_behind()
    {
        var (home, other) = (Home(Provider.Kimi, "home"), Home(Provider.Kimi, "other"));
        var chat = Save(home);
        void Fails(string why, Action? act = null)
        {
            asked.Clear();
            act ??= () => copies.Copy(chat, other, default);
            Assert.Contains(why, Assert.Throws<GraftException>(act).Message);
            Assert.Empty(Directory.EnumerateFileSystemEntries(other.HomeDir!));
        }
        // Open, opened meanwhile, and written to meanwhile.
        isClosed = _ => false;
        Fails("closed in Kimi");
        isClosed = n => n == 0;
        Fails("closed in Kimi");
        var before = File.ReadAllText(Record(home));
        isClosed = n => { if (n == 1) File.AppendAllText(Record(home), "{\"type\":\"context.clear\"}\n"); return true; };
        Fails("changed while it was being copied");
        isClosed = n => { if (n == 1) Write(Path.Combine(Folder(home), "agents", "main", "more"), "new"); return true; };
        Fails("changed while it was being copied");
        // A line that Kimi is still writing.
        File.WriteAllText(Record(home), before.TrimEnd('\n'));
        isClosed = _ => true;
        Fails("isn't whole");
        File.WriteAllText(Record(home), before);
        using (new FileStream(Path.Combine(Folder(home), "agents", "main", "blobs", "ab"), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Fails("Another program uses this conversation");
        using (var stop = new CancellationTokenSource())
        {
            isClosed = _ => { stop.Cancel(); return true; };
            Assert.Throws<OperationCanceledException>(() => copies.Copy(chat, other, stop.Token));
            Assert.Empty(Directory.EnumerateFileSystemEntries(other.HomeDir!));
        }
        isClosed = _ => true;
        copies.Copy(chat, other, default);
        Assert.Single(ChatFiles.List(other, default).Chats);
    }

    [Fact]
    public void A_copy_is_not_written_through_a_link()
    {
        var (home, other) = (Home(Provider.Kimi, "home"), Home(Provider.Kimi, "other"));
        var chat = Save(home);
        var outside = Directory.CreateDirectory(Path.Combine(root, "outside")).FullName;
        Files.CreateJunction(Path.Combine(other.HomeDir!, "sessions"), outside);
        Assert.Contains("link to another place", Assert.Throws<GraftException>(() => copies.Copy(chat, other, default)).Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(outside));
    }

    [Fact]
    public void Kimi_makes_a_copy_first_and_says_its_ID()
    {
        var home = Home(Provider.Kimi, "home");
        IReadOnlyList<string> ran = [];
        string? Begin(int code, string said) => KimiFork.Begin(home, Id(Provider.Kimi, 1), (_, arguments) => { ran = arguments; return (code, said); }, out var its) is var made && its == code ? made : "?";
        Assert.Equal(Id(Provider.Kimi, 2), Begin(0, $"A new version is there.\r\nForked to {Id(Provider.Kimi, 2)} (\"Fork: Fix it\") in 12ms\r\n"));
        Assert.Equal(["fork", Id(Provider.Kimi, 1)], ran);
        Assert.Null(Begin(1, ""));
        foreach (var said in new[] { "", "Forked", $"Forked to {Id(Provider.Kimi, 1)} in 1ms", $"Forked to {Id(Provider.Kimi, 2)}0 in 1ms", $"(\"Forked to {Id(Provider.Kimi, 2)}\")", "Forked to --yolo in 1ms" })
            Assert.Contains("didn't say", Assert.Throws<GraftException>(() => Begin(0, said)).Message);
    }

    /// A file that says it is larger than any disk, and takes no room.
    private static void Huge(string file)
    {
        using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.ReadWrite);
        Assert.True(DeviceIoControl(stream.SafeFileHandle, 0x900C4, 0, 0, 0, 0, out _, 0));
        stream.SetLength(15L << 40);
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle file, uint code, nint input, int inputSize, nint output, int outputSize, out int returned, nint overlapped);

    /// Both apps with each number below this one.
    private sealed class CombinatorialSessionsAttribute(int count) : Xunit.Sdk.DataAttribute
    {
        public override IEnumerable<object[]> GetData(System.Reflection.MethodInfo test) => new[] { Provider.Kimi, Provider.Grok }.SelectMany(a => Enumerable.Range(0, count).Select(n => new object[] { a, n }));
    }
}
