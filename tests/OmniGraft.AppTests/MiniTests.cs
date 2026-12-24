using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public class MiniTests
{
    public MiniTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static async Task<(MainModel Model, FakeBackend Backend, Clock Clock)> Loaded()
    {
        var (backend, clock) = (new FakeBackend(), new Clock());
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        return (model, backend, clock);
    }

    [Fact]
    public async Task The_small_window_shows_the_lowest_limit_of_each_account_until_some_are_chosen()
    {
        var (model, _, _) = await Loaded();
        var work = MiniLimits.Of(model).Single(a => a.Name.EndsWith("work"));
        Assert.Equal("Low: 6% left", Assert.Single(work.Limits).LeftText);

        var weekly = MiniLimits.Choices(model).Single(c => c.Account == work.Name && c.Name == "Weekly");
        Assert.False(weekly.Shown);
        model.MiniLimits = [weekly.Limit];
        var only = Assert.Single(MiniLimits.Of(model));
        Assert.Equal((work.Name, "60% left"), (only.Name, Assert.Single(only.Limits).LeftText));
        Assert.True(MiniLimits.Choices(model).Single(c => c.Limit == weekly.Limit).Shown);

        // Pinned in the list, another one is still not the lowest.
        model.MiniLimits = [];
        model.SaveLimitChoices(model.LimitChoices().Select(c => c with { Pinned = c.Name.Equals("weekly", StringComparison.OrdinalIgnoreCase) }));
        Assert.Equal("Low: 6% left", MiniLimits.Of(model).Single(a => a.Name == work.Name).Limits.Single().LeftText);

        // Equal, so that the window isn't written again while nothing has changed.
        Assert.Equal(MiniLimits.Of(model), MiniLimits.Of(model));
    }

    [Fact]
    public async Task A_chosen_limit_that_is_gone_is_said_and_can_be_taken_off()
    {
        var (model, _, _) = await Loaded();
        var key = MiniLimits.Choices(model).First(c => c.Account.EndsWith("work")).Limit.Account;
        model.MiniLimits = [new(key, "opus")];
        Assert.Equal("The limits chosen for this window aren’t there now.", Assert.Single(MiniLimits.Of(model)).Note);
        Assert.Contains(MiniLimits.Choices(model), c => c is { Name: "Opus (not there now)", Shown: true });
        // Choices for an account that was removed don't leave the window empty.
        model.MiniLimits = [new(@"X:\gone", "5-hour")];
        Assert.True(MiniLimits.Of(model).Count(a => a.Limits.Count > 0) > 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_choice_for_an_account_that_cannot_be_shown_does_not_count(bool paused)
    {
        var (model, backend, _) = await Loaded();
        // A second app with limits, so that something is left to show.
        backend.ChatGpts["plus"] = "plus@example.com";
        await model.LoadAsync();
        await model.RefreshAsync();
        var weekly = MiniLimits.Choices(model).Single(c => c.Account == "Claude work" && c.Name == "Weekly").Limit;
        model.MiniLimits = [weekly];
        Assert.Single(MiniLimits.Of(model));
        if (paused)
        {
            backend.PausedWork = true;
            await model.LoadAsync();
        }
        else model.Show(Provider.Claude, false);
        Assert.Contains(MiniLimits.Of(model), a => a.Name == "ChatGPT plus" && a.Limits.Count == 1);
        Assert.DoesNotContain(MiniLimits.Of(model), a => a.Name == "Claude work");
        Assert.Equal([weekly], model.MiniLimits);
    }

    [Fact]
    public async Task A_chosen_limit_that_is_hidden_in_Settings_is_said()
    {
        var (model, _, _) = await Loaded();
        model.MiniLimits = [MiniLimits.Choices(model).Single(c => c.Account == "Claude work" && c.Name == "Weekly").Limit];
        void Hide(Func<LimitChoice, bool> which) => model.SaveLimitChoices(model.LimitChoices().Select(c => c with { Hidden = which(c) }));
        Hide(c => c.Name == "weekly");
        Assert.Equal("The limits chosen for this window are hidden in Settings.", Assert.Single(MiniLimits.Of(model)).Note);
        Assert.Contains(MiniLimits.Choices(model), c => c is { Name: "Weekly (hidden in Settings)", Shown: true });
        Hide(_ => true);
        Assert.Equal("The limits chosen for this window are hidden in Settings.", Assert.Single(MiniLimits.Of(model)).Note);
    }

    [Fact]
    public async Task With_every_account_signed_out_it_says_to_sign_in()
    {
        var backend = new FakeBackend { SignedOutChatGpts = { "out" } };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        foreach (var app in new[] { Provider.Claude, Provider.Antigravity }) model.Show(app, false);
        Assert.Contains(model.Rows, r => r.SignIn is { SignedIn: false });
        Assert.Empty(MiniLimits.Of(model));
        Assert.Equal("No account is signed in. Open one in OmniGraft and sign in there.", MiniLimits.WhyNone(model));
    }

    [Fact]
    public async Task Old_figures_say_when_they_were_read()
    {
        var (model, backend, clock) = await Loaded();
        backend.UsageProblem = new GraftException("No connection.");
        clock.Now = clock.Now.AddMinutes(30);
        await model.RefreshAsync();
        var work = MiniLimits.Of(model).Single(a => a.Name.EndsWith("work"));
        Assert.StartsWith("As of ", work.Note);
        Assert.Contains("No connection.", work.Details);
    }

    [Fact]
    public async Task Showing_it_asks_no_service()
    {
        var (model, backend, _) = await Loaded();
        var reads = backend.Reads.Count;
        model.ShowMini = true;
        MiniLimits.Of(model);
        MiniLimits.Choices(model);
        Assert.Equal(reads, backend.Reads.Count);
    }

    [Fact]
    public void Its_settings_are_off_at_first_and_kept()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var first = new Settings();
            Assert.Equal((false, true, null, ""), (first.ShowMini, first.MiniOnTop, first.MiniPlace, first.UsageKey));
            new Settings { ShowMini = true, MiniOnTop = false, MiniPlace = new(-300, 40, 310.5, 0), MiniLimits = [new("a", "5-hour")], UsageKey = "Ctrl+Shift+U" }.Save(folder);
            var read = Settings.Load(folder);
            Assert.Equal((true, false, new MiniPlace(-300, 40, 310.5, 0), "Ctrl+Shift+U"), (read.ShowMini, read.MiniOnTop, read.MiniPlace, read.UsageKey));
            Assert.Equal([new("a", "5-hour")], read.MiniLimits);
            File.WriteAllText(Path.Combine(folder, "settings.json"), """{"MiniPlace":{"Left":1,"Top":1,"Width":-5,"Height":0},"MiniLimits":[null,{"Account":"a"}],"UsageKey":"Ctrl+C"}""");
            read = Settings.Load(folder);
            Assert.Equal((null, 0, ""), (read.MiniPlace, read.MiniLimits.Count, read.UsageKey));
        }
        finally { Directory.Delete(folder, true); }
    }

    private static readonly KeyCombination U = new(true, false, true, 'U'), K = new(true, false, true, 'K');

    [Fact]
    public void A_combination_that_is_taken_is_said_and_the_last_one_stays()
    {
        var (settings, saves, asked) = (new Settings(), 0, new List<string?>());
        var taken = new HashSet<KeyCombination> { K };
        var key = new UsageKey(settings, () => saves++);
        Assert.Equal(("None", false), (key.Text, key.IsOn));
        Assert.StartsWith("Off. ", key.State);
        key.Start(k => { asked.Add(k?.ToString()); return k is not null && taken.Contains(k) ? $"Another program already uses {k}." : null; });
        Assert.Empty(asked);

        key.Choose(U);
        Assert.Equal(("Ctrl+Shift+U", 1), (settings.UsageKey, saves));
        Assert.StartsWith("Ctrl+Shift+U shows the limits by the clock", key.State);
        key.Choose(K);
        Assert.Equal("Another program already uses Ctrl+Shift+K. Press another combination. Ctrl+Shift+U still works.", key.State);
        key.Choose(new(true, false, false, 'C'));
        Assert.Equal("Hold two of Ctrl, Alt and Shift with the key. Ctrl+Shift+U still works.", key.State);
        Assert.Equal(("Ctrl+Shift+U", 1), (settings.UsageKey, saves));
        key.TurnOff();
        Assert.Equal(("", 2, false), (settings.UsageKey, saves, key.IsOn));
        Assert.Equal(["Ctrl+Shift+U", "Ctrl+Shift+K", null], asked);
    }

    [Fact]
    public void A_combination_that_is_taken_at_the_start_is_tried_again()
    {
        var problem = "Another program already uses Ctrl+Shift+U.";
        var tries = 0;
        var key = new UsageKey(new() { UsageKey = "Ctrl+Shift+U" }, () => { });
        key.Start(_ => { tries++; return problem; });
        Assert.Equal("Ctrl+Shift+U doesn’t work now. Another program already uses Ctrl+Shift+U. OmniGraft keeps trying.", key.State);
        problem = null;
        key.TryAgain();
        key.TryAgain();
        Assert.Equal(2, tries);
        Assert.StartsWith("Ctrl+Shift+U shows", key.State);
    }
}
