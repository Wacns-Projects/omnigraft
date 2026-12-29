using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// The widgets as windows.
public sealed partial class TokensWindowTests
{
    internal static async Task WithWidgets(MainModel model, Func<List<WidgetWindow>, Task> work)
    {
        var quits = false;
        List<WidgetWindow> all = [];
        WidgetWindow.Follow(model, () => quits);
        all.AddRange(HwndSource.CurrentSources.OfType<HwndSource>().Where(s => s.CheckAccess()).Select(s => s.RootVisual).OfType<WidgetWindow>());
        try
        {
            foreach (var window in all) await Settle(window);
            await work(all);
        }
        finally { quits = true; foreach (var window in HwndSource.CurrentSources.OfType<HwndSource>().Where(s => s.CheckAccess()).Select(s => s.RootVisual).OfType<WidgetWindow>().ToList()) window.Close(); }
    }

    private static async Task<(MainModel Model, AccountRow Row)> WithAll()
    {
        var model = await Demo();
        var row = MiniLimits.Shown(model).First(r => r.AllLimits.Count > 1);
        var (key, limit) = (MainModel.Key(row.Account), row.Chosen[0].Limit.Name);
        model.DeskWidgets = [new("1", WidgetKind.Accounts), new("2", WidgetKind.Limits, key), new("3", WidgetKind.Figure, key, limit), new("4", WidgetKind.Past, key, limit)];
        return (model, row);
    }

    [Fact]
    public void Widgets_stay_behind_other_windows_without_a_place_in_Alt_Tab_or_the_keyboard() => OnWindowThread(async () =>
    {
        var (model, _) = await WithAll();
        var other = new Window { Width = 200, Height = 200, Left = 0, Top = 0, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
        await WithWidgets(model, async all =>
        {
            Assert.Equal(4, all.Count);
            other.Show();
            await Settle(other);
            foreach (var window in all)
            {
                var its = new WindowInteropHelper(window).Handle;
                const int never = 0x08000000, tool = 0x80, topmost = 0x8;
                Assert.Equal(never | tool, (int)StyleOf(its, -20) & (never | tool | topmost));
                Assert.Equal(3, SendTo(its, 0x21, 0, 0));
                Assert.False(window.IsActive);
                // Whatever wants to lift it.
                LiftTo(its, 0, 0, 0, 0, 0, 0x1 | 0x2 | 0x10);
                Assert.True(IsAbove(new WindowInteropHelper(other).Handle, its));
            }
            var boxes = all.Select(w => w.Box).ToList();
            Assert.All(boxes, a => Assert.All(boxes.Where(b => b != a), b => Assert.False(a.And(b) is { Width: > 0, Height: > 0 })));
            Assert.All(model.DeskWidgets, w => Assert.Single(w.Spots));
        });
        other.Close();
    });

    [Fact]
    public void Widgets_go_where_they_are_dragged_and_stay_on_the_screen() => OnWindowThread(async () =>
    {
        var (model, _) = await WithAll();
        await WithWidgets(model, async all =>
        {
            var window = all.Single(w => w.Widget.Id == "3");
            var was = window.Box;
            window.Drag(new(1, 1));
            window.LetDown();
            Assert.Equal(was, window.Box);
            window.Drag(new(-60, 45));
            window.LetDown();
            await Settle(window);
            Assert.Equal((was.Left - 60, was.Top + 45), (window.Box.Left, window.Box.Top));
            var screen = ScreenNow.Of(window.Box, MainModel.Screens());
            Assert.Equal(new WidgetSpot(DeskWidgets.KeyOf(screen), window.Box.Left - screen.Whole.Left, window.Box.Top - screen.Whole.Top), model.DeskWidgets.Single(w => w.Id == "3").Spots.Single());
            // Beyond the edge it comes back whole.
            window.Drag(new(-9000, -9000));
            window.LetDown();
            Assert.Equal((screen.Area.Left, screen.Area.Top), (window.Box.Left, window.Box.Top));
            // Without a mouse.
            Assert.True(model.PutWidget!("3", screen, ScreenCorner.BottomLeft));
            Assert.InRange(screen.Area.Bottom - window.Box.Bottom, 1, 60);
            Assert.False(model.PutWidget("gone", screen, ScreenCorner.BottomLeft));
            // One that is removed goes, and the others stay.
            model.DeskWidgets = [.. model.DeskWidgets.Where(w => w.Id != "3")];
            Assert.False(window.IsVisible);
            Assert.All(all.Where(w => w != window), w => Assert.True(w.IsVisible));
        });
    });

    [Fact]
    public void Widgets_show_their_figures_also_with_large_text() => OnWindowThread(() => WithText(2.25, async () =>
    {
        var (model, row) = await WithAll();
        await WithWidgets(model, async all =>
        {
            T Its<T>(string id, string name) => (T)all.Single(w => w.Widget.Id == id).FindName(name);
            Assert.Equal(row.AllLimits.Count, Inside<ProgressBar>(all.Single(w => w.Widget.Id == "2")).Count());
            Assert.Equal(row.AllLimits[0].Remaining <= 0 ? "Used up" : row.AllLimits[0].Short, Its<TextBlock>("3", "FigureText").Text);
            await Until(all[3], () => Its<TextBlock>("4", "PastCaption").Text.Length > 0);
            foreach (var window in all) Assert.True(window.Box.Inside(ScreenNow.Of(window.Box, MainModel.Screens()).Area) == window.Box);
            // The words follow the choice.
            model.ShowUsed = true;
            await Settle(all[2]);
            Assert.Contains("used", Its<TextBlock>("3", "FigureCaption").Text);
        });
    }));

    [Fact]
    public void Widgets_dialog_adds_and_removes_with_the_keyboard_alone() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var dialog = new WidgetsDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        dialog.Show();
        await Settle(dialog);
        T Its<T>(string name) => (T)dialog.FindName(name);
        Assert.Equal((false, false, false), (Its<SettingLine>("AccountLine").IsVisible, Its<SettingLine>("LimitLine").IsVisible, Its<SettingCard>("Card").IsVisible));
        Click(Its<Button>("AddButton"));
        Click(Its<Button>("AddButton"));
        Assert.Single(model.DeskWidgets);
        Assert.Equal("This widget is on the desktop already.", Its<TextBlock>("State").Text);
        Its<ComboBox>("KindBox").SelectedValue = WidgetKind.Past;
        await Settle(dialog);
        Assert.Equal((true, true), (Its<SettingLine>("AccountLine").IsVisible, Its<SettingLine>("LimitLine").IsVisible));
        Click(Its<Button>("AddButton"));
        await Settle(dialog);
        Assert.Equal([WidgetKind.Accounts, WidgetKind.Past], model.DeskWidgets.Select(w => w.Kind));
        Assert.Equal("2 on the desktop", model.WidgetNote);
        Click(Inside<Button>(Its<ItemsControl>("List")).First(b => b.Content is "Remove"));
        await Settle(dialog);
        Assert.Equal(WidgetKind.Past, Assert.Single(model.DeskWidgets).Kind);
        dialog.Close();
    });

    private static bool IsAbove(nint one, nint other)
    {
        for (var steps = 0; one != 0 && steps < 5000; steps++) if ((one = NextTo(one, 2)) == other) return true;
        return false;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint StyleOf(nint window, int which);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern nint SendTo(nint window, int message, nint what, nint more);
    [DllImport("user32.dll", EntryPoint = "SetWindowPos")] private static extern bool LiftTo(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindow")] private static extern nint NextTo(nint window, uint which);
}
