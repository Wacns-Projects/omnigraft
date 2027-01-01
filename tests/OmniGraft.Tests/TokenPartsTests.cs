using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// Where the cost went, how fast replies came, and what could cost less. By counts alone.
public sealed class TokenPartsTests
{
    private static readonly DateTimeOffset Noon = new(2030, 5, 14, 12, 0, 0, TimeSpan.Zero);
    private static readonly Account Claude = new() { Provider = Provider.Claude, Name = "work", DataDir = @"C:\made up\claude" };
    private static TokenUse Use(double minute, long output, string model = "claude-opus-5-6", UseDetails? details = null) => new(Noon.AddMinutes(minute), model, @"C:\work\shop", "a", 0, 0, 0, 0, output) { Details = details };
    private static UseDetails Said(string helper = "", string tools = "", int? took = null, string branch = "main") => new(helper, branch, tools, took);

    [Fact]
    public void Each_split_adds_up_to_the_whole()
    {
        TokenUse[] uses = [Use(0, 1001, details: Said(tools: "Bash\nRead\nmcp__browser__click")), Use(1, 500, details: Said("Explore", "mcp__browser__open")) with { Pull = "shop#1" }, Use(2, 300)];
        var whole = TokenSum.Of(uses);
        foreach (var part in Enum.GetValues<TokenPart>())
        {
            var all = TokenParts.By(part, uses);
            Assert.Equal((whole.Output, whole.Cost), (all.Sum(a => a.Sum.Output), all.Sum(a => a.Sum.Cost)), (a, b) => a.Item1 == b.Item1 && Math.Abs(a.Item2 - b.Item2) < 1e-9);
        }
        Assert.Equal(["browser", "Bash", "Read", null], TokenParts.By(TokenPart.Tool, uses).Select(a => a.Name).OrderBy(n => n is null).ThenBy(n => n != "browser").ThenBy(n => n, StringComparer.Ordinal));
        Assert.Equal(["", "Explore", null], TokenParts.By(TokenPart.Helper, uses).Select(a => a.Name));
        Assert.Equal([("main", @"C:\work\shop"), (null, "")], TokenParts.By(TokenPart.Branch, uses).Select(a => (a.Name, a.Project)));
    }

    [Fact]
    public void Speed_is_the_middle_one_and_needs_enough_replies()
    {
        List<TokenUse> Timed(int count) => [.. Enumerable.Range(0, count).Select(i => Use(i, 1000, details: Said(took: i == 0 ? 3_000_000 : 10_000)))];
        Assert.Null(TokenParts.SpeedOf(Timed(TokenParts.FewestTimed - 1)));
        Assert.Equal(new ReplySpeed(21, 10, 100), TokenParts.SpeedOf(Timed(21)));
        // Short ones say nothing about tokens a second.
        Assert.Equal(new ReplySpeed(20, 10, null), TokenParts.SpeedOf(Enumerable.Range(0, 20).Select(i => Use(i, 5, details: Said(took: 10_000)))));
        Assert.Null(TokenParts.SpeedOf(Enumerable.Range(0, 50).Select(i => Use(i, 1000))));
    }

    private static IReadOnlyList<SavingTip> Tips(params TokenUse[] uses) => SavingTips.Of([.. uses.Select(u => (Claude, u))]);

    [Fact]
    public void Tips_say_what_the_same_tokens_would_cost_otherwise()
    {
        Assert.Empty(Tips());
        Assert.Empty(Tips(Use(0, 1000, "claude-haiku-5-5", Said())));
        var main = Assert.Single(Tips(Use(0, 1_000_000, details: Said())));
        Assert.Equal((TipKind.Model, "claude-sonnet-5-6", "work"), (main.Kind, main.Other, main.Most.Name));
        Assert.Equal(Prices.Cost(Use(0, 1_000_000))!.Value - Prices.Cost(Use(0, 1_000_000, "claude-sonnet-5-6"))!.Value, main.Less!.Value, 6);
        Assert.Contains(Tips(Use(0, 1_000_000, details: Said("Explore"))), t => t.Kind == TipKind.HelperModel);
        // What is small beside the rest isn't worth a word.
        Assert.DoesNotContain(Tips(Use(0, 1_000_000, details: Said()), Use(1, 10_000, details: Said("Explore"))), t => t.Kind == TipKind.HelperModel);
    }

    [Fact]
    public void A_cache_that_was_gone_after_a_pause_and_long_conversations_are_found()
    {
        TokenUse Cached(double minute, long read, long write) => Use(minute, 10, "claude-haiku-5-5", Said()) with { CacheRead = read, CacheWrite = write };
        Assert.Contains(Tips(Cached(0, 0, 80_000), Cached(20, 0, 81_000)), t => t.Kind == TipKind.CacheAgain && t.Less > 0);
        // Right after it, or still there.
        Assert.DoesNotContain(Tips(Cached(0, 0, 80_000), Cached(2, 0, 81_000)), t => t.Kind == TipKind.CacheAgain);
        Assert.DoesNotContain(Tips(Cached(0, 0, 80_000), Cached(20, 80_000, 1_000)), t => t.Kind == TipKind.CacheAgain);
        Assert.Contains(Tips(Cached(0, 250_000, 0)), t => t.Kind == TipKind.LongChats && t.Less is null);
    }

    [Fact]
    public void Hours_leave_out_breaks_and_count_two_accounts_at_once_only_once()
    {
        DateTimeOffset At(double minute) => Noon.AddMinutes(minute);
        Assert.Equal(TimeSpan.FromMinutes(25), HoursUsed.Of([At(0), At(10), At(5), At(40), At(55), At(71)], Noon, Noon.AddDays(1)));
        Assert.Equal(TimeSpan.Zero, HoursUsed.Of([At(-5), At(3)], Noon, Noon.AddDays(1)));
        Assert.Equal(new DateTime(2030, 5, 13), HoursUsed.FirstOfWeek(new(2030, 5, 14, 9, 0, 0), DayOfWeek.Monday));
        Assert.Equal(new DateTime(2030, 5, 12), HoursUsed.FirstOfWeek(new(2030, 5, 14, 9, 0, 0), DayOfWeek.Sunday));
    }
}
