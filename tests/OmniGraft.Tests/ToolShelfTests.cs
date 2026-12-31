using System.Text.Json.Nodes;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ToolShelfTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    public ToolShelfTests() => store = new(temp.At("own"));
    public void Dispose() => temp.Dispose();

    private string Shared => temp.At("person");
    private ToolShelf Its(string? inUse = null) => new(Shared) { WhyInUse = _ => inUse, Recycle = f => Directory.Move(f, temp.At("bin")) };
    private static void Write(string file, string text) { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, text); }
    private static string At(Account a, string name) => Path.Combine(TokenRecords.Home(a), name);
    private Tool One(Account a, ToolKind kind, string name) => Assert.Single(Its().Of(a).Tools, t => t.Kind == kind && t.Name == name);
    private static JsonObject Json(string file) => (JsonObject)JsonNode.Parse(File.ReadAllText(file))!;

    [Fact]
    public void A_skill_in_a_linked_folder_stays_and_one_is_copied_whole_and_switched_by_either_name()
    {
        var (a, b) = (store.Add(Provider.Claude, "a"), store.Add(Provider.Claude, "b"));
        Write(At(a, @"skills\pdf\SKILL.md"), "---\nname: pdf-forms\n---\n");
        Write(At(a, @"skills\pdf\node_modules\x\i.js"), "x");
        Write(At(a, "settings.json"), """{"skillOverrides":{"PDF-forms":"off"}}""");
        Assert.False(One(a, ToolKind.Skill, "pdf").IsOn);
        Its().Switch(a, One(a, ToolKind.Skill, "pdf"), true);
        Assert.True(One(a, ToolKind.Skill, "pdf").IsOn);
        Its().Copy(One(a, ToolKind.Skill, "pdf"), a, b);
        Assert.True(File.Exists(At(b, @"skills\pdf\node_modules\x\i.js")));

        Directory.Delete(At(b, "skills"), true);
        using (var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{At(b, "skills")}\" \"{At(a, "skills")}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!) made.WaitForExit();
        Assert.Throws<GraftException>(() => Its().Remove(b, One(b, ToolKind.Skill, "pdf")));
        Assert.True(File.Exists(At(a, @"skills\pdf\SKILL.md")));
        Directory.Delete(At(b, "skills"));
    }

    [Fact]
    public void Claude_shows_what_it_works_with_and_no_key()
    {
        var its = store.Add(Provider.Claude, "work");
        Write(At(its, ".claude.json"), """{"mcpServers":{"files":{"command":"C:\\tools\\npx.cmd","args":["--key","hush1"],"env":{"FILES_KEY":"hush2"}},"far":{"type":"http","url":"https://me:hush3@example.test/hush4?k=hush5","headers":{"Authorization":"hush6"}}}}""");
        Write(Path.Combine(its.DataDir!, "claude_desktop_config.json"), """{"mcpServers":{"desk":{"command":"node"}}}""");
        Write(At(its, "settings.json"), """{"skillOverrides":{"quiet":"off"},"enabledPlugins":{"tidy@shop":false},"hooks":{"PreToolUse":[{"matcher":"Bash","hooks":[{"type":"command","command":"\"C:\\a b\\check.exe\" --token hush7"}]}]}}""");
        Write(At(its, @"plugins\installed_plugins.json"), """{"version":2,"plugins":{"tidy@shop":[{"version":"1"}]}}""");
        Write(At(its, @"skills\loud\SKILL.md"), "---\nname: loud\ndescription: \"Says it loudly\"\n---\n");
        Write(At(its, @"skills\quiet\SKILL.md"), "---\ndescription: >\n  Says it\n  quietly\n---\n");
        Write(At(its, @"skills\empty\notes.md"), "no skill");
        Write(At(its, @"commands\git\tidy.md"), "text");
        Write(At(its, "CLAUDE.md"), "\n# Be short\n");
        Write(At(its, @"projects\C--a\memory\MEMORY.md"), "- remembers");
        var all = Its().Of(its);
        Assert.Empty(all.Unread);
        Assert.DoesNotContain("hush", string.Join('|', all.Tools));
        Assert.Equal(("npx.cmd", null, true), (One(its, ToolKind.Server, "files") is var files ? files.What : "", files.IsOn, files.MayHoldKeys));
        Assert.Equal(["FILES_KEY"], files.Hands);
        Assert.Equal("https://example.test", One(its, ToolKind.Server, "far").What);
        Assert.True(One(its, ToolKind.Server, "desk").IsOfApp);
        Assert.Equal(("Says it loudly", true), (One(its, ToolKind.Skill, "loud") is var loud ? loud.What : "", loud.IsOn));
        Assert.Equal(("Says it quietly", false), (One(its, ToolKind.Skill, "quiet") is var quiet ? quiet.What : "", quiet.IsOn));
        Assert.DoesNotContain(all.Tools, t => t.Name == "empty");
        Assert.Equal(("shop", false), (One(its, ToolKind.Plugin, "tidy") is var plugin ? plugin.What : "", plugin.IsOn));
        Assert.Equal("check.exe", One(its, ToolKind.Hook, "PreToolUse (Bash)").What);
        Assert.Equal("Be short", One(its, ToolKind.Instructions, "CLAUDE.md").What);
        One(its, ToolKind.Command, "git:tidy");
        One(its, ToolKind.Memory, "C--a");
    }

    [Fact]
    public void The_others_are_read_from_their_own_files()
    {
        var (codex, agy, kimi, grok) = (store.Add(Provider.ChatGpt, "c"), store.Add(Provider.Antigravity, "a"), store.Add(Provider.Kimi, "k"), store.Add(Provider.Grok, "g"));
        Write(At(codex, "config.toml"), "[mcp_servers.docs]\nurl = \"https://docs.test/mcp\"\nenabled = false\n[mcp_servers.docs.http_headers]\nX = \"hush\"\n[[skills.config]]\nname = \"plain\"\nenabled = false\n[plugins.\"p@m\"]\nenabled = true\n");
        Write(At(agy, @"config\mcp_config.json"), """{"mcpServers":{"on":{"command":"a"},"off":{"serverUrl":"https://x.test/a","disabled":true}}}""");
        Write(At(agy, @"config\skills\plain\SKILL.md"), "");
        Write(At(agy, @"config\skills.json"), """{"exclude":["plain"]}""");
        Write(At(kimi, "mcp.json"), """{"mcpServers":{"k":{"command":"a","enabled":false}}}""");
        Write(At(kimi, "config.toml"), "[[hooks]]\nevent = \"Stop\"\ncommand = \"beep.exe --x\"\n");
        Write(At(grok, "config.toml"), "disabled_mcp_servers = [\"g\"]\n[mcp_servers.g]\ncommand = \"a\"\n[skills]\ndisabled = [\"plain\"]\n");
        Write(Path.Combine(Shared, @".agents\skills\plain\SKILL.md"), "");
        Assert.False(One(codex, ToolKind.Server, "docs").IsOn);
        Assert.True(One(codex, ToolKind.Plugin, "p").IsOn);
        Assert.Equal((true, false), (One(agy, ToolKind.Server, "on").IsOn, One(agy, ToolKind.Server, "off").IsOn));
        Assert.False(One(kimi, ToolKind.Server, "k").IsOn);
        Assert.Equal("beep.exe", One(kimi, ToolKind.Hook, "Stop").What);
        Assert.False(One(grok, ToolKind.Server, "g").IsOn);
        Assert.Equal((true, false), (One(codex, ToolKind.Skill, "plain") is var its ? its.IsShared : false, its.IsOn));
        Assert.True(One(kimi, ToolKind.Skill, "plain").IsOn);
        Assert.False(One(grok, ToolKind.Skill, "plain").IsOn);
        // An added account of Antigravity has a home of its own.
        Assert.Equal((false, false), (One(agy, ToolKind.Skill, "plain") is var own ? own.IsShared : true, own.IsOn));
    }

    [Fact]
    public void A_file_that_cannot_be_read_is_named_and_never_written()
    {
        var (from, to) = (store.Add(Provider.Kimi, "a"), store.Add(Provider.Kimi, "b"));
        Write(At(from, "mcp.json"), """{"mcpServers":{"k":{"command":"a"}}}""");
        Write(At(to, "mcp.json"), "{ // mine\n}");
        Assert.Contains(At(to, "mcp.json"), Its().Of(to).Unread);
        Assert.Throws<GraftException>(() => Its().Copy(One(from, ToolKind.Server, "k"), from, to));
        Assert.Equal("{ // mine\n}", File.ReadAllText(At(to, "mcp.json")));
    }

    [Fact]
    public void A_connected_tool_is_copied_switched_removed_and_put_back()
    {
        var (from, to) = (store.Add(Provider.Kimi, "a"), store.Add(Provider.Kimi, "b"));
        Write(At(from, "mcp.json"), """{"mcpServers":{"k":{"command":"a","env":{"X":"1"},"odd":[1.50]}}}""");
        Write(At(to, "mcp.json"), """{"kept":1.10,"mcpServers":{"own":{"command":"b"}}}""");
        Assert.Throws<GraftException>(() => Its("open").Copy(One(from, ToolKind.Server, "k"), from, to));
        Its().Copy(One(from, ToolKind.Server, "k"), from, to);
        Assert.Contains("1.50", File.ReadAllText(At(to, "mcp.json")));
        Assert.Contains("1.10", File.ReadAllText(At(to, "mcp.json")));
        Assert.Throws<GraftException>(() => Its().Copy(One(from, ToolKind.Server, "k"), from, to));
        Its().Switch(to, One(to, ToolKind.Server, "k"), false);
        Assert.False(One(to, ToolKind.Server, "k").IsOn);
        var before = File.ReadAllText(At(to, "mcp.json"));
        var back = Its().Remove(to, One(to, ToolKind.Server, "k"))!;
        Assert.DoesNotContain(Its().Of(to).Tools, t => t.Name == "k");
        One(to, ToolKind.Server, "own");
        back();
        Assert.Equal(before, File.ReadAllText(At(to, "mcp.json")));
        Assert.Throws<GraftException>(back);
    }

    [Fact]
    public void What_an_account_takes_from_another_is_changed_only_there()
    {
        var its = store.Add(Provider.Kimi, "a");
        Write(At(its, "mcp.json"), """{"mcpServers":{"k":{"command":"a"}}}""");
        var shelf = new ToolShelf(Shared) { WhyInUse = _ => null, Borrows = _ => SetupParts.Extensions };
        Assert.Throws<GraftException>(() => shelf.Remove(its, One(its, ToolKind.Server, "k")));
        One(its, ToolKind.Server, "k");
    }

    [Fact]
    public void Another_app_gets_it_in_its_own_words_or_not_at_all()
    {
        var (codex, claude, agy) = (store.Add(Provider.ChatGpt, "c"), store.Add(Provider.Claude, "w"), store.Add(Provider.Antigravity, "a"));
        Write(At(codex, "config.toml"), "[mcp_servers.far]\nurl = \"https://x.test/mcp\"\nhttp_headers = { A = \"b\" }\nenabled = false\n[mcp_servers.odd]\nurl = \"https://x.test\"\nbearer_token_env_var = \"T\"\n[mcp_servers.near]\ncommand = \"npx\"\nargs = [\"-y\"]\n");
        foreach (var name in new[] { "far", "near" }) { Its().Copy(One(codex, ToolKind.Server, name), codex, claude); Its().Copy(One(codex, ToolKind.Server, name), codex, agy); }
        var (inClaude, inAgy) = (Json(At(claude, ".claude.json"))["mcpServers"]!, Json(At(agy, @"config\mcp_config.json"))["mcpServers"]!);
        Assert.Equal("""{"url":"https://x.test/mcp","headers":{"A":"b"},"type":"http"}""", inClaude["far"]!.ToJsonString());
        Assert.Equal("""{"command":"npx","args":["-y"],"type":"stdio"}""", inClaude["near"]!.ToJsonString());
        Assert.Equal("""{"serverUrl":"https://x.test/mcp","headers":{"A":"b"}}""", inAgy["far"]!.ToJsonString());
        Assert.Throws<GraftException>(() => Its().Copy(One(codex, ToolKind.Server, "odd"), codex, claude));
        // Codex's own file is only read.
        Assert.False(ToolShelf.CanCopy(One(claude, ToolKind.Server, "near"), claude, codex));
        Assert.False(ToolShelf.CanRemove(codex, One(codex, ToolKind.Server, "far")));
    }

    [Fact]
    public void A_skill_is_copied_switched_and_removed()
    {
        var (from, to) = (store.Add(Provider.ChatGpt, "a"), store.Add(Provider.Claude, "b"));
        Write(At(from, @"skills\s\SKILL.md"), "one");
        Write(At(from, @"skills\s\more\x.txt"), "two");
        Its().Copy(One(from, ToolKind.Skill, "s"), from, to);
        Assert.Equal("two", File.ReadAllText(At(to, @"skills\s\more\x.txt")));
        Assert.Throws<GraftException>(() => Its().Copy(One(from, ToolKind.Skill, "s"), from, to));
        Write(At(to, "settings.json"), """{"model":"m"}""");
        Its().Switch(to, One(to, ToolKind.Skill, "s"), false);
        Assert.False(One(to, ToolKind.Skill, "s").IsOn);
        Its().Switch(to, One(to, ToolKind.Skill, "s"), true);
        Assert.Equal("""{"model":"m"}""", Json(At(to, "settings.json")).ToJsonString());
        Assert.Null(Its().Remove(to, One(to, ToolKind.Skill, "s")));
        Assert.True(File.Exists(Path.Combine(temp.At("bin"), "SKILL.md")));
    }

    [Fact]
    public void The_usual_account_and_what_all_share_are_only_shown()
    {
        var added = store.Add(Provider.Kimi, "a");
        Write(Path.Combine(Shared, @".agents\skills\s\SKILL.md"), "");
        var skill = One(added, ToolKind.Skill, "s");
        Assert.False(ToolShelf.CanRemove(added, skill));
        var usual = Account.Default(Provider.Claude);
        Assert.False(ToolShelf.CanChange(usual));
        var own = new Tool(ToolKind.Server, "x", "", "nowhere") { IsOn = true };
        Assert.Throws<GraftException>(() => Its().Remove(usual, own));
        Assert.Throws<GraftException>(() => Its().Switch(usual, own, false));
        Assert.False(ToolShelf.CanCopy(own, added, usual));
    }
}
