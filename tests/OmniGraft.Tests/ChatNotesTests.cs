using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ChatNotesTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-notes-" + Guid.NewGuid().ToString("N"));
    private string Place => Path.Combine(root, "conversations.json");
    private ChatNotes Notes => new(root);

    public ChatNotesTests() => Directory.CreateDirectory(root);
    public void Dispose() => Directory.Delete(root, true);

    [Fact]
    public void NotesAreKeptUntilNothingIsLeftOfThem()
    {
        Assert.Empty(Notes.Load());
        Notes.Change(["claude/a", "claude/b"], n => n with { Pinned = true, Tags = ["bug", "später"] });
        Notes.Change(["claude/a"], n => n with { Name = "Mine", Pinned = false });
        var all = Notes.Load();
        Assert.Equal(("Mine", false, true), (all["claude/a"].Name, all["claude/a"].Pinned, all["claude/b"].Pinned));
        Assert.Equal(["bug", "später"], all["claude/a"].Tags);
        Notes.Change(["claude/a", "claude/b"], _ => new());
        Assert.Empty(Notes.Load());
        Assert.DoesNotContain("claude", File.ReadAllText(Place));
    }

    [Theory]
    [InlineData("{\"claude/a\":")]
    [InlineData("{\"claude/a\":null}")]
    [InlineData("{\"claude/a\":{\"Tags\":null}}")]
    [InlineData("{\"claude/a\":{\"Tags\":[null]}}")]
    [InlineData("null")]
    public void OneThatCannotBeReadIsNeverWrittenOver(string text)
    {
        File.WriteAllText(Place, text);
        Assert.Throws<GraftException>(() => Notes.Load());
        Assert.Throws<GraftException>(() => Notes.Change(["claude/b"], n => n with { Pinned = true }));
        Assert.Equal(text, File.ReadAllText(Place));
    }

    [Fact]
    public void CopiesOfAConversationShareTheirNote()
    {
        Chat In(string folder, Provider provider = Provider.Claude) => new(new() { Provider = provider, Name = folder, DataDir = folder, HomeDir = folder }, "ABC", folder, "", "", default);
        Assert.Equal(ChatNotes.KeyOf(In(@"C:\a")), ChatNotes.KeyOf(In(@"C:\b")));
        Assert.NotEqual(ChatNotes.KeyOf(In(@"C:\a")), ChatNotes.KeyOf(In(@"C:\a", Provider.ChatGpt)));
    }

    [Fact]
    public void TagsAreTidied()
    {
        Assert.Equal(["a b", "Bug", "z"], ChatNote.TagsIn(" #Bug, bug ,, z; a \t b"));
        Assert.Equal(ChatNote.MostTags, ChatNote.TagsIn(string.Join(',', Enumerable.Range(0, 50))).Count);
        // Never half of a sign.
        Assert.Equal("ab", ChatNote.Tidy("ab😀", 3));
    }
}
