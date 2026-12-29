using System.IO;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class LimitAlertsTests
{
    public LimitAlertsTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static readonly DateTimeOffset Now = AppTests.Now; // 10:00
    private readonly FakeBackend backend = new();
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

    /// Each with its own reset, so that the limits given stay in one window.
    private async Task<string[]> Read(MainModel model, params Limit[] limits)
    {
        told.Clear();
        backend.Limits["work"] = [.. limits];
        clock.Now += TimeSpan.FromMinutes(2);
        await model.RefreshOneAsync(model.Rows.Single(r => r.Name == "work"));
        return [.. told];
    }

    private static async Task Until(Func<bool> done) { for (var i = 0; !done(); i++) { Assert.True(i < 2000); await Task.Delay(5); } }

    private static Limit Five(double left) => new("5-hour", left, Now.AddHours(3), TimeSpan.FromHours(5));
    private static Limit Week(double left, double days = 6.9) => new("Weekly", left, Now.AddDays(days), TimeSpan.FromDays(7));

    [Fact]
    public void Each_of_several_levels_is_told_once_and_a_fall_past_two_only_once()
    {
        var settings = new Settings();
        bool Due(double left, string account = "a") => LowUsage.Due(settings, account, Five(left), Now, Levels.Of("50 20 5"));
        Assert.Equal([false, true, false, true, false, true, false], new double[] { 60, 45, 21, 19, 6, 4, 1 }.Select(l => Due(l)));
        Assert.Equal([true, false, false], new double[] { 3, 2, 1 }.Select(l => Due(l, "b")));
    }

    [Fact]
    public void A_mark_from_before_the_update_stands_for_the_level_that_was_set()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "settings.json"), $$"""{ "AlertBelow": 10, "Alerted": { "a|5-hour": "{{Now.AddHours(3):O}}", "a|Weekly|used up": "{{Now.AddDays(3):O}}" } }""");
            var settings = Settings.Load(folder);
            settings.Save(folder);
            foreach (var each in new[] { settings, Settings.Load(folder) })
            {
                Assert.False(LowUsage.Due(each, "a", Five(8), Now, [10]));
                Assert.False(LowUsage.Due(each, "a", Five(8), Now, [20, 5]));
                Assert.True(LowUsage.Due(each, "a", Five(4), Now, [20, 5]));
                Assert.Null(LowUsage.Check(each, "a", Week(0, 3), Now, [10]));
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void After_a_change_of_levels_a_new_level_is_told_and_one_already_told_is_not()
    {
        var settings = new Settings();
        bool Due(string account, double left, string levels) => LowUsage.Due(settings, account, Week(left), Now, Levels.Of(levels));
        Assert.Equal([true, false, true, false], new[] { Due("a", 48, "50"), Due("a", 48, "20"), Due("a", 19, "20"), Due("a", 18, "20") });
        Assert.Equal([true, true], new[] { Due("b", 19, "20 5"), Due("b", 4, "5") });
        Assert.Equal([true, false, false], new[] { Due("c", 4, "5"), Due("c", 4, "20 5"), Due("c", 3, "50") });
        // Two entries of one account, each with its own level.
        Assert.Equal([true, false, true, false], new[] { Due("d", 45, "50"), Due("d", 45, "10"), Due("d", 9, "10"), Due("d", 9, "50") });
    }

    [Fact]
    public void Without_a_reset_time_only_the_levels_it_rose_above_are_told_again()
    {
        var settings = new Settings();
        bool Due(double left) => LowUsage.Due(settings, "a", new("5-hour", left, null), Now, [20, 5]);
        Assert.Equal([true, false, true, false, true], new double[] { 4, 7, 4, 60, 15 }.Select(Due));
    }

    [Fact]
    public async Task What_was_held_before_midnight_is_worded_for_the_time_when_it_is_shown()
    {
        var model = await Loaded(s => (s.QuietAtNight, s.AlertWhenTooFast) = (true, true));
        clock.Now = Now.AddHours(13);
        var (night, noon) = (Now.AddHours(17), Now.AddHours(28));
        var fast = new Limit("Weekly", 40, Now.AddDays(4), TimeSpan.FromDays(7));
        Assert.Empty(await Read(model, new("5-hour", 4, night, TimeSpan.FromHours(5)), new("Other", 3, noon, TimeSpan.FromDays(7)), fast));
        Assert.Equal(3, model.Settings.Held.Count);
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            model.Settings.Save(folder);
            clock.Now = Now.AddHours(21.1);
            var quiet = new QuietHours(Settings.Load(folder), () => clock.Now);
            var text = "";
            while (quiet.Next() is var (_, part)) text += part + "\n";
            Assert.DoesNotContain("tomorrow", text);
            Assert.Contains("5-hour limit, 4% left. It has reset since.", text);
            Assert.Contains($"Other limit, 3% left. {Wording.Resets(noon, clock.Now)}.", text);
            Assert.Contains("At this pace, it runs out about ", text);
            Assert.Contains($"{Wording.Resets(fast.Resets, clock.Now)}.", text);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task A_saved_reset_held_before_midnight_is_worded_for_the_time_when_it_is_shown()
    {
        var model = await Loaded(s => (s.QuietAtNight, s.AlertBeforeExpiry) = (true, true));
        clock.Now = Now.AddHours(13);
        var (soon, over) = (Now.AddHours(28), Now.AddHours(17));
        backend.Saved = new(1, soon);
        await Read(model, Week(90, 4));
        backend.Saved = new(2, over);
        await Read(model, Week(90, 4));
        Assert.Equal([Provider.Claude, Provider.Claude], model.Settings.Held.Select(h => h.App));
        clock.Now = Now.AddHours(21.1);
        model.TellHeld();
        model.TellHeld();
        var text = string.Join("\n", told);
        Assert.DoesNotContain("tomorrow", text);
        Assert.Contains($"1 saved reset to use in ChatGPT. It expires {Wording.When(soon, clock.Now)}.", text);
        Assert.Contains("2 saved resets to use in ChatGPT. The first has expired since.", text);
    }

    [Fact]
    public async Task What_was_held_leads_to_the_page_it_is_about()
    {
        var model = await Loaded(s => (s.QuietAtNight, s.QuietFrom, s.QuietTo) = (true, 9 * 60, 11 * 60));
        Place After(params Place[] about)
        {
            clock.Now = Now;
            foreach (var place in about) Assert.True(model.HoldsBack("Title", "text", keep: false, place));
            clock.Now = Now.AddHours(1);
            model.TellHeld();
            return model.AlertIsAbout;
        }
        Assert.Equal([Place.Agents, Place.Usage, Place.Agents, Place.Accounts],
            [After(Place.Agents), After(Place.Usage), After(Place.Agents, Place.Agents), After(Place.Agents, Place.Usage)]);
        Assert.Equal(4, told.Count);
        // A new one has its own again.
        Assert.Single(await Read(model, Five(4)));
        Assert.Equal(Place.Accounts, model.AlertIsAbout);
    }

    [Fact]
    public async Task A_new_time_zone_of_the_PC_is_noticed_without_a_restart()
    {
        var model = await Loaded();
        var before = TimeZoneInfo.Local;
        model.TellHeld();
        // .NET keeps the zone until it is told to forget it.
        Assert.NotSame(before, TimeZoneInfo.Local);
    }

    [Fact]
    public void An_accounts_own_level_goes_before_every_accounts_and_that_before_the_one_in_Settings()
    {
        var settings = new Settings();
        var (work, again) = (new AccountLink("w", Now), new AccountLink("w", Now.AddDays(1)));
        Assert.Equal("10", Levels.Holds(settings, work, true));
        Levels.Choose(settings, null, true, "20 5");
        Assert.Equal(("20 5", "10"), (Levels.Holds(settings, work, true), Levels.Holds(settings, work, false)));
        Levels.Choose(settings, work, true, "0");
        // One made later in the same folder is another account.
        Assert.Equal(("0", "20 5"), (Levels.Holds(settings, work, true), Levels.Holds(settings, again, true)));
        Levels.Choose(settings, work, true, Levels.Usual);
        Assert.Equal("20 5", Levels.Holds(settings, work, true));
        Assert.Equal(["Never", "Below 5% left", "Below 50%, 20% and 5%"], new[] { "0", "5", "50 20 5" }.Select(Levels.Text));
        Assert.Equal([true, false, true, false], new[] { Week(1), Five(1), new Limit("Personal spending", 1, null), new Limit("5-hour", 1, null) }.Select(Levels.IsLong));
    }

    [Fact]
    public async Task The_window_uses_the_level_of_the_account_and_the_kind_of_limit()
    {
        var model = await Loaded();
        var work = MainModel.LinkTo(model.Rows.Single(r => r.Name == "work"));
        model.ChooseLevel(work, true, "50");
        model.ChooseLevel(work, false, "0");
        Assert.Equal("Claude usage is low: work: Weekly limit, 45% left.", Assert.Single(await Read(model, Five(0), Week(45)))[..50]);
        Assert.Empty(await Read(model, Five(90), Week(44)));
        model.AlertBelow = 0;
        Assert.True(model.AlertsAtAll);
    }

    [Fact]
    public async Task Pace_is_told_only_when_chosen_and_once_in_a_window()
    {
        var model = await Loaded();
        var fast = Week(60, 6);
        Assert.Empty(await Read(model, fast));
        (model.AlertWhenTooFast, model.AlertWhenMuchLeft) = (true, true);
        var text = Assert.Single(await Read(model, fast));
        Assert.StartsWith("Claude limit may run out early: work: Weekly limit, 60% left. At this pace, it runs out about ", text);
        Assert.Contains(". Resets ", text);
        Assert.Empty(await Read(model, Week(50, 6)));
        // Its next window.
        Assert.StartsWith("Much is left of a Claude limit: work: Weekly limit, 70% left. Resets ", Assert.Single(await Read(model, Week(70, 0.5))));
        Assert.Empty(await Read(model, Week(70, 0.5)));
        // Below its level, only that it is low is told.
        Assert.StartsWith("Claude usage is low", Assert.Single(await Read(model, Week(9, 5))));
        Assert.Empty(await Read(model, Week(8, 5)));
        Assert.DoesNotContain(model.Settings.Alerted, a => a.Value < clock.Now.AddDays(-1));
    }

    [Fact]
    public void A_saved_reset_is_told_once_for_each_date_and_only_when_that_is_known()
    {
        var settings = new Settings();
        SavedResets Saved(double hours, int count = 1) => new(count, Now.AddHours(hours));
        Assert.False(LowUsage.Expires(settings, "a", Saved(5), Now));
        settings.AlertBeforeExpiry = true;
        Assert.False(LowUsage.Expires(settings, "a", new(2, null), Now) || LowUsage.Expires(settings, "a", null, Now) || LowUsage.Expires(settings, "a", Saved(49), Now)
            || LowUsage.Expires(settings, "a", Saved(-1), Now) || LowUsage.Expires(settings, "a", Saved(5, 0), Now));
        Assert.Equal([true, false, true], new[] { Saved(5, 2), Saved(5, 2), Saved(30) }.Select(s => LowUsage.Expires(settings, "a", s, Now)));
    }

    [Fact]
    public async Task A_sign_in_that_ends_soon_is_told_once_for_each_date()
    {
        var model = await Loaded();
        var row = model.Rows.Single(r => r.Name == "work");
        // The limits of the account are told as well.
        List<string> Ends() => told.Where(t => t.StartsWith("A sign-in")).ToList();
        backend.SignInEnds = clock.Now.AddDays(4);
        async Task Look() { await model.RefreshOneAsync(row); }
        await Look();
        Assert.Equal((0, ""), (Ends().Count, row.SignInEndText));
        backend.SignInEnds = clock.Now.AddDays(2);
        await Look();
        await Look();
        Assert.StartsWith($"A sign-in to Claude Code ends soon: work: It ends ", Assert.Single(Ends()));
        Assert.StartsWith("The sign-in to Claude Code ends ", row.SignInEndText);
        backend.SignInEnds = clock.Now.AddHours(-1);
        await Look();
        Assert.Equal((1, "The sign-in to Claude Code has ended. Sign in again to use it."), (Ends().Count, row.SignInEndText));
    }

    [Theory]
    [InlineData(22, 7, 23, true)]
    [InlineData(22, 7, 6.99, true)]
    [InlineData(22, 7, 7, false)]
    [InlineData(22, 7, 12, false)]
    [InlineData(9, 17, 9, true)]
    [InlineData(9, 17, 17, false)]
    [InlineData(8, 8, 8, false)]
    public void Quiet_hours_can_go_past_midnight(int from, int to, double at, bool expected) =>
        Assert.Equal(expected, QuietHours.Covers(from * 60, to * 60, TimeSpan.FromHours(at)));

    [Fact]
    public async Task Quiet_hours_hold_alerts_back_and_they_come_once_afterwards_also_after_a_restart()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var model = await Loaded(s => (s.QuietAtNight, s.QuietFrom, s.QuietTo) = (true, 9 * 60, 11 * 60));
            Assert.Empty(await Read(model, Five(4), Week(3)));
            Assert.True(model.HoldsBack("Codex", "finished", keep: false));
            model.TellHeld();
            Assert.Empty(told);
            Assert.EndsWith("3 notifications are held back.", model.QuietState);
            Assert.Equal(Settings.Silent, model.Heard(""));
            model.Settings.Save(folder);
            clock.Now = Now.AddHours(1);
            Assert.Equal("", model.Heard(""));
            for (var i = 0; i < 4; i++) model.TellHeld();
            var one = Assert.Single(told);
            Assert.StartsWith("In your quiet hours: ", one);
            Assert.Equal(3, one.Split('\n').Length);
            Assert.EndsWith(": Codex. finished", one);
            // What names an agent isn't in the file.
            var saved = Settings.Load(folder);
            Assert.Equal(2, saved.Held.Count);
            Assert.DoesNotContain("finished", File.ReadAllText(Path.Combine(folder, "settings.json")));
            var after = new QuietHours(saved, () => clock.Now);
            Assert.NotNull(after.Next());
            Assert.Null(after.Next());
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void What_does_not_fit_in_one_notification_comes_in_the_next()
    {
        var (settings, at) = (new Settings { QuietAtNight = true, QuietFrom = 600, QuietTo = 660 }, Now);
        var quiet = new QuietHours(settings, () => at);
        for (var i = 0; i < 7; i++, at = at.AddMinutes(1)) Assert.True(quiet.Hold("Title", $"{i} " + new string('x', 80), keep: i % 2 == 0));
        Assert.Null(quiet.Next());
        at = Now.AddHours(2);
        List<string> all = [];
        // The last one stands alone, with its own title.
        while (quiet.Next() is var (title, text)) { Assert.InRange(text.Length, 1, 255); all.AddRange(text.Replace("Title. ", "").Split('\n').Select(l => $"{title} {l[(l.LastIndexOf(": ") + 2)..][..1]}")); }
        Assert.Equal([.. Enumerable.Range(0, 6).Select(i => $"In your quiet hours {i}"), "Title 6"], all);
    }

    [Fact]
    public async Task The_program_runs_once_for_each_event_also_in_quiet_hours_and_not_when_off()
    {
        var model = await Loaded(s => (s.QuietAtNight, s.QuietFrom, s.QuietTo) = (true, 9 * 60, 12 * 60));
        await Read(model, Five(4));
        Assert.Empty(backend.LimitEvents);
        model.CommandProgram = " \"C:\\Tools\\notify.exe\" ";
        model.RunsCommand = true;
        Assert.Equal(@"C:\Tools\notify.exe", model.CommandProgram);
        // Looking for it can take long on a network, so the window doesn't wait for that. When it is quick, the answer is there at once.
        await Until(() => model.CommandState == "This program isn’t there.");
        backend.CommandEnds = () => 2;
        await Read(model, Five(0), Week(5));
        await Until(() => backend.LimitEvents.Count == 2 && model.CommandState.Contains("code 2"));
        await Read(model, Five(0), Week(5));
        Assert.Equal([(LimitEvent.UsedUp, "5-hour", "work"), (LimitEvent.Low, "Weekly", "work")], backend.LimitEvents.Select(c => (c.Kind, c.Limit, c.Account)));
        backend.CommandEnds = () => throw new GraftException("It is gone.");
        await model.TryCommandAsync();
        Assert.Equal(("It is gone.", LimitEvent.Test), (model.CommandState, backend.LimitEvents[^1].Kind));
    }

    [Fact]
    public async Task A_program_that_failed_for_one_event_is_not_hidden_by_the_next_that_worked()
    {
        var model = await Loaded(s => (s.RunsCommand, s.CommandProgram) = (true, @"C:\Tools\notify.exe"));
        var runs = 0;
        backend.CommandEnds = () => ++runs == 1 ? 7 : 0;
        await Read(model, Five(0), Week(5));
        await Until(() => runs == 2);
        // Time for the second one to say how it went.
        await Task.Delay(200);
        Assert.Contains("code 7", model.CommandState);
        // What the person tries is always answered.
        await model.TryCommandAsync();
        Assert.Equal(3, runs);
        Assert.StartsWith("Ran at", model.CommandState);
        // Later it works again.
        clock.Now = Now.AddHours(4);
        await Read(model, new Limit("5-hour", 0, Now.AddHours(8), TimeSpan.FromHours(5)));
        await Until(() => runs == 4 && model.CommandState.StartsWith("Ran at"));
    }

    [Fact]
    public async Task Trying_it_while_another_runs_says_that_it_waits()
    {
        var model = await Loaded(s => (s.RunsCommand, s.CommandProgram) = (true, @"C:\Tools\notify.exe"));
        using var ends = new ManualResetEventSlim();
        backend.CommandEnds = () => { ends.Wait(TimeSpan.FromSeconds(30)); return 0; };
        await Read(model, Five(4));
        var trying = model.TryCommandAsync();
        Assert.Equal("Waiting for the program that still runs…", model.CommandState);
        ends.Set();
        await trying;
        Assert.StartsWith("Ran at", model.CommandState);
    }

    [Fact]
    public void Nothing_new_is_on_at_first_and_bad_choices_cost_only_themselves()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            void Write(string text) => File.WriteAllText(Path.Combine(folder, "settings.json"), text);
            Write("""{ "AlertBelow": 20 }""");
            Assert.True(Settings.Load(folder) is { AlertWhenTooFast: false, AlertWhenMuchLeft: false, AlertBeforeExpiry: false, AlertWhenResetEarly: false, AlertWhenWorthChanges: false, MuteSounds: false, QuietAtNight: false, RunsCommand: false, LimitSound: "", OwnLevels.Count: 0 });
            Write("""{ "LimitSound": "C:\\other.wav", "QuietFrom": 9999, "QuietTo": 61, "OwnLevels": [null, { "Account": "a", "Below": "7" }, { "Account": "a", "Long": true, "Below": "20 5" }], "Held": [null], "CommandProgram": null, "MuteSounds": true }""");
            var bad = Settings.Load(folder);
            Assert.Equal(("", 1320, 420, 1, 0, "", true), (bad.LimitSound, bad.QuietFrom, bad.QuietTo, bad.OwnLevels.Count, bad.Held.Count, bad.CommandProgram, bad.MuteSounds));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Sounds_come_from_Windows_and_nothing_is_heard_when_muted()
    {
        var model = await Loaded();
        List<string> played = [];
        model.Sound.Play = played.Add;
        model.Sound.Choice = "chimes.wav";
        model.Sound.Try();
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "chimes.wav"), Assert.Single(played));
        Assert.Contains(model.Sound.Choices, c => c.Key == "chimes.wav");
        Assert.Equal("x.wav", model.Heard("x.wav"));
        model.Sound.IsMuted = true;
        Assert.Equal(Settings.Silent, model.Heard("x.wav"));
    }

    [Fact]
    public async Task While_OmniGraft_is_in_front_limits_are_held_back_if_wanted_and_the_program_still_runs()
    {
        var model = await Loaded(s => (s.RunsCommand, s.CommandProgram) = (true, @"C:\Tools\notify.exe"));
        var front = true;
        model.IsInFront = () => front;
        // Off at first.
        Assert.Single(await Read(model, Five(4)));
        told.Clear();
        model.QuietInFront = true;
        Assert.Empty(await Read(model, Five(0), Week(3)));
        await Until(() => backend.LimitEvents.Count == 3);
        Assert.StartsWith("2 notifications are held back", model.FrontState);
        // The quiet hours have nothing to do with it, and sounds stay on.
        Assert.Equal(("", "x.wav"), (model.QuietState, model.Heard("x.wav")));
        model.TellHeld();
        Assert.Empty(told);
        front = false;
        model.TellHeld();
        model.TellHeld();
        Assert.StartsWith("While you used OmniGraft: ", Assert.Single(told));
        Assert.Equal("", model.FrontState);
    }
}
