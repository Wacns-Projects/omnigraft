using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class EraseTests
{
    public EraseTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static TokenUse Used(DateTimeOffset at, long output) => new(at, "claude-opus-5-6", @"C:\work\shop", "a", 0, 0, 0, 0, output);

    private static async Task<(MainModel Main, TokensModel Model, FakeBackend Backend, Clock Clock)> Counted()
    {
        var (backend, clock) = (new FakeBackend { Choices = new() { Budget = new(80, "USD") } }, new Clock());
        backend.Tokens["work"] = [Used(AppTests.Now.AddDays(-20), 1000), Used(AppTests.Now, 1000)];
        var main = new MainModel(backend, () => clock.Now);
        await main.LoadAsync();
        var model = main.Tokens();
        await model.CountAsync();
        Assert.True(model.HasUse);
        return (main, model, backend, clock);
    }

    [Fact]
    public async Task After_erasing_nothing_is_shown_or_counted_until_it_is_turned_on()
    {
        var (main, model, backend, clock) = await Counted();
        Assert.Contains(TokensModel.Date(DateOnly.FromDateTime(AppTests.Now.AddDays(-20).LocalDateTime)), model.EraseQuestion);
        Assert.Contains("can’t be counted again", model.EraseQuestion);
        var counts = backend.Counts.Count;
        model.Period = Period.Own;
        await model.EraseAsync();
        Assert.Equal((true, false, false, false, false, false, ""), (model.IsOff, model.HasUse, model.IsEmpty, model.CanRefresh, model.IsOwn, model.HasPlans, model.MonthText));
        Assert.Equal(("The counts are erased.", new Money(80, "USD")), (model.State, backend.Choices.Budget));

        await model.CountAsync();
        await model.CountAsync(again: true);
        clock.Now += TimeSpan.FromDays(1);
        await model.LookAgainAsync();
        await main.WatchBudgetAsync();
        Assert.Equal((counts, 0), (backend.Counts.Count, backend.Forgotten.Count));
        Assert.False(model.HasUse);

        model.Period = Period.All;
        backend.Tokens["work"] = [Used(AppTests.Now, 3000)];
        await model.TurnOnAsync();
        Assert.Equal((false, "3 K", false), (model.IsOff, model.Total, backend.Choices.Off));
        Assert.StartsWith("Counted ", model.State);
    }

    [Fact]
    public async Task What_goes_wrong_is_said_where_the_person_looks()
    {
        var (_, model, backend, _) = await Counted();
        backend.ChoicesProblem = new GraftException("The file can't be read.");
        await model.EraseAsync();
        Assert.Equal((false, true, "Nothing was erased. The reason is above."), (model.IsOff, model.CanCount, model.State));
        Assert.StartsWith("The file can't be read.", model.Problem);

        (backend.ChoicesProblem, backend.EraseProblem) = (null, new GraftException("1 file is left."));
        await model.EraseAsync();
        Assert.Equal((true, false, "1 file is left.", ""), (model.IsOff, model.HasUse, model.State, model.Problem));

        // The next look tries again and still says so, until nothing is left.
        await model.CountAsync();
        Assert.Equal((true, "1 file is left."), (model.IsOff, model.State));
        // Or what was to be erased would be counted again.
        await model.TurnOnAsync();
        Assert.Equal((true, true, "1 file is left."), (model.IsOff, backend.Choices.Off, model.OnAnswer));
        backend.EraseProblem = null;
        await model.CountAsync();
        Assert.Equal((true, ""), (model.IsOff, model.State));

        backend.ChoicesProblem = new GraftException("The file can't be read.");
        await model.TurnOnAsync();
        Assert.Equal((true, "The file can't be read."), (model.IsOff, model.OnAnswer));
        backend.ChoicesProblem = null;
        await model.TurnOnAsync();
        Assert.Equal((false, ""), (model.IsOff, model.OnAnswer));
    }

    [Fact]
    public async Task A_period_that_begins_before_the_counts_are_complete_says_so()
    {
        var (_, model, backend, _) = await Counted();
        Assert.Equal("", model.Missing);
        backend.Whole = AppTests.Now.AddDays(-10);
        await model.CountAsync();
        Assert.Contains($"from before {TokensModel.Date(DateOnly.FromDateTime(backend.Whole.LocalDateTime))} may be missing", model.Missing);
        async Task<string> In(Period period) { model.Period = period; await model.LookAtChoicesAsync(); return model.Missing; }
        Assert.Equal("", await In(Period.Week));
        Assert.NotEqual("", await In(Period.All));
        // Also when there is nothing in it.
        backend.Tokens["work"] = [Used(AppTests.Now, 1000)];
        await model.CountAsync();
        (model.OwnFrom, model.OwnTo) = (AppTests.Now.AddDays(-15).LocalDateTime, AppTests.Now.AddDays(-14).LocalDateTime);
        Assert.NotEqual("", await In(Period.Own));
        Assert.False(model.HasUse);
        // Nobody can miss chats from before Claude Code was there.
        backend.Whole = AppTests.Now.AddDays(-36_500);
        await model.CountAsync();
        Assert.Equal("", await In(Period.All));
    }
}
