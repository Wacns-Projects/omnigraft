using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class LimitHistoryTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly Account Claude = Account.Default(Provider.Claude);
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    private readonly LimitHistory history;
    public LimitHistoryTests() => history = new(root);
    public void Dispose() => Directory.Delete(root, true);

    private static LimitReading Reading(double hours, double left, double? resets = 5, string? who = "A", string? source = "app", string name = "5-hour") =>
        new(Now.AddHours(hours), name, left, resets is { } r ? Now.AddHours(r) : null, source, who);
    private double[] Kept(Account? account = null) => history.Load(account ?? Claude).Select(r => r.Left).ToArray();

    [Fact]
    public void Only_a_change_is_written_and_a_sign_of_life_once_an_hour()
    {
        history.Add(Claude, [Reading(0, 80)]);
        // The same reset can move by some seconds.
        history.Add(Claude, [Reading(0.1, 80.9, 5.001)]);
        history.Add(Claude, [Reading(0.2, 70)]);
        history.Add(Claude, [Reading(0.9, 70)]);
        history.Add(Claude, [Reading(1.3, 70)]);
        // A new window can start with as much left.
        history.Add(Claude, [Reading(1.4, 70, 9)]);
        Assert.Equal([80, 70, 70, 70], Kept());
        // Another run goes by what the file says.
        new LimitHistory(root).Add(Claude, [Reading(1.5, 70, 9)]);
        Assert.Equal(4, Kept().Length);
    }

    [Fact]
    public void The_first_reading_of_a_day_is_kept_also_when_nothing_changed()
    {
        // Midnight on the clock of this PC. It shows what was left when the day began.
        var midnight = new DateTimeOffset(new DateTime(2026, 12, 22, 0, 0, 0, DateTimeKind.Local));
        LimitReading At(double minutes) => new(midnight.AddMinutes(minutes), "Weekly", 60, midnight.AddDays(3), "app", "A");
        foreach (var minutes in new[] { -20.0, -10, 0, 10, 20 }) history.Add(Claude, [At(minutes)]);
        // Another run goes by the file.
        new LimitHistory(root).Add(Claude, [At(30)]);
        Assert.Equal([-20, 0], history.Load(Claude).Select(r => (r.At - midnight).TotalMinutes));
        // One span, as nothing was given back.
        Assert.Single(LimitHistory.Spans(history.Load(Claude)));
    }

    [Fact]
    public void A_new_plan_is_written_though_the_figure_is_the_same_and_none_is_left_out()
    {
        history.Add(Claude, [Reading(0, 50)]);
        Assert.DoesNotContain("Plan", File.ReadAllText(history.PathOf(Claude)), StringComparison.OrdinalIgnoreCase);
        history.Add(Claude, [Reading(0.1, 50) with { Plan = "Pro" }]);
        history.Add(Claude, [Reading(0.2, 50) with { Plan = "Pro" }]);
        // It wasn't told this time.
        history.Add(Claude, [Reading(0.25, 50)]);
        history.Add(Claude, [Reading(0.3, 50) with { Plan = "Max" }]);
        Assert.Equal([null, "Pro", "Max"], new LimitHistory(root).Load(Claude).Select(r => r.Plan));
        // How many saved resets there are gets a line of its own when it changes, and nothing without any.
        Assert.DoesNotContain("Saved", File.ReadAllText(history.PathOf(Claude)));
        foreach (var saved in new int?[] { 2, 2, 1, null }) history.Add(Claude, [Reading(0.4, 50) with { Plan = "Max", Saved = saved }]);
        Assert.Equal([2, 1, null], new LimitHistory(root).Load(Claude).TakeLast(3).Select(r => r.Saved));
    }

    [Fact]
    public void The_same_figure_of_another_person_or_sign_in_is_kept_apart()
    {
        history.Add(Claude, [Reading(0, 50, who: "A")]);
        history.Add(Claude, [Reading(0.1, 50, who: "B")]);
        history.Add(Claude, [Reading(0.2, 50, who: null, source: "command")]);
        history.Add(Claude, [Reading(0.3, 50, who: "A")]);
        Assert.Equal(["A", "B", null], history.Load(Claude).Select(r => r.Who));
        Assert.Equal(["app", "app", "command"], history.Load(Claude).Select(r => r.Source));
    }

    [Fact]
    public void Next_to_nothing_left_is_not_nothing()
    {
        history.Add(Claude, [Reading(0, 0.01)]);
        history.Add(Claude, [Reading(0.1, 0)]);
        Assert.Equal([0.1, 0], Kept());
    }

    [Fact]
    public void What_is_shown_as_another_figure_is_kept()
    {
        // Shown as 80%, 79%, 79%, 1%, <1% and none.
        foreach (var (left, i) in new[] { 80, 79.96, 79.1, 1, 0.6, 0 }.Select((l, i) => (l, i))) history.Add(Claude, [Reading(i / 10d, left)]);
        Assert.Equal([80, 79.9, 1, 0.6, 0], Kept());
    }

    [Fact]
    public void Old_lines_go_without_a_new_reading()
    {
        history.Trim(Claude, Now);
        Assert.False(File.Exists(history.PathOf(Claude)));
        history.Add(Claude, [Reading(0, 50), Reading(24, 40)]);
        history.Trim(Claude, Now.AddDays(90.5));
        Assert.Equal([40], Kept());
        history.Trim(Claude, Now.AddDays(92));
        Assert.Equal(0, new FileInfo(history.PathOf(Claude)).Length);
    }

    [Fact]
    public void Old_and_damaged_lines_go_and_cost_only_themselves()
    {
        history.Add(Claude, [Reading(-24 * 95, 10), Reading(-24 * 80, 20)]);
        var file = history.PathOf(Claude);
        // Cut off, as after a power cut.
        File.AppendAllText(file, "null\n{ \"Name\": \"x\", \"Left\": 900 }\n{ oops");
        Assert.Equal([10, 20], Kept());
        history.Add(Claude, [Reading(0, 30)]);
        Assert.Equal([20, 30], Kept());
        Assert.Equal(2, File.ReadAllLines(file).Length);
        // Also when it runs for weeks.
        history.Add(Claude, [Reading(24 * 15, 40, null)]);
        Assert.Equal([30, 40], Kept());
    }

    [Fact]
    public void Clearing_erases_everybody_and_starts_afresh()
    {
        history.Forget(Claude);
        history.Add(Claude, [Reading(0, 50), Reading(0, 50, who: "B")]);
        history.Forget(Claude);
        Assert.False(File.Exists(history.PathOf(Claude)));
        history.Add(Claude, [Reading(0.1, 50)]);
        Assert.Single(Kept());
    }

    [Fact]
    public void Signing_out_drops_only_the_readings_that_name_nobody()
    {
        history.ForgetUnknown(Claude, Now);
        history.Add(Claude, [Reading(0, 50), Reading(0, 60, who: null), Reading(0, 70, who: null, source: "command")]);
        history.ForgetUnknown(Claude, Now, "command");
        Assert.Equal([50, 60], Kept());
        history.ForgetUnknown(Claude, Now);
        Assert.Equal([50], Kept());
        // The figure of whoever comes next is a first one.
        history.Add(Claude, [Reading(0.1, 60, who: null)]);
        Assert.Equal([50, 60], Kept());
    }

    [Fact]
    public void The_history_goes_with_the_account_and_a_late_reading_does_not_bring_it_back()
    {
        var store = new AccountStore(root);
        void Late(Account account) => store.WhileListed(account, () => history.Add(account, [Reading(0, 50)]));
        var added = store.Add(Provider.Claude, "gone");
        Late(added);
        Assert.Single(Kept(added));
        store.Rename(Provider.Claude, "gone", "still");
        Late(added);
        Assert.Single(Kept(added));
        store.Remove(Provider.Claude, "still", deleteData: false);
        // Its folder is still there.
        Late(added);
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "history")));

        // An imported folder can come back as another account.
        var folder = Directory.CreateDirectory(Path.Combine(root, "elsewhere")).FullName;
        var first = store.Import(Provider.Claude, "side", folder);
        Late(first);
        store.Remove(Provider.Claude, "side", deleteData: false);
        var second = store.Import(Provider.Claude, "side", folder);
        Late(first with { Created = first.Created.AddSeconds(-1) });
        Assert.Empty(Kept(second));
        Late(second);
        Assert.Single(Kept(second));
        // The app's own account is in no list.
        Late(Claude);
        Assert.Single(Kept());
    }

    [Fact]
    public void Resets_are_found_when_due_when_early_and_not_when_the_time_only_moves()
    {
        static LimitSpan[] Spans(params LimitReading[] readings) => [.. LimitHistory.Spans(readings)];
        Assert.Empty(Spans());
        // At the known time, even if as much was used since.
        var due = Spans(Reading(3, 40), Reading(4, 20), Reading(6, 20, 10));
        Assert.Equal([Now.AddHours(5), null], due.Select(s => s.Reset));
        Assert.Equal((Now.AddHours(3), Now.AddHours(4), 20d, Now.AddHours(4)), (due[0].From, due[0].To, due[0].Least, due[0].LeastAt));
        // Before its time, or without one.
        Assert.Equal([Now.AddHours(2), null], Spans(Reading(1, 40), Reading(2, 100, 7)).Select(s => s.Reset));
        Assert.Equal([Now.AddHours(2), null], Spans(Reading(1, 40, null), Reading(2, 90, null)).Select(s => s.Reset));
        // A few seconds, a rounding difference and a limit nobody used are none.
        Assert.Single(Spans(Reading(1, 40), Reading(2, 42, 5.01)));
        Assert.Single(Spans(Reading(1, 100, 2), Reading(3, 100, 4)));
        // The service can be late to say so, and it is still one reset.
        Assert.Equal(2, Spans(Reading(4, 40), Reading(5.01, 40), Reading(5.1, 38), Reading(5.2, 38, 10)).Length);
        // The old figures are not the least of the time after it.
        var late = Spans(Reading(4, 40), Reading(5.01, 40), Reading(5.02, 40, 5.001), Reading(5.1, 100, 10), Reading(5.2, 95, 10));
        Assert.Equal([(Now.AddHours(5), 40d), (null, 95d)], late.Select(s => (s.Reset, s.Least)));
        Assert.Equal(Now.AddHours(5.1), late[1].From);
        // One that comes early in the next window is another reset.
        Assert.Equal([Now.AddHours(5), Now.AddHours(7), null], Spans(Reading(4, 40), Reading(6, 50, 10), Reading(7, 100, 12)).Select(s => s.Reset));
    }

    [Fact]
    public void The_exported_file_names_no_account_and_can_not_run_a_formula()
    {
        var text = LimitHistory.Csv(Claude with { Name = "secret-name" }, [Reading(0, 41.5, name: "=1+1"), Reading(1, 7, null, name: "a, b")]);
        var lines = text.Split("\r\n");
        static string Time(double hours) => Now.AddHours(hours).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        Assert.Equal(["time,app,limit,percent_left,resets", $"{Time(0)},Claude,'=1+1,41.5,{Time(5)}", $"{Time(1)},Claude,\"a, b\",7,", ""], lines);
        Assert.DoesNotContain("secret", text);
    }

    [Fact]
    public void A_line_holds_times_a_name_a_percentage_and_marks()
    {
        history.Add(Claude, [Reading(0, 41)]);
        Assert.Equal("""{"At":"2026-12-22T12:00:00+00:00","Name":"5-hour","Left":41,"Resets":"2026-12-22T17:00:00+00:00","Source":"app","Who":"A"}""", File.ReadAllText(history.PathOf(Claude)).TrimEnd());
    }
}
