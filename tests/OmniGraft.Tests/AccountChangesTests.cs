using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class AccountChangesTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    private readonly Account shown;

    public AccountChangesTests()
    {
        store = new(temp.At("store"));
        foreach (var name in new[] { "a", "b", "c" }) store.Add(Provider.Claude, name);
        shown = store.Describe(Provider.Claude, "a", "client", "first", true, null, ["Berlin"]);
    }
    public void Dispose() => temp.Dispose();

    private Account Now => store.Find(Provider.Claude, "a");
    private string Order => string.Concat(store.All().Where(a => a.Provider == Provider.Claude && !a.IsDefault).Select(a => a.Name));
    private string Tags(string? text, params string[] options) => Assert.Single(AccountCommands.Tags(store, new(text is null ? ["claude", "a"] : ["claude", "a", text], [.. options])));

    [Fact]
    public void TheWindowLeavesWhatACommandChangedMeanwhile()
    {
        store.ChangeNote(Provider.Claude, "a", "from the command");
        store.ChangeTags(Provider.Claude, "a", own => [.. own.Where(t => t != "Berlin"), "new"]);
        // As the window saves it: only the pause was changed there.
        store.Describe(shown, null, shown.Note, false, null);
        Assert.Equal(("from the command", false), (Now.Note, Now.Paused));
        Assert.Equal(["client", "new"], store.TagsOf(Now));
        // A tag added in the window comes to the others, and one that the command took away doesn't come back.
        store.Describe(shown, ["mine", "client", "Berlin"], shown.Note, shown.Paused, null);
        Assert.Equal(["mine", "client", "new"], store.TagsOf(Now));
        Assert.False(Now.Paused);
        // One taken away there goes.
        store.Describe(shown, ["Berlin"], shown.Note, shown.Paused, null);
        Assert.DoesNotContain("client", store.TagsOf(Now));
    }

    [Fact]
    public void TwoNotesAtOnceAreToldAndNotLost()
    {
        store.ChangeNote(Provider.Claude, "a", "from the command");
        var e = Assert.Throws<ChangedMeanwhileException>(() => store.Describe(shown, ["urgent"], "from the window", shown.Paused, null));
        Assert.Contains("from the command", e.Message);
        // The list shows this one, so it has only what is saved.
        Assert.Equal((Now.Group, Now.MoreTags), (e.Now.Group, e.Now.MoreTags));
        Assert.Equal("from the command", Now.Note);
        store.Describe(shown with { Note = e.Now.Note }, null, "from the window", shown.Paused, null);
        Assert.Equal("from the window", Now.Note);
        // Another account that has the name now isn't meant.
        store.Remove(Provider.Claude, "a", deleteData: true);
        store.Add(Provider.Claude, "a");
        Assert.Throws<GraftException>(() => store.Describe(shown, null, "x", false, null));
        Assert.Null(Now.Note);
    }

    [Fact]
    public void NothingIsDoneToAnotherAccountThatHasTheNameNow()
    {
        var (a, b, c) = (Now, store.Find(Provider.Claude, "b"), store.Find(Provider.Claude, "c"));
        // “a” gets another name, and “b” gets its.
        store.Rename(Provider.Claude, "a", "old");
        store.Rename(Provider.Claude, "b", "a");
        store.Mark(Provider.Claude, "a", "BB", "Pink");
        var before = File.ReadAllText(Path.Combine(store.Root, "accounts.json"));
        foreach (var act in new Action[] { () => store.Mark(a, null, "Teal"), () => store.Mark(a, "AA", null), () => store.Remove(a, deleteData: false), () => store.Remove(a, deleteData: true), () => store.Rename(a, "x"), () => store.Move(a, c, after: true), () => store.Move(c, a, after: true), () => store.Describe(a, null, "x", false, null) })
            Assert.Equal("'a' is another account now. Nothing was changed.", Assert.Throws<GraftException>(act).Message);
        Assert.Equal(before, File.ReadAllText(Path.Combine(store.Root, "accounts.json")));
        Assert.True(Directory.Exists(b.DataDir));
        // One of the same moment, as an import makes them, has another folder.
        Assert.Throws<GraftException>(() => store.Remove(Now with { DataDir = c.DataDir }, deleteData: false));
        // The right one, and an app's own account.
        Assert.Equal("Teal", store.Mark(Now, null, "Teal").Colour);
        Assert.Equal("Blue", store.Mark(Account.Default(Provider.Claude), null, "Blue").Colour);
        store.Move(c, Account.Default(Provider.Claude), after: true);
        Assert.StartsWith("c", Order);
        Assert.Equal("z", store.Rename(Now, "z").Name);
        store.Remove(store.Find(Provider.Claude, "z"), deleteData: false);
        Assert.DoesNotContain(store.All(), one => one.Name == "z");
    }

    [Theory]
    [InlineData("a")] [InlineData(Account.DefaultName)]
    public void CommandsLeaveTheSquareAndTheSquareLeavesWhatCommandsSet(string name)
    {
        Account Its() => store.Find(Provider.Claude, name);
        string[] who = ["claude", name];
        store.Mark(Provider.Claude, name, "ZW", "Teal");
        AccountCommands.Note(store, new([.. who, "from a command"], [])).ToList();
        AccountCommands.Tags(store, new([.. who, "x, y"], [])).ToList();
        AccountCommands.Tags(store, new([.. who, "x"], ["--remove"])).ToList();
        if (name == "a") AccountCommands.Move(store, new(who, ["--last"]), null, null).ToList();
        // And from the window, as it was before the square had anything.
        store.Describe(Its() with { Initials = null, Colour = null }, ["y", "z"], "from the window", true, null);
        Assert.Equal(("ZW", "Teal", "from the window", true), (Its().Initials, Its().Colour, Its().Note, Its().Paused));
        store.Mark(Provider.Claude, name, null, "Pink");
        store.Mark(Provider.Claude, name, "Q", null);
        Assert.Equal(("Q", "Pink", "from the window", true), (Its().Initials, Its().Colour, Its().Note, Its().Paused));
        Assert.Equal(["y", "z"], store.TagsOf(Its()));
        AccountCommands.Note(store, new(who, ["--clear"])).ToList();
        AccountCommands.Tags(store, new(who, ["--clear"])).ToList();
        Assert.Equal(("Q", "Pink", null, 0), (Its().Initials, Its().Colour, Its().Note, store.TagsOf(Its()).Count));
    }

    /// The window saves both, one after the other.
    [Fact]
    public void ANoteIsSavedAlsoWhenTheMarksCannotBeRead()
    {
        File.WriteAllText(Path.Combine(store.Root, "marks.json"), "broken");
        store.Describe(shown, null, "mine", shown.Paused, null);
        var e = Assert.Throws<GraftException>(() => store.Mark(Provider.Claude, "a", "ZW", null));
        Assert.Contains("marks.json can't be read", e.Message);
        Assert.DoesNotContain("nothing was changed", e.Message);
        Assert.Equal("mine", Now.Note);
    }

    [Fact]
    public async Task ManyCommandsAtOnceLoseNothing()
    {
        await Task.WhenAll(Enumerable.Range(0, 12).Select(i => Task.Run(() => new AccountStore(store.Root).ChangeTags(Provider.Claude, "a", own => [.. own, "t" + i]))));
        Assert.Equal(14, store.TagsOf(Now).Count);
        Assert.Equal(("first", true), (Now.Note, Now.Paused));
    }

    [Fact]
    public void TagsFollowTheRulesOfTheWindow()
    {
        Assert.Equal("Claude (a): client, Berlin", Tags(null));
        Assert.Equal("Claude (a): client, Berlin, x", Tags(" #x, CLIENT ,, x", "--add"));
        Assert.Equal("Claude (a): client, x", Tags("berlin", "--remove"));
        Assert.Equal("Claude (a): only", Tags("only"));
        Assert.Contains("at most 40", Assert.Throws<GraftException>(() => Tags(new string('x', 41))).Message);
        Assert.Contains("at most 20", Assert.Throws<GraftException>(() => Tags(string.Join(',', Enumerable.Range(0, 20)), "--add")).Message);
        Assert.Equal("Claude (a): only", Tags(null));
        Assert.Throws<UsageError>(() => Tags("x", "--clear"));
        Assert.Throws<UsageError>(() => Tags(null, "--add"));
        Assert.Throws<UsageError>(() => Tags("x", "--add", "--remove"));
        Assert.Equal("Claude (a) has no tags.", Tags(null, "--clear"));
        Assert.Equal(("first", true), (Now.Note, Now.Paused));
    }

    [Fact]
    public void ANoteIsSetShownAndTakenAway()
    {
        string Note(string? text, params string[] options) => Assert.Single(AccountCommands.Note(store, new(text is null ? ["claude", "a"] : ["claude", "a", text], [.. options])));
        Assert.Equal("Claude (a): -20% until March", Note("-20%  until\nMarch"));
        Assert.Equal("Claude (a): -20% until March", Note(null));
        Assert.Contains("at most 200", Assert.Throws<GraftException>(() => Note(new string('x', 201))).Message);
        Assert.Throws<UsageError>(() => Note("x", "--clear"));
        Assert.Equal("Claude (a) has no note.", Note(null, "--clear"));
        Assert.Equal(["client", "Berlin"], store.TagsOf(Now));
        Assert.True(Now.Paused);
    }

    [Fact]
    public void TheOrderIsThePersonsOwn()
    {
        IEnumerable<string> Move(string name, string? before, string? after, params string[] options) => AccountCommands.Move(store, new(["claude", name], [.. options]), before, after);
        var said = Move("c", null, null, "--first");
        Assert.Equal(["Claude (c) is now number 1 of 3 in your own order."], said);
        Assert.Equal("cab", Order);
        Assert.Equal("abc", (Move("c", null, null, "--last"), Order).Order);
        Assert.Equal("bac", (Move("a", null, "b"), Order).Order);
        Assert.Equal("cba", (Move("c", "b", null), Order).Order);
        Assert.Equal("cba", (Move("a", null, null, "--last"), Order).Order);
        Assert.Throws<UsageError>(() => Move("a", null, null));
        Assert.Throws<UsageError>(() => Move("a", "b", null, "--first"));
        Assert.Throws<GraftException>(() => Move("a", "nobody", null));
        Assert.Equal("cba", Order);
    }
}
