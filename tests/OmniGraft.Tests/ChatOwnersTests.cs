using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>Whose a reply in Claude's chat records is, by the lists of the Claude apps' windows.</summary>
public sealed class ChatOwnersTests : IDisposable
{
    private const string A = "11111111-1111-1111-1111-111111111111", B = "22222222-2222-2222-2222-222222222222", Team = "99999999-9999-9999-9999-999999999999";
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    public void Dispose() => Files.DeleteTree(root);

    private static TokenUse Use(string chat, UseOrigin origin = UseOrigin.App, string? also = null) => new(new(2030, 5, 14, 12, 0, 0, TimeSpan.Zero), "claude-opus-5-6", "x", chat, 1, 0, 0, 0, 1) { Origin = origin, Also = also };

    private static readonly ChatOwners Lists = new([new("mine", "you"), new("theirs", "client"), new("both", "you"), new("both", "client"), new("nobody's", null), new("adopted", "you", IsAdopted: true),
        new("agent", "client", IsAgent: true)]);

    [Theory]
    [InlineData("in this window's list", "mine", UseOrigin.App, null, Whose.Theirs)]
    [InlineData("in another window's list", "theirs", UseOrigin.App, null, Whose.Another)]
    [InlineData("in the lists of two people", "both", UseOrigin.App, null, Whose.Unknown)]
    [InlineData("in a list that names nobody", "nobody's", UseOrigin.App, null, Whose.Unknown)]
    [InlineData("taken over from elsewhere", "adopted", UseOrigin.App, null, Whose.Unknown)]
    [InlineData("deleted there, or of a removed entry", "gone", UseOrigin.App, null, Whose.Unknown)]
    [InlineData("Claude Code's own", "gone", UseOrigin.Other, null, Whose.Unknown)]
    [InlineData("the app's chat, continued in a terminal", "mine", UseOrigin.Other, null, Whose.Unknown)]
    [InlineData("another app's chat, continued in a terminal", "theirs", UseOrigin.Other, null, Whose.Unknown)]
    [InlineData("counted before its origin was kept", "mine", UseOrigin.Unread, null, Whose.Unknown)]
    [InlineData("a record that names no origin", "mine", UseOrigin.Unsaid, null, Whose.Unknown)]
    [InlineData("also in another chat of the same person", "mine", UseOrigin.App, "mine", Whose.Theirs)]
    [InlineData("also in a chat of somebody else", "mine", UseOrigin.App, "theirs", Whose.Unknown)]
    [InlineData("also in a chat in no list", "theirs", UseOrigin.App, "gone", Whose.Unknown)]
    // No agent of this person is listed, so it isn't known that such folders name people.
    [InlineData("an agent of another window", "agent", UseOrigin.App, null, Whose.Unknown)]
    public void A_reply_is_of_whom_the_lists_say(string way, string chat, UseOrigin origin, string? also, Whose whose) => Assert.True(whose == Lists.Of("you", Use(chat, origin, also)), way);

    [Fact]
    public void Nobody_else_is_named_before_the_person_is_found_in_a_list_and_claude_codes_sign_in_names_nobody()
    {
        Assert.Equal(Whose.Unknown, new ChatOwners([new("theirs", "client")]).Of("you", Use("theirs")));
        Assert.Equal(Whose.Unknown, Lists.Of(null, Use("mine")));
        Assert.Equal(Whose.Unknown, ChatOwners.None.Of("you", Use("mine")));
        Assert.Equal(Whose.Another, new ChatOwners([new("one", "you", IsAgent: true), new("two", "client", IsAgent: true)]).Of("you", Use("two")));
    }

    /// While nobody may list the folder.
    private static void Closed(string folder, Action act)
    {
        var (its, rights) = (new DirectoryInfo(folder), new DirectoryInfo(folder).GetAccessControl());
        var rule = new System.Security.AccessControl.FileSystemAccessRule(System.Security.Principal.WindowsIdentity.GetCurrent().User!, System.Security.AccessControl.FileSystemRights.ListDirectory, System.Security.AccessControl.AccessControlType.Deny);
        rights.AddAccessRule(rule);
        its.SetAccessControl(rights);
        try { act(); }
        finally { rights.RemoveAccessRule(rule); its.SetAccessControl(rights); }
    }

    [Fact]
    public void A_list_that_cannot_be_read_makes_no_chat_certain()
    {
        var (you, main, other) = (Usage.Whose(A, Team), Entry("main"), Entry("other"));
        List(main, A, Team, "mine");
        List(main, A, Team, "both");
        var second = List(other, B, Team, "both");
        string Of() => ChatOwners.Of([main, other]) is var owners ? string.Join(" ", new[] { "mine", "both" }.Select(c => owners.Of(you, Use(c)))) : "";
        Assert.Equal("Theirs Unknown", Of());
        // Its folder can't be listed now, or only one below it.
        foreach (var folder in new[] { Path.Combine(other.DataDir!, "claude-code-sessions"), Path.GetDirectoryName(second)! }) Closed(folder, () => Assert.Equal("Unknown Unknown", Of()));
        Assert.Equal("Theirs Unknown", Of());
        // The app is writing it, and what was read before still holds.
        File.WriteAllText(second, "{");
        Assert.Equal("Theirs Unknown", Of());
        // One that was never read and is held by another program. One that is damaged for good lists nothing.
        var held = List(other, B, Team, "held");
        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.Equal("Unknown Unknown", Of());
        File.WriteAllText(held, "{");
        Assert.Equal("Theirs Unknown", Of());
    }

    private Account Entry(string name) => new() { Provider = Provider.Claude, Name = name, DataDir = Path.Combine(root, name), HomeDir = Path.Combine(root, name + "-home") };

    private static string List(Account account, string person, string organisation, string chat, string more = "", string list = "claude-code-sessions")
    {
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(account.DataDir!, list, person, organisation)).FullName, $"local_{chat}.json");
        File.WriteAllText(path, $$"""{"cliSessionId":"{{chat}}","title":"made up"{{more}}}""");
        return path;
    }

    [Fact]
    public void The_lists_of_every_window_are_read_whatever_state_its_entry_is_in()
    {
        var (you, client) = (Usage.Whose(A, Team), Usage.Whose(B, Team));
        // The first is signed out, as its folder has no sign-in at all, and the second is paused.
        var (main, paused) = (Entry("main"), Entry("paused") with { Paused = true });
        List(main, A, Team, "mine");
        List(main, A.ToUpperInvariant(), Team, "archived", ""","isArchived":true""");
        List(main, A, Team, "adopted", ""","adoptedFromOtherSurface":"made up" """);
        List(main, "a", "b", "unnamed");
        List(paused, B, Team, "theirs");
        // Somebody else was signed in at the first window for a while.
        List(main, B, Team, "earlier");
        List(main, A, Team, "agent", list: "local-agent-mode-sessions");
        var broken = List(paused, B, Team, "broken");
        File.WriteAllText(broken, "{");
        var owners = ChatOwners.Of([main, paused, Entry("missing"), Account.Default(Provider.ChatGpt)]);
        string Of(string? person) => string.Join(" ", new[] { "mine", "archived", "adopted", "unnamed", "theirs", "earlier", "agent", "broken" }.Select(c => owners.Of(person, Use(c)) switch { Whose.Theirs => "+", Whose.Another => "-", _ => "?" }));
        Assert.Equal("+ + ? ? - - + ?", Of(you));
        Assert.Equal("- - ? ? + + ? ?", Of(client));
        // An app that was writing it has ended, and a chat that was deleted is in no list.
        List(paused, B, Team, "broken");
        File.Delete(Path.Combine(paused.DataDir!, "claude-code-sessions", B, Team, "local_theirs.json"));
        owners = ChatOwners.Of([main, paused]);
        Assert.Equal((Whose.Theirs, Whose.Unknown), (owners.Of(client, Use("broken")), owners.Of(client, Use("theirs"))));
        // Without the paused entry nothing says whose its chats are.
        Assert.Equal(Whose.Unknown, ChatOwners.Of([main]).Of(you, Use("broken")));
    }
}
