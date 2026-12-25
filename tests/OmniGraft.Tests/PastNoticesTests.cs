using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class PastNoticesTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    private readonly PastNotices past;
    public PastNoticesTests() => past = new(root);
    public void Dispose() => Directory.Delete(root, true);
    private string Place => Path.Combine(root, "notices.jsonl");
    private static PastNotice One(string title, double daysAgo = 0) => new(Guid.NewGuid(), Now.AddDays(-daysAgo), NoticeKind.Limit, title, "5-hour limit, 6% left.");
    private string[] Titles() => [.. past.Load(Now).Notices.Select(n => n.Title)];

    [Fact]
    public void Everything_of_a_notification_comes_back_and_the_newest_is_first()
    {
        var full = One("b") with { Held = HeldBy.Muted, App = "claude", Account = "0123", Limit = "5-hour", Times = [new("Resets", Now.AddHours(1))] };
        past.Add([One("a", 1)], Now);
        past.Add([full], Now);
        var (all, whole, _) = new PastNotices(root).Load(Now);
        Assert.True(whole);
        Assert.Equal(["b", "a"], all.Select(n => n.Title));
        Assert.Equal((full.Id, full.Held, full.App, full.Account, full.Limit, full.Times[0]), (all[0].Id, all[0].Held, all[0].App, all[0].Account, all[0].Limit, all[0].Times![0]));
        // Of the same moment, the one that was added last comes first.
        past.Add([One("c")], Now);
        Assert.Equal(["c", "b", "a"], Titles());
    }

    private string[] Titles(DateTimeOffset at) => [.. past.Load(at).Notices.Select(n => n.Title)];
    private bool Has(string title) => File.ReadAllText(Place).Contains($"\"{title}\"");

    [Fact]
    public void What_is_too_old_isnt_shown_and_leaves_the_file_a_week_later()
    {
        past.Add([One("old", 29.5), One("new")], Now);
        for (var day = 1; day <= PastNotices.SureDays; day++)
        {
            past.Add([], Now.AddDays(day));
            Assert.Equal(["new"], Titles(Now.AddDays(day)));
            Assert.True(Has("old"));
        }
        past.Add([], Now.AddDays(PastNotices.SureDays + 1));
        Assert.Equal((false, true), (Has("old"), Has("new")));
    }

    [Theory]
    [InlineData(400)]
    [InlineData(-2500)]
    public void A_clock_that_is_wrong_for_a_while_costs_nothing(int days)
    {
        past.Add([One("a", 3), One("b")], Now);
        var wrong = Now.AddDays(days);
        past.Add([], wrong);
        past.Add([One("wrong", -days)], wrong);
        Assert.Equal(["wrong"], Titles(wrong));
        // Wrong for some days, and once more later on: the time between doesn't add up.
        past.Add([], wrong.AddDays(PastNotices.SureDays - 1));
        past.Add([], Now.AddDays(1));
        Assert.Equal(["b", "a"], Titles(Now.AddDays(1)));
        past.Add([], wrong.AddDays(PastNotices.SureDays + 1));
        Assert.Equal(["b", "a"], Titles(Now.AddDays(1)));
    }

    [Fact]
    public void One_that_seems_to_be_from_the_future_waits_in_the_file()
    {
        past.Add([One("later", -10), One("soon", -0.002), One("a")], Now);
        past.Add([], Now);
        Assert.Equal(["soon", "a"], Titles());
        Assert.Single(past.Load(Now).LeftOut);
        Assert.Equal(["later", "soon", "a"], Titles(Now.AddDays(10)));
    }

    [Fact]
    public void Those_that_arent_shown_count_for_the_limit_too()
    {
        past.Add([.. Enumerable.Range(1, PastNotices.Most).Select(i => One($"n{i}", i % 2 == 0 ? 500 : -500))], Now);
        past.Add([One("a"), One("b")], Now);
        Assert.Equal(PastNotices.Most, File.ReadAllLines(Place).Length);
        Assert.Equal(["b", "a"], Titles());
    }

    [Fact]
    public void An_account_is_found_by_a_mark_that_names_neither_it_nor_its_folder()
    {
        var account = new Account { Provider = Provider.Claude, Name = "jane", DataDir = @"C:\profiles\jane\data", Created = Now };
        var mark = PastNotices.MarkOf(account);
        Assert.Matches("^[0-9A-F]{16}$", mark);
        Assert.Equal(mark, PastNotices.MarkOf(account with { Name = "work" }));
        Assert.NotEqual(mark, PastNotices.MarkOf(account with { Created = Now.AddDays(1) }));
        Assert.NotEqual(PastNotices.MarkOf(Account.Default(Provider.Claude)), PastNotices.MarkOf(Account.Default(Provider.ChatGpt)));
    }

    [Fact]
    public void Only_the_last_ones_are_kept()
    {
        past.Add([.. Enumerable.Range(1, PastNotices.Most + 5).Select(i => One($"n{i}"))], Now);
        Assert.Equal(PastNotices.Most, File.ReadAllLines(Place).Length);
        Assert.Equal(($"n{PastNotices.Most + 5}", "n6"), (Titles()[0], Titles()[^1]));
    }

    [Fact]
    public void A_long_text_is_cut_and_never_within_a_character()
    {
        past.Add([One("a") with { Text = new string('x', 598) + "😀" + new string('y', 5000) }], Now);
        Assert.Equal(new string('x', 598) + "…", Assert.Single(past.Load(Now).Notices).Text);
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"Id":"6f9619ff-8b86-d011-b42d-00c04fc964ff","At":"2026-12-22T11:00:00+00:00","Kind":"limit","Title":"t"}""")]
    [InlineData("""{"Id":"6f9619ff-8b86-d011-b42d-00c04fc964ff","At":"2026-12-22T11:00:00+00:00","Kind":"limit","Title":"t","Text":"","Times":[null]}""")]
    public void A_damaged_line_costs_only_itself(string line)
    {
        past.Add([One("a")], Now);
        File.AppendAllText(Place, line + "\n");
        past.Add([One("b")], Now);
        File.AppendAllText(Place, line + "\n");
        var (all, whole, _) = past.Load(Now);
        Assert.Equal((2, false), (all.Count, whole));
    }

    [Fact]
    public void What_a_newer_version_wrote_is_read_and_stays_when_one_is_added()
    {
        File.WriteAllText(Place, """{"Id":"6f9619ff-8b86-d011-b42d-00c04fc964ff","At":"2026-12-22T11:00:00+00:00","Kind":"weather","Title":"Rain","Text":"soon","Held":"by-the-moon","App":"other","Colour":{"Name":"blue"}}""" + "\n");
        past.Add([One("a")], Now);
        var (all, whole, _) = past.Load(Now);
        Assert.True(whole);
        Assert.Equal(("weather", "by-the-moon", "other"), (all[1].Kind, all[1].Held, all[1].App));
        Assert.Contains("\"Colour\":{\"Name\":\"blue\"}", File.ReadAllText(Place));
    }

    [Fact]
    public void Only_the_named_ones_are_deleted_and_without_any_left_the_file_goes()
    {
        var (a, b) = (One("a"), One("b"));
        past.Add([a, b], Now);
        past.Remove(new HashSet<Guid> { a.Id });
        Assert.Equal(["b"], Titles());
        past.Remove(new HashSet<Guid> { b.Id });
        past.Remove(new HashSet<Guid> { b.Id });
        Assert.False(File.Exists(Place));
        Assert.Empty(past.Load(Now).Notices);
    }

    [Fact]
    public void What_the_list_leaves_out_can_be_deleted_too()
    {
        past.Add([One("old", 31), One("later", -10), One("a")], Now);
        var (listed, _, leftOut) = past.Load(Now);
        Assert.Equal((1, 2), (listed.Count, leftOut.Count));
        past.Add([One("new")], Now);
        past.Remove(leftOut.Append(listed[0].Id).ToHashSet());
        Assert.Contains("\"new\"", Assert.Single(File.ReadAllLines(Place)));
    }

    [Fact]
    public void A_file_that_cant_be_read_isnt_written_over()
    {
        past.Add([One("a")], Now);
        using (new FileStream(Place, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.ThrowsAny<IOException>(() => past.Add([One("b")], Now));
        Assert.Equal(["a"], Titles());
    }
}
