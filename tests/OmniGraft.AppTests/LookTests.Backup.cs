using System.IO;
using System.Windows;
using System.Windows.Controls;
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
        App.Settings old = new() { Accent = Accent.Teal, ClearColours = true, Zoom = 125, Clock = ClockFormat.Hours24, Theme = Theme.Dark, QuietFrom = 21 * 60, TrayMenuOrder = ["Quit"], HiddenTrayItems = ["Mini"], NumberForm = NumberForm.PointComma, Font = "Zebra Sans", LineSpace = LineSpace.ExtraWide };
        Assert.Equal(
        [
            "Theme: Dark → Same as Windows", "Accent colour: Teal → Same as Windows", "Colours that are easier to tell apart: On → Off", "Font: Zebra Sans, which isn’t on this PC → The original", "Line spacing: Extra wide → Normal", "Zoom: 125% → 100%",
            "Show times in: 24 hours → Same as Windows", "Show numbers as: 1.234,56 → Same as Windows",
            "Order in the menu of the icon by the clock: Changed", "Hidden in the menu of the icon by the clock: Changed", "Quiet hours from: 9:00 PM → 10:00 PM",
        ], SettingsBackup.Changes(old, SettingsBackup.Reset(old)).Select(c => $"{c.Name}: {Plain(c.Text)}"));
        return Task.CompletedTask;
    }, "de-DE");

    [Fact]
    public async Task Several_files_that_were_lost_are_told_in_a_whole_sentence()
    {
        var model = new MainModel(new DemoBackend { HasLostFiles = true });
        await model.Backup.LookAsync();
        Assert.Contains("until you restore one, as accounts.json and tags.json were damaged or missing after it. So is one from before an earlier damage.", model.Backup.DailyNote);
    }

    /// A restore and a reset begin with the next start, which has to know them before it draws anything.
    [Fact]
    public void What_a_restore_brings_holds_in_every_window_and_so_does_what_a_reset_takes() => TokensWindowTests.OnWindowThread(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            Backups its = new(new AccountStore(folder), () => DateTimeOffset.Now);
            new App.Settings { NumberForm = NumberForm.PointComma, Font = "Verdana", LineSpace = LineSpace.ExtraWide }.Save(folder);
            var file = Path.Combine(folder, "a.omnigraft-backup");
            its.Save(file);
            var backend = new FakeBackend { Backups = its, SettingsIn = folder, Choices = new() { Budget = new(1234.5m, "USD") } };
            async Task Look(NextKind kind, NumberForm form, string font, double times, string budget)
            {
                its.Prepare(kind, kind == NextKind.Restore ? its.Read(file).Backup : null);
                Assert.False(its.Start()!.Failed);
                var (model, main) = await TokensWindowTests.OpenFrame(backend, before: m => m.TakeLook());
                Assert.Equal((form, form, times), (model.NumberForm, Numbers.Choice, AppFont.Times));
                var own = main.OpenOut(Place.Usage)!;
                var mini = new MiniWindow(model) { Left = -20_000, WindowStartupLocation = WindowStartupLocation.Manual };
                mini.Show();
                await Idle(own);
                foreach (var window in new Window[] { main, own, mini })
                    Assert.Equal(font, window.FontFamily.Source ?? window.FontFamily.FamilyMaps[0].Target.Split(',')[0]);
                // The same amount in the new form. Pressing Save without typing changes nothing.
                var tokens = (TokensModel)own.Page.DataContext;
                Assert.Equal(budget, tokens.MonthBudget.Text);
                tokens.MonthBudget.Save();
                Assert.Equal(("Saved.", 1234.5m), (tokens.MonthBudget.Answer, backend.Choices.Budget!.Amount));
                foreach (var window in new Window[] { mini, own, main }) window.Close();
            }
            await Look(NextKind.Reset, NumberForm.Windows, AppFont.Usual.Source, 1, "1234.5");
            await Look(NextKind.Restore, NumberForm.PointComma, "Verdana", 1.4, "1234,5");
            await Look(NextKind.Reset, NumberForm.Windows, AppFont.Usual.Source, 1, "1234.5");
        }
        finally { Directory.Delete(folder, recursive: true); }
    }, "en-US");

    [Fact]
    public void A_font_that_is_not_on_this_PC_is_told_where_it_is_chosen() => TokensWindowTests.OnWindowThread(async () =>
    {
        var (model, window, page) = await Settings();
        var box = page.FontPart;
        string Told() => System.Windows.Automation.AutomationProperties.GetHelpText(box.FontChoice);
        var usual = Told();
        model.Font = "Zebra Sans";
        await Idle(window);
        Assert.Equal(("Zebra Sans", "", ""), (model.Settings.Font, model.Font, box.FontChoice.SelectedValue));
        Assert.Contains("“Zebra Sans” isn’t on this PC", Told());
        Assert.Contains(TokensWindowTests.Inside<TextBlock>(box), t => t.IsVisible && t.Text == Told());
        Assert.Equal(AppFont.Usual.Source, window.FontFamily.Source);
        // More room between the lines doesn't forget it.
        model.LineSpace = LineSpace.Wide;
        await Idle(window);
        Assert.Contains("Zebra Sans", Told());
        box.FontChoice.SelectedValue = "Verdana";
        await Idle(window);
        Assert.Equal(usual, Told());
        model.Font = "Zebra Sans";
        box.BackButton.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await Idle(window);
        Assert.Equal((usual, ""), (Told(), model.Settings.Font));
        window.Close();
    });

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
            ("export", "Save a backup to a file"), ("backup", "Save a backup to a file"), ("new pc", "Save a backup to a file"), ("automatic backup", "Back up by itself"), ("sync", "Same settings on several PCs"), ("onedrive", "Same settings on several PCs"), ("import", "Restore a backup"), ("recover", "Restore a backup"),
            ("factory reset", "Reset settings"), ("default settings", "Reset settings"), ("start over", "Reset settings"), ("uninstall", "Erase everything OmniGraft has stored"), ("delete data", "Erase everything OmniGraft has stored"), ("wipe", "Erase everything OmniGraft has stored"),
        })
            Assert.True(page.Find(typed).Any(f => f.Setting.Name == name), typed);
        window.Close();
    });
}
