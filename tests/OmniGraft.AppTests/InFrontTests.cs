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
    public void One_of_an_app_that_was_muted_since_isnt_told_any_more_also_after_a_restart()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var first = Quiet();
            foreach (var (text, app) in new (string, OmniGraft.Core.Provider?)[] { ("one", OmniGraft.Core.Provider.Claude), ("two", OmniGraft.Core.Provider.ChatGpt), ("three", null) })
                first.Hold("Low", text, keep: true, aboutLimit: true, app: app);
            settings.Save(folder);
            // One from before the app was saved with it.
            var file = Path.Combine(folder, "settings.json");
            Assert.Contains("\"App\"", File.ReadAllText(file));
            var saved = Settings.Load(folder);
            var quiet = Quiet(saved);
            quiet.Hold("Agent", "four", keep: false, aboutLimit: true, app: OmniGraft.Core.Provider.Claude);
            saved.MutedApps = [OmniGraft.Core.Provider.Claude];
            Assert.Equal((2, 2), (quiet.Count, quiet.CountInFront));
            // On again before they come, it is told after all.
            saved.MutedApps = [];
            Assert.Equal(4, quiet.Count);
            saved.MutedApps = [OmniGraft.Core.Provider.Claude];
            front = false;
            var text2 = quiet.Next()?.Text;
            Assert.Equal((false, true, true, false), (text2!.Contains("one"), text2.Contains("two"), text2.Contains("three"), text2.Contains("four")));
            saved.MutedApps = [];
            Assert.Null(quiet.Next());
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void One_of_an_app_that_a_newer_version_knows_is_told_as_one_without_an_app()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            Quiet().Hold("Low", "one", keep: true, aboutLimit: true, app: (OmniGraft.Core.Provider)99);
            settings.Save(folder);
            Assert.Null(Assert.Single(Settings.Load(folder).Held).App);
        }
        finally { Directory.Delete(folder, true); }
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
