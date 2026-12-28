using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using Settings = OmniGraft.App.Settings;

namespace OmniGraft.AppTests;

/// What decides whether "can be used again" is told, and whether it offers to open the account.
public sealed class UsableAgainTests
{
    public UsableAgainTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static readonly DateTimeOffset Now = AppTests.Now;
    private readonly FakeBackend backend = new() { Email = "a@example.com" };
    private readonly Clock clock = new();
    private readonly List<(string Title, string Text, AccountLink? Opens)> told = [];

    private static Limit Five(double left) => new("5-hour", left, Now.AddHours(3), TimeSpan.FromHours(5));
    private static Limit Week(double left) => new("Weekly", left, Now.AddDays(3), TimeSpan.FromDays(7));
    private static Limit Of(string group, double left) => new($"{group} weekly", left, Now.AddDays(3), TimeSpan.FromDays(7)) { Covers = group };

    private async Task<MainModel> Start()
    {
        var model = new MainModel(backend, () => clock.Now);
        model.Alert += (title, text) => told.Add((title, text, model.AlertOpens));
        await model.LoadAsync();
        return model;
    }

    private static AccountRow Work(MainModel model) => model.AllRows.Single(r => r.Name == "work");

    private async Task Read(MainModel model, params Limit[] limits)
    {
        backend.Limits["work"] = [.. limits];
        clock.Now += TimeSpan.FromMinutes(2);
        await model.RefreshOneAsync(Work(model));
    }

    /// What came back is held, and nothing else is told from here on.
    private async Task<MainModel> Held(Limit[] used, Limit[] back, int count = 1)
    {
        var its = backend.LoadSettings();
        (its.QuietAtNight, its.QuietFrom, its.QuietTo, its.AlertWhenUsedUp) = (true, 10 * 60 + 3, 11 * 60, false);
        var model = await Start();
        await Read(model, used);
        await Read(model, back);
        Assert.Equal(count, model.Settings.Held.Count);
        model.Settings.AlertBelow = 0;
        told.Clear();
        return model;
    }

    private void Tell(MainModel model)
    {
        clock.Now = Now.AddHours(1.1);
        model.TellHeld();
    }

    /// Every state that an account can be in when the quiet hours end.
    public static TheoryData<string, string> States => new()
    {
        { "as it was", nameof(Usability.Usable) },
        { "its limit isn't in the answer", nameof(Usability.Usable) },
        { "a check failed", nameof(Usability.Usable) },
        { "used up", nameof(Usability.UsedUp) },
        { "another limit used up", nameof(Usability.UsedUp) },
        { "no limits in the answer", nameof(Usability.Unknown) },
        { "stopped", nameof(Usability.Stopped) },
        { "signed out", nameof(Usability.SignedOut) },
        { "somebody else, read", nameof(Usability.SomebodyElse) },
        { "somebody else, not read", nameof(Usability.SomebodyElse) },
        { "nobody named", nameof(Usability.SomebodyElse) },
        { "unpaid", nameof(Usability.Unpaid) },
        { "refused", nameof(Usability.Refused) },
        { "checks off", nameof(Usability.ChecksOff) },
        { "removed", nameof(Usability.Gone) },
        { "figures too old", nameof(Usability.Unknown) },
    };

    [Theory]
    [MemberData(nameof(States))]
    public async Task What_was_held_back_is_told_and_opens_only_when_all_of_it_is_true_right_then(string state, string expected)
    {
        var isTold = expected == nameof(Usability.Usable);
        var model = await Held([Five(0), Week(50)], [Five(100), Week(50)]);
        var back = model.Settings.Held[0].Back!;
        var limits = new[] { Five(90), Week(50) };
        switch (state)
        {
            case "its limit isn't in the answer": limits = [Week(50)]; break;
            case "used up": limits = [Five(0), Week(50)]; break;
            case "another limit used up": limits = [Five(90), Week(0)]; break;
            case "no limits in the answer": limits = []; break;
            case "stopped": backend.StoppedBy = "Stopped for a made-up reason."; break;
            case "signed out": backend.SignedOut = true; break;
            case "somebody else, read": backend.Email = "b@example.com"; break;
            case "somebody else, not read": (backend.Email, backend.UsageProblem) = ("b@example.com", new GraftException("Made-up problem.")); break;
            case "nobody named": backend.Email = null; break;
            case "unpaid": backend.UsageProblem = new UnpaidException("Made-up bill."); break;
            case "refused": backend.UsageProblem = new RefusedException("Made-up refusal."); break;
            case "a check failed": backend.UsageProblem = new GraftException("Made-up problem."); break;
            case "removed": backend.Hidden = "work"; await model.LoadAsync(); break;
        }
        if (state == "checks off") Work(model).Account = Work(model).Account with { Paused = true };
        if (state != "removed") await Read(model, limits);
        if (state == "figures too old") backend.UsageProblem = new GraftException("Made-up problem.");
        if (state == "figures too old") { clock.Now = Now.AddDays(4); await model.RefreshOneAsync(Work(model)); clock.Now = Now.AddDays(4).AddHours(1.1); model.TellHeld(); }
        else Tell(model);
        Assert.Equal(expected, model.UsabilityOf(back).ToString());
        Assert.Equal(isTold ? [("Claude account can be used again", MainModel.LinkTo(Work(model)))] : [], told.Select(t => (t.Title, t.Opens)));
        Assert.Empty(model.Settings.Held);
    }

    /// A new state has to be given its place in the table above. The one that waits has the test below.
    [Fact]
    public void No_state_is_left_out() =>
        Assert.Equal(Enum.GetNames<Usability>().Except([nameof(Usability.NotLooked)]).Order(), States.Select(s => (string)s[1]).Distinct().Order());

    [Fact]
    public async Task After_a_restart_it_waits_until_the_sign_in_was_looked_at()
    {
        await Held([Five(0), Week(50)], [Five(100), Week(50)]);
        clock.Now = Now.AddHours(1.1);
        var again = await Start();
        Assert.Equal(Usability.NotLooked, again.UsabilityOf(again.Settings.Held[0].Back!));
        again.TellHeld();
        Assert.Empty(told);
        Assert.Single(again.Settings.Held);
        await Read(again, Five(90), Week(50));
        again.TellHeld();
        Assert.Equal("Claude account can be used again", Assert.Single(told).Title);
        Assert.Empty(again.Settings.Held);
    }

    /// Claude's limits can be read with the app's sign-in or with Claude Code's, which can be of two people.
    [Theory]
    [InlineData("A", true)]
    [InlineData("B", false)]
    [InlineData(null, false)]
    public async Task Read_with_the_other_sign_in_it_is_told_only_when_that_is_of_the_same_person(string? command, bool isTold)
    {
        backend.Claudes["work"] = new(new("A", "1"), new(command, "2"));
        backend.Sources["work"] = LimitSource.App;
        var model = await Held([Five(0), Week(50)], [Five(100), Week(50)]);
        backend.Sources["work"] = LimitSource.Command;
        await Read(model, Five(90), Week(50));
        Tell(model);
        Assert.Equal(isTold ? 1 : 0, told.Count);
    }

    [Theory]
    [InlineData(100, 100, "Gemini Claude")]
    [InlineData(0, 100, "Claude")]
    [InlineData(100, 0, "Gemini")]
    [InlineData(0, 0, "")]
    public async Task Each_group_of_models_keeps_its_own_news(double gemini, double claude, string groups)
    {
        var model = await Held([Of("Gemini", 0), Of("Claude", 0)], [Of("Gemini", 100), Of("Claude", 100)], 2);
        await Read(model, Of("Gemini", gemini), Of("Claude", claude));
        Tell(model);
        var text = string.Concat(told.Select(t => t.Text));
        Assert.Equal(groups, string.Join(' ', new[] { "Gemini", "Claude" }.Where(g => text.Contains(g + " weekly"))));
    }

    [Fact]
    public async Task Two_groups_that_come_back_at_once_are_both_told()
    {
        var model = await Start();
        await Read(model, Of("Gemini", 0), Of("Claude", 0));
        told.Clear();
        await Read(model, Of("Gemini", 100), Of("Claude", 100));
        Assert.Equal(2, told.Count);
        Assert.All(told, t => Assert.Equal(MainModel.LinkTo(Work(model)), t.Opens));
    }

    // Whose the last figures were, when all of them have reset.

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Whose_the_last_figures_were_is_kept_when_all_of_them_have_reset(bool startsTwice)
    {
        var model = await Start();
        await Read(model, Five(50), Week(50));
        await model.Saved;
        clock.Now = Now.AddDays(4);
        backend.UsageProblem = new GraftException("Made-up problem.");
        if (startsTwice)
        {
            var between = await Start();
            await between.RefreshOneAsync(Work(between));
            await between.Saved;
            clock.Now += TimeSpan.FromHours(1);
        }
        backend.Email = "b@example.com";
        var again = await Start();
        await again.RefreshOneAsync(Work(again));
        Assert.Equal("The last reading is of another sign-in", Why(again));
        await again.Saved;
        clock.Now += TimeSpan.FromHours(1);
        var third = await Start();
        await third.RefreshOneAsync(Work(third));
        Assert.Equal("The last reading is of another sign-in", Why(third));
        // As soon as it is of whoever is there now, nothing is left of that.
        backend.UsageProblem = null;
        backend.Limits["work"] = [new("Weekly", 50, clock.Now.AddDays(3), TimeSpan.FromDays(7))];
        clock.Now += TimeSpan.FromHours(1);
        await third.RefreshOneAsync(Work(third));
        Assert.Contains(third.ResetRows(), r => r.Name.Contains("work"));
    }

    [Fact]
    public async Task Somebody_else_who_signs_in_is_told_why_there_is_no_reset()
    {
        var model = await Start();
        await Read(model, Five(50), Week(50));
        (backend.Email, backend.UsageProblem) = ("b@example.com", new GraftException("Made-up problem."));
        await Read(model);
        Assert.Equal("The last reading is of another sign-in", Why(model));
        // The first person is back, and nothing new was read.
        backend.Email = "a@example.com";
        await Read(model);
        Assert.Equal("Not read yet", Why(model));
    }

    private static string Why(MainModel model) => Assert.Single(model.WithoutReset(), l => l.Contains("work")).Split(':')[0];
}
