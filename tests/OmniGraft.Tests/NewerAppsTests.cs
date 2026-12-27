using System.Text.Json;
using System.Text.Json.Serialization;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>Accounts of apps that versions before 0.7.32 don't know. Those refuse a whole list with one of them in it, so whoever goes back to one would lose sight of all accounts.</summary>
public sealed partial class NewerAppsTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    public NewerAppsTests() => store = new(temp.At("store"));
    public void Dispose() => temp.Dispose();

    private string At(string name) => Path.Combine(store.Root, name);
    private string Text(string name) => File.ReadAllText(At(name));

    /// As in 0.7.28: the enum, and what makes the list invalid.
    [JsonConverter(typeof(JsonStringEnumConverter<OldApp>))] private enum OldApp { Claude, ChatGpt, Antigravity }
    private sealed record OldAccount(OldApp Provider, string Name);
    private sealed record OldFolder(string App, string Account);
    private IReadOnlyList<OldAccount> AsBefore(string name) => File.Exists(At(name)) ? JsonSerializer.Deserialize<List<OldAccount>>(Text(name))! : [];

    private void ChooseAll(Provider app)
    {
        var account = store.Add(app, "work");
        store.Describe(app, "work", "first", "note", true, null, ["second"]);
        store.Mark(app, "work", "AB", "Teal");
        store.Describe(app, "default", "own", "my note", false, null, ["other"]);
        store.Mark(app, "default", "C", null);
        new AccountStarts(store.Root).Save(account, new() { Options = "--model x" });
        new ProjectFolders(store).Tie(account, temp.Folder("project " + app));
    }

    [Fact]
    public void An_older_version_can_read_all_that_is_saved()
    {
        foreach (var app in Enum.GetValues<Provider>()) ChooseAll(app);
        Assert.Equal([OldApp.Claude, OldApp.ChatGpt, OldApp.Antigravity], AsBefore("accounts.json").Select(a => a.Provider));
        Assert.Equal([OldApp.Claude, OldApp.ChatGpt, OldApp.Antigravity], AsBefore("defaults.json").Select(a => a.Provider));
        Assert.Equal(["claude", "chatgpt", "antigravity"], JsonSerializer.Deserialize<List<OldFolder>>(Text("projects.json"))!.Select(f => f.App));
        // The only others with a word of them. Versions before keep an app there that they don't know, as tags.json, marks.json and starts.json have it as a plain word.
        var named = Directory.GetFiles(store.Root).Where(f => File.ReadAllText(f) is var its && (its.Contains("kimi", StringComparison.OrdinalIgnoreCase) || its.Contains("grok", StringComparison.OrdinalIgnoreCase))).Select(Path.GetFileName).Order();
        Assert.Equal(["marks.json", "more-accounts.json", "more-defaults.json", "more-projects.json", "starts.json", "tags.json"], named);
    }

    [Fact]
    public void All_of_it_is_there_again()
    {
        foreach (var app in Enum.GetValues<Provider>()) ChooseAll(app);
        var again = new AccountStore(store.Root);
        Assert.Equal(Enum.GetValues<Provider>().SelectMany(p => new[] { (p, "default"), (p, "work") }), again.All().Select(a => (a.Provider, a.Name)));
        foreach (var app in Enum.GetValues<Provider>())
        {
            var (its, own) = (again.Find(app, "work"), again.Find(app, "default"));
            Assert.Equal(("first|second", "note", true, "AB", "Teal"), (string.Join('|', its.Tags), its.Note, its.Paused, its.Initials, its.Colour));
            Assert.Equal(("own|other", "my note", "C"), (string.Join('|', own.Tags), own.Note, own.Initials));
        }
        Assert.Equal(5, new ProjectFolders(again).All().Count);
        // Changed and taken away like the others.
        foreach (var app in new[] { Provider.Kimi, Provider.Grok })
        {
            again.Rename(app, "work", "job");
            Assert.Equal("job", new ProjectFolders(again).All().Single(f => f.App == app).Name);
            again.Remove(app, "job", deleteData: true);
        }
        Assert.Equal(3, new AccountStore(store.Root).Saved().Count);
        Assert.Equal("[]", Text("more-accounts.json"));
    }

    [Fact]
    public void Without_them_nothing_is_saved_that_was_not_before()
    {
        foreach (var app in new[] { Provider.Claude, Provider.ChatGpt, Provider.Antigravity }) ChooseAll(app);
        Assert.Empty(Directory.GetFiles(store.Root, "more-*"));
    }

    [Fact]
    public void Each_list_is_changed_only_for_its_own_apps()
    {
        store.Add(Provider.Claude, "work");
        var before = File.GetLastWriteTimeUtc(At("accounts.json")).AddMinutes(-5);
        File.SetLastWriteTimeUtc(At("accounts.json"), before);
        store.Add(Provider.Kimi, "work");
        Assert.Equal(before, File.GetLastWriteTimeUtc(At("accounts.json")));
    }

    [Fact]
    public void Only_accounts_of_them_are_no_lost_list()
    {
        store.Add(Provider.Kimi, "work");
        Assert.False(store.HasLostList);
        Assert.Equal("[]", Text("accounts.json"));
        Assert.Single(store.ForBackup(), a => a.Id != Account.DefaultName);
        Assert.Empty(store.LeftFolders());
    }

    [Fact]
    public void A_list_that_is_gone_or_damaged_is_noticed_and_costs_only_its_own_accounts()
    {
        store.Add(Provider.Claude, "work");
        store.Add(Provider.Grok, "job");
        var saved = store.ForBackup();
        var others = Text("accounts.json");
        File.Delete(At("more-accounts.json"));
        Assert.True(store.HasLostList);
        // Or the folder of an account would look left over, and could be deleted.
        Assert.Throws<GraftException>(() => store.LeftFolders());
        store.Restore(saved);
        Assert.Equal(others, Text("accounts.json"));
        Assert.Equal(["work", "job"], store.Saved().Select(a => a.Name));

        File.WriteAllText(At("more-accounts.json"), "[{");
        Assert.Equal(["more-accounts.json"], store.Damaged());
        Assert.Contains("more-accounts.json", Assert.Throws<DamagedException>(() => store.Saved()).Message);
        store.Restore(saved);
        Assert.Equal(others, Text("accounts.json"));
        Assert.Equal(["work", "job"], store.Saved().Select(a => a.Name));
        Assert.True(File.Exists(At("more-accounts.damaged.json")));

        // And the other way round.
        var more = Text("more-accounts.json");
        File.Delete(At("accounts.json"));
        store.Restore(saved);
        Assert.Equal(more, Text("more-accounts.json"));
        Assert.Equal(["work", "job"], store.Saved().Select(a => a.Name));
    }

    [Fact]
    public void One_in_the_wrong_list_is_damage()
    {
        store.Add(Provider.Grok, "job");
        File.WriteAllText(At("accounts.json"), Text("more-accounts.json"));
        // It would be there twice.
        Assert.Equal(["accounts.json"], store.Damaged());
    }

    [Fact]
    public void A_file_with_accounts_brings_them_to_another_PC()
    {
        store.Add(Provider.Kimi, "work");
        store.Add(Provider.Claude, "work");
        var file = temp.At("accounts.omnigraft");
        AccountFile.Save(store, file, store.Saved(), null, false, _ => false, []);
        var there = new AccountStore(temp.At("there"));
        var offers = AccountFile.Look(there, file, null, [], temp.At("none"));
        there.AddAll(offers, false, [], _ => false);
        Assert.Equal([Provider.Claude, Provider.Kimi], there.Saved().Select(a => a.Provider));
        Assert.Equal([Provider.Claude, Provider.Kimi], new AccountStore(there.Root).Saved().Select(a => a.Provider));
    }

    [Fact]
    public void They_count_as_lists_of_the_person_and_go_with_the_rest()
    {
        foreach (var name in new[] { "more-accounts.json", "more-defaults.json", "more-projects.json" })
        {
            Assert.Equal(OwnKind.Lists, OwnFiles.KindOf([name], DateTime.UtcNow, DateTime.UtcNow));
            Assert.Contains(name, Erase.Items);
        }
    }
}
