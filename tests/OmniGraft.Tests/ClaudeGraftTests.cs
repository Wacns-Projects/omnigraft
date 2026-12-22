using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ClaudeGraftTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("omnigraft-graft-").FullName;
    private string Roaming => Path.Combine(_root, "Roaming");
    private string Local => Path.Combine(_root, "Local");

    public void Dispose() => Directory.Delete(_root, true);

    private void List(string json)
    {
        Directory.CreateDirectory(Path.Combine(Roaming, "ClaudeGraft"));
        File.WriteAllText(Path.Combine(Roaming, "ClaudeGraft", "shortcuts.json"), json);
    }

    private static string Profile(params string[] parts)
    {
        var folder = Path.Combine(parts);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Local State"), "{}");
        return folder;
    }

    [Fact]
    public void No_list_means_no_profiles() => Assert.Empty(ClaudeGraft.Find(Roaming, Local));

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("""{"name":"Work"}""")]
    [InlineData("""[{"name":"Work","folder":5}]""")]
    public void An_unreadable_list_is_reported(string json)
    {
        List(json);
        Assert.Throws<GraftException>(() => ClaudeGraft.Find(Roaming, Local));
    }

    [Fact]
    public void Finds_profiles_in_each_place_whatever_the_casing()
    {
        var plain = Profile(Roaming, "Claude-Work");
        var moved = Profile(Local, "Claude-Data", "Claude-Home");
        var packaged = Profile(Local, "Packages", "Claude_pzs8sxrjxfjjc", "LocalCache", "Roaming", "Claude-Test");
        List("""
            [{"name":"Work","folder":"Claude-Work","source":{"kind":"Main"}},
             {"Name":"Home","Folder":"Claude-Home"},
             {"NAME":"","FOLDER":"Claude-Test"}]
            """);
        Assert.Equal([new("Work", plain), new("Home", moved), new("Claude-Test", packaged)], ClaudeGraft.Find(Roaming, Local));
    }

    [Fact]
    public void The_first_place_with_a_real_profile_wins()
    {
        Directory.CreateDirectory(Path.Combine(Roaming, "Claude-Work"));
        var moved = Profile(Local, "Claude-Data", "Claude-Work");
        Profile(Local, "Packages", "Claude_pzs8sxrjxfjjc", "LocalCache", "Roaming", "Claude-Work");
        List("""[{"name":"Work","folder":"Claude-Work"}]""");
        Assert.Equal(moved, Assert.Single(ClaudeGraft.Find(Roaming, Local)).DataDir);
    }

    [Theory]
    [InlineData("Claude")]
    [InlineData("claude")]
    [InlineData("Claude.")]
    [InlineData("Claude ")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("")]
    [InlineData(@"..\Elsewhere")]
    [InlineData("Claude/../Elsewhere")]
    [InlineData(@"C:\Elsewhere")]
    [InlineData("claude_pzs8sxrjxfjjc")]
    public void Unsafe_folders_are_left_out(string folder)
    {
        Profile(Roaming, "Claude");
        Profile(Local, "Claude-Data", "claude_pzs8sxrjxfjjc");
        Profile(_root, "Elsewhere");
        File.WriteAllText(Path.Combine(Roaming, "Local State"), "{}");
        File.WriteAllText(Path.Combine(_root, "Local State"), "{}");
        List($$"""[null, {"name":"Bad","folder":{{System.Text.Json.JsonSerializer.Serialize(folder)}}}]""");
        Assert.Empty(ClaudeGraft.Find(Roaming, Local));
    }

    [Theory]
    [InlineData("Claude Work", "claude-work")]
    [InlineData("  Work (2)! ", "work-2")]
    [InlineData("\u0420\u0430\u0431\u043e\u0442\u0430", "claude")]
    [InlineData("Default", "claude-default")]
    [InlineData("COM1", "claude-com1")]
    [InlineData("Taken", "taken-2")]
    public void Names_become_valid_ones(string name, string expected) =>
        Assert.Equal(expected, ClaudeGraft.AccountName(name, ["TAKEN"]));

    [Fact]
    public void Long_numbered_names_are_accepted_by_the_store()
    {
        var store = new AccountStore(Path.Combine(_root, "home"));
        for (var i = 0; i < 3; i++)
        {
            var name = ClaudeGraft.AccountName(new string('x', 80), store.Saved().Select(a => a.Name));
            store.Import(Provider.Claude, name, Profile(_root, "p" + i));
        }
        Assert.Equal(3, store.Saved().Count);
    }
}
