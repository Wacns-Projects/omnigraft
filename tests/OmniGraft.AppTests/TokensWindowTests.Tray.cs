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
}
