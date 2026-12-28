using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class LimitLookTests
{
    private static readonly DateTimeOffset Now = new(2030, 5, 14, 12, 0, 0, TimeSpan.Zero);
    private static readonly PriceTable Prices = new(new());
    private static TokenUse Use(string project, string session, long output, string model = "claude-opus-5-6", double hours = 0) => new(Now.AddHours(hours), model, project, session, 0, 0, 0, 0, output);

    [Fact]
    public void Shares_are_of_the_price_and_the_largest_comes_first()
    {
        var (one, two) = (Account.Default(Provider.Claude), new Account { Provider = Provider.Claude, Name = "work", DataDir = @"C:\data\work" });
        var shares = LimitShares.Of([(one, Use(@"C:\a", "1", 100)), (one, Use(@"C:\A", "2", 100, hours: -1)), (two, Use(@"C:\b", "1", 600)), (one, Use(@"C:\a", "2", 200))], Prices);
        Assert.True(shares.ByPrice);
        Assert.Equal([(@"C:\b", 0.6), (@"C:\A", 0.4)], shares.Projects.Select(p => (p.First.Project, Math.Round(p.Share, 9))));
        // The same ID at two accounts is two conversations.
        Assert.Equal([(two, 0.6), (one, 0.3), (one, 0.1)], shares.Chats.Select(c => (c.Account, Math.Round(c.Share, 9))));
        Assert.Equal(1, shares.Chats.Sum(c => c.Share), 9);
        // A cheap model takes less than its tokens say.
        shares = LimitShares.Of([(one, Use("a", "1", 1000, "claude-haiku-5-5")), (one, Use("b", "2", 1000))], Prices);
        Assert.InRange(shares.Projects[0].Share, 0.9, 1);
    }

    [Fact]
    public void A_model_without_a_price_makes_them_shares_of_the_tokens_and_no_use_has_none()
    {
        var one = Account.Default(Provider.Claude);
        var shares = LimitShares.Of([(one, Use("a", "1", 300, "made-up")), (one, Use("b", "2", 100))], Prices);
        Assert.Equal((false, 0.75), (shares.ByPrice, shares.Projects[0].Share));
        Assert.Empty(LimitShares.Of([], Prices).Projects);
        Assert.Empty(LimitShares.Of([(one, Use("a", "1", 0))], Prices).Chats);
    }

    private static LimitReading Read(double hours, double left, double resets) => new(Now.AddHours(hours), "Weekly", left, Now.AddHours(resets));

    [Fact]
    public void Earlier_windows_are_as_full_as_last_read_and_at_least_so_when_that_was_long_before_the_reset()
    {
        var past = PastWindows.Of([Read(-900, 100, -740), Read(-742, 0, -740), Read(-700, 100, -572), Read(-573, 40, -572), Read(-500, 90, -404), Read(-420, 70, -404), Read(-300, 100, -236), Read(-237, 80, -236), Read(-100, 50, 100)], TimeSpan.FromDays(7));
        Assert.Equal([(100, false), (60, false), (30, true), (20, false)], past.Windows.Select(w => (w.Used, w.IsAtLeast)));
        Assert.Equal((1, 100, 60, 0), (past.UsedUp, past.Fullest, past.Half, past.Early));
        Assert.Equal(Now.AddHours(-740), past.Windows[0].Reset);
        // What is known until two hours before the end is enough for a week, but not for 5 hours.
        LimitReading[] two = [Read(-20, 100, -10), Read(-12, 60, -10), Read(-9, 100, 100)];
        Assert.False(PastWindows.Of(two, TimeSpan.FromDays(7)).Windows.Single().IsAtLeast);
        Assert.True(PastWindows.Of(two, TimeSpan.FromHours(5)).Windows.Single().IsAtLeast);
    }

    [Fact]
    public void A_window_that_ended_early_is_left_out_and_counted()
    {
        var past = PastWindows.Of([Read(-300, 90, -236), Read(-237, 80, -236), Read(-200, 60, -68), Read(-150, 100, 18), Read(-140, 90, 18)], TimeSpan.FromDays(7));
        Assert.Equal((1, 1), (past.Windows.Count, past.Early));
        Assert.Empty(PastWindows.Of([], null).Windows);
    }
}
