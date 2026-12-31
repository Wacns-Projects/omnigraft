using System.Text.Json;
using System.Text.Json.Nodes;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>Backups of the settings, and what a start does with them. All of it in a made-up folder.</summary>
public sealed partial class BackupsTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    private readonly AccountStore store;
    private DateTimeOffset now = new(2026, 12, 20, 9, 0, 0, DateTimeOffset.Now.Offset);

    public BackupsTests()
    {
        SynchronizationContext.SetSynchronizationContext(new OneThread());
        store = new(Path.Combine(root, "own"));
    }
    public void Dispose() => Directory.Delete(root, recursive: true);
    private Backups Its => new(store, () => now) { LookToErase = _ => new([.. store.Saved()], 0, 0, []) };
    private string In(params string[] parts) => Path.Combine([store.Root, .. parts]);
    private void Set(Action<Settings> change) { var its = Settings.Load(store.Root); change(its); its.Save(store.Root); }
    private Settings Now => Settings.Load(store.Root);
    private Account Make(string name) { store.Add(Provider.Claude, name); return store.Saved().Single(a => a.Name == name); }
    private string Saved() { var file = Path.Combine(root, "a.omnigraft-backup"); Its.Save(file); return file; }
    private void Restore(string file) { Its.Prepare(NextKind.Restore, Its.Read(file).Backup); }

    [Fact]
    public void Every_setting_is_known_as_a_choice_or_a_note()
    {
        var known = SettingsBackup.All.Select(k => k.Property).Concat(SettingsBackup.Notes).ToList();
        Assert.Equal(known.Count, known.Distinct().Count());
        Assert.Equal(typeof(Settings).GetProperties().Where(p => p.CanWrite).Select(p => p.Name).Order(), known.Order());
    }

    [Fact]
    public void The_font_the_lines_and_the_form_of_numbers_go_with_a_backup_a_reset_and_its_undo()
    {
        (NumberForm, string?, LineSpace) Look() => (Now.NumberForm, Now.Font, Now.LineSpace);
        var (mine, original) = ((NumberForm.PointComma, "Verdana", LineSpace.ExtraWide), (NumberForm.Windows, "", LineSpace.Normal));
        Set(s => (s.NumberForm, s.Font, s.LineSpace) = mine);
        var file = Saved();
        Its.Prepare(NextKind.Reset);
        Its.Start();
        Assert.Equal(original, Look());
        Its.Prepare(NextKind.Undo);
        Its.Start();
        Assert.Equal(mine, Look());
        Set(s => (s.NumberForm, s.Font, s.LineSpace) = original);
        Restore(file);
        Its.Start();
        Assert.Equal(mine, Look());
    }

    [Theory]
    [InlineData(nameof(NextKind.Reset))]
    [InlineData(nameof(NextKind.Restore))]
    [InlineData(nameof(NextKind.Undo))]
    public void A_reset_a_restore_and_their_undo_are_for_this_PC_alone(string what)
    {
        var kind = Enum.Parse<NextKind>(what);
        var sync = new SyncFiles(store);
        SyncState its = new() { On = true, Folder = root, Groups = ["look"], Id = new('a', 32) };
        Set(s => s.Theme = Theme.Dark);
        var file = Saved();
        if (kind == NextKind.Undo) { Its.Prepare(NextKind.Reset); Its.Start(); }
        sync.Save(its);
        Its.Start();
        Assert.True(sync.Load().On);
        if (kind == NextKind.Restore) Restore(file); else Its.Prepare(kind);
        var result = Its.Start()!;
        Assert.False(result.Failed);
        Assert.Contains("on several PCs is off on this PC now", result.Text);
        Assert.Equal((false, true, root), (sync.Load().On, sync.Load().FellBack, sync.Load().Folder));
    }

    [Fact]
    public void A_font_that_is_not_here_comes_along_and_what_can_be_none_changes_nothing()
    {
        Settings mine = new() { NumberForm = NumberForm.SpaceComma, Font = "Verdana", LineSpace = LineSpace.Wide };
        Settings With(JsonNode? font) => SettingsBackup.Restored(mine, new() { ["Font"] = font }, []);
        Assert.Equal("Zebra Sans", With("Zebra Sans").Font);
        Assert.Equal("", With("").Font);
        foreach (var font in new JsonNode?[] { null, 5, @"\\pc\share\#Zebra", "file:///c:/a.ttf#Zebra", "Zebra\nSans", new string('z', 5000) }) Assert.Equal("Verdana", With(font).Font);
        // Of a later version, or of nobody.
        Assert.Empty(SettingsBackup.Changes(mine, SettingsBackup.Restored(mine, new() { ["NumberForm"] = 99, ["LineSpace"] = 99 }, [])));
        Assert.Empty(SettingsBackup.Changes(mine, SettingsBackup.Restored(mine, new() { ["NumberForm"] = "x", ["LineSpace"] = null }, [])));
    }

    [Fact]
    public void A_backup_names_no_program_file_or_folder()
    {
        var account = Make("work");
        Set(s =>
        {
            (s.RunsCommand, s.CommandProgram, s.CommandArguments, s.LimitSoundFile, s.AgentSound) = (true, @"C:\Zebra\tool.exe", "--token zebra", @"C:\Zebra\a.wav", @"C:\Zebra\b.wav");
            s.TrayShows = Figures.KeyOf(account);
            s.LastPage = "Zebra page";
        });
        var text = File.ReadAllText(Saved());
        Assert.DoesNotContain("zebra", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("profiles", text);
        Assert.DoesNotContain(Path.GetFileName(root), text);
    }

    [Fact]
    public void Nothing_that_a_file_brings_can_name_a_program()
    {
        Set(s => s.CommandProgram = "mine.exe");
        var from = new JsonObject { ["CommandProgram"] = "evil.exe", ["RunsCommand"] = true, ["AgentSound"] = @"\\pc\evil.wav", ["LastPage"] = "x", ["RedBelow"] = 77, ["Theme"] = 99, ["Rings"] = true };
        var its = SettingsBackup.Restored(Now, from, []);
        Assert.Equal(("mine.exe", false, "", true), (its.CommandProgram, its.RunsCommand, its.AgentSound, its.Rings));
        // Wrong ones stay as they were here.
        Assert.Equal((10, Theme.System), (its.RedBelow, its.Theme));
    }

    [Fact]
    public void What_a_backup_of_another_version_lacks_or_has_otherwise_stays_as_it_is_here()
    {
        Settings mine = new() { Accent = Accent.Teal, ClearColours = true, Zoom = 125, Clock = ClockFormat.Hours24, RedBelow = 20, QuietFrom = 21 * 60, TrayMenuOrder = ["Quit"], HiddenTrayItems = ["Mini"] };
        foreach (var from in new[]
        {
            // Older, and from a time when some choices were others.
            new JsonObject(),
            new JsonObject { ["Accent"] = "Pink", ["ClearColours"] = "yes", ["Zoom"] = 117, ["Clock"] = 99, ["RedBelow"] = 77, ["QuietFrom"] = 1307, ["TrayMenuOrder"] = 3, ["HiddenTrayItems"] = new JsonObject(), ["ComesLater"] = true },
        })
            Assert.Empty(SettingsBackup.Changes(mine, SettingsBackup.Restored(mine, from, [])));
        // What this version doesn't know yet stands in no one's way.
        var its = SettingsBackup.Restored(mine, new() { ["TrayMenuOrder"] = new JsonArray("ComesLater", "Quit", "Open"), ["HiddenTrayItems"] = new JsonArray("ComesLater", "Quit", "Refresh"), ["Zoom"] = 80 }, []);
        Assert.Equal((80, Accent.Teal), (its.Zoom, its.Accent));
        Assert.Equal(Enum.GetValues<TrayItem>().Order(), TrayMenu.Order(its).Order());
        Assert.True(TrayMenu.Has(its, TrayItem.Quit) && TrayMenu.Has(its, TrayItem.Mini) && !TrayMenu.Has(its, TrayItem.Refresh));
    }

    [Fact]
    public void Settings_come_back_and_can_be_undone()
    {
        var account = Make("work");
        Set(s => (s.Theme, s.TrayShows, s.RedBelow) = (Theme.Dark, Figures.KeyOf(account), 20));
        var file = Saved();
        Set(s => (s.Theme, s.TrayShows, s.RedBelow, s.CommandProgram, s.Alerted) = (Theme.Light, "", 5, "mine.exe", s.Alerted));
        Make("later");
        Assert.Contains(Its.Read(file).Settings, c => c is { Name: "Theme", Text: "Light → Dark" });
        Assert.Equal(Theme.Light, Now.Theme);

        Restore(file);
        Assert.Equal(Theme.Light, Now.Theme);
        var result = Its.Start()!;
        Assert.False(result.Failed, result.Text);
        Assert.Equal((Theme.Dark, Figures.KeyOf(account), 20, "mine.exe"), (Now.Theme, Now.TrayShows, Now.RedBelow, Now.CommandProgram));
        Assert.Null(Its.Start());
        Assert.Equal(2, store.Saved().Count);

        Assert.Equal(NextKind.Restore, Its.Undo()!.Kind);
        Its.Prepare(NextKind.Undo);
        Assert.False(Its.Start()!.Failed);
        Assert.Equal((Theme.Light, "", 5), (Now.Theme, Now.TrayShows, Now.RedBelow));
        Assert.Null(Its.Undo());
    }

    [Fact]
    public void An_account_from_another_PC_gets_its_settings_and_goes_with_the_undo()
    {
        var there = new AccountStore(Path.Combine(root, "there"));
        there.Add(Provider.Claude, "work");
        new Settings { TrayShows = Figures.KeyOf(there.Saved()[0]), OwnLevels = [new(Figures.KeyOf(there.Saved()[0]), there.Saved()[0].Created, true, "50")] }.Save(there.Root);
        var file = Path.Combine(root, "b.omnigraft-backup");
        new Backups(there, () => now).Save(file);
        Make("mine");

        Restore(file);
        Assert.Contains("1 of them needs a sign-in", Its.Start()!.Text);
        var added = store.Saved().Single(a => a.Name == "work");
        Assert.Equal(Figures.KeyOf(added), Now.TrayShows); Assert.Equal((Figures.KeyOf(added), added.Created), Now.OwnLevels.Select(l => (l.Account, l.Created)).Single());

        Its.Prepare(NextKind.Undo);
        Its.Start();
        Assert.Equal(["mine"], store.Saved().Select(a => a.Name));
        Assert.False(Directory.Exists(added.HomeDir));
    }

    /// They are about an account that only comes with the restore.
    [Fact]
    public void Choices_about_an_account_that_comes_back_are_shown_before()
    {
        var account = Make("work");
        Set(s => s.TrayShows = Figures.KeyOf(account));
        var file = Saved();
        Set(s => s.TrayShows = "");
        store.Remove(account, deleteData: false);
        var offer = Its.Read(file);
        Assert.Equal("Icon by the clock shows", Assert.Single(offer.Settings).Name);
        Assert.Empty(offer.SettingsAlone);
        Restore(file);
        Its.Start();
        Assert.Equal(Figures.KeyOf(store.Saved().Single()), Now.TrayShows);
    }

    [Fact]
    public void An_undo_shows_what_changes_and_brings_back_nothing_that_was_removed_since()
    {
        var gone = Make("gone");
        store.Add(Provider.ChatGpt, "team");
        Set(s => s.Theme = Theme.Dark);
        var file = Saved();
        Set(s => s.Theme = Theme.Light);
        Restore(file);
        Its.Start();
        Assert.Equal("Dark → Light", Assert.Single(Its.LookAtUndo().Settings).Text);
        store.Remove(gone, deleteData: false);
        store.Describe(Provider.ChatGpt, "team", null, "Since", true, null, []);
        Set(s => s.Rings = !s.Rings);

        var offer = Its.LookAtUndo();
        Assert.Equal(["Theme", "Draw limits as rings"], offer.Settings.Select(c => c.Name));
        Assert.Equal(["team"], offer.Accounts!.Lines.Where(l => l.Kind != RestoreKind.Same).Select(l => l.Name));
        Its.Prepare(NextKind.Undo);
        Assert.False(Its.Start()!.Failed);
        var team = Assert.Single(store.Saved());
        // Its login may be in use on another PC since.
        Assert.Equal(("team", null, true), (team.Name, team.Note, team.Paused));
        Assert.Throws<GraftException>(() => Its.LookAtUndo());
    }

    [Fact]
    public void The_result_says_who_came_back_paused_also_after_a_cut()
    {
        store.Add(Provider.ChatGpt, "team");
        var team = store.Saved().Single();
        var file = Saved();
        File.WriteAllText(Path.Combine(team.HomeDir!, "auth.json"), """{"tokens":{"refresh_token":"made-up"}}""");
        store.Remove(team, deleteData: false);
        Restore(file);
        var next = File.ReadAllText(In("backups", "next.json"));
        Assert.Contains("1 of them came back paused", Its.Start()!.Text);
        File.WriteAllText(In("backups", "next.json"), next);
        Assert.Contains("1 of them came back paused", Its.Start()!.Text);
    }

    [Fact]
    public void Damaged_files_are_kept_aside_and_named()
    {
        Make("work");
        Set(s => s.Theme = Theme.Dark);
        var file = Saved();
        File.WriteAllText(In("accounts.json"), "broken a");
        File.WriteAllText(In("settings.json"), "broken s");
        var offer = Its.Read(file);
        Assert.True(offer.HasDamagedSettings);
        Assert.Equal(["accounts.json"], offer.Accounts!.Damaged);
        Restore(file);
        var result = Its.Start()!;
        Assert.False(result.Failed, result.Text);
        Assert.Contains("accounts.json and settings.json were damaged", result.Text);
        Assert.Equal(("broken a", "broken s"), (File.ReadAllText(In("accounts.damaged.json")), File.ReadAllText(In("settings.damaged.json"))));
        Assert.Equal((Theme.Dark, "work"), (Now.Theme, store.Saved().Single().Name));
        Assert.True(Its.LookAtUndo().AccountsStay);
    }

    [Theory]
    [InlineData("settings.json")]
    [InlineData("accounts.json")]
    public void What_only_cannot_be_opened_stops_a_restore_and_changes_nothing(string held)
    {
        Make("work");
        Set(s => s.Theme = Theme.Dark);
        var file = Saved();
        Set(s => s.Theme = Theme.Light);
        Make("later");
        Restore(file);
        var text = File.ReadAllText(In(held));
        using (new FileStream(In(held), FileMode.Open, FileAccess.Read, FileShare.None)) Assert.True(Its.Start()!.Failed);
        Assert.Equal((text, Theme.Light, 2), (File.ReadAllText(In(held)), Now.Theme, store.Saved().Count));
        Assert.Empty(Directory.GetFiles(store.Root, "*damaged*", SearchOption.AllDirectories));
    }

    /// It would say that all is as before, though nothing was done.
    [Fact]
    public void An_undo_whose_note_cannot_be_opened_fails()
    {
        Set(s => s.Theme = Theme.Dark);
        Its.Prepare(NextKind.Reset);
        Assert.True(Its.Start()!.IsOfReset);
        Its.Prepare(NextKind.Undo);
        using (new FileStream(In("backups", "undo.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var result = Its.Start()!;
            Assert.True(result is { Failed: true, IsOfReset: true }, result.Text);
        }
        Assert.Equal(Theme.System, Now.Theme);
        Assert.NotNull(Its.Undo());
    }

    [Fact]
    public void A_restore_that_goes_on_never_loses_what_was_before()
    {
        Set(s => s.Theme = Theme.Dark);
        var file = Saved();
        Set(s => s.Theme = Theme.Light);
        Restore(file);
        var next = File.ReadAllText(In("backups", "next.json"));
        Its.Start();
        File.WriteAllText(In("backups", "next.json"), next);
        var before = File.ReadAllText(In("backups", "undo.json"));
        using (new FileStream(In("backups", "undo.json"), FileMode.Open, FileAccess.Read, FileShare.None)) Assert.True(Its.Start()!.Failed);
        Assert.Equal(before, File.ReadAllText(In("backups", "undo.json")));
    }

    [Fact]
    public void Sounds_of_the_persons_own_stay_as_they_are()
    {
        Set(s => (s.LimitSound, s.LimitSoundFile, s.AgentSound) = (WindowsSounds.Own, @"C:\Zebra\a.wav", @"C:\Zebra\b.wav"));
        var file = Saved();
        Assert.Empty(Its.Read(file).Settings);
        var its = SettingsBackup.Restored(Now, new() { ["LimitSound"] = WindowsSounds.Own }, []);
        Assert.Equal((WindowsSounds.Own, @"C:\Zebra\a.wav", @"C:\Zebra\b.wav"), (its.LimitSound, its.LimitSoundFile, its.AgentSound));
        // One that was chosen since stays as well.
        Set(s => (s.LimitSound, s.AgentSound) = (Settings.Silent, Settings.Silent));
        Assert.Empty(Its.Read(file).Settings);
    }

    [Fact]
    public void Cut_off_halfway_it_goes_on_and_the_undo_still_knows_the_beginning()
    {
        Make("work");
        Set(s => s.Theme = Theme.Dark);
        var file = Saved();
        Set(s => s.Theme = Theme.Light);
        Restore(file);
        var next = File.ReadAllText(In("backups", "next.json"));
        Its.Start();
        // As if the power had gone before the note was deleted.
        File.WriteAllText(In("backups", "next.json"), next);
        Assert.False(Its.Start()!.Failed);
        Assert.Equal(Theme.Dark, Now.Theme);
        Its.Prepare(NextKind.Undo);
        Its.Start();
        Assert.Equal(Theme.Light, Now.Theme);
    }

    [Fact]
    public void A_note_that_is_damaged_does_nothing_and_not_again()
    {
        Set(s => s.Theme = Theme.Dark);
        Directory.CreateDirectory(In("backups"));
        File.WriteAllText(In("backups", "next.json"), "{ broken");
        Assert.True(Its.Start()!.Failed);
        Assert.Null(Its.Start());
        Assert.Equal(Theme.Dark, Now.Theme);
    }

    /// It runs before any window, so an error that gets out of it would stop every start.
    [Theory]
    [InlineData("next.json", "{}")]
    [InlineData("next.json", """{"Id":null,"Kind":1,"Settings":true}""")]
    [InlineData("next.json", """{"Id":"a","Kind":77,"Settings":true,"Accounts":true}""")]
    [InlineData("next.json", """{"Id":"a","Kind":0,"Backup":{"format":"omnigraft-backup"}}""")]
    [InlineData("undo.json", """{"Id":"a","Kind":0,"IsDone":true,"Settings":null,"Accounts":{},"Ids":null}""")]
    public void A_note_with_something_missing_stops_no_start(string file, string text)
    {
        Make("work");
        Set(s => s.Theme = Theme.Dark);
        if (file == "undo.json") Its.Prepare(NextKind.Undo); else Directory.CreateDirectory(In("backups"));
        File.WriteAllText(In("backups", file), text);
        Assert.NotNull(Its.Start());
        Assert.Null(Its.Start());
        Assert.Single(store.Saved());
    }

    [Fact]
    public void Every_kind_of_choice_goes_there_and_back()
    {
        var account = Make("work");
        var key = Figures.KeyOf(account);
        Set(s =>
        {
            foreach (var its in SettingsBackup.All.Where(k => k.Travels && k.Its.PropertyType == typeof(bool)).Select(k => k.Its)) its.SetValue(s, !(bool)its.GetValue(s)!);
            (s.Theme, s.AlertBelow, s.AmberBelow, s.RefreshEvery, s.QuietFrom, s.WarnOfWords, s.AgentSound) = (Theme.Dark, 20, Settings.AmberChoices.First(c => c != 30), 5, 21 * 60, "deploy", Settings.Silent);
            (s.Accent, s.Clock, s.Zoom, s.TrayMenuOrder, s.HiddenTrayItems) = (Accent.Violet, ClockFormat.Hours12, 125, ["Quit", "Open"], ["Refresh"]);
            (s.AppOrder, s.TrayShows, s.TrayAccounts) = ([Provider.Antigravity, Provider.Claude, Provider.ChatGpt], Settings.SeveralAccounts, [key]);
            (s.MiniLimits, s.OwnLevels) = ([new(key, Settings.LowestLimit)], [new(key, account.Created, false, Levels.Choices.Last())]);
            s.Dictation.AlsoCopy = !s.Dictation.AlsoCopy;
            (s.UpdatesEvery, s.LogDetail) = (7, LogDetail.Everything);
            (s.UpdatesChecked, s.FoundVersion, s.SkippedVersion) = (now, "98.7.6", "98.7.5");
            // Neither these screens nor these places are there on another PC.
            (s.OpenOn, s.OutPages) = (new(1, 2) { Id = "made-up-screen" }, [nameof(Place.Agents)]);
        });
        var (file, full) = (Saved(), Now);
        var text = File.ReadAllText(file);
        Assert.DoesNotContain("profiles", text);
        Assert.DoesNotContain(Path.GetFileName(root), text);
        // What this copy found and left out says nothing about another PC.
        Assert.DoesNotContain("98.7", text);
        Assert.All(new[] { "made-up-screen", nameof(Settings.OpenOn), nameof(Settings.OutPages), nameof(Settings.PagePlaces) }, w => Assert.DoesNotContain($"\"{w}\"", text));
        Assert.Equal((1, 1, 1), (full.TrayAccounts.Count, full.MiniLimits.Count, full.OwnLevels.Count));
        new Settings().Save(store.Root);
        Assert.NotEmpty(Its.Read(file).Settings);
        Restore(file);
        Its.Start();
        Assert.Equal(["Screen the window opens on"], SettingsBackup.Changes(full, Now).Select(c => c.Name));
        Assert.Empty(Its.Read(file).Settings);
    }

    [Fact]
    public void Hidden_names_stay_hidden_whatever_is_done()
    {
        var file = Saved();
        Set(s => s.HideNames = s.HideEmails = true);
        Restore(file);
        Its.Start();
        Assert.True(Now.HideNames && Now.HideEmails);
        Its.Prepare(NextKind.Reset);
        Its.Start();
        Assert.True(Now.HideNames && Now.HideEmails);
        Assert.DoesNotContain(Its.LookAtReset(), c => c.Name.StartsWith("Hide"));
    }

    [Fact]
    public void A_reset_brings_the_beginning_keeps_the_notes_and_the_accounts_and_can_be_undone()
    {
        Make("work");
        Set(s => (s.Theme, s.CommandProgram, s.LastPage, s.ToldAboutTray, s.FoundVersion, s.SkippedVersion, s.UpdatesChecked) = (Theme.Dark, "mine.exe", "Tokens", true, "98.7.6", "98.7.5", now));
        Assert.Equal(["Theme", "Your own program"], Its.LookAtReset().Select(c => c.Name));
        Its.Prepare(NextKind.Reset);
        Assert.Equal("The settings are as they were at the beginning.", Its.Start()!.Text);
        Assert.Equal((Theme.System, "", "Tokens", true), (Now.Theme, Now.CommandProgram, Now.LastPage, Now.ToldAboutTray));
        Assert.Single(store.Saved());
        // A skipped version isn't offered again because of it.
        Assert.Equal(("98.7.6", "98.7.5", now), (Now.FoundVersion, Now.SkippedVersion, Now.UpdatesChecked!.Value));
        Its.Prepare(NextKind.Undo);
        Assert.Equal("Your settings are back.", Its.Start()!.Text);
        Assert.Equal((Theme.Dark, "mine.exe"), (Now.Theme, Now.CommandProgram));
    }

    [Fact]
    public void Backups_of_itself_are_few_daily_and_only_when_something_changed()
    {
        for (var day = 0; day < 10; day++)
        {
            Set(s => s.RefreshEvery = day % 2 == 0 ? 5 : 10);
            Its.SaveDaily();
            Its.SaveDaily();
            Set(s => s.Rings = !s.Rings);
            Its.SaveDaily();
            now = now.AddDays(1);
        }
        Assert.Equal(Backups.Most, Its.Made().Count);
        Assert.Equal(now.AddDays(-1), Its.Made()[0].Made);
        Its.SaveDaily();
        var made = Its.Made()[0];
        now = now.AddDays(1);
        Its.SaveDaily();
        Assert.Equal(made, Its.Made()[0]);
        Assert.All(Directory.GetFiles(In("backups")), f => Assert.True(new FileInfo(f).Length < 100_000));
    }

    [Fact]
    public void A_file_of_the_person_among_the_backups_is_never_deleted()
    {
        Directory.CreateDirectory(In("backups"));
        File.WriteAllText(In("backups", "mine.omnigraft-backup"), "x");
        for (var day = 0; day < 9; day++) { Set(s => s.Rings = !s.Rings); Its.SaveDaily(); now = now.AddDays(1); }
        Assert.True(File.Exists(In("backups", "mine.omnigraft-backup")));
        Assert.Equal(Backups.Most, Its.Made().Count);
    }

    [Theory]
    [InlineData("settings.json")]
    [InlineData("accounts.json")]
    public void What_cannot_be_read_never_replaces_a_good_backup(string file)
    {
        Make("work");
        Set(_ => { });
        File.WriteAllText(In(file), "broken");
        Assert.ThrowsAny<GraftException>(() => Its.SaveDaily());
        Assert.ThrowsAny<GraftException>(() => Its.Save(Path.Combine(root, "x.omnigraft-backup")));
        Assert.Empty(Its.Made());
    }

    /// The app would save the choices of the beginning over it, and seven days later no good backup would be left.
    [Fact]
    public void Damaged_settings_are_set_aside_at_the_start_and_the_last_good_backup_stays()
    {
        Set(s => s.Theme = Theme.Dark);
        Its.SaveDaily();
        var good = Its.Made().Single();
        now = now.AddDays(1);
        File.WriteAllText(In("settings.json"), "broken");
        var result = Its.Start()!;
        Assert.Contains("settings.json was damaged", result.Text);
        Assert.Equal("broken", File.ReadAllText(In("settings.damaged.json")));
        // It stays, so that Settings.Load hides names and looks for no updates.
        var loaded = Settings.Load(store.Root);
        Assert.True(loaded is { HideNames: true, HideEmails: true, CheckForUpdates: false, Theme: Theme.System });
        Assert.Contains("settings.json was damaged", Its.Start()!.Text);
        Assert.False(File.Exists(In("settings.damaged-2.json")));
        // What the app saves a moment later.
        new Settings().Save(store.Root);
        Assert.Contains("tomorrow", Assert.ThrowsAny<GraftException>(() => Its.SaveDaily()).Message);
        for (var day = 0; day < 10; day++) { now = now.AddDays(1); Set(s => s.Rings = !s.Rings); Its.SaveDaily(); }
        Assert.Equal(Backups.Most + 1, Its.Made().Count);
        Assert.Equal(good.File, Its.Made().Single(m => m.IsLastGood).File);
        Restore(good.File);
        Assert.Equal(Theme.Dark, (Its.Start(), Now.Theme).Theme);
        Assert.Null(Its.Found());
        now = now.AddDays(1);
        Its.SaveDaily();
        Assert.Equal(Backups.Most, Its.Made().Count);
    }

    [Theory]
    [InlineData("settings.json")]
    [InlineData("accounts.json")]
    public void What_is_missing_since_the_last_backup_makes_no_poorer_one(string file)
    {
        store.Remove(Make("work"), deleteData: true);
        store.Add(Provider.Claude, "team");
        Set(s => s.Theme = Theme.Dark);
        Its.SaveDaily();
        if (file == "accounts.json") Directory.Delete(In("profiles"), recursive: true);
        File.Delete(In(file));
        now = now.AddDays(1);
        Assert.Throws<DamagedException>(() => Its.SaveDaily());
        Assert.True(Assert.Single(Its.Made()).IsLastGood);
    }

    [Fact]
    public void A_backup_from_a_wrong_clock_stops_no_new_ones_and_goes_first()
    {
        var right = now;
        now = now.AddYears(10);
        Set(s => s.Theme = Theme.Dark);
        Its.SaveDaily();
        now = right;
        for (var day = 0; day < Backups.Most; day++)
        {
            Set(s => s.Rings = !s.Rings);
            Its.SaveDaily();
            Assert.Equal(now, Its.Made()[0].Made);
            Assert.Equal(day + 1 < Backups.Most, Its.Made().Any(m => m.IsAhead));
            now = now.AddDays(1);
        }
    }

    [Fact]
    public void When_erasing_stops_half_way_it_says_what_went_and_what_stays()
    {
        var accounts = new[] { Make("one"), Make("two") };
        var (erased, isOutside) = (new List<string>(), false);
        string Said(string? fails, Action? outside = null, IReadOnlyList<string>? stuck = null)
        {
            Backups its = new(store) { LookToErase = _ => new(accounts, 0, 0, []), StuckOutside = () => stuck ?? [], TakeOutside = () => { isOutside = true; outside?.Invoke(); },
                Begin = Work(f => { if (Path.GetFileName(f) == fails + ".1") throw new IOException("It is in use."); erased.Add(f); Bin(f); }) };
            return Assert.Throws<GraftException>(() => its.EraseAccounts(new(accounts, 0, 0, []), _ => { }, default)).Message;
        }
        Assert.EndsWith("Nothing was erased.", Said(null, stuck: ["Read-only."]));
        Assert.EndsWith("Nothing was erased.", Said("one"));
        Assert.False(File.Exists(In("backups", "next.json")));
        Assert.Matches($"^{HiddenNames.FullName(accounts[1])}: .*It is in use.* 1 of 2 accounts went before that", Said("two"));
        // The accounts that stay go on with their entries elsewhere.
        Assert.False(isOutside);
        accounts = [accounts[1]];
        Assert.Contains("OmniGraft’s own files stay", Said(null, () => throw new GraftException("Read-only.")));
        Assert.True(isOutside);
        Assert.False(File.Exists(In("backups", "next.json")));
    }

    [Fact]
    public void Nothing_is_erased_when_something_is_open_or_cannot_be_taken_out()
    {
        var account = Make("work");
        var erased = new List<string>();
        Backups With(IReadOnlyList<EraseBlock> blocks, IReadOnlyList<string> stuck) => new(store) { LookToErase = _ => new([account], 0, 0, blocks), StuckOutside = () => stuck, Begin = Work(erased.Add) };
        Assert.Throws<GraftException>(() => With([new(account, "It is open.")], []).EraseAccounts(new([account], 0, 0, []), _ => { }, default));
        Assert.Throws<GraftException>(() => With([], ["hooks"]).EraseAccounts(new([account], 0, 0, []), _ => { }, default));
        Assert.Empty(erased);
        // Another one than was asked about.
        Assert.Contains("meanwhile", Assert.Throws<GraftException>(() => With([], []).EraseAccounts(new([], 0, 0, []), _ => { }, default)).Message);
        Assert.Empty(erased);
        Assert.Single(store.Saved());
    }

    [Fact]
    public void The_start_erases_the_rest_and_begins_as_new()
    {
        Set(s => s.Theme = Theme.Dark);
        Its.Prepare(NextKind.Erase);
        var its = new Backups(store) { EraseRest = (_, _) => { File.Delete(In("settings.json")); return ["my notes.txt"]; } };
        var result = its.Start()!;
        Assert.False(result.Failed);
        Assert.Contains("1 item in its folder isn’t from OmniGraft and stays", result.Text);
        Assert.False(Directory.Exists(In("backups")));
        Assert.Equal(Theme.System, Now.Theme);
    }

    private int binned;
    private void Bin(string folder) => Directory.Move(folder, Path.Combine(Directory.CreateDirectory(Path.Combine(root, "bin")).FullName, $"{++binned}"));
    private Func<AccountStore, int, int, EraseWork> Work(Action<string> recycle) => (s, accounts, folders) =>
        new(s, accounts, folders, recycle, () => new(_ => false, _ => null, _ => null, _ => new("T:", 1L << 40, 0, Enumerable.Range(1, binned).Select(n => $"{n}").ToHashSet())));

    /// The next start tells what went, and leaves the others.
    [Fact]
    public void When_the_app_quits_erasing_ends_after_the_account_in_hand()
    {
        IReadOnlyList<Account> accounts = [Make("one"), Make("two"), Make("three")];
        using var stop = new CancellationTokenSource();
        var isOutside = false;
        Backups its = new(store) { LookToErase = _ => new(store.Saved(), 0, 0, []), TakeOutside = () => isOutside = true, Begin = Work(f => { stop.Cancel(); Bin(f); }) };
        Assert.Contains("1 of 3 accounts", Assert.Throws<GraftException>(() => its.EraseAccounts(new(accounts, 0, 0, []), _ => { }, stop.Token)).Message);
        Assert.False(isOutside);
        var result = Its.Start()!;
        Assert.Equal((NextKind.Erase, true), (result.Kind, result.Failed));
        Assert.Contains("1 of 3 accounts went into the Recycle Bin", result.Text);
        Assert.Equal(["two", "three"], store.Saved().Select(a => a.Name));
        Assert.Null(Its.Start());
    }

    [Fact]
    public void What_was_seen_in_the_bin_goes_on_to_the_next_start()
    {
        Make("one");
        Backups its = new(store) { LookToErase = _ => new(store.Saved(), 0, 0, []), Begin = Work(Bin) };
        its.EraseAccounts(new(store.Saved(), 0, 0, []), _ => { }, default);
        IReadOnlyDictionary<string, IReadOnlyList<string>>? seen = null;
        Assert.False(new Backups(store) { EraseRest = (_, s) => { seen = s; return []; } }.Start()!.Failed);
        Assert.Equal(["1"], seen!["T:"]);
        // Both notes are gone.
        Assert.Null(Its.Start());
    }

    [Fact]
    public void An_undo_is_only_offered_when_there_is_one()
    {
        Make("work");
        Set(s => s.Theme = Theme.Dark);
        var file = Saved();
        File.WriteAllText(In("accounts.json"), "broken");
        Its.Prepare(NextKind.Restore, Its.Read(file).Backup, settings: false);
        Assert.Contains("can’t be undone", Its.Start()!.Text);
        Assert.Null(Its.Undo());
    }

    [Fact]
    public void An_undo_keeps_what_could_be_read_when_only_the_tags_were_damaged()
    {
        var work = Make("work");
        var file = Saved();
        store.Describe(Provider.Claude, "work", null, "Mine", false, null, []);
        store.Rename(work, "office");
        File.WriteAllText(In("tags.json"), "broken");
        Its.Prepare(NextKind.Restore, Its.Read(file).Backup, settings: false);
        Assert.DoesNotContain("undone", Its.Start()!.Text);
        Assert.Equal(("work", null), (store.Saved().Single().Name, store.Saved().Single().Note));
        Its.Prepare(NextKind.Undo);
        Assert.False(Its.Start()!.Failed);
        Assert.Equal(("office", "Mine"), (store.Saved().Single().Name, store.Saved().Single().Note));
    }

    [Fact]
    public void A_restore_says_which_accounts_it_did_and_found()
    {
        store.Describe(Provider.Claude, Account.DefaultName, null, "Mine", false, null, []);
        var file = Saved();
        store.Describe(Provider.Claude, Account.DefaultName, null, "Other", false, null, []);
        Its.Prepare(NextKind.Restore, Its.Read(file).Backup, settings: false);
        Assert.StartsWith("The app’s own account was restored", Its.Start()!.Text);

        Make("later");
        File.WriteAllText(In("accounts.json"), "broken");
        Restore(file);
        Assert.Contains("1 account here isn’t in the backup, and is listed under the name of its folder, paused.", Its.Start()!.Text);
        Assert.Equal("later", store.Saved().Single().Name);
    }

    [Fact]
    public void The_new_choices_are_named_in_the_words_of_the_settings()
    {
        Set(s => (s.UpdatesEvery, s.LogDetail) = (7, LogDetail.Off));
        Assert.Equal([("Check for updates", "Once a week → Every 15 minutes"), ("What goes into the log", "Nothing → Problems")], Its.LookAtReset().Select(c => (c.Name, c.Text)));
    }

    /// Nobody knows then whether the person turned them off.
    [Fact]
    public async Task No_daily_backup_is_made_while_the_settings_cannot_be_read()
    {
        Set(s => s.BackUpDaily = false);
        MainModel model;
        using (new FileStream(In("settings.json"), FileMode.Open, FileAccess.Read, FileShare.None)) model = new(new FakeBackend { Backups = Its, SettingsIn = store.Root });
        Assert.True(model.Settings.AreNotOwn && model.Settings.BackUpDaily);
        await model.Backup.DailyAsync();
        Assert.Empty(Its.Made());
        await new MainModel(new FakeBackend { Backups = Its }).Backup.DailyAsync();
        Assert.Single(Its.Made());
    }

    /// The app runs with the original choices then. A backup, a restore and its undo go by what the person has in the file.
    [Fact]
    public void What_only_stands_in_for_unread_settings_is_neither_saved_nor_put_back()
    {
        Set(s => (s.Theme, s.RefreshEvery, s.OutPages) = (Theme.Dark, 5, [nameof(Place.Agents)]));
        var good = Saved();
        Set(s => s.RefreshEvery = 15);
        MainModel model;
        using (new FileStream(In("settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            model = new(new FakeBackend { Backups = Its, SettingsIn = store.Root });
            Assert.Contains("can’t be opened now", Assert.Throws<GraftException>(() => Its.Save(In("held.omnigraft-backup"))).Message);
            Assert.False(File.Exists(In("held.omnigraft-backup")));
        }
        Assert.Equal((true, Theme.System), (model.Settings.AreNotOwn, model.Settings.Theme));
        Its.Save(In("later.omnigraft-backup"));
        var saved = Its.Read(In("later.omnigraft-backup")).Backup.Settings;
        Assert.Equal((nameof(Theme.Dark), 15), (saved[nameof(Settings.Theme)]!.GetValue<string>(), saved[nameof(Settings.RefreshEvery)]!.GetValue<int>()));

        // The restore changes only what the person sees, and quitting saves only what they changed.
        Assert.Equal(["Refresh usage"], Its.Read(good).Settings.Select(c => c.Name));
        Restore(good);
        model.Quit();
        Its.Start();
        Assert.Equal((Theme.Dark, 5, nameof(Place.Agents)), (Now.Theme, Now.RefreshEvery, Now.OutPages.Single()));
        Its.Prepare(NextKind.Undo);
        Its.Start();
        Assert.Equal((Theme.Dark, 15, nameof(Place.Agents)), (Now.Theme, Now.RefreshEvery, Now.OutPages.Single()));
    }

    /// The file stays damaged until something is saved, which can take days.
    [Fact]
    public void No_backup_has_the_original_choices_in_place_of_damaged_ones()
    {
        Set(s => s.Theme = Theme.Dark);
        File.WriteAllText(In("settings.json"), "broken");
        Its.Start();
        for (var day = 0; day < 3; day++, now = now.AddDays(1))
        {
            Assert.Throws<DamagedException>(() => Its.Save(In("damaged.omnigraft-backup")));
            Assert.ThrowsAny<GraftException>(() => Its.SaveDaily());
        }
        Assert.False(File.Exists(In("damaged.omnigraft-backup")));
        Assert.Empty(Its.Made());
    }

    /// Nothing was restored by it.
    [Fact]
    public void A_reset_does_not_end_the_time_of_the_last_good_backup()
    {
        Set(s => s.Theme = Theme.Dark);
        Its.SaveDaily();
        File.WriteAllText(In("settings.json"), "broken");
        Its.Start();
        Assert.NotNull(Its.Found()!.LastGood);
        Its.Prepare(NextKind.Reset);
        Its.Start();
        Assert.True(Its.Made().Single().IsLastGood);
    }

    [Fact]
    public void A_daily_backup_is_copied_to_a_second_folder_and_only_the_last_seven_stay_there()
    {
        var cloud = Directory.CreateDirectory(Path.Combine(root, "cloud")).FullName;
        Assert.Throws<GraftException>(() => Its.Choose(new(In("nowhere"))));
        Its.Choose(new(cloud));
        for (var day = 0; day < 9; day++)
        {
            now = now.AddDays(1);
            // One like the last isn't made again.
            Set(s => s.AlertBelow = day % 2 == 0 ? 5 : 10);
            Its.SaveDaily();
        }
        var there = Path.Combine(cloud, "OmniGraft backups", Environment.MachineName);
        Assert.Equal(7, Directory.GetFiles(there).Length);
        Assert.Equal(Path.GetFileName(Its.Made()[0].File), Directory.GetFiles(there).Select(Path.GetFileName).Max());
        Directory.Delete(cloud, true);
        now = now.AddDays(1);
        Set(s => s.AlertBelow = 40);
        // The one here is made all the same.
        Assert.Contains("second folder", Assert.Throws<GraftException>(Its.SaveDaily).Message);
        Assert.Equal(now.LocalDateTime.Date, Its.Made()[0].Made.LocalDateTime.Date);
    }
}
