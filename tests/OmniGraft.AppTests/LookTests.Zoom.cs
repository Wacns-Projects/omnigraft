using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class LookTests
{
    private static double ScaleOf(FrameworkElement root) => ((ScaleTransform)root.LayoutTransform).ScaleX;

    [Fact]
    public void The_zoom_comes_on_top_of_the_text_size_of_Windows_up_to_what_windows_are_made_for()
    {
        TextSize.Scale = 1.5;
        TextSize.Zoom = 1.25;
        Assert.Equal(1.875, TextSize.Scale);
        TextSize.Zoom = 0.8;
        Assert.Equal(1.2, TextSize.Scale, 6);
        TextSize.Zoom = 2;
        Assert.Equal(2.25, TextSize.Scale);
        // What would change nothing isn't offered, except when it was chosen before.
        var model = new MainModel(new DemoBackend());
        Assert.Equal([80, 90, 100, 110, 125, 150], model.ZoomChoices.Select(z => z.Key));
        model.Settings.Zoom = 200;
        Assert.Equal([80, 90, 100, 110, 125, 150, 200], model.ZoomChoices.Select(z => z.Key));
        TextSize.Scale = 2.25;
        model.Settings.Zoom = 100;
        Assert.Equal([80, 90, 100], model.ZoomChoices.Select(z => z.Key));
    }

    [Fact]
    public void Windows_that_are_open_follow_the_zoom_at_once() => TokensWindowTests.OnWindowThread(async () =>
    {
        TextSize.Scale = 1;
        var (model, window) = await TokensWindowTests.OpenFrame();
        var mini = new MiniWindow(model) { Left = -20_000, Top = 0, ShowActivated = false };
        var panel = new TrayPanel(model, () => { }) { Left = -20_000, Top = 0, ShowActivated = false };
        mini.Show();
        panel.Show();
        await Idle(window);
        var (rail, width, least) = (window.IsRail, mini.Width, window.MinWidth);
        Assert.False(rail);
        model.Zoom = 175;
        await Idle(window);
        foreach (var each in new Window[] { window, mini, panel }) Assert.Equal(1.75, ScaleOf((FrameworkElement)each.FindName("Root")));
        // There is room for less, so the menu gives way as it does in a narrow window.
        Assert.True(window.IsRail);
        Assert.Equal((Math.Min(700, SystemParameters.WorkArea.Width), least), (window.MinWidth, 440));
        // Windows has whole pixels only.
        Assert.InRange(mini.Width, width * 1.75 - 1, width * 1.75 + 1);
        Assert.InRange(panel.Width, 470 * 1.75 - 1, 470 * 1.75 + 1);
        model.Zoom = 100;
        await Idle(window);
        Assert.Equal((false, 440.0), (window.IsRail, window.MinWidth));
        Assert.InRange(mini.Width, width - 1, width + 1);
        Assert.InRange(panel.Width, 469, 471);
        mini.Close();
        panel.Close();
        window.Close();
        // One that is gone isn't touched any more.
        model.Zoom = 125;
        Assert.Equal(1, ScaleOf((FrameworkElement)mini.FindName("Root")));
    });

    [Fact]
    public void Ctrl_with_plus_minus_and_0_zooms_and_says_so() => TokensWindowTests.OnWindowThread(async () =>
    {
        TextSize.Scale = 1;
        var (model, window) = await TokensWindowTests.OpenFrame();
        var said = new List<string>();
        void Hear(string text) => said.Add(text);
        MainWindow.Told += Hear;
        try
        {
            foreach (var key in new[] { Key.OemPlus, Key.Add, Key.OemMinus, Key.NumPad0, Key.D0, Key.Subtract, Key.Subtract, Key.Subtract }) await TokensWindowTests.Type(window, key, ctrl: true);
            Assert.Equal(["Zoom 110%", "Zoom 125%", "Zoom 110%", "Zoom 100%", "The zoom is 100% already", "Zoom 90%", "Zoom 80%", "Zoom 80%, which is the smallest"], said);
            await TokensWindowTests.Type(window, Key.OemPlus);
            Assert.Equal(80, model.Zoom);
            // While a shortcut key is being chosen, every key is for that.
            foreach (var choosing in new Action<bool>[] { on => model.UsageKey.Choosing = on ? () => { } : null, on => model.OpenKey.Choosing = on ? () => { } : null, on => model.Keys.Choosing = on ? _ => { } : null })
            {
                choosing(true);
                await TokensWindowTests.Type(window, Key.OemPlus, ctrl: true);
                Assert.Equal((80, 0.8), (model.Zoom, TextSize.Scale));
                choosing(false);
            }
        }
        finally { MainWindow.Told -= Hear; }
        window.Close();
        Assert.Equal(1, ZoomKeys.Step(Key.OemPlus, ModifierKeys.Control | ModifierKeys.Shift));
        // AltGr counts as Ctrl and Alt, and writes a letter.
        Assert.Null(ZoomKeys.Step(Key.OemPlus, ModifierKeys.Control | ModifierKeys.Alt));
        Assert.Contains(KeyList.Of(model)[0].Lines, l => l.Keys == "Ctrl+Plus, Ctrl+Minus, Ctrl+0");
    });

    [Fact]
    public void The_choice_of_the_zoom_shows_what_the_keys_did_and_is_kept() => TokensWindowTests.OnWindowThread(async () =>
    {
        TextSize.Scale = 1;
        var (model, window, page) = await Settings();
        model.ZoomBy(1);
        await Idle(window);
        Assert.Equal(110, page.SizeAndTime.ZoomChoice.SelectedValue);
        page.SizeAndTime.ZoomChoice.SelectedValue = 150;
        await Idle(window);
        Assert.Equal((150, 1.5, 1.5), (model.Settings.Zoom, TextSize.Scale, ScaleOf(page)));
        window.Close();
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "settings.json"), """{"Zoom":5000}""");
            Assert.Equal(100, App.Settings.Load(root).Zoom);
            new App.Settings { Zoom = 150 }.Save(root);
            Assert.Equal(150, App.Settings.Load(root).Zoom);
        }
        finally { Directory.Delete(root, true); }
    });
}
