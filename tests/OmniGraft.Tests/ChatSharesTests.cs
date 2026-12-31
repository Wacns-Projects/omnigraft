using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ChatSharesTests : IDisposable, ICodexThreads
{
    private const string One = "00000000-0000-4000-8000-000000000001", Two = "00000000-0000-4000-8000-000000000002";
    private readonly ScratchFolder temp = new();
    private readonly List<string> asked = [];
    private readonly HashSet<string> open = [];
    private Account[] all = [];

    public void Dispose() => temp.Dispose();
    void ICodexThreads.Delete(Account of, string id) { asked.Add($"{of.Name} deletes {id}"); foreach (var file in Directory.EnumerateFiles(of.HomeDir!, $"*{id}.jsonl", SearchOption.AllDirectories)) File.Delete(file); }
    void ICodexThreads.Show(Account of, string id, bool isArchived) { }
    void ICodexThreads.TakeBack(Account of, IReadOnlyList<string> ids, string? name) => asked.Add($"{of.Name} takes {ids.Count} {name}");

    private ChatShares Shares => new(temp.At("own"), this, a => open.Contains(a.Name), (_, _, _) => null);

    private Account Made(string name, Provider app = Provider.Claude) => new() { Provider = app, Name = name, DataDir = temp.Folder(name, "data"), HomeDir = temp.Folder(name, "home") };
    private (Account, Account) Pair(Provider app = Provider.Claude) { var (a, b) = (Made("a", app), Made("b", app)); all = [a, b]; return (a, b); }

    private static string Message(string id, string uuid, string text) => JsonSerializer.Serialize(new { type = "user", uuid, sessionId = id, cwd = @"C:\work", timestamp = "2026-12-20T10:00:00Z", message = new { role = "user", content = text } });
    private static string FileOf(Account account, string id = One) => account.Provider == Provider.Claude ? Path.Combine(account.HomeDir!, "projects", "C--work", id + ".jsonl")
        : Path.Combine(account.HomeDir!, "sessions", "2026", "12", "20", $"rollout-2026-12-20T10-00-00-{id}.jsonl");
    private static void Say(Account account, params string[] lines) => Said(FileOf(account), lines);
    private static void Said(string file, params string[] lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.AppendAllText(file, string.Concat(lines.Select(l => l + "\n")));
        // An older version of Claude Code may have one open that changed just now.
        File.SetLastWriteTimeUtc(file, new DateTime(2026, 12, 20, 11, 0, 0, DateTimeKind.Utc).AddSeconds(new FileInfo(file).Length));
    }
    /// A folder for open sessions is there, so it is certain that none is.
    private void Closed() { foreach (var a in all) Directory.CreateDirectory(Path.Combine(a.HomeDir!, "sessions")); }
    private static IReadOnlyList<Chat> Chats(Account account) => ChatFiles.List(account, default).Chats;

    [Fact]
    public void A_new_account_in_the_place_of_a_removed_one_shares_nothing()
    {
        var store = new AccountStore(temp.At("own"));
        var (a, b) = (store.Add(Provider.Claude, "a"), store.Add(Provider.Claude, "b"));
        all = [a, b];
        Closed();
        Shares.Begin(all, all, default);
        Assert.Single(Shares.With(a, store.All()));
        store.Remove(Provider.Claude, "b", deleteData: false);
        Assert.Empty(Shares.With(a, store.All()));
        store.Add(Provider.Claude, "b");
        Assert.Empty(Shares.With(a, store.All()));
    }

    [Fact]
    public void Each_gets_what_it_lacks_and_what_was_added()
    {
        var (a, b) = Pair();
        Say(a, Message(One, "1", "Fix it"));
        Said(FileOf(b, Two), Message(Two, "9", "Other"));
        Closed();
        Assert.Equal(new(2, 0, 0, 0, null), Shares.Begin([a, b], all, default));
        Assert.Equal(File.ReadAllText(FileOf(a)), File.ReadAllText(FileOf(b)));
        Assert.Equal([b], Shares.With(a, all));
        Assert.False(Shares.IsDue(a, all));
        Assert.True(Shares.Bring(a, all, default).IsNothing);

        Say(b, Message(One, "2", "Go on"));
        Assert.True(Shares.IsDue(a, all));
        Assert.Equal(new(0, 1, 0, 0, null), Shares.Bring(a, all, default));
        Assert.Equal(File.ReadAllText(FileOf(b)), File.ReadAllText(FileOf(a)));
        Assert.True(Shares.Bring(b, all, default).IsNothing);
    }

    [Fact]
    public void Only_opening_one_is_no_going_on()
    {
        var (a, b) = Pair();
        Say(a, Message(One, "1", "Fix it"));
        Closed();
        Shares.Begin([a, b], all, default);
        // Both note that it was opened, and one says something.
        Say(a, "{\"type\":\"last-prompt\",\"at\":1}");
        Say(b, "{\"type\":\"last-prompt\",\"at\":2}", Message(One, "2", "Go on"));
        Assert.Equal(new(0, 1, 0, 0, null), Shares.Bring(a, all, default));
        Assert.Contains("Go on", File.ReadAllText(FileOf(a)));
        Assert.Single(Chats(a));
        Assert.True(Shares.Bring(a, all, default).IsNothing);
    }

    [Theory]
    [InlineData(Provider.Claude), InlineData(Provider.ChatGpt)]
    public void One_that_both_went_on_with_becomes_two_and_nothing_is_lost(Provider app)
    {
        var (a, b) = Pair(app);
        string Line(string uuid, string text) => app == Provider.Claude ? Message(One, uuid, text) : JsonSerializer.Serialize(new { timestamp = "2026-12-20T10:00:0" + uuid + "Z", type = "response_item", payload = new { type = "message", role = "user", content = new[] { new { type = "input_text", text } } } });
        if (app == Provider.ChatGpt) Say(a, JsonSerializer.Serialize(new { timestamp = "2026-12-20T10:00:00Z", type = "session_meta", payload = new { id = One, timestamp = "2026-12-20T10:00:00Z", cwd = @"C:\work", source = "cli" } }));
        Say(a, Line("1", "Fix it"));
        if (app == Provider.Claude) Said(Path.Combine(a.HomeDir!, "projects", "C--work", One, "subagents", "agent-1.jsonl"), $$"""{"type":"user","isSidechain":true,"sessionId":"{{One}}"}""");
        if (app == Provider.Claude) Closed();
        Shares.Begin([a, b], all, default);
        Say(a, Line("2", "This way"));
        Say(b, Line("3", "That way"));
        Assert.Equal(1, Shares.Bring(a, all, default).Split);
        foreach (var account in all)
        {
            var chats = Chats(account);
            Assert.Equal(2, chats.Count);
            var (first, second) = (chats.Single(c => c.Id == One), chats.Single(c => c.Id != One));
            Assert.Contains("This way", File.ReadAllText(first.File));
            Assert.DoesNotContain("That way", File.ReadAllText(first.File));
            Assert.Contains("That way", File.ReadAllText(second.File));
            Assert.DoesNotContain("This way", File.ReadAllText(second.File));
            Assert.DoesNotContain(One, File.ReadAllText(second.File));
            if (app == Provider.Claude) Assert.Contains("(from b)", second.Title);
            if (app == Provider.Claude) Assert.True(File.Exists(Path.Combine(Path.ChangeExtension(second.File, null), "subagents", "agent-1.jsonl")));
        }
        if (app == Provider.ChatGpt) Assert.Contains(asked, s => s.EndsWith("(from b)"));
        Assert.True(Shares.Bring(a, all, default).IsNothing);
    }

    [Fact]
    public void One_that_was_deleted_stays_away_and_stays_with_the_other()
    {
        var (a, b) = Pair();
        Say(a, Message(One, "1", "Fix it"));
        Closed();
        Shares.Begin([a, b], all, default);
        File.Delete(FileOf(b));
        Say(a, Message(One, "2", "Go on"));
        Assert.Equal(0, Shares.Bring(b, all, default).Copied);
        Assert.False(File.Exists(FileOf(b)));
        Assert.True(File.Exists(FileOf(a)));
    }

    [Fact]
    public void Going_back_takes_only_what_came_and_was_left_alone()
    {
        var (a, b) = Pair();
        var third = "00000000-0000-4000-8000-000000000003";
        Say(a, Message(One, "1", "Fix it"));
        Said(FileOf(a, third), Message(third, "7", "Third"));
        Said(FileOf(b, Two), Message(Two, "9", "Its own"));
        Closed();
        Shares.Begin([a, b], all, default);
        Said(FileOf(b, third), Message(third, "8", "Went on here"));
        Assert.Equal(1, Shares.End(b, all, keep: false, default));
        Assert.Equal([Two, third], Chats(b).Select(c => c.Id).Order());
        Assert.Equal(3, Chats(a).Count);
        Assert.Empty(Shares.With(a, all));
        // It can be restored.
        Assert.Contains(Directory.EnumerateFiles(temp.At("own", "deleted"), "*", SearchOption.AllDirectories), f => File.ReadAllText(f).Contains(One));
    }

    [Fact]
    public void One_that_came_and_was_used_stays_also_after_the_other_got_what_was_added()
    {
        var (a, b) = Pair();
        Say(a, Message(One, "1", "Fix it"));
        Closed();
        Shares.Begin([a, b], all, default);
        Say(b, Message(One, "2", "Went on here"));
        Assert.Equal(1, Shares.Bring(a, all, default).GoneOn);
        Assert.Equal(0, Shares.End(b, all, keep: false, default));
        Assert.Equal(One, Assert.Single(Chats(b)).Id);
    }

    [Fact]
    public void With_keep_everything_stays()
    {
        var (a, b) = Pair();
        Say(a, Message(One, "1", "Fix it"));
        Closed();
        Shares.Begin([a, b], all, default);
        Assert.Equal(0, Shares.End(b, all, keep: true, default));
        Assert.Single(Chats(b));
        Say(a, Message(One, "2", "Go on"));
        Assert.True(Shares.Bring(a, all, default).IsNothing);
    }

    [Fact]
    public void Three_get_it_all_whoever_went_on()
    {
        var (a, b) = Pair();
        var c = Made("c");
        all = [a, b, c];
        Say(a, Message(One, "1", "Fix it"));
        Closed();
        Shares.Begin([a, b], all, default);
        Shares.Begin([b, c], all, default);
        Assert.Equal(2, Shares.With(a, all).Count);
        Say(c, Message(One, "2", "Go on"));
        Shares.Bring(a, all, default);
        Assert.All(all, one => Assert.Contains("Go on", File.ReadAllText(FileOf(one))));
    }

    [Fact]
    public void A_conversation_that_became_two_reaches_the_third_account_at_once()
    {
        var (a, b) = Pair();
        var c = Made("c");
        all = [a, b, c];
        Say(a, Message(One, "1", "Fix it"));
        Closed();
        Shares.Begin([a, b], all, default);
        Shares.Begin([b, c], all, default);
        Say(a, Message(One, "2", "This way"));
        Say(b, Message(One, "3", "That way"));
        Assert.Equal(1, Shares.Bring(a, all, default).Split);
        Assert.All(all, one => Assert.Equal(2, Chats(one).Count));
        Assert.False(Shares.IsDue(c, all));
        Assert.True(Shares.Bring(c, all, default).IsNothing);
    }

    [Fact]
    public void The_list_of_the_Claude_app_is_shared_while_it_is_closed()
    {
        var (a, b) = Pair();
        Closed();
        string Entry(Account account, string name) => Path.Combine(account.DataDir!, "claude-code-sessions", account.Name, "org", $"local_{name}.json");
        void Put(Account account, string name, string session, int at, string title, string cwd = @"C:\work") { Directory.CreateDirectory(Path.GetDirectoryName(Entry(account, name))!); File.WriteAllText(Entry(account, name), JsonSerializer.Serialize(new { sessionId = "local_" + name, cliSessionId = session, lastActivityAt = at, title, cwd })); }
        Put(a, "1", One, 1, "First");
        Put(a, "2", Two, 1, "In its own folder", Path.Combine(a.DataDir!, "scratch"));
        Put(b, "3", "x", 1, "Third");
        open.Add("b");
        var waits = Shares.Begin([a, b], all, default);
        Assert.Contains("is open. Close it first.", waits.Why);
        Assert.False(File.Exists(Entry(b, "1")));
        open.Clear();
        Shares.Bring(a, all, default);
        Assert.Equal(File.ReadAllText(Entry(a, "1")), File.ReadAllText(Entry(b, "1")));
        Assert.True(File.Exists(Entry(a, "3")));
        Assert.False(File.Exists(Entry(b, "2")));
        // The later one counts.
        Put(b, "1", One, 5, "Renamed");
        Shares.Bring(a, all, default);
        Assert.Contains("Renamed", File.ReadAllText(Entry(a, "1")));
        // Both went on, each in a conversation of its own.
        Put(a, "1", "a-went-on", 8, "Renamed");
        Put(b, "1", "b-went-on!", 9, "Renamed");
        Assert.Equal(1, Shares.Bring(a, all, default).Split);
        foreach (var account in all)
        {
            var entries = Directory.EnumerateFiles(Path.GetDirectoryName(Entry(account, "1"))!).Select(File.ReadAllText).ToList();
            Assert.Single(entries, e => e.Contains("a-went-on"));
            Assert.Single(entries, e => e.Contains("b-went-on"));
        }
        // What came goes, what is its own stays.
        Shares.End(b, all, keep: false, default);
        Assert.True(File.Exists(Entry(b, "3")));
        Assert.True(File.Exists(Entry(a, "1")));
    }

    [Fact]
    public void Those_that_cannot_share_are_refused()
    {
        var (a, b) = Pair();
        Assert.Throws<GraftException>(() => Shares.Begin([a], all, default));
        Assert.Throws<GraftException>(() => Shares.Begin([a, Made("c", Provider.ChatGpt)], all, default));
        Assert.Throws<GraftException>(() => Shares.Begin([a, b with { Name = "same" , DataDir = a.DataDir, HomeDir = a.HomeDir }], all, default));
        Assert.False(ChatShares.CanShare(Made("g", Provider.Grok)));
        // Damaged, it is said and not begun anew.
        Directory.CreateDirectory(temp.At("own"));
        File.WriteAllText(temp.At("own", ChatShares.FileName), "[");
        Assert.Throws<GraftException>(() => Shares.Begin([a, b], all, default));
        Assert.Empty(Shares.With(a, all));
    }
}
