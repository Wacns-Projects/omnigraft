using System.IO;
using System.Windows;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class LookTests
{
    [Fact]
    public void What_backups_say_follows_the_clock() => TokensWindowTests.OnWindowThread(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            Backups its = new(new AccountStore(folder), () => DateTimeOffset.Now);
            new App.Settings { Rings = true }.Save(folder);
            its.SaveDaily();
            its.Prepare(NextKind.Restore, its.Read(its.Made()[0].File).Backup);
            var model = new MainModel(new FakeBackend { Backups = its });
            model.Backup.Tell(its.Start()!);
            await model.Backup.LookAsync();
            string[] Told() => TimesIn([model.Backup.RestoreState, model.Backup.DailyNote, model.Backup.UndoRestoreNote]);
            var before = Told();
            Assert.Equal(3, before.Length);
            var isTold = false;
            model.Backup.PropertyChanged += (_, _) => isTold = true;
            model.Clock = ClockFormat.Hours12;
            AreAnew(before, Told());
            Assert.True(isTold);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }, "de-DE");

    [Fact]
    public void What_would_change_has_the_words_of_the_page_and_the_clock() => TokensWindowTests.OnWindowThread(() =>
    {
        ClockTime.Choice = ClockFormat.Hours12;
        App.Settings old = new() { Accent = Accent.Teal, ClearColours = true, Zoom = 125, Clock = ClockFormat.Hours24, Theme = Theme.Dark, QuietFrom = 21 * 60, TrayMenuOrder = ["Quit"], HiddenTrayItems = ["Mini"] };
        Assert.Equal(
        [
            "Theme: Dark → Same as Windows", "Accent colour: Teal → Same as Windows", "Colours that are easier to tell apart: On → Off", "Zoom: 125% → 100%", "Show times in: 24 hours → Same as Windows",
            "Order in the menu of the icon by the clock: Changed", "Hidden in the menu of the icon by the clock: Changed", "Quiet hours from: 9:00 PM → 10:00 PM",
        ], SettingsBackup.Changes(old, SettingsBackup.Reset(old)).Select(c => $"{c.Name}: {Plain(c.Text)}"));
        return Task.CompletedTask;
    }, "de-DE");

    [Fact]
    public void The_questions_before_a_restore_and_erasing_follow_the_zoom() => TokensWindowTests.OnWindowThread(async () =>
    {
        // The most there is, which the screen can cut.
        TextSize.Scale = 2.25;
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        await model.Backup.LookAsync();
        Window[] dialogs = [new RestoreDialog(model.Backup), new RestoreDialog(model.Backup, await model.Backup.LookAtResetAsync()), new EraseDialog((await model.Backup.LookAtEraseAsync())!)];
        double[] widths = [500, 500, 460];
        var most = SystemParameters.WorkArea.Height;
        foreach (var dialog in dialogs) (dialog.WindowStartupLocation, dialog.ShowActivated) = (WindowStartupLocation.Manual, false);
        foreach (var dialog in dialogs) dialog.Show();
        await Idle(dialogs[0]);
        TextSize.Windows = 1;
        foreach (var zoom in new[] { 100, 200, 125, 100 })
        {
            model.Zoom = zoom;
            await Idle(dialogs[0]);
            foreach (var (dialog, width) in dialogs.Zip(widths))
            {
                Assert.Equal(zoom / 100.0, ScaleOf((FrameworkElement)dialog.FindName("Root")));
                Assert.InRange(dialog.ActualWidth, Math.Min(width * zoom / 100, SystemParameters.WorkArea.Width) - 1, width * zoom / 100 + 1);
                Assert.Equal(most, dialog.MaxHeight);
                IsInside(dialog);
            }
        }
        foreach (var dialog in dialogs) dialog.Close();
    });

    [Fact]
    public void People_find_backups_and_starting_again_by_the_words_they_use() => TokensWindowTests.OnWindowThread(async () =>
    {
        var (_, window, page) = await Settings();
        foreach (var (typed, name) in new[]
        {
            ("export", "Save a backup to a file"), ("backup", "Save a backup to a file"), ("new pc", "Save a backup to a file"), ("automatic backup", "Back up by itself"), ("import", "Restore a backup"), ("recover", "Restore a backup"),
            ("factory reset", "Reset settings"), ("default settings", "Reset settings"), ("start over", "Reset settings"), ("uninstall", "Erase everything OmniGraft has stored"), ("delete data", "Erase everything OmniGraft has stored"), ("wipe", "Erase everything OmniGraft has stored"),
        })
            Assert.True(page.Find(typed).Any(f => f.Setting.Name == name), typed);
        window.Close();
    });
}
