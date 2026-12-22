using System.Net.Http.Headers;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class LastFiguresTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    public void Dispose() => Directory.Delete(root, true);

    [Fact]
    public void Figures_come_back_as_they_were_saved()
    {
        var figures = new Figures(Now, Now.AddDays(-9), [new("5-hour", 41.5, Now.AddHours(2), TimeSpan.FromHours(5)), new("Weekly", 7, null)])
        { Plan = "Plus", SavedResets = new(2, Now.AddDays(3)), WaitUntil = Now.AddMinutes(5), Who = "ABCD" };
        Assert.Empty(new LastFigures(root).Load());
        new LastFigures(root).Save(new Dictionary<string, Figures> { ["claude default"] = figures });
        var read = Assert.Single(new LastFigures(root).Load()).Value;
        Assert.Equal(figures.Limits, read.Limits);
        Assert.Equal(figures with { Limits = read.Limits }, read);
    }

    [Fact]
    public void What_a_limit_covers_is_kept_and_a_file_without_it_still_loads()
    {
        void Save(Limit limit) => new LastFigures(root).Save(new Dictionary<string, Figures> { ["a"] = new(Now, Now, [limit]) });
        Limit Read() => Assert.Single(Assert.Single(new LastFigures(root).Load()).Value.Limits);
        var limit = new Limit("Example weekly", 50, null, Extra: true) { Covers = "Example" };
        Save(limit);
        Assert.Equal(limit, Read());
        Save(limit with { Covers = null });
        Assert.DoesNotContain("Covers", File.ReadAllText(Path.Combine(root, "limits.json")));
        Assert.Equal(limit with { Covers = null }, Read());
    }

    [Theory]
    [InlineData("{ oops")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{ "a": null }""")]
    [InlineData("""{ "a": { "Limits": null } }""")]
    [InlineData("""{ "a": { "Limits": [null] } }""")]
    public void An_unreadable_file_means_nothing_is_known(string text)
    {
        File.WriteAllText(Path.Combine(root, "limits.json"), text);
        Assert.Empty(new LastFigures(root).Load());
    }

    [Fact]
    public void A_mark_tells_people_apart_without_naming_them()
    {
        var account = Account.Default(Provider.ChatGpt);
        Assert.Null(Figures.Mark(account, null));
        Assert.Equal(Figures.Mark(account, "a@example.com"), Figures.Mark(account, "A@example.com"));
        Assert.NotEqual(Figures.Mark(account, "a@example.com"), Figures.Mark(account, "b@example.com"));
    }

    [Fact]
    public void A_limit_holds_until_its_reset_or_for_one_window()
    {
        Assert.True(Figures.StillHolds(new("a", 1, Now.AddMinutes(1)), Now.AddDays(-3), Now));
        Assert.False(Figures.StillHolds(new("a", 1, Now), Now.AddHours(-1), Now));
        Assert.True(Figures.StillHolds(new("a", 1, null, TimeSpan.FromHours(5)), Now.AddHours(-4), Now));
        Assert.False(Figures.StillHolds(new("a", 1, null, TimeSpan.FromHours(5)), Now.AddHours(-5), Now));
    }

    [Fact]
    public void The_log_stays_small_and_on_one_line_each()
    {
        var log = new UsageLog(root);
        log.Write("one\r\ntwo");
        Assert.Equal(["one two"], File.ReadAllLines(log.Place));
        File.WriteAllText(log.Place, new string('x', 600_000));
        log.Write("three");
        Assert.Equal(["three"], File.ReadAllLines(log.Place));
        Assert.True(File.Exists(Path.Combine(root, "usage-log.old.txt")));
    }

    [Fact]
    public void How_long_to_wait_is_taken_from_the_service_but_never_more_than_a_day()
    {
        Assert.Null(Usage.WaitAsked(null, Now));
        Assert.Null(Usage.WaitAsked(new(TimeSpan.Zero), Now));
        Assert.Null(Usage.WaitAsked(new(Now.AddMinutes(-1)), Now));
        Assert.Equal(TimeSpan.FromSeconds(90), Usage.WaitAsked(new(TimeSpan.FromSeconds(90)), Now));
        Assert.Equal(TimeSpan.FromMinutes(3), Usage.WaitAsked(new RetryConditionHeaderValue(Now.AddMinutes(3)), Now));
        Assert.Equal(TimeSpan.FromDays(1), Usage.WaitAsked(new(TimeSpan.FromDays(400)), Now));
    }
}
