using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// What a service seems to have changed about a limit, told only to who wants to know.
public sealed class LimitChangesTests
{
    public LimitChangesTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static readonly DateTimeOffset Now = AppTests.Now;
    private readonly FakeBackend backend = new() { Plan = "Pro", ChatGpts = { ["second"] = "one|YOU@EXAMPLE.COM" } };
    private readonly Clock clock = new();
    private readonly List<string> told = [];

    private async Task<MainModel> Loaded(Action<Settings>? change = null)
    {
        change?.Invoke(backend.LoadSettings());
        var model = new MainModel(backend, () => clock.Now);
        model.Alert += (title, text) => told.Add($"{title}: {text}");
        await model.LoadAsync();
        return model;
    }

    private async Task<string[]> Read(MainModel model, double left, DateTimeOffset resets, double shortLeft = 80, DateTimeOffset? shortResets = null)
    {
        told.Clear();
        backend.Limits["second"] = [new("Weekly", left, resets, TimeSpan.FromDays(7)), new("5-hour", shortLeft, shortResets ?? Now.AddHours(4), TimeSpan.FromHours(5))];
        clock.Now += TimeSpan.FromMinutes(2);
        await model.RefreshOneAsync(model.Rows.Single(r => r.Name == "second"));
        return [.. told];
    }

    [Fact]
    public async Task An_early_reset_is_told_once_when_the_next_reading_shows_it_too()
    {
        backend.Saved = new(1, null);
        var model = await Loaded(s => s.AlertWhenResetEarly = true);
        var (due, next) = (Now.AddDays(3), Now.AddDays(7));
        Assert.Empty(await Read(model, 41, due));
        Assert.Empty(await Read(model, 40, due));
        Assert.Empty(await Read(model, 100, next));
        var saves = backend.SettingsSaves;
        Assert.Equal([$"ChatGPT limit reset early: second: Weekly limit, 99% left. The reset was due {Wording.When(due, clock.Now.AddMinutes(2))}."], await Read(model, 99, next));
        // The mark is saved with the settings, for the next start.
        Assert.True(backend.SettingsSaves > saves);
        Assert.Contains(backend.LoadSettings().Alerted, a => a.Key.EndsWith("|Weekly|early") && a.Value == due);
        Assert.Empty(await Read(model, 98, next));
        // Both at once are one notification.
        var later = Now.AddDays(8);
        Assert.Empty(await Read(model, 60, next, 50));
        Assert.Empty(await Read(model, 59, next, 49));
        Assert.Empty(await Read(model, 100, later, 100, Now.AddHours(5)));
        var both = Assert.Single(await Read(model, 100, later, 100, Now.AddHours(5)));
        Assert.Matches("^ChatGPT limit reset early: second: (Weekly|5-hour) limit, 100% left. (Weekly|5-hour) limit, 100% left.$", both);
        // It is in the list, under its account.
        await model.Saved;
        Assert.All(backend.Notices, n => Assert.Null(n.About));
        Assert.Equal(2, backend.Notices.Count(n => n.Title == "ChatGPT limit reset early" && n.Kind == NoticeKind.Limit));
    }

    [Fact]
    public async Task An_early_reset_says_what_else_it_can_have_been_and_only_that()
    {
        async Task<string> Given(string name, SavedResets? saved, int? count)
        {
            var (due, next) = (clock.Now.AddDays(3), clock.Now.AddDays(7));
            (backend.Saved, backend.SavedCount) = (saved, count);
            var model = await Loaded(s => { s.AlertWhenResetEarly = true; s.Alerted.Clear(); });
            told.Clear();
            foreach (var (left, resets) in new[] { (41, due), (40, due), (100, next), (100, next) })
            {
                backend.Limits[name] = [new("Weekly", left, resets, TimeSpan.FromDays(7))];
                clock.Now += TimeSpan.FromMinutes(2);
                await model.RefreshOneAsync(model.Rows.Single(r => r.Name == name));
            }
            return Assert.Single(told);
        }
        Assert.Contains(". Using a saved reset would look the same.", await Given("second", null, null));
        // There was none to use.
        Assert.DoesNotContain("would look the same", await Given("second", null, 0));
        // Claude's plan is only what the sign-in on this PC says.
        (backend.Source, backend.Organisation) = (LimitSource.App, "org");
        backend.Claudes["work"] = new(new("you", "1"), null);
        Assert.Contains(". A new plan would look the same.", await Given("work", null, null));
    }

    [Fact]
    public async Task An_account_whose_history_cannot_be_read_keeps_no_other_from_being_compared()
    {
        backend.UnreadHistories.UnionWith(backend.Accounts().Select(a => a.Name).Where(n => n is not "second"));
        Assert.Single(await Watch(change: s => s.AlertWhenWorthChanges = true));
    }

    [Fact]
    public async Task In_the_list_a_changed_percent_leads_to_usage_and_an_early_reset_to_its_account()
    {
        Assert.Single(await Watch(change: s => s.AlertWhenWorthChanges = true));
        var model = await Loaded();
        var notice = Assert.Single(backend.Notices, n => n.Title.Contains("seems to buy less"));
        Assert.Equal((NoticeKind.Limit, NoticeAbout.Usage), (notice.Kind, notice.About));
        var past = new PastNoticesModel(model);
        await past.LoadAsync();
        var row = past.Rows.Single(r => r.Notice.Title.Contains("seems to buy less")).Notice;
        // It leads to Usage and cost also when the account is gone.
        Assert.NotNull((await past.LeadAsync(row with { Account = "gone" })).Go);
        Assert.Null((await past.LeadAsync(row with { Account = "gone", About = null })).Go);
    }

    [Fact]
    public async Task Nothing_is_told_without_the_choice_after_a_used_reset_or_about_a_muted_app()
    {
        async Task<string[]> Given(Action<Settings> choose, SavedResets? before, SavedResets? after)
        {
            var (due, next) = (clock.Now.AddDays(3), clock.Now.AddDays(7));
            choose(backend.LoadSettings());
            var model = await Loaded();
            backend.Saved = before;
            await Read(model, 41, due);
            await Read(model, 40, due);
            backend.Saved = after;
            await Read(model, 100, next);
            return await Read(model, 100, next);
        }
        Assert.Empty(await Given(_ => { }, null, null));
        Assert.Empty(await Given(s => s.AlertWhenResetEarly = true, new(2, null), new(1, null)));
        Assert.Contains("Using a saved reset would look the same.", Assert.Single(await Given(_ => { }, null, null)));
        Assert.Empty(await Given(s => { s.Alerted.Clear(); s.MutedApps = [Provider.ChatGpt]; }, null, null));
    }

    /// Weeks with 40 percent used over as many hours. From five weeks ago on, one percent buys less.
    private void Weeks(string? plan, double since = 6_000)
    {
        var mine = Figures.Mark(backend.Accounts().Single(a => a.Name == "second"), "one|YOU@EXAMPLE.COM");
        var (read, uses) = (new List<LimitReading>(), new List<TokenUse>());
        for (var week = -11; week <= 0; week++)
            for (var (hour, start) = (0, Now.AddDays(week * 7 - 2)); hour <= (week == 0 ? 47 : 166); hour++)
            {
                read.Add(new(start.AddHours(hour), "Weekly", 100 - Math.Min(hour, 40), start.AddDays(7), null, mine, null, plan));
                if (hour is > 0 and <= 40) uses.Add(new(start.AddHours(hour).AddMinutes(-20), "gpt-6-sol", @"C:\work\shop", $"{week}", 0, 0, 0, 0, (long)(week < -5 ? 10_000 : since)));
            }
        (backend.History["second"], backend.Tokens["second"]) = (read, uses);
        backend.Limits["second"] = [new("Weekly", 60, Now.AddDays(5), TimeSpan.FromDays(7))];
        if (!backend.ChatGpts.ContainsKey("third")) return;
        // Another entry of the same account reads the same.
        var theirs = Figures.Mark(backend.Accounts().Single(a => a.Name == "third"), "one|YOU@EXAMPLE.COM");
        backend.History["third"] = [.. read.Select(r => r with { Who = theirs })];
        backend.Limits["third"] = backend.Limits["second"];
    }

    private async Task<string[]> Watch(string? plan = "Pro", Action<Settings>? change = null, double since = 6_000)
    {
        told.Clear();
        clock.Now += TimeSpan.FromMinutes(3);
        Weeks(plan, since);
        var model = await Loaded(change);
        await model.RefreshAsync();
        told.Clear();
        var (asked, saves) = (backend.Reads.Count, backend.SettingsSaves);
        await model.WatchWorthAsync();
        // Notices are saved in the background, one after the other, so this one waits for them.
        await model.LoadNoticesAsync();
        Assert.Equal(asked, backend.Reads.Count);
        // What was told is saved with the settings, for the next start.
        Assert.Equal(told.Count > 0, backend.SettingsSaves > saves);
        return [.. told];
    }

    [Fact]
    public async Task Two_entries_of_one_account_tell_it_once()
    {
        backend.ChatGpts["third"] = backend.ChatGpts["second"];
        backend.Saved = new(1, null);
        Assert.Single(await Watch(change: s => s.AlertWhenResetEarly = s.AlertWhenWorthChanges = true));
        var model = await Loaded();
        var (due, next) = (clock.Now.AddDays(3), clock.Now.AddDays(7));
        told.Clear();
        foreach (var (left, resets) in new[] { (41, due), (40, due), (100, next), (100, next), (100, next) })
        {
            backend.Limits["second"] = backend.Limits["third"] = [new("Weekly", left, resets, TimeSpan.FromDays(7))];
            clock.Now += TimeSpan.FromMinutes(2);
            foreach (var name in new[] { "second", "third" }) await model.RefreshOneAsync(model.Rows.Single(r => r.Name == name));
        }
        Assert.StartsWith("ChatGPT limit reset early: ", Assert.Single(told));
    }

    [Fact]
    public async Task That_one_percent_seems_to_buy_less_is_told_once_and_only_when_wanted()
    {
        Assert.Empty(await Watch());
        Assert.DoesNotContain("second", backend.Counts);
        // The plan isn't known, so it can have been another one.
        Assert.Empty(await Watch(null, s => s.AlertWhenWorthChanges = true));
        Assert.Contains("second", backend.Counts);
        var one = Assert.Single(await Watch());
        Assert.StartsWith("A ChatGPT limit seems to buy less: second: One percent of the weekly limit seems to buy about 40% less than before, since about ", one);
        Assert.EndsWith(". Steady use elsewhere would look the same.", one);
        // Also not after a restart.
        Assert.Empty(await Watch());
        // The other way is news again, and use that stayed the same isn't.
        Assert.StartsWith("A ChatGPT limit seems to buy more: ", Assert.Single(await Watch(since: 15_000)));
        Assert.Empty(await Watch(change: s => s.Alerted.Clear(), since: 10_000));
        // Without the history, nothing is compared.
        backend.Counts.Clear();
        Assert.Empty(await Watch(change: s => s.KeepHistory = false));
        Assert.Empty(backend.Counts);
    }

    [Fact]
    public async Task Chats_are_counted_for_it_every_six_hours()
    {
        Weeks("Pro", 10_000);
        var model = await Loaded(s => s.AlertWhenWorthChanges = true);
        await model.RefreshAsync();
        async Task<int> After(double hours) { backend.Counts.Clear(); clock.Now += TimeSpan.FromHours(hours); await model.WatchWorthAsync(); return backend.Counts.Count(c => c == "second"); }
        var (first, soon, later) = (await After(0), await After(5), await After(1.1));
        Assert.Equal((1, 0, 1), (first, soon, later));
    }

    [Fact]
    public void A_change_that_moves_by_some_days_is_the_same_one()
    {
        var settings = new Settings { AlertWhenWorthChanges = true };
        bool Told(double days, double times) => LowUsage.WorthChanged(settings, "a", "Weekly", new(Now.AddDays(-days), times, 1, times, 6, 6, Now.AddDays(-90)));
        Assert.Equal([true, false, false, true, true, false], new[] { Told(40, 0.6), Told(40, 0.6), Told(33, 0.6), Told(40, 1.6), Told(5, 0.6), Told(5, 0.6) });
        LowUsage.MoveMarks(settings);
        LowUsage.Clean(settings, Now);
        Assert.Equal(3, settings.Alerted.Count);
    }
}
