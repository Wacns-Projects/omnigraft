using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class LeftCommandsTests
{
    private static readonly LeftProgram Sure = new(new(4100, DateTimeOffset.Now.AddHours(-1)), Provider.Claude)
    {
        Parts = [new(new(4100, default), "node", "vite.js"), new(new(4101, default), "esbuild", "")], Folder = @"C:\work\shop", Session = "one", Memory = 5 << 20, Ports = [3000, 5173],
    }, Unsure = Sure with { Id = new(4200, default), WhyNot = "It isn’t certain." };

    [Fact]
    public void The_list_says_what_runs_and_why_one_stays()
    {
        var lines = LeftCommands.List([Sure, Unsure]).ToList();
        Assert.Contains("node (vite.js), esbuild", lines[1]);
        Assert.Contains("3000, 5173", lines[1]);
        Assert.EndsWith("yes", lines[1].TrimEnd());
        Assert.EndsWith("no: It isn't certain.", lines[2].TrimEnd());
        // None noted is not the same as none there.
        Assert.Contains("can only know", Assert.Single(LeftCommands.List([])));
        Assert.All(lines, l => Assert.True(l.All(char.IsAscii)));
    }

    [Fact]
    public void The_list_for_scripts_has_a_script_but_no_line_it_was_started_with()
    {
        var its = JsonSerializer.SerializeToElement(LeftCommands.Listed([Sure]))[0];
        Assert.Equal(["number", "app", "name", "session", "folder", "since", "programs", "memoryBytes", "ports", "canStop", "whyNot", "mayBeUsedBy"], its.EnumerateObject().Select(p => p.Name));
        Assert.Equal("vite.js", its.GetProperty("programs")[0].GetProperty("script").GetString());
    }

    [Fact]
    public void Nothing_is_stopped_without_a_yes_to_a_question_that_names_it()
    {
        var stopped = new List<LeftProgram>();
        LeftResult Stop(LeftProgram its) { stopped.Add(its); return new(LeftEnd.Stopped); }
        Assert.Contains("needs your yes", Assert.Throws<GraftException>(() => LeftCommands.Stop([Sure], "4100", null, Stop)).Message);
        Assert.Contains("isn't in the list", Assert.Throws<GraftException>(() => LeftCommands.Stop([Sure], "4101", _ => true, Stop)).Message);
        Assert.Contains("isn't certain", Assert.Throws<GraftException>(() => LeftCommands.Stop([Sure, Unsure], "4200", _ => true, Stop)).Message);
        var asked = "";
        Assert.Equal("Nothing was stopped.", LeftCommands.Stop([Sure], "4100", q => { asked = q; return false; }, Stop));
        Assert.Empty(stopped);
        foreach (var part in new[] { "node (vite.js), esbuild", @"C:\work\shop", "2 programs end: node (vite.js), esbuild.", "same folder and connections and found none", "can't see every use", "saved in these programs is lost" }) Assert.Contains(part, asked);
        Assert.Equal("Stopped node (vite.js), esbuild.", LeftCommands.Stop([Sure], "4100", _ => true, Stop));
        Assert.Equal([Sure], stopped);
    }

    [Fact]
    public void Every_program_that_ends_is_named_and_more_are_asked_about_again()
    {
        LeftProgram Of(params string[] names) => Sure with { Parts = [.. names.Select((n, i) => new LeftPart(new(4100 + i, default), n, ""))] };
        var (first, more) = (Of("bash", "vite", "api", "redis", "postgres", "worker", "worker"), Of("bash", "vite", "migrate"));
        var (asked, stopped) = (new List<string>(), new List<LeftProgram>());
        LeftResult Stop(LeftProgram its) { stopped.Add(its); return its == first ? new(LeftEnd.Changed, Now: more) : new(LeftEnd.Stopped); }
        Assert.Equal("Stopped bash, vite, migrate.", LeftCommands.Stop([first], "4100", q => { asked.Add(q); return true; }, Stop));
        Assert.Contains("These 7 programs end: bash, vite, api, redis, postgres, worker (2 times).", asked[0]);
        Assert.StartsWith("More has come in", asked[1]);
        Assert.Contains("These 3 programs end: bash, vite, migrate.", asked[1]);
        Assert.Equal([first, more], stopped);
        // A no to the second question counts too.
        stopped.Clear();
        Assert.Equal("Nothing was stopped.", LeftCommands.Stop([first], "4100", q => !q.StartsWith("More"), Stop));
        Assert.Equal([first], stopped);
    }

    [Fact]
    public void An_open_app_is_named_first_and_nobody_there_means_no()
    {
        var its = Sure with { MayBeUsedBy = ["ChatGPT"] };
        Assert.EndsWith("yes, but may be used by ChatGPT", LeftCommands.List([its]).ToList()[1].TrimEnd());
        Assert.Equal("ChatGPT", JsonSerializer.SerializeToElement(LeftCommands.Listed([its]))[0].GetProperty("mayBeUsedBy")[0].GetString());
        Assert.Contains("needs your yes", Assert.Throws<GraftException>(() => LeftCommands.Stop([its], "4100", null, _ => throw new InvalidOperationException())).Message);
        // Another one was opened while the question was there.
        var (asked, more) = (new List<string>(), its with { MayBeUsedBy = ["Antigravity", "ChatGPT"] });
        Assert.StartsWith("Stopped", LeftCommands.Stop([its], "4100", q => { asked.Add(q); return true; }, p => p == its ? new(LeftEnd.Changed, Now: more) : new(LeftEnd.Stopped)));
        Assert.StartsWith("ChatGPT is open. OmniGraft can't see whether it uses this. Stop node (vite.js), started for", asked[0]);
        Assert.StartsWith("An app was opened since. Antigravity and ChatGPT are open. OmniGraft can't see whether they use this. Stop node (vite.js)", asked[1]);
    }

    [Fact]
    public void What_still_runs_afterwards_is_a_failure() =>
        Assert.Contains("Still running: node", Assert.Throws<GraftException>(() => LeftCommands.Stop([Sure], "4100", _ => true, _ => new(LeftEnd.Partly, Still: [new(default, "node", "")]))).Message);
}
