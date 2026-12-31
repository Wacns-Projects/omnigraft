using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ClaudeListTests : IDisposable
{
    private const string One = "11111111-1111-4111-8111-111111111111", Two = "22222222-2222-4222-8222-222222222222";
    private readonly ScratchFolder temp = new();
    public void Dispose() => temp.Dispose();

    private Account Made(string name, Provider app = Provider.Claude) => new() { Provider = app, Name = name, DataDir = temp.Folder(name + "-data"), HomeDir = temp.Folder(name) };
    private static void Save(string file, string text) { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, text); }

    [Fact]
    public void A_conversation_that_the_Claude_app_misses_comes_into_its_list_and_out_of_its_archive()
    {
        var (work, folder) = (Made("work"), temp.Folder("code"));
        foreach (var id in new[] { One, Two })
            Save(Path.Combine(work.HomeDir!, "projects", "x", id + ".jsonl"), JsonSerializer.Serialize(new { type = "user", uuid = "a" + id, sessionId = id, cwd = folder, timestamp = "2026-12-20T10:00:00Z", message = new { role = "user", content = "Made up " + id[0] } }) + "\n");
        var list = Path.Combine(work.DataDir!, "claude-code-sessions", "who", "where");
        Save(Path.Combine(list, "local_a.json"), JsonSerializer.Serialize(new { sessionId = "local_a", cliSessionId = Two, title = "Old", isArchived = true, extra = 5 }));
        var chats = ChatFiles.List(work, default).Chats;
        Assert.All(chats, c => Assert.True(ChatCopies.CanShow(c)));
        Assert.Throws<GraftException>(() => new ChatCopies(isOpen: _ => true).ShowAll(chats));
        Assert.Equal(2, new ChatCopies(isOpen: _ => false).ShowAll(chats));
        var entries = Directory.GetFiles(list).Select(f => JsonDocument.Parse(File.ReadAllText(f)).RootElement).ToList();
        Assert.Equal(2, entries.Count);
        Assert.All(entries, e => Assert.False(e.GetProperty("isArchived").GetBoolean()));
        Assert.Equal(5, entries.Single(e => e.GetProperty("cliSessionId").GetString() == Two).GetProperty("extra").GetInt32());
        var made = entries.Single(e => e.GetProperty("cliSessionId").GetString() == One);
        Assert.Equal((folder, "default"), (made.GetProperty("cwd").GetString(), made.GetProperty("permissionMode").GetString()));
        Assert.All(ChatFiles.List(work, default).Chats, c => Assert.False(ChatCopies.CanShow(c)));
    }

    [Fact]
    public void The_projects_of_ChatGPT_get_the_order_of_the_one_used_last()
    {
        var (a, b) = (Made("a", Provider.ChatGpt), Made("b", Provider.ChatGpt));
        string FileOf(Account account) => Path.Combine(account.HomeDir!, ProjectOrder.FileName);
        Save(FileOf(b), """{"local-projects":{"q":{"id":"q","name":"Two","rootPaths":["C:\\two"]},"own":{"id":"own","rootPaths":["C:\\own"]}},"project-order":["own","q"],"other":1}""");
        Save(FileOf(a), """{"local-projects":{"p":{"id":"p","name":"One","rootPaths":["C:\\one"],"chatGptBacking":{"x":1}},"r":{"id":"r","name":"Two","rootPaths":["C:\\two"]}},"project-order":["p","r"]}""");
        File.SetLastWriteTimeUtc(FileOf(b), DateTime.UtcNow.AddDays(-1));
        Assert.Equal(0, ProjectOrder.Share([a, b], _ => true));
        Assert.Equal(1, ProjectOrder.Share([a, b], _ => false));
        var now = JsonDocument.Parse(File.ReadAllText(FileOf(b))).RootElement;
        Assert.Equal(["p", "q", "own"], now.GetProperty("project-order").EnumerateArray().Select(i => i.GetString()!));
        Assert.False(now.GetProperty("local-projects").GetProperty("p").TryGetProperty("chatGptBacking", out _));
        Assert.Equal(1, now.GetProperty("other").GetInt32());
        Assert.Equal(0, ProjectOrder.Share([a, b], _ => false));
    }
}
