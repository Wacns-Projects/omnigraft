using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class BudgetTests
{
    public BudgetTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    /// By the PC's own clock, as months are.
    private static DateTimeOffset At(int month, int day, int hour = 12, int minute = 0) => new(new DateTime(2030, month, day, hour, minute, 0, DateTimeKind.Local));
    /// $20 for a million.
    private static TokenUse Used(DateTimeOffset at, long output, string model = "claude-opus-5-6") => new(at, model, @"C:\work\shop", "a", 0, 0, 0, 0, output);

    private static async Task<(MainModel Model, FakeBackend Backend, Clock Clock, List<string> Told)> Loaded(TokenChoices choices, DateTimeOffset now)
    {
        var (backend, clock, told) = (new FakeBackend { Choices = choices }, new Clock { Now = now }, new List<string>());
        var model = new MainModel(backend, () => clock.Now);
        model.Alert += (title, text) => told.Add($"{title}: {text}");
        await model.LoadAsync();
        return (model, backend, clock, told);
    }

    private static readonly TokenChoices Eighty = new() { Budget = new(80, "USD") };

    [Fact]
    public async Task Nothing_is_counted_without_a_budget_or_with_its_warning_off()
    {
        var (model, backend, clock, told) = await Loaded(new(), At(5, 14));
        backend.Tokens["work"] = [Used(At(5, 14), 9_000_000)];
        foreach (var choices in new[] { new(), Eighty with { TellBudget = false }, Eighty with { Budget = new(80, "GBP"), Currency = "EUR" } })
        {
            backend.Choices = choices;
            clock.Now += TimeSpan.FromHours(2);
            await model.WatchBudgetAsync();
        }
        Assert.Empty(backend.Counts);
        // Once there is one, the next look counts.
        backend.Choices = Eighty;
        clock.Now += TimeSpan.FromMinutes(1);
        await model.WatchBudgetAsync();
        Assert.Equal(["default", "work", "new"], backend.Counts);
        Assert.Single(told);
        Assert.Empty(backend.Reads);
    }

    [Fact]
    public async Task Chats_are_counted_once_an_hour_until_the_budget_is_reached_and_that_is_told_once_a_month()
    {
        var (model, backend, clock, told) = await Loaded(Eighty, At(5, 14));
        // April's are not this month's, and the accounts are added up.
        backend.Tokens["default"] = [Used(At(4, 30, 23, 59), 9_000_000), Used(At(5, 1, 0), 2_000_000)];
        backend.Tokens["work"] = [Used(At(5, 2), 1_990_000)];
        async Task<int> Looks(TimeSpan later)
        {
            clock.Now += later;
            await model.WatchBudgetAsync();
            return backend.Counts.Count(c => c == "work");
        }
        Assert.Equal(1, await Looks(default));
        backend.Tokens["work"].Add(Used(At(5, 14), 20_000));
        Assert.Equal(1, await Looks(TimeSpan.FromMinutes(59)));
        Assert.Empty(told);
        Assert.Equal(2, await Looks(TimeSpan.FromMinutes(1)));
        Assert.Equal("Token budget reached: $80.20 of $80.00 this month, estimated at API prices. This is not a bill.", Assert.Single(told));
        // Nothing is left to find out this month.
        Assert.Equal(2, await Looks(TimeSpan.FromDays(2)));

        backend.Choices = Eighty with { Budget = new(80.10m, "USD") };
        Assert.Equal(3, await Looks(TimeSpan.FromHours(1)));
        Assert.Equal(2, told.Count);

        clock.Now = At(6, 1, 0, 5);
        Assert.Equal(4, await Looks(default));
        Assert.Equal(2, told.Count);
        backend.Tokens["work"].Add(Used(At(6, 1, 0, 30), 5_000_000));
        Assert.Equal(5, await Looks(TimeSpan.FromHours(1)));
        Assert.Equal(3, told.Count);
        Assert.Empty(backend.Reads);
    }

    [Fact]
    public async Task Hours_of_a_day_and_a_week_are_told_once_when_they_are_used_up()
    {
        var (model, backend, clock, told) = await Loaded(new() { Hours = new(1, 1.5) }, At(5, 14, 12));
        // Every ten minutes from eleven on, at two accounts at once, which counts once.
        backend.Tokens["work"] = [.. Enumerable.Range(0, 6).Select(i => Used(At(5, 14, 11, i * 10), 1))];
        backend.Tokens["default"] = [Used(At(5, 14, 11, 5), 1)];
        await model.WatchBudgetAsync();
        Assert.Empty(told);
        backend.Tokens["work"].Add(Used(At(5, 14, 12), 1));
        clock.Now += TimeSpan.FromMinutes(14);
        await model.WatchBudgetAsync();
        Assert.Empty(told);
        clock.Now += TimeSpan.FromMinutes(1);
        await model.WatchBudgetAsync();
        Assert.Equal("Your hours for today are used up: The time you set is 1 h. Nothing is stopped.", Assert.Single(told));
        clock.Now += TimeSpan.FromMinutes(15);
        await model.WatchBudgetAsync();
        Assert.Single(told);
        // The next day is a new one, and the week goes on.
        backend.Tokens["work"].AddRange(Enumerable.Range(0, 5).Select(i => Used(At(5, 15, 9, i * 10), 1)));
        clock.Now = At(5, 15, 10);
        await model.WatchBudgetAsync();
        Assert.StartsWith("Your hours for this week are used up", told[^1]);
        Assert.Equal(2, told.Count);
        clock.Now = At(5, 15, 11);
        await model.WatchBudgetAsync();
        Assert.Equal(2, told.Count);
        Assert.Empty(backend.Reads);
    }

    [Fact]
    public async Task Hours_are_typed_and_saved_beside_the_budget()
    {
        var (main, backend, _, _) = await Loaded(new(), At(5, 14));
        var model = main.Tokens();
        await model.CountAsync();
        Assert.Equal("", model.HoursText);
        model.Hours.Save();
        Assert.Equal("Type the hours first.", model.Hours.Answer);
        model.Hours.Day = "25";
        model.Hours.Save();
        Assert.Contains("up to 24", model.Hours.Answer);
        Assert.Null(backend.Choices.Hours);
        Assert.True(model.Hours.HasTyped);
        (model.Hours.Day, model.Hours.Week) = ("7.5", "");
        model.Hours.Save();
        Assert.Equal((new OwnHours(7.5, null), "Saved.", false), (backend.Choices.Hours, model.Hours.Answer, model.Hours.HasTyped));
        model.Hours.Day = "";
        model.Hours.Save();
        Assert.Equal((null, "The hours are removed."), (backend.Choices.Hours, model.Hours.Answer));
    }

    [Fact]
    public async Task A_budget_changed_during_the_count_is_the_one_that_is_told_about()
    {
        var (model, backend, clock, told) = await Loaded(Eighty, At(5, 14));
        backend.Tokens["work"] = [Used(At(5, 2), 5_000_000)];
        backend.Counting = _ => backend.Choices = Eighty with { Budget = new(200, "USD") };
        await model.WatchBudgetAsync();
        Assert.Empty(told);
        backend.Counting = _ => backend.Choices = new();
        clock.Now += TimeSpan.FromHours(1);
        await model.WatchBudgetAsync();
        Assert.Empty(told);
    }

    [Fact]
    public async Task One_count_at_a_time_and_none_after_quitting()
    {
        var (model, backend, clock, told) = await Loaded(Eighty, At(5, 14));
        backend.Tokens["work"] = [Used(At(5, 2), 5_000_000)];
        var second = Task.CompletedTask;
        backend.Counting = a =>
        {
            if (a.Name != "work") return;
            clock.Now += TimeSpan.FromHours(3);
            second = model.WatchBudgetAsync();
            model.Quit();
        };
        await model.WatchBudgetAsync();
        await second;
        Assert.Equal(["default", "work"], backend.Counts);
        Assert.Empty(told);
    }

    [Fact]
    public async Task An_account_removed_during_the_count_is_left_out_and_an_app_that_is_missing_is_not()
    {
        var (model, backend, clock, told) = await Loaded(Eighty, At(5, 14));
        backend.Tokens["work"] = [Used(At(5, 2), 5_000_000)];
        backend.Tokens["default"] = [Used(At(5, 2), 1000)];
        backend.Counting = a => { if (a.Name == "work") backend.Hidden = "work"; model.LoadAsync().Wait(); };
        await model.WatchBudgetAsync();
        Assert.Empty(told);
        // The usual account can only be gone from the list for a while.
        backend.Tokens["default"] = [Used(At(5, 2), 5_000_000)];
        backend.Counting = a => { backend.Hidden = "default"; model.LoadAsync().Wait(); };
        clock.Now += TimeSpan.FromHours(1);
        await model.WatchBudgetAsync();
        Assert.Single(told);
        Assert.Empty(backend.Forgotten);
    }

    [Fact]
    public async Task What_cannot_be_read_stops_nothing_and_makes_it_at_least()
    {
        var (model, backend, clock, told) = await Loaded(Eighty, At(5, 14));
        backend.Tokens["default"] = [Used(At(5, 2), 4_000_000)];
        backend.ChoicesProblem = new GraftException("no");
        await model.WatchBudgetAsync();
        Assert.Empty(backend.Counts);
        (backend.ChoicesProblem, backend.TokenProblem) = (null, new IOException("no"));
        await model.WatchBudgetAsync();
        Assert.StartsWith("Token budget reached: At least $80.00 of $80.00 this month", Assert.Single(told));
        Assert.Equal("", model.Message);
    }

    [Theory]
    [InlineData("USD", 1, 80, "USD", 1_000_000, false, "$20.00 of $80.00", 25, false, "$20.00", "25% of $80.00")]
    [InlineData("USD", 1, 80, "USD", 1_000_000, true, "at least $20.00 of $80.00", 25, false, "$20.00+", "At least 25% of $80.00")]
    // Not 100% before it is reached.
    [InlineData("USD", 1, 2001, "USD", 100_000_000, false, "$2,000 of $2,001", 2000 / 2001.0 * 100, false, "$2,000", "99% of $2,001")]
    [InlineData("EUR", 0.5, 20, "EUR", 2_000_000, false, "20.00 EUR of 20.00 EUR", 100, true, "20.00 EUR", "The budget of 20.00 EUR is reached")]
    // One in US dollars needs no rate.
    [InlineData("EUR", 0.5, 30, "USD", 3_000_000, false, "$60.00 of $30.00", 100, true, "$60.00", "The budget of $30.00 is reached")]
    [InlineData("EUR", 0.5, 30, "GBP", 3_000_000, false, null, 0, false, "", "")]
    public void Only_amounts_with_a_known_rate_are_compared(string currency, double rate, int amount, string of, long tokens, bool mayMiss, string? text, double share, bool reached, string spent, string note)
    {
        var choices = new TokenChoices { Currency = currency, Rate = rate, Budget = new(amount, of) };
        Assert.Equal(text is null ? null : new BudgetState(text, share, reached) { Spent = spent, Note = note }, Budget.Of(TokenSum.Of([Used(At(5, 2), tokens)], new(choices)), mayMiss, choices));
    }

    [Fact]
    public async Task The_window_shows_the_month_of_every_account_whatever_is_chosen()
    {
        var (main, backend, clock, _) = await Loaded(Eighty, At(5, 14));
        backend.Tokens["default"] = [Used(At(4, 30), 9_000_000), Used(At(5, 2), 1_000_000)];
        backend.Tokens["work"] = [Used(At(5, 3), 1_000_000, "claude-sonnet-5-6"), Used(At(5, 3), 5, "someone-else")];
        var model = main.Tokens();
        (model.Period, model.Account) = (Period.Today, "Claude/");
        await model.CountAsync();
        Assert.Equal("This month: at least $30.00 of $80.00.", model.MonthText);
        backend.Tokens["work"].RemoveAt(1);
        backend.Whole = At(5, 1, 1);
        await model.CountAsync();
        Assert.StartsWith("This month: at least ", model.MonthText);
        backend.Whole = At(5, 1, 0);
        await model.CountAsync();
        Assert.Equal("This month: $30.00 of $80.00.", model.MonthText);
        clock.Now = At(6, 1, 0);
        await model.LookAgainAsync();
        Assert.Equal("This month: $0.00 of $80.00.", model.MonthText);
        backend.Choices = Eighty with { Currency = "EUR", Budget = new(80, "GBP") };
        await model.LookAtChoicesAsync();
        Assert.StartsWith("Your budget is 80.00 GBP. To compare it, choose GBP under ", model.MonthText);
        Assert.Equal(("", "Budget for a month, in EUR"), (model.MonthBudget.Text, model.MonthBudget.Name));
    }

    [Fact]
    public async Task An_amount_is_typed_kept_and_taken_away_with_an_answer_each_time()
    {
        var (main, backend, _, _) = await Loaded(new() { Currency = "EUR" }, At(5, 14));
        var model = main.Tokens();
        await model.CountAsync();
        string Save(string text) { model.MonthBudget.Text = text; Assert.Equal("", text.Length > 0 ? model.MonthBudget.Answer : ""); model.MonthBudget.Save(); return model.MonthBudget.Answer; }
        Assert.Equal("Type an amount first.", Save(""));
        foreach (var wrong in new[] { "0", "-5", "0.001", "10,00", "abc", "1000000000000", "9" + new string('0', 19) })
            Assert.StartsWith($"“{wrong}” isn’t an amount.", Save(wrong));
        Assert.StartsWith("“1,000” can be read in two ways. Type 1000 or 1.000.", Save("1,000"));
        Assert.Null(backend.Choices.Budget);
        Assert.Equal(("Saved.", new Money(80.5m, "EUR"), "80.5"), (Save(" 80.50 "), backend.Choices.Budget, model.MonthBudget.Text));
        // What isn't saved yet stays through a count.
        model.MonthBudget.Text = "12";
        await model.CountAsync();
        Assert.Equal(("12", new Money(80.5m, "EUR")), (model.MonthBudget.Text, backend.Choices.Budget));
        backend.ChoicesProblem = new GraftException("The file can't be read.");
        Assert.Equal("The file can't be read.", Save("12"));
        model.MonthBudget.Tells = false;
        Assert.Equal((true, "The file can't be read."), (model.MonthBudget.Tells, model.MonthBudget.Answer));
        backend.ChoicesProblem = null;
        model.MonthBudget.Tells = false;
        Assert.Equal((false, false, ""), (model.MonthBudget.Tells, backend.Choices.TellBudget, model.MonthBudget.Answer));
        Assert.Equal(("The budget is removed.", null), (Save(""), backend.Choices.Budget));
    }
}
