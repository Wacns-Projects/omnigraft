using System.Windows.Controls;
using System.Windows.Threading;
using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    [Fact]
    public void The_icon_is_chosen_in_Settings_with_a_picture_and_words_beside_it() => OnWindowThread(async () =>
    {
        var (window, page, model) = await Settings();
        await model.RefreshAsync();
        var box = page.TrayIconBox;
        Assert.False(box.StyleChoice.IsEnabled);
        Assert.Equal("The OmniGraft logo.", Assert.Single(box.Preview.Items.Cast<TrayPreview>()).Words);
        page.TrayChoice.SelectedValue = App.Settings.SeveralAccounts;
        await Idle(window);
        Assert.True(box.StyleChoice.IsEnabled && box.AccountsLine.IsVisible);
        Assert.Equal(TrayStyle.Bar, box.StyleChoice.SelectedValue);
        Assert.Contains("behind the arrow", box.PreviewLine.Note);
        box.StyleChoice.SelectedValue = TrayStyle.Ring;
        await Idle(window);
        Assert.Equal(TrayStyle.Ring, model.Settings.TrayStyle);
        Assert.Equal(model.TrayIcons.Select(i => i.Words), box.Preview.Items.Cast<TrayPreview>().Select(p => p.Words));
        page.TrayChoice.SelectedValue = App.Settings.LowestLimit;
        await Idle(window);
        Assert.False(box.AccountsLine.IsVisible);
        Assert.Equal(TrayStyle.Ring, box.StyleChoice.SelectedValue);
        Assert.Equal(model.TrayLimitChoices.Select(c => c.Value), await Spoken(box.LimitChoice));
        window.Close();
    });

    [Fact]
    public void No_more_than_four_accounts_can_be_ticked_for_an_icon() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        var dialog = new TrayAccountsDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual };
        dialog.Show();
        await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var boxes = Inside<CheckBox>(dialog).ToList();
        Assert.True(boxes.Count > MainModel.MostTrayIcons);
        foreach (var box in boxes.Take(MainModel.MostTrayIcons)) box.IsChecked = true;
        Assert.Equal(MainModel.MostTrayIcons, model.TrayAccounts.Count);
        Assert.All(boxes.Skip(MainModel.MostTrayIcons), b => Assert.False(b.IsEnabled));
        Assert.Contains("Untick one", dialog.State.Text);
        boxes[0].IsChecked = false;
        Assert.All(boxes, b => Assert.True(b.IsEnabled));
        dialog.Close();
    });

    [Fact]
    public void A_sound_file_is_chosen_beside_the_other_sounds_and_what_is_wrong_is_said_there() => OnWindowThread(async () =>
    {
        var (window, page, model) = await Settings();
        page.Choose(page.Notifications);
        await Idle(window);
        var folder = System.IO.Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var file = System.IO.Path.Combine(folder, "mine.wav");
            System.IO.File.WriteAllText(file, "no sound");
            await page.TakeSoundAsync(file);
            Assert.Equal("", page.LimitSoundChoice.SelectedValue);
            Assert.True(page.LimitSoundState.IsVisible);
            Assert.Contains("wasn’t taken", page.LimitSoundState.Text);
            byte[] sound = [.. "RIFF"u8, 40, 0, 0, 0, .. "WAVEfmt "u8, 16, 0, 0, 0, 1, 0, 1, 0, 64, 31, 0, 0, 64, 31, 0, 0, 1, 0, 8, 0, .. "data"u8, 4, 0, 0, 0, 128, 128, 128, 128];
            System.IO.File.WriteAllBytes(file, sound);
            await page.TakeSoundAsync(file);
            await Idle(window);
            Assert.Equal((WindowsSounds.Own, "mine.wav", false), (page.LimitSoundChoice.SelectedValue, page.LimitSoundChoice.Text, page.LimitSoundState.IsVisible));
            page.LimitSoundChoice.SelectedValue = App.Settings.Silent;
            Assert.Equal(App.Settings.Silent, model.LimitSound);
        }
        finally { System.IO.Directory.Delete(folder, true); }
        // While the page is looked at, OmniGraft is in front.
        model.IsInFront = () => true;
        page.FrontSwitch.IsChecked = true;
        Assert.True(model.Settings.QuietInFront);
        Assert.False(model.HoldsBack("Agent", "waits", keep: false));
        window.Close();
    });

    [Fact]
    public void The_panel_by_the_clock_counts_as_OmniGraft_in_front() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        var (main, other, panel) = (new System.Windows.Window { Left = -20_000, ShowActivated = false }, new System.Windows.Window(), new TrayPanel(model, () => { }));
        main.Show();
        var dialog = new System.Windows.Window { Owner = main };
        Assert.Equal((true, true, true, false), (Session.ShowsLimits(main, main, panel), Session.ShowsLimits(panel, main, panel), Session.ShowsLimits(dialog, main, panel), Session.ShowsLimits(other, main, panel)));
        main.Close();
    });

    [Fact]
    public void An_account_that_is_not_listed_keeps_its_icon_only_while_there_is_a_place() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        model.TrayAccounts = ["hidden"];
        var dialog = new TrayAccountsDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual };
        dialog.Show();
        await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var boxes = Inside<CheckBox>(dialog).Take(MainModel.MostTrayIcons).ToList();
        boxes[0].IsChecked = true;
        Assert.Contains("hidden", model.TrayAccounts);
        foreach (var box in boxes) box.IsChecked = true;
        Assert.Equal(model.TrayCandidates.Take(MainModel.MostTrayIcons).Select(r => MainModel.Key(r.Account)), model.TrayAccounts);
        dialog.Close();
    });

    /// Windows Forms numbers icons as they are made, and Windows remembers by number which ones a person keeps in sight.
    [Fact]
    public void More_icons_are_made_only_for_somebody_who_wants_several() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        await model.RefreshAsync();
        var panel = new TrayPanel(model, () => { });
        using (var tray = new Tray(model, () => { }, panel, () => { }))
        {
            model.TrayShows = App.Settings.LowestLimit;
            tray.Update();
            Assert.Single(tray.All);
            model.TrayShows = App.Settings.SeveralAccounts;
            tray.Update();
            var all = tray.All;
            Assert.Equal((MainModel.MostTrayIcons, model.TrayIcons.Count), (all.Count, all.Count(i => i.Visible)));
            // They stay the same ones when the choice goes back and forth.
            model.TrayShows = "";
            tray.Update();
            Assert.Same(all[0], Assert.Single(tray.All, i => i.Visible));
            model.TrayShows = App.Settings.SeveralAccounts;
            tray.Update();
            Assert.Equal(all, tray.All);
        }
        // At the start they come before those of open accounts, so that their numbers are the same each time.
        using (var tray = new Tray(model, () => { }, panel, () => { })) Assert.Equal(MainModel.MostTrayIcons, tray.All.Count);
        panel.Close();
    });

    [Fact]
    public void Why_the_own_sound_is_not_heard_is_read_out_once_after_Play_and_after_choosing_it() => OnWindowThread(async () =>
    {
        var (window, page, model) = await Settings();
        page.Choose(page.Notifications);
        model.LookAtFile = _ => ("", default);
        await page.TakeSoundAsync("mine.wav");
        await Idle(window);
        model.LookAtFile = _ => ("It isn’t there any more.", default);
        List<string> read = [];
        void Note(System.Windows.UIElement text) { if (text == page.LimitSoundState) read.Add(page.LimitSoundState.Text); }
        MainWindow.Announced += Note;
        try
        {
            async Task Heard(int times)
            {
                for (var i = 0; read.Count < times && i < 400; i++) await Task.Delay(5);
                await Idle(window);
                Assert.Equal(times, read.Count);
                Assert.All(read, t => Assert.Contains("mine.wav” can’t be played", t));
            }
            var play = Inside<Button>(page).Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Play the sound");
            play.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Heard(1);
            page.LimitSoundChoice.SelectedValue = "";
            page.LimitSoundChoice.SelectedValue = WindowsSounds.Own;
            await Heard(2);
            // Nobody asked when the page only opens.
            await model.LookAtSoundAsync();
            await Heard(2);
            // A file that isn't taken is read out once too.
            read.Clear();
            await page.TakeSoundAsync("other.wav");
            await Idle(window);
            Assert.Contains("other.wav” wasn’t taken", Assert.Single(read));
        }
        finally { MainWindow.Announced -= Note; }
        window.Close();
    });
}
