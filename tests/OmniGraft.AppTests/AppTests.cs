using System.Globalization;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public class AppTests
{
    public AppTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    internal static readonly DateTimeOffset Now = new(2030, 5, 14, 10, 0, 0, TimeSpan.FromHours(2)); // a Tuesday
    private static readonly CultureInfo British = CultureInfo.GetCultureInfo("en-GB");

    [Theory]
    [InlineData(2, "Resets 12:00")]
    [InlineData(20, "Resets tomorrow 06:00")]
    [InlineData(72, "Resets Fri 10:00")]
    [InlineData(168, "Resets 21 May")]
    [InlineData(-1, "Resets now")]
    public void Reset_times_read_naturally(int hours, string expected) =>
        Assert.Equal(expected, Wording.Resets(Now.AddHours(hours), Now, British));

    [Fact]
    public void Reset_times_use_the_local_clock()
    {
        Assert.Equal("Resets 12:00", Wording.Resets(new DateTimeOffset(2030, 5, 14, 10, 0, 0, TimeSpan.Zero), Now, British));
        Assert.Equal("", Wording.Resets(null, Now, British));
    }

    [Theory]
    [InlineData(100, "100% left")]
    [InlineData(9.9, "9% left")]
    [InlineData(0.4, "<1% left")]
    [InlineData(0, "None left")]
    public void The_amount_left_is_never_rounded_up(double left, string expected) => Assert.Equal(expected, Wording.Left(left));

    private static Limit Low(DateTimeOffset? resets, double left = 5) => new("5-hour", left, resets);

    [Fact]
    public void A_low_limit_alerts_once_per_window()
    {
        var settings = new Settings();
        Assert.False(LowUsage.Due(settings, "a", Low(Now.AddHours(2), 10), Now));
        Assert.True(LowUsage.Due(settings, "a", Low(Now.AddHours(2)), Now));
        Assert.False(LowUsage.Due(settings, "a", Low(Now.AddHours(2).AddSeconds(3), 2), Now));
        Assert.False(LowUsage.Due(settings, "a", Low(null, 2), Now));
        Assert.True(LowUsage.Due(settings, "b", Low(Now.AddHours(2)), Now));
        Assert.True(LowUsage.Due(settings, "a", new("Weekly", 3, Now.AddDays(3)), Now));
        Assert.True(LowUsage.Due(settings, "a", Low(Now.AddHours(7)), Now.AddHours(3)));
    }

    [Fact]
    public void Without_a_reset_time_a_recovery_starts_a_new_window()
    {
        var settings = new Settings();
        Assert.True(LowUsage.Due(settings, "a", Low(null), Now));
        Assert.False(LowUsage.Due(settings, "a", Low(null, 1), Now));
        Assert.False(LowUsage.Due(settings, "a", Low(null, 90), Now));
        Assert.True(LowUsage.Due(settings, "a", Low(null), Now));
    }

    [Fact]
    public void A_limit_used_up_and_back_is_told_once_each()
    {
        var settings = new Settings();
        UsageAlert? Check(double left, double hours = 0) => LowUsage.Check(settings, "a", Low(Now.AddHours(hours < 2 ? 2 : 7), left), Now.AddHours(hours));
        Assert.Equal(UsageAlert.Low, Check(8));
        Assert.Equal(UsageAlert.UsedUp, Check(0));
        Assert.Null(Check(0));
        Assert.Null(Check(1)); // rounding
        Assert.Null(Check(0));
        Assert.Equal(UsageAlert.Back, Check(100, 3));
        Assert.Null(Check(100, 3));
        Assert.Equal(UsageAlert.UsedUp, Check(0, 4));
        Assert.Null(Check(0, 4));
    }

    [Fact]
    public void Used_up_and_back_can_be_turned_off_by_themselves()
    {
        var settings = new Settings { AlertWhenUsedUp = false, AlertWhenBack = false };
        UsageAlert? Check(double left) => LowUsage.Check(settings, "a", Low(Now.AddHours(2), left), Now);
        Assert.Equal(UsageAlert.Low, Check(0));
        Assert.Null(Check(100));
        settings.AlertBelow = 0;
        (settings.AlertWhenUsedUp, settings.AlertWhenBack) = (true, true);
        Assert.Null(Check(0));
    }

    [Fact]
    public void Settings_from_an_older_version_load_and_a_bad_choice_costs_only_itself()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            void Write(string text) => File.WriteAllText(Path.Combine(folder, "settings.json"), text);
            Write("""{ "AlertBelow": 20, "CheckForUpdates": false, "ToldAboutTray": true, "Alerted": { "a|Weekly": null } }""");
            var old = Settings.Load(folder);
            Assert.Equal((20, false, true, Theme.System, true, ""), (old.AlertBelow, old.CheckForUpdates, old.ToldAboutTray, old.Theme, old.ShowPace, old.TrayShows));
            Assert.True(old.Alerted.ContainsKey("a|Weekly|below 20"));
            Write("""{ "AlertBelow": 5, "Theme": "Purple", "ShowUsed": "yes", "HideEmails": true, "TrayShows": null, "GroupChats": 7, "ShowConversations": 1 }""");
            var bad = Settings.Load(folder);
            Assert.Equal((5, Theme.System, false, true, ""), (bad.AlertBelow, bad.Theme, bad.ShowUsed, bad.HideEmails, bad.TrayShows));
            // It hid only emails before there were three choices, and nobody’s names go with an update.
            Assert.False(bad.HideNames);
            Assert.Equal((GroupBy.Date, true), (bad.GroupChats, bad.ShowConversations));
            new Settings { Theme = Theme.Dark, TrayShows = Settings.LowestLimit }.Save(folder);
            Assert.Equal((Theme.Dark, Settings.LowestLimit), (Settings.Load(folder).Theme, Settings.Load(folder).TrayShows));
            new Settings { GroupChats = GroupBy.App, ShowConversations = false }.Save(folder);
            Assert.Equal((GroupBy.App, false), (Settings.Load(folder).GroupChats, Settings.Load(folder).ShowConversations));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData(100, "0% used")]
    [InlineData(9.9, "91% used")]
    [InlineData(0.4, ">99% used")]
    [InlineData(0, "All used")]
    public void The_amount_used_is_never_rounded_down(double left, string expected) => Assert.Equal(expected, Wording.Used(left));

    [Theory]
    [InlineData(0.5, "Resets in under a minute")]
    [InlineData(45, "Resets in 45 min")]
    [InlineData(134, "Resets in 2 h 14 min")]
    [InlineData(4600, "Resets in 3 d 4 h")]
    [InlineData(0, "Resets now")]
    public void A_countdown_says_how_long_is_left(double minutes, string expected) => Assert.Equal(expected, Wording.ResetsIn(Now.AddMinutes(minutes), Now));

    [Fact]
    public async Task A_new_choice_shows_at_once()
    {
        var (model, _, _) = await Loaded();
        var row = Row(model, "work");
        Assert.Null(model.TrayLeft);
        model.TrayShows = Settings.LowestLimit;
        Assert.Equal(6, model.TrayLeft);
        model.TrayShows = row.Account.DataDir;
        Assert.Equal(6, model.TrayLeft);
        model.TrayShows = null;
        Assert.Equal(row.Account.DataDir, model.TrayShows);
        model.ShowUsed = true;
        Assert.Equal(("Low: 94% used", 94), (row.Limits[0].LeftText, row.Limits[0].Bar));
        row.SignIn = new(true, "someone@example.com");
        Assert.Equal("someone@example.com", row.Identity);
        model.Hiding = Hiding.Emails;
        Assert.DoesNotContain("example", row.Identity + row.Spoken);
        Assert.False(row.Matches("example"));
    }

    [Theory]
    [InlineData(31, -1, "Paid until 14 June")]
    [InlineData(245, -7, "Paid until 14 January 2031")]
    [InlineData(31, -8, "Paid until 14 June, as ChatGPT said on 6 May")]
    [InlineData(31, null, "Paid until 14 June, but this may be old")]
    [InlineData(-4, -20, "Paid until 10 May, as ChatGPT said on 24 April. It may have renewed since.")]
    [InlineData(-4, null, "Paid until 10 May, but this may be old. It may have renewed since.")]
    public void Paid_until_says_when_it_is_old(int until, int? seen, string expected) =>
        Assert.Equal(expected, Wording.Paid(new(Now.AddDays(until), seen is { } days ? Now.AddDays(days) : null), Now, British));

    [Fact]
    public void A_day_in_another_year_is_written_as_the_language_does()
    {
        Assert.Equal("January 14, 2031", Wording.Day(Now.AddDays(245), Now, CultureInfo.GetCultureInfo("en-US")));
        Assert.Equal("14. Januar 2031", Wording.Day(Now.AddDays(245), Now, CultureInfo.GetCultureInfo("de-DE")));
        Assert.Equal("", Wording.Paid(null, Now));
    }

    [Fact]
    public void A_date_that_makes_no_sense_or_is_not_in_the_calendar_does_no_harm()
    {
        // Its calendar ends in 2077.
        var saudi = CultureInfo.GetCultureInfo("ar-SA");
        var far = new DateTimeOffset(2099, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal("2099-01-01", Wording.Day(far, Now, saudi));
        Assert.Equal("", Wording.Paid(new(far, Now), Now, saudi));
        Assert.Contains("2099", Wording.Paid(new(Now.AddDays(-4), far), Now, saudi));
        Assert.StartsWith("Paid until ", Wording.Paid(new(Now.AddYears(1), Now), Now, saudi));
    }

    [Fact]
    public async Task A_free_plan_has_no_paid_date_even_when_checks_are_off_or_after_a_restart()
    {
        var (backend, clock) = (new FakeBackend { Email = "you@example.com", Paid = new(Now.AddDays(-4), Now.AddDays(-20)), Plan = "Free" }, new Clock());
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        var row = Row(model, "work");
        Assert.Equal(("Free plan", ""), (row.PlanText, row.PaidText));
        await model.DescribeAsync(row, "", "", paused: true, readFrom: null);
        await Until(() => row.UsageNote.Contains("are off"));
        model.ShowUsage();
        Assert.Equal(("", ""), (row.PlanText, row.PaidText));
        clock.Now += TimeSpan.FromMinutes(11);
        await model.RefreshAsync();
        await model.Saved;

        backend.PausedWork = true;
        model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        row = Row(model, "work");
        Assert.Equal((true, ""), (row.Account.Paused, row.PaidText));
        // Somebody else's plan may well be paid.
        backend.Email = "other@example.com";
        clock.Now += TimeSpan.FromMinutes(11);
        await model.RefreshAsync();
        Assert.StartsWith("Paid until ", row.PaidText);
    }

    [Fact]
    public async Task Paid_until_shows_on_the_row_and_keeps_up_with_the_clock()
    {
        var (backend, clock) = (new FakeBackend { Paid = new(Now.AddDays(2), Now) }, new Clock());
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        // Known from this PC, whatever the service says.
        backend.UsageProblem = new GraftException("late");
        await model.RefreshAsync();
        var row = Row(model, "work");
        Assert.StartsWith("Paid until ", row.PaidText);
        Assert.Contains(row.PaidText, row.Spoken);
        Assert.Equal("", Row(model, "new").PaidText); // signed out
        clock.Now += TimeSpan.FromDays(3);
        model.ShowUsage();
        Assert.EndsWith("It may have renewed since.", row.PaidText);
        (backend.UsageProblem, backend.Plan) = (null, "Free");
        await model.RefreshAsync();
        Assert.Equal("", row.PaidText);
        clock.Now += TimeSpan.FromMinutes(11);
        backend.Plan = "Plus";
        await model.RefreshAsync();
        Assert.StartsWith("Paid until ", row.PaidText);
        backend.Paid = null;
        await model.RefreshAsync();
        Assert.Equal("", row.PaidText);
    }

    [Fact]
    public async Task Search_finds_by_group_and_note_and_marks_the_first_row()
    {
        var (model, _, _) = await Loaded();
        var row = Row(model, "work");
        Assert.True(model.Groups[0].Rows[0].IsFirst);
        Assert.Null(await model.DescribeAsync(row, "Client", "blue folder", false, null));
        model.Search = "claude BLUE";
        Assert.Equal([row], model.Rows.Where(r => r.IsMatch));
        Assert.True(row.IsFirst);
        Assert.False(model.FindsNothing);
        model.Search = "nobody";
        Assert.True(model.FindsNothing && model.CanSearch && !model.Groups[0].ShowsGroup);
        model.Search = "";
        Assert.All(model.Rows, r => Assert.True(r.IsMatch));
        Assert.Equal(["Client"], model.TagNames);
    }

    [Fact]
    public async Task A_paused_account_is_not_read_and_comes_back_within_a_minute()
    {
        var (model, backend, clock) = await Loaded();
        var row = Row(model, "work");
        await model.DescribeAsync(row, "", "", paused: true, readFrom: null);
        await Until(() => row.UsageNote.Contains("off"));
        Assert.Empty(row.Limits);
        Assert.Null(row.LowestLeft);
        Assert.False(row.ShowsInPanel);
        var reads = backend.Reads.Count;
        await model.DescribeAsync(row, "", "", paused: false, readFrom: null);
        // Switching checks off and on is no way around one reading a minute.
        await Until(() => row.UsageNote.Contains("less than a minute ago"));
        Assert.Equal(reads, backend.Reads.Count);
        clock.Now += TimeSpan.FromMinutes(1);
        await model.RefreshDueAsync();
        Assert.Equal(2, row.Limits.Count);
        Assert.Equal(reads + 1, backend.Reads.Count);
    }

    [Fact]
    public async Task An_account_paused_while_it_is_read_ends_paused_even_when_that_fails()
    {
        var backend = new FakeBackend { Slow = new(), UsageProblem = new GraftException("late") };
        var model = new MainModel(backend);
        await model.LoadAsync();
        var refresh = model.RefreshAsync();
        var row = Row(model, "work");
        await Until(() => backend.Reads.Count == 1);
        await model.DescribeAsync(row, "", "", paused: true, readFrom: null);
        backend.Slow.SetResult();
        await refresh;
        Assert.Contains("checks are off", row.UsageNote);
        Assert.False(row.UsageFailed);
    }

    [Fact]
    public async Task A_new_note_alone_does_not_ask_the_service_again()
    {
        var (model, backend, _) = await Loaded();
        var reads = backend.Reads.Count;
        await model.DescribeAsync(Row(model, "work"), "Client", "note", paused: false, readFrom: null);
        await Task.Delay(100);
        Assert.Equal(reads, backend.Reads.Count);
    }

    [Fact]
    public async Task AnOverduePaymentIsShownUntilAReadingWorks()
    {
        var (model, backend, clock) = await Loaded();
        var row = Row(model, "work");
        clock.Now += TimeSpan.FromMinutes(2);
        backend.UsageProblem = new UnpaidException("The payment is overdue.");
        await model.RefreshOneAsync(row);
        Assert.Equal(("Payment overdue", true), (row.Badge, row.IsUrgent));
        Assert.Equal("Payment overdue", row.PanelBadge);
        Assert.Contains("The payment is overdue.", row.UsageNote);

        // Another failure says nothing about the payment.
        clock.Now += TimeSpan.FromMinutes(10);
        backend.UsageProblem = new GraftException("Claude couldn't be reached.");
        await model.RefreshOneAsync(row);
        Assert.NotEqual("Payment overdue", row.Badge);

        clock.Now += TimeSpan.FromMinutes(10);
        backend.UsageProblem = new UnpaidException("The payment is overdue.");
        await model.RefreshOneAsync(row);
        Assert.Equal("Payment overdue", row.Badge);
        clock.Now += TimeSpan.FromMinutes(10);
        backend.UsageProblem = null;
        await model.RefreshOneAsync(row);
        Assert.NotEqual("Payment overdue", row.Badge);
    }

    [Fact]
    public async Task Choosing_another_sign_in_forgets_the_figures_but_is_no_way_around_one_reading_a_minute()
    {
        var (model, backend, clock) = await Loaded();
        var row = Row(model, "work");
        var reads = backend.Reads.Count;
        Assert.Null(await model.DescribeAsync(row, "", "", paused: false, readFrom: "command"));
        await Until(() => row.UsageNote.Contains("less than a minute ago"));
        Assert.Empty(row.Limits);
        Assert.Equal(reads, backend.Reads.Count);
        // Nor would a restart bring back what may be another person's limits.
        await model.Saved;
        Assert.DoesNotContain(backend.Figures.Values, f => f.Limits.Count > 0);
        clock.Now += TimeSpan.FromMinutes(1);
        backend.Source = "command";
        await model.RefreshDueAsync();
        Assert.Equal((2, reads + 1), (row.Limits.Count, backend.Reads.Count));
        Assert.Contains("Read with Claude Code’s sign-in.", row.ReadWith);

        clock.Now += TimeSpan.FromMinutes(2);
        backend.UsageProblem = new BusyException("Busy.", TimeSpan.FromHours(1));
        await model.RefreshOneAsync(row);
        reads = backend.Reads.Count;
        await model.DescribeAsync(row, "", "", paused: false, readFrom: null);
        await Until(() => row.UsageNote.Contains("asked OmniGraft to wait until"));
        clock.Now += TimeSpan.FromMinutes(5);
        await model.RefreshOneAsync(row);
        Assert.Equal(reads, backend.Reads.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_answer_for_the_sign_in_chosen_before_is_not_shown(bool fails)
    {
        var (model, backend, clock) = await Loaded();
        var row = Row(model, "work");
        clock.Now += TimeSpan.FromMinutes(11);
        if (fails) backend.UsageProblem = new GraftException("The other sign-in failed.");
        (backend.Slow, backend.Source) = (new(), "app");
        backend.Reads.Clear();
        var one = model.RefreshOneAsync(row);
        await Until(() => backend.Reads.Count > 0);
        await model.DescribeAsync(row, "", "", paused: false, readFrom: "command");
        backend.Slow.SetResult();
        await one;
        Assert.Empty(row.Limits);
        Assert.False(row.UsageFailed);
        Assert.Contains("less than a minute ago", row.UsageNote);
        Assert.DoesNotContain("Updated", row.ReadNote);
        Assert.Single(backend.Reads);
    }

    [Theory]
    [InlineData("app", null, "")]
    [InlineData(null, null, "")]
    [InlineData("command", null, "Read with Claude Code’s sign-in.")]
    [InlineData("command", "command", "Read with Claude Code’s sign-in.")]
    [InlineData("app", "app", "Read with the Claude app’s sign-in.")]
    [InlineData("app", "browser", "")]
    public void The_sign_in_is_named_when_it_is_not_the_usual_one_or_was_chosen(string? source, string? chosen, string expected) =>
        Assert.Equal(expected, Wording.ReadWith(source, chosen));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Another_sign_ins_limits_do_not_say_that_a_used_up_one_is_back(bool chosen)
    {
        var (model, backend, clock) = await Loaded();
        var row = Row(model, "work");
        var told = new List<string>();
        model.Alert += (title, _) => told.Add(title);
        await Read("app", 0);
        Assert.Equal(["Claude limit used up"], told);
        told.Clear();
        if (chosen)
        {
            await model.DescribeAsync(row, "", "", paused: false, readFrom: "command");
            await Until(() => row.UsageNote.Contains("less than a minute ago"));
        }
        await Read("command", 60);
        Assert.Empty(told);
        // Its own limits are told as usual, though the other one's reset at the same time.
        await Read("command", 0);
        Assert.Equal(["Claude limit used up"], told);
        await Read("command", 60);
        Assert.Equal("Claude account can be used again", told[^1]);
        told.Clear();
        if (chosen) await model.DescribeAsync(row, "", "", paused: false, readFrom: null);
        await Read("app", 60);
        Assert.Equal(["Claude account can be used again"], told);

        async Task Read(string source, double left)
        {
            clock.Now += TimeSpan.FromMinutes(2);
            (backend.Source, backend.Left) = (source, left);
            await model.RefreshOneAsync(row);
            Assert.StartsWith("Updated", row.ReadNote);
        }
    }

    [Fact]
    public async Task A_choice_from_a_newer_version_is_automatic_so_saving_a_note_keeps_the_figures()
    {
        var (backend, clock) = (new FakeBackend { WorkReadFrom = "browser" }, new Clock());
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        var row = Row(model, "work");
        clock.Now += TimeSpan.FromMinutes(11);
        backend.Slow = new();
        backend.Reads.Clear();
        var one = model.RefreshOneAsync(row);
        await Until(() => backend.Reads.Count > 0);
        await model.DescribeAsync(row, "", "a note", paused: false, readFrom: null);
        Assert.Equal((2, "a note"), (row.Limits.Count, row.Note));
        // Nor is the answer on its way thrown away.
        backend.Slow.SetResult();
        await one;
        Assert.Equal(clock.Now, row.LastSuccess);
    }

    [Fact]
    public async Task The_sign_in_is_still_named_after_a_restart()
    {
        var (first, backend, clock) = await Loaded();
        backend.Source = "command";
        clock.Now += TimeSpan.FromMinutes(2);
        await first.RefreshAsync(asked: true);
        await first.Saved;
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        Assert.True(Row(model, "work").Restored);
        Assert.Contains("Read with Claude Code’s sign-in.", Row(model, "work").ReadWith);
    }

    [Fact]
    public async Task A_note_change_reaches_the_short_note_and_the_hint_follows_the_choice()
    {
        var (model, _, _) = await Loaded();
        var row = Row(model, "work");
        var told = new List<string?>();
        row.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        row.UsageNote = "x";
        Assert.Contains("", told);
        model.ShowUsed = true;
        Assert.Equal("work: 94% used", row.TrayText);
        model.TrayShows = @"X:\gone";
        Assert.Contains(model.TrayChoices, c => c.Key == @"X:\gone");
        Assert.Null(model.TrayLeft);
    }

    [Fact]
    public void A_used_up_limit_is_remembered_over_a_long_weekend()
    {
        var settings = new Settings();
        Assert.Equal(UsageAlert.UsedUp, LowUsage.Check(settings, "a", Low(Now.AddHours(1), 0), Now));
        Assert.Equal(UsageAlert.Low, LowUsage.Check(settings, "b", Low(Now.AddDays(3).AddHours(1), 4), Now.AddDays(3)));
        Assert.Equal(UsageAlert.Back, LowUsage.Check(settings, "a", Low(Now.AddDays(3).AddHours(2), 100), Now.AddDays(3)));
    }

    [Fact]
    public void Times_beyond_a_clock_change_are_shown_as_the_clock_will_show_them()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time");
        var friday = new DateTimeOffset(2030, 10, 25, 12, 0, 0, TimeSpan.FromHours(2));
        var tuesday = new DateTimeOffset(2030, 10, 29, 14, 0, 0, TimeSpan.Zero);
        Assert.Equal(15, Wording.Here(tuesday, friday, zone).Hour);
    }

    [Fact]
    public async Task The_icon_names_the_lowest_limits_within_the_space_Windows_gives()
    {
        var (model, _, _) = await Loaded();
        Assert.StartsWith("OmniGraft\nClaude work: 6% left", Tray.Hint(model.Lowest));
        var many = Enumerable.Range(0, 9).Select(i => new AccountRow(new Account { Provider = Provider.Antigravity, Name = new string('x', 30) + i, DataDir = "X:" + i }, true) { RawLimits = [Low(null)] });
        Assert.InRange(Tray.Hint(many).Length, 40, 127);
    }

    [Theory]
    [InlineData("7", 16)]
    [InlineData("100", 16)]
    [InlineData("100", 32)]
    public void The_percentage_fills_the_icon_without_leaving_it(string text, int size)
    {
        using var picture = TrayPicture.Paint(text, System.Drawing.Color.White, new(size, size));
        var inked = Enumerable.Range(0, size * size).Where(i => picture.GetPixel(i % size, i / size).A > 100).ToList();
        Assert.True(inked.Max(i => i / size) - inked.Min(i => i / size) >= size / 3);
        using var icon = TrayPicture.Draw(text, System.Drawing.Color.Black, new(size, size));
        Assert.Equal(size, icon.Width);
    }

    [Fact]
    public void Alerts_can_be_turned_off() =>
        Assert.False(LowUsage.Due(new Settings { AlertBelow = 0 }, "a", Low(Now.AddHours(1), 0), Now));

    [Fact]
    public void Settings_survive_a_restart_and_a_damaged_file()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            Assert.Equal(10, Settings.Load(folder).AlertBelow);
            new Settings { AlertBelow = 20, ToldAboutTray = true, Alerted = { ["a|Weekly|below 20"] = Now } }.Save(folder);
            var read = Settings.Load(folder);
            Assert.Equal((20, true, Now), (read.AlertBelow, read.ToldAboutTray, read.Alerted["a|Weekly|below 20"]));
            File.WriteAllText(Path.Combine(folder, "settings.json"), "{ oops");
            Assert.Equal(10, Settings.Load(folder).AlertBelow);
            File.WriteAllText(Path.Combine(folder, "settings.json"), """{ "AlertBelow": 73, "Alerted": null }""");
            Assert.Equal(10, Settings.Load(folder).AlertBelow);
            Assert.Empty(Settings.Load(folder).Alerted);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void The_changelog_in_the_app_starts_with_this_version()
    {
        var all = News.All();
        Assert.Equal(MainModel.VersionNumber, all[0].Version);
        Assert.Contains(all, v => v.Version == "0.1.2");
        Assert.All(all, v => Assert.NotEmpty(v.Lines));
        // Nothing is left of the marks, whatever the changelog uses.
        Assert.DoesNotContain(all.SelectMany(v => v.Lines).SelectMany(l => l.Texts), t => t.Text.Contains("**") || t.Text.Contains('`') || t.Text.Contains("]("));
    }

    [Fact]
    public void A_changelog_is_read_into_versions_and_changes()
    {
        var read = News.Parse("# Changelog\r\n\r\nAbout it.\r\n\r\n## 2.0.0\r\n\r\nFirst line.\r\n\r\n- **Bold** and `code`\r\n  goes on, see [Limits](README.md#limits).\r\n- Two\r\n\r\n## 1.0.0\r\n- Old");
        Assert.Equal(["2.0.0", "1.0.0"], read.Select(v => v.Version));
        Assert.Equal([(false, "First line."), (true, "Bold and code goes on, see Limits."), (true, "Two")],
            read[0].Lines.Select(l => (l.Bullet, string.Concat(l.Texts.Select(t => t.Text)))));
        Assert.Equal([("Bold", true, false), (" and ", false, false), ("code", false, true)], read[0].Lines[1].Texts.Take(3).Select(t => (t.Text, t.Bold, t.Code)));
    }

    [Fact]
    public async Task News_is_told_after_an_update_until_it_is_seen_but_not_after_installing()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            Assert.Equal(MainModel.VersionNumber, Settings.Load(folder).NewsSeen);
            File.WriteAllText(Path.Combine(folder, "settings.json"), """{ "NewsSeen": "0.3.0" }""");
            Assert.Equal("0.3.0", Settings.Load(folder).NewsSeen);
        }
        finally { Directory.Delete(folder, true); }

        var backend = new FakeBackend();
        backend.LoadSettings().NewsSeen = "0.3.0";
        var model = new MainModel(backend) { DownloadsUpdates = false };
        Assert.Equal((true, $"Updated to {MainModel.Version}.", null), (model.HasNews, model.UpdateStatus, model.NewsPage));
        model.SawNews();
        Assert.Equal((false, MainModel.Version, MainModel.VersionNumber), (model.HasNews, model.UpdateStatus, backend.LoadSettings().NewsSeen));
        backend.NewVersion = "9.0.0";
        await model.CheckForUpdateAsync();
        Assert.EndsWith("/releases/tag/v9.0.0", model.NewsPage);
    }

    [Fact]
    public void Options_are_read_strictly()
    {
        Assert.Equal((Provider.ChatGpt, "work"), Options.Parse(["--open", "codex", "work"]).Open);
        Assert.True(Options.Parse(["--background"]).Background);
        Assert.Equal(2, Options.Parse(["--demo", "--text-scale", "200"]).TextScale);
        Assert.Equal("limit", Options.Parse(["--demo", "--screenshot", "a.png", "--view", "limit"]).View);
        Assert.Equal("ask-codex", Options.Parse(["--demo", "--screenshot", "a.png", "--view", "ask-codex"]).View);
        foreach (var bad in new string[][] { ["--dmeo"], ["--open", "claude"], ["--open", "word", "a"], ["--theme", "dark"],
                     ["--screenshot", "a.png"], ["--demo", "--theme", "pink"], ["--demo", "--open", "claude", "a"], ["--demo", "--text-scale", "9"] })
            Assert.Throws<GraftException>(() => Options.Parse(bad));
    }

    [Fact]
    public void Only_a_console_program_counts_as_the_command()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var system = Environment.SystemDirectory;
            // The app itself, a window program, has the same file name.
            File.Copy(Path.Combine(system, "notepad.exe"), Path.Combine(folder, "OmniGraft.exe"));
            Assert.Null(CommandTool.Find(folder, folder + ";relative;;"));
            Directory.CreateDirectory(Path.Combine(folder, "cli"));
            var tool = Path.Combine(folder, "cli", "omnigraft.exe");
            File.Copy(Path.Combine(system, "where.exe"), tool);
            Assert.Equal(tool, CommandTool.Find(folder, ""));
            Assert.Equal(tool, CommandTool.Find(system, $"\"{Path.Combine(folder, "cli")}\""));
        }
        finally { Directory.Delete(folder, true); }
    }


    private const string AnId = "0b7f8a52-3c1d-4f7e-9a55-1c2d3e4f5a6b";

    private static readonly TerminalApp Cmd = new("", "", Path.Combine(Environment.SystemDirectory, "cmd.exe"));
    private static System.Diagnostics.ProcessStartInfo InCmd(string tool, Account account, string folder, IReadOnlyList<string> more, string? conversation = null, bool copy = false, Account? signer = null) =>
        Terminals.Line(Cmd, tool, CommandTool.Run(account, more, conversation, copy, signer), folder);

    /// Both commands go through the real terminals, with a tool that only says where it was started and with what.
    [Theory]
    [InlineData("plain")]
    [InlineData("it's & 100% (new) ^ !a! %PATH%")]
    [InlineData("‘curly’ ‚and‛ $HOME `n")]
    public void A_conversation_goes_on_in_its_folder_whatever_that_is_called(string name)
    {
        var root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
            // Windows would look here first if the terminal were only named.
            File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), Path.Combine(folder, "cmd.exe"));
            var tool = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "the tool's")).FullName, "omnigraft.cmd");
            File.WriteAllText(tool, "@echo %*\r\n@if exist cmd.exe if exist here.txt echo in the folder\r\n");
            File.WriteAllText(Path.Combine(folder, "here.txt"), "");
            var work = new Account { Provider = Provider.Claude, Name = "work", DataDir = root, HomeDir = root };
            string[] more = ["--resume", AnId];

            var start = InCmd(tool, work, folder, more);
            Assert.Equal((Path.Combine(Environment.SystemDirectory, "cmd.exe"), true, folder), (start.FileName, start.UseShellExecute, start.WorkingDirectory));
            Assert.DoesNotContain(name, start.Arguments);
            System.Diagnostics.ProcessStartInfo Shell(string exe) => new(exe)
                { ArgumentList = { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(CommandTool.ForPowerShell(tool, work, folder, more))) } };
            var windows = Shell(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"));
            var newer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe");
            foreach (var one in File.Exists(newer) ? new[] { start, windows, Shell(newer) } : [start, windows])
            {
                (one.UseShellExecute, one.RedirectStandardOutput, one.RedirectStandardInput, one.CreateNoWindow) = (false, true, true, true);
                using var process = System.Diagnostics.Process.Start(one)!;
                process.StandardInput.Close();
                var said = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                Assert.Equal(["run claude work -- --resume " + AnId, "in the folder"], said.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
            }
            // The folder was deleted after the command was copied, and nothing may start in another one.
            windows.ArgumentList[^1] = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(CommandTool.ForPowerShell(tool, work, Path.Combine(root, "gone"), more)));
            using var late = System.Diagnostics.Process.Start(windows)!;
            late.StandardInput.Close();
            Assert.Equal("", late.StandardOutput.ReadToEnd().Trim());
            late.WaitForExit();
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Only_plain_words_get_into_a_command()
    {
        var made = new Account { Provider = Provider.Claude, Name = "a&calc", DataDir = @"X:\a", HomeDir = @"X:\a" };
        Assert.Throws<GraftException>(() => InCmd(@"X:\omnigraft.exe", made, @"X:\", []));
        Assert.Throws<GraftException>(() => CommandTool.ForPowerShell(@"X:\omnigraft.exe", made with { Name = "a" }, @"X:\", ["--resume", "1; calc"]));
        Assert.Equal("/d /c \"\"X:\\omnigraft.exe\" run claude default || pause\"", InCmd(@"X:\omnigraft.exe", Account.Default(Provider.Claude), @"X:\", []).Arguments);
        Assert.EndsWith($"resume claude default {AnId} --as made || pause\"", InCmd(@"X:\omnigraft.exe", Account.Default(Provider.Claude), @"X:\", [], AnId, signer: new() { Provider = Provider.Claude, Name = "made" }).Arguments);
        Assert.Equal($"/d /c \"\"X:\\omnigraft.exe\" resume claude default {AnId} || pause\"", InCmd(@"X:\omnigraft.exe", Account.Default(Provider.Claude), @"X:\", [], AnId).Arguments);
        Assert.EndsWith($"' resume claude default {AnId}", CommandTool.ForPowerShell(@"X:\omnigraft.exe", Account.Default(Provider.Claude), @"X:\", [], AnId));
        Assert.Throws<GraftException>(() => InCmd(@"X:\omnigraft.exe", Account.Default(Provider.Claude), @"X:\", [], "1&calc"));
        Assert.Equal("/d /c \"\"X:\\omnigraft.exe\" login claude work || pause\"", Terminals.Line(Cmd, @"X:\omnigraft.exe", CommandTool.Login(made with { Name = "work" }), @"X:\").Arguments);
        Assert.Throws<GraftException>(() => CommandTool.Login(made));
        Assert.Contains($" resume claude default {AnId} --copy ", InCmd(@"X:\omnigraft.exe", Account.Default(Provider.Claude), @"X:\", [], AnId, copy: true).Arguments);
    }

    private static async Task<(MainModel Model, FakeBackend Backend, Clock Clock)> Loaded()
    {
        var (backend, clock) = (new FakeBackend(), new Clock());
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        return (model, backend, clock);
    }

    private static AccountRow Row(MainModel model, string name) => model.Rows.Single(r => r.Name == name);

    [Fact]
    public async Task Each_account_is_read_when_its_time_has_come()
    {
        var (model, backend, clock) = await Loaded();
        async Task<int> After(double minutes)
        {
            backend.Reads.Clear();
            clock.Now += TimeSpan.FromMinutes(minutes);
            await model.RefreshDueAsync();
            return backend.Reads.Count(n => n == "work");
        }
        Assert.Equal((0, 1), (await After(9), await After(1)));
        // An open account is read more often, unless that is turned off.
        backend.Open.Add("work");
        await model.PollAsync();
        Assert.Equal((0, 1), (await After(2), await After(1)));
        model.OpenOnesMoreOften = false;
        Assert.Equal(0, await After(5));
        model.RefreshEvery = 60;
        Assert.Equal((0, 1), (await After(50), await After(6)));
        model.RefreshEvery = Settings.OnlyByHand;
        Assert.Equal(0, await After(500));
        await model.WindowShownAsync();
        Assert.Empty(backend.Reads);
        model.RefreshEvery = Settings.WhenShown;
        Assert.Equal(0, await After(500));
        await model.WindowShownAsync();
        Assert.Contains("work", backend.Reads);
        // Opened again at once, there is nothing new to read.
        backend.Reads.Clear();
        clock.Now += TimeSpan.FromMinutes(2);
        await model.WindowShownAsync();
        Assert.Empty(backend.Reads);
    }

    [Fact]
    public async Task ARefusedAccountIsNotAskedAgainSoon()
    {
        var (model, backend, clock) = await Loaded();
        backend.Open.Add("work");
        await model.PollAsync();
        backend.UsageProblem = new UnpaidException("The payment is overdue.");
        clock.Now += TimeSpan.FromMinutes(10);
        await model.RefreshDueAsync();
        var gaps = new List<int>();
        for (var (minute, last) = (1, 0); minute <= 70; minute++)
        {
            backend.Reads.Clear();
            clock.Now += TimeSpan.FromMinutes(1);
            await model.RefreshDueAsync();
            await model.WindowShownAsync();
            if (backend.Reads.Contains("work")) { gaps.Add(minute - last); last = minute; }
        }
        Assert.Equal([30, 30], gaps);
        // The person can still ask, as after paying.
        backend.UsageProblem = null;
        await model.RefreshOneAsync(Row(model, "work"));
        Assert.False(Row(model, "work").UsageFailed);
    }

    [Fact]
    public async Task AWaitDoesNotHideThatThePaymentIsOverdue()
    {
        var (model, backend, clock) = await Loaded();
        var row = Row(model, "work");
        clock.Now += TimeSpan.FromMinutes(10);
        backend.UsageProblem = new UnpaidException("The payment is overdue.");
        await model.RefreshOneAsync(row);
        clock.Now += TimeSpan.FromMinutes(2);
        backend.UsageProblem = new BusyException("Busy.", TimeSpan.FromMinutes(20));
        await model.RefreshOneAsync(row);
        Assert.Equal("Payment overdue", row.Badge);
        Assert.Contains("The payment is overdue.", row.UsageNote);
        Assert.Contains("can ask again from", row.UsageNote);
        Assert.DoesNotContain("too many", row.UsageNote);
        // A second wait says it once.
        clock.Now += TimeSpan.FromMinutes(20);
        await model.RefreshOneAsync(row);
        Assert.Equal(2, row.UsageNote.Split("can ask again from").Length);
        clock.Now += TimeSpan.FromMinutes(20);
        backend.UsageProblem = null;
        await model.RefreshOneAsync(row);
        Assert.NotEqual("Payment overdue", row.Badge);
        // It has been paid, so a wait later on says nothing about the payment, and no longer holds the account back.
        clock.Now += TimeSpan.FromMinutes(10);
        backend.UsageProblem = new BusyException("Busy.", TimeSpan.FromMinutes(5));
        await model.RefreshOneAsync(row);
        Assert.NotEqual("Payment overdue", row.Badge);
        Assert.Contains("too many", row.UsageNote);
        backend.Reads.Clear();
        clock.Now += TimeSpan.FromMinutes(10);
        await model.RefreshDueAsync();
        Assert.Contains("work", backend.Reads);
    }

    [Fact]
    public async Task A_reading_that_fails_is_tried_again_sooner_and_less_often_each_time()
    {
        var (model, backend, clock) = await Loaded();
        backend.UsageProblem = new GraftException("No connection.");
        var gaps = new List<int>();
        clock.Now += TimeSpan.FromMinutes(10);
        await model.RefreshDueAsync();
        for (var (minute, last) = (1, 0); minute <= 40; minute++)
        {
            backend.Reads.Clear();
            clock.Now += TimeSpan.FromMinutes(1);
            await model.RefreshDueAsync();
            if (backend.Reads.Contains("work")) { gaps.Add(minute - last); last = minute; }
        }
        Assert.Equal([2, 4, 8, 10, 10], gaps);
    }

    [Fact]
    public async Task A_service_that_asks_for_time_is_left_alone_even_when_the_person_asks()
    {
        var (model, backend, clock) = await Loaded();
        var work = Row(model, "work");
        clock.Now += TimeSpan.FromMinutes(10);
        backend.UsageProblem = new BusyException("Busy.", TimeSpan.FromMinutes(30));
        await model.RefreshOneAsync(work);
        Assert.Equal(("", true, clock.Now.AddMinutes(30)), (work.ReadNote, work.UsageFailed, work.WaitUntil));
        Assert.Contains("asked to wait", work.UsageNote);
        backend.UsageProblem = null;
        backend.Reads.Clear();
        clock.Now += TimeSpan.FromMinutes(20);
        await model.RefreshOneAsync(work);
        Assert.Empty(backend.Reads);
        Assert.Contains("asked OmniGraft to wait until", work.ReadNote);
        // Nor does closing OmniGraft get around it.
        await model.Saved;
        var next = new MainModel(backend, () => clock.Now);
        await next.LoadAsync();
        await next.RefreshOneAsync(Row(next, "work"));
        Assert.DoesNotContain("work", backend.Reads);
        clock.Now += TimeSpan.FromMinutes(10);
        await model.RefreshOneAsync(work);
        Assert.Equal((false, null, 0), (work.UsageFailed, work.WaitUntil, work.Failures));
    }

    [Fact]
    public async Task An_account_the_command_has_just_read_keeps_its_figures_and_has_not_failed()
    {
        var (model, backend, clock) = await Loaded();
        var work = Row(model, "work");
        var (limits, read, note) = (work.RawLimits, work.LastSuccess, work.UsageNote);
        clock.Now += TimeSpan.FromMinutes(11);
        backend.UsageProblem = new TooSoonException("Too soon.", clock.Now.AddSeconds(40));
        await model.RefreshOneAsync(work);
        Assert.Contains("less than a minute ago", work.ReadNote);
        Same();
        await model.RefreshAsync(asked: true);
        Assert.Contains("less than a minute ago", model.RefreshState);
        Same();
        // Still due, so the next look reads it.
        backend.UsageProblem = null;
        backend.Reads.Clear();
        clock.Now += TimeSpan.FromMinutes(1);
        await model.RefreshDueAsync();
        Assert.Contains("work", backend.Reads);
        Assert.Equal(clock.Now, work.LastSuccess);

        void Same() => Assert.Equal((false, 0, null, limits, read, note), (work.UsageFailed, work.Failures, work.WaitUntil, work.RawLimits, work.LastSuccess, work.UsageNote));
    }

    [Fact]
    public async Task An_account_left_alone_because_Antigravity_is_at_work_keeps_its_figures_and_has_not_failed()
    {
        var (model, backend, clock) = await Loaded();
        var work = Row(model, "work");
        var (count, read) = (work.RawLimits.Count, work.LastSuccess);
        backend.UsageProblem = new AtWorkException("It is at work.");
        for (var i = 0; i < 3; i++)
        {
            clock.Now += TimeSpan.FromMinutes(11);
            await model.RefreshOneAsync(work);
            Assert.Equal((false, 0, null, count, read), (work.UsageFailed, work.Failures, work.WaitUntil, work.RawLimits.Count, work.LastSuccess));
            Assert.StartsWith("Shown as of ", work.UsageNote);
            Assert.EndsWith("It is at work.", work.UsageNote);
            Assert.Contains("isn’t interrupted", work.ReadNote);
            // After a while the figures say little about now, and nothing is worked out from them.
            Assert.Equal((i == 0, ""), (work.IsCurrent, work.Age));
        }
        await model.RefreshAsync(asked: true);
        Assert.Contains("isn’t interrupted", model.RefreshState);
        // Read as soon as the work is done, not after the usual time.
        backend.UsageProblem = null;
        clock.Now += TimeSpan.FromMinutes(1);
        await model.RefreshDueAsync();
        Assert.Equal((clock.Now, "", false, true), (work.LastSuccess, work.UsageNote, work.AtWork, work.IsCurrent));
    }

    [Fact]
    public async Task That_Antigravity_is_at_work_is_still_said_later_when_a_reading_had_failed()
    {
        var (model, backend, clock) = await Loaded();
        foreach (var problem in new GraftException[] { new("It is down."), new AtWorkException("It is at work.") })
        {
            backend.UsageProblem = problem;
            clock.Now += TimeSpan.FromMinutes(2);
            await model.RefreshOneAsync(Row(model, "work"));
        }
        model.ShowUsage();
        Assert.EndsWith("It is at work.", Row(model, "work").UsageNote);
    }

    [Fact]
    public async Task A_first_check_that_waits_for_Antigravity_is_still_made()
    {
        var (backend, clock) = (new FakeBackend { Antigravity = true }, new Clock());
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        var row = Row(model, "agy");
        Assert.DoesNotContain("agy", backend.Reads);
        backend.UsageProblem = new AtWorkException("It is at work.");
        await model.RefreshOneAsync(row);
        clock.Now += TimeSpan.FromMinutes(1);
        await model.RefreshDueAsync();
        Assert.Equal((2, "It is at work."), (backend.Reads.Count(r => r == "agy"), row.UsageNote));
        backend.UsageProblem = null;
        clock.Now += TimeSpan.FromMinutes(1);
        await model.RefreshDueAsync();
        Assert.Equal((clock.Now, ""), (row.LastSuccess, row.UsageNote));
    }

    [Fact]
    public async Task An_account_that_failed_before_Antigravity_was_at_work_still_needs_attention()
    {
        var (model, backend, clock) = await Loaded();
        var work = Row(model, "work");
        clock.Now += TimeSpan.FromMinutes(11);
        backend.UsageProblem = new GraftException("Broken.");
        await model.RefreshOneAsync(work);
        clock.Now += TimeSpan.FromMinutes(11);
        backend.UsageProblem = new AtWorkException("It is at work.");
        await model.RefreshOneAsync(work);
        Assert.Equal((true, 1, true), (work.UsageFailed, work.Failures, work.AtWork));
    }

    [Fact]
    public async Task A_first_reading_that_comes_too_soon_says_so_and_is_made_a_minute_later()
    {
        var clock = new Clock();
        var backend = new FakeBackend { UsageProblem = new TooSoonException("Too soon.", clock.Now.AddSeconds(40)) };
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync(asked: true);
        var work = Row(model, "work");
        Assert.Contains("less than a minute ago", model.RefreshState);
        Assert.Contains("less than a minute ago", work.UsageNote);
        Assert.False(work.UsageFailed);
        backend.UsageProblem = null;
        clock.Now += TimeSpan.FromMinutes(1);
        await model.RefreshDueAsync();
        Assert.Equal((2, ""), (work.Limits.Count, work.UsageNote));
    }

    [Fact]
    public async Task A_wait_the_command_was_asked_for_holds_in_the_app_too()
    {
        var (model, backend, clock) = await Loaded();
        var work = Row(model, "work");
        clock.Now += TimeSpan.FromMinutes(11);
        backend.UsageProblem = new TooSoonException("Too soon.", clock.Now.AddMinutes(30), serviceAsked: true);
        await model.RefreshOneAsync(work);
        Assert.Contains("asked OmniGraft to wait until", work.ReadNote);
        Assert.Equal((false, 0, 2), (work.UsageFailed, work.Failures, work.Limits.Count));
        backend.UsageProblem = null;
        backend.Reads.Clear();
        clock.Now += TimeSpan.FromMinutes(20);
        await model.RefreshOneAsync(work);
        Assert.Empty(backend.Reads);
    }

    [Fact]
    public async Task Only_a_wait_the_service_asked_for_is_said_to_be_one()
    {
        var (model, backend, clock) = await Loaded();
        var work = Row(model, "work");
        clock.Now += TimeSpan.FromMinutes(11);
        // The clocks of the two readings need not agree.
        backend.UsageProblem = new TooSoonException("Too soon.", clock.Now.AddMinutes(3));
        await model.RefreshOneAsync(work);
        Assert.Null(work.WaitUntil);
        Assert.Contains("less than a minute ago", work.ReadNote);
        backend.UsageProblem = new TooSoonException("Too soon.", clock.Now.AddSeconds(50), serviceAsked: true);
        await model.RefreshOneAsync(work);
        Assert.Equal(clock.Now.AddSeconds(50), work.WaitUntil);
        Assert.Contains("asked OmniGraft to wait until", work.ReadNote);
    }

    [Fact]
    public async Task Refreshing_one_account_reads_only_that_one_and_answers_there()
    {
        var (model, backend, clock) = await Loaded();
        var work = Row(model, "work");
        backend.Reads.Clear();
        await model.RefreshOneAsync(work);
        Assert.Contains("less than a minute ago", work.ReadNote);
        clock.Now += TimeSpan.FromMinutes(2);
        backend.Slow = new();
        var reading = model.RefreshOneAsync(work);
        Assert.Equal("Refreshing…", work.ReadNote);
        backend.Slow.SetResult();
        await reading;
        Assert.StartsWith("Updated ", work.ReadNote);
        Assert.Equal(["work"], backend.Reads);
        Assert.Equal("", model.Message);
        clock.Now += TimeSpan.FromMinutes(1);
        model.ShowUsage();
        Assert.Equal("", work.ReadNote);
    }

    [Fact]
    public async Task The_last_figures_show_at_once_with_their_age_and_raise_no_alarm()
    {
        var (first, backend, clock) = await Loaded();
        await first.Saved;
        Assert.DoesNotContain("default", backend.Figures.Values.Select(f => f.Who));
        clock.Now += TimeSpan.FromHours(1);
        var alerts = 0;
        async Task<(MainModel Model, AccountRow Work)> Again()
        {
            var model = new MainModel(backend, () => clock.Now);
            model.Alert += (_, _) => alerts++;
            await model.LoadAsync();
            return (model, Row(model, "work"));
        }
        var (model, work) = await Again();
        Assert.Equal((2, true, ""), (work.Limits.Count, work.Restored, work.Outlook));
        Assert.StartsWith("As of ", work.ReadNote);
        Assert.Empty(model.Lowest);
        backend.Reads.Clear();
        await model.RefreshDueAsync();
        Assert.Contains("work", backend.Reads);
        Assert.Equal((false, ""), (work.Restored, work.ReadNote));
        Assert.NotEmpty(model.Lowest);
        // A late save would replace the figures changed below.
        await model.Saved;

        // A limit that has reset since is left out, and so is what belonged to an account that is gone.
        clock.Now += TimeSpan.FromHours(4);
        (_, work) = await Again();
        Assert.Equal("Weekly", Assert.Single(work.Limits).Name);
        backend.Figures = backend.Figures.ToDictionary(f => f.Key, f => f.Value with { Created = clock.Now });
        (_, work) = await Again();
        Assert.Empty(work.Limits);
        Assert.Equal(0, alerts);
    }

    [Fact]
    public async Task Figures_of_somebody_who_signed_out_are_not_shown_to_the_next_person()
    {
        var (model, backend, clock) = await Loaded();
        model.RefreshEvery = Settings.OnlyByHand;
        await model.Saved;
        Assert.All(backend.Figures.Values, f => Assert.Null(f.Who));
        backend.Email = "one@example.com";
        clock.Now += TimeSpan.FromMinutes(2);
        await model.RefreshAsync(asked: true);
        await model.Saved;
        Assert.DoesNotContain("one", string.Concat(backend.Figures.Values.Select(f => f.Who)), StringComparison.OrdinalIgnoreCase);
        async Task<AccountRow> Again()
        {
            var next = new MainModel(backend, () => clock.Now);
            await next.LoadAsync();
            await next.RefreshDueAsync();
            return Row(next, "work");
        }
        Assert.Equal(2, (await Again()).Limits.Count);
        backend.Email = "two@example.com";
        var row = await Again();
        Assert.Equal((0, "Choose Refresh to see this account’s usage."), (row.Limits.Count, row.UsageNote));
    }

    [Fact]
    public async Task A_new_person_never_sees_or_inherits_the_figures_of_the_one_before()
    {
        var (model, backend, clock) = await Loaded();
        backend.Email = "one@example.com";
        clock.Now += TimeSpan.FromMinutes(2);
        await model.RefreshAsync(asked: true);
        var work = Row(model, "work");
        var one = work.Who;
        // Somebody else signs in while OmniGraft runs, and the reading fails.
        backend.Email = "two@example.com";
        backend.UsageProblem = new GraftException("No answer.");
        clock.Now += TimeSpan.FromMinutes(2);
        await model.RefreshAsync(asked: true);
        await model.Saved;
        Assert.Equal((0, null), (work.Limits.Count, work.Who));
        Assert.DoesNotContain(backend.Figures.Values, f => f.Limits.Count > 0 && f.Who != one);
    }

    [Fact]
    public async Task Another_organisation_never_shows_the_limits_of_the_one_before()
    {
        var (model, backend, clock) = await Loaded();
        (backend.Source, backend.Organisation) = ("app", "A1");
        clock.Now += TimeSpan.FromMinutes(2);
        await model.RefreshAsync(asked: true);
        var work = Row(model, "work");
        Assert.Equal((2, "A1"), (work.Limits.Count, work.Who));
        await model.Saved;
        // The first reading after the change fails.
        backend.Organisation = "B2";
        backend.UsageProblem = new BusyException("Busy.", TimeSpan.FromMinutes(5));
        clock.Now += TimeSpan.FromMinutes(2);
        var next = new MainModel(backend, () => clock.Now);
        await next.LoadAsync();
        await next.RefreshDueAsync();
        await model.RefreshAsync(asked: true);
        foreach (var row in new[] { work, Row(next, "work") })
        {
            Assert.Equal((0, "", null), (row.Limits.Count, row.PlanText, row.LastSuccess));
            Assert.DoesNotContain("Shown as of", row.UsageNote);
        }
    }

    [Fact]
    public async Task Figures_read_with_Claude_Codes_sign_in_stay_when_the_app_has_an_organisation()
    {
        var (model, backend, clock) = await Loaded();
        (backend.Source, backend.Organisation) = ("command", "A1");
        clock.Now += TimeSpan.FromMinutes(2);
        await model.RefreshAsync(asked: true);
        backend.UsageProblem = new GraftException("No answer.");
        clock.Now += TimeSpan.FromMinutes(2);
        await model.RefreshAsync(asked: true);
        Assert.Equal((2, null), (Row(model, "work").Limits.Count, Row(model, "work").Who));
    }

    [Fact]
    public async Task Alerts_are_kept_apart_for_each_organisation()
    {
        var (model, backend, clock) = await Loaded();
        model.Settings.AlertWhenUsedUp = model.Settings.AlertWhenBack = true;
        List<string> alerts = [];
        model.Alert += (title, _) => alerts.Add(title);
        backend.Source = "app";
        async Task<string> Read(string organisation, double left)
        {
            alerts.Clear();
            (backend.Organisation, backend.Left) = (organisation, left);
            clock.Now += TimeSpan.FromMinutes(2);
            await model.RefreshAsync(asked: true);
            return string.Join(", ", alerts);
        }
        Assert.Equal("Claude limit used up", await Read("A1", 0));
        // The first one is still used up.
        Assert.Equal("", await Read("B2", 80));
        Assert.Equal("Claude limit used up", await Read("B2", 0));
        Assert.Equal("", await Read("A1", 0));
        Assert.Equal("Claude account can be used again", await Read("A1", 100));
    }

    [Fact]
    public async Task Starting_again_does_not_ask_more_than_once_a_minute_even_after_a_failure()
    {
        var (model, backend, clock) = await Loaded();
        clock.Now += TimeSpan.FromMinutes(2);
        backend.UsageProblem = new GraftException("No answer.");
        await model.RefreshAsync(asked: true);
        await model.Saved;
        backend.Reads.Clear();
        async Task Again()
        {
            var next = new MainModel(backend, () => clock.Now);
            await next.LoadAsync();
            await next.RefreshAsync(asked: true);
        }
        clock.Now += TimeSpan.FromSeconds(30);
        await Again();
        Assert.Empty(backend.Reads);
        clock.Now += TimeSpan.FromSeconds(31);
        await Again();
        Assert.Contains("work", backend.Reads);
    }

    [Fact]
    public async Task Refresh_pressed_during_a_partial_check_still_reads_every_account()
    {
        var (model, backend, clock) = await Loaded();
        backend.EveryoneSignedIn = true;
        clock.Now += TimeSpan.FromMinutes(1);
        await model.RefreshAsync();
        backend.Open.Add("work");
        await model.PollAsync();
        // Only the open account is due after three minutes.
        clock.Now += TimeSpan.FromMinutes(3);
        backend.Reads.Clear();
        backend.Slow = new();
        var partial = model.RefreshDueAsync();
        while (backend.Reads.Count == 0) await Task.Delay(5);
        Assert.Equal(["work"], backend.Reads);
        var asked = model.RefreshAsync(asked: true);
        backend.Slow.SetResult();
        await Task.WhenAll(partial, asked);
        Assert.Contains("default", backend.Reads);
        Assert.Single(backend.Reads, "work");
        Assert.StartsWith("Updated ", model.RefreshState);
    }

    [Fact]
    public async Task A_refresh_asked_for_while_the_list_cannot_be_read_is_not_kept_for_later()
    {
        var (model, backend, clock) = await Loaded();
        clock.Now += TimeSpan.FromMinutes(11);
        backend.ListProblem = new GraftException("Damaged.");
        var first = model.RefreshDueAsync();
        await Task.WhenAll(first, model.RefreshAsync(asked: true));
        backend.ListProblem = null;
        await model.LoadAsync();
        backend.Reads.Clear();
        await model.RefreshDueAsync();
        Assert.Single(backend.Reads, "work");
        Assert.DoesNotContain("less than a minute ago", model.RefreshState);
    }

    [Fact]
    public async Task Saved_times_are_used_only_once_so_nothing_is_read_twice_in_a_minute()
    {
        var (first, backend, clock) = await Loaded();
        await first.Saved;
        // Long after, every saved limit has reset, and the first reading fails.
        clock.Now += TimeSpan.FromDays(9);
        backend.UsageProblem = new GraftException("Offline.");
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        backend.Reads.Clear();
        for (var i = 0; i < 5; i++)
        {
            await model.RefreshAsync(asked: true);
            clock.Now += TimeSpan.FromSeconds(10);
        }
        Assert.Single(backend.Reads, "work");
    }

    [Fact]
    public async Task The_saved_figures_of_the_one_before_do_not_come_back()
    {
        var (first, backend, clock) = await Loaded();
        backend.Email = "one@example.com";
        clock.Now += TimeSpan.FromMinutes(2);
        await first.RefreshAsync(asked: true);
        await first.Saved;
        clock.Now += TimeSpan.FromMinutes(2);
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync(asked: true);
        backend.Email = "two@example.com";
        backend.Reads.Clear();
        clock.Now += TimeSpan.FromSeconds(30);
        await model.RefreshAsync(asked: true);
        await model.LoadAsync();
        Assert.Empty(Row(model, "work").Limits);
        await model.RefreshAsync(asked: true);
        Assert.Empty(backend.Reads);
    }

    [Fact]
    public async Task Turning_checks_off_and_starting_again_does_not_end_a_wait()
    {
        var (first, backend, clock) = await Loaded();
        backend.UsageProblem = new BusyException("Busy.", TimeSpan.FromHours(1));
        clock.Now += TimeSpan.FromMinutes(2);
        await first.RefreshAsync(asked: true);
        await first.Saved;
        backend.PausedWork = true;
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        await model.Saved;
        backend.Reads.Clear();
        var work = Row(model, "work");
        Assert.True(work.Account.Paused);
        await model.DescribeAsync(work, "", "", paused: false, readFrom: null);
        await Until(() => work.UsageNote.Contains("asked OmniGraft to wait until"));
        Assert.DoesNotContain("work", backend.Reads);
        Assert.Contains(backend.Figures.Values, f => f.WaitUntil is not null);
    }

    [Fact]
    public async Task Refresh_pressed_during_a_check_that_reads_nothing_still_gets_an_answer()
    {
        var (model, backend, clock) = await Loaded();
        clock.Now += TimeSpan.FromMinutes(11);
        backend.UsageProblem = new GraftException("Offline.");
        backend.Slow = new();
        backend.Reads.Clear();
        var timed = model.RefreshDueAsync();
        await Until(() => backend.Reads.Count > 0);
        var asked = model.RefreshAsync(asked: true);
        backend.Slow.SetResult();
        await Task.WhenAll(timed, asked);
        Assert.Contains("less than a minute ago", model.RefreshState);
    }

    [Fact]
    public async Task Refreshing_one_account_waits_for_the_check_under_way()
    {
        var (model, backend, clock) = await Loaded();
        var work = Row(model, "work");
        clock.Now += TimeSpan.FromMinutes(11);
        backend.Slow = new();
        backend.Reads.Clear();
        var timed = model.RefreshDueAsync();
        await Until(() => backend.Reads.Count > 0);
        var one = model.RefreshOneAsync(work);
        Assert.Equal("Refreshing…", work.ReadNote);
        backend.Slow.SetResult();
        await Task.WhenAll(timed, one);
        Assert.StartsWith("Updated ", work.ReadNote);
        Assert.Single(backend.Reads, "work");
    }

    [Fact]
    public async Task The_answer_to_a_refresh_is_already_there_when_it_is_announced()
    {
        var (model, _, _) = await Loaded();
        var said = "";
        model.RefreshAnswered += () => said = model.RefreshState;
        await model.RefreshAsync(asked: true);
        Assert.Contains("less than a minute ago", said);
    }

    [Fact]
    public async Task A_refusal_after_other_failures_is_said_and_kept_at_once()
    {
        var (model, backend, clock) = await Loaded();
        var work = Row(model, "work");
        backend.UsageProblem = new GraftException("Offline.");
        for (var i = 0; i < 5; i++)
        {
            clock.Now += TimeSpan.FromMinutes(2);
            await model.RefreshOneAsync(work);
        }
        backend.UsageProblem = new BusyException("Busy.", TimeSpan.FromMinutes(5));
        clock.Now += TimeSpan.FromMinutes(2);
        await model.RefreshOneAsync(work);
        Assert.Equal(clock.Now.AddMinutes(5), work.WaitUntil);
        // Checks off and on again: the row must say what it waits for now.
        await model.DescribeAsync(work, "", "", paused: true, readFrom: null);
        await Until(() => work.UsageNote.Contains("are off"));
        await model.DescribeAsync(work, "", "", paused: false, readFrom: null);
        await Until(() => work.UsageNote.Contains("asked OmniGraft to wait until"));
    }

    [Fact]
    public async Task Signing_in_ends_the_advice_to_sign_in_when_checks_are_by_hand()
    {
        var backend = new FakeBackend { SignedOut = true };
        var clock = Now;
        var model = new MainModel(backend, () => clock) { RefreshEvery = Settings.OnlyByHand };
        await model.LoadAsync();
        await model.RefreshDueAsync();
        var work = Row(model, "work");
        Assert.Contains("sign in", work.UsageNote);
        backend.SignedOut = false;
        clock += TimeSpan.FromMinutes(10);
        await model.RefreshDueAsync();
        Assert.Equal("Choose Refresh to see this account’s usage.", work.UsageNote);
        Assert.Empty(backend.Reads);
    }

    [Fact]
    public async Task An_old_answer_beside_Refresh_goes_when_a_refresh_works()
    {
        var (model, _, clock) = await Loaded();
        await model.RefreshAsync(asked: true);
        Assert.Contains("less than a minute ago", model.RefreshState);
        clock.Now += TimeSpan.FromMinutes(1);
        await model.RefreshAsync(asked: true);
        Assert.StartsWith("Updated ", model.RefreshState);
    }

    [Fact]
    public async Task An_expired_5_hour_limit_is_not_called_missing()
    {
        var (model, _, clock) = await Loaded();
        model.RefreshEvery = Settings.OnlyByHand;
        clock.Now += TimeSpan.FromHours(4);
        model.ShowUsage();
        var work = Row(model, "work");
        Assert.Equal("Weekly", Assert.Single(work.Limits).Name);
        Assert.DoesNotContain("no 5-hour limit", work.Outlook);
    }

    [Fact]
    public async Task Old_figures_say_so_and_go_once_the_limit_has_reset()
    {
        var (model, _, clock) = await Loaded();
        model.RefreshEvery = Settings.OnlyByHand;
        var work = Row(model, "work");
        clock.Now += TimeSpan.FromMinutes(20);
        model.ShowUsage();
        Assert.StartsWith("As of ", work.ReadNote);
        clock.Now += TimeSpan.FromHours(3);
        model.ShowUsage();
        Assert.Equal("Weekly", Assert.Single(work.Limits).Name);
        clock.Now += TimeSpan.FromDays(3);
        model.ShowUsage();
        Assert.Equal((0, ""), (work.Limits.Count, work.ReadNote));
        Assert.Contains("have reset since", work.UsageNote);
    }

    [Fact]
    public async Task The_log_takes_in_as_much_as_was_chosen()
    {
        var (model, backend, clock) = await Loaded();
        async Task<List<LogEvent>> Read(Exception? problem)
        {
            backend.Logged.Clear();
            backend.UsageProblem = problem;
            clock.Now += TimeSpan.FromMinutes(2);
            await model.RefreshOneAsync(Row(model, "work"));
            return backend.Logged.Select(l => l.What).ToList();
        }
        Assert.Equal(LogDetail.Problems, model.LogDetail);
        Assert.Empty(await Read(null));
        Assert.Equal([LogEvent.UsageFailed], await Read(new GraftException("No connection to work.")));
        Assert.DoesNotContain("work", backend.Logged[0].Text);
        // The same again tells nothing new. Another reason does, and so does the first one after it.
        Assert.Empty(await Read(new GraftException("No connection.")));
        // Its line can be gone: the log was deleted, or couldn't be written.
        backend.LogRound++;
        Assert.Equal([LogEvent.UsageFailed], await Read(new GraftException("No connection.")));
        Assert.Empty(await Read(new GraftException("No connection.")));
        Assert.Equal([LogEvent.UsageFailed], await Read(new System.Net.Http.HttpRequestException("x", null, System.Net.HttpStatusCode.InternalServerError)));
        Assert.Equal([LogEvent.UsageFailed], await Read(new System.Net.Http.HttpRequestException("x", null, System.Net.HttpStatusCode.BadGateway)));
        Assert.Empty(await Read(new System.Net.Http.HttpRequestException("y", null, System.Net.HttpStatusCode.BadGateway)));
        Assert.Equal([LogEvent.UsageFailed], await Read(new GraftException("No connection.")));
        model.LogDetail = LogDetail.Everything;
        Assert.Equal([LogEvent.UsageFailed], await Read(new GraftException("No connection.")));
        Assert.Equal([LogEvent.UsageRead], await Read(null));
        model.LogDetail = LogDetail.Actions;
        Assert.Empty(await Read(null));
        await model.QuitAsync(Row(model, "work"));
        Assert.Equal([LogEvent.Closed], backend.Logged.Select(l => l.What));
        model.LogDetail = LogDetail.Off;
        Assert.Empty(await Read(new GraftException("No connection.")));
    }

    [Fact]
    public async Task Usage_is_read_at_most_once_a_minute_and_never_when_signed_out()
    {
        var (model, backend, clock) = await Loaded();
        Assert.Equal(["work"], backend.Reads);
        Assert.Contains("sign in", Row(model, "new").UsageNote);
        clock.Now += TimeSpan.FromSeconds(59);
        await model.RefreshAsync(asked: true);
        Assert.Single(backend.Reads);
        Assert.Contains("Checked less than a minute", model.RefreshState);
        Assert.Equal("", model.Message);
        clock.Now += TimeSpan.FromSeconds(1);
        await model.RefreshAsync();
        Assert.Equal(2, backend.Reads.Count);
    }

    [Fact]
    public async Task Refresh_and_the_open_check_never_read_the_same_account_together()
    {
        var backend = new FakeBackend { SignedOut = true };
        var model = new MainModel(backend);
        backend.Open.Add("work");
        await model.LoadAsync();
        await model.RefreshAsync();
        await model.PollAsync();
        Assert.Empty(backend.Reads);
        backend.SignedOut = false;
        await Task.WhenAll(model.PollAsync(), model.RefreshAsync(), model.PollAsync());
        await Until(() => Row(model, "work").Limits.Count > 0);
        Assert.Single(backend.Reads);
    }

    private static async Task Until(Func<bool> done)
    {
        for (var waited = System.Diagnostics.Stopwatch.StartNew(); !done(); await Task.Delay(10))
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Saved_logins_come_along_only_when_asked_for(bool ask, bool fails)
    {
        var backend = new FakeBackend
        {
            Offer = new(Provider.Claude, "Side", "Codex Account Switcher", null, "s", new(Provider.ChatGpt, "Side", "s")),
            LoginProblem = fails ? new GraftException("Quit the Switcher.") : null,
        };
        var model = new MainModel(backend);
        await model.LoadAsync();
        Assert.Equal(["Side"], model.SavedLogins);
        await model.ImportAsync(ask);
        Assert.Equal(ask && !fails ? 1 : 0, backend.Brought.Count);
        Assert.Equal(!ask || fails, model.Message.Contains("sign in once"));
        Assert.Equal(fails, model.MessageIsError);
        Assert.Equal(fails, model.Message.Contains("Quit the Switcher."));
    }

    [Fact]
    public async Task An_update_is_offered_once_and_installed_only_when_asked()
    {
        var backend = new FakeBackend { NewVersion = "9.0.0" };
        var model = new MainModel(backend) { DownloadsUpdates = false };
        int alerts = 0, ready = 0;
        model.Alert += (_, _) => alerts++;
        model.ReadyToUpdate += () => ready++;
        await model.CheckForUpdateAsync();
        await model.CheckForUpdateAsync();
        Assert.Equal(1, alerts);
        Assert.Contains("9.0.0", model.UpdateOffer);
        Assert.False(backend.Installing);
        backend.UpdateProblem = new GraftException("No connection.");
        await model.UpdateAsync();
        Assert.Equal((0, false, true, "No connection."), (ready, backend.Installing, model.CanUpdate, model.UpdateStatus));
        Assert.Equal((true, true, ""), (model.UpdateFailed, model.OffersUpdate, model.Message));
        backend.UpdateProblem = null;
        await model.UpdateAsync();
        Assert.Equal((1, true), (ready, backend.Installing));
    }

    [Fact]
    public async Task An_update_downloads_by_itself_and_only_asks_for_a_restart()
    {
        var backend = new FakeBackend { NewVersion = "9.0.0" };
        var time = Now;
        var model = new MainModel(backend, () => time);
        var alerts = new List<string>();
        var ready = 0;
        model.Alert += (title, _) => alerts.Add(title);
        model.ReadyToUpdate += () => ready++;
        await model.CheckForUpdateAsync();
        Assert.Equal(("OmniGraft 9.0.0 is ready. Restart to install it.", "Restart now", true), (model.UpdateOffer, model.UpdateAction, model.CanUpdate));
        Assert.Equal((1, false, 0), (backend.Downloads, backend.Installing, ready));
        time = time.AddHours(13);
        await model.CheckForUpdateAsync();
        Assert.Equal((2, 1), (backend.UpdateChecks, backend.Downloads));
        Assert.Equal(["OmniGraft 9.0.0 is ready"], alerts);

        backend.InstallProblem = new GraftException("Finish there.");
        await model.UpdateAsync();
        Assert.Equal((0, "Finish there.", true), (ready, model.UpdateStatus, model.UpdateIsReady));
        backend.InstallProblem = null;
        await model.UpdateAsync();
        Assert.Equal((1, true, 1), (ready, backend.Installing, backend.Downloads));

        backend.NewVersion = "9.1.0";
        time = time.AddHours(13);
        await model.CheckForUpdateAsync();
        Assert.Equal((2, "OmniGraft 9.1.0 is ready. Restart to install it."), (backend.Downloads, model.UpdateOffer));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_update_that_cannot_download_by_itself_is_offered_and_tried_again(bool metered)
    {
        var backend = new FakeBackend { NewVersion = "9.0.0", Metered = metered, UpdateProblem = metered ? null : new GraftException("No connection.") };
        var time = Now;
        var model = new MainModel(backend, () => time);
        var alerts = new List<string>();
        model.Alert += (title, _) => alerts.Add(title);
        await model.CheckForUpdateAsync();
        time = time.AddHours(13);
        await model.CheckForUpdateAsync();
        Assert.Equal(("OmniGraft 9.0.0 is available.", "Install and restart", ""), (model.UpdateStatus, model.UpdateAction, model.Message));
        Assert.Equal(metered ? 0 : 2, backend.Downloads);
        (backend.Metered, backend.UpdateProblem) = (false, null);
        time = time.AddHours(13);
        await model.CheckForUpdateAsync();
        Assert.True(model.UpdateIsReady);
        Assert.Equal(["OmniGraft 9.0.0 is available", "OmniGraft 9.0.0 is ready"], alerts);
    }

    [Fact]
    public async Task Updates_are_checked_by_themselves_only_when_that_is_on()
    {
        var backend = new FakeBackend();
        var time = Now;
        var model = new MainModel(backend, () => time) { ChecksForUpdates = false };
        await model.CheckForUpdateAsync();
        Assert.Equal(0, backend.UpdateChecks);
        await model.CheckForUpdateAsync(asked: true);
        Assert.Equal((1, ""), (backend.UpdateChecks, model.UpdateOffer));
        Assert.Contains("newest", model.UpdateStatus);
        Assert.Equal((false, ""), (model.UpdateFailed, model.Message));
        model.ShowUsage();
        Assert.Contains("newest", model.UpdateStatus);
        time = time.AddMinutes(6);
        model.ShowUsage();
        Assert.Equal(MainModel.Version, model.UpdateStatus);
    }

    [Fact]
    public async Task The_start_after_an_update_that_failed_says_so()
    {
        var backend = new FakeBackend { NewVersion = "9.0.0" };
        var time = Now;
        MainModel Start() { var started = new MainModel(backend, () => time); started.SayIfUpdateFailed(); return started; }
        var model = Start();
        Assert.Equal(MainModel.Version, model.UpdateStatus);

        // A refusal before closing is told at once, and not again later.
        await model.CheckForUpdateAsync();
        backend.InstallProblem = new GraftException("Finish there.");
        await model.UpdateAsync();
        Assert.Equal("", backend.LoadSettings().Installing);
        backend.InstallProblem = null;
        await model.UpdateAsync();
        Assert.Equal("9.0.0", backend.LoadSettings().Installing);

        // Still the old version. The check at the start offers the update again beside that.
        model = Start();
        await model.CheckForUpdateAsync();
        Assert.Equal((true, true, true), (model.UpdateFailed, model.OffersUpdate, model.CanUpdate));
        Assert.StartsWith("OmniGraft 9.0.0 couldn’t be installed", model.UpdateStatus);
        time = time.AddMinutes(6);
        model.ShowUsage();
        Assert.Equal((false, model.UpdateOffer), (model.UpdateFailed, model.UpdateStatus));
        Assert.False(Start().UpdateFailed);

        backend.LoadSettings().Installing = backend.LoadSettings().FoundVersion = MainModel.VersionNumber;
        Assert.Equal((false, MainModel.Version, ""), (Start() is var m ? m.UpdateFailed : true, m.UpdateStatus, backend.LoadSettings().Installing));
    }

    [Fact]
    public async Task A_new_version_is_noticed_within_minutes_by_a_quick_look()
    {
        var backend = new FakeBackend();
        var time = Now;
        var model = new MainModel(backend, () => time);
        var alerts = new List<string>();
        model.Alert += (title, _) => alerts.Add(title);
        async Task After(int minutes) { time = time.AddMinutes(minutes); await model.CheckForUpdateAsync(); }
        await After(0);
        Assert.Equal((1, 0), (backend.UpdateChecks, backend.Looks));
        await After(14);
        Assert.Equal(0, backend.Looks);
        await After(1);
        // Nothing newer, no answer, or an older one: the full check waits.
        foreach (var seen in new[] { MainModel.VersionNumber, "0.0.1", "soon" }) { backend.NewVersion = seen; await After(15); }
        Assert.Equal((1, 4), (backend.UpdateChecks, backend.Looks));

        backend.NewVersion = "9.0.0";
        await After(15);
        Assert.Equal((2, true), (backend.UpdateChecks, model.UpdateIsReady));
        Assert.Equal(["OmniGraft 9.0.0 is ready"], alerts);
        // It is on offer already.
        await After(15);
        Assert.Equal((2, 6), (backend.UpdateChecks, backend.Looks));
        backend.NewVersion = "9.1.0";
        await After(15);
        Assert.Equal("OmniGraft 9.1.0 is ready. Restart to install it.", model.UpdateOffer);

        model.ChecksForUpdates = false;
        await After(15);
        Assert.Equal(7, backend.Looks);
    }

    [Theory]
    [InlineData("""{"Assets":[{"PackageId":"OmniGraft","Version":"0.3.9","Type":"Full"},{"Version":"0.3.10","Type":"Delta"}]}""", "0.3.10")]
    [InlineData("""{"Assets":[]}""", null)]
    [InlineData("""{"Assets":[{"Version":"new"}]}""", null)]
    [InlineData("""{"Assets":3}""", null)]
    [InlineData("""[]""", null)]
    [InlineData("<html>", null)]
    public void The_newest_version_is_read_from_the_file_of_the_release(string file, string? newest) => Assert.Equal(newest, Releases.Newest(file));

    [Fact]
    public async Task A_check_that_fails_is_tried_again_and_a_good_one_waits()
    {
        var backend = new FakeBackend { CheckAnswer = new() };
        var time = Now;
        var model = new MainModel(backend, () => time);
        var first = model.CheckForUpdateAsync();
        Assert.False(model.CanCheck);
        Assert.Equal("Checking for updates…", model.UpdateStatus);
        var answers = 0;
        model.UpdateAnswered += () => answers++;
        await model.CheckForUpdateAsync(asked: true); // Joins the one that is running.
        backend.CheckAnswer.SetException(new GraftException("No connection."));
        await first;
        Assert.Equal(("No connection.", true), (model.UpdateStatus, model.CanCheck));
        Assert.Equal((1, true), (answers, model.UpdateFailed));
        backend.CheckAnswer = null;
        time = time.AddMinutes(14);
        await model.CheckForUpdateAsync();
        Assert.Equal(1, backend.UpdateChecks);
        time = time.AddMinutes(1);
        await model.CheckForUpdateAsync();
        Assert.Equal((2, MainModel.Version, false), (backend.UpdateChecks, model.UpdateStatus, model.UpdateFailed));
        time = time.AddHours(11);
        await model.CheckForUpdateAsync();
        Assert.Equal(2, backend.UpdateChecks);
        time = time.AddHours(2);
        await model.CheckForUpdateAsync();
        Assert.Equal(3, backend.UpdateChecks);
    }

    [Fact]
    public async Task Closing_stops_an_app_that_only_hides_and_a_hidden_one_can_be_shown_or_quit()
    {
        var backend = new FakeBackend { Open = { "work" } };
        var model = new MainModel(backend);
        await model.LoadAsync();
        await model.PollAsync();
        var row = Row(model, "work");
        Assert.Equal(("Show", true), (row.Action, row.CanClose));
        await model.CloseAsync(row);
        Assert.Equal(("Open", "Closed", ""), (row.Action, row.State, model.Message));
        // It may be asking about unsaved work, so it is left to the person.
        backend.Windowless.Clear();
        backend.Open.Add("work");
        backend.Stubborn = true;
        await model.PollAsync();
        await model.CloseAsync(row);
        Assert.Equal((true, true), (row.CanClose, model.MessageIsError));
        Assert.Contains("Quit", model.Message);
        // Its own X button hides it.
        backend.Windowless.Add("work");
        await model.PollAsync();
        Assert.Equal(("Show", "Open, hidden", false), (row.Action, row.State, row.CanClose));
        Assert.True(row.CanQuit);
        await model.QuitAsync(row);
        Assert.Equal(("Open", "Closed", false, ""), (row.Action, row.State, row.CanQuit, model.Message));
        backend.Open.Add("work");
        await model.PollAsync();
        backend.Windowless.Clear();
        await model.PollAsync();
        Assert.Equal((true, "Open"), (row.CanClose, row.State));
    }

    [Fact]
    public async Task A_slow_read_does_not_hold_up_the_open_check()
    {
        var backend = new FakeBackend { SignedOut = true };
        var model = new MainModel(backend);
        await model.LoadAsync();
        await model.RefreshAsync();
        backend.SignedOut = false;
        backend.Open.Add("work");
        backend.Slow = new();
        await model.PollAsync().WaitAsync(TimeSpan.FromSeconds(10));
        backend.Open.Add("new");
        await model.PollAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(Row(model, "new").IsOpen);
        backend.Slow.SetResult();
        await Until(() => Row(model, "work").Limits.Count > 0);
    }

    [Fact]
    public async Task An_import_during_a_refresh_is_read_too()
    {
        var backend = new FakeBackend { Slow = new(), Offer = new(Provider.Claude, "Side", "Claude Graft", @"X:\side", null) };
        var model = new MainModel(backend);
        await model.LoadAsync();
        var refresh = model.RefreshAsync();
        Assert.Equal("Refreshing…", model.RefreshState);
        Assert.True(OneThread.IsHere);
        var import = model.ImportAsync();
        await Until(() => backend.Reads.Contains("side"));
        backend.Slow.SetResult();
        await Task.WhenAll(refresh, import);
        Assert.Equal(2, Row(model, "side").Limits.Count);
        Assert.Equal("Signed in", Row(model, "side").Identity);
        Assert.StartsWith("Updated", model.RefreshState);
    }

    [Fact]
    public async Task Limits_that_could_be_read_tell_that_Antigravity_is_signed_in()
    {
        var backend = new FakeBackend { Antigravity = true };
        var model = new MainModel(backend, () => Now);
        await model.LoadAsync();
        var row = model.Rows.First(r => r.Account is { Provider: Provider.Antigravity, IsDefault: true });
        row.SignIn = new(null, null);
        Assert.Equal("Can’t tell whether it’s signed in", row.Identity);
        var told = false;
        row.PropertyChanged += (_, _) => told |= row.Identity == "Signed in";
        await model.RefreshAsync();
        Assert.Equal(("Signed in", true), (row.Identity, told));
        // Once that fails, it may have been signed out.
        row.UsageFailed = true;
        Assert.Equal("Can’t tell whether it’s signed in", row.Identity);
    }

    [Fact]
    public async Task Antigravity_is_not_asked_by_itself_before_a_sign_in_is_found()
    {
        var clock = new Clock();
        var backend = new FakeBackend { Antigravity = true };
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        Assert.DoesNotContain("agy", backend.Reads);
        Assert.Contains("choose Refresh", Row(model, "agy").UsageNote);
        clock.Now += TimeSpan.FromMinutes(10);
        await model.RefreshAsync(asked: true);
        Assert.Contains("agy", backend.Reads);
        // It answered, so it is signed in.
        clock.Now += TimeSpan.FromMinutes(10);
        await model.RefreshAsync();
        Assert.Equal(2, backend.Reads.Count(r => r == "agy"));
    }

    [Fact]
    public async Task Nothing_is_called_updated_when_every_read_failed()
    {
        var backend = new FakeBackend { UsageProblem = new GraftException("Offline.") };
        var model = new MainModel(backend);
        await model.LoadAsync();
        await model.RefreshAsync(asked: true);
        Assert.Equal("", model.Updated);
        Assert.Equal("", model.Message);
    }

    [Fact]
    public async Task Old_figures_carry_their_day_and_drop_limits_that_have_reset()
    {
        var (model, backend, clock) = await Loaded();
        backend.UsageProblem = new GraftException("The login has expired.");
        clock.Now += TimeSpan.FromHours(20);
        await model.RefreshAsync();
        var row = Row(model, "work");
        Assert.Equal("Weekly", Assert.Single(row.Limits).Name);
        Assert.Equal(60, row.LowestLeft);
        Assert.Contains("yesterday", row.UsageNote);
        Assert.Equal("10:00", Wording.At(Now, Now.AddHours(1), British));
        Assert.Equal("14 May 10:00", Wording.At(Now, Now.AddDays(3), British));
    }

    [Fact]
    public async Task A_warning_is_shown_before_opening_only_once()
    {
        var (model, backend, _) = await Loaded();
        backend.Caution = "Careful.";
        await model.OpenAsync(Row(model, "work"));
        Assert.Equal("Careful.", model.Message);
        model.Say("");
        await model.OpenAsync(Row(model, "work"));
        Assert.Equal("", model.Message);
    }

    [Fact]
    public async Task What_there_is_to_know_first_is_asked_each_time_and_a_no_opens_nothing()
    {
        var (model, backend, _) = await Loaded();
        (backend.AsksFirst, backend.Caution) = ("They list the same.", "Careful.");
        var asked = new List<string>();
        model.ConfirmOpen = question => { asked.Add(question); return asked.Count > 1; };
        await model.OpenAsync(Row(model, "work"));
        Assert.Equal((false, ""), (Row(model, "work").Busy, model.Message));
        await model.OpenAsync(Row(model, "work"));
        Assert.Equal("Careful.", model.Message);
        await model.OpenAsync(Row(model, "work"));
        Assert.Equal(3, asked.Count);
    }

    [Fact]
    public async Task Adding_a_Claude_account_says_how_to_sign_in()
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        await model.AddAsync(Provider.Claude, "extra");
        Assert.Contains("email address", model.Message);
        await model.AddAsync(Provider.ChatGpt, "extra");
        Assert.DoesNotContain("email address", model.Message);
    }

    [Fact]
    public async Task List_items_have_names_a_screen_reader_can_say()
    {
        var (model, _, _) = await Loaded();
        Assert.Equal("Claude", model.Groups[0].ToString());
        Assert.StartsWith("Claude account work", Row(model, "work").ToString());
        Assert.StartsWith("5-hour limit, Low: 6% left", Row(model, "work").Limits[0].ToString());
    }

    [Fact]
    public void Each_home_folder_has_its_own_running_copy()
    {
        Assert.Equal(Program.InstanceName(@"C:\Users\you\.omnigraft"), Program.InstanceName(@"c:\users\YOU\x\..\.omnigraft\"));
        Assert.NotEqual(Program.InstanceName(@"C:\Users\you\.omnigraft"), Program.InstanceName(@"C:\dev"));
    }

    [Fact]
    public void An_old_shortcut_is_explained_without_the_command()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var store = new AccountStore(folder);
            store.Add(Provider.Claude, "client");
            Assert.Equal("client", Program.ForShortcut(store, Provider.Claude, "CLIENT").Name);
            var message = Assert.Throws<GraftException>(() => Program.ForShortcut(store, Provider.Claude, "work")).Message;
            Assert.Contains("create a new one", message);
            Assert.DoesNotContain("omnigraft list", message);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Refresh_picks_up_accounts_changed_elsewhere()
    {
        var (model, backend, _) = await Loaded();
        var kept = Row(model, "work");
        backend.Hidden = "new";
        await model.RefreshAsync();
        Assert.DoesNotContain(model.Rows, r => r.Name == "new");
        Assert.Same(kept, Row(model, "work"));
    }

    [Fact]
    public async Task A_failed_read_shows_on_the_row_and_keeps_the_old_figures()
    {
        var (model, backend, clock) = await Loaded();
        Assert.Equal(6, Row(model, "work").LowestLeft);
        backend.UsageProblem = new GraftException("Claude didn't answer.");
        clock.Now += TimeSpan.FromMinutes(10);
        await model.RefreshAsync();
        var row = Row(model, "work");
        Assert.True(row.UsageFailed);
        Assert.EndsWith("Claude didn't answer.", row.UsageNote);
        Assert.Equal(2, row.Limits.Count);
        Assert.Equal("", model.Message);

        backend.UsageProblem = new InvalidOperationException("secret detail");
        clock.Now += TimeSpan.FromMinutes(10);
        await model.RefreshAsync();
        Assert.DoesNotContain("secret", row.UsageNote);
    }

    [Fact]
    public async Task A_low_limit_raises_one_alert()
    {
        var alerts = new List<string>();
        var clock = new Clock();
        var model = new MainModel(new FakeBackend(), () => clock.Now);
        model.Alert += (title, text) => alerts.Add(title + ": " + text);
        await model.LoadAsync();
        await model.RefreshAsync();
        clock.Now += TimeSpan.FromMinutes(10);
        await model.RefreshAsync();
        Assert.StartsWith("Claude usage is low: work: 5-hour limit, 6% left. Resets", Assert.Single(alerts));
    }

    [Fact]
    public async Task The_default_account_is_first_and_is_never_closed_from_here()
    {
        var (model, backend, _) = await Loaded();
        Assert.True(model.Groups[0].Rows[0].Account.IsDefault);
        backend.Open.UnionWith(["default", "work"]);
        await model.PollAsync();
        Assert.Equal("Show", model.Groups[0].Rows[0].Action);
        Assert.False(model.Groups[0].Rows[0].IsExtra);
        Assert.Equal((false, true), (model.Groups[0].Rows[0].CanClose, Row(model, "work").CanClose));
        // Nothing to open for an app that isn't there.
        Assert.False(model.Groups[1].HasRows);
        Assert.Contains("isn’t installed", model.Groups[1].Missing);
    }

    [Fact]
    public async Task The_version_of_Claude_is_shown_and_one_that_waits()
    {
        var (model, backend, _) = await Loaded();
        await model.PollAsync();
        Assert.Equal("", model.Groups[0].Version);
        backend.Claude = new(new(19, 39161, 7, 0));
        await model.PollAsync();
        Assert.Equal("Version 19.39161.7", model.Groups[0].Version);
        backend.Claude = backend.Claude with { Waiting = new(19, 56994, 1, 0) };
        await model.PollAsync();
        Assert.Equal("Version 19.39161.7. Claude has downloaded 19.56994.1 and installs it when it restarts.", model.Groups[0].Version);
        Assert.All(model.Groups.Where(g => g.Provider != Provider.Claude), g => Assert.Equal("", g.Version));
        backend.Claude = null;
        await model.PollAsync();
        Assert.Equal("", model.Groups[0].Version);
    }

    [Fact]
    public async Task An_unreadable_list_is_explained_and_can_be_tried_again()
    {
        var backend = new FakeBackend { ListProblem = new GraftException("accounts.json can't be read.") };
        var model = new MainModel(backend);
        await model.LoadAsync();
        Assert.Equal("accounts.json can't be read.", model.LoadError);
        Assert.False(model.ShowsList);
        backend.ListProblem = null;
        await model.LoadAsync();
        Assert.True(model.ShowsList);
    }

    [Fact]
    public async Task The_demo_adds_renames_imports_and_removes()
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        Assert.Contains("already", await model.AddAsync(Provider.Claude, "work"));
        Assert.Null(await model.AddAsync(Provider.Claude, "extra"));
        await Until(() => Row(model, "extra") is { IsOpen: true, Busy: false });
        Assert.Null(await model.RenameAsync(Row(model, "extra"), "other"));
        await model.PollAsync();
        var row = Row(model, "other");
        Assert.Contains("open", await model.RemoveAsync(row, false));
        await model.CloseAsync(row);
        Assert.Null(await model.RemoveAsync(row, false));
        Assert.DoesNotContain(model.Rows, r => r.Name == "other");
        await model.ImportAsync();
        Assert.Equal("From Claude Graft", Row(model, "side-project").Origin);
        Assert.Equal("", model.ImportOffer);
    }

    private static TokenUse Used(DateTimeOffset at, long output, string model = "claude-opus-5-6", string project = @"C:\work\shop", string chat = "a") =>
        new(at, model, project, chat, 0, 0, 0, 0, output);

    private static async Task<TokensModel> Counted(FakeBackend backend, DateTimeOffset now, Period period = Period.Week)
    {
        var model = new MainModel(backend, () => now);
        await model.LoadAsync();
        var tokens = model.Tokens();
        tokens.Period = period;
        await tokens.CountAsync();
        return tokens;
    }

    [Fact]
    public async Task Tokens_are_added_up_split_and_compared_with_the_time_before()
    {
        var now = new DateTimeOffset(new DateTime(2030, 5, 14, 10, 0, 0));
        var backend = new FakeBackend();
        // The second is from the seven days before, but later in the day than now.
        backend.Tokens["work"] = [Used(now.AddDays(-9), 500_000), Used(now.AddDays(-7).AddHours(1), 9_000_000), Used(now.AddDays(-1), 1_000_000), Used(now, 500_000, project: @"C:\WORK\shop", chat: "b")];
        backend.Tokens["default"] = [Used(now, 250_000, "someone-else", @"D:\other")];
        var model = await Counted(backend, now);
        Assert.Equal(("1.75 M", "$30.00+", "Tokens: 3.5 times the 7 days before"), (model.Total, model.Price, model.Change));
        Assert.Contains("250 K tokens", model.PriceNote);
        Assert.Equal(7, model.Bars.Count);
        Assert.Equal((0.5, 1.0), (model.Bars[^1].Height, model.Bars[^2].Height));
        Assert.EndsWith("nothing", model.Bars[0].Spoken);
        Assert.Equal([("Claude: work", "$30.00"), ("Claude: Default", "")], model.Lines.Select(l => (l.Name, l.Price)));

        model.Split = SplitBy.Project;
        await Until(() => model.Lines[0].Name == "shop");
        Assert.Equal(["shop", "other"], model.Lines.Select(l => l.Name));
        model.Split = SplitBy.Chat;
        await Until(() => model.Lines.Count == 3);
        model.Account = "Claude/";
        await Until(() => model.Total == "250 K");
        Assert.Equal("Unknown", model.Price);
        Assert.Equal(2, (await model.ExportAsync()).TrimEnd().Split('\n').Length);
        model.Account = null;
        Assert.Equal("Claude/", model.Account);
    }

    [Fact]
    public async Task An_opened_chat_lists_its_own_replies_in_order_until_something_else_is_chosen()
    {
        var backend = new FakeBackend();
        backend.Tokens["work"] = [Used(Now.AddHours(-1), 3000), new(Now.AddHours(-3), "", @"C:\work\shop", "a", 1000, 0, 0, 0, 1000), Used(Now.AddDays(-9), 9000), Used(Now, 500, chat: "b")];
        // Another account can have a chat of the same name.
        backend.Tokens["default"] = [Used(Now, 7000)];
        var all = backend.Accounts().Where(a => a.Provider == Provider.Claude).ToList();
        var model = new TokensModel(backend, () => all, () => Now, default) { Period = Period.Week, ByPrice = false };
        await model.CountAsync();
        Assert.False(model.Lines[0].Opens);
        async Task Open()
        {
            model.Split = SplitBy.Chat;
            await Until(() => model.IsSplit && model.Lines.Count == 3 && model.Lines[1].Opens);
            await model.OpenChatAsync(model.Lines[1].Chat);
            Assert.True(model.InChat);
        }
        await Open();
        Assert.StartsWith("shop, ", model.ChatName);
        Assert.StartsWith("2 replies in this period, 5 K tokens, $0.06+. ", model.ChatNote);
        Assert.Equal([Now.AddHours(-3).LocalDateTime.ToString("G"), Now.AddHours(-1).LocalDateTime.ToString("G")], model.Lines.Select(l => l.Name));
        Assert.Equal([("2 K", "", 67), ("3 K", "$0.06", 100)], model.Lines.Select(l => (l.Tokens, l.Price, Math.Round(l.Share))));
        Assert.Equal("Model not recorded. Input 1 K, read from cache 0, written to cache 0, output 1 K", model.Lines[0].Detail);
        Assert.DoesNotContain(model.Lines, l => l.Opens);
        // The totals and the file stay those of the period.
        Assert.Equal("12.5 K", model.Total);
        Assert.Equal(5, (await model.ExportAsync()).TrimEnd().Split('\n').Length);

        // A new count and another measure leave it open.
        backend.Tokens["work"].Add(Used(Now, 1000));
        await model.CountAsync();
        model.ByPrice = true;
        await Until(() => model.Lines.Count == 3 && model.Lines[0].Share == 0);
        model.ByPrice = false;
        await model.CloseChatAsync();
        Assert.True(model.IsSplit && model.Lines.All(l => l.Opens));

        foreach (var other in new Action[] { () => model.Period = Period.All, () => model.Account = model.AccountChoices.First(a => a.Value == "Claude: work").Key, () => model.Split = SplitBy.Model, () => model.Projects[0].IsChosen = true, () => model.OwnTo = Now.LocalDateTime.Date.AddDays(1) })
        {
            (model.Period, model.Account) = (Period.Week, "");
            await Open();
            other();
            await Until(() => model.IsSplit);
            model.ShowEverything();
        }

        (model.Period, model.Account) = (Period.Week, "");
        await Open();
        all = all.Where(a => a.Name != "work").ToList();
        await model.CountAsync();
        Assert.True(model.IsSplit);
        Assert.Equal("7 K", Assert.Single(model.Lines).Tokens);
    }

    [Fact]
    public async Task A_long_chat_shows_its_latest_replies()
    {
        var backend = new FakeBackend();
        backend.Tokens["work"] = Enumerable.Range(0, 201).Select(i => Used(Now.AddSeconds(-i), i == 200 ? 90_000 : 1000)).ToList();
        var model = await Counted(backend, Now);
        model.Split = SplitBy.Chat;
        await Until(() => model.Lines[0].Opens);
        await model.OpenChatAsync(model.Lines[0].Chat);
        Assert.Equal((200, Now.LocalDateTime.ToString("G"), 100), (model.Lines.Count, model.Lines[^1].Name, model.Lines[0].Share));
        Assert.Equal("The latest 200 of 201 are shown. Export has all of them.", model.More);
    }

    [Fact]
    public async Task Periods_are_only_compared_when_all_of_both_is_known()
    {
        var backend = new FakeBackend { Whole = Now.AddDays(-30) };
        backend.Tokens["work"] = [Used(Now.AddDays(-31), 1000), Used(Now.AddDays(-9), 500), Used(Now, 1000)];
        var model = await Counted(backend, Now, Period.Month);
        Assert.Equal("", model.Change);
        model.Period = Period.Week;
        await Until(() => model.Change == "Price: 2 times the 7 days before");
    }

    [Fact]
    public async Task Own_dates_take_in_the_first_and_last_day_and_nothing_else()
    {
        static DateTimeOffset At(int day, int hour, int minute = 0) => new(new DateTime(2030, 5, day, hour, minute, 0));
        var backend = new FakeBackend();
        backend.Tokens["work"] = [Used(At(5, 0), 700), Used(At(7, 23, 59), 300), Used(At(8, 0), 1000), Used(At(10, 23, 59), 2000), Used(At(11, 0), 40_000)];
        var model = await Counted(backend, At(20, 12), Period.Own);
        Assert.Equal((new DateTime(2030, 4, 21), new DateTime(2030, 5, 20), 30), (model.OwnFrom, model.OwnTo, model.Bars.Count));
        Assert.True(model.IsOwn);
        model.ByPrice = false;
        // The first day passes the last on the way there.
        model.OwnFrom = new(2030, 6, 8);
        Assert.Equal("The first day must not be after the last day.", model.DateProblem);
        model.OwnTo = new(2030, 6, 10);
        Assert.Equal("", model.DateProblem);
        await Until(() => model.IsEmpty);
        model.OwnFrom = new DateTime(2030, 5, 8, 15, 0, 0);
        model.OwnTo = new(2030, 5, 10);
        await Until(() => model.Total == "3 K");
        Assert.Equal((3, "Tokens: 3 times the 3 days before"), (model.Bars.Count, model.Change));
        Assert.Equal([1.0 / 2, 0, 1], model.Bars.Select(b => b.Height));
        Assert.Equal((model.Bars[0].Spoken.Split(':')[0], model.Bars[^1].Spoken.Split(':')[0]), (model.From, model.To));
        Assert.Equal(3, (await model.ExportAsync()).TrimEnd().Split('\n').Length);

        // What makes no sense leaves the figures as they are, also when something else is chosen.
        model.OwnFrom = new(2030, 5, 11);
        Assert.NotEqual("", model.DateProblem);
        model.Split = SplitBy.Project;
        await Until(() => model.Lines[0].Name == "shop");
        Assert.Equal("3 K", model.Total);
        model.RefuseDate("soon");
        Assert.StartsWith("“soon” isn’t a date.", model.DateProblem);
        model.OwnFrom = null;
        Assert.Equal((new DateTime(2030, 5, 11), "The first day must not be after the last day."), (model.OwnFrom, model.DateProblem));

        model.OwnFrom = new(2030, 5, 10);
        await Until(() => model.Total == "2 K");
        Assert.Equal(24, model.Bars.Count);
        Assert.Equal(1, model.Bars[23].Height);
    }

    [Fact]
    public async Task Own_dates_are_compared_with_as_many_days_before_when_all_of_them_are_known()
    {
        var time = new DateTimeOffset(new DateTime(2030, 5, 20, 12, 0, 0));
        var backend = new FakeBackend { Whole = time.AddDays(-6) };
        // The second is later in the day than now.
        backend.Tokens["work"] = [Used(time.AddDays(-5), 2000), Used(time.AddDays(-4), 1000), Used(time.AddDays(-2), 500), Used(time.AddDays(-2).AddHours(1), 9000), Used(time, 1000)];
        var model = await Counted(backend, time, Period.Own);
        Assert.Equal("", model.Change);
        // Days to come don't count, so this is compared like the two days until now.
        model.OwnTo = new(2030, 5, 31);
        model.OwnFrom = new(2030, 5, 19);
        await Until(() => model.Change == "Price: 2 times the 2 days before");
        Assert.Equal(2, model.Bars.Count);
        model.OwnFrom = new(2030, 5, 18);
        model.OwnTo = new(2030, 5, 18);
        await Until(() => model.Bars.Count == 24);
        Assert.Equal("", model.Change);
        model.OwnFrom = new(2030, 5, 16);
        model.OwnTo = new(2030, 5, 16);
        await Until(() => model.Change == "Price: 50% less than the day before");
    }

    [Fact]
    public async Task Long_own_dates_show_months_from_the_first_count_on()
    {
        var backend = new FakeBackend();
        backend.Tokens["work"] = [Used(new(new DateTime(2030, 1, 20)), 1000), Used(new(new DateTime(2030, 4, 2)), 1000), Used(new(new DateTime(2030, 5, 2)), 1000)];
        var model = await Counted(backend, new(new DateTime(2030, 5, 20)), Period.Own);
        model.OwnFrom = DateTime.MinValue;
        model.OwnTo = DateTime.MaxValue;
        await Until(() => model.Bars.Count == 5);
        model.OwnTo = new(2030, 4, 30);
        await Until(() => model.Bars.Count == 4);
        Assert.Equal((new DateTime(2030, 1, 1).ToString("MMM yyyy"), new DateTime(2030, 4, 1).ToString("MMM yyyy")), (model.From, model.To));
    }

    [Fact]
    public async Task Only_the_ticked_models_and_projects_count_everywhere()
    {
        var backend = new FakeBackend();
        backend.Tokens["work"] =
        [
            Used(Now.AddDays(-9), 500), Used(Now.AddDays(-9), 7000, "other-model"), Used(Now.AddDays(-1), 1000), Used(Now, 2000, project: @"C:\WORK\shop", chat: "b"),
            Used(Now, 40_000, "other-model"), Used(Now, 90_000, project: @"D:\site", chat: "c"), Used(Now, 5000, "", "", "d"),
        ];
        var model = await Counted(backend, Now);
        model.ByPrice = false;
        Assert.Equal((false, "F_ilter"), (model.IsFiltered, model.FilterText));
        // Letters large or small make one project of a folder.
        Assert.Equal(["claude-opus-5-6", "Model not recorded", "other-model"], model.Models.Select(m => m.Name));
        Assert.Equal(["Project not recorded", "shop", "site"], model.Projects.Select(p => p.Name));
        Assert.Equal([null, @"C:\work\shop", @"D:\site"], model.Projects.Select(p => p.Path));

        var (opus, shop) = (model.Models[0], model.Projects[1]);
        (opus.IsChosen, shop.IsChosen) = (true, true);
        Assert.Equal("F_ilter: 1 model, 1 project", model.FilterText);
        await Until(() => model.Total == "3 K");
        Assert.Equal("Tokens: 6 times the 7 days before", model.Change);
        Assert.Equal([0, 0, 0, 0, 0, 0.5, 1], model.Bars.Select(b => b.Height));
        Assert.Equal("3 K", Assert.Single(model.Lines).Tokens);
        Assert.Equal(3, (await model.ExportAsync()).TrimEnd().Split('\n').Length);
        Assert.StartsWith("Used on 3 days.", model.YearText);
        Assert.Equal(500, model.Year!.Single(d => d.Date == DateOnly.FromDateTime(Now.LocalDateTime.AddDays(-9))).Sum.Total);

        // The choices are the same ones after a count, or the keyboard would lose its place.
        backend.Tokens["work"].Add(Used(Now, 1000, "a-new-model"));
        await model.CountAsync();
        Assert.Equal((4, opus, shop), (model.Models.Count, model.Models[1], model.Projects[1]));
        Assert.Equal("3 K", model.Total);

        (opus.IsChosen, shop.IsChosen, model.Models[0].IsChosen, model.Projects[2].IsChosen) = (false, false, true, true);
        await Until(() => model.IsEmpty);
        Assert.Equal((true, "No tokens fit this period and filter."), (model.CanFilter, model.EmptyText));
        model.ShowEverything();
        await Until(() => model.Total == "139 K");
        Assert.DoesNotContain(model.Models.Concat(model.Projects), c => c.IsChosen);
        Assert.Equal((false, "No tokens were used in this period."), (model.IsFiltered, model.EmptyText));
    }

    [Fact]
    public async Task The_choices_go_beyond_the_lines_and_projects_of_one_name_show_their_path()
    {
        var backend = new FakeBackend();
        backend.Tokens["work"] = [.. Enumerable.Range(0, 60).Select(i => Used(Now.AddDays(-300), 1000, project: $@"C:\work\p{i}")), Used(Now, 1, project: @"C:\a\app"), Used(Now, 1, project: @"C:\b\App")];
        var model = await Counted(backend, Now);
        Assert.Equal(62, model.Projects.Count);
        Assert.Equal([@"C:\a\app", @"C:\b\App", "p0"], model.Projects.Take(3).Select(p => p.Name));
    }

    [Fact]
    public async Task What_an_account_took_with_it_no_longer_filters()
    {
        var backend = new FakeBackend();
        backend.Tokens["work"] = [Used(Now, 1000), Used(Now, 1000, "gone")];
        backend.Tokens["default"] = [Used(Now, 5000), Used(Now, 3000, project: @"D:\site")];
        var all = backend.Accounts().Where(a => a.Provider == Provider.Claude).ToList();
        var model = new TokensModel(backend, () => all, () => Now, default);
        Assert.False(model.CanFilter);
        model.IsFilterOpen = true;
        Assert.False(model.IsFilterOpen);
        await model.CountAsync();
        Assert.True(model.CanFilter && model.IsFilterOpen);
        model.Models.Single(m => m.Name == "gone").IsChosen = true;
        model.Projects[0].IsChosen = true;
        await Until(() => model.Total == "1 K");
        all.RemoveAll(a => a.Name == "work");
        await model.CountAsync();
        Assert.Equal(("5 K", "F_ilter: 1 project"), (model.Total, model.FilterText));
        Assert.Single(model.Models);
        // Neither has the other account's choices.
        model.Projects[0].IsChosen = false;
        model.Projects[1].IsChosen = true;
        await Until(() => model.Total == "3 K");
        model.Account = model.AccountChoices.First(a => a.Value == "Claude: new").Key;
        await Until(() => !model.CanFilter);
        Assert.False(model.IsFiltered);
    }

    [Fact]
    public async Task A_filter_does_not_hide_that_chats_may_be_missing()
    {
        var backend = new FakeBackend { Whole = Now.AddDays(-10) };
        backend.Tokens["work"] = [Used(Now.AddDays(-9), 500), Used(Now, 1000), Used(Now, 1000, "other-model")];
        var model = await Counted(backend, Now);
        model.Models[0].IsChosen = true;
        await Until(() => model.Total == "1 K");
        Assert.Equal("", model.Change);
        Assert.StartsWith("Used on at least 2 days.", model.YearText);
    }

    [Fact]
    public async Task An_open_tokens_window_follows_midnight_and_new_accounts()
    {
        var (time, backend) = (Now, new FakeBackend());
        backend.Tokens["work"] = [Used(Now, 1000)];
        IReadOnlyList<Account> all = [Account.Default(Provider.Claude)];
        var work = backend.Accounts().First(a => a.Name == "work");
        var model = new TokensModel(backend, () => all, () => time, default) { Period = Period.Today };
        await model.CountAsync();
        Assert.True(model.IsEmpty);
        all = [.. all, work];
        await model.CountAsync();
        Assert.Contains(model.AccountChoices, a => a.Value == "Claude: work");
        Assert.True(model.HasUse);
        var state = model.State;
        time = time.AddDays(1);
        Assert.Equal(2, (await model.ExportAsync()).TrimEnd().Split('\n').Length);
        await model.LookAgainAsync();
        Assert.True(model.IsEmpty);
        Assert.NotEqual(state, model.State);
    }

    [Fact]
    public async Task The_calendar_follows_the_account_and_the_measure_but_not_the_period()
    {
        var (time, backend) = (Now, new FakeBackend { Whole = Now.AddDays(-30) });
        backend.Tokens["work"] = [Used(Now.AddDays(-40), 1000), Used(Now.AddDays(-39), 9000, "someone-else")];
        backend.Tokens["default"] = [Used(Now.AddDays(-1), 5000)];
        var all = backend.Accounts().Where(a => a.Provider == Provider.Claude).ToList();
        var model = new TokensModel(backend, () => all, () => time, default) { Period = Period.Today };
        Assert.False(model.HasYear);
        await model.CountAsync();
        Assert.True(model.IsEmpty && model.HasYear);
        ActivityDay Day(int ago) => model.Year![^(ago + 1)];
        Assert.Equal((3, 1, 4, 0), (Day(40).Level, Day(39).Level, Day(1).Level, Day(0).Level));
        Assert.StartsWith("Used on at least 3 days. Streak now: 1 day.", model.YearText);
        Assert.StartsWith("A stronger colour means a higher price. Complete since ", model.YearNote);
        model.ByPrice = false;
        await Until(() => Day(39).Level == 4);
        Assert.StartsWith("A stronger colour means more tokens.", model.YearNote);
        model.Account = model.AccountChoices.First(a => a.Value == "Claude: work").Key;
        await Until(() => model.YearText.StartsWith("Used on at least 2 days. No streak now."));
        var today = model.Year![^1].Date;
        time = time.AddDays(1);
        await model.LookAgainAsync();
        Assert.Equal(today.AddDays(1), model.Year[^1].Date);
    }

    [Fact]
    public async Task Tokens_are_counted_since_each_limit_last_reset_whatever_the_period()
    {
        var (clock, backend) = (new Clock(), new FakeBackend { EveryoneSignedIn = true, Whole = Now.AddDays(-3) });
        backend.Limits["work"] =
        [
            new("5-hour", 50, Now.AddHours(3), TimeSpan.FromHours(5)), new("Weekly", 50, Now.AddDays(3), TimeSpan.FromDays(7)),
            new("Weekly Opus", 50, Now.AddDays(3), TimeSpan.FromDays(7), Extra: true), new("Hidden", 50, Now.AddHours(3), TimeSpan.FromHours(5)), new("No length", 50, Now.AddHours(3)),
        ];
        backend.Limits["default"] = [new("5-hour", 50, Now.AddHours(1), TimeSpan.FromHours(5))];
        backend.Tokens["work"] = [Used(Now.AddDays(-5), 70_000), Used(Now.AddDays(-2), 4000), Used(Now.AddHours(-2).AddSeconds(-1), 200, "someone-else"), Used(Now.AddHours(-2), 1000)];
        backend.Tokens["default"] = [Used(Now.AddHours(-3), 3000)];
        var main = new MainModel(backend, () => clock.Now);
        await main.LoadAsync();
        await main.RefreshAsync();
        main.SaveLimitChoices([new(Provider.Claude, "Hidden", Hidden: true), new(Provider.Claude, "Weekly", "Week")]);
        var reads = backend.Reads.Count;
        var model = main.Tokens();
        model.Period = Period.Own;
        model.OwnFrom = model.OwnTo = Now.LocalDateTime.Date.AddDays(-20);
        await model.CountAsync();
        string Tokens(string name) => model.SinceReset.Single(l => l.Name == name).Tokens;
        Assert.True(model.IsEmpty && model.HasReset);
        Assert.Equal(["Claude: Default, 5-hour", "Claude: work, 5-hour", "Claude: work, Week"], model.SinceReset.Select(l => l.Name).Order(StringComparer.Ordinal));
        Assert.Equal(("3 K", "1 K", "5.2 K"), (Tokens("Claude: Default, 5-hour"), Tokens("Claude: work, 5-hour"), Tokens("Claude: work, Week")));
        Assert.Equal([$"Since {Wording.At(Now.AddHours(-2), Now)}, resets {Wording.When(Now.AddHours(3), Now)}", $"Since {Wording.At(Now.AddDays(-4), Now)}, resets {Wording.When(Now.AddDays(3), Now)}. Some chats may be missing"],
            model.SinceReset.Where(l => l.Name.Contains("work")).OrderBy(l => l.Name, StringComparer.Ordinal).Select(l => l.Detail));

        // The account and the filter narrow it too.
        model.Account = model.AccountChoices.First(a => a.Value == "Claude: work").Key;
        await Until(() => model.SinceReset.Count == 2);
        model.Models.Single(m => m.Name == "someone-else").IsChosen = true;
        await Until(() => Tokens("Claude: work, Week") == "200");
        Assert.Equal(("0", "$0.00"), (Tokens("Claude: work, 5-hour"), model.SinceReset.Single(l => l.Name.EndsWith("5-hour")).Price));
        model.ShowEverything();
        await Until(() => Tokens("Claude: work, Week") == "5.2 K");
        Assert.Equal(reads, backend.Reads.Count);
    }

    [Fact]
    public async Task A_limit_that_resets_leaves_the_tokens_window_until_it_is_read_and_is_then_counted_anew()
    {
        var (clock, backend) = (new Clock(), new FakeBackend());
        backend.Limits["work"] = [new("5-hour", 50, Now.AddHours(1), TimeSpan.FromHours(5))];
        backend.Tokens["work"] = [Used(Now, 1000)];
        var main = new MainModel(backend, () => clock.Now);
        await main.LoadAsync();
        await main.RefreshAsync();
        var model = main.Tokens();
        await model.CountAsync();
        Assert.Equal("1 K", Assert.Single(model.SinceReset).Tokens);

        // The service moves the reset, and nothing has to be counted for that.
        backend.Limits["work"] = [new("5-hour", 90, Now.AddHours(5).AddMinutes(-1), TimeSpan.FromHours(5))];
        backend.Tokens["work"].Add(Used(Now.AddMinutes(1), 6000));
        clock.Now = Now.AddMinutes(2);
        await main.RefreshAsync();
        await model.LookAgainAsync();
        Assert.StartsWith($"Since {Wording.At(Now.AddMinutes(-1), clock.Now)}", Assert.Single(model.SinceReset).Detail);

        clock.Now = Now.AddHours(5);
        await model.LookAgainAsync();
        Assert.False(model.HasReset);

        // This one began after the last count.
        backend.Tokens["work"] = [Used(Now, 1000), Used(Now.AddHours(5), 2000)];
        backend.Limits["work"] = [new("5-hour", 90, Now.AddHours(9.5), TimeSpan.FromHours(5))];
        await main.RefreshAsync();
        var reads = backend.Reads.Count;
        await model.LookAgainAsync();
        Assert.Equal(("2 K", reads), (Assert.Single(model.SinceReset).Tokens, backend.Reads.Count));
    }

    [Fact]
    public async Task Only_a_limit_that_changes_what_is_shown_is_counted_anew()
    {
        var (clock, backend) = (new Clock(), new FakeBackend { Antigravity = true, TokenProblem = new IOException() });
        void Reset(string account, double left) => backend.Limits[account] = [new("5-hour", left, clock.Now.AddHours(5), TimeSpan.FromHours(5))];
        Reset("work", 50);
        Reset("agy", 50);
        var main = new MainModel(backend, () => clock.Now);
        await main.LoadAsync();
        await main.RefreshAsync(asked: true);
        Assert.All(main.AllRows.Where(r => r.Account.Name is "work" or "agy"), r => Assert.Single(r.RawLimits));
        var model = main.Tokens();
        await model.CountAsync();
        var counts = backend.Counts.Count;
        async Task Look(string account, double left, bool again)
        {
            clock.Now = clock.Now.AddMinutes(2);
            Reset(account, left);
            await main.RefreshAsync(asked: true);
            Assert.Equal(clock.Now.AddHours(5), main.AllRows.Single(r => r.Account.Name == account).RawLimits[0].Resets);
            clock.Now = clock.Now.AddSeconds(1);
            await model.LookAgainAsync();
            Assert.Equal(again, backend.Counts.Count > counts);
            counts = backend.Counts.Count;
            // Once is enough, even though these records can't be read.
            await model.LookAgainAsync();
            Assert.Equal(counts, backend.Counts.Count);
        }
        // With nothing used there is nothing to count.
        await Look("agy", 100, again: false);
        await Look("agy", 50, again: true);
        await Look("work", 100, again: false);
        await Look("work", 99, again: true);
    }

    [Fact]
    public async Task What_was_used_while_the_records_were_read_is_counted_anew()
    {
        var (clock, backend) = (new Clock(), new FakeBackend { EveryoneSignedIn = true });
        backend.Limits["work"] = [new("5-hour", 50, Now.AddMinutes(1), TimeSpan.FromHours(5))];
        backend.Tokens["work"] = [Used(Now, 1000)];
        var main = new MainModel(backend, () => clock.Now);
        await main.LoadAsync();
        await main.RefreshAsync();
        var model = main.Tokens();
        // Another account keeps the count going after this one was read, and the limit is reset and used meanwhile.
        backend.Counting = a =>
        {
            if (a.Name != "new") return;
            clock.Now = Now.AddMinutes(3);
            backend.Tokens["work"].Add(Used(Now.AddMinutes(2), 2000));
        };
        await model.CountAsync();
        backend.Counting = null;
        backend.Limits["work"] = [new("5-hour", 90, Now.AddMinutes(1).AddHours(5), TimeSpan.FromHours(5))];
        await main.RefreshAsync();
        await model.LookAgainAsync();
        Assert.Equal("2 K", Assert.Single(model.SinceReset, l => l.Name.Contains("work")).Tokens);

        // A clock that was ahead hides a reset as well.
        clock.Now = Now.AddDays(1);
        await model.CountAsync();
        clock.Now = Now.AddMinutes(6);
        backend.Tokens["work"].Add(Used(Now.AddMinutes(5), 3000));
        await model.LookAgainAsync();
        Assert.Equal("5 K", Assert.Single(model.SinceReset, l => l.Name.Contains("work")).Tokens);
        var counts = backend.Counts.Count;
        await model.LookAgainAsync();
        Assert.Equal(counts, backend.Counts.Count);
    }

    [Fact]
    public async Task Own_prices_reach_every_figure_and_the_exported_file()
    {
        var backend = new FakeBackend { EveryoneSignedIn = true };
        backend.Limits["work"] = [new("5-hour", 50, Now.AddHours(1), TimeSpan.FromHours(5))];
        backend.Tokens["work"] = [new(Now, "in-house", @"C:\work\shop", "a", 0, 1_000_000, 0, 0, 1_000_000)];
        var main = new MainModel(backend, () => Now);
        await main.LoadAsync();
        await main.RefreshAsync();
        var model = main.Tokens();
        await model.CountAsync();
        Assert.Equal(("Unknown", "", ""), (model.Price, model.ReusedNote, Assert.Single(model.Lines).Price));
        Assert.DoesNotContain("your change", model.About);
        Assert.Equal(["in-house"], model.PricedModels());

        Assert.Equal("", model.Save(_ => new() { Prices = new Dictionary<string, OwnPrice> { ["in-house"] = new(3, 1, 0, 0, 6) } }));
        await Until(() => model.Price == "$7.00");
        Assert.Equal(("Saved about $2.00", "$7.00"), (model.ReusedNote, Assert.Single(model.Lines).Price));
        Assert.EndsWith("$7.00", model.Highest);
        Assert.Equal("$7.00", Assert.Single(model.SinceReset, l => l.Name.Contains("work")).Price);
        Assert.Contains("$7.00", model.Year!.Single(d => d.Sum.Replies > 0).ToString());
        Assert.EndsWith(",7,no,,,,,\r\n", await model.ExportAsync());
        Assert.Contains("with your change to 1 model", model.About);
        await model.OpenChatAsync($"Claude/{backend.Accounts().Single(a => a.Name == "work").DataDir}/a");
        Assert.Equal((true, "$7.00"), (model.InChat, Assert.Single(model.Lines).Price));
        Assert.Contains("$7.00", model.ChatNote);

        // As the listed one costs.
        model.Save(_ => new() { SameAs = new Dictionary<string, string> { ["in-house"] = "claude-opus-5-6" } });
        await Until(() => model.Price == "$20.20");

        // In another currency, everywhere but in the file.
        model.Save(_ => new() { Prices = new Dictionary<string, OwnPrice> { ["in-house"] = new(3, 1, 0, 0, 6) }, Currency = "SAR", Rate = 3.75, RateSet = new(2030, 5, 14) });
        await Until(() => model.Price == "26.25 SAR");
        Assert.Equal(("Saved about 7.50 SAR", "26.25 SAR"), (model.ReusedNote, Assert.Single(model.Lines).Price));
        Assert.Contains("26.25 SAR", model.ChatNote);
        Assert.EndsWith("26.25 SAR", model.Highest);
        Assert.Equal("26.25 SAR", Assert.Single(model.SinceReset, l => l.Name.Contains("work")).Price);
        Assert.Contains("26.25 SAR", model.Year!.Single(d => d.Sum.Replies > 0).ToString());
        Assert.EndsWith(",7,no,,,,,\r\n", await model.ExportAsync());
        Assert.Contains("shown in SAR at the rate you typed on 14 May 2030: 1 US dollar is 3.75 SAR.", model.About);
        Assert.DoesNotContain("$", $"{model.Change}{model.Price}{model.About}{string.Concat(model.Bars)}{string.Concat(model.Lines)}");
    }

    [Fact]
    public async Task A_picture_says_when_an_account_is_missing_from_it()
    {
        var backend = new FakeBackend { TokenProblem = new IOException() };
        backend.Tokens["default"] = backend.Tokens["work"] = [Used(Now, 1000)];
        var model = new TokensModel(backend, () => backend.Accounts().Where(a => a.Provider == Provider.Claude).ToList(), () => Now, default);
        async Task<string> Note() => (await model.RecapAsync(model.RecapPeriods()[0]))!.Card(false, false, false).Note;
        await model.CountAsync();
        Assert.Equal((true, "Some records couldn’t be read, so tokens may be missing."), (model.CanPicture, await Note()));
        // The one that was read has all of its tokens.
        model.Account = model.AccountChoices.First(a => a.Value == "Claude: Default").Key;
        await model.CloseChatAsync();
        Assert.Equal("Counts only one account.", await Note());
        model.Account = model.AccountChoices[0].Key;
        backend.TokenProblem = null;
        await model.CountAsync();
        Assert.Equal("", await Note());
    }

    [Fact]
    public async Task Own_prices_that_cannot_be_read_are_said_and_never_replaced()
    {
        var own = new TokenChoices { Prices = new Dictionary<string, OwnPrice> { ["claude-opus-5-6"] = new(1, 1, 1, 1, 1) } };
        var backend = new FakeBackend { Choices = own, ChoicesProblem = new GraftException("It can't be read.") };
        backend.Tokens["work"] = [Used(Now, 1_000_000)];
        var model = new TokensModel(backend, () => backend.Accounts().Where(a => a.Provider == Provider.Claude).ToList(), () => Now, default);
        const string problem = "It can't be read. Until then, list prices and US dollars are used, new chats aren’t counted and folders you added may be missing.";
        await model.CountAsync();
        // It may say that nothing is to be counted.
        Assert.Equal((problem, 0, ""), (model.Problem, backend.Counts.Count, model.State));
        backend.ChoicesProblem = null;
        await model.CountAsync();
        backend.ChoicesProblem = new GraftException("It can't be read.");
        await model.CountAsync();
        Assert.Equal((problem, "$20.00", 1), (model.Problem, model.Price, backend.Counts.Count(c => c == "work")));
        Assert.Equal("It can't be read.", model.Save(_ => new()));
        Assert.Same(own, backend.Choices);
        // It doesn't hide that a period is empty.
        model.Period = Period.Own;
        model.OwnFrom = model.OwnTo = Now.LocalDateTime.Date.AddDays(-9);
        await model.CloseChatAsync();
        Assert.True(model.IsEmpty);
        model.Period = Period.Month;

        // What the window says goes with the prices in use, also between two counts.
        var said = 0;
        model.PropertyChanged += (_, e) => said += e.PropertyName == nameof(model.Problem) ? 1 : 0;
        backend.ChoicesProblem = null;
        await model.LookAtChoicesAsync();
        Assert.Equal(("", "$1.00", 1), (model.Problem, model.Price, said));
        backend.ChoicesProblem = new GraftException("It can't be read.");
        await model.LookAtChoicesAsync();
        await model.LookAtChoicesAsync();
        Assert.Equal((problem, "$20.00", 2), (model.Problem, model.Price, said));

        // A change is made to what is saved, not to the empty choices that are left after a read that failed.
        backend.ChoicesProblem = null;
        Assert.Equal("", model.Save(now => now with { SameAs = new Dictionary<string, string> { ["in-house"] = "gpt-6-sol" } }));
        await model.CloseChatAsync();
        Assert.Equal((own.Prices, "gpt-6-sol", "", "$1.00"), (backend.Choices.Prices, backend.Choices.SameAs["in-house"], model.Problem, model.Price));
    }

    [Theory]
    [InlineData(0, "0.00 IDR")]
    [InlineData(1e-7, "<0.01 IDR")]
    [InlineData(-0.001, "-16.00 IDR")]
    [InlineData(0.5, "8,000 IDR")]
    [InlineData(62.4, "998,400 IDR")]
    [InlineData(190.64, "3.05 M IDR")]
    public void A_cost_in_another_currency_stays_short(double dollars, string text) =>
        Assert.Equal(text, Wording.Cost(dollars, new() { Currency = "IDR", Rate = 16_000 }, new("en-GB")));

    [Theory]
    [InlineData("en-US", "2.50", 2.5)]
    [InlineData("en-US", "2,50", null)]
    [InlineData("en-US", "1,000", null)]
    [InlineData("de-DE", " 2,50 ", 2.5)]
    [InlineData("de-DE", "2.50", null)]
    [InlineData("fr-FR", "2.50", 2.5)]
    [InlineData("en-US", "-1", null)]
    [InlineData("en-US", "1e5", null)]
    [InlineData("en-US", "", null)]
    public void A_typed_number_is_never_read_as_another_one(string culture, string text, double? number) =>
        Assert.Equal(number, Wording.Number(text, new(culture)));

    private static Subscription Plan(FakeBackend backend, string account, Money? price, string name = "Pro", Every every = Every.Month) =>
        new(Guid.NewGuid(), name, price, every, DateOnly.FromDateTime(Now.DateTime).AddDays(5)) { Account = MainModel.LinkTo(backend.Accounts().First(a => a.Name == account && a.Provider == Provider.Claude)) };

    [Fact]
    public async Task The_last_30_days_are_compared_with_the_plan_price_whatever_the_period_and_filter()
    {
        var backend = new FakeBackend();
        // $20 for a million.
        backend.Tokens["work"] = [Used(Now.AddDays(-40), 9_000_000), Used(Now.AddDays(-20), 2_000_000), Used(Now, 105_000, project: @"C:\work\other")];
        backend.Tokens["default"] = [Used(Now, 1000)];
        var ended = Plan(backend, "work", new(500, "USD"), "Old") with { Renews = false, Next = DateOnly.FromDateTime(Now.DateTime).AddDays(-1) };
        // Another account was in that folder before.
        var other = Plan(backend, "default", new(5, "USD"));
        other = other with { Account = other.Account! with { Created = Now } };
        // It ends later, so it is still paid.
        backend.Subscriptions = [Plan(backend, "work", new(20, "USD")) with { Renews = false }, ended, other, Plan(backend, "work", new(99, "USD")) with { Account = null }];
        var clock = new Clock();
        var main = new MainModel(backend, () => clock.Now);
        await main.LoadAsync();
        var model = main.Tokens();
        model.Period = Period.Today;
        await model.CountAsync();
        Assert.Equal([new("Claude: work", "210% of the plan price", "Estimated API price: $42.10. Pro: $20.00 a month.") { Times = 2.1, Scale = 2.5 }], model.Plans);
        Assert.StartsWith("No price in your list for Claude: Default. ", model.PlansNote);
        model.Projects.Single(p => p.Name == "other").IsChosen = true;
        await Until(() => model.Total == "105 K");
        Assert.StartsWith("Estimated API price: $42.10.", model.Plans.Single().Detail);
        model.Account = "Claude/";
        await Until(() => model.Plans.Count == 0);
        Assert.True(model.HasPlans);

        // A price that was changed shows when the window is used again.
        model.Account = "";
        await Until(() => model.Plans.Count == 1);
        await main.Subscriptions.SaveAsync(backend.Subscriptions[0] with { Price = new(840, "USD"), Every = Every.Year });
        await model.LookAgainAsync();
        Assert.Equal(("60% of the plan price", "Estimated API price: $42.10. Pro: $70.00 a month, paid by the year."), (model.Plans.Single().Result, model.Plans.Single().Detail));
        clock.Now = Now.AddDays(11);
        await model.LookAgainAsync();
        Assert.Empty(model.Plans);

        backend.SubscriptionsProblem = new GraftException("It can't be read.");
        await main.Subscriptions.LoadAsync();
        await model.LookAgainAsync();
        Assert.Equal("It can't be read.", model.PlansNote);
    }

    [Fact]
    public async Task A_comparison_says_at_least_when_something_may_be_missing()
    {
        var backend = new FakeBackend { Whole = Now.AddDays(-3) };
        backend.Tokens["work"] = [Used(Now, 1_000_000)];
        backend.Subscriptions = [Plan(backend, "work", new(20, "USD"))];
        var model = await Counted(backend, Now);
        Assert.Equal([new("Claude: work", "At least 100% of the plan price", "Estimated API price: at least $20.00. Pro: $20.00 a month. Some chats may be missing.") { Times = 1, Scale = 1.5 }], model.Plans);
        backend.Whole = default;
        await model.CountAsync();
        Assert.Equal("100% of the plan price", model.Plans.Single().Result);
        backend.TokenProblem = new IOException("no");
        await model.CountAsync();
        Assert.StartsWith("At least ", model.Plans.Single().Result);
    }

    [Theory]
    // The plan's own currency is used, and the typed rate only where it is known.
    [InlineData("EUR", "100% of the plan price", "Estimated API price: 20.00 EUR. A: 20.00 EUR a month.", "20 EUR")]
    [InlineData("EUR", "200% of the plan price", "Estimated API price: $40.00. A: $20.00 a month.", "20 USD")]
    [InlineData("EUR", "", "Estimated API price: 20.00 EUR. A: 20.00 GBP a month. To compare them, choose GBP under More > Prices and currency.", "20 GBP")]
    [InlineData("USD", "", "Estimated API price: $40.00. A: 20.00 EUR a month. To compare them, choose EUR under More > Prices and currency.", "20 EUR")]
    [InlineData("EUR", "", "Estimated API price: 20.00 EUR. A: $20.00 a month. B: 10.00 EUR a month. The prices are in different currencies, so they aren’t added up or compared.", "20 USD", "10 EUR")]
    [InlineData("USD", "133% of the plan price", "Estimated API price: $40.00. A: $20.00 a month. B: $10.00 a month. Together: $30.00 a month.", "20 USD", "10 USD")]
    [InlineData("USD", "", "Estimated API price: $40.00. A: $20.00 a month. B has no price, so nothing is compared.", "20 USD", "")]
    [InlineData("USD", "", "Estimated API price: $40.00. A: $0.00 a month.", "0 USD")]
    [InlineData("USD", "Less than 1% of the plan price", "Estimated API price: $40.00. A: $9,000.00 a month.", "9000 USD")]
    public void Only_amounts_in_one_currency_are_compared(string currency, string result, string detail, params string[] plans)
    {
        var list = plans.Select((p, i) => new Subscription(Guid.NewGuid(), $"{(char)('A' + i)}", p.Split(' ') is [var amount, var code] ? new(decimal.Parse(amount), code) : null, Every.Month, default)).ToList();
        var prices = new PriceTable(new() { Currency = currency, Rate = 0.5 });
        // The bar says the same as the text.
        double? times = result.Length == 0 ? null : result.StartsWith("Less") ? 0.004444 : double.Parse(result.Split('%')[0]) / 100;
        Assert.Equal(new PlanLine("x", result, detail) { Times = times }, PlanValue.Of("x", list, TokenSum.Of([Used(Now, 2_000_000)], prices), mayMiss: false, prices));
        Assert.Null(PlanValue.Of("x", [list[0] with { Price = null }], TokenSum.Of([], prices), false, prices));
    }

    [Fact]
    public void Tokens_without_a_known_price_are_never_compared_as_nothing()
    {
        var prices = new PriceTable(new());
        List<Subscription> plans = [new(Guid.NewGuid(), "A", new(20, "USD"), Every.Month, default)];
        PlanLine Of(params TokenUse[] uses) => PlanValue.Of("x", plans, TokenSum.Of(uses, prices), false, prices)!;
        Assert.Equal(("", "The models used have no known price. A: $20.00 a month."), (Of(Used(Now, 5, "someone-else")).Result, Of(Used(Now, 5, "someone-else")).Detail));
        Assert.Equal(("At least 200% of the plan price", "Estimated API price: at least $40.00. A: $20.00 a month. Some models have no known price."),
            (Of(Used(Now, 5, "someone-else"), Used(Now, 2_000_000)).Result, Of(Used(Now, 5, "someone-else"), Used(Now, 2_000_000)).Detail));
        Assert.Equal("0% of the plan price", Of().Result);
    }

    [Fact]
    public async Task An_account_removed_while_tokens_are_counted_is_left_out()
    {
        var backend = new FakeBackend();
        backend.Tokens["work"] = [Used(Now, 1000)];
        var work = backend.Accounts().First(a => a.Name == "work");
        var looks = 0;
        var model = new TokensModel(backend, () => ++looks < 4 ? [work] : [], () => Now, default);
        await model.CountAsync();
        Assert.False(model.HasUse);
        Assert.Equal(["work"], backend.Counts);
    }

    [Fact]
    public async Task A_count_of_an_account_that_is_gone_gives_nothing_also_when_it_failed()
    {
        var backend = new FakeBackend();
        var work = backend.Accounts().First(a => a.Name == "work");
        Task<TokenCount?> Count(bool listed) => backend.CountWhileListedAsync(work, () => listed, again: false, new Progress<double>(), default);
        Assert.NotNull(await Count(listed: true));
        Assert.Null(await Count(listed: false));
        backend.TokenProblem = new IOException("no");
        await Assert.ThrowsAsync<IOException>(() => Count(listed: true));
        Assert.Null(await Count(listed: false));
        // Its file may still be somebody's, which only the saved list can tell.
        Assert.Empty(backend.Forgotten);
    }

    [Fact]
    public async Task Records_that_cannot_be_read_leave_the_other_accounts_counted()
    {
        var backend = new FakeBackend { TokenProblem = new IOException("no") };
        backend.Tokens["new"] = [Used(Now, 1000)];
        var model = await Counted(backend, Now, Period.All);
        Assert.Contains("Claude: work", model.Problem);
        Assert.True(model.HasUse && model.CanCount);
        backend.TokenProblem = null;
        await model.CountAsync(again: true);
        Assert.Equal("", model.Problem);
        Assert.Contains("work", backend.Forgotten);
        model.Close();
        await model.CountAsync();
        Assert.True(model.CanCount);
    }

    [Fact]
    public async Task A_period_without_tokens_says_so_and_can_be_left()
    {
        var backend = new FakeBackend();
        backend.Tokens["work"] = [Used(Now.AddDays(-400), 1000)];
        var model = await Counted(backend, Now, Period.Today);
        Assert.True(model.IsEmpty);
        model.Period = Period.All;
        await Until(() => model.HasUse);
        Assert.InRange(model.Bars.Count, 13, 15);
        Assert.False(model.IsEmpty);
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(999, "999")]
    [InlineData(1000, "1 K")]
    [InlineData(12_345, "12.3 K")]
    [InlineData(999_499, "999 K")]
    [InlineData(999_500, "1 M")]
    [InlineData(26_850_280_355, "26.9 B")]
    public void Large_counts_are_short(long count, string expected) => Assert.Equal(expected, Wording.Tokens(count, British));

    [Fact]
    public void Small_and_large_prices_are_readable()
    {
        Assert.Equal(["$0.00", "<$0.01", "$1.50", "$12,865"], new[] { 0, 0.001, 1.5, 12_864.89 }.Select(d => Wording.Dollars(d, British)));
    }

    [Fact]
    public async Task The_tray_menu_lists_accounts_by_app_with_their_lowest_limit()
    {
        var (model, _, _) = await Loaded();
        using var menu = new System.Windows.Forms.ContextMenuStrip();
        Tray.Fill(menu.Items, model, () => { }, () => { });
        var items = menu.Items.Cast<System.Windows.Forms.ToolStripItem>().Select(i => i.Text!.Trim()).Where(t => t.Length > 0);
        Assert.Equal(["Show OmniGraft", "Mini window", "Hide names and emails", "Claude", "Default", "work: 6% left", "new", "Refresh", "Start with Windows", "Check for updates", "Quit"], items);
        Assert.False(Assert.Single(menu.Items.Cast<System.Windows.Forms.ToolStripItem>(), i => i.Text == "Claude").Enabled);
    }

    [Fact]
    public async Task Only_open_extra_ChatGPT_accounts_get_an_icon_of_their_own()
    {
        var (model, _, _) = await Loaded();
        var polls = 0;
        model.Polled += () => polls++;
        await model.PollAsync();
        Assert.Equal(1, polls);
        AccountRow Made(Provider provider, string name, bool open) =>
            new(new Account { Provider = provider, Name = name, DataDir = @"X:\" + name, HomeDir = @"X:\h" }, true) { IsOpen = open };
        var wanted = Made(Provider.ChatGpt, "one", true);
        AccountRow[] rows = [wanted, Made(Provider.ChatGpt, "two", false), Made(Provider.Claude, "three", true),
            new(Account.Default(Provider.ChatGpt), true) { IsOpen = true }];
        Assert.Same(wanted, Assert.Single(AccountTray.Wanted(rows)));
    }

    /// A missing theme colour fails silently, and high contrast can't be tried here without changing Windows.
    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    [InlineData("HC")]
    public void Every_theme_has_the_colours_the_window_uses(string theme)
    {
        _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
        _ = System.Windows.Application.ResourceAssembly;
        var colours = new System.Windows.ResourceDictionary
        {
            Source = new Uri($"/PresentationFramework.Fluent;component/Themes/Fluent.{theme}.xaml", UriKind.Relative),
        };
        var used = Directory.GetFiles(AppSource(), "*.xaml")
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), @"\{DynamicResource (\w+)\}"))
            .Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.NotEmpty(used);
        used.Add("SolidBackgroundFillColorBaseBrush");
        // The app brings its own for these.
        AppColours.Dress(colours, theme == "Dark", theme == "HC");
        Assert.DoesNotContain(used, key => !colours.Contains(key));
    }

    internal static string AppSource([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "OmniGraft.App");
}
