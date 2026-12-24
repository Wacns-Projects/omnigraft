using System.IO;
using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class InFrontTests
{
    private readonly Settings settings = new() { QuietInFront = true, QuietFrom = 600, QuietTo = 660 };
    private DateTimeOffset at = new(new DateTime(2030, 1, 7, 9, 0, 0));
    private bool front = true;

    private QuietHours Quiet(Settings? other = null) => new(other ?? settings, () => at) { IsInFront = () => front };

    [Fact]
    public void Limits_wait_until_another_program_is_used_and_nothing_else_does()
    {
        var quiet = Quiet();
        Assert.False(quiet.Hold("Agent", "waits", keep: false));
        Assert.True(quiet.Hold("Low", "one", keep: true, aboutLimit: true));
        Assert.True(quiet.Hold("Low", "two", keep: true, aboutLimit: true));
        at = at.AddMinutes(1);
        Assert.Null(quiet.Next());
        front = false;
        Assert.Equal("While you used OmniGraft", quiet.Next()?.Title);
        Assert.Null(quiet.Next());
        Assert.False(quiet.Hold("Low", "three", keep: true, aboutLimit: true));
        (front, settings.QuietInFront) = (true, false);
        Assert.False(quiet.Hold("Low", "four", keep: true, aboutLimit: true));
    }

    [Fact]
    public void They_come_after_five_minutes_also_when_OmniGraft_stays_in_front()
    {
        var quiet = Quiet();
        quiet.Hold("Low", "one", keep: true, aboutLimit: true);
        at = at.AddMinutes(4.9);
        Assert.Null(quiet.Next());
        at = at.AddMinutes(0.2);
        Assert.Equal("Low", quiet.Next()?.Title);
    }

    [Fact]
    public void Quiet_hours_come_first_and_a_restart_loses_nothing()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            settings.QuietAtNight = true;
            at = at.AddMinutes(59);
            Assert.True(Quiet().Hold("Low", "one", keep: true, aboutLimit: true));
            settings.Save(folder);
            var saved = Settings.Load(folder);
            Assert.True(saved.QuietInFront && Assert.Single(saved.Held).InFront);
            (at, front) = (at.AddMinutes(2), false);
            var quiet = Quiet(saved);
            Assert.Null(quiet.Next());
            Assert.True(quiet.Hold("Low", "two", keep: true, aboutLimit: true));
            // What the quiet hours held comes at their end, whatever is in front.
            (at, front) = (at.AddHours(1), true);
            Assert.Equal("Held back for you", quiet.Next()?.Title);
            Assert.Null(quiet.Next());
        }
        finally { Directory.Delete(folder, true); }
    }
}
