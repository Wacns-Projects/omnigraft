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
        Assert.Null(await model.Subscriptions.SaveAsync(plan));
        Assert.Equal((paid, "In your own list: Pro, ends 17 May, $20.00 a month"), (work.PaidText, work.Subscribed));
        Assert.Contains(work.Subscribed, work.Spoken);
        // Once over, it would deny the line above.
        clock.Now = clock.Now.AddDays(4);
        model.ShowUsage();
        Assert.Equal((paid, ""), (work.PaidText, work.Subscribed));
        Assert.Single(model.Subscriptions.All);
        await model.Subscriptions.SaveAsync(plan with { Renews = true });
        Assert.Equal("In your own list: Pro, renews 17 June, $20.00 a month", work.Subscribed);
        Assert.Equal("", model.Rows.Single(r => r.Name == "new").Subscribed);
        Assert.Equal(1, backend.Reads.Count(r => r == "work"));
    }

    [Fact]
    public async Task Changes_made_at_once_are_all_kept()
    {
        var backend = new FakeBackend { Subscriptions = [Made("a", 1), Made("b", 2)] };
        var (model, _) = await Loaded(backend);
        await Task.WhenAll(model.Subscriptions.RemoveAsync(model.Subscriptions.All[0]), model.Subscriptions.RemoveAsync(model.Subscriptions.All[1]), model.Subscriptions.SaveAsync(Made("c", 3)));
        Assert.Equal(["c"], backend.Subscriptions.Select(s => s.Name));
    }

    [Fact]
    public async Task A_list_that_cannot_be_read_leaves_the_accounts_alone()
    {
        var backend = new FakeBackend { SubscriptionsProblem = new GraftException("Broken.") };
        var (model, work) = await Loaded(backend);
        Assert.Equal(("", "Broken.", true), (model.LoadError, model.Subscriptions.Problem, work.HasLimits));
        Assert.Equal("Broken.", await model.Subscriptions.SaveAsync(Made("a", 1)));
        backend.SubscriptionsProblem = null;
        backend.Subscriptions = [Made("a", 1)];
        await model.Subscriptions.LoadAsync();
        Assert.Equal(("", 1), (model.Subscriptions.Problem, model.Subscriptions.All.Count));
    }

    [Fact]
    public async Task Removing_an_account_keeps_its_subscription_without_the_link()
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        var row = model.Rows.Single(r => r.Account is { Provider: Provider.ChatGpt, Name: "research" });
        await model.Subscriptions.SaveAsync(Made("Plus", 1, account: MainModel.LinkTo(row)));
        Assert.Equal(row.FullName, model.AccountOf(model.Subscriptions.All[^1]));
        Assert.Null(await model.RemoveAsync(row, deleteFiles: false));
        Assert.Equal(("Plus", null), (model.Subscriptions.All[^1].Name, model.Subscriptions.All[^1].Account));
        Assert.Equal(3, model.Subscriptions.All.Count(s => s.Account is not null));
    }

    [Fact]
    public async Task An_account_made_later_in_the_same_folder_is_not_taken_for_the_old_one()
    {
        var backend = new FakeBackend();
        var (model, work) = await Loaded(backend);
        await model.Subscriptions.SaveAsync(Made("Pro", 1, account: MainModel.LinkTo(work) with { Created = AppTests.Now.AddYears(-1) }));
        Assert.Equal("", work.Subscribed);
        Assert.Equal("", model.AccountOf(model.Subscriptions.All[0]));
    }

    [Fact]
    public void The_list_in_words()
    {
        // Today is 14 May 2030.
        Subscription[] list = [Made("Ended", -4, renews: false), Made("Yearly", 300, every: Every.Year, price: new(120, "EUR")), Made("Monthly", 0, price: new(20, "USD")), Made("Ends", 40, renews: false), Made("Free", 0, every: Every.Year)];
        var lines = SubscriptionText.Lines(list, Today, s => "", s => "").ToList();
        Assert.Equal(["Free: Renews today", "Monthly: Renews today, $20.00 a month", "Ends: Ends 23 June", "Yearly: Renews 10 March 2031, 120.00 EUR a year", "Ended: Ended 10 May"], lines.Select(l => $"{l.Name}: {l.About}"));
        var months = SubscriptionText.Columns(list, Today, 12);
        Assert.Equal(12, months.Count);
        Assert.Equal(12 + 3, months.Sum(m => m.Payments.Count));
        Assert.Equal(["May 2030, from today: $20.00, 2 dates", "June 2030: $20.00, 2 dates", "July 2030: $20.00, 1 date"], months.Take(3).Select(m => m.ToString()));
        Assert.Equal(["14 May: Free, No price", "14 May: Monthly, $20.00", "14 June: Monthly, $20.00", "23 June: Ends ends"], months.Take(2).SelectMany(m => m.Payments).Select(p => p.ToString()));
        Assert.Equal([true, true, false], months.Take(3).Select(m => m.IsMarked));
        Assert.Equal([new("10.00 EUR", "120.00 EUR a year"), new CostFigure("$20.00", "$240.00 a year")], SubscriptionText.Costs(list));
        Assert.Equal("On average, for those that renew. One has no price, so it isn’t counted.", SubscriptionText.CostNote(list));
        Assert.Equal(("Today", "Free\nMonthly, $20.00"), SubscriptionText.Next(list, Today));
        Assert.Equal("3 renew, 1 ends, 1 has ended", SubscriptionText.Kinds(list, Today));
        Assert.Empty(SubscriptionText.Costs([]));
        Assert.Empty(SubscriptionText.Columns([], Today, 12));
    }

    [Fact]
    public void Currencies_are_never_added_up_in_the_months()
    {
        // 5 May 2031 is still within the 12 months, which makes a 13th column.
        Subscription[] list = [Made("Dollars", 22, price: new(20, "USD")), Made("Euros", 22, price: new(400, "EUR"), every: Every.Year), Made("Small", 30, price: new(1, "USD"), every: Every.Year)];
        var months = SubscriptionText.Columns(list, Today, 7);
        Assert.Equal(13, months.Count);
        Assert.Equal("May 2031, until 13 May: $20.00, 1 date", months[^1].ToString());
        Assert.Equal("400.00 EUR and $21.00", months[1].Sums);
        // Each has columns of its own, up to its own highest month, which is named at the start of every row.
        Assert.All(months, m => Assert.Equal(2, m.Bars.Count));
        Assert.Equal([56.0, 56], months[1].Bars.Select(b => b.Height));
        Assert.Equal((0.0, 56 * 20 / 21.0), (months[2].Bars[0].Height, months[2].Bars[1].Height), (a, b) => a.Item1 == b.Item1 && Math.Abs(a.Item2 - b.Item2) < 0.01);
        Assert.Equal([0, 7], Enumerable.Range(0, 13).Where(i => months[i].Bars[0].Top == "Highest: 400.00 EUR"));
        Assert.All(months, m => Assert.False(m.IsMarked));
    }

    [Fact]
    public void Plans_without_a_price_or_a_renewal_say_so()
    {
        Subscription[] free = [Made("Free", 1)];
        Assert.Equal("No plan that renews has a price.", SubscriptionText.CostNote(free));
        Assert.Equal(("15 May", "Tomorrow: Free"), SubscriptionText.Next(free, Today));
        Assert.All(SubscriptionText.Columns(free, Today, 12), m => Assert.Empty(m.Bars));
        Subscription[] ending = [Made("Ends", 1, renews: false, price: new(20, "USD"))];
        Assert.Equal("No plan renews by itself.", SubscriptionText.CostNote(ending));
        Assert.Equal(("None", "No plan renews by itself."), SubscriptionText.Next(ending, Today));
        var many = Enumerable.Range(1, 5).Select(i => Made($"Plan {i}", 1)).ToList();
        Assert.Equal("Tomorrow: Plan 1\nPlan 2\nand 3 more", SubscriptionText.Next(many, Today).For);
        // Days have no mark between thousands.
        Subscription[] far = [Made("Far", 1200)];
        Assert.Equal(("In 1200 days: Far", "in 1200 days"), (SubscriptionText.Next(far, Today).For, SubscriptionText.Grouped(far, Today, [], s => "", s => (null, ""), s => "").Single().Soon));
        var month = SubscriptionText.Columns(Enumerable.Range(1, 10).Select(i => Made($"Plan {i}", 1)).ToList(), Today, 12)[0];
        Assert.EndsWith("\nand 2 more", month.Tip);
    }

    [Fact]
    public void Plans_are_grouped_by_app_and_those_without_an_account_come_last()
    {
        Subscription[] list = [Made("Own", 1), Made("Gpt", 2), Made("Late", 9), Made("Soon", 3)];
        (Provider?, string) Of(Subscription s) => s.Name switch { "Own" => (null, "O"), "Gpt" => (Provider.ChatGpt, "W"), _ => (Provider.Claude, "D") };
        var lines = SubscriptionText.Grouped(list, Today, Enum.GetValues<Provider>(), s => "", Of, s => "");
        Assert.Equal(["Claude|Soon|D|False", "|Late|D|True", "ChatGPT|Gpt|W|True", "No account|Own|O|True"], lines.Select(l => $"{l.Heading}|{l.Name}|{l.Letter}|{l.IsLast}"));
        Assert.Equal(("Renews 17 May", "in 3 days"), (lines[0].When, lines[0].Soon));
        // With no other group, the heading only says what the list is.
        Assert.Equal("Plans", Assert.Single(SubscriptionText.Grouped([list[0]], Today, Enum.GetValues<Provider>(), s => "", Of, s => "")).Heading);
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
