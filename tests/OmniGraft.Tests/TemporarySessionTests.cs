using System.Diagnostics;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class TemporarySessionTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    public void Dispose() => Files.DeleteTree(root);
    private string Place => Path.Combine(root, "temporary");

    [Theory]
    [InlineData(Provider.Claude, "CLAUDE_CONFIG_DIR")]
    [InlineData(Provider.ChatGpt, "CODEX_HOME")]
    [InlineData(Provider.Antigravity, "USERPROFILE")]
    [InlineData(Provider.Kimi, "KIMI_CODE_HOME")]
    [InlineData(Provider.Grok, "GROK_HOME")]
    public void Everything_of_a_session_is_led_into_its_folder(Provider app, string variable)
    {
        using var its = TemporarySession.Make(root, app);
        var plan = TemporarySession.Plan(its, @"C:\tools\made-up.exe", ["--version"]);
        foreach (var name in new[] { variable, "TEMP", "TMP" }) Assert.True(Files.IsInside(plan.Environment[name]!, its.Folder), name);
        Assert.Equal("--version", plan.Arguments[^1]);
        Assert.Equal(app == Provider.ChatGpt, plan.Arguments.Contains("features.daemon_auto_start=false"));
    }

    [Fact]
    public void What_links_lead_to_stays_when_the_folder_goes()
    {
        var kept = Directory.CreateDirectory(Path.Combine(root, "documents")).FullName;
        File.WriteAllText(Path.Combine(kept, "letter.txt"), "mine");
        var its = TemporarySession.Make(root, Provider.Antigravity);
        Directory.CreateDirectory(its.Account.HomeDir!);
        Files.CreateJunction(Path.Combine(its.Account.HomeDir!, "Documents"), kept);
        File.WriteAllText(Path.Combine(its.Account.HomeDir!, "login.json"), "secret");
        its.Delete();
        Assert.False(Directory.Exists(its.Folder));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(kept, "letter.txt")));
    }

    [Fact]
    public void Only_what_no_session_uses_any_more_is_swept()
    {
        using var runs = TemporarySession.Make(root, Provider.Claude);
        var ended = TemporarySession.Make(root, Provider.Claude);
        ended.Dispose();
        var other = Directory.CreateDirectory(Path.Combine(Place, "of somebody else")).FullName;
        TemporarySession.Sweep(root);
        Assert.True(Directory.Exists(runs.Folder));
        Assert.False(Directory.Exists(ended.Folder));
        Assert.True(Directory.Exists(other));
        Directory.Delete(other);
        runs.Delete();
        TemporarySession.Sweep(root);
        Assert.False(Directory.Exists(Place));
    }

    [Fact]
    public void Temporary_files_of_a_program_that_goes_on_stay_until_it_has_ended()
    {
        var its = TemporarySession.Make(root, Provider.Claude);
        foreach (var folder in new[] { its.Account.DataDir!, its.Account.HomeDir! }) Directory.CreateDirectory(folder);
        var program = new ProgramTable().All().Single(p => p.Id.Number == Environment.ProcessId).Id;
        its.Delete([program]);
        TemporarySession.Sweep(root);
        Assert.Equal((false, false, true), (Directory.Exists(its.Account.DataDir), Directory.Exists(its.Account.HomeDir), Directory.Exists(its.Temp)));
        // Another program that has its number now.
        File.WriteAllText(Path.Combine(its.Folder, "go on"), $"{program.Number} {program.Started.AddHours(-1).UtcTicks}");
        TemporarySession.Sweep(root);
        Assert.False(Directory.Exists(its.Folder));
    }

    [Fact]
    public void Programs_with_a_window_and_what_they_started_go_on()
    {
        static ProgramNow One(int number, int parent, int second) => new(new(number, new DateTimeOffset(2030, 5, 14, 12, 0, second, default)), parent, "made-up", 0);
        // 1 is this program, 2 the command, 3 its helper, 4 a browser with 5 below it, and 6 belongs to somebody else. 7 took the number of its parent from one that ended.
        ProgramNow[] running = [One(1, 0, 0), One(2, 1, 1), One(3, 2, 2), One(4, 2, 3), One(5, 4, 4), One(6, 1, 5), One(8, 4, 1)];
        Assert.Equal([2, 3, 8], TemporarySession.Together.Ending(running, new HashSet<int> { 1, 2, 3, 4, 5, 8 }, new HashSet<int> { 1, 4 }, own: 1));
    }
}
