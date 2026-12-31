using System.Text.Json.Nodes;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

[Collection("Language")]
public sealed class ToolHookTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    public ToolHookTests() => store = new(temp.At("own"));
    public void Dispose() => temp.Dispose();
    private ToolShelf Its => new(temp.At("person")) { WhyInUse = _ => null };
    private static string At(Account a, string name) => Path.Combine(TokenRecords.Home(a), name);
    private static string Write(string file, string text) { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, text); return file; }
    private static string Bare(string file) => JsonNode.Parse(File.ReadAllText(file))!.ToJsonString();
    private IReadOnlyList<Tool> Hooks(Account a) => [.. Its.Of(a).Tools.Where(t => t.Kind == ToolKind.Hook)];

    [Theory]
    [InlineData(Provider.Claude, "settings.json", """{"hooks":{"PostToolUse":[{"matcher":"Edit|Write","hooks":[{"type":"command","command":"tidy --all"}]}],"Stop":[{"hooks":[{"type":"command","command":"beep"}]}]}}""")]
    [InlineData(Provider.ChatGpt, "hooks.json", """{"hooks":{"PostToolUse":[{"matcher":"Edit|Write","hooks":[{"type":"command","command":"tidy --all"}]}],"Stop":[{"hooks":[{"type":"command","command":"beep"}]}]}}""")]
    [InlineData(Provider.Grok, @"hooks\omnigraft.json", """{"hooks":{"PostToolUse":[{"matcher":"Edit|Write","hooks":[{"type":"command","command":"tidy --all"}]}],"Stop":[{"hooks":[{"type":"command","command":"beep"}]}]}}""")]
    [InlineData(Provider.Antigravity, @"config\hooks.json", """{"omnigraft-1":{"PostToolUse":[{"matcher":"Edit|Write","hooks":[{"type":"command","command":"tidy --all"}]}]},"omnigraft-2":{"Stop":[{"type":"command","command":"beep"}]}}""")]
    public void A_hook_is_written_as_its_app_reads_it_and_taken_out_again(Provider app, string name, string wanted)
    {
        var account = store.Add(app, "a");
        Its.AddHook(account, "PostToolUse", " Edit|Write ", "tidy --all");
        // Without tools, what was typed for them doesn't count.
        Its.AddHook(account, "Stop", "Edit", "beep");
        Assert.Equal(wanted, Bare(At(account, name)));
        Assert.Equal(["beep", "tidy"], Hooks(account).Select(t => t.What).Order());
        Assert.Throws<GraftException>(() => Its.AddHook(account, "Stop", "", "beep"));

        var stop = Hooks(account).Single(t => t.What == "beep");
        Assert.True(ToolShelf.CanRemove(account, stop));
        var back = Its.Remove(account, stop)!;
        Assert.Equal("tidy", Assert.Single(Hooks(account)).What);
        Assert.Throws<GraftException>(() => Its.Remove(account, stop));
        back();
        Assert.Equal(wanted, Bare(At(account, name)));
        foreach (var its in Hooks(account)) Its.Remove(account, its);
        Assert.Equal("{}", Bare(At(account, name)));
    }

    [Fact]
    public void A_hook_that_is_off_stays_off_when_it_is_put_back_or_copied()
    {
        var (a, b) = (store.Add(Provider.Antigravity, "a"), store.Add(Provider.Antigravity, "b"));
        Its.AddHook(a, "Stop", "", "beep");
        Its.Switch(a, Assert.Single(Hooks(a)), false);
        var off = Assert.Single(Hooks(a));
        Its.Copy(off, a, b);
        Assert.Equal((false, off.Does), (Assert.Single(Hooks(b)).IsOn, Hooks(b)[0].Does));
        Its.Remove(a, off)!();
        Assert.False(Assert.Single(Hooks(a)).IsOn);
        // One damaged file is one that can't be read, and not all of them.
        Write(At(a, @"config\hooks.json"), """{"x":{"Stop":[],"Stop":[]}}""");
        Assert.Single(Its.Of(a).Unread);
    }

    [Fact]
    public void Everything_else_in_the_file_stays_and_of_several_only_the_chosen_one_goes()
    {
        var (work, home) = (store.Add(Provider.Claude, "work"), store.Add(Provider.Claude, "home"));
        const string text = """{"model":"opus","hooks":{"Stop":[{"matcher":"","hooks":[{"type":"command","command":"one"},{"type":"http","url":"https://x.test/hush?k=1"}]}],"Later":"new"}}""";
        var file = Write(At(work, "settings.json"), text);
        Assert.Equal(["https://x.test", "one"], Hooks(work).Select(t => t.What).Order());
        var one = Hooks(work).Single(t => t.What == "one");
        Its.Remove(work, one);
        Assert.Equal("""{"model":"opus","hooks":{"Stop":[{"matcher":"","hooks":[{"type":"http","url":"https://x.test/hush?k=1"}]}],"Later":"new"}}""", Bare(file));
        var far = Assert.Single(Hooks(work));
        Assert.True(ToolShelf.CanCopy(far, work, home) && !ToolShelf.CanCopy(far, work, store.Add(Provider.ChatGpt, "x")));
        Its.Copy(far, work, home);
        Assert.Throws<GraftException>(() => Its.Copy(far, work, home));
        Assert.Equal("https://x.test", Assert.Single(Hooks(home)).What);
        // Written another way than is known.
        Assert.Throws<GraftException>(() => { Write(file, """{"hooks":{"Stop":"all"}}"""); Its.AddHook(work, "Stop", "", "beep"); });
        Assert.Equal("""{"hooks":{"Stop":"all"}}""", File.ReadAllText(file));
    }

    [Fact]
    public void Those_of_OmniGraft_are_left_to_it_and_a_wrong_one_is_refused()
    {
        var (claude, codex, agy) = (store.Add(Provider.Claude, "c"), store.Add(Provider.ChatGpt, "x"), store.Add(Provider.Antigravity, "a"));
        Write(At(claude, "settings.json"), """{"hooks":{"PermissionRequest":[{"matcher":"*","hooks":[{"type":"command","command":"C:\\a\\omnigraft.exe","args":["hook","claude","1","2"]}]}]}}""");
        Write(At(codex, "hooks.json"), """{"hooks":{"PermissionRequest":[{"hooks":[{"type":"command","command":"& 'C:\\a b\\omnigraft.exe' hook codex 1 2"}]}]}}""");
        foreach (var its in new[] { claude, codex })
        {
            var own = Assert.Single(Hooks(its));
            Assert.Equal(("omnigraft.exe", false, false), (own.What, ToolShelf.CanRemove(its, own), ToolShelf.CanCopy(own, its, its)));
        }
        foreach (var (when, tools, command) in new[] { ("Stop", "", " "), ("Stop", "", "a\nb"), ("PreToolUse", "(", "a"), ("Nothing", "", "a") }) Assert.Throws<GraftException>(() => Its.AddHook(claude, when, tools, command));
        Assert.False(ToolShelf.CanAdd(store.Add(Provider.Kimi, "k"), ToolKind.Hook));

        Write(At(agy, @"config\hooks.json"), """{"mine":{"Stop":[{"type":"command","command":"beep"}]}}""");
        var hook = Assert.Single(Hooks(agy));
        Assert.Equal(("mine: Stop", true, true), (hook.Name, hook.IsOn, ToolShelf.CanSwitch(agy, hook)));
        Its.Switch(agy, hook, false);
        Assert.False(Assert.Single(Hooks(agy)).IsOn);
        Its.Switch(agy, hook, true);
        Assert.Equal("""{"mine":{"Stop":[{"type":"command","command":"beep"}]}}""", Bare(At(agy, @"config\hooks.json")));
    }

    [Fact]
    public void Every_example_fits_its_app()
    {
        foreach (var app in Enum.GetValues<Provider>())
            foreach (var its in ToolShelf.Examples(app).Where(_ => ToolShelf.Moments(app).Count > 0))
                Assert.Contains(ToolShelf.Moments(app), m => m.When == its.When && (m.HasTools || its.Tools.Length == 0));
    }
}
