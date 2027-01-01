using System.Net;
using System.Text;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// Made-up repositories only, answered by the test itself.
public sealed class SkillSourceTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    private readonly Hub hub = new();
    private readonly HttpClient web;
    public SkillSourceTests() => (store, web) = (new(temp.At("own")), new(hub));
    public void Dispose() { web.Dispose(); temp.Dispose(); }

    private SkillOrigins Origins => new(store.Root);
    private ToolShelf Shelf => new(temp.At("person")) { WhyInUse = _ => null, Recycle = f => Directory.Move(f, temp.At("bin" + Guid.NewGuid())), Origins = Origins };

    /// A GitHub with one repository, ada/tools.
    private sealed class Hub : HttpMessageHandler
    {
        public string Commit { get; set; } = new('a', 40);
        public Dictionary<string, (string Mode, byte[] Bytes)> Files { get; } = [];
        public string[] Branches { get; set; } = ["HEAD"];
        public bool IsCut { get; set; }
        public Func<HttpRequestMessage, HttpResponseMessage?>? First { get; set; }
        public List<HttpRequestMessage> Asked { get; } = [];
        public void Put(string path, string text, string mode = "100644") => Files[path] = (mode, Encoding.UTF8.GetBytes(text));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            lock (Asked) Asked.Add(request);
            if (First?.Invoke(request) is { } own) return Task.FromResult(own);
            var at = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath);
            HttpResponseMessage Of(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
            const string repo = "/repos/ada/tools/";
            if (at.StartsWith(repo + "commits/")) return Task.FromResult(Branches.Contains(at[(repo + "commits/").Length..]) ? Of(Encoding.UTF8.GetBytes(Commit)) : new(HttpStatusCode.UnprocessableEntity));
            if (at == $"{repo}git/trees/{Commit}") return Task.FromResult(Of(JsonSerializer.SerializeToUtf8Bytes(new { truncated = IsCut, tree = Files.Select(f => new { path = f.Key, mode = f.Value.Mode, type = f.Value.Mode == "160000" ? "commit" : "blob", sha = SkillSource.CodeOf(f.Value.Bytes), size = f.Value.Bytes.Length }) })));
            if (at.StartsWith($"/ada/tools/{Commit}/") && Files.TryGetValue(at[$"/ada/tools/{Commit}/".Length..], out var its)) return Task.FromResult(Of(its.Bytes));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private void Fill()
    {
        hub.Put("README.md", "about");
        hub.Put("skills/tidy/SKILL.md", "---\nname: tidy\ndescription: Tidies\n---\nOne\nTwo\n");
        hub.Put("skills/tidy/scripts/run it.py", "print(1)");
        hub.Put("skills/tidy/notes", "#!", "100755");
        hub.Put("skills/other/SKILL.md", "other");
    }

    [Theory]
    [InlineData("ada/tools", "ada|tools|")]
    [InlineData("https://github.com/ada/tools.git", "ada|tools|")]
    [InlineData("github.com/ada/tools/", "ada|tools|")]
    [InlineData("https://github.com/ada/tools/tree/main/skills/tidy?x=1", "ada|tools|main/skills/tidy")]
    [InlineData("https://github.com/ada/tools/blob/main/skills/tidy/SKILL.md", "ada|tools|main/skills/tidy")]
    [InlineData("https://gitlab.com/ada/tools", null)]
    [InlineData("https://github.com.example.com/ada/tools", null)]
    [InlineData("https://github.com/ada", null)]
    [InlineData("https://github.com/ada/tools/issues/4", null)]
    [InlineData("https://github.com/ada/tools/tree/main/a%2F..%2Fx", null)]
    [InlineData("ada/..", null)]
    [InlineData("-ada/tools", null)]
    public void An_address_is_read_as_the_browser_shows_it(string typed, string? wanted)
    {
        Assert.True(SkillSource.IsAddress(typed));
        if (wanted is null) Assert.Throws<GraftException>(() => SkillSource.Read(typed));
        else Assert.Equal(wanted, SkillSource.Read(typed) is var its ? $"{its.Owner}|{its.Name}|{string.Join('/', its.Rest)}" : "");
        Assert.False(SkillSource.IsAddress("pdf forms"));
    }

    [Theory]
    [InlineData("SKILL.md", true)]
    [InlineData("a b/c.py", true)]
    [InlineData("../x", false)]
    [InlineData("a/../x", false)]
    [InlineData("/x", false)]
    [InlineData("a//x", false)]
    [InlineData("a\\x", false)]
    [InlineData("c:x", false)]
    [InlineData("a/NUL.txt", false)]
    [InlineData("com1", false)]
    [InlineData("a./x", false)]
    [InlineData("a /x", false)]
    [InlineData(".git/hooks/x", false)]
    [InlineData("x\u202Egnp.exe", false)]
    public void Only_names_that_stay_in_the_folder_are_taken(string path, bool fits) => Assert.Equal(fits, SkillSource.IsSafe(path));

    [Fact]
    public async Task Skills_are_listed_with_what_can_run_and_come_at_one_commit()
    {
        Fill();
        var list = await SkillSource.ListAsync("ada/tools", default, web);
        Assert.Equal(["other", "tidy"], list.Skills.Select(s => s.Name));
        var its = list.Skills[1];
        Assert.Equal(["SKILL.md", "notes", "scripts/run it.py"], its.Files.Select(f => f.Name));
        Assert.Equal([false, true, true], its.Files.Select(f => f.MayRun));
        var files = await SkillSource.DownloadAsync(its, null, default, web);
        Assert.Contains("Tidies", files[0].Text);
        Assert.All(hub.Asked.Where(r => r.RequestUri!.Host == "raw.githubusercontent.com"), r => Assert.Contains(hub.Commit, r.RequestUri!.AbsolutePath));
        // Nothing about the person goes along.
        Assert.All(hub.Asked, r => Assert.Equal(["Accept", "User-Agent"], r.Headers.Select(h => h.Key).Order()));
        hub.Branches = ["feat/new"];
        Assert.Equal("tidy", Assert.Single((await SkillSource.ListAsync("https://github.com/ada/tools/tree/feat/new/skills/tidy", default, web)).Skills).Name);
        Assert.Contains("no public repository", (await Assert.ThrowsAsync<GraftException>(() => SkillSource.ListAsync("ada/tools", default, web))).Message);
    }

    [Fact]
    public async Task Links_cut_lists_and_other_content_are_refused()
    {
        Fill();
        hub.Put("skills/tidy/link", "../../README.md", "120000");
        hub.Put("skills/other/A.md", "1");
        hub.Put("skills/other/a.md", "2");
        var list = await SkillSource.ListAsync("ada/tools", default, web);
        Assert.Contains("names", list.Skills[0].WhyNot);
        Assert.Contains("link", list.Skills[1].WhyNot);
        await Assert.ThrowsAsync<GraftException>(() => SkillSource.DownloadAsync(list.Skills[1], null, default, web));
        hub.IsCut = true;
        Assert.Contains("too large", (await Assert.ThrowsAsync<GraftException>(() => SkillSource.ListAsync("ada/tools", default, web))).Message);
        hub.IsCut = false;
        foreach (var name in new[] { "skills/tidy/link", "skills/other/a.md" }) hub.Files.Remove(name);
        var its = (await SkillSource.ListAsync("ada/tools", default, web)).Skills[1];
        foreach (var other in new[] { "print(2)", "print(1) and more", "x" })
        {
            hub.First = r => r.RequestUri!.AbsolutePath.EndsWith(".py") ? new(HttpStatusCode.OK) { Content = new StringContent(other) } : null;
            await Assert.ThrowsAnyAsync<GraftException>(() => SkillSource.DownloadAsync(its, null, default, web));
        }
    }

    [Fact]
    public async Task Words_are_looked_for_and_a_limit_says_when_it_ends()
    {
        hub.First = _ => new(HttpStatusCode.OK) { Content = new StringContent("""{"items":[{"full_name":"ada/tools","description":"Tools","stargazers_count":5,"archived":false},{"full_name":"old/one","archived":true},{"full_name":"no/words","description":null}]}""") };
        Assert.Equal([new("ada/tools", "Tools", 5), new("no/words", "", 0)], await SkillSource.FindAsync(" pdf  forms&x ", default, web));
        Assert.Equal("?per_page=30&q=pdf%20forms%26x%20skill", hub.Asked[0].RequestUri!.Query);
        hub.First = _ => new(HttpStatusCode.Forbidden) { Headers = { { "x-ratelimit-reset", $"{DateTimeOffset.UtcNow.AddMinutes(9.5).ToUnixTimeSeconds()}" } } };
        Assert.Contains("10 minutes", (await Assert.ThrowsAsync<GraftException>(() => SkillSource.FindAsync("pdf", default, web))).Message);
        hub.First = _ => new(HttpStatusCode.OK) { Content = new StringContent("[") };
        await Assert.ThrowsAsync<GraftException>(() => SkillSource.FindAsync("pdf", default, web));
    }

    private async Task<(Account Account, Tool Tool)> Added()
    {
        Fill();
        var account = store.Add(Provider.Claude, "work");
        var its = (await SkillSource.ListAsync("ada/tools", default, web)).Skills[1];
        var files = await SkillSource.DownloadAsync(its, null, default, web);
        Assert.Equal("tidy", Shelf.AddSkill(account, its, files));
        Assert.Throws<GraftException>(() => Shelf.AddSkill(account, its, files));
        Assert.Throws<GraftException>(() => Shelf.AddSkill(store.Add(Provider.Claude, "b"), its, [files[0]]));
        return (account, Tidy(account));
    }
    private Tool Tidy(Account account) => Shelf.Of(account).Tools.Single(t => t.Name == "tidy");

    [Fact]
    public async Task A_skill_remembers_where_it_is_from_also_as_a_copy_and_until_it_is_removed()
    {
        var (account, tool) = await Added();
        Assert.Equal("ada/tools", tool.From);
        Assert.Equal("print(1)", File.ReadAllText(Path.Combine(tool.Path, "scripts", "run it.py")));
        Assert.Equal((hub.Commit, "HEAD", "skills/tidy"), Origins.Of(tool.Path) is { } its ? (its.Commit, its.Ref, its.Folder) : default);
        Assert.Empty(Directory.GetFileSystemEntries(Path.GetDirectoryName(tool.Path)!, "*.tmp"));
        var other = store.Add(Provider.ChatGpt, "c");
        Shelf.Copy(tool, account, other);
        Assert.Equal("ada/tools", Tidy(other).From);
        Shelf.Remove(account, tool);
        Assert.Null(Origins.Of(tool.Path));
        Assert.NotNull(Origins.Of(Tidy(other).Path));
        File.WriteAllText(Path.Combine(store.Root, SkillOrigins.FileName), "{ mine");
        var list = Shelf.Of(other);
        Assert.Equal(("", SkillOrigins.FileName), (list.Tools.Single(t => t.Name == "tidy").From, Assert.Single(list.Unread)));
        Shelf.Remove(other, Tidy(other));
        Assert.Equal("{ mine", File.ReadAllText(Path.Combine(store.Root, SkillOrigins.FileName)));
    }

    [Fact]
    public async Task A_newer_version_shows_its_changes_first_and_leaves_those_of_the_person()
    {
        var (account, tool) = await Added();
        Assert.Null(await Shelf.LookForNewerAsync(account, tool, default, web));
        // Another part of the repository changed.
        hub.Commit = new('b', 40);
        hub.Put("README.md", "new");
        Assert.Null(await Shelf.LookForNewerAsync(account, tool, default, web));
        Assert.Equal(hub.Commit, Origins.Of(tool.Path)!.Commit);

        File.WriteAllText(Path.Combine(tool.Path, "scripts", "run it.py"), "print('mine')");
        File.WriteAllText(Path.Combine(tool.Path, "my notes.md"), "mine");
        hub.Commit = new('c', 40);
        hub.Put("skills/tidy/SKILL.md", "---\nname: tidy\ndescription: Tidies\n---\nOne\nThree\n");
        hub.Put("skills/tidy/scripts/run it.py", "print(3)");
        hub.Put("skills/tidy/more", "#!/bin/sh");
        hub.Files.Remove("skills/tidy/notes");
        var update = (await Shelf.LookForNewerAsync(account, tool, default, web))!;
        Assert.Equal([("SKILL.md", SkillChangeKind.Changed), ("more", SkillChangeKind.New), ("notes", SkillChangeKind.Gone), ("scripts/run it.py", SkillChangeKind.Kept)], update.Changes.Select(c => (c.Name, c.Kind)));
        Assert.Equal("…\n  description: Tidies\n  ---\n  One\n- Two\n+ Three", update.Changes[0].Lines);
        // By what is in it, as its name says nothing.
        Assert.True(update.Changes[1].MayRun);
        Assert.Contains("Two", File.ReadAllText(Path.Combine(tool.Path, "SKILL.md")));

        File.AppendAllText(Path.Combine(tool.Path, "SKILL.md"), "x");
        Assert.Contains("meanwhile", Assert.Throws<GraftException>(() => Shelf.UpdateSkill(account, tool, update)).Message);
        File.WriteAllBytes(Path.Combine(tool.Path, "SKILL.md"), update.Changes[0].Was!);
        Shelf.UpdateSkill(account, tool, update);
        Assert.Equal(["SKILL.md", "more", "my notes.md", @"scripts\run it.py"], Directory.GetFiles(tool.Path, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(tool.Path, f)).Order(StringComparer.Ordinal));
        Assert.Contains("Three", File.ReadAllText(Path.Combine(tool.Path, "SKILL.md")));
        Assert.Equal("print('mine')", File.ReadAllText(Path.Combine(tool.Path, "scripts", "run it.py")));
        Assert.Null(await Shelf.LookForNewerAsync(account, tool, default, web));
        Assert.Single(Directory.GetDirectories(temp.At(), "bin*"));
    }

    [Fact]
    public async Task A_file_can_take_the_place_of_a_folder_and_the_other_way_round()
    {
        var (account, tool) = await Added();
        hub.Commit = new('b', 40);
        hub.Files.Remove("skills/tidy/scripts/run it.py");
        hub.Files.Remove("skills/tidy/notes");
        hub.Put("skills/tidy/scripts", "one file");
        hub.Put("skills/tidy/notes/first", "now a folder");
        File.WriteAllText(Path.Combine(tool.Path, "scripts", "mine.py"), "mine");
        var update = (await Shelf.LookForNewerAsync(account, tool, default, web))!;
        Assert.Contains("“scripts”", Assert.Throws<GraftException>(() => Shelf.UpdateSkill(account, tool, update)).Message);
        Assert.Equal("print(1)", File.ReadAllText(Path.Combine(tool.Path, "scripts", "run it.py")));
        Assert.Empty(Directory.GetFileSystemEntries(Path.GetDirectoryName(tool.Path)!, "*.tmp"));

        File.Delete(Path.Combine(tool.Path, "scripts", "mine.py"));
        Shelf.UpdateSkill(account, tool, (await Shelf.LookForNewerAsync(account, tool, default, web))!);
        Assert.Equal("one file", File.ReadAllText(Path.Combine(tool.Path, "scripts")));
        Assert.Equal("now a folder", File.ReadAllText(Path.Combine(tool.Path, "notes", "first")));
    }

    [Fact]
    public void Lines_that_come_and_go_are_marked()
    {
        Assert.Equal("", LineChanges.Of("a\nb", "a\nb"));
        Assert.Equal("+ a", LineChanges.Of("", "a\n"));
        Assert.Equal("  a\n- b\n+ x\n  c", LineChanges.Of("a\nb\nc", "a\nx\nc"));
        Assert.Null(new SkillChange("a", SkillChangeKind.New, false, null, [0, 1]).Lines);
    }
}
