using System.Text.Json.Nodes;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>A file that isn't there any more would soon be written anew with the original choices, or with no account.</summary>
public sealed partial class BackupsTests
{
    [Theory]
    [InlineData("settings.json")]
    [InlineData("accounts.json")]
    public void What_is_missing_at_a_start_is_noticed_before_anything_writes_it_anew(string file)
    {
        Make("work");
        Set(s => s.Theme = Theme.Dark);
        Its.SaveDaily();
        var good = File.ReadAllText(Its.Made()[0].File);
        File.Delete(In(file));
        // On the same day, when no other backup would be made anyway.
        now = now.AddHours(1);
        var result = Its.Start()!;
        Assert.True(result.Failed);
        Assert.Contains("missing", result.Text);
        Assert.Contains("last backup from before", result.Text);
        Assert.Equal([file], Its.Found()!.Files);
        // The window writes its place, and somebody adds an account.
        if (file == "settings.json") Set(s => s.LastPage = "x"); else Make("other");
        Assert.Null(Its.Start());
        for (var day = 0; day < Backups.Most + 3; day++)
        {
            now = now.AddDays(1);
            Set(s => s.Rings = !s.Rings);
            Its.SaveDaily();
        }
        Assert.Equal(good, File.ReadAllText(Its.Made().Single(m => m.IsLastGood).File));
    }

    /// A file of its own would keep the start from noticing the loss.
    [Fact]
    public void The_command_leaves_a_lost_settings_file_to_the_window()
    {
        Set(s => s.Theme = Theme.Dark);
        Its.SaveDaily();
        File.Delete(In("settings.json"));
        var theme = SettingTable.Find("theme")!;
        Assert.Contains("go back to a backup", Assert.Throws<GraftException>(() => SettingsFile.Change(store.Root, theme, theme.Find("light")!, "1.2.3")).Message);
        Assert.Contains("settings.json", Its.Start()!.Text);
    }

    [Fact]
    public void Accounts_whose_list_is_missing_are_noticed_without_a_backup()
    {
        Make("work");
        File.Delete(In("accounts.json"));
        Assert.Contains("accounts.json", Its.Start()!.Text);
        Assert.Equal(["accounts.json"], Its.Found()!.Files);
    }

    /// Theirs is another file, and the first one is as it was.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_missing_list_of_Kimi_and_Grok_is_noticed_by_its_own_name(bool hasBackup)
    {
        store.Add(Provider.Kimi, "moon");
        if (hasBackup) Its.SaveDaily();
        File.Delete(In("more-accounts.json"));
        now = now.AddHours(1);
        var said = Its.Start()!.Text;
        Assert.StartsWith("more-accounts.json is missing, so the accounts of Kimi and Grok", said);
        Assert.Equal(["more-accounts.json"], Its.Found()!.Files);
    }

    [Fact]
    public void Accounts_of_Kimi_alone_are_no_missing_list()
    {
        store.Add(Provider.Kimi, "moon");
        Its.SaveDaily();
        now = now.AddDays(1);
        Assert.Null(Its.Start());
        store.Add(Provider.Grok, "side");
        Assert.Null(Its.Start());
    }

    /// The person restored nothing after the first damage, and all was well for days.
    [Fact]
    public void After_another_damage_the_newest_good_backup_stays()
    {
        void Broken() => File.WriteAllText(In("settings.json"), "broken");
        Set(s => s.Theme = Theme.Dark);
        Its.SaveDaily();
        var first = Its.Made()[0].File;
        now = now.AddDays(1);
        Broken();
        Its.Start();
        // It only goes on.
        now = now.AddDays(1);
        Its.Start();
        Assert.Equal(first, Its.Made().Single(m => m.IsLastGood).File);
        File.Delete(In("settings.json"));
        Set(s => s.Theme = Theme.Light);
        now = now.AddDays(1);
        Its.SaveDaily();
        var second = Its.Made()[0].File;
        now = now.AddDays(1);
        Broken();
        Its.Start();
        Assert.Equal(second, Its.Made().Single(m => m.IsLastGood).File);
    }

    /// The app soon saves the original choices, or a list without the accounts, and they get into a daily backup.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_backup_of_what_took_the_place_of_a_lost_file_never_counts_as_the_good_one(bool isList)
    {
        Set(s => s.Theme = Theme.Dark);
        Make("work");
        Its.SaveDaily();
        var good = Its.Made()[0].File;
        now = now.AddDays(1);
        var lost = In(isList ? "accounts.json" : "settings.json");
        File.Delete(lost);
        Assert.True(Its.Start()!.Failed);
        if (isList) File.WriteAllText(lost, "[]"); else new Settings().Save(store.Root);
        now = now.AddDays(1);
        Its.SaveDaily();
        Assert.Equal(2, Its.Made().Count);
        now = now.AddDays(1);
        File.WriteAllText(In("settings.json"), "broken");
        Its.Start();
        // The settings were well in the later one, but it knows nothing of the accounts.
        Assert.Contains(Its.Made(), m => m.File == good && (isList ? m.IsKept : m.IsLastGood));
    }

    [Fact]
    public void A_note_with_characters_that_nobody_sees_makes_no_backup_every_day()
    {
        Make("work");
        store.Describe(Provider.Claude, "work", null, "a\u200Eb", false, null, []);
        Its.SaveDaily();
        now = now.AddDays(1);
        Its.SaveDaily();
        Assert.Single(Its.Made());
    }

    /// They are hidden on screen only because the settings couldn't be read.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Names_that_are_hidden_for_now_stay_hidden(bool isReset)
    {
        var kind = isReset ? NextKind.Reset : NextKind.Restore;
        Set(s => s.Theme = Theme.Dark);
        var file = Saved();
        File.WriteAllText(In("settings.json"), "broken");
        Backups its = new(store, () => now) { Hides = () => (true, true) };
        Assert.DoesNotContain(its.Read(file).Settings, c => c.Name.StartsWith("Hide "));
        its.Prepare(kind, kind == NextKind.Restore ? its.Read(file).Backup : null);
        Assert.False(Its.Start()!.Failed);
        Assert.True(Now is { HideNames: true, HideEmails: true });
    }

    [Fact]
    public void Choices_for_accounts_that_the_backup_does_not_know_stay()
    {
        var (old, later) = (Make("old"), Make("later"));
        string Key(Account a) => Figures.KeyOf(a);
        Settings then = new() { TrayAccounts = [Key(old)], MiniLimits = [new(Key(old), "a")], OwnLevels = [new(Key(old), old.Created, false, "20")], TrayShows = Key(old) };
        var from = SettingsBackup.Of(then, [old]);
        HashSet<string> ids = [AccountFile.IdOf(old)];
        Settings mine = new() { TrayAccounts = [Key(later)], MiniLimits = [new(Key(later), "b"), new(Key(old), "c")], OwnLevels = [new(Key(later), later.Created, true, "10")], TrayShows = Key(later) };
        var its = SettingsBackup.Restored(mine, from, [old, later], ids);
        Assert.Equal([Key(old), Key(later)], its.TrayAccounts);
        Assert.Equal([new(Key(old), "a"), new(Key(later), "b")], its.MiniLimits);
        Assert.Equal([Key(old), Key(later)], its.OwnLevels.Select(l => l.Account));
        Assert.Equal("Changed, and 1 of yours goes", SettingsBackup.Changes(mine, its).Single(c => c.Name == "Limits in the mini window").Text);
        // From another PC, with nobody that is here.
        Assert.DoesNotContain(SettingsBackup.Changes(mine, SettingsBackup.Restored(mine, from, [later], ids)), c => c.Text.Contains("yours"));
        Assert.Equal(Key(later), SettingsBackup.Restored(mine, from, [later], ids).TrayShows);
    }

    [Fact]
    public void Dictation_is_taken_over_choice_by_choice_and_shown_so()
    {
        Settings mine = new() { Dictation = new() { On = true, Key = "F8", Language = "de", AlsoCopy = true } };
        Assert.Empty(SettingsBackup.Changes(mine, SettingsBackup.Restored(mine, new() { ["Dictation"] = new JsonObject() }, [])));
        var its = SettingsBackup.Restored(mine, new() { ["Dictation"] = new JsonObject { ["On"] = false, ["Key"] = "F1", ["Language"] = "fr", ["Model"] = 3 } }, []);
        Assert.Equal((false, "F8", "fr", true), (its.Dictation.On, its.Dictation.Key, its.Dictation.Language, its.Dictation.AlsoCopy));
        Assert.Equal(["On → Off", "German → French"], SettingsBackup.Changes(mine, its).Select(c => c.Text));
        Assert.All(SettingsBackup.Changes(mine, its), c => Assert.Equal("Dictation", c.Group));
    }

    [Fact]
    public void Own_words_and_the_choice_to_keep_dictations_are_taken_over_and_shown()
    {
        Settings mine = new() { Dictation = new() { Language = "de", Names = "OmniGraft\r\nJane", Shortcuts = "a = b" } };
        var its = SettingsBackup.Restored(mine, new() { ["Dictation"] = new JsonObject { ["Names"] = "OmniGraft\nOther", ["Shortcuts"] = "a = b\nc = d", ["Tidy"] = true, ["KeepPast"] = true, ["PastDays"] = 7 } }, []);
        Assert.Equal(("OmniGraft\nOther", "a = b\nc = d", true, true, 7), (its.Dictation.Names, its.Dictation.Shortcuts, its.Dictation.Tidy, its.Dictation.KeepPast, its.Dictation.PastDays));
        // How many go is said, and never which.
        Assert.Equal(["Off → On", "Off → On", "30 days → 7 days", "Changed, and 1 of yours goes", "Changed"], SettingsBackup.Changes(mine, its).Select(c => c.Text));
        Assert.Equal((30, "OmniGraft\r\nJane"), SettingsBackup.Restored(mine, new() { ["Dictation"] = new JsonObject { ["PastDays"] = 8, ["Names"] = 5 } }, []).Dictation is var kept ? (kept.PastDays, kept.Names) : default);
    }

    /// Windows renames no folder in which one of them has a file open.
    [Fact]
    public async Task Our_own_readers_leave_before_an_account_goes()
    {
        Readers readers = new();
        var began = new TaskCompletionSource();
        var hasLeft = false;
        var counts = Task.Run(() => readers.In(default, cancel =>
        {
            began.SetResult();
            cancel.WaitHandle.WaitOne();
            // It may need a moment to close its file.
            Thread.Sleep(200);
            Volatile.Write(ref hasLeft, true);
            cancel.ThrowIfCancellationRequested();
            return 1;
        }));
        await began.Task;
        await Task.Run(readers.SendAway);
        // The task itself ends a little later than what it did.
        Assert.True(Volatile.Read(ref hasLeft));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => counts);
        Assert.ThrowsAny<OperationCanceledException>(() => readers.In(default, _ => 1));
        Assert.Contains("erasing", Assert.Throws<GraftException>(() => readers.In(default, _ => 1, isAsked: true)).Message);
        readers.LetBack();
        Assert.Equal(1, readers.In(default, _ => 1));

        var account = Make("work");
        var order = new List<string>();
        Backups its = new(store) { LookToErase = _ => new([account], 0, 0, []), SendReadersAway = () => order.Add("away"), LetReadersBack = () => order.Add("back"), Begin = Work(_ => { order.Add("goes"); throw new IOException("no"); }) };
        Assert.Throws<GraftException>(() => its.EraseAccounts(new([account], 0, 0, []), _ => { }, default));
        Assert.Equal(["away", "goes", "back"], order);
    }

    [Fact]
    public void A_first_start_raises_no_alarm()
    {
        Assert.Null(Its.Start());
        Set(s => s.Theme = Theme.Dark);
        Assert.Null(Its.Start());
        Its.SaveDaily();
        Its.Prepare(NextKind.Reset);
        Assert.False(Its.Start()!.Failed);
        Assert.Null(Its.Start());
        // Nobody chose anything, so nothing was ever written.
        File.Delete(In("settings.json"));
        foreach (var made in Its.Made()) File.Delete(made.File);
        now = now.AddDays(1);
        Its.SaveDaily();
        Assert.Null(Its.Start());
        Assert.Null(Its.Found());
    }
}
