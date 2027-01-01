using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// When a planned prompt is due, and that its list survives.
public sealed class PlannedWorkTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time");
    // A Friday.
    private static DateTimeOffset At(int day, int hour, int month = 1) => new(new DateTime(2027, month, day, hour, 0, 0), Berlin.GetUtcOffset(new DateTime(2027, month, day, hour, 0, 0)));
    private static PlannedWork Of(Repeats repeats, DateTime at) => new(Guid.NewGuid(), "Made-up", new("claude:work", default), @"C:\made-up", "Say hello", at, repeats);

    [Fact]
    public void Each_kind_of_repeat_finds_its_next_time()
    {
        var nine = new DateTime(2027, 1, 1, 9, 0, 0);
        Assert.Equal(At(1, 9), Of(Repeats.Once, nine).NextAfter(At(1, 8), Berlin));
        Assert.Null(Of(Repeats.Once, nine).NextAfter(At(1, 9), Berlin));
        Assert.Equal(At(2, 9), Of(Repeats.Daily, nine).NextAfter(At(1, 10), Berlin));
        Assert.Equal(At(4, 9), Of(Repeats.Workdays, nine).NextAfter(At(1, 10), Berlin));
        Assert.Equal(At(8, 9), Of(Repeats.Weekly, nine).NextAfter(At(1, 9), Berlin));
        // It doesn't begin before its first day.
        Assert.Equal(At(1, 9), Of(Repeats.Daily, nine).NextAfter(At(1, 9).AddDays(-10), Berlin));
        // On 28 March 2027 there is no half past two.
        Assert.Equal(new DateTime(2027, 3, 28, 3, 30, 0), Of(Repeats.Daily, new(2027, 3, 1, 2, 30, 0)).NextAfter(At(27, 12, 3), Berlin)!.Value.DateTime);
    }

    [Fact]
    public void What_ran_or_was_missed_moves_on_and_one_time_is_over()
    {
        var once = Of(Repeats.Once, new(2027, 1, 1, 9, 0, 0)).Set(At(1, 8), Berlin);
        Assert.True(once.IsOn);
        Assert.False(once.Begun(At(1, 9), Berlin).IsOn);
        var daily = Of(Repeats.Daily, new(2027, 1, 1, 9, 0, 0)).Set(At(1, 8), Berlin);
        var missed = daily.Missed(At(1, 20), Berlin);
        Assert.Equal((PlannedEnd.Missed, At(2, 9), At(1, 9)), (missed.Ended, missed.Next, missed.Last));
        var long_ = daily.Begun(At(1, 9), Berlin).Done(new(true, new('a', 5000), null, default));
        Assert.Equal((PlannedEnd.Done, PlannedWork.LongestSaid + 1), (long_.Ended, long_.Said.Length));
        // Tried by hand while it is switched off, it stays off.
        Assert.False((daily with { Next = null }).Begun(At(1, 9), Berlin).IsOn);
    }

    [Fact]
    public void The_list_is_saved_and_never_written_over_when_it_is_damaged()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-planned").FullName;
        try
        {
            var its = new PlannedWorks(folder);
            Assert.Empty(its.Load());
            var one = Of(Repeats.Weekly, new(2027, 1, 1, 9, 0, 0)).Set(At(1, 8), Berlin);
            its.Save([one]);
            Assert.Equal(one, Assert.Single(its.Load()));
            var file = Path.Combine(folder, PlannedWorks.FileName);
            File.WriteAllText(file, "[{}]");
            Assert.Throws<GraftException>(() => its.Save([]));
            Assert.Equal("[{}]", File.ReadAllText(file));
        }
        finally { Directory.Delete(folder, true); }
    }
}
