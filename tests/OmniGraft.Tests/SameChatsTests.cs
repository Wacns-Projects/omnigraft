using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class SameChatsTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    public void Dispose() => Directory.Delete(root, true);

    private Account Made(string name, params string[] chats)
    {
        var data = Path.Combine(root, name);
        var list = Directory.CreateDirectory(Path.Combine(data, "claude-code-sessions", "a", "b")).FullName;
        foreach (var chat in chats)
            File.WriteAllText(Path.Combine(list, $"local_{chat.TrimEnd('-')}.json"), $$"""{"cliSessionId":"{{chat.TrimEnd('-')}}","isArchived":{{(chat.EndsWith('-') ? "true" : "false")}}}""");
        return new() { Provider = Provider.Claude, Name = name, DataDir = data, HomeDir = data + "-home" };
    }

    [Fact]
    public void ItAsksOnlyWhenAnotherAppIsOpenThatListsTheSame()
    {
        // A dash marks one that is archived.
        var (work, client, other, old) = (Made("work", "1", "2", "3"), Made("client", "2", "3", "4"), Made("other", "5"), Made("old", "1-"));
        Account[] all = [work, client, other, old];
        string? Ask(Account account, params Account[] open) => SameChats.Question(account, all, open.Contains);
        Assert.Null(Ask(work));
        Assert.StartsWith("The Claude app of “client” is open and lists 2 conversations that this one lists too.", Ask(work, client, other, old));
        Assert.StartsWith("The Claude app of “work” is open", Ask(client, work));
        // Open already, so it is only brought forward.
        Assert.Null(Ask(work, work, client));
        Assert.Null(Ask(other, work, client));
        Assert.Null(Ask(Made("none"), work, client));
        Assert.Null(SameChats.Question(work with { Provider = Provider.ChatGpt }, all, _ => true));
        // Those that were open together with it aren't asked about, also when they were renamed. Any other is.
        Assert.Null(SameChats.Question(work, all, a => a != work, all.Select(a => a with { Name = "renamed" }).ToList()));
        Assert.NotNull(SameChats.Question(work, all, a => a != work, [work]));
    }

    [Fact]
    public void WindowsIsAskedOnlyWhenTheListsShareSomething() =>
        Assert.Null(SameChats.Question(Made("work", "1"), [Made("client", "2")], _ => throw new InvalidOperationException("There was nothing to ask.")));
}
