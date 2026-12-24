using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using Forms = System.Windows.Forms;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    private const string Night = @"C:\Users\you\.claude-night-shift-with-a-long-name-that-does-not-fit-on-one-line";

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Sign_ins_in_other_folders_are_added_with_answers_beside_the_buttons(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var backend = new FakeBackend();
            backend.SignIns.AddRange([@"C:\Users\you\old", Night]);
            var model = new MainModel(backend, () => AppTests.Now);
            await model.LoadAsync();
            string? chosen = null;
            var dialog = new SignInsDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, Choose = () => chosen };
            dialog.Show();
            SetActiveWindow(new System.Windows.Interop.WindowInteropHelper(dialog).Handle);
            T Named<T>(string name) => (T)dialog.FindName(name);
            var (choose, status, list, body) = (Named<Button>("ChooseButton"), Named<TextBlock>("Status"), Named<ItemsControl>("List"), Named<FrameworkElement>("Root"));
            async Task Settled(Func<bool> done)
            {
                for (var i = 0; !done(); i++) { Assert.True(i < 1000); await Task.Delay(5); }
                await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                foreach (var part in Inside<FrameworkElement>(body).Where(p => p is Button { IsVisible: true } or TextBlock { Text.Length: > 0, IsVisible: true }))
                    Assert.InRange(part.TransformToAncestor(body).TransformBounds(new(0, 0, part.ActualWidth, 1)).Right, 1, body.ActualWidth + 0.5);
            }
            T Part<T>(int line, string name) where T : FrameworkElement => (T)list.ItemTemplate.FindName(name, (ContentPresenter)list.ItemContainerGenerator.ContainerFromIndex(line));
            void Press(Button button) => button.RaiseEvent(new(ButtonBase.ClickEvent));

            await Settled(() => list.Items.Count == 2);
            Press(choose);
            Assert.Equal("", status.Text);
            chosen = @"C:\Users\you\old";
            Press(choose);
            await Settled(() => status.Text == "No Claude sign-in was found there.");
            var (refused, show) = (Part<Button>(0, "ShowButton"), Part<Button>(1, "ShowButton"));
            Press(refused);
            await Settled(() => Part<TextBlock>(0, "LineAnswer").Text == "No Claude sign-in was found there.");
            Assert.True(refused.IsVisible);
            Assert.Equal("Show limits of " + Night, AutomationProperties.GetName(show));
            show.Focus();
            Press(show);
            await Settled(() => Part<TextBlock>(1, "LineAnswer").Text.StartsWith("Added as “side”."));
            Assert.Equal((false, true), (show.IsVisible, choose.IsKeyboardFocused));
            var row = model.Rows.Single(r => r.Account.LimitsOnly);
            for (var i = 0; row.Limits.Count == 0; i++) { Assert.True(i < 1000); await Task.Delay(5); }
            Assert.Equal("side", Assert.Single(backend.Reads));
            dialog.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Fact]
    public void An_account_with_only_limits_has_nothing_that_opens_it() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        await model.WatchAsync(Night);
        await model.PollAsync();
        var row = model.Rows.Single(r => r.Account.LimitsOnly);
        Assert.Equal(("Limits only, from another folder", "", false, false), (row.Origin, row.State, row.CanOpen, row.OpensApart));
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        List<Button> Buttons(AccountRow of) => Inside<Button>((FrameworkElement)window.Content).Where(b => b.DataContext == of && b.IsVisible).ToList();
        Assert.Equal("More for Claude account side", AutomationProperties.GetName(Assert.Single(Buttons(row))));
        Assert.Equal(2, Buttons(model.Rows.First(r => r.Name == "work")).Count);
        var menu = Buttons(row)[0].ContextMenu!;
        (menu.PlacementTarget, menu.IsOpen) = (Buttons(row)[0], true);
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var shown = menu.Items.OfType<MenuItem>().Where(i => i.Visibility == Visibility.Visible).Select(i => (string)i.Header).ToList();
        Assert.DoesNotContain(shown, h => h.Contains("claude.ai") || h.Contains("terminal") || h.Contains("shortcut") || h.Contains("front") || h.Contains("Quit"));
        Assert.Contains("_Remove…", shown);
        menu.IsOpen = false;
        var other = Buttons(model.Rows.First(r => r.Name == "work"))[1];
        (other.ContextMenu!.PlacementTarget, other.ContextMenu.IsOpen) = (other, true);
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.Contains(other.ContextMenu.Items.OfType<MenuItem>(), i => i.IsVisible && (string)i.Header == "O_pen claude.ai as this account");
        other.ContextMenu.IsOpen = false;
        var remove = new RemoveDialog(window, model, row);
        Assert.Contains("stay as they are", ((TextBlock)remove.FindName("Explanation")).Text);
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)remove.FindName("Choices")).Visibility);
        remove.Close();
        window.Close();

        using var tray = new Forms.ContextMenuStrip();
        Tray.Fill(tray.Items, model, () => { }, () => { });
        Assert.False(tray.Items.Cast<Forms.ToolStripItem>().Single(i => i.Text!.Contains("side")).Enabled);

        // Signed out: the person can't open it here.
        backend.SignedOut = true;
        await model.RefreshOneAsync(row);
        Assert.StartsWith("There is no sign-in in this folder now.", row.UsageNote);
    });
}
