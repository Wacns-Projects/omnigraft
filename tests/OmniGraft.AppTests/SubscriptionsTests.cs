using System.Globalization;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class SubscriptionsTests
{
    public SubscriptionsTests()
    {
        SynchronizationContext.SetSynchronizationContext(new OneThread());
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");
    }

    private static readonly DateOnly Today = DateOnly.FromDateTime(AppTests.Now.DateTime);
    private static Subscription Made(string name, int days, bool renews = true, AccountLink? account = null, Money? price = null, Every every = Every.Month) =>
        new(Guid.NewGuid(), name, price, every, Today.AddDays(days), renews) { Account = account };

    private static async Task<(MainModel Model, AccountRow Work)> Loaded(FakeBackend backend, Clock? clock = null)
    {
        clock ??= new();
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        return (model, model.Rows.Single(r => r.Name == "work"));
    }

    [Fact]
    public async Task The_typed_date_stands_beside_what_the_sign_in_says_and_is_named_as_the_persons_own()
    {
        var clock = new Clock();
        var backend = new FakeBackend { Paid = new(AppTests.Now.AddDays(31), AppTests.Now) };
        var (model, work) = await Loaded(backend, clock);
        var paid = work.PaidText;
        Assert.StartsWith("Paid until ", paid);
        Assert.Equal("", work.Subscribed);
        var plan = Made("Pro", 3, renews: false, MainModel.LinkTo(work), new(20, "USD"));
        Assert.Null(await model.SaveSubscriptionAsync(plan));
        Assert.Equal((paid, "In your own list: Pro, ends 17 May, $20.00 a month"), (work.PaidText, work.Subscribed));
        Assert.Contains(work.Subscribed, work.Spoken);
        // Once over, it would deny the line above.
        clock.Now = clock.Now.AddDays(4);
        model.ShowUsage();
        Assert.Equal((paid, ""), (work.PaidText, work.Subscribed));
        Assert.Single(model.Subscriptions);
        await model.SaveSubscriptionAsync(plan with { Renews = true });
        Assert.Equal("In your own list: Pro, renews 17 June, $20.00 a month", work.Subscribed);
        Assert.Equal("", model.Rows.Single(r => r.Name == "new").Subscribed);
        Assert.Equal(1, backend.Reads.Count(r => r == "work"));
    }

    [Fact]
    public async Task Changes_made_at_once_are_all_kept()
    {
        var backend = new FakeBackend { Subscriptions = [Made("a", 1), Made("b", 2)] };
        var (model, _) = await Loaded(backend);
        await Task.WhenAll(model.RemoveSubscriptionAsync(model.Subscriptions[0]), model.RemoveSubscriptionAsync(model.Subscriptions[1]), model.SaveSubscriptionAsync(Made("c", 3)));
        Assert.Equal(["c"], backend.Subscriptions.Select(s => s.Name));
    }

    [Fact]
    public async Task A_list_that_cannot_be_read_leaves_the_accounts_alone()
    {
        var backend = new FakeBackend { SubscriptionsProblem = new GraftException("Broken.") };
        var (model, work) = await Loaded(backend);
        Assert.Equal(("", "Broken.", true), (model.LoadError, model.SubscriptionsProblem, work.HasLimits));
        Assert.Equal("Broken.", await model.SaveSubscriptionAsync(Made("a", 1)));
        backend.SubscriptionsProblem = null;
        backend.Subscriptions = [Made("a", 1)];
        await model.LoadSubscriptionsAsync();
        Assert.Equal(("", 1), (model.SubscriptionsProblem, model.Subscriptions.Count));
    }

    [Fact]
    public async Task Removing_an_account_keeps_its_subscription_without_the_link()
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        var row = model.Rows.Single(r => r.Account is { Provider: Provider.ChatGpt, Name: "research" });
        await model.SaveSubscriptionAsync(Made("Plus", 1, account: MainModel.LinkTo(row)));
        Assert.Equal(row.FullName, model.AccountOf(model.Subscriptions[^1]));
        Assert.Null(await model.RemoveAsync(row, deleteFiles: false));
        Assert.Equal(("Plus", null), (model.Subscriptions[^1].Name, model.Subscriptions[^1].Account));
        Assert.Equal(3, model.Subscriptions.Count(s => s.Account is not null));
    }

    [Fact]
    public async Task An_account_made_later_in_the_same_folder_is_not_taken_for_the_old_one()
    {
        var backend = new FakeBackend();
        var (model, work) = await Loaded(backend);
        await model.SaveSubscriptionAsync(Made("Pro", 1, account: MainModel.LinkTo(work) with { Created = AppTests.Now.AddYears(-1) }));
        Assert.Equal("", work.Subscribed);
        Assert.Equal("", model.AccountOf(model.Subscriptions[0]));
    }

    [Fact]
    public void The_list_in_words()
    {
        // Today is 14 May 2030.
        Subscription[] list = [Made("Ended", -4, renews: false), Made("Yearly", 300, every: Every.Year, price: new(120, "EUR")), Made("Monthly", 0, price: new(20, "USD")), Made("Ends", 40, renews: false), Made("Free", 0, every: Every.Year)];
        var lines = SubscriptionText.Lines(list, Today, s => "", s => "").ToList();
        Assert.Equal(["Free: Renews today", "Monthly: Renews today, $20.00 a month", "Ends: Ends 23 June", "Yearly: Renews 10 March 2031, 120.00 EUR a year", "Ended: Ended 10 May"], lines.Select(l => $"{l.Name}: {l.About}"));
        var months = SubscriptionText.Months(list, Today).ToList();
        Assert.Equal(12 + 3, months.Count);
        Assert.Equal(["May 2030: 14 May: Free renews", "14 May: Monthly renews, $20.00", "June 2030: 14 June: Monthly renews, $20.00", "23 June: Ends ends"], months.Take(4).Select(m => m.ToString()));
        Assert.Equal(12, months.Count(m => m.Heading.Length > 0));
        Assert.Equal(["Those that renew cost about 10.00 EUR a month, or 120.00 EUR a year.", "Those that renew cost about $20.00 a month, or $240.00 a year.", "One has no price, so it isn’t counted."], SubscriptionText.Totals(list));
        Assert.Empty(SubscriptionText.Totals([]));
    }

    [Theory]
    [InlineData("en-US", "19.99", "1/14/2031")]
    [InlineData("de-DE", "19,99", "14.01.2031")]
    [InlineData("th-TH", "19.99", "14/1/2031")]
    [InlineData("ar-SA", "19.99", "2031-01-14")]
    public void Prices_and_dates_are_read_as_they_are_written_here(string culture, string price, string day)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
        Assert.True(SubscriptionText.TryDay(day, out var date));
        Assert.Equal(new DateOnly(2031, 1, 14), date);
        Assert.True(SubscriptionText.TryDay(date.ToDateTime(default).ToString("d", Wording.Dates), out var again));
        Assert.Equal(date, again);
        // Numbers in Arabic have marks of their own.
        if (culture != "ar-SA") Assert.True(SubscriptionText.TryPrice(price, out var amount) && amount == 19.99m);
        Assert.True(SubscriptionText.TryPrice(19.99m.ToString("0.00"), out var shown) && shown == 19.99m);
        // Another country's decimal point must not make it a hundred times as much.
        if (culture == "de-DE") Assert.False(SubscriptionText.TryPrice("20.00", out _));
        foreach (var wrong in new[] { "", "abc", "-5", "1000001" }) Assert.False(SubscriptionText.TryPrice(wrong, out _));
        Assert.Equal(3, SubscriptionText.UsualCurrency().Length);
    }

    [Fact]
    public void A_language_without_a_country_has_a_currency_too()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Assert.Equal(3, SubscriptionText.UsualCurrency().Length);
    }
}
