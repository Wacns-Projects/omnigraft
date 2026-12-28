using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class StoppedCommandsTests
{
    private static readonly DateTimeOffset Now = new(2030, 5, 14, 12, 0, 0, default);
    private static readonly StoppedSession Cut = new(new(new() { Provider = Provider.Claude, Name = "work" }, "one", @"C:\a", "Fix it", @"C:\work\shop", Now), StopKind.CutOff, Now.AddMinutes(-20)) { Cache = new(Now.AddMinutes(-20), TimeSpan.FromHours(1)) };
    private static readonly StoppedSession Limit = Cut with { Kind = StopKind.AtLimit, WhyNot = "Its folder isn’t there.", Cache = new(Now.AddMinutes(-20), TimeSpan.FromMinutes(5)) };

    [Fact]
    public void The_list_says_how_each_stopped_and_how_to_go_on()
    {
        var lines = StoppedCommands.List([Cut, Limit]).ToList();
        Assert.Contains("cut off at work", lines[1]);
        Assert.EndsWith("yes", lines[1].TrimEnd());
        Assert.Contains("at a limit", lines[2]);
        Assert.EndsWith("no: Its folder isn't there.", lines[2].TrimEnd());
        Assert.Contains("omnigraft resume <app> <name> <id>", lines[3]);
        lines = [.. StoppedCommands.List([Cut with { Folder = @"C:\work", Later = "A task was scheduled in it." }])];
        Assert.EndsWith(@"yes, in C:\work, as its own folder is gone. A task was scheduled in it.", lines[1].TrimEnd());
        Assert.Contains("Antigravity isn't looked at", Assert.Single(StoppedCommands.List([])));
    }

    [Fact]
    public void The_list_for_scripts_names_a_time_only_while_the_cached_text_is_kept()
    {
        var its = JsonSerializer.SerializeToElement(StoppedCommands.Listed([Cut, Limit], Now));
        Assert.Equal(["app", "name", "id", "stopped", "since", "title", "folder", "canContinue", "whyNot", "continueIn", "startsLater", "cachedUntil"], its[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal(("cut-off", "limit"), (its[0].GetProperty("stopped").GetString(), its[1].GetProperty("stopped").GetString()));
        Assert.Equal(Now.AddMinutes(40), its[0].GetProperty("cachedUntil").GetDateTimeOffset());
        Assert.Equal(JsonValueKind.Null, its[1].GetProperty("cachedUntil").ValueKind);
    }
}
