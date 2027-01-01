using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// Limits that a person guesses, figures of their own commands, and the file for monitoring systems.
public sealed class OwnFiguresTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly Account account;
    private readonly string home;
    public OwnFiguresTests() { home = temp.At("own"); Directory.CreateDirectory(home); account = new() { Provider = Provider.Kimi, Name = "work", DataDir = temp.At("data") }; }
    public void Dispose() => temp.Dispose();
    private OwnFigures Its => new(home);

    [Fact]
    public void A_guess_goes_by_the_tokens_of_its_window()
    {
        var now = new DateTimeOffset(2030, 5, 14, 12, 0, 0, TimeSpan.Zero);
        TokenUse At(double hoursAgo, long tokens) => new(now.AddHours(-hoursAgo), "k", "", "a", tokens, 0, 0, 0, 0);
        var guess = new GuessedLimit(1000, 5);
        Assert.Equal(0.75, guess.LeftOf([At(6, 500), At(4, 200), At(1, 50)], now));
        Assert.Equal(0, guess.LeftOf([At(1, 5000)], now));
        Its.Save(account, guess, "");
        Assert.Equal(guess, Its.Of(account).Guess);
        Its.Save(account, null, "");
        Assert.Empty(Its.Load());
    }

    [Fact]
    public async Task A_command_runs_only_where_it_was_allowed_and_only_as_it_was()
    {
        var mark = temp.At("ran");
        Its.Save(account, null, $"echo Credits: 42 %& echo x>\"{mark}\"");
        var its = Its.Of(account);
        Assert.True(OwnFigures.MayRun(its));
        Assert.Equal([new("Credits", "42 %")], (await OwnFigures.RunAsync(its, default)).Figures);
        Assert.True(File.Exists(mark));
        File.Delete(mark);
        // Changed by hand, for another account, or copied from another PC together with its mark.
        foreach (var odd in new[] { its with { Command = its.Command + " " }, its with { Account = "other" }, its with { Allowed = "" } }) Assert.NotNull((await OwnFigures.RunAsync(odd, default)).Problem);
        var here = OwnFigures.PcMark;
        try { OwnFigures.PcMark = () => "another PC"; Assert.NotNull((await OwnFigures.RunAsync(its, default)).Problem); }
        finally { OwnFigures.PcMark = here; }
        Assert.False(File.Exists(mark));
        // A new account in the same folder doesn't get it.
        Its.Forget(account);
        Assert.Empty(Its.Load());
    }

    [Fact]
    public async Task A_command_that_hangs_or_fails_or_says_nothing_gives_no_figures()
    {
        async Task<FigureAnswer> Run(string command, double seconds = 10) { Its.Save(account, null, command); return await OwnFigures.RunAsync(Its.Of(account), default, TimeSpan.FromSeconds(seconds)); }
        var began = Environment.TickCount64;
        Assert.Contains("too long", (await Run("ping -n 30 127.0.0.1", 1)).Problem);
        // What it started keeps its output open.
        Assert.Contains("too long", (await Run("start /b ping -n 30 127.0.0.1", 1)).Problem);
        Assert.True(Environment.TickCount64 - began < 15_000);
        Assert.Contains("error 3", (await Run("exit 3")).Problem);
        Assert.Contains("no line", (await Run("echo hello")).Problem);
        Assert.Throws<GraftException>(() => Its.Save(account, null, "echo 1\necho 2"));
    }

    [Fact]
    public void Only_short_figures_are_taken_from_what_it_prints()
    {
        IReadOnlyList<string> Of(string text) => [.. OwnFigures.FiguresIn(text).Figures.Select(f => $"{f.Name}|{f.Value}")];
        Assert.Equal(["Credits|42 %", "Cost|$12.50", "Left|1,310 minutes"], Of("noise\r\nCredits: 42 %\r\nCost = $12.50\r\nLeft: 1,310 minutes\r\n"));
        Assert.Equal(OwnFigures.MostFigures, Of(string.Concat(Enumerable.Range(0, 9).Select(i => $"a{(char)('a' + i)}: {i}\n"))).Count);
        Assert.Empty(Of("at 12:30:45 it said: no\nme@example.com: 5"));
    }

    [Fact]
    public void A_list_that_cant_be_read_stays()
    {
        var place = Path.Combine(home, OwnFigures.FileName);
        File.WriteAllText(place, "{ words");
        Assert.Throws<GraftException>(() => Its.Save(account, null, "echo 1"));
        Its.Forget(account);
        Assert.Equal("{ words", File.ReadAllText(place));
    }

    [Fact]
    public void Monitoring_gets_names_and_numbers_in_its_own_format()
    {
        var at = DateTimeOffset.FromUnixTimeSeconds(1_900_000_000);
        var text = Metrics.Text(new("DESKTOP", at, [new("claude", "a \"b\"\\", "Max", at, [new("Weekly", 41.5, at.AddHours(1))], 1200, 3.25), new("kimi", "work", "", null, [], 0, 0)]));
        Assert.Contains("# TYPE omnigraft_limit_remaining_ratio gauge\nomnigraft_limit_remaining_ratio{app=\"claude\",account=\"a \\\"b\\\"\\\\\",limit=\"Weekly\"} 0.415\n", text);
        Assert.Contains("omnigraft_limit_reset_timestamp_seconds{app=\"claude\",account=\"a \\\"b\\\"\\\\\",limit=\"Weekly\"} 1900003600\n", text);
        Assert.Contains("omnigraft_tokens_30d{app=\"kimi\",account=\"work\"} 0\n", text);
        Assert.Contains("omnigraft_estimated_cost_30d_usd{app=\"claude\",account=\"a \\\"b\\\"\\\\\"} 3.25\n", text);
        Assert.DoesNotContain("DESKTOP", text);
        Assert.DoesNotContain('\r', text);
        // A name, its help and its type once each, and no time after a value.
        Assert.All(text.Split('\n').Where(l => l.Length > 0 && l[0] != '#'), l => Assert.Matches(@"^[a-z_0-9]+(\{.*\})? [0-9.]+$", l));
    }

    [Fact]
    public void The_file_for_monitoring_goes_when_it_is_turned_off_and_replaces_nothing_of_others()
    {
        var folder = temp.At("collector");
        Directory.CreateDirectory(folder);
        var (its, path) = (new Metrics(home), Path.Combine(folder, Metrics.Written));
        its.Write();
        Assert.Equal("", its.Load());
        its.Save(folder);
        Assert.StartsWith("# Written by OmniGraft.", File.ReadAllText(path));
        its.Write();
        its.Save(folder + "\\");
        Assert.True(File.Exists(path));
        its.Save("");
        Assert.False(File.Exists(path));
        File.WriteAllText(path, "theirs");
        Assert.Throws<GraftException>(() => its.Save(folder));
        Assert.Equal(("", "theirs"), (its.Load(), File.ReadAllText(path)));
        Assert.Throws<GraftException>(() => its.Save(temp.At("nowhere")));
    }
}
