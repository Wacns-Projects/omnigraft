using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// A conversation that was copied to another account is at both, and was paid for once.
public sealed class CopiedChatsTests
{
    public CopiedChatsTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static readonly DateTimeOffset Now = new(new DateTime(2030, 5, 14, 12, 0, 0, DateTimeKind.Local));
    /// $20 for a million.
    private static TokenUse Used(ulong id, string chat, long output = 1_000_000) => new(Now.AddDays(-1), "claude-opus-5-6", @"C:\work\shop", chat, 0, 0, 0, 0, output) { Id = id };
    private const string Note = "These add up to more than the total, because a copied conversation counts at each account that has it, and once in the total.";

    [Fact]
    public async Task Each_account_shows_what_it_holds_and_every_sum_over_them_counts_a_reply_once()
    {
        var backend = new FakeBackend { Choices = new() { Budget = new(80, "USD") } };
        backend.Tokens["default"] = [Used(1, "copied"), Used(2, "copied")];
        backend.Tokens["work"] = [Used(1, "copied"), Used(2, "copied"), Used(3, "own")];
        var model = new TokensModel(backend, () => [.. backend.Accounts().Where(a => a.Provider == Provider.Claude && a.Name is "default" or "work")], () => Now, default) { Period = Period.All };
        async Task Shown() { await model.Showing; }
        await model.CountAsync();
        await Shown();
        Assert.Equal(("3 M", "$60.00", 3), (model.Total, model.Price, model.Year!.Sum(d => d.Sum.Replies)));
        Assert.Equal(("$60.00", "75% of $80.00"), (model.Month!.Spent, model.Month.Note));
        model.Split = SplitBy.Account;
        await Shown();
        Assert.Equal(("3 M, 2 M", Note), (string.Join(", ", model.Lines.Select(l => l.Tokens)), model.More));
        model.Split = SplitBy.Chat;
        await Shown();
        Assert.Equal((3, Note), (model.Lines.Count, model.More));
        foreach (var split in new[] { SplitBy.Model, SplitBy.Project })
        {
            model.Split = split;
            await Shown();
            Assert.Equal(("3 M", ""), (Assert.Single(model.Lines).Tokens, model.More));
        }
        // One account by itself has nothing twice, and the file has every reply of each.
        Assert.Equal(1 + 5, (await model.ExportAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        (model.Split, model.Account) = (SplitBy.Chat, model.AccountChoices.First(a => a.Value.EndsWith("work", StringComparison.Ordinal)).Key);
        await Shown();
        Assert.Equal(("3 M", ""), (model.Total, model.More));
    }

    [Fact]
    public async Task A_copy_that_is_in_another_project_at_one_account_stays_in_the_total_of_the_chosen_one()
    {
        var backend = new FakeBackend();
        // At the first account, the replies belong to the conversation that the copied one was split off from.
        backend.Tokens["default"] = [Used(1, "first"), Used(2, "other")];
        backend.Tokens["work"] = [Used(1, "split") with { Project = @"C:\work\site" }];
        var model = new TokensModel(backend, () => [.. backend.Accounts().Where(a => a.Provider == Provider.Claude && a.Name is "default" or "work")], () => Now, default) { Period = Period.All, Split = SplitBy.Account };
        await model.CountAsync();
        await model.Showing;
        Assert.Equal("2 M", model.Total);
        model.Projects.Single(p => p.Name == "site").IsChosen = true;
        await model.Showing;
        Assert.Equal(("1 M", "$20.00", "1 M", "", 1), (model.Total, model.Price, Assert.Single(model.Lines).Tokens, model.More, model.Year!.Sum(d => d.Sum.Replies)));
    }

    [Fact]
    public async Task The_budget_is_not_reached_by_a_copy()
    {
        var (backend, told) = (new FakeBackend { Choices = new() { Budget = new(80, "USD") } }, new List<string>());
        backend.Tokens["default"] = [Used(1, "copied", 3_000_000)];
        backend.Tokens["work"] = [Used(1, "copied", 3_000_000)];
        var now = Now;
        var model = new MainModel(backend, () => now);
        model.Alert += (title, _) => told.Add(title);
        await model.LoadAsync();
        await model.WatchBudgetAsync();
        Assert.Empty(told);
        backend.Tokens["work"].Add(Used(2, "own"));
        now += TimeSpan.FromHours(2);
        await model.WatchBudgetAsync();
        Assert.Equal(["Token budget reached"], told);
    }
}
