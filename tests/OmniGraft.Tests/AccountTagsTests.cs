using System.Text.Json.Nodes;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class AccountTagsTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    public AccountTagsTests() => store = new(temp.At("store"));
    public void Dispose() => temp.Dispose();

    private string TagFile => Path.Combine(store.Root, "tags.json");
    private Account Tag(string name, params string[] tags) => store.Describe(Provider.Claude, name, tags.FirstOrDefault(), null, false, null, [.. tags.Skip(1)]);
    private IReadOnlyList<string> TagsOf(string name) => new AccountStore(store.Root).Find(Provider.Claude, name).Tags;

    [Fact]
    public void TagsAndTheOrderAreThereAfterARestart()
    {
        foreach (var name in new[] { "a", "b", "c" }) store.Add(Provider.Claude, name);
        Tag("b", "Client", "Berlin", "client", " Night  shift ", "");
        Tag("default", "Mine", "Home");
        store.Move(Provider.Claude, "c", "a", after: false);
        store.Rename(Provider.Claude, "b", "bee");
        Assert.Equal(["Client", "Berlin", "Night shift"], TagsOf("bee"));
        Assert.Equal(["Mine", "Home"], TagsOf("default"));
        Assert.Equal(["c", "a", "bee"], new AccountStore(store.Root).Saved().Select(a => a.Name));
        // What says nothing about them leaves them.
        store.Describe(Provider.Claude, "bee", "Client", "note", true, null);
        Assert.Equal(3, TagsOf("bee").Count);
        Tag("bee");
        Tag("default");
        Assert.Empty(TagsOf("bee"));
        Assert.Equal("[]", File.ReadAllText(TagFile));
    }

    [Fact]
    public void AGroupFromBeforeIsTheFirstTagAndNoFileIsMadeForIt()
    {
        store.Add(Provider.Claude, "a");
        store.Describe(Provider.Claude, "a", "Smith, Jones & Co", null, false, null);
        Assert.Equal(["Smith, Jones & Co"], TagsOf("a"));
        Assert.False(File.Exists(TagFile));
    }

    [Fact]
    public void AnOlderVersionThatSavesTheListsKeepsTheTags()
    {
        store.Add(Provider.Claude, "a");
        Tag("a", "Client", "Berlin");
        Tag("default", "Mine", "Home");
        foreach (var name in new[] { "accounts.json", "defaults.json" })
        {
            var (path, known) = (Path.Combine(store.Root, name), new[] { "Provider", "Name", "DataDir", "HomeDir", "Imported", "Source", "Created", "Group", "Note", "Paused", "ReadFrom", "LimitsOnly" });
            var list = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
            foreach (var entry in list.OfType<JsonObject>())
            {
                // It writes only what it knows, and here its person took the group away.
                foreach (var key in entry.Select(p => p.Key).Where(k => !known.Contains(k, StringComparer.OrdinalIgnoreCase) || k.Equals("group", StringComparison.OrdinalIgnoreCase)).ToList()) entry.Remove(key);
            }
            File.WriteAllText(path, list.ToJsonString());
        }
        Assert.Equal(["Berlin"], TagsOf("a"));
        Assert.Equal(["Home"], TagsOf("default"));
    }

    [Theory]
    [InlineData("a")]
    [InlineData("default")]
    public void A_note_alone_leaves_the_tags_that_somebody_else_changed(string name)
    {
        if (name == "a") store.Add(Provider.Claude, name);
        Tag(name, "Client", "Berlin");
        Tag(name, "Urgent", "Paris");
        store.Describe(Provider.Claude, name, null, "note", false, null);
        Assert.Equal(["Urgent", "Paris"], TagsOf(name));
        Assert.Equal("note", store.Find(Provider.Claude, name).Note);
        // An empty one takes the first away.
        store.Describe(Provider.Claude, name, "", "note", false, null, []);
        Assert.Empty(TagsOf(name));
    }

    [Fact]
    public void ANewAccountHasNoTagsOfARemovedOne()
    {
        store.Add(Provider.Claude, "a");
        Tag("a", "Client", "Berlin");
        var text = File.ReadAllText(TagFile);
        store.Remove(Provider.Claude, "a", true);
        Assert.Equal("[]", File.ReadAllText(TagFile));
        // Also when an older version removed it, which leaves the file as it was.
        File.WriteAllText(TagFile, text);
        store.Add(Provider.Claude, "a");
        Assert.Empty(TagsOf("a"));
    }

    [Theory]
    [InlineData("{ oops")]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("[{\"App\":\"claude\"}]")]
    public void TagsThatCannotBeReadHideNoAccountAndAreNotWrittenOver(string text)
    {
        store.Add(Provider.Claude, "a");
        store.Add(Provider.Claude, "b");
        Tag("a", "Client", "Berlin");
        File.WriteAllText(TagFile, text);
        Assert.Equal(["Client"], TagsOf("a"));
        // Other changes go on.
        store.Move(Provider.Claude, "b", "a", after: false);
        store.Describe(Provider.Claude, "a", "Client", "note", false, null);
        Assert.Equal(["b", "a"], store.Saved().Select(a => a.Name));
        Assert.Contains("nothing was changed", Assert.Throws<GraftException>(() => Tag("a", "Other", "Paris")).Message);
        Assert.Equal("Client", store.Find(Provider.Claude, "a").Group);
        Assert.Equal(text, File.ReadAllText(TagFile));
    }

    [Theory]
    [InlineData("Client, Berlin", "Client|Berlin")]
    [InlineData(" #Client ;; client,\n Berlin ,", "Client|Berlin")]
    [InlineData("Smith, Jones & Co", "Smith, Jones & Co")]
    [InlineData("New, Smith, Jones & Co, Berlin", "New|Smith, Jones & Co|Berlin")]
    [InlineData("Smith, Jones & Company", "Smith|Jones & Company")]
    [InlineData("", "")]
    public void TagsAreReadAsTheyAreTyped(string typed, string tags) =>
        Assert.Equal(tags, string.Join("|", AccountTags.In(typed, [], ["Smith, Jones & Co"])));

    [Fact]
    public void LongAndManyTagsAreCut()
    {
        var tags = AccountTags.In(string.Join(",", Enumerable.Range(10, 30).Select(i => i + new string('x', 60))), [], []);
        Assert.Equal((20, 40), (tags.Count, tags[0].Length));
        store.Add(Provider.Claude, "a");
        Tag("a", [.. tags]);
        Assert.Equal(tags, TagsOf("a"));
        // A group that was as long as it could be opens and saves as it was.
        Assert.Equal(tags, AccountTags.In(string.Join(", ", tags), tags, []));
    }

    [Theory]
    // Whatever is in them, those of the account stay, also beside a new one.
    [InlineData("#1 client, #, New", "#1 client|#", "", "#1 client|#|New")]
    [InlineData("#New", "", "", "New")]
    // Another account's tag with a comma is one tag, but not when this account has its parts.
    [InlineData("Smith, Jones, New", "", "Smith, Jones", "Smith, Jones|New")]
    [InlineData("#1 client", "", "#1 client", "#1 client")]
    [InlineData("A, B, New", "A|B", "A, B", "A|B|New")]
    [InlineData("A, B, A, B", "A|B", "A, B", "A|B|A, B")]
    [InlineData("A, B, C, A, B", "A|B, C|A, B", "", "A|B, C|A, B")]
    [InlineData("smith, jones", "", "Smith, Jones", "smith, jones")]
    public void TagsThatAreKnownStayWhole(string typed, string own, string known, string tags) =>
        Assert.Equal(tags, string.Join("|", AccountTags.In(typed, own.Split('|', StringSplitOptions.RemoveEmptyEntries), known.Split('|', StringSplitOptions.RemoveEmptyEntries))));

    [Fact]
    public void TagsAreComparedWithoutTheLanguageOfThePc()
    {
        // Equal in a language, but of another length.
        Assert.Equal(["a", "b"], AccountTags.In("a, b", ["a, b\u200F"], []));
        Assert.Equal(["Caf\u00E9", "x"], AccountTags.In("Caf\u00E9, x", ["Cafe\u0301, x"], []));
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new("tr-TR");
            store.Add(Provider.Claude, "a");
            Tag("a", "FILE", "file", "Berlin", "BERLIN");
            Assert.Equal(["FILE", "Berlin"], TagsOf("a"));
            Assert.Equal(["FILE"], AccountTags.In("FILE, file", [], []));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    [Theory]
    [InlineData("\U0001F680", 39, 39)]
    [InlineData("\U0001F468\u200D\U0001F469\u200D\U0001F467", 38, 38)]
    [InlineData("e\u0301", 39, 39)]
    [InlineData("\U0001F680", 38, 40)]
    public void ASignIsNeverCutInHalf(string sign, int before, int left)
    {
        var text = new string('x', before) + sign + "yyy";
        Assert.Equal(left, Assert.Single(AccountTags.In(text, [], [])).Length);
        store.Add(Provider.Claude, "a");
        Tag("a", text, "B" + text[1..]);
        Assert.All(TagsOf("a"), t => Assert.Equal(left, t.Length));
        var note = store.Describe(Provider.Claude, "a", null, new string('n', 160) + text, false, null).Note!;
        Assert.Equal(160 + left, note.Length);
        // One sign with any number of parts is cut all the same.
        Assert.Equal(40, ChatNote.Tidy("e" + new string('\u0301', 60), 40).Length);
    }

    private static T Locked<T>(string file, Func<T> action)
    {
        File.SetAttributes(file, FileAttributes.ReadOnly);
        try { return action(); }
        finally { File.SetAttributes(file, FileAttributes.Normal); }
    }

    [Theory]
    [InlineData("a", "accounts.json")]
    [InlineData("a", "tags.json")]
    [InlineData("default", "defaults.json")]
    [InlineData("default", "tags.json")]
    public void ASaveThatFailsHalfwayLosesNoTag(string name, string file)
    {
        store.Add(Provider.Claude, "a");
        store.Add(Provider.Claude, "b");
        Tag(name, "Client", "Berlin", "Night");
        string All() => string.Join("\n", Directory.EnumerateFiles(store.Root, "*.json").Order().Select(f => f + File.ReadAllText(f)));
        var before = All();
        Locked(Path.Combine(store.Root, file), () =>
        {
            // The second tag becomes the first one, and so goes from one file to the other.
            Assert.Throws<GraftException>(() => Tag(name, "Berlin"));
            if (name != "default") Assert.Throws<GraftException>(() => store.Remove(Provider.Claude, name, false));
            return 0;
        });
        Assert.Equal(before, All());
        Assert.Equal(["Client", "Berlin", "Night"], TagsOf(name));
        Tag(name, "Berlin");
        Assert.Equal(["Berlin"], TagsOf(name));
    }

    [Fact]
    public void TheFirstTagsFileGoesAgainWhenTheListCannotBeSaved()
    {
        store.Add(Provider.Claude, "a");
        Locked(Path.Combine(store.Root, "accounts.json"), () => Assert.Throws<GraftException>(() => Tag("a", "Client", "Berlin")));
        Assert.False(File.Exists(TagFile));
        Assert.Empty(TagsOf("a"));
    }

    [Fact]
    public void WhatTheAppsOwnAccountIsGivenNeedsOnlyItsFiles()
    {
        store.Add(Provider.Claude, "a");
        // Or it would say that nothing was saved, although it was.
        Locked(Path.Combine(store.Root, "accounts.json"), () => Tag("default", "Mine", "Home"));
        Assert.Equal(["Mine", "Home"], TagsOf("default"));
    }

    [Fact]
    public void TheSavedTagsAreReadAnewOrItIsSaidThatTheyCannotBe()
    {
        var account = store.Add(Provider.Claude, "a");
        Tag("a", "Client", "Berlin");
        Tag("default", "Mine", "Home");
        // What is on screen can be from before.
        Assert.Equal(["Client", "Berlin"], store.TagsOf(account));
        Assert.Equal(["Mine", "Home"], store.TagsOf(Account.Default(Provider.Claude)));
        File.WriteAllText(TagFile, "{ oops");
        Assert.Contains(TagFile, Assert.Throws<GraftException>(() => store.TagsOf(account)).Message);
        File.Delete(TagFile);
        Assert.Equal(["Client"], store.TagsOf(account));
    }
}
