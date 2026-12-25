using System.Text.Json.Nodes;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class AccountMarksTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    public AccountMarksTests() => store = new(temp.At("store"));
    public void Dispose() => temp.Dispose();

    private string MarkFile => Path.Combine(store.Root, "marks.json");
    private (string?, string?) MarkOf(string name) => new AccountStore(store.Root).Find(Provider.Claude, name) is var a ? (a.Initials, a.Colour) : default;

    [Theory]
    [InlineData("nw", "nw")]
    [InlineData(" n w x", "nw")]
    [InlineData("👨‍👩‍👧‍👦👍🏽x", "👨‍👩‍👧‍👦👍🏽")]
    [InlineData("e\u0301a\u0300o", "e\u0301a\u0300")]
    [InlineData("שלום", "של")]
    [InlineData("مكتب", "مك")]
    [InlineData("🇩🇪🇫🇷🇮🇹", "🇩🇪🇫🇷")]
    [InlineData("a\u202Eb\u0007", "ab")]
    [InlineData("\u0301", null)]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void InitialsAreTheFirstTwoSignsAndNoneIsCut(string? typed, string? kept) => Assert.Equal(kept, AccountMarks.Initials(typed));

    [Fact]
    public void ASignWithNoEndIsLeftOut()
    {
        Assert.Equal("b", AccountMarks.Initials("a" + new string('\u0301', 400) + "b"));
        // Half of an emoji.
        Assert.Equal("b", AccountMarks.Initials("\uD83D" + "b"));
    }

    [Fact]
    public void MarksAreThereAfterARestartAndGoWithTheirAccount()
    {
        store.Add(Provider.Claude, "a");
        Assert.False(File.Exists(MarkFile));
        store.Mark(Provider.Claude, "a", "nw", "teal");
        store.Mark(Provider.Claude, "default", "🏠", "no such colour");
        store.Rename(Provider.Claude, "a", "b");
        store.Describe(Provider.Claude, "b", "Client", "note", false, null);
        store.Describe(Provider.Claude, "default", "Mine", null, false, null);
        Assert.Equal(("nw", "Teal"), MarkOf("b"));
        Assert.Equal(("🏠", null), MarkOf("default"));
        Assert.DoesNotContain("Teal", File.ReadAllText(Path.Combine(store.Root, "accounts.json")));
        store.Mark(Provider.Claude, "default", "", null);
        var text = File.ReadAllText(MarkFile);
        store.Remove(Provider.Claude, "b", true);
        Assert.Equal("[]", File.ReadAllText(MarkFile));
        // Also when an older version removed it, which leaves the file as it was.
        File.WriteAllText(MarkFile, text);
        store.Add(Provider.Claude, "a");
        Assert.Equal((null, null), MarkOf("a"));
    }

    [Fact]
    public void WhatANewerVersionSavedStaysUnlessThePersonChangesIt()
    {
        store.Add(Provider.Claude, "a");
        store.Add(Provider.Claude, "b");
        store.Mark(Provider.Claude, "a", "nw", "Teal");
        store.Mark(Provider.Claude, "b", "x", null);
        File.WriteAllText(MarkFile, File.ReadAllText(MarkFile).Replace("\"Teal\"", "\"Silver\"").Replace("\"App\"", "\"Shape\": \"round\", \"App\""));
        Assert.Equal(("nw", null), MarkOf("a"));
        store.Mark(Provider.Claude, "a", "cl", null);
        var text = File.ReadAllText(MarkFile);
        Assert.Contains("Silver", text);
        Assert.Equal(2, text.Split("round").Length - 1);
        Assert.Equal(("cl", null), MarkOf("a"));
        store.Mark(Provider.Claude, "a", null, "Pink");
        Assert.Equal(("cl", "Pink"), MarkOf("a"));
        Assert.DoesNotContain("Silver", File.ReadAllText(MarkFile));
    }

    [Fact]
    public void OnlyWhatIsHandedOverIsChanged()
    {
        store.Add(Provider.Claude, "a");
        store.Mark(Provider.Claude, "a", "nw", "Teal");
        store.Mark(Provider.Claude, "a", null, "Pink");
        Assert.Equal(("nw", "Pink"), MarkOf("a"));
        store.Mark(Provider.Claude, "a", "", null);
        Assert.Equal((null, "Pink"), MarkOf("a"));
    }

    [Fact]
    public void AnOlderVersionThatSavesTheListKeepsTheMarks()
    {
        store.Add(Provider.Claude, "a");
        store.Mark(Provider.Claude, "a", "nw", "Teal");
        var path = Path.Combine(store.Root, "accounts.json");
        var list = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
        string[] known = ["Provider", "Name", "DataDir", "HomeDir", "Imported", "Created", "NameFromEmail"];
        foreach (var entry in list.OfType<JsonObject>()) foreach (var key in entry.Select(p => p.Key).Except(known).ToList()) entry.Remove(key);
        File.WriteAllText(path, list.ToJsonString());
        Assert.Equal(("nw", "Teal"), MarkOf("a"));
    }

    [Theory]
    [InlineData("{ oops")]
    [InlineData("[null]")]
    [InlineData("[{\"App\":\"claude\"}]")]
    public void MarksThatCannotBeReadHideNoAccountAndAreNotWrittenOver(string text)
    {
        store.Add(Provider.Claude, "a");
        File.WriteAllText(MarkFile, text);
        store.Describe(Provider.Claude, "a", "Client", "note", false, null);
        Assert.Equal("note", store.Find(Provider.Claude, "a").Note);
        Assert.Contains("holds initials and colours", Assert.Throws<GraftException>(() => store.Mark(Provider.Claude, "a", "x", null)).Message);
        Assert.Equal(text, File.ReadAllText(MarkFile));
    }

    [Fact]
    public void WhenTheListCannotBeSavedTheMarksAreAsTheyWere()
    {
        store.Add(Provider.Claude, "a");
        store.Mark(Provider.Claude, "a", "nw", "Teal");
        var (before, list) = (File.ReadAllText(MarkFile), Path.Combine(store.Root, "accounts.json"));
        File.SetAttributes(list, FileAttributes.ReadOnly);
        try { Assert.Throws<GraftException>(() => store.Remove(Provider.Claude, "a", false)); }
        finally { File.SetAttributes(list, FileAttributes.Normal); }
        Assert.Equal(before, File.ReadAllText(MarkFile));
    }

    [Fact]
    public void AFileWithAccountsBringsTheMarksAlongAndTrustsNoneOfThem()
    {
        var (there, file) = (new AccountStore(temp.At("there")), temp.At("my" + AccountFile.Ending));
        store.Add(Provider.Claude, "a");
        store.Mark(Provider.Claude, "a", "nw", "Teal");
        AccountFile.Save(store, file, store.Saved(), null, false, _ => false, []);
        var added = Assert.Single(there.AddAll(AccountFile.Look(there, file, null, [], temp.At("switcher")), true, [], _ => false));
        Assert.Equal(("nw", "Teal"), (added.Initials, added.Colour));
        Assert.Equal(("nw", "Teal"), (there.Saved()[0].Initials, there.Saved()[0].Colour));
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"nw\"", "\"\\u202Eabcdef\"").Replace("\"Teal\"", "\"#ff0000\""));
        var offer = Assert.Single(AccountFile.Look(new AccountStore(temp.At("third")), file, null, [], temp.At("switcher")));
        Assert.Equal(("ab", null), (offer.Initials, offer.Colour));
    }
}
