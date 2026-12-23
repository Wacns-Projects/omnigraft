using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ChatCopiesTests : IDisposable, ICodexThreads
{
    private const string First = "00000000-0000-4000-8000-000000000001", Helper = "00000000-0000-4000-8000-00000000000a", Second = "00000000-0000-4000-8000-000000000002";
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-copies-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> asked = [];
    private readonly ChatCopies copies;
    private bool takesBack = true;

    public ChatCopiesTests() => copies = new(this);
    public void Dispose() => Files.DeleteTree(root);

    void ICodexThreads.Delete(Account of, string id) => Assert.Fail("Nothing is deleted.");
    void ICodexThreads.Show(Account of, string id, bool isArchived) => asked.Add($"{of.Name} shows {id} {isArchived}");
    void ICodexThreads.TakeBack(Account of, IReadOnlyList<string> ids, string? name)
    {
        asked.Add($"{of.Name} takes {string.Join(' ', ids)} {name}");
        if (!takesBack) throw new GraftException("No.");
    }

    private Account Home(Provider app, string name)
    {
        var home = Path.Combine(root, name);
        Directory.CreateDirectory(home);
        return new() { Provider = app, Name = name, DataDir = Path.Combine(root, name + "-data"), HomeDir = home };
    }

    private static string Write(Account account, string name, params object[] lines)
    {
        var file = Path.Combine(account.HomeDir!, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, string.Concat(lines.Select(l => JsonSerializer.Serialize(l) + "\n")));
        File.SetLastWriteTimeUtc(file, new(2026, 12, 20, 11, 0, 0, DateTimeKind.Utc));
        return file;
    }
    private static Chat Claude(Account account, string id = First)
    {
        Write(account, $@"projects\C--work\{id}.jsonl", new { type = "user", uuid = "a", sessionId = id, cwd = @"C:\work", timestamp = "2026-12-20T10:00:00Z", message = new { role = "user", content = "Fix it" } });
        Write(account, $@"projects\C--work\{id}\subagents\agent-1.jsonl", new { type = "user", isSidechain = true });
        Write(account, $@"file-history\{id}\1", "old");
        return ChatFiles.List(account, default).Chats.Single(c => c.Id == id);
    }
    private static Chat Codex(Account account, string id = First, object? from = null, string folder = @"sessions\2026\12\20")
    {
        void Save(string its, object source, object? start) => Write(account, $@"{folder}\rollout-2026-12-20T10-00-00-{its}.jsonl",
            new { timestamp = "2026-12-20T10:00:00Z", type = "session_meta", payload = new { id = its, timestamp = "2026-12-20T10:00:00Z", cwd = @"C:\work", source, history_base = start } },
            new { timestamp = "2026-12-20T10:00:00Z", type = "event_msg", payload = new { type = "user_message", message = "Fix it" } });
        Save(id, "cli", from);
        if (id == First) Save(Helper, new { subagent = new { thread_spawn = new { parent_thread_id = First, depth = 1 } } }, null);
        return ChatFiles.List(account, default).Chats.Single(c => c.Id == id);
    }
    private static Dictionary<string, (string Text, DateTime Written)> All(Account account) => Directory.EnumerateFiles(account.HomeDir!, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(account.HomeDir!, f), f => (File.ReadAllText(f), File.GetLastWriteTimeUtc(f)));
    /// Such as with "resume --as".
    [Fact]
    public void OneThatAnotherAccountHasOpenIsNotCopied()
    {
        var (from, to, third) = (Home(Provider.Claude, "from"), Home(Provider.Claude, "to"), Home(Provider.Claude, "third"));
        var chat = Claude(from);
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        var session = Write(to, @"sessions\1.json", new { pid = me.Id, sessionId = First, procStart = $"{me.StartTime.ToFileTimeUtc()}" });
        // Its own record would then hide that it has this one open.
        Assert.Contains("open in Claude Code", Assert.Throws<GraftException>(() => copies.Copy(chat, to, default)).Message);
        Assert.Contains("open in Claude Code", Assert.Throws<GraftException>(() => copies.Copy(chat, third, default, [from, to, third])).Message);
        Assert.False(ClaudeChats.Has(to, First) || ClaudeChats.Has(third, First));
        Assert.Equal(to, ChatResume.UserOf(from, [from, third, to]));
        Assert.Null(ChatResume.UserOf(third, [from, third, to]));
        File.Delete(session);
        copies.Copy(chat, to, default, [from, to, third]);
        Assert.True(ClaudeChats.Has(to, First));
    }

    private string Refused(Chat chat, Account to)
    {
        var (mine, its) = (All(chat.Home), All(to));
        var problem = Assert.Throws<GraftException>(() => copies.Copy(chat, to, default)).Message;
        Assert.Equal(mine, All(chat.Home));
        Assert.Equal(its, All(to));
        return problem;
    }

    [Fact]
    public void AConversationOfClaudeIsCopiedWithAllThatBelongsToIt()
    {
        var (from, to) = (Home(Provider.Claude, "a"), Home(Provider.Claude, "b"));
        Claude(from, Second);
        var chat = Claude(from);
        var before = All(from);
        copies.Copy(chat, to, default);
        Assert.Equal(before, All(from));
        Assert.Equal(before.Where(f => f.Key.Contains(First)).ToDictionary(f => f.Key, f => f.Value.Text), All(to).ToDictionary(f => f.Key, f => f.Value.Text));
        // Claude Code would soon delete one with the old time.
        Assert.All(All(to).Values, f => Assert.True(f.Written > DateTime.UtcNow.AddMinutes(-5)));
        Assert.Equal("Fix it", Assert.Single(ChatFiles.List(to, default).Chats).Title);
        Assert.Empty(asked);
        Assert.Contains("already has", Refused(chat, to));
        // The app of the first account lists its own one, not the copy.
        var entry = Path.Combine(from.DataDir!, "claude-code-sessions", "x", "y", "local_a.json");
        Directory.CreateDirectory(Path.GetDirectoryName(entry)!);
        File.WriteAllText(entry, JsonSerializer.Serialize(new { cliSessionId = First, title = "Named" }));
        var copy = Assert.Single(ChatFiles.List(to, default).Chats);
        Assert.Null(ChatResume.WhoLists([from, to])(copy));
        File.Delete(chat.File);
        Assert.Equal(from, ChatResume.WhoLists([from, to])(copy));
    }

    [Fact]
    public void AConversationOfCodexIsCopiedAndPutInTheList()
    {
        var (from, to) = (Home(Provider.ChatGpt, "a"), Home(Provider.ChatGpt, "b"));
        var chat = Codex(from);
        Codex(from, Second);
        Write(from, "session_index.jsonl", new { id = First, thread_name = "My name" });
        copies.Copy(chat, to, default);
        Assert.Equal(All(from).Where(f => f.Key.Contains("rollout") && !f.Key.Contains(Second)), All(to));
        Assert.Equal([$"b takes {First} {Helper} My name"], asked);
        Assert.Contains("already has", Refused(chat, to));
    }

    [Fact]
    public void TheCopyStaysWhenCodexDoesNotListIt()
    {
        var (from, to) = (Home(Provider.ChatGpt, "a"), Home(Provider.ChatGpt, "b"));
        takesBack = false;
        Assert.Contains("is copied, but", Assert.Throws<GraftException>(() => copies.Copy(Codex(from), to, default)).Message);
        Assert.Equal(2, All(to).Count);
    }

    [Fact]
    public void OneThatChatGptShowsOnlyToItsMakerIsNotCopied()
    {
        var (from, to) = (Home(Provider.ChatGpt, "a"), Home(Provider.ChatGpt, "b"));
        Write(from, $@"sessions\2026\12\20\rollout-2026-12-20T10-00-00-{Second}.jsonl", new { timestamp = "2026-12-20T10:00:00Z", type = "session_meta", payload = new { id = Second, cwd = @"C:\work", source = "cli", account_scoped = true, creator_account_id = "mine" } },
            new { timestamp = "2026-12-20T10:00:00Z", type = "event_msg", payload = new { type = "user_message", message = "Fix it" } });
        var chat = ChatFiles.List(from, default).Chats.Single();
        Write(to, "auth.json", new { tokens = new { account_id = "other" } });
        Assert.Contains("another ChatGPT account", Refused(chat, to));
        Write(to, "auth.json", new { tokens = new { account_id = "mine" } });
        copies.Copy(chat, to, default);
        Assert.Equal(2, All(to).Count);
    }

    [Fact]
    public void WhatAConversationOfClaudeBeganWithComesAlong()
    {
        var (from, to) = (Home(Provider.Claude, "a"), Home(Provider.Claude, "b"));
        object Said(string id, string text, string? after = null, string type = "user", string? subtype = null) => new { type, subtype, uuid = id, parentUuid = after, cwd = @"C:\work", timestamp = "2026-12-20T10:00:00Z", message = new { role = "user", content = text } };
        var cut = Said("cut", "", null, "system", "compact_boundary");
        Write(from, $@"projects\C--work\{First}.jsonl", Said("a", "First"), cut);
        Write(from, $@"projects\C--work\{Second}.jsonl", cut, Said("b", "Second", "cut"));
        var chats = ChatFiles.List(from, default).Chats.OrderByDescending(c => c.Id).ToList();
        copies.Copy(chats[0], to, default);
        Assert.Equal(All(from).ToDictionary(f => f.Key, f => f.Value.Text), All(to).ToDictionary(f => f.Key, f => f.Value.Text));
        // Nor does it come along to one that has the first open.
        var open = Home(Provider.Claude, "d");
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        Write(open, @"sessions\1.json", new { pid = me.Id, sessionId = First, procStart = $"{me.StartTime.ToFileTimeUtc()}" });
        Assert.Contains("open in Claude Code", Refused(chats[0], open));
        // Both chosen, the first one comes along with the second.
        var third = Home(Provider.Claude, "c");
        Assert.Equal((Second, 2), (chats[0].Id, copies.CopyAll(chats, third, default)));
        Assert.Equal(2, All(third).Count);
        Assert.Contains("already has", Assert.Throws<GraftException>(() => copies.CopyAll(chats, third, default)).Message);
    }

    [Fact]
    public void WhatChangesBeforeTheCopyHasItsNameIsSeen()
    {
        var (from, to) = (Path.Combine(root, "from"), Path.Combine(root, "to"));
        Directory.CreateDirectory(root);
        File.WriteAllText(from, "before");
        Assert.Throws<GraftException>(() => DeletedChats.CopyWhole(from, to, DateTime.UtcNow, hash =>
        {
            Assert.Equal(DeletedChats.HashOf(from), hash);
            File.AppendAllText(from, " and after");
            throw DeletedChats.HashOf(from) != hash ? new GraftException("Changed") : new InvalidOperationException();
        }));
        Assert.Equal([from], Directory.GetFiles(root));
    }

    [Fact]
    public void OneThatBeginsInAnotherIsNotCopied()
    {
        var (from, to) = (Home(Provider.ChatGpt, "a"), Home(Provider.ChatGpt, "b"));
        Codex(from);
        Assert.Contains("begins in another", Refused(Codex(from, Second, new { thread_id = First, end_ordinal_exclusive = 1 }), to));
    }

    [Fact]
    public void NothingIsWrittenOverAndNothingHalfIsLeft()
    {
        var (from, to) = (Home(Provider.Claude, "a"), Home(Provider.Claude, "b"));
        var chat = Claude(from);
        // Files of the ID without its record.
        Write(to, $@"projects\C--work\{First}\subagents\agent-1.jsonl", "other");
        Assert.Contains("other files", Refused(chat, to));
        File.Delete(Path.Combine(to.HomeDir!, $@"projects\C--work\{First}\subagents\agent-1.jsonl"));
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        Assert.Throws<OperationCanceledException>(() => copies.Copy(chat, to, stopped.Token));
        Assert.Empty(All(to));
        // Used by another program.
        using (new FileStream(chat.File, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.Throws<GraftException>(() => copies.Copy(chat, to, default));
        Assert.Empty(All(to));
        copies.Copy(chat, to, default);
        Assert.Equal(3, All(to).Count);
    }

    [Fact]
    public void OnlyAnotherAccountOfTheSameAppCanTakeIt()
    {
        var chat = Claude(Home(Provider.Claude, "a"));
        Assert.True(ChatCopies.CanTake(Home(Provider.Claude, "b"), chat));
        Assert.False(ChatCopies.CanTake(chat.Home, chat));
        Assert.False(ChatCopies.CanTake(Home(Provider.ChatGpt, "c"), chat));
        Assert.False(ChatCopies.CanTake(Home(Provider.Claude, "d") with { IsPlace = true }, chat));
        Assert.Contains("no folder yet", Assert.Throws<GraftException>(() => copies.Copy(chat, chat.Home with { Name = "e", HomeDir = Path.Combine(root, "none") }, default)).Message);
        Assert.False(ChatCopies.CanShow(chat));
    }

    [Fact]
    public void AnArchivedOneAndOneTheListLacksAreShownAgain()
    {
        var home = Home(Provider.ChatGpt, "a");
        var archived = Codex(home, folder: "archived_sessions");
        Assert.True(ChatCopies.CanShow(archived));
        // Without Codex's list, nothing says that one is missing from it.
        var other = Codex(home, Second);
        Assert.False(ChatCopies.CanShow(other));
        Assert.Equal(2, copies.ShowAll([archived, other with { IsUnlisted = true }]));
        Assert.Equal([$"a shows {First} True", $"a shows {Second} False"], asked);
    }
}
