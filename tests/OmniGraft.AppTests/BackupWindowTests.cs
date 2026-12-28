using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    private static async Task<(PageWindow Window, BackupBox Box, MainModel Model)> BackupPage(Func<DemoBackend>? make = null)
    {
        var model = new MainModel((make ?? (() => new()))());
        await model.LoadAsync();
        var page = new SettingsPage(model);
        var window = new PageWindow(page) { Left = -20_000, Top = 0, Width = 1000, Height = 700, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        page.Choose(page.BackupAndReset);
        await Seen(window, () => model.Backup.Made.Count > 0);
        await Idle(window);
        return (window, page.BackupPart, model);
    }

    private static async Task Seen(Window window, Func<bool> done)
    {
        for (var i = 0; !done(); i++) { Assert.True(i < 200, "It never came."); await Task.Delay(25); }
        await Idle(window);
    }

    [Fact]
    public void Backup_answers_stand_beside_their_buttons_and_the_keyboard_stays() => OnWindowThread(async () =>
    {
        var (window, box, model) = await BackupPage();
        Assert.Contains("Last one", model.Backup.DailyNote);
        Assert.False(box.UndoRestoreLine.IsVisible || box.UndoResetLine.IsVisible);
        box.AskWhere = name => { Assert.EndsWith(BackupFile.Ending, name); return @"C:\made up\a.omnigraft-backup"; };
        var isBrought = false;
        box.SaveText.RequestBringIntoView += (_, _) => isBrought = true;
        box.SaveButton.Focus();
        Press(box.SaveButton);
        await Seen(window, () => box.SaveText.IsVisible && box.SaveButton.IsEnabled);
        Assert.Equal("The demo changes nothing.", box.SaveText.Text);
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(box.SaveText));
        await Seen(window, () => box.SaveButton.IsKeyboardFocused || System.Windows.Input.FocusManager.GetFocusedElement(window) == box.SaveButton);
        await Seen(window, () => isBrought);
        // Nothing was asked for, so nothing is said.
        box.AskWhere = _ => null;
        Press(box.RestoreButton);
        window.Close();
    });

    [Fact]
    public void Restore_shows_what_changes_and_does_only_what_is_ticked() => OnWindowThread(async () =>
    {
        var (window, box, model) = await BackupPage();
        var dialog = new RestoreDialog(model.Backup);
        await dialog.Read;
        Assert.Equal(5, dialog.MadeChoice.Items.Count);
        Assert.True(dialog.Accept.IsEnabled && dialog.WithSettings && dialog.WithAccounts);
        var lines = dialog.AccountsList.Items.Cast<RestoreAccountLine>().ToList();
        Assert.Equal(["Claude, work", "Claude, old-client", "ChatGPT, team", "ChatGPT, archive", "Order of the accounts"], lines.Select(l => l.Name));
        Assert.Contains("comes back paused", lines[1].Text);
        Assert.Contains("needs a sign-in", lines[2].Text);
        Assert.StartsWith("1 account that isn’t in the backup", dialog.Stays.Text);
        dialog.SettingsBox.IsChecked = false;
        Assert.True(dialog.Accept.IsEnabled && !dialog.WithSettings);
        dialog.AccountsBox.IsChecked = false;
        Assert.False(dialog.Accept.IsEnabled);
        Assert.True(dialog.Cancel is { IsDefault: true, IsCancel: true });
        Assert.False(dialog.Accept.IsDefault);
        dialog.Close();
        window.Close();
    });

    [Fact]
    public void Erasing_needs_the_word_and_names_every_account() => OnWindowThread(async () =>
    {
        var (window, _, model) = await BackupPage();
        var look = (await model.Backup.LookAtEraseAsync())!;
        var dialog = new EraseDialog(look);
        Assert.False(dialog.Accept.IsEnabled);
        dialog.WordBox.Text = "eras";
        Assert.False(dialog.Accept.IsEnabled);
        dialog.WordBox.Text = " Erase ";
        Assert.True(dialog.Accept.IsEnabled);
        Assert.True(dialog.Cancel is { IsDefault: true, IsCancel: true });
        var text = string.Join("\n", dialog.Goes.Items.Cast<RestoreAccountLine>().Select(l => l.Name + l.Text));
        Assert.All(look.Accounts.Except(look.OnlyListed), a => Assert.Contains(a.Name, text));
        Assert.Contains("default accounts", dialog.Stays.Text);
        Assert.DoesNotContain("your PCs share", dialog.Stays.Text);
        dialog.Close();
        dialog = new EraseDialog(look, @"D:\Cloud\OmniGraft settings\pc-1.json");
        Assert.Contains(@"D:\Cloud\OmniGraft settings\pc-1.json", dialog.Stays.Text);
        dialog.Close();
        window.Close();
    });

    [Fact]
    public void An_imported_account_is_named_among_what_goes() => OnWindowThread(() =>
    {
        Account imported = new() { Provider = Provider.Claude, Name = "from-elsewhere", Imported = true, DataDir = @"C:\tool", HomeDir = @"C:\own\home" }, read = new() { Provider = Provider.Claude, Name = "only-read", Imported = true, LimitsOnly = true };
        var dialog = new EraseDialog(new([imported, read], 0, 0, []) { OnlyListed = [read] });
        Assert.Contains(dialog.Goes.Items.Cast<RestoreAccountLine>(), l => l.Text.Contains("from-elsewhere") && l.Text.Contains("sign-in and conversations"));
        Assert.DoesNotContain(dialog.Goes.Items.Cast<RestoreAccountLine>(), l => l.Text.Contains("only-read"));
        Assert.Contains("sign-ins and conversations in these accounts go too", dialog.Meaning.Text);
        Assert.Contains("own folder of the imported account", dialog.Stays.Text);
        Assert.Contains("1 account that OmniGraft didn’t make", dialog.Stays.Text);
        dialog.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public void Restore_shows_choices_of_an_account_only_with_the_accounts() => OnWindowThread(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var store = new AccountStore(folder);
            var account = store.Add(Provider.Claude, "work");
            new Settings { TrayShows = Figures.KeyOf(account) }.Save(folder);
            Backups its = new(store);
            its.SaveDaily();
            new Settings().Save(folder);
            store.Remove(account, deleteData: false);
            var model = new MainModel(new FakeBackend { Backups = its });
            await model.Backup.LookAsync();
            var dialog = new RestoreDialog(model.Backup);
            await dialog.Read;
            Assert.True(dialog.WithSettings && dialog.WithAccounts);
            dialog.AccountsBox.IsChecked = false;
            Assert.False(dialog.WithSettings || dialog.Accept.IsEnabled);
            dialog.AccountsBox.IsChecked = true;
            Assert.True(dialog.WithSettings && dialog.Accept.IsEnabled);
            dialog.SettingsBox.IsChecked = false;
            dialog.AccountsBox.IsChecked = false;
            dialog.AccountsBox.IsChecked = true;
            dialog.Close();
        }
        finally { Directory.Delete(folder, recursive: true); }
    });

    [Fact]
    public void An_open_account_stops_erasing_before_any_question() => OnWindowThread(async () =>
    {
        var (window, box, _) = await BackupPage(() => new() { EraseIsBlocked = true });
        box.AskToErase = _ => throw new InvalidOperationException("It asked.");
        Press(box.EraseButton);
        await Seen(window, () => box.EraseText.Text.Contains("It is open"));
        Assert.True(box.EraseText.IsVisible);
        window.Close();
    });

    [Fact]
    public void Undo_is_offered_where_it_was_done_and_asks_first() => OnWindowThread(async () =>
    {
        var (window, box, model) = await BackupPage(() => new() { BackupOffer = new(NextKind.Reset, DateTimeOffset.Now) });
        Assert.True(box.UndoResetLine.IsVisible && !box.UndoRestoreLine.IsVisible);
        RestoreDialog? asked = null;
        box.AskWhat = dialog => { asked = dialog; return false; };
        Press(box.UndoResetButton);
        await Seen(window, () => asked is not null);
        Assert.Equal(("Undo the reset", ""), (asked!.Title, model.Backup.ResetState));
        Assert.NotEmpty(asked.SettingsList.Items);
        Assert.True(asked.Accept.IsEnabled && asked.AccountsPart.Visibility != Visibility.Visible);
        box.AskWhat = _ => true;
        Press(box.UndoResetButton);
        await Seen(window, () => box.ResetText.IsVisible);
        window.Close();
    });

    [Fact]
    public void A_start_says_what_it_did_beside_its_button() => OnWindowThread(async () =>
    {
        var (window, box, model) = await BackupPage();
        // Also when it failed.
        model.Backup.Tell(new(NextKind.Undo, true, "It couldn’t be done.") { IsOfReset = true });
        await Idle(window);
        box.ShowResult(NextKind.Undo);
        Assert.True(box.ResetText.IsVisible && !box.RestoreText.IsVisible);
        Assert.Same(box.ResetButton, System.Windows.Input.FocusManager.GetFocusedElement(window));
        window.Close();
    });

    /// A command of ours would look like one that the person has to close, and an account that is read can't go.
    [Fact]
    public void Checks_wait_while_erasing_is_asked_and_done() => OnWindowThread(async () =>
    {
        var (window, box, model) = await BackupPage();
        var held = false;
        box.AskToErase = _ => { held = model.Backup.HoldsChecks; return false; };
        Press(box.EraseButton);
        await Seen(window, () => held && !model.Backup.HoldsChecks);
        Assert.False(model.Backup.IsErasing);
        window.Close();
    });

    [Fact]
    public void An_erase_in_hand_holds_the_quit() => OnWindowThread(async () =>
    {
        using var goesOn = new ManualResetEventSlim();
        var its = new SlowErase(goesOn);
        BackupModel model = new(its, () => DateTimeOffset.Now, () => false, () => "", () => Task.CompletedTask, () => Task.CompletedTask, default);
        var erasing = model.EraseAsync(new([], 0, 0, []));
        Assert.True(model is { IsErasing: true, HoldsChecks: true });
        var quits = model.QuitAsync();
        await Task.Delay(50);
        Assert.False(quits.IsCompleted);
        Assert.True(its.Stop.IsCancellationRequested);
        goesOn.Set();
        await quits;
        await erasing;
        Assert.False(model.IsErasing || model.HoldsChecks);
        Assert.Contains("closing", model.EraseState);
    });

    /// Installing ends OmniGraft too. After an erase that worked it starts again anyway, and must not be replaced in the middle of the rest.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_update_waits_for_an_erase(bool works) => OnWindowThread(async () =>
    {
        using var goesOn = new ManualResetEventSlim();
        var backend = new FakeBackend { NewVersion = "9.0.0", Backups = new SlowErase(goesOn) { Works = works } };
        var model = new MainModel(backend) { DownloadsUpdates = false };
        int ready = 0, restarts = 0;
        model.ReadyToUpdate += () => ready++;
        model.Backup.Restart += () => restarts++;
        await model.CheckForUpdateAsync();
        var erasing = model.Backup.EraseAsync(new([], 0, 0, []));
        var updating = model.UpdateAsync();
        await Task.Delay(300);
        Assert.Equal((false, 0), (backend.Installing, ready));
        goesOn.Set();
        await erasing;
        await Task.WhenAny(updating, Task.Delay(works ? 500 : 10_000));
        Assert.Equal((!works, works ? 0 : 1, works ? 1 : 0), (backend.Installing, ready, restarts));
    });

    [Fact]
    public void No_usage_is_read_from_the_question_until_erasing_is_over() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        backend.Backups = new SlowErase(new(true));
        var model = new MainModel(backend);
        await model.LoadAsync();
        int Count() { lock (backend.Reads) return backend.Reads.Count; }
        var before = Count();
        Assert.NotNull(await model.Backup.LookAtEraseAsync());
        await model.RefreshAsync(asked: true);
        await model.RefreshDueAsync();
        Assert.Equal(before, Count());
        // Answered with no.
        model.Backup.LetChecks();
        await model.RefreshAsync(asked: true);
        Assert.True(Count() > before);
    });

    private sealed class SlowErase(ManualResetEventSlim goesOn) : IBackups
    {
        public CancellationToken Stop { get; private set; }
        public bool Works { get; init; }
        /// How many accounts have gone by the time it waits.
        public int Gone { get; init; }
        public bool LooksSlowly { get; init; }
        public void EraseAccounts(EraseLook look, Action<int> begins, CancellationToken stop) { Stop = stop; for (var i = 0; i <= Gone; i++) begins(i); goesOn.Wait(TimeSpan.FromSeconds(20)); if (!Works) throw new GraftException("It was stopped, as OmniGraft is closing."); }
        public IReadOnlyList<MadeBackup> Made() => [];
        public Damage? Found() => null;
        public UndoOffer? Undo() => null;
        public void Save(string file) { }
        public void SaveDaily() { }
        public RestoreOffer Read(string file) => throw new NotSupportedException();
        public IReadOnlyList<SettingChange> LookAtReset() => [];
        public RestoreOffer LookAtUndo() => throw new NotSupportedException();
        public void Prepare(NextKind kind, Backup? backup, bool settings, bool accounts) { }
        public EraseLook LookAtErase() { if (LooksSlowly) goesOn.Wait(TimeSpan.FromSeconds(20)); return new([], 0, 0, []); }
    }

    [Fact]
    public void The_question_names_files_that_are_not_the_apps_and_the_name_in_the_bin() => OnWindowThread(() =>
    {
        Account lab = new() { Provider = Provider.Antigravity, Name = "lab", DataDir = @"C:\own\data", HomeDir = @"C:\own\home" };
        var dialog = new EraseDialog(new([lab], 0, 0, []) { Stays = 3, Bytes = 1, Others = [new(lab, ["my-app", "todo.txt"], 12, 3_000_000)] });
        var line = dialog.Goes.Items.Cast<RestoreAccountLine>().Single(l => l.Text.Contains("my-app, todo.txt"));
        Assert.Contains("12 files of your own in Antigravity lab", line.Name);
        Assert.Contains("work.1", dialog.InTheBin.Text);
        Assert.Contains("3 items in OmniGraft’s folder", dialog.Stays.Text);
        dialog.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public void Restore_promises_an_undo_only_when_there_is_one() => OnWindowThread(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var store = new AccountStore(folder);
            store.Add(Provider.Claude, "work");
            Backups its = new(store);
            its.SaveDaily();
            store.Add(Provider.Claude, "later");
            var model = new MainModel(new FakeBackend { Backups = its });
            async Task<RestoreDialog> Shown() { await model.Backup.LookAsync(); var dialog = new RestoreDialog(model.Backup); await dialog.Read; return dialog; }
            store.Describe(Provider.Claude, "work", null, "Mine", false, null, []);
            var dialog = await Shown();
            Assert.Equal("You can undo the restore.", dialog.Undoing.Text);
            dialog.Close();
            File.WriteAllText(Path.Combine(folder, "accounts.json"), "broken");
            dialog = await Shown();
            Assert.Contains("can’t be undone", dialog.Undoing.Text);
            Assert.Contains(dialog.AccountsList.Items.Cast<RestoreAccountLine>(), l => l.Name.Contains("later") && l.Text.Contains("listed again"));
            dialog.Close();
        }
        finally { Directory.Delete(folder, recursive: true); }
    });

    [Fact]
    public void Before_settings_are_put_back_it_says_that_several_PCs_stop_sharing_them() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        RestoreOffer undo = new(new(DateTimeOffset.Now, [], []), [], null);
        RestoreDialog[] All() => [new(model.Backup, []), new(model.Backup, undo, ofReset: true), new(model.Backup, undo, ofReset: false)];
        Assert.All(All(), d => Assert.DoesNotContain("several PCs", d.Stays.Text));
        await model.Sync.TurnOnAsync(DemoBackend.DemoSync.Folder, ["lists"]);
        Assert.All(All(), d => Assert.Contains("several PCs is turned off on this PC", d.Stays.Text));
    });

    [Fact]
    public void A_restart_waits_for_what_it_would_cut_off() => OnWindowThread(() =>
    {
        Assert.True(new MainModel(new FakeBackend()).Backup.IsFree);
        var model = new MainModel(new FakeBackend());
        model.Dictation.ExampleSetup();
        Assert.Contains("speech model", model.Backup.Waits);
        model = new MainModel(new FakeBackend());
        model.Dictation.Example("");
        Assert.Contains("dictation", model.Backup.Waits);
        return Task.CompletedTask;
    });
}
