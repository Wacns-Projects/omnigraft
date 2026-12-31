using System.Text.Json.Nodes;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

[Collection("Language")]
public sealed class CodeSettingsTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    public CodeSettingsTests() => store = new(temp.At("own"));
    public void Dispose() => temp.Dispose();
    private ToolShelf Shelf => new(temp.At("person")) { WhyInUse = _ => null };
    private CodeSettings Its => new() { Managed = () => ([temp.At("managed.json")], []) };
    private static void Write(string file, string text) { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, text); }
    private static string Bare(string file) => JsonNode.Parse(File.ReadAllText(file))!.ToJsonString();

    [Fact]
    public void Only_what_was_changed_is_written_and_empty_takes_it_out()
    {
        var claude = store.Add(Provider.Claude, "c");
        var file = CodeSettings.FileOf(claude);
        Write(file, """{"model":"opus","env":{"A":"1"},"cleanupPeriodDays":30,"permissions":{"defaultMode":"plan"}}""");
        Assert.Equal(("opus", "30", "plan", ""), (Its.Read(claude).Values is var v ? v["model"] : "", v["cleanupPeriodDays"], v["permissions.defaultMode"], v["language"]));
        Shelf.SaveSettings(claude, new Dictionary<string, string> { ["model"] = "", ["cleanupPeriodDays"] = "90", ["spinnerTipsEnabled"] = "false", ["permissions.defaultMode"] = "", ["attribution"] = "false" }, null);
        Assert.Equal("""{"env":{"A":"1"},"cleanupPeriodDays":90,"spinnerTipsEnabled":false,"attribution":false}""", Bare(file));
        foreach (var (key, value) in new[] { ("cleanupPeriodDays", "0"), ("cleanupPeriodDays", "x"), ("effortLevel", "huge"), ("nothing", "1"), ("permissions.defaultMode", "bypassPermissions"), ("attribution", "{}") })
            Assert.Throws<GraftException>(() => Shelf.SaveSettings(claude, new Dictionary<string, string> { [key] = value }, null));
        Assert.Equal("90", Its.Read(claude).Values["cleanupPeriodDays"]);
    }

    [Fact]
    public void Rules_are_kept_in_their_lists_and_a_preset_adds_only_what_is_missing()
    {
        var claude = store.Add(Provider.Claude, "c");
        var file = CodeSettings.FileOf(claude);
        Write(file, """{"permissions":{"allow":["Bash(npm run *)"],"additionalDirectories":["C:\\x"]}}""");
        var rules = Its.Read(claude).Rules;
        var preset = CodeSettings.Presets(Provider.Claude)[^1].Rules;
        rules = CodeSettings.With(CodeSettings.With(rules, preset), preset);
        Shelf.SaveSettings(claude, new Dictionary<string, string>(), rules);
        Assert.Equal("""{"permissions":{"allow":["Bash(npm run *)"],"additionalDirectories":["C:\\x"],"deny":["WebFetch","WebSearch"]}}""", Bare(file));
        Shelf.SaveSettings(claude, new Dictionary<string, string>(), PermissionRules.None);
        Assert.Equal("""{"permissions":{"additionalDirectories":["C:\\x"]}}""", Bare(file));
        Assert.Throws<GraftException>(() => Shelf.SaveSettings(claude, new Dictionary<string, string>(), new(["Bash("], [], [])));
        Assert.All(CodeSettings.Presets(Provider.Claude).SelectMany(p => p.Rules.Allow.Concat(p.Rules.Ask).Concat(p.Rules.Deny)), r => Assert.True(CodeSettings.IsRule(r), r));
        Assert.True(CodeSettings.IsRule("mcp__puppeteer__*") && CodeSettings.IsRule("Edit(/docs/**)") && !CodeSettings.IsRule("rm -rf"));
    }

    [Fact]
    public void The_window_can_say_which_file_wins_and_what_is_wrong()
    {
        var claude = store.Add(Provider.Claude, "c");
        Write(CodeSettings.FileOf(claude), """{"model":"a","effortLevel":"huge","includeCoAuthoredBy":false,"permissions":{"deny":["rm -rf"],"ask":"all"}}""");
        Write(temp.At("project", ".claude", "settings.json"), """{"model":"b","language":"french"}""");
        Write(temp.At("project", ".claude", "settings.local.json"), """{"model":"c"}""");
        Assert.Empty(Its.Read(claude).Above);
        var its = Its.Read(claude, temp.At("project"));
        Assert.Equal(("c", "french"), (its.Above["model"].Value, its.Above["language"].Value));
        Assert.Contains("local", its.Above["model"].Where);
        Assert.Equal(4, its.Mistakes.Count);
        Write(temp.At("managed.json"), """{"model":"d"}""");
        Assert.Equal(("d", "your organisation"), (Its.Read(claude, temp.At("project")).Above["model"] is var above ? above.Value : "", above.Where));
        Write(CodeSettings.FileOf(claude), "{ // mine");
        Assert.NotNull(Its.Read(claude).WhyNot);
        Assert.Throws<GraftException>(() => Shelf.SaveSettings(claude, new Dictionary<string, string> { ["model"] = "x" }, null));
        Assert.Equal("{ // mine", File.ReadAllText(CodeSettings.FileOf(claude)));
    }

    [Fact]
    public void Sets_are_kept_by_app_and_a_file_that_cant_be_read_stays()
    {
        var sets = new SettingSets(temp.At("own"));
        Assert.Empty(sets.Load().Sets);
        SettingSet Made(string name, string app, string model) => new(name, app, new Dictionary<string, string> { ["model"] = model }, new([], [], ["WebFetch"]));
        sets.Change(b => b.With(Made("Careful", Providers.Key(Provider.Claude), "a")).With(Made("Careful", Providers.Key(Provider.ChatGpt), "b")).With(Made("careful", Providers.Key(Provider.Claude), "c")));
        var its = Assert.Single(new SettingSets(temp.At("own")).Load().Of(Provider.Claude));
        Assert.Equal(("careful", "c", "WebFetch"), (its.Name, its.Values["model"], its.Rules.Deny[0]));
        Assert.Empty(sets.Change(b => b.Without(its)).Of(Provider.Claude));
        Assert.Single(sets.Load().Of(Provider.ChatGpt));
        File.WriteAllText(temp.At("own", SettingSets.FileName), """{"Sets":[{"Name":"x"}]}""");
        Assert.Throws<GraftException>(() => sets.Change(b => b));
        Assert.Contains("\"x\"", File.ReadAllText(temp.At("own", SettingSets.FileName)));
    }

    [Fact]
    public void Antigravity_goes_on_with_paid_credits_only_when_chosen()
    {
        var its = store.Add(Provider.Antigravity, "g");
        Assert.EndsWith(@"antigravity-cli\settings.json", CodeSettings.FileOf(its));
        Write(CodeSettings.FileOf(its), """{"theme":"dark"}""");
        Assert.Equal("", Its.Read(its).Values[CodeSettings.PaidCredits]);
        Shelf.SaveSettings(its, new Dictionary<string, string> { [CodeSettings.PaidCredits] = "true" }, null);
        Assert.Equal("true", Its.Read(its).Values[CodeSettings.PaidCredits]);
        var text = File.ReadAllText(CodeSettings.FileOf(its));
        Assert.True(text.Contains("dark") && text.Contains("true") && !text.Contains("\"true\""));
        Shelf.SaveSettings(its, new Dictionary<string, string> { [CodeSettings.PaidCredits] = "" }, null);
        Assert.DoesNotContain(CodeSettings.PaidCredits, File.ReadAllText(CodeSettings.FileOf(its)));
    }

    [Fact]
    public void Codex_and_the_apps_own_accounts_are_only_read()
    {
        var codex = store.Add(Provider.ChatGpt, "x");
        Write(CodeSettings.FileOf(codex), "model = \"gpt\"\nhide_agent_reasoning = true\n[history]\npersistence = \"none\"\n");
        var its = Its.Read(codex);
        Assert.Equal(("gpt", "true", "none"), (its.Values["model"], its.Values["hide_agent_reasoning"], its.Values["history.persistence"]));
        Assert.True(its.WhyNot is not null && its.Mistakes.Count == 0);
        Assert.Throws<GraftException>(() => Shelf.SaveSettings(codex, new Dictionary<string, string> { ["model"] = "x" }, null));
        var claude = store.Add(Provider.Claude, "c");
        var shared = new ToolShelf(temp.At("person")) { WhyInUse = _ => null, Borrows = _ => SetupParts.Settings };
        Assert.Throws<GraftException>(() => shared.SaveSettings(claude, new Dictionary<string, string> { ["model"] = "x" }, null));
        shared.SaveSettings(claude, new Dictionary<string, string> { ["permissions.defaultMode"] = "plan" }, null);
        Assert.Throws<GraftException>(() => new ToolShelf(temp.At("person")) { WhyInUse = _ => "It is open." }.SaveSettings(claude, new Dictionary<string, string> { ["model"] = "x" }, null));
        Assert.False(CodeSettings.Has(store.Add(Provider.Kimi, "k")));
    }
}
