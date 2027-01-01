using System.Diagnostics;
using System.Text.Json.Nodes;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// Saved sets, commands that are put together, and the updates of plugins.
public sealed class ToolSetTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    private readonly ToolShelf shelf;
    private readonly ToolSets sets;
    private string? inUse;
    public ToolSetTests()
    {
        store = new(temp.At("own"));
        shelf = new(temp.At("person")) { WhyInUse = _ => inUse, Recycle = f => Directory.Move(f, temp.At("bin" + Guid.NewGuid())), Origins = new(store.Root) };
        sets = new(store.Root, shelf);
    }
    public void Dispose() => temp.Dispose();

    private static void Write(string file, string text) { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, text); }
    private static string At(Account a, string name) => Path.Combine(TokenRecords.Home(a), name);

    private Account Filled()
    {
        var its = store.Add(Provider.Claude, "work");
        Write(At(its, ".claude.json"), """{"mcpServers":{"play":{"type":"stdio","command":"npx","args":["-y","@made/up@latest"]},"far":{"type":"http","url":"https://example.test/hush1"},"keyed":{"command":"npx","args":["-y","x"],"env":{"A_KEY":"hush2"}},"typed":{"command":"npx","args":["x","--token","hush3"]}}}""");
        Write(At(its, @"skills\tidy\SKILL.md"), "---\ndescription: Tidies\n---\n");
        Write(At(its, @"skills\tidy\node_modules\a.js"), "1");
        Write(At(its, @"commands\git\sum.md"), "---\ndescription: Sums up\nallowed-tools: Bash\n---\nSum it up\n");
        Write(At(its, @"commands\fix.md"), "Fix it\n");
        Write(At(its, @"agents\reviewer.md"), "---\ndescription: Reads\n---\n");
        return its;
    }

    [Fact]
    public void A_set_has_copies_of_all_but_what_may_have_a_key_in_it()
    {
        var from = Filled();
        var its = sets.Keep(from, " Careful ", shelf.Of(from).Tools);
        Assert.Equal(("Careful", Provider.Claude), (its.Name, its.App));
        Assert.Equal(["play", "tidy", "fix", "git:sum", "reviewer"], its.Parts.Select(p => p.Name));
        Assert.Equal("Tidies", its.Parts[1].What);
        Assert.Equal(["far", "keyed", "typed"], its.LeftOut.Order());
        Assert.DoesNotContain("hush", string.Concat(Directory.GetFiles(store.Root, "*", SearchOption.AllDirectories).Where(f => f.Contains(ToolSets.FolderName)).Select(File.ReadAllText)));
        Assert.Contains("already", Assert.Throws<GraftException>(() => sets.Keep(from, "careful", shelf.Of(from).Tools)).Message);
        Assert.Contains("can have a key", Assert.Throws<GraftException>(() => sets.Keep(from, "b", [.. shelf.Of(from).Tools.Where(t => t.Name == "keyed")])).Message);
        Assert.Throws<GraftException>(() => sets.Keep(from, "c", []));
        Assert.Single(Directory.GetDirectories(Path.Combine(store.Root, ToolSets.FolderName)));

        var to = store.Add(Provider.Claude, "new");
        Write(At(to, @"commands\fix.md"), "mine");
        inUse = "It is open.";
        Assert.Throws<GraftException>(() => sets.Give(its, to));
        inUse = null;
        var given = sets.Give(its, to);
        Assert.Equal(["play", "tidy", "git:sum", "reviewer"], given.Given);
        Assert.Equal(["fix"], given.Had);
        Assert.Empty(given.Wrong.Concat(given.NotFor));
        Assert.Equal("mine", File.ReadAllText(At(to, @"commands\fix.md")));
        Assert.True(File.Exists(At(to, @"skills\tidy\node_modules\a.js")));
        Assert.Equal(5, sets.Give(its, to).Had.Count);

        Write(Path.Combine(store.Root, ToolSets.FolderName, "odd", "set.json"), "{ mine");
        Assert.Equal((1, 1), (sets.Load().Sets.Count, sets.Load().Unread));
        sets.Drop(its);
        Assert.Empty(sets.Load().Sets);
        Assert.Throws<GraftException>(() => sets.Drop(its));
    }

    /// Codex and Grok have their connected tools beside all else in config.toml.
    [Theory]
    [InlineData(Provider.ChatGpt, "prompts")]
    [InlineData(Provider.Grok, "commands")]
    public void The_settings_of_Codex_and_Grok_are_never_written(Provider app, string commands)
    {
        var to = store.Add(app, "other");
        Write(At(to, "config.toml"), "model = \"a\"\n");
        Write(At(to, $@"{commands}\own.md"), "Own\n");
        var given = sets.Give(sets.Keep(Filled(), "All", shelf.Of(store.All().First(a => a.Name == "work")).Tools), to);
        Assert.Equal(["tidy"], given.Given);
        Assert.Equal(["play", "fix", "git:sum", "reviewer"], given.NotFor);
        var own = sets.Keep(to, "Own", shelf.Of(to).Tools);
        Assert.Equal(["tidy", "own"], own.Parts.Select(p => p.Name));
        var next = store.Add(app, "next");
        Assert.Equal(["tidy", "own"], sets.Give(own, next).Given);
        Assert.Equal("model = \"a\"\n", File.ReadAllText(At(to, "config.toml")));
        Assert.False(File.Exists(At(next, "config.toml")));
    }

    [Theory]
    [InlineData("""{"command":"npx","args":["-y","@made/up@1.2.0"]}""", true)]
    [InlineData("""{"command":"cmd","args":["/c","npx","-y","made-up"]}""", true)]
    [InlineData("""{"command":"C:\\x\\tool.exe","env":{}}""", true)]
    [InlineData("""{"type":"http","url":"https://example.test/mcp"}""", true)]
    [InlineData("""{"type":"http","url":"https://example.test/mcp?k=1"}""", false)]
    [InlineData("""{"type":"http","url":"https://a:b@example.test/mcp"}""", false)]
    [InlineData("""{"type":"http","url":"https://example.test/mcp","headers":{"A":"b"}}""", false)]
    [InlineData("""{"command":"npx","args":["made-up","sk-1"]}""", false)]
    [InlineData("""{"command":"npx","args":["--token=1"]}""", false)]
    [InlineData("""{"command":"node","args":["server.js"]}""", false)]
    [InlineData("""{"command":"npx","args":[{"a":"b"}]}""", false)]
    [InlineData("""{"command":"tool --key 1"}""", false)]
    [InlineData("""{"command":"npx","args":["x"],"other":"b"}""", false)]
    public void Only_what_has_no_room_for_a_key_goes_into_a_set(string its, bool fits) => Assert.Equal(fits, ToolShelf.IsWithoutKeys((JsonObject)JsonNode.Parse(its)!));

    [Fact]
    public void Commands_become_one_in_the_chosen_order_and_bring_no_rights()
    {
        var from = Filled();
        var (sum, fix) = (shelf.Of(from).Tools.Single(t => t.Name == "git:sum"), shelf.Of(from).Tools.Single(t => t.Name == "fix"));
        Assert.Equal(["allowed-tools"], ToolShelf.LeftOut([sum, fix]));
        var made = shelf.Combine(from, [sum, fix], "both", "Does both");
        var text = File.ReadAllText(made.Path);
        Assert.StartsWith("---\ndescription: \"Does both\"\n---\n\nDo all of these parts", text);
        Assert.EndsWith("## 1. git:sum\n\nSum it up\n\n## 2. fix\n\nFix it\n", text);
        Assert.DoesNotContain("allowed-tools", text);
        Assert.Throws<GraftException>(() => shelf.Combine(from, [fix, sum], "both", "x"));
        Assert.Throws<GraftException>(() => shelf.Combine(from, [fix], "one", "x"));
        Assert.Throws<GraftException>(() => shelf.Combine(store.Add(Provider.Kimi, "k"), [fix, sum], "two", "x"));
    }

    [Theory]
    [InlineData(Provider.Claude, "tidy", "shop", "plugin marketplace update shop|plugin update tidy@shop --scope user")]
    [InlineData(Provider.Claude, "tidy", "", "")]
    [InlineData(Provider.Claude, "tidy&calc", "shop", "")]
    [InlineData(Provider.Claude, "--all", "shop", "")]
    [InlineData(Provider.Grok, "user/a1b2/tidy", "", "plugin update tidy")]
    [InlineData(Provider.Grok, "tidy", "", "plugin update tidy")]
    [InlineData(Provider.ChatGpt, "tidy", "shop", "")]
    [InlineData(Provider.Kimi, "tidy", "", "")]
    [InlineData(Provider.Antigravity, "tidy", "", "")]
    public void A_plugin_is_updated_by_the_command_of_its_maker(Provider app, string name, string market, string wanted) =>
        Assert.Equal(wanted, string.Join('|', PluginUpdate.Commands(app, new(ToolKind.Plugin, name, market, "")).Select(c => string.Join(' ', c))));

    [Fact]
    public async Task What_the_command_said_is_told_and_a_question_gets_no_answer()
    {
        static ProcessStartInfo Shell(string line) => new(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /c {line}");
        Assert.Equal("done", await PluginUpdate.AskAsync(Shell("echo first& echo done"), "Made", TimeSpan.FromSeconds(30), default));
        Assert.Contains("It said: no such plugin", (await Assert.ThrowsAsync<GraftException>(() => PluginUpdate.AskAsync(Shell("echo no such plugin 1>&2& exit 3"), "Made", TimeSpan.FromSeconds(30), default))).Message);
        // It would wait for ever for the person.
        Assert.Equal("", await PluginUpdate.AskAsync(Shell("set /p x=& exit 0"), "Made", TimeSpan.FromSeconds(30), default));
        Assert.Contains("stopped", (await Assert.ThrowsAsync<GraftException>(() => PluginUpdate.AskAsync(Shell("ping -n 30 127.0.0.1 >nul"), "Made", TimeSpan.FromMilliseconds(300), default))).Message);
    }
}
