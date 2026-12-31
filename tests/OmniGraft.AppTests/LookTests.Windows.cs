using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// Where windows are and how large, after another zoom, and the keys for it on other keyboards.
public sealed partial class LookTests
{
    [StructLayout(LayoutKind.Sequential)] private record struct Edges(int Left, int Top, int Right, int Bottom);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Edges edges);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    private static ScreenBox BoxOf(Window window) => GetWindowRect(new WindowInteropHelper(window).Handle, out var r) ? new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) : default;
    private static void Put(Window window, int left, int top, int width, int height) => SetWindowPos(new WindowInteropHelper(window).Handle, 0, left, top, width, height, 0x4 | 0x10);
    private static void IsInside(Window window) => Assert.Equal(BoxOf(window).Inside(ScreenNow.All()[0].Room), BoxOf(window));

    [Theory]
    [InlineData(0)]
    [InlineData(180)]
    public void The_small_window_keeps_its_own_size_through_a_zoom_and_a_new_start(double height) => TokensWindowTests.OnWindowThread(async () =>
    {
        TextSize.Scale = 1;
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        await Task.WhenAll(model.PollAsync(), model.RefreshAsync());
        model.MiniLimits = MiniLimits.Choices(model).Take(1).Select(c => c.Limit).ToList();
        var area = ScreenNow.All()[0].Area;
        // At the lower right corner, so that it also has to move.
        model.MiniPlace = MiniPlace.Of(area.Right - 420, area.Bottom - 200, 410, height);
        var saved = model.MiniPlace;
        var mini = new MiniWindow(model);
        mini.Open();
        await Idle(mini);
        void Is(double times)
        {
            Assert.InRange(mini.ActualWidth, 410 * times - 1.5, 410 * times + 1.5);
            if (height > 0) Assert.InRange(mini.ActualHeight, height * times - 1.5, height * times + 1.5);
            Assert.True(mini.IsWide);
            IsInside(mini);
        }
        Is(1);
        model.Zoom = 150;
        await Idle(mini);
        await Idle(mini);
        Is(1.5);
        Assert.Equal(saved, model.MiniPlace);
        mini.Close();
        mini = new MiniWindow(model);
        mini.Open();
        await Idle(mini);
        Is(1.5);
        model.Zoom = 100;
        await Idle(mini);
        await Idle(mini);
        Is(1);
        // Where the person put it, and not where the larger one had to go.
        Assert.Equal((saved.Left, saved.Top), (BoxOf(mini).Left, BoxOf(mini).Top));
        // The text size of Windows counts in the same way.
        TextSize.Windows = 1.25;
        await Idle(mini);
        await Idle(mini);
        Is(1.25);
        mini.Close();
    });

    [Fact]
    public void The_saved_size_of_the_small_window_is_read_by_older_versions_and_theirs_here()
    {
        TextSize.Scale = 1.5;
        TextSize.Zoom = 1.25;
        var place = MiniPlace.Of(10, 20, 750, 375);
        // An older one has no zoom, and takes the numbers as they are.
        Assert.Equal((600.0, 300.0), (Math.Round(place.Width, 6), Math.Round(place.Height, 6)));
        Assert.Equal((750.0, 375.0), (Math.Round(place.Now().Width, 6), Math.Round(place.Now().Height, 6)));
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            new App.Settings { MiniPlace = place }.Save(root);
            Assert.Equal(place, App.Settings.Load(root).MiniPlace);
            File.WriteAllText(Path.Combine(root, "settings.json"), """{"MiniPlace":{"Left":1,"Top":2,"Width":600,"Height":0}}""");
            var old = App.Settings.Load(root).MiniPlace!;
            Assert.Null(old.TextScale);
            Assert.Equal((750.0, 0.0), (Math.Round(old.Now().Width, 6), old.Now().Height));
            File.WriteAllText(Path.Combine(root, "settings.json"), """{"MiniPlace":{"Left":1,"Top":2,"Width":600,"Height":0,"TextScale":0}}""");
            Assert.Null(App.Settings.Load(root).MiniPlace);
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("main")]
    [InlineData("conversation")]
    [InlineData("helpers")]
    [InlineData("secrets")]
    [InlineData("files")]
    public void A_window_that_grows_with_the_zoom_stays_on_its_screen(string which) => TokensWindowTests.OnWindowThread(async () =>
    {
        TextSize.Scale = 1;
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        Window window = which switch
        {
            "main" => new MainWindow(model),
            "conversation" => new ChatWindow(new ChatModel(new FakeBackend(), ChatModelTests.Made)),
            "secrets" => new SecretsWindow(new SecretsModel(new FakeBackend(), () => Task.FromResult(SecretsModelTests.All([])), () => AppTests.Now, default)),
            "files" => new MadeFilesWindow(new MadeFilesModel(new FakeBackend(), "Title", [], "", false, () => AppTests.Now)),
            _ => new HelpersWindow(new HelpersModel(new FakeBackend(), "Title", [], [], () => AppTests.Now)),
        };
        (window.WindowStartupLocation, window.ShowActivated) = (WindowStartupLocation.Manual, false);
        window.Show();
        await Idle(window);
        var room = ScreenNow.All()[0].Room;
        var dpi = VisualTreeHelper.GetDpi(window).DpiScaleX;
        void PutInCorner() => Put(window, room.Right - (int)(450 * dpi), room.Bottom - (int)(430 * dpi), (int)(450 * dpi), (int)(430 * dpi));
        PutInCorner();
        await Idle(window);
        var before = BoxOf(window);
        model.Zoom = 200;
        await Idle(window);
        var least = which == "main" ? new Size(800, 680) : new Size(480, which == "files" ? 600 : 480);
        var area = ScreenNow.All()[0].Area;
        Assert.Equal((Math.Min(least.Width, area.Width / dpi), Math.Min(least.Height, area.Height / dpi)), (window.MinWidth, window.MinHeight));
        Assert.True(BoxOf(window).Width > before.Width && BoxOf(window).Width >= window.MinWidth * dpi - 1 && BoxOf(window).Height >= window.MinHeight * dpi - 1);
        IsInside(window);
        // One that is large enough stays, even over the edge where the person put it.
        model.Zoom = 100;
        Put(window, room.Right - 200, 10, (int)(700 * dpi), (int)(500 * dpi));
        var over = BoxOf(window);
        model.Zoom = 110;
        await Idle(window);
        Assert.Equal(over, BoxOf(window));
        // From a full screen it comes back inside too.
        model.Zoom = 100;
        PutInCorner();
        window.WindowState = WindowState.Maximized;
        await Idle(window);
        model.Zoom = 200;
        await Idle(window);
        window.WindowState = WindowState.Normal;
        await Idle(window);
        Assert.True(BoxOf(window).Width >= window.MinWidth * dpi - 1);
        IsInside(window);
        window.Close();
    });

    [Fact]
    public void Its_own_screen_counts_and_not_the_main_one() => TokensWindowTests.OnWindowThread(async () =>
    {
        var window = new Window { Left = 3000, Top = 0, Width = 500, Height = 400, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        window.Show();
        Put(window, 3300, 100, 500, 400);
        var dpi = VisualTreeHelper.GetDpi(window).DpiScaleX;
        ScreenNow[] screens = [new(new(0, 0, 2560, 1392), dpi), new(new(3000, 0, 800, 560), dpi)];
        GrowingWindow.Fit(window, new(900 / dpi, 765 / dpi), screens);
        await Idle(window);
        var (area, box) = (screens[1].Area, BoxOf(window));
        Assert.Equal((area.Width, area.Height), (box.Width, box.Height));
        Assert.Equal(box.Inside(screens[1].Room), box);
        Assert.Equal((area.Width / dpi, area.Height / dpi), (window.MinWidth, window.MinHeight));
        window.Close();
    });

    [Fact]
    public void A_question_that_is_open_follows_the_zoom_and_so_does_a_dialog() => TokensWindowTests.OnWindowThread(async () =>
    {
        TextSize.Scale = 1;
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        var ask = new AskWindow(AskModel.Of(AskModelTests.Request("Bash", new { command = "dir" }), () => "work")!, 0);
        var keys = new KeysDialog(model) { WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        ask.Show();
        keys.Show();
        await Idle(ask);
        var (askWidth, keysWidth, most) = (ask.ActualWidth, keys.ActualWidth, keys.MaxHeight);
        var (area, box) = (SystemParameters.WorkArea, BoxOf(keys));
        Put(keys, ScreenNow.All()[0].Area.Right - box.Width, 0, box.Width, box.Height);
        model.Zoom = 125;
        await Idle(ask);
        Assert.Equal((1.25, 1.25), (ScaleOf(ask.Root), ScaleOf(keys.Root)));
        Assert.InRange(ask.ActualWidth, askWidth * 1.25 - 1, askWidth * 1.25 + 1);
        Assert.InRange(keys.ActualWidth, keysWidth * 1.25 - 1, keysWidth * 1.25 + 1);
        // Still in its corner.
        Assert.InRange(ask.Left + ask.ActualWidth, area.Right - 13, area.Right - 11);
        Assert.InRange(ask.Top + ask.ActualHeight, area.Bottom - 13, area.Bottom - 11);
        IsInside(keys);
        model.Zoom = 100;
        await Idle(ask);
        Assert.InRange(ask.ActualWidth, askWidth - 1, askWidth + 1);
        Assert.InRange(keys.ActualWidth, keysWidth - 1, keysWidth + 1);
        Assert.InRange(keys.MaxHeight, most - 1, most + 1);
        ask.Close();
        keys.Close();
    });

    [Fact]
    public void The_steps_of_the_zoom_follow_the_text_size_of_Windows() => TokensWindowTests.OnWindowThread(async () =>
    {
        TextSize.Scale = 2.25;
        var (model, window, page) = await Settings();
        int[] Steps() => [.. page.SizeAndTime.ZoomChoice.Items.Cast<Choice<int>>().Select(z => z.Key)];
        void Chosen(int zoom)
        {
            Assert.Equal(zoom, page.SizeAndTime.ZoomChoice.SelectedValue);
            Assert.Equal(zoom, model.Zoom);
        }
        Assert.Equal([80, 90, 100], Steps());
        TextSize.Windows = 1;
        await Idle(window);
        Assert.Equal([80, 90, 100, 110, 125, 150, 175, 200], Steps());
        Chosen(100);
        model.ZoomBy(1);
        await Idle(window);
        Chosen(110);
        TextSize.Windows = 2.25;
        await Idle(window);
        // The one there is stays in the list.
        Assert.Equal([80, 90, 100, 110], Steps());
        Chosen(110);
        // Also for a page that comes back later.
        window.Content = null;
        await Idle(window);
        TextSize.Windows = 1.5;
        window.Content = page;
        await Idle(window);
        Assert.Equal([80, 90, 100, 110, 125, 150], Steps());
        Chosen(110);
        window.Close();
    });

    /// Which key types plus and minus on the keyboards of some countries.
    private static SignKey? On(string keyboard, char sign) => (keyboard, sign) switch
    {
        ("French", '-') => new(Key.D6, false),
        ("Czech", '+') => new(Key.D1, false),
        ("Swiss", '+') => new(Key.D1, true),
        (_, '+') => new(Key.OemPlus, keyboard is "English" or "French"),
        _ => new(Key.OemMinus, false),
    };

    [Fact]
    public void A_sign_on_the_row_of_numbers_zooms_only_where_nothing_else_has_the_key() => TokensWindowTests.OnWindowThread(async () =>
    {
        const string usual = "Also with Ctrl+Plus, Ctrl+Minus and Ctrl+0.";
        var before = ZoomKeys.Find;
        // The keyboard there is has both signs somewhere.
        Assert.NotNull(before('+'));
        Assert.NotNull(before('-'));
        try
        {
            foreach (var keyboard in new[] { "English", "German", "Swiss" })
            {
                ZoomKeys.Find = sign => On(keyboard, sign);
                Assert.Equal((usual, "Ctrl+Plus, Ctrl+Minus, Ctrl+0"), (ZoomKeys.Note(AppKeys.Originals), ZoomKeys.Spelled(AppKeys.Originals)));
                Assert.Null(ZoomKeys.Step(Key.D1, ModifierKeys.Control));
                Assert.Null(ZoomKeys.Step(Key.D6, ModifierKeys.Control));
            }
            // Pages open with Ctrl alone, so nothing is in the way of this one.
            Assert.Equal(1, ZoomKeys.Step(Key.D1, ModifierKeys.Control | ModifierKeys.Shift));
            ZoomKeys.Find = sign => On("Czech", sign);
            Assert.Equal(1, ZoomKeys.Step(Key.D1, ModifierKeys.Control));
            Assert.Equal("Ctrl+Plus of the number pad, Ctrl+Minus, Ctrl+0", ZoomKeys.Spelled(AppKeys.Originals));
            Assert.Null(ZoomKeys.Step(Key.D1, ModifierKeys.None));

            ZoomKeys.Find = sign => On("French", sign);
            TextSize.Scale = 1;
            var (model, window) = await TokensWindowTests.OpenFrame();
            string Listed() => KeyList.Of(model)[0].Lines.Single(l => l.Does.StartsWith("Make everything larger")).Keys;
            const string pad = "Ctrl+Plus, Ctrl+Minus of the number pad, Ctrl+0", free = "Ctrl+Plus, Ctrl+Minus, Ctrl+0";
            Assert.Equal(pad, Listed());
            Assert.StartsWith($"{usual} On your keyboard, the minus beside the letters is Ctrl+6, which already does something else, so use that of the number pad.", model.ZoomNote);
            await TokensWindowTests.Type(window, Key.D6, ctrl: true);
            Assert.True(window.Page is ToolsPage);
            Assert.Equal(100, model.Zoom);
            await TokensWindowTests.Type(window, Key.Subtract, ctrl: true);
            Assert.Equal(90, model.Zoom);
            model.Zoom = 100;
            // A search has the key, also on a page without one.
            var told = 0;
            model.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(model.ZoomNote)) told++; };
            Assert.Null(model.Keys.Choose(KeyAction.Tools, new(true, false, true, 'S')));
            Assert.True(told > 0);
            Assert.Equal(free, Listed());
            Assert.Null(model.Keys.Choose(KeyAction.Find, new(true, false, false, '6')));
            Assert.Equal(pad, Listed());
            window.GoTo(Place.Agents);
            await Idle(window);
            await TokensWindowTests.Type(window, Key.D6, ctrl: true);
            Assert.Equal(100, model.Zoom);
            model.Keys.GoBackForAll();
            // With five pages, the 6 is free.
            model.ShowConversations = false;
            model.ShowPage(Place.Projects, false);
            await Idle(window);
            Assert.Equal(free, Listed());
            Assert.StartsWith($"{usual} It makes", model.ZoomNote);
            await TokensWindowTests.Type(window, Key.D6, ctrl: true);
            Assert.Equal(90, model.Zoom);
            window.Close();
        }
        finally { ZoomKeys.Find = before; }
    });
}
