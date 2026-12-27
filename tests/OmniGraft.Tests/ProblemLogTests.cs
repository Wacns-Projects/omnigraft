using System.ComponentModel;
using System.Net;
using System.Runtime.CompilerServices;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ProblemLogTests : IDisposable
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);
    private readonly ScratchFolder temp = new();
    public void Dispose() => temp.Dispose();
    private string[] Lines(string name = ProblemLog.FileName) => File.ReadAllLines(temp.At(name));

    private static Exception Thrown(Exception e)
    {
        try { Throw(e); return e; }
        catch (Exception its) { return its; }
    }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void Throw(Exception e) => throw e;

    [Fact]
    public void Nothing_of_a_message_or_an_account_gets_into_a_line()
    {
        const string name = "jane.doe@example.org";
        var account = new Account { Provider = Provider.Claude, Name = name, DataDir = $@"C:\Users\{name}", Note = name };
        foreach (var e in new Exception[] { new GraftException(name), new IOException(name, new Win32Exception(5, name)), new HttpRequestException(name, null, HttpStatusCode.TooManyRequests), new UnauthorizedAccessException(name) })
            foreach (var what in Enum.GetValues<LogEvent>())
                Assert.DoesNotContain("jane", new LogEntry(what, account, Thrown(e)).Text);
        Assert.Equal($"usage read, Claude account {PastNotices.MarkOf(account)[..6].ToLowerInvariant()}", new LogEntry(LogEvent.UsageRead, account).Text);
        Assert.Equal("account opened, ChatGPT default account", new LogEntry(LogEvent.Opened, new() { Provider = Provider.ChatGpt, Name = Account.DefaultName, DataDir = null }).Text);
        // There is no place for a text, so that nobody can write one down by mistake.
        Assert.DoesNotContain(typeof(LogEntry).GetConstructors().SelectMany(c => c.GetParameters()), p => p.ParameterType == typeof(string) || p.ParameterType == typeof(object));
    }

    [Fact]
    public void A_problem_has_its_kind_its_code_and_where_it_was()
    {
        Assert.StartsWith("problem: HttpRequestException 429 in ProblemLogTests.Throw < ProblemLogTests.Thrown", new LogEntry(LogEvent.Problem, Error: Thrown(new HttpRequestException("x", null, HttpStatusCode.TooManyRequests))).Text);
        Assert.StartsWith("problem: RefusedException some_reason", new LogEntry(LogEvent.Problem, Error: Thrown(new RefusedException("x", "some_reason"))).Text);
        Assert.Equal("problem: IOException 0x80070020 from Win32Exception 5", new LogEntry(LogEvent.Problem, Error: new IOException("x", new Win32Exception(5)) { HResult = unchecked((int)0x80070020) }).Text);
    }

    [Fact]
    public async Task An_async_method_is_named_as_it_is_written()
    {
        static async Task Local() { await Task.Yield(); throw new GraftException("x"); }
        var e = await Assert.ThrowsAsync<GraftException>(Local);
        Assert.Contains("ProblemLogTests.Local", new LogEntry(LogEvent.Problem, Error: e).Text);
    }

    [Fact]
    public void The_same_again_is_counted_and_not_written()
    {
        var log = new ProblemLog(temp.Root, "app");
        for (var i = 0; i < 5; i++) log.Add(new(LogEvent.UsageFailed));
        log.Add(new(LogEvent.Started));
        Assert.True(log.Flush(Long));
        // By itself it says what happened and since when, as the line before can be in the older file by then. The time in front is that of the last one.
        Assert.Matches(@"^usage check failed, 4 times since \d{4}-\d\d-\d\d \d\d:\d\d:\d\d$", Lines()[1][26..]);
        Assert.Equal(["usage check failed", "started"], new[] { Lines()[0], Lines()[2] }.Select(l => l[26..]));
        Assert.Equal(3, log.Last(20).Count);
    }

    [Fact]
    public void Repeats_have_the_time_of_the_first_and_the_last_and_one_alone_is_a_line_like_any_other()
    {
        var at = new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);
        var log = new ProblemLog(temp.Root, "app", 100_000, () => at);
        void Fail(int minute) { at = new(2026, 12, 25, 10, minute, 0, TimeSpan.Zero); log.Add(new(LogEvent.UsageFailed)); }
        Fail(0); Fail(5); Fail(10); Fail(15);
        at = at.AddHours(1);
        Assert.True(log.Flush(Long));
        Fail(40);
        Assert.True(log.Flush(Long));
        Assert.Equal(["2026-12-25 10:00:00  app  usage check failed", "2026-12-25 10:15:00  app  usage check failed, 3 times since 2026-12-25 10:05:00", "2026-12-25 10:40:00  app  usage check failed"], Lines());
    }

    [Fact]
    public void What_was_not_written_is_not_counted_as_the_same_again()
    {
        var isFull = true;
        var log = new ProblemLog(temp.Root, "app", 100_000, null, (file, mode) => isFull ? throw new IOException("full", unchecked((int)0x80070070)) : new(file, mode, FileAccess.ReadWrite));
        log.Add(new(LogEvent.UsageFailed));
        Assert.True(log.Flush(Long));
        isFull = false;
        log.Add(new(LogEvent.UsageFailed));
        Assert.True(log.Flush(Long));
        Assert.EndsWith("  usage check failed", Assert.Single(Lines()));
        // Deleted under Storage. What still goes wrong gets into the new one at once, and not only at the end.
        File.Delete(log.Place);
        log.Add(new(LogEvent.UsageFailed));
        Assert.True(SpinWait.SpinUntil(() => File.Exists(log.Place) && new FileInfo(log.Place).Length > 0, Long));
        Assert.True(log.Flush(Long));
        Assert.EndsWith("  usage check failed", Assert.Single(Lines()));
    }

    [Fact]
    public void Checks_that_worked_are_all_written()
    {
        var log = new ProblemLog(temp.Root, "app");
        for (var i = 0; i < 3; i++) { log.Add(new(LogEvent.UsageRead)); log.Add(new(LogEvent.UsageRead)); log.Add(new(LogEvent.UsageWaits)); }
        Assert.True(log.Flush(Long));
        Assert.Equal(Enumerable.Repeat(new[] { "usage read", "usage read", "usage check waits" }, 3).SelectMany(l => l), Lines().Select(l => l[26..]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_older_part_that_cannot_be_replaced_does_not_end_the_log(bool isFolder)
    {
        if (isFolder) temp.Folder(ProblemLog.OldName);
        else File.SetAttributes(temp.File("before", ProblemLog.OldName), FileAttributes.ReadOnly);
        try
        {
            var log = new ProblemLog(temp.Root, "app", 300);
            for (var i = 0; i < 30; i++) { log.Add(new(LogEvent.HealthChecked, Number: i)); Assert.True(log.Flush(Long)); }
            Assert.EndsWith(", 29", Lines()[^1]);
            Assert.InRange(new FileInfo(log.Place).Length, 1, 400);
        }
        finally { if (!isFolder) File.SetAttributes(temp.At(ProblemLog.OldName), FileAttributes.Normal); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Without_the_older_part_the_newest_lines_stay(bool isFull)
    {
        temp.File("before", ProblemLog.OldName);
        var log = new ProblemLog(temp.Root, "app", 1_000, null, (file, mode) => mode == FileMode.Create
            ? throw (isFull ? new IOException("full", unchecked((int)0x80070070)) : new UnauthorizedAccessException()) : new(file, mode, FileAccess.ReadWrite, FileShare.Read));
        for (var i = 0; i < 60; i++) { log.Add(new(LogEvent.HealthChecked, Number: i)); Assert.True(log.Flush(Long)); }
        var numbers = Lines().Select(l => int.Parse(l[(l.LastIndexOf(' ') + 1)..])).ToList();
        // Whole lines, one after the other, up to the last.
        Assert.Equal(Enumerable.Range(60 - numbers.Count, numbers.Count), numbers);
        Assert.InRange(numbers.Count, 8, 25);
        Assert.Equal("before", File.ReadAllText(temp.At(ProblemLog.OldName)));
    }

    [Fact]
    public void An_older_part_that_is_held_for_a_moment_is_waited_for()
    {
        var tries = 0;
        var log = new ProblemLog(temp.Root, "app", 100, null, (file, mode) => mode == FileMode.Create && ++tries < 4
            ? throw new IOException("held", unchecked((int)0x80070020)) : new(file, mode, FileAccess.ReadWrite, FileShare.Read));
        for (var i = 0; i < 4; i++) { log.Add(new(LogEvent.HealthChecked, Number: i)); Assert.True(log.Flush(Long)); }
        Assert.Equal(4, tries);
        Assert.Equal(4, log.Last(9).Count);
    }

    [Fact]
    public void Each_part_of_the_log_is_read_by_itself()
    {
        var log = new ProblemLog(temp.Root, "app");
        temp.Folder(ProblemLog.OldName);
        // Nothing is known then, which isn't the same as nothing written.
        Assert.ThrowsAny<UnauthorizedAccessException>(() => log.Last(5));
        log.Add(new(LogEvent.Started));
        Assert.True(log.Flush(Long));
        Assert.EndsWith("started", Assert.Single(log.Last(5)));
        // The older lines alone would seem to be the last.
        Directory.Delete(temp.At(ProblemLog.OldName));
        File.Copy(log.Place, temp.At(ProblemLog.OldName));
        using (new FileStream(log.Place, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Assert.ThrowsAny<IOException>(() => log.Last(5));
    }

    [Fact]
    public void Whoever_remembers_a_line_hears_when_it_can_be_gone()
    {
        var isFull = false;
        var log = new ProblemLog(temp.Root, "app", 100_000, null, (file, mode) => isFull ? throw new IOException("full", unchecked((int)0x80070070)) : new(file, mode, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete));
        void Add(LogEvent what) { log.Add(new(what)); Assert.True(log.Flush(Long)); }
        Add(LogEvent.UsageFailed);
        var first = log.Round;
        Add(LogEvent.Started);
        Assert.Equal(first, log.Round);
        File.Delete(log.Place);
        Assert.NotEqual(first, log.Round);
        // Another line came first, so the file is there again.
        Add(LogEvent.UsageFailed); Add(LogEvent.Started);
        var second = log.Round;
        File.Delete(log.Place);
        Add(LogEvent.Ended);
        Assert.NotEqual(second, log.Round);
        var third = log.Round;
        isFull = true;
        Add(LogEvent.Started);
        Assert.NotEqual(third, log.Round);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_log_that_somebody_else_made_anew_is_noticed(int lines)
    {
        var (app, command) = (new ProblemLog(temp.Root, "app"), new ProblemLog(temp.Root, "command"));
        void Add(ProblemLog to, int number) { to.Add(new(LogEvent.HealthChecked, Number: number)); Assert.True(to.Flush(Long)); }
        Add(app, 1);
        Add(command, 2);
        var round = app.Round;
        Add(command, 3);
        // More lines of others change nothing.
        Assert.Equal(round, app.Round);
        File.Delete(app.Place);
        for (var i = 0; i < lines; i++) Add(command, 4 + i);
        Assert.NotEqual(round, app.Round);
        Assert.Equal(app.Round, app.Round);
        // The same when this one writes before anybody asks.
        Add(app, 50);
        round = app.Round;
        File.Delete(app.Place);
        for (var i = 0; i < lines; i++) Add(command, 60 + i);
        Add(app, 51);
        Assert.NotEqual(round, app.Round);
    }

    [Fact]
    public void Settings_that_another_program_holds_mean_no_log_and_no_wait()
    {
        using var held = new FileStream(temp.File("""{ "LogDetail": "Everything" }""", "settings.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(LogDetail.Off, ProblemLog.DetailIn(temp.Root));
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void The_log_stays_small_and_keeps_the_part_before()
    {
        var log = new ProblemLog(temp.Root, "app", 2_000);
        for (var i = 0; i < 200; i++) { log.Add(new(LogEvent.HealthChecked, Number: i)); Assert.True(log.Flush(Long)); }
        Assert.InRange(new FileInfo(temp.At(ProblemLog.FileName)).Length, 1, 2_200);
        Assert.InRange(new FileInfo(temp.At(ProblemLog.OldName)).Length, 1_900, 2_200);
        // Nothing is lost between the two.
        Assert.EndsWith(", 199", Lines()[^1]);
        Assert.Equal(int.Parse(Lines(ProblemLog.OldName)[^1].Split(' ')[^1]) + 1, int.Parse(Lines()[0].Split(' ')[^1]));
        Assert.Equal(2, Directory.GetFiles(temp.Root).Length);
    }

    [Fact]
    public async Task Several_copies_write_at_once_without_losing_or_mixing_lines()
    {
        var logs = Enumerable.Range(0, 6).Select(i => new ProblemLog(temp.Root, i == 0 ? "command" : "app")).ToList();
        await Task.WhenAll(logs.Select((log, who) => Task.Run(() => { for (var i = 0; i < 40; i++) { log.Add(new(LogEvent.HealthChecked, Number: who * 1000 + i)); if (i % 5 == 0) log.Flush(Long); } Assert.True(log.Flush(Long)); })));
        Assert.Equal(Enumerable.Range(0, 6).SelectMany(w => Enumerable.Range(0, 40).Select(i => w * 1000 + i)).Order(), Lines().Select(l => int.Parse(l.Split(' ')[^1])).Order());
    }

    [Fact]
    public void A_disk_that_is_full_or_a_folder_that_cannot_be_made_troubles_nobody()
    {
        var tries = 0;
        var full = new ProblemLog(temp.Root, "app", 1000, null, (_, _) => { tries++; throw new IOException("full", unchecked((int)0x80070070)); });
        full.Add(new(LogEvent.Started));
        Assert.True(full.Flush(Long));
        Assert.Equal(1, tries);
        temp.File("in the way", "file");
        var nowhere = new ProblemLog(temp.At("file", "below"), "app");
        nowhere.Add(new(LogEvent.Started));
        Assert.True(nowhere.Flush(Long));
    }

    [Fact]
    public void A_disk_that_hangs_holds_nobody_and_the_waiting_lines_stay_few()
    {
        using var go = new ManualResetEventSlim();
        var log = new ProblemLog(temp.Root, "app", 1_000_000, null, (file, mode) => { go.Wait(); return new(file, mode, FileAccess.ReadWrite); });
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 5000; i++) log.Add(new(LogEvent.HealthChecked, Number: i));
        Assert.False(log.Flush(TimeSpan.FromMilliseconds(50)));
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(10));
        go.Set();
        Assert.True(log.Flush(Long));
        Assert.InRange(Lines().Length, 500, 1001);
    }

    [Fact]
    public void A_line_after_a_broken_end_stands_by_itself()
    {
        File.WriteAllText(temp.At(ProblemLog.FileName), "2026-12-25 10:00:00  app  usage ch");
        var log = new ProblemLog(temp.Root, "app");
        log.Add(new(LogEvent.Started));
        Assert.True(log.Flush(Long));
        Assert.Equal(2, Lines().Length);
        Assert.EndsWith("  app  started", log.Last(5)[^1]);
    }

    [Fact]
    public void Only_lines_of_OmniGraft_are_handed_out()
    {
        var log = new ProblemLog(temp.Root, "app");
        log.Add(new(LogEvent.Problem, Error: Thrown(new IOException("x"))));
        log.Add(new(LogEvent.Started));
        Assert.True(log.Flush(Long));
        File.AppendAllText(log.Place, "2026-12-25 10:00:00  app  jane.doe@example.org\n2026-12-25 10:00:00  app  C:\\Users\\jane\nanything\n");
        Assert.Equal(2, log.Last(20).Count);
        Assert.EndsWith("  started", Assert.Single(log.Last(1)));
        Assert.Empty(new ProblemLog(temp.At("none"), "app").Last(5));
    }

    [Theory]
    [InlineData(null, LogDetail.Problems)]
    // There, but not to be read: it may say Off.
    [InlineData("{ broken", LogDetail.Off)]
    [InlineData("[]", LogDetail.Off)]
    [InlineData("""{ "KeepUsageLog": true }""", LogDetail.Everything)]
    [InlineData("""{ "KeepUsageLog": false }""", LogDetail.Problems)]
    [InlineData("""{ "KeepUsageLog": true, "LogDetail": "Off" }""", LogDetail.Off)]
    [InlineData("""{ "LogDetail": "Actions" }""", LogDetail.Actions)]
    [InlineData("""{ "LogDetail": "77" }""", LogDetail.Problems)]
    public void The_command_goes_by_the_choice_of_the_window(string? settings, LogDetail expected)
    {
        if (settings is not null) temp.File(settings, "settings.json");
        Assert.Equal(expected, ProblemLog.DetailIn(temp.Root));
    }
}
