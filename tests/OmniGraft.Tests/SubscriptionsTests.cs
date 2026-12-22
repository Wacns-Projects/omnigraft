using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class SubscriptionsTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "omnigraft-tests-" + Guid.NewGuid().ToString("N"));
    private string Place => Path.Combine(root, "subscriptions.json");
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }

    private static Subscription Made(string next, Every every = Every.Month, bool renews = true, Money? price = null) => new(Guid.NewGuid(), "Plan", price, every, DateOnly.Parse(next), renews);

    [Theory]
    [InlineData("2027-01-31", Every.Month, "2027-01-31", "2027-01-31")] // today
    [InlineData("2027-01-31", Every.Month, "2027-02-01", "2027-02-28")]
    [InlineData("2027-01-31", Every.Month, "2027-03-01", "2027-03-31")] // not the 28th
    [InlineData("2027-01-31", Every.Month, "2026-12-01", "2027-01-31")] // still to come
    [InlineData("2028-02-29", Every.Year, "2028-03-01", "2029-02-28")]
    [InlineData("2028-02-29", Every.Year, "2031-03-01", "2032-02-29")]
    [InlineData("2025-05-20", Every.Year, "2026-03-01", "2026-05-20")]
    [InlineData("2025-03-20", Every.Year, "2026-03-25", "2027-03-20")]
    public void The_next_renewal_keeps_to_the_first_day(string first, Every every, string today, string next) =>
        Assert.Equal(DateOnly.Parse(next), Made(first, every).NextFrom(DateOnly.Parse(today)));

    [Fact]
    public void One_that_does_not_renew_stays_on_the_day_it_ends()
    {
        var (one, day) = (Made("2027-01-31", renews: false), new DateOnly(2027, 1, 31));
        Assert.Equal(day, one.NextFrom(day.AddYears(1)));
        Assert.Equal((false, true), (one.HasEnded(day), one.HasEnded(day.AddDays(1))));
        Assert.Equal([day], one.Days(day.AddYears(-1), day.AddYears(1)));
        Assert.Empty(one.Days(day.AddDays(1), day.AddYears(1)));
    }

    [Fact]
    public void Costs_are_added_up_for_each_currency()
    {
        Subscription[] list = [Made("2027-01-01", price: new(20, "USD")), Made("2027-01-01", Every.Year, price: new(120, "USD")), Made("2027-01-01", price: new(9.5m, "EUR")),
            Made("2027-01-01"), Made("2027-01-01", renews: false, price: new(500, "USD"))];
        Assert.Equal([new Money(114m, "EUR"), new Money(360, "USD")], Subscriptions.Yearly(list));
    }

    [Fact]
    public void The_list_is_the_same_after_a_restart()
    {
        Assert.Empty(new Subscriptions(root).Load());
        Subscription[] list = [Made("2027-01-31", price: new(19.99m, "EUR")) with { Account = new("claude default", DateTimeOffset.UtcNow), Note = "Ours" }, Made("2027-01-31", Every.Year, renews: false)];
        new Subscriptions(root).Save(list);
        Assert.Equal(list, new Subscriptions(root).Load());
        Assert.Contains("\"2027-01-31\"", File.ReadAllText(Place));
        new Subscriptions(root).Save([]);
        Assert.Empty(new Subscriptions(root).Load());
    }

    [Theory]
    [InlineData("{ not a list")]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("""[{"Id":"7d6f0c0e-0000-4000-8000-000000000001","Every":"Month","Next":"2027-01-31"}]""")] // no name
    [InlineData("""[{"Id":"7d6f0c0e-0000-4000-8000-000000000001","Name":"Plan","Every":"Week","Next":"2027-01-31"}]""")]
    [InlineData("""[{"Id":"7d6f0c0e-0000-4000-8000-000000000001","Name":"Plan","Every":7,"Next":"2027-01-31"}]""")]
    [InlineData("""[{"Id":"7d6f0c0e-0000-4000-8000-000000000001","Name":"Plan","Every":"Month"}]""")] // no date
    [InlineData("""[{"Id":"7d6f0c0e-0000-4000-8000-000000000001","Name":"Plan","Every":"Month","Next":"2027-01-31","Price":{"Amount":5}}]""")] // no currency
    public void A_broken_file_is_reported_and_never_written_over(string text)
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Place, text);
        var store = new Subscriptions(root);
        Assert.Contains("can't be read, so nothing was changed", Assert.Throws<GraftException>(() => store.Load()).Message);
        Assert.Throws<GraftException>(() => store.Save([Made("2027-01-31")]));
        Assert.Equal(text, File.ReadAllText(Place));
    }
}
