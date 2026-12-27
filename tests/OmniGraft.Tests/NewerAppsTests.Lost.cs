using System.Text.Json.Nodes;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// What is wrong with one of the two files of each list costs nothing of the other.
public sealed partial class NewerAppsTests
{
    [Fact]
    public void A_lost_list_is_named_alone_and_ends_with_the_next_change_of_any_account()
    {
        store.Add(Provider.Claude, "work");
        store.Add(Provider.Kimi, "moon");
        File.Delete(At("more-accounts.json"));
        Assert.Equal(["more-accounts.json"], Assert.Throws<DamagedException>(() => store.ForBackup()).Files);
        store.Rename(Provider.Claude, "work", "job");
        Assert.Equal("[]", Text("more-accounts.json"));
        Assert.Contains(store.ForBackup(), a => a.Name == "job");
        // Its folder is one of a removed account by now.
        Assert.Single(store.LeftFolders());
    }

    [Theory]
    [InlineData("defaults.json", Provider.Kimi, Provider.Grok)]
    [InlineData("more-defaults.json", Provider.Claude, Provider.ChatGpt)]
    public void A_damaged_file_of_the_usual_accounts_costs_only_the_notes_in_it(string damaged, Provider app, Provider other)
    {
        foreach (var one in Enum.GetValues<Provider>()) ChooseAll(one);
        File.WriteAllText(At(damaged), "[{");
        Assert.Equal("my note", store.Find(app, "default").Note);
        // Their tags and marks are in files of their own.
        var its = store.Find(damaged == "defaults.json" ? Provider.Claude : Provider.Kimi, "default");
        Assert.Equal((null, "other"), (its.Note, its.MoreTags));
        store.Describe(app, "default", "own", "new note", false, null, ["other"]);
        Assert.Equal(("new note", "my note", "own|other"), (store.Find(app, "default").Note, store.Find(other, "default").Note, string.Join('|', store.Find(other, "default").Tags)));
        Assert.Equal("[{", Text(damaged));
    }

    [Theory]
    [InlineData("defaults.json", Provider.Claude)]
    [InlineData("more-defaults.json", Provider.Kimi)]
    public void Notes_of_the_usual_accounts_that_cannot_be_read_are_never_written_over(string file, Provider app)
    {
        foreach (var one in Enum.GetValues<Provider>()) ChooseAll(one);
        var was = Text(file);
        using (new FileStream(At(file), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Throws<GraftException>(() => store.Describe(app, "default", "own", "new note", false, null, ["other"]));
        Assert.Equal(was, Text(file));
        File.WriteAllText(At(file), "[{");
        store.Describe(app, "default", "own", "new note", false, null, ["other"]);
        Assert.Equal("new note", store.Find(app, "default").Note);
        Assert.Equal("[{", Text(Path.ChangeExtension(file, null) + ".damaged.json"));
    }

    [Fact]
    public void Erasing_knows_every_file_that_is_written_for_them()
    {
        ChooseAll(Provider.Kimi);
        foreach (var name in new[] { "more-accounts.damaged.json", "more-defaults.damaged-2.json" }) File.WriteAllText(At(name), "[{");
        foreach (var name in new[] { @"icons\kimi-work.ico", @"icons\grok-work.ico", @"backups\more-list was missing.txt" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(At(name))!);
            File.WriteAllText(At(name), "");
        }
        store.KeepList(DateTimeOffset.UtcNow);
        store.Remove(Provider.Kimi, "work", deleteData: true);
        var binned = 0;
        Assert.Empty(Erase.Rest(store, f => Directory.Move(f, temp.At($"bin{++binned}")), new(_ => new("T:", 1L << 40, 0, Enumerable.Range(1, binned).Select(n => $"{n}").ToHashSet()))));
    }

    /// Versions before would call a file with an app that they don't know damaged.
    [Theory]
    [InlineData(null)]
    [InlineData("Seven-blue-hats-91")]
    public void A_file_with_accounts_of_them_says_that_a_newer_version_made_it(string? password)
    {
        store.Add(Provider.Claude, "work");
        store.Add(Provider.Kimi, "moon");
        int Version(IReadOnlyList<Account> accounts)
        {
            var file = temp.At($"{accounts.Count}.omnigraft-accounts");
            AccountFile.Save(store, file, accounts, password, true, _ => false, []);
            Assert.Equal(accounts.Count, AccountFile.Look(new(temp.At("there")), file, password, [], temp.At("none")).Count);
            return (int)JsonNode.Parse(File.ReadAllText(file))!["version"]!;
        }
        Assert.Equal((2, 1), (Version(store.Saved()), Version([store.Find(Provider.Claude, "work")])));
    }

    [Fact]
    public void An_assistant_is_told_of_all_five_apps()
    {
        foreach (var app in Enum.GetValues<Provider>()) Assert.Contains(Providers.Label(app), McpAnswers.Instructions);
        Assert.Contains("can't read", McpAnswers.Instructions);
    }
}
