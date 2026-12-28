using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

[Collection("Language")]
public sealed class ProjectFoldersTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    private readonly ProjectFolders projects;
    private readonly Account work, home;

    public ProjectFoldersTests()
    {
        store = new(temp.At("store"));
        projects = new(store);
        (work, home) = (store.Add(Provider.Claude, "work"), store.Add(Provider.Claude, "home"));
    }
    public void Dispose() => temp.Dispose();

    [Fact]
    public void TheNearestFolderAboveWins()
    {
        var (all, client) = (temp.Folder("all"), temp.Folder("all", "client"));
        projects.Tie(home, all);
        projects.Tie(work, client);
        Assert.Equal((work, client), projects.For(Provider.Claude, temp.Folder("all", "client", "src", "deep")));
        Assert.Equal((work, client), projects.For(Provider.Claude, client));
        Assert.Equal(home, projects.For(Provider.Claude, temp.Folder("all", "client2")).Account);
        // Neither the folder above nor another app, and never an account by guess.
        Assert.Contains("omnigraft project claude", Assert.Throws<GraftException>(() => projects.For(Provider.Claude, temp.Root)).Message);
        Assert.Null(projects.At(Provider.ChatGpt, client));
        // Nothing is written into the project.
        Assert.Empty(Directory.GetFiles(all, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void LettersAndLinksDoNotMatter()
    {
        var real = temp.Folder("Real");
        var link = temp.At("link");
        Files.CreateJunction(link, real);
        projects.Tie(work, link.ToUpperInvariant() + "\\");
        temp.Folder("Real", "src");
        Assert.Equal(work, projects.For(Provider.Claude, Path.Combine(real.ToLowerInvariant(), "SRC")).Account);
        Assert.Equal(work, projects.For(Provider.Claude, Path.Combine(link, "src")).Account);
        // The same folder by another way is tied once.
        projects.Tie(home, real);
        Assert.Equal("home", Assert.Single(projects.All()).Name);
        Assert.True(projects.Untie(Provider.Claude, link));
        Assert.Empty(projects.All());
        Directory.Delete(link);
    }

    [Fact]
    public void AnAccountThatIsGoneIsNeverReplacedByAnother()
    {
        var (all, client) = (temp.Folder("all"), temp.Folder("all", "client"));
        projects.Tie(home, all);
        projects.Tie(work, client);
        store.Rename(Provider.Claude, "work", "job");
        Assert.Equal("job", projects.For(Provider.Claude, client).Account.Name);
        store.Remove(Provider.Claude, "job", deleteData: true);
        store.Add(Provider.Claude, "job");
        var problem = Assert.Throws<GraftException>(() => projects.For(Provider.Claude, client)).Message;
        Assert.Contains("'job'", problem);
        Assert.Contains(client, problem);
        Assert.Contains("Nothing was started", problem);
        var listed = AsJson.Of(AccountCommands.ProjectList(store, new([], ["--json"])));
        Assert.Equal([$$"""{"app":"claude","name":"home","folder":{{Quoted(all)}},"accountExists":true}""", $$"""{"app":"claude","name":"job","folder":{{Quoted(client)}},"accountExists":false}"""], listed.Select(l => l!.ToJsonString()));
        Assert.Contains("job (gone)", string.Join('\n', AccountCommands.Project(store, new([], []), all)));
        // Only this folder: the one above stays.
        Assert.True(projects.Untie(Provider.Claude, client));
        Assert.False(projects.Untie(Provider.Claude, client));
        Assert.Equal(home, projects.For(Provider.Claude, client).Account);
    }

    private static string Quoted(string text) => System.Text.Json.JsonSerializer.Serialize(text);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALinkThatIsGoneOrLeadsElsewhereNeverHandsItsFolderToTheOneAbove(bool leadsElsewhere)
    {
        var (all, client, other, link) = (temp.Folder("all"), temp.Folder("all", "client"), temp.Folder("other"), temp.At("link"));
        Files.CreateJunction(link, client);
        projects.Tie(home, all);
        projects.Tie(work, link);
        Assert.Equal(work, projects.For(Provider.Claude, client).Account);
        Assert.Equal(work, projects.For(Provider.Claude, link).Account);
        Directory.Delete(link);
        if (leadsElsewhere) Files.CreateJunction(link, other);
        var problem = Assert.Throws<GraftException>(() => projects.For(Provider.Claude, temp.Folder("all", "client", "src"))).Message;
        Assert.Contains(link, problem);
        Assert.Contains(client, problem);
        Assert.Contains("'work'", problem);
        // Beside it, the one above still counts.
        Assert.Equal(home, projects.For(Provider.Claude, all).Account);
        if (leadsElsewhere) Assert.Equal(work, projects.For(Provider.Claude, other).Account);
        // As the message says.
        projects.Tie(home, client);
        Assert.Equal(home, projects.For(Provider.Claude, client).Account);
        Assert.Equal(leadsElsewhere ? 3 : 2, projects.All().Count);
        if (leadsElsewhere) Assert.Equal(work, projects.For(Provider.Claude, other).Account);
        if (leadsElsewhere) Directory.Delete(link);
    }

    [Fact]
    public void ALinkWhoseFolderIsGoneIsNotFollowed()
    {
        var (all, client, link) = (temp.Folder("all"), temp.Folder("all", "client"), temp.At("link"));
        Files.CreateJunction(link, client);
        projects.Tie(home, all);
        projects.Tie(work, link);
        Directory.Delete(client);
        Assert.Throws<GraftException>(() => projects.For(Provider.Claude, client));
        Assert.True(projects.Untie(Provider.Claude, client));
        Assert.Equal(home, Assert.Single(projects.All()).Account);
        Directory.Delete(link);
    }

    [Fact]
    public void WhoLosesATieIsToldAlsoWhenTheFolderIsNamedInAnotherWay()
    {
        var (real, other, link) = (temp.Folder("real"), temp.Folder("other"), temp.At("link"));
        Files.CreateJunction(link, real);
        Assert.Empty(projects.Tie(work, real).From);
        Assert.Equal((link, "work"), (projects.Tie(home, link) is var (folder, from) ? folder : "", Assert.Single(from)));
        // The own tie isn't lost.
        Assert.Empty(projects.Tie(home, real).From);
        string Said(string name) => string.Join('\n', AccountCommands.Project(store, new(["claude", name], []), real));
        Assert.Contains("It was tied to 'home' until now.", Said("work"));
        Assert.DoesNotContain("until now", Said("work"));
        // Nor is one that leads elsewhere by now and only gives up the folder it led to before.
        projects.Tie(work, link);
        Directory.Delete(link);
        Files.CreateJunction(link, other);
        Assert.Empty(projects.Tie(home, real).From);
        Assert.Equal(work, projects.For(Provider.Claude, other).Account);
        Directory.Delete(link);
    }

    [Theory]
    [InlineData(@"\\server\share\client")]
    [InlineData(@"\\wsl.localhost\Ubuntu\home\client")]
    public void AFolderElsewhereIsRefusedInItsOwnWordsAndNeverAdvised(string folder)
    {
        Assert.Equal("A project folder has to be on a drive of this PC. Name the account instead: omnigraft run claude work. Nothing was changed.",
            Assert.Throws<GraftException>(() => projects.Tie(work, folder)).Message);
        var said = Assert.Throws<GraftException>(() => projects.For(Provider.Claude, folder)).Message;
        Assert.Contains("omnigraft run claude <name>", said);
        Assert.DoesNotContain("omnigraft project", said);
        // From right to left, the command stays in one piece. Only an ordinal look sees the hidden marks.
        Phrase.Book = PhraseBook.Made("he", true, t => t);
        try { Assert.Contains("omnigraft run claude work", Assert.Throws<GraftException>(() => projects.Tie(work, folder)).Message, StringComparison.Ordinal); }
        finally { Phrase.Book = null; }
    }

    [Fact]
    public void ATieThatIsAnotherAccountsByNowIsLeft()
    {
        projects.Tie(home, temp.Root);
        Assert.Contains("“home”", Assert.Throws<GraftException>(() => projects.Untie(Provider.Claude, temp.Root, work)).Message);
        Assert.Equal(home, Assert.Single(projects.All()).Account);
        Assert.True(projects.Untie(Provider.Claude, temp.Root, home));
        Assert.False(projects.Untie(Provider.Claude, temp.Root, home));
    }

    [Fact]
    public void AWordThatIsNoAccountIsToldHowToReachTheCommand()
    {
        string Said(params string[] rest) => Assert.Throws<GraftException>(() => AccountCommands.WhomToRun(store, Provider.Claude, rest, temp.Root)).Message;
        Assert.DoesNotContain("--", Said("exec"));
        projects.Tie(home, temp.Root);
        Assert.EndsWith("omnigraft run claude -- exec ...", Said("exec", "x"));
        Assert.EndsWith("omnigraft run claude -- ...", Said("fix the test"));
        Assert.Contains("No Claude account called 'exec'", Said("exec"));
    }

    [Fact]
    public void WhatCannotBeUsedIsRefused()
    {
        Assert.Throws<GraftException>(() => projects.Tie(work, temp.At("not there")));
        Assert.Throws<GraftException>(() => projects.Tie(work, @"\\server\share"));
        store.Remove(Provider.Claude, "home", deleteData: true);
        Assert.Contains("removed meanwhile", Assert.Throws<GraftException>(() => projects.Tie(home, temp.Root)).Message);
        var list = temp.File("[{]", "store", "projects.json");
        Assert.Contains("can’t be read", Assert.Throws<GraftException>(() => projects.For(Provider.Claude, temp.Root)).Message);
        Assert.Throws<GraftException>(() => projects.Tie(work, temp.Root));
        Assert.Equal("[{]", File.ReadAllText(list));
    }

    [Theory]
    [InlineData("work -- x|work|x")]
    [InlineData("|home|")]
    [InlineData("-- work|home|work")]
    [InlineData("--resume x|home|--resume x")]
    [InlineData("-p -- x|home|-p -- x")]
    public void ANameWinsAndWhatBeginsWithAHyphenIsForTheCommand(string line)
    {
        var parts = line.Split('|');
        projects.Tie(home, temp.Root);
        var (account, rest, why) = AccountCommands.WhomToRun(store, Provider.Claude, parts[0].Split(' ', StringSplitOptions.RemoveEmptyEntries), temp.Root);
        Assert.Equal((parts[1], parts[2]), (account.Name, string.Join(' ', rest)));
        Assert.Equal(parts[1] == "home" ? $"Using Claude (home), because {temp.Root} is tied to it." : null, why);
    }
}
