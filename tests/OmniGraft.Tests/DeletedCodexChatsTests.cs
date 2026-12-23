using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class DeletedCodexChatsTests : IDisposable, ICodexThreads
{
    private const string First = "00000000-0000-7000-8000-000000000001", Second = "00000000-0000-7000-8000-000000000002", Helper = "00000000-0000-7000-8000-00000000000a", Deeper = "00000000-0000-7000-8000-00000000000b";
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-codex-" + Guid.NewGuid().ToString("N"));
    private readonly Account account;
    private readonly DeletedChats deleted;
    private readonly List<string> asked = [];
    private Func<Account, bool> isOpen = _ => false;
    /// What the made-up Codex does with the files it is told to delete.
    private Action<string> onDelete;
    private bool takesBack = true;

    public DeletedCodexChatsTests()
    {
        account = new() { Provider = Provider.ChatGpt, Name = "work", DataDir = Path.Combine(root, "data"), HomeDir = Path.Combine(root, "home") };
        Directory.CreateDirectory(account.HomeDir);
        deleted = new(Path.Combine(root, "own"), new(Path.Combine(root, "own"), _ => { }), _ => { }, a => isOpen(a), this);
        onDelete = _ => { foreach (var id in new[] { First, Helper, Deeper }) foreach (var file in Records().Where(f => f.Contains($"-{id}.")).ToList()) File.Delete(file); };
    }

    public void Dispose() => Files.DeleteTree(root);

    void ICodexThreads.Delete(Account of, string id) { Assert.Equal(account, of); asked.Add("delete " + id); onDelete(id); }
    void ICodexThreads.Show(Account of, string id, bool isArchived) => asked.Add($"show {id} {isArchived}");
    void ICodexThreads.TakeBack(Account of, IReadOnlyList<string> ids, string? name)
    {
        asked.Add($"take back {string.Join(' ', ids)} {name}");
        if (!takesBack) throw new GraftException("No.");
    }

    private List<string> Records() => Directory.EnumerateFiles(account.HomeDir!, "rollout-*", SearchOption.AllDirectories).Order().ToList();
    private Dictionary<string, string> All() => Records().ToDictionary(f => f, f => Read(f) + File.GetLastWriteTimeUtc(f).Ticks);

    private static string Read(string file) { using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)); return reader.ReadToEnd(); }

    private string Save(string id, string text, object? source = null, string folder = @"sessions\2026\12\20", string more = "", object? from = null)
    {
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(account.HomeDir!, folder)).FullName, $"rollout-2026-12-20T10-00-00-{id}{more}.jsonl");
        object[] lines =
        [
            new { timestamp = "2026-12-20T10:00:00Z", type = "session_meta", payload = new { id, timestamp = "2026-12-20T10:00:00Z", cwd = @"C:\work", source = source ?? "cli", history_base = from } },
            new { timestamp = "2026-12-20T10:00:00Z", type = "event_msg", payload = new { type = "user_message", message = text } },
            new { timestamp = "2026-12-20T10:00:00Z", type = "response_item", payload = new { type = "message", role = "user", content = new[] { new { type = "input_text", text } } } },
        ];
        File.WriteAllText(file, string.Concat(lines.Select(l => JsonSerializer.Serialize(l) + "\n")));
        File.SetLastWriteTimeUtc(file, new(2026, 12, 20, 11, 0, 0, DateTimeKind.Utc));
        return file;
    }
    private static object Under(string parent) => new { subagent = new { thread_spawn = new { parent_thread_id = parent, depth = 1 } } };
    private void SaveAll()
    {
        Save(First, "Fix it");
        Save(Second, "Another");
        Save(Helper, "Help", Under(First));
        Save(Deeper, "Help more", Under(Helper));
        File.WriteAllText(Path.Combine(account.HomeDir!, "session_index.jsonl"), JsonSerializer.Serialize(new { id = First, thread_name = "My name" }) + "\n");
    }
    private Chat One(string id = First) => ChatFiles.List(account, default).Chats.Single(c => c.Id == id);
    private Chat Gone() => Assert.Single(deleted.List([account]));
    private void Delete(Chat chat) => deleted.Delete(chat, [account], default);
    private string Refused(string id = First)
    {
        var chat = One(id);
        var before = All();
        var problem = Assert.Throws<GraftException>(() => Delete(chat)).Message;
        Assert.Equal(before, All());
        Assert.Empty(deleted.List([account]));
        return problem;
    }

    [Fact]
    public void ItGoesWithItsHelpersAndComesBackWithItsName()
    {
        SaveAll();
        var before = All();
        Delete(One());
        Assert.Contains(Second, Assert.Single(Records()));
        var gone = Gone();
        Assert.Equal((First, Provider.ChatGpt, "work", true), (gone.Id, gone.Home.Provider, gone.Home.Name, gone.Deleted!.IsWhole));
        deleted.Restore(gone, default);
        Assert.Equal(before, All());
        Assert.Equal(["delete " + First, asked[1]], asked);
        // Its own ID is the first, because the name is for that one.
        Assert.StartsWith("take back " + First, asked[1]);
        Assert.EndsWith(" My name", asked[1]);
        Assert.True(asked[1].Contains(Helper) && asked[1].Contains(Deeper));
        Assert.Empty(deleted.List([account]));
    }

    [Fact]
    public void AnArchivedOneGoesBackToTheArchive()
    {
        var file = Save(First, "Old", folder: "archived_sessions");
        Delete(One());
        Assert.Empty(Records());
        deleted.Restore(Gone(), default);
        Assert.Equal([file], Records());
        Assert.Equal($"take back {First} ", asked[1]);
    }

    [Fact]
    public void ARecordThatCodexLeavesGoesToo()
    {
        SaveAll();
        var older = Save(First, "Before", folder: @"sessions\2026\12\19", more: "_" + Guid.NewGuid());
        var before = All();
        Delete(One());
        Assert.False(File.Exists(older));
        deleted.Restore(Gone(), default);
        Assert.Equal(before, All());
    }

    [Fact]
    public void NothingIsLostWhenCodexRefusesOrStopsInTheMiddle()
    {
        SaveAll();
        var before = All();
        onDelete = _ => throw new GraftException("Codex refused.");
        Assert.Equal("Codex refused.", Refused());
        onDelete = _ => { File.Delete(Records().Single(f => f.Contains(Helper))); throw new GraftException("Codex stopped."); };
        Assert.Throws<GraftException>(() => Delete(One()));
        Assert.False(Gone().Deleted!.IsWhole);
        deleted.Restore(Gone(), default);
        Assert.Equal(before, All());

        Assert.Throws<GraftException>(() => Delete(One()));
        onDelete = _ => File.Delete(Records().Single(f => f.Contains(First)));
        deleted.Complete(Gone(), [account]);
        Assert.True(Gone().Deleted!.IsWhole);
        Assert.Contains(Second, Assert.Single(Records()));
    }

    [Fact]
    public void OneInUseOrThatOthersNeedIsRefused()
    {
        SaveAll();
        isOpen = _ => true;
        Assert.Contains("ChatGPT is open", Refused());
        isOpen = _ => throw new GraftException("Windows doesn't say.");
        Assert.Contains("ChatGPT is open", Refused());
        isOpen = _ => false;
        using (new FileStream(Records().Single(f => f.Contains(First)), FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) Assert.Contains("open in Codex", Refused());
        // The one after it begins in it.
        var next = Save("00000000-0000-7000-8000-000000000003", "Goes on", from: new { thread_id = First, end_ordinal_exclusive = 3 });
        Assert.Contains("goes on from this one", Refused());
        File.Delete(next);
        File.AppendAllText(Records().Single(f => f.Contains(Helper)), "{\"type\":\"x\",\"payload\":\"@codex-rollout-image:1\"}\n");
        Assert.Contains("pictures", Refused());
        Assert.Empty(asked);
    }

    [Fact]
    public void ANameCodexDoesNotTakeIsTold()
    {
        SaveAll();
        var before = All();
        Delete(One());
        takesBack = false;
        Assert.Contains("My name", Assert.Throws<GraftException>(() => deleted.Restore(Gone(), default)).Message);
        Assert.Equal(before, All());
        Assert.Empty(deleted.List([account]));
    }
}
