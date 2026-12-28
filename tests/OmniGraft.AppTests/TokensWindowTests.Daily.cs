using System.Globalization;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public partial class TokensWindowTests
{
    private static readonly TimeSpan OneWeek = TimeSpan.FromDays(7);

    [Fact]
    public void Today_s_share_is_said_in_words()
    {
        // Noon here, so that no time zone makes it another day.
        var now = new DateTimeOffset(new DateTime(2026, 3, 11, 12, 0, 0));
        var limit = new Limit("Weekly", 60, now.AddDays(3), OneWeek);
        string Said(DailyShare its, Settings? settings = null, Limit? of = null) => DailyText.Of(its, of ?? limit, settings ?? new(), now);
        var weekend = new Settings { DaysOff = [DayOfWeek.Sunday, DayOfWeek.Saturday] };
        var dates = CultureInfo.CurrentCulture.DateTimeFormat;

        Assert.Equal("12% of the limit can still be used today, so that it lasts until the reset. The share is 20%, and 8% was used today.", Said(new(ShareKind.Share, 20, 8, 12, 20)));
        Assert.Equal("20% of the limit can still be used today, so that it lasts until the reset. The share is 20%, and nothing was used today.", Said(new(ShareKind.Share, 20, 0, 20, 20)));
        Assert.Equal("Today’s share is used. Each whole working day after today can use 15%. The share is 20%, and 30% was used today.", Said(new(ShareKind.Share, 20, 30, 0, 15)));
        var time = ClockTime.Text(now.AddHours(-3));
        Assert.EndsWith($"The share is 20%, and 8% was used since {time}. What was used before that isn’t known.", Said(new(ShareKind.Share, 20, 8, 12, 20, now.AddHours(-3))));
        Assert.EndsWith($"reset. What was used today before {time} isn’t known.", Said(new(ShareKind.Share, 20, 0, 20, 20, now.AddHours(-3))));

        Assert.Equal("All that is left, as the limit resets today.", Said(new(ShareKind.All), weekend, limit with { Resets = now.AddHours(1) }));
        Assert.StartsWith("All that is left, as no other working day comes before the reset. Days off: ", Said(new(ShareKind.All), weekend));
        Assert.StartsWith("A day off. Each whole working day until the reset can use 15%. Days off: ", Said(new(ShareKind.DayOff, Later: 15), weekend));
        Assert.StartsWith("A day off, and no working day comes before the reset.", Said(new(ShareKind.NoWorkingDay), weekend));
        Assert.Equal("Nothing is left until the reset.", Said(new(ShareKind.UsedUp)));
        Assert.Equal("Not known, as the service doesn’t say when the limit resets.", Said(new(ShareKind.NoReset)));
        Assert.Equal("Not known yet, as the limit starts when it is used.", Said(new(ShareKind.NoReset), of: limit with { Remaining = 100 }));
        Assert.Equal("Not known, as the figures are old.", Said(new(ShareKind.Old)));
        Assert.Equal("Not known yet, as nothing was read today.", Said(new(ShareKind.Unread)));
        // What was used is rounded up and what is left down, but not for the tiny errors of the computer.
        Assert.Equal("11% of the limit can still be used today, so that it lasts until the reset. The share is 20%, and 9% was used today.", Said(new(ShareKind.Share, 20.5, 8.7, 11.8, 20)));
        Assert.EndsWith("and 5% was used today.", Said(new(ShareKind.Share, 20, 5.000000000000007, 15, 20)));
        Assert.EndsWith("and <1% was used today.", Said(new(ShareKind.Share, 20, 0.4, 19.6, 20)));
        // In the order of the week here.
        Assert.Equal(dates.FirstDayOfWeek == DayOfWeek.Sunday ? DayOfWeek.Sunday : DayOfWeek.Saturday,
            Enum.GetValues<DayOfWeek>().First(d => DailyText.Names(weekend.DaysOff).StartsWith(dates.GetDayName(d), StringComparison.Ordinal)));
    }

    [Fact]
    public void A_limit_in_detail_has_today_s_share_beside_its_pace() => OnWindowThread(async () =>
    {
        var (backend, clock) = (new FakeBackend { Left = 42 }, new Clock());
        backend.Limits["work"] = [new("5-hour", 42, clock.Now.AddHours(3), TimeSpan.FromHours(5)), new("Weekly", 60, clock.Now.AddDays(3), OneWeek)];
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        var row = model.Rows.Single(r => r.Name == "work");
        List<DetailLine> About(string name, IReadOnlyList<LimitReading>? past = null) =>
            row.Chosen.Where(l => l.Limit.Name == name).SelectMany(l => LimitDetail.Lines(row, l.Limit, l.Label, model.Settings, clock.Now, past)).ToList();
        // Nothing until the history is there, and never for a limit that resets several times a day.
        Assert.DoesNotContain(About("Weekly"), l => l.Name == "Today");
        Assert.DoesNotContain(About("5-hour", []), l => l.Name == "Today");
        var past = await model.HistoryAsync(row);
        var weekly = About("Weekly", past).Select(l => l.Name).ToList();
        Assert.Equal(weekly.IndexOf("Pace") + 1, weekly.IndexOf("Today"));
        Assert.DoesNotContain("days off", About("Weekly", past).Single(l => l.Name == "Pace").Value);

        // The pace says that it goes by other days than the share.
        model.SetWorksOn(clock.Now.AddDays(1).DayOfWeek, false);
        Assert.EndsWith("This counts days off too.", About("Weekly", past).Single(l => l.Name == "Pace").Value);
        Assert.DoesNotContain("days off", About("5-hour", past).Single(l => l.Name == "Pace").Value);
        Assert.Contains("Days off: ", About("Weekly", past).Single(l => l.Name == "Today").Value);

        row.UsageFailed = true;
        Assert.Equal("Not known, as the figures are old.", About("Weekly", past).Single(l => l.Name == "Today").Value);
        row.UsageFailed = false;

        var window = new LimitWindow(null, model, row, "Weekly") { Left = -20_000, Top = 0, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, ShowActivated = false };
        window.Show();
        var lines = (ItemsControl)window.FindName("Lines");
        for (var i = 0; i < 100 && !lines.Items.Cast<DetailLine>().Any(l => l.Name == "Today"); i++) await Task.Delay(20);
        Assert.Contains(lines.Items.Cast<DetailLine>(), l => l.Name == "Today" && l.Value.Contains("Days off: "));
        window.Close();
    });

    [Fact]
    public void Working_days_are_chosen_one_by_one_and_one_stays() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var model = new MainModel(backend);
        await model.LoadAsync();
        var box = new WorkDaysBox { DataContext = model };
        var window = new System.Windows.Window { Content = box, Left = -20_000, Top = 0, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, ShowActivated = false, SizeToContent = System.Windows.SizeToContent.WidthAndHeight };
        window.Show();
        var days = ((Panel)box.FindName("Days")).Children.Cast<CheckBox>().ToList();
        Assert.Equal((7, CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek), (days.Count, (DayOfWeek)days[0].Tag));
        Assert.All(days, d => Assert.True(d.IsChecked));
        void Press(CheckBox day) { day.IsChecked = !day.IsChecked; day.RaiseEvent(new(ButtonBase.ClickEvent)); }
        foreach (var day in days.Take(5)) Press(day);
        Assert.True(days[5].IsEnabled);
        Press(days[5]);
        Assert.Equal((6, true, false), (model.Settings.DaysOff.Count, days[6].IsChecked, days[6].IsEnabled));
        // Also when it is asked some other way.
        model.SetWorksOn((DayOfWeek)days[6].Tag, false);
        Assert.True(model.WorksOn((DayOfWeek)days[6].Tag));
        Press(days[0]);
        Assert.True(days[6].IsEnabled && model.WorksOn((DayOfWeek)days[0].Tag));
        window.Close();
    });

    [Fact]
    public void Days_off_that_are_partly_wrong_cost_only_what_is_wrong()
    {
        // The command and the window read them alike.
        foreach (var days in new[] { """[6,"x"]""", "[6,9,null,6]", "[0,1,2,3,4,5,6]", "[9]", "7", "[]" })
        {
            System.Text.Json.Nodes.JsonObject file() => new() { ["DaysOff"] = System.Text.Json.Nodes.JsonNode.Parse(days) };
            Assert.Equal(DailyShare.DaysOffIn(file()), OmniGraft.App.Settings.From(file()).DaysOff);
        }
        Assert.Equal([DayOfWeek.Saturday], OmniGraft.App.Settings.From(new() { ["DaysOff"] = new System.Text.Json.Nodes.JsonArray(6, "x") }).DaysOff);

        // A backup in which they are wrong leaves those of now, and one without any brings every day back.
        var mine = new Settings { DaysOff = [DayOfWeek.Sunday, DayOfWeek.Saturday] };
        List<DayOfWeek> After(string days) => SettingsBackup.Restored(mine, new() { ["DaysOff"] = System.Text.Json.Nodes.JsonNode.Parse(days) }, []).DaysOff;
        Assert.Equal(mine.DaysOff, After("[9]"));
        Assert.Equal(mine.DaysOff, After("[0,1,2,3,4,5,6]"));
        Assert.Equal([DayOfWeek.Friday], After("[5]"));
        Assert.Empty(After("[]"));
    }

    [Fact]
    public void Days_off_are_in_a_backup_with_the_limits()
    {
        var mine = new Settings { DaysOff = [DayOfWeek.Friday, DayOfWeek.Saturday] };
        var its = SettingsBackup.Restored(new(), SettingsBackup.Of(mine, []), []);
        Assert.Equal(mine.DaysOff, its.DaysOff);
        var change = Assert.Single(SettingsBackup.Changes(new(), its));
        Assert.Equal(("Limits", "Working days", $"Every day → {DailyText.Names([DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday])}"), (change.Group, change.Name, change.Text));
        // It goes along to other PCs too, just as it is.
        Assert.Equal(mine.DaysOff, SyncGroups.With(new(), "DaysOff", new System.Text.Json.Nodes.JsonArray(5, 6))!.DaysOff);
        // The command reads the same file.
        Assert.Equal(mine.DaysOff, DailyShare.DaysOffIn(mine.ToJson()));
        Assert.Empty(OmniGraft.App.Settings.From(new() { ["DaysOff"] = new System.Text.Json.Nodes.JsonArray(0, 1, 2, 3, 4, 5, 6) }).DaysOff);
    }
}
