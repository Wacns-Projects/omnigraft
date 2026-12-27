using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>What was lost and written anew before anybody looked, and which backups stay because of it.</summary>
public sealed partial class BackupsTests
{
    private void Break(string file) => File.WriteAllText(In(file), "broken");

    /// The accounts of another tool have no folder here that a restore could bring back.
    private void LoseImported()
    {
        store.Import(Provider.Claude, "shop", Directory.CreateDirectory(Path.Combine(root, "tool")).FullName);
        Set(s => s.Theme = Theme.Dark);
        Its.SaveDaily();
        File.Delete(In("accounts.json"));
        Directory.Delete(In("profiles"), recursive: true);
        now = now.AddDays(1);
    }

    [Fact]
    public void A_lost_list_that_nobody_wants_back_is_said_once_and_backups_go_on()
    {
        LoseImported();
        var good = Its.Made()[0].File;
        Assert.Contains("accounts.json is missing", Its.Start()!.Text);
        Assert.ThrowsAny<GraftException>(() => Its.SaveDaily());
        for (var day = 0; day < Backups.Most + 3; day++)
        {
            now = now.AddDays(1);
            Assert.Null(Its.Start());
            Set(s => s.Rings = !s.Rings);
            Its.SaveDaily();
        }
        Assert.Contains(Its.Made(), m => m.File == good);
    }

    [Fact]
    public void A_restore_begins_the_list_anew_when_it_brings_no_account()
    {
        LoseImported();
        Restore(Its.Made()[0].File);
        Assert.False(Its.Start()!.Failed);
        Assert.True(File.Exists(In("accounts.json")));
        Assert.Null(Its.Found());
    }

    /// With the omnigraft command, or in the window after the look of that day.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_list_that_was_lost_before_an_account_was_added_is_noticed(bool atStart)
    {
        Make("work");
        Make("team");
        Its.SaveDaily();
        var good = Its.Made()[0].File;
        File.Delete(In("accounts.json"));
        Make("new");
        if (atStart) Assert.Contains("accounts.json", Its.Start()!.Text);
        else
        {
            now = now.AddDays(1);
            Assert.ThrowsAny<GraftException>(() => Its.SaveDaily());
        }
        Assert.Equal(good, Its.Made().Single(m => m.IsLastGood).File);
        // Said once, by a start: nobody sees the daily look.
        if (!atStart) Assert.Contains("accounts.json was missing", Its.Start()!.Text);
        Assert.Null(Its.Start());
        for (var day = 0; day < Backups.Most + 3; day++)
        {
            now = now.AddDays(1);
            Set(s => s.Rings = !s.Rings);
            Its.SaveDaily();
        }
        Assert.Contains(Its.Made(), m => m.File == good);
    }

    [Theory]
    [InlineData("settings.json", 0)]
    [InlineData("accounts.json", 0)]
    [InlineData("tags.json", 0)]
    // OmniGraft stays open for days, and saves the poorer state meanwhile.
    [InlineData("settings.json", 3)]
    [InlineData("tags.json", 3)]
    public void What_the_daily_look_found_is_still_said_by_the_next_start(string file, int days)
    {
        Make("work");
        store.Describe(Provider.Claude, "work", "a", null, false, null, ["b"]);
        Set(s => s.Theme = Theme.Dark);
        Its.SaveDaily();
        var good = Its.Made()[0].File;
        File.Delete(In(file));
        now = now.AddDays(1);
        Assert.ThrowsAny<GraftException>(() => Its.SaveDaily());
        for (var day = 0; day < days; day++)
        {
            now = now.AddDays(1);
            Set(s => s.Rings = !s.Rings);
            Its.SaveDaily();
        }
        var said = Its.Start()!;
        Assert.True(said.Failed);
        Assert.Contains(file, said.Text);
        Assert.Contains("missing", said.Text);
        Assert.Contains("last backup from before", said.Text);
        Assert.Equal(good, Its.Made().Single(m => m.IsLastGood).File);
        Assert.Null(Its.Start());
    }

    /// OmniGraft wrote it anew with what is left, so it isn't missing any more, but something in it can be.
    [Theory]
    [InlineData(false, "settings.json was missing for a while.")]
    [InlineData(true, "settings.json and tags.json were missing for a while.")]
    public void A_start_says_what_was_missing_for_a_while_and_was_written_anew(bool both, string words)
    {
        Make("work");
        store.Describe(Provider.Claude, "work", "a", null, false, null, ["b"]);
        Set(s => s.Theme = Theme.Dark);
        Its.SaveDaily();
        File.Delete(In("settings.json"));
        if (both) File.Delete(In("tags.json"));
        now = now.AddDays(1);
        Assert.ThrowsAny<GraftException>(() => Its.SaveDaily());
        Set(s => s.Rings = !s.Rings);
        if (both) store.Describe(Provider.Claude, "work", "a", null, false, null, ["c"]);
        Assert.Equal((true, words + " Look whether everything is as it was. You can restore the last backup from before."), Its.Start() is { } said ? (said.Failed, said.Text) : default);
        Assert.Null(Its.Start());
    }

    [Theory]
    [InlineData("settings.json")]
    [InlineData("accounts.json")]
    public void A_file_that_was_put_back_and_is_lost_again_is_said_again(string file)
    {
        Make("work");
        Set(s => s.Theme = Theme.Dark);
        Its.SaveDaily();
        var (good, was) = (Its.Made()[0].File, File.ReadAllBytes(In(file)));
        for (var time = 0; time < 2; time++)
        {
            now = now.AddDays(1);
            File.Delete(In(file));
            Assert.Contains($"{file} is missing", Its.Start()?.Text);
            Assert.Null(Its.Start());
            File.WriteAllBytes(In(file), was);
            Assert.Null(Its.Start());
            now = now.AddDays(1);
            Its.SaveDaily();
            Assert.Equal(good, Assert.Single(Its.Made(), m => m.IsLastGood).File);
        }
    }

    /// Then nothing is wrong any more.
    [Fact]
    public void A_file_that_was_put_back_before_the_next_start_is_not_said()
    {
        Make("work");
        Its.SaveDaily();
        var was = File.ReadAllBytes(In("accounts.json"));
        File.Delete(In("accounts.json"));
        now = now.AddDays(1);
        Assert.ThrowsAny<GraftException>(() => Its.SaveDaily());
        File.WriteAllBytes(In("accounts.json"), was);
        Assert.Null(Its.Start());
    }

    /// It has no word on what a start has said.
    [Fact]
    public void The_note_of_0_7_19_is_still_read()
    {
        Make("work");
        Its.SaveDaily();
        var good = Its.Made()[0].File;
        File.Delete(In("accounts.json"));
        File.WriteAllText(In("backups", "found damaged.json"), $$"""{"At":"{{now.AddHours(1):O}}","Files":["accounts.json"],"LastGood":"{{Path.GetFileName(good)}}"}""");
        Assert.Equal(good, Its.Made().Single(m => m.IsLastGood).File);
        now = now.AddDays(1);
        Assert.Contains("accounts.json is missing", Its.Start()?.Text);
        Assert.Null(Its.Start());
        Assert.Equal(good, Its.Made().Single(m => m.IsLastGood).File);
    }

    [Fact]
    public void The_first_account_is_no_alarm()
    {
        Set(s => s.Theme = Theme.Dark);
        Its.SaveDaily();
        Make("first");
        Assert.Null(Its.Start());
        now = now.AddDays(1);
        Its.SaveDaily();
        Assert.Null(Its.Start());
        Assert.Equal(2, Its.Made().Count);
    }

    /// One account or one choice of the days after shows nothing about the others.
    [Fact]
    public void The_backup_from_before_an_earlier_damage_stays_too()
    {
        Make("work");
        Make("team");
        Its.SaveDaily();
        var good = Its.Made()[0].File;
        now = now.AddDays(1);
        File.Delete(In("accounts.json"));
        Its.Start();
        Make("new");
        now = now.AddDays(1);
        Its.SaveDaily();
        var second = Its.Made()[0].File;
        now = now.AddDays(1);
        Break("settings.json");
        Its.Start();
        new Settings().Save(store.Root);
        for (var day = 0; day < Backups.Most + 3; day++)
        {
            now = now.AddDays(1);
            Set(s => s.Rings = !s.Rings);
            Its.SaveDaily();
        }
        Assert.Equal(second, Its.Made().Single(m => m.IsLastGood).File);
        Assert.Contains(Its.Made(), m => m.File == good);
    }

    /// The person went on with the original choices, which says nothing about the accounts.
    [Fact]
    public void A_damaged_list_goes_by_the_newest_backup_with_accounts()
    {
        Make("work");
        Set(s => s.Theme = Theme.Dark);
        Its.SaveDaily();
        now = now.AddDays(1);
        Break("settings.json");
        Its.Start();
        new Settings().Save(store.Root);
        Make("team");
        now = now.AddDays(1);
        Its.SaveDaily();
        var newest = Its.Made()[0].File;
        now = now.AddDays(1);
        Break("accounts.json");
        Its.Start();
        Assert.Equal(newest, Its.Made().Single(m => m.IsLastGood).File);
    }

    [Theory]
    [InlineData("tags.json")]
    [InlineData("marks.json")]
    [InlineData("defaults.json")]
    public void A_missing_part_of_the_list_is_noticed(string file)
    {
        Make("work");
        store.Describe(Provider.Claude, "work", "a", null, false, null, ["b"]);
        store.Mark(Provider.Claude, "work", "WB", "");
        store.Describe(Provider.Claude, Account.DefaultName, null, "Mine", false, null, []);
        Its.SaveDaily();
        Assert.Null(Its.Start());
        File.Delete(In(file));
        now = now.AddDays(1);
        Assert.ThrowsAny<GraftException>(() => Its.SaveDaily());
        Assert.Equal([file], Its.Found()!.Files);
        File.Delete(In("backups", "found damaged.json"));
        Assert.Contains($"{file} is missing", Its.Start()!.Text);
        Assert.True(Assert.Single(Its.Made()).IsLastGood);
    }

    [Fact]
    public void A_file_of_today_that_cannot_be_read_is_no_backup_of_today()
    {
        Make("work");
        Directory.CreateDirectory(In("backups"));
        File.WriteAllText(In("backups", $"{now.AddMinutes(-5).LocalDateTime:yyyy-MM-dd HH-mm-ss}.omnigraft-backup"), "broken");
        Its.SaveDaily();
        BackupFile.Read(Its.Made()[0].File);
    }

    /// Looking at large accounts takes long and changes nothing.
    [Fact]
    public async Task The_look_before_the_first_account_goes_holds_no_quit()
    {
        using var looks = new ManualResetEventSlim();
        using var goesOn = new ManualResetEventSlim();
        using var stop = new CancellationTokenSource();
        Backups its = new(store) { LookToErase = _ => { looks.Set(); goesOn.Wait(TimeSpan.FromSeconds(20)); return new([], 0, 0, []); } };
        var erasing = Task.Run(() => its.EraseAccounts(new([], 0, 0, []), _ => { }, stop.Token));
        looks.Wait();
        stop.Cancel();
        try { Assert.Contains("Nothing was erased", (await Assert.ThrowsAsync<GraftException>(() => erasing.WaitAsync(TimeSpan.FromSeconds(5)))).Message); }
        finally { goesOn.Set(); }
    }
}
