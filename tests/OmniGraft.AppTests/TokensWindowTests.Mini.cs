using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using Forms = System.Windows.Forms;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    [DllImport("user32.dll")] private static extern bool MoveWindow(nint window, int x, int y, int width, int height, bool draw);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out NativeRect rect);
    [DllImport("user32.dll")] private static extern int GetWindowLong(nint window, int index);
    [StructLayout(LayoutKind.Sequential)] private record struct NativeRect(int Left, int Top, int Right, int Bottom);
    private static NativeRect At(Window window) { Assert.True(GetWindowRect(new WindowInteropHelper(window).Handle, out var rect)); return rect; }

    private static async Task<MainModel> Demo()
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        await Task.WhenAll(model.PollAsync(), model.RefreshAsync());
        return model;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2.25)]
    public void The_small_window_remembers_its_place_and_comes_back_on_screen(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var model = await Demo();
            // Few enough for a screen of 1024 by 768, or it couldn't be moved down there.
            model.MiniLimits = MiniLimits.Choices(model).Take(2).Select(c => c.Limit).ToList();
            var area = Forms.Screen.PrimaryScreen!.WorkingArea;
            var window = new MiniWindow(model);
            window.Open();
            await Settle(window);
            Assert.Equal((false, false, true), (window.ShowActivated, window.IsActive, window.Topmost));
            void IsInside() { var r = At(window); Assert.True(r.Left >= area.Left && r.Top >= area.Top && r.Right <= area.Right && r.Bottom <= area.Bottom, $"{r} in {area}"); }
            IsInside();
            Assert.Null(model.MiniPlace);
            Assert.Equal(0, GetWindowLong(new WindowInteropHelper(window).Handle, -16) & 0x30000);

            // Moved by the person. It goes on being as high as what it shows.
            var handle = new WindowInteropHelper(window).Handle;
            var first = At(window);
            Assert.InRange((first.Bottom - first.Top) / VisualDpi(window), 1, 650);
            SendMessage(handle, 0x231, 0, 0);
            MoveWindow(handle, area.Left + 40, area.Top + 50, first.Right - first.Left, first.Bottom - first.Top, true);
            SendMessage(handle, 0x232, 0, 0);
            await Settle(window);
            Assert.Equal((area.Left + 40, area.Top + 50, 0), (model.MiniPlace!.Left, model.MiniPlace.Top, model.MiniPlace.Height));
            Assert.Equal((area.Left + 40, area.Top + 50), (At(window).Left, At(window).Top));

            // Fewer limits, lower window.
            model.MiniLimits = [MiniLimits.Choices(model)[0].Limit];
            await Settle(window);
            Assert.True(window.ActualHeight < (first.Bottom - first.Top) / VisualDpi(window));

            // Sized by the person.
            SendMessage(handle, 0x231, 0, 0);
            var edge = Marshal.AllocHGlobal(16);
            Marshal.StructureToPtr(new NativeRect(area.Left + 40, area.Top + 50, area.Left + 40 + area.Width / 2, area.Top + 50 + area.Height / 2), edge, false);
            // What tells WPF that a person pulls at the corner.
            SendMessage(handle, 0x214, 8, edge);
            Marshal.FreeHGlobal(edge);
            MoveWindow(handle, area.Left + 40, area.Top + 50, area.Width / 2, area.Height / 2, true);
            SendMessage(handle, 0x232, 0, 0);
            await Settle(window);
            var sized = At(window);
            Assert.InRange(model.MiniPlace.Height, 1, area.Height);
            window.Close();
            window = new(model);
            window.Open();
            await Settle(window);
            Assert.Equal(sized, At(window));
            window.Close();

            // On a screen that is gone.
            var gone = new MiniPlace(area.Right + 20_000, area.Top - 9_000, 5_000, 5_000);
            model.MiniPlace = gone;
            window = new(model);
            window.Open();
            await Settle(window);
            IsInside();
            Assert.Equal(gone, model.MiniPlace);
            // A click on its title bar, without moving it.
            handle = new WindowInteropHelper(window).Handle;
            SendMessage(handle, 0x231, 0, 0);
            SendMessage(handle, 0x232, 0, 0);
            await Settle(window);
            Assert.Equal(gone, model.MiniPlace);
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    private static double VisualDpi(Window window) => System.Windows.Media.VisualTreeHelper.GetDpi(window).DpiScaleX;

    [Fact]
    public void Only_sizing_the_small_window_fixes_its_height() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var all = MiniLimits.Choices(model).Select(c => c.Limit).ToList();
        model.MiniLimits = all[..1];
        var window = new MiniWindow(model);
        window.Open();
        await Settle(window);
        var low = window.ActualHeight;
        var handle = new WindowInteropHelper(window).Handle;
        // More to show arrives while the person moves it.
        SendMessage(handle, 0x231, 0, 0);
        model.MiniLimits = all[..3];
        await Settle(window);
        Assert.True(window.ActualHeight > low + 2);
        var at = At(window);
        MoveWindow(handle, at.Left - 30, at.Top + 10, at.Right - at.Left, at.Bottom - at.Top, true);
        SendMessage(handle, 0x232, 0, 0);
        await Settle(window);
        Assert.Equal(0, model.MiniPlace!.Height);
        model.MiniLimits = all[..1];
        await Settle(window);
        Assert.Equal(low, window.ActualHeight, 1.0);
        window.Close();
    });

    /// As Win+Shift+Right does, without the messages of a drag.
    [Fact]
    public void A_move_with_the_keyboard_is_remembered_and_one_by_Windows_is_not() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var all = MiniLimits.Choices(model).Select(c => c.Limit).ToList();
        model.MiniLimits = all[..1];
        var area = Forms.Screen.PrimaryScreen!.WorkingArea;
        var window = new MiniWindow(model);
        window.Open();
        await Settle(window);
        var handle = new WindowInteropHelper(window).Handle;
        void Move(int left, int top) { var r = At(window); MoveWindow(handle, left, top, r.Right - r.Left, r.Bottom - r.Top, true); }
        Move(area.Left + 60, area.Top + 70);
        // What it shows changes before it is remembered.
        model.MiniLimits = all[..2];
        for (var i = 0; model.MiniPlace is null && i < 100; i++) await Task.Delay(50);
        await Settle(window);
        var place = model.MiniPlace;
        Assert.Equal((area.Left + 60, area.Top + 70, 0), (place!.Left, place.Top, place.Height));
        Assert.Equal((area.Left + 60, area.Top + 70), (At(window).Left, At(window).Top));

        // Windows moves it, and tells afterwards that the screens are others now.
        Move(area.Left + 10, area.Top + 10);
        SendMessage(handle, 0x7E, 32, 0);
        await Task.Delay(3500);
        Assert.Equal(place, model.MiniPlace);
        Assert.Equal((area.Left + 60, area.Top + 70), (At(window).Left, At(window).Top));
        window.Close();
    });

    [Fact]
    public void The_shortcut_key_shows_the_panel_also_after_a_double_click_on_the_icon() => OnWindowThread(async () =>
    {
        var panel = new TrayPanel(await Demo(), () => { });
        panel.ToggleByKey();
        Assert.True(panel.IsVisible);
        // The second press of a double-click comes without a click.
        panel.Pressed();
        panel.ToggleByKey();
        Assert.False(panel.IsVisible);
        panel.Pressed();
        panel.ToggleByKey();
        Assert.True(panel.IsVisible);
        panel.ToggleByKey();
        Assert.False(panel.IsVisible);
    });

    [Fact]
    public void The_small_window_says_at_once_why_it_is_empty() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { ListProblem = new GraftException("The list is damaged.") };
        var model = new MainModel(backend, () => AppTests.Now);
        var window = new MiniWindow(model) { Left = -20_000, Top = 0 };
        window.Show();
        var says = (TextBlock)window.FindName("Nothing");
        Assert.Equal("Loading…", says.Text);
        await model.LoadAsync();
        Assert.Equal("The list is damaged.", says.Text);

        backend.ListProblem = null;
        await model.LoadAsync();
        await model.RefreshAsync();
        Assert.Equal(Visibility.Collapsed, says.Visibility);
        // Refreshing can't help with these.
        model.SaveLimitChoices(model.LimitChoices().Select(c => c with { Hidden = true }));
        Assert.Equal((true, "Every limit is hidden. Choose in Settings which ones to show."), (says.IsVisible, says.Text));
        foreach (var app in Enum.GetValues<Provider>()) model.Show(app, false);
        Assert.Equal((true, "Every app is hidden. Choose in Settings which ones to show."), (says.IsVisible, says.Text));
        window.Close();
    });

    [Fact]
    public void The_notes_of_the_small_window_can_be_copied() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var window = new MiniWindow(model) { Left = -20_000, Top = 0 };
        window.Show();
        await Settle(window);
        messagesCopied = [];
        var note = MiniLimits.Of(model).First(a => a.Note.Length > 0).Note;
        Assert.True(RightClick(Inside<TextBlock>(window).First(t => t.Text == note)));
        Messages.CloseMenu();
        await PressCopy(window);
        Assert.Equal([note], messagesCopied);
        foreach (var app in Enum.GetValues<Provider>()) model.Show(app, false);
        model.ShowUsage();
        await Settle(window);
        await PressCopy(window);
        Assert.Equal(MiniLimits.WhyNone(model), messagesCopied[^1]);
        window.Close();
    });

    [Fact]
    public void The_list_of_the_small_window_can_be_reached_with_the_keyboard() => OnWindowThread(async () =>
    {
        var window = new MiniWindow(await Demo()) { Left = -20_000, Top = 0 };
        window.Show();
        await Settle(window);
        var list = (ScrollViewer)window.FindName("Scroller");
        // Tab goes round from the last button.
        var last = (Button)window.FindName("ChooseButton");
        FocusManager.SetFocusedElement(window, last);
        var reached = new List<object>();
        for (var i = 0; i < 4; i++)
        {
            ((UIElement)FocusManager.GetFocusedElement(window)).MoveFocus(new(FocusNavigationDirection.Next));
            reached.Add(FocusManager.GetFocusedElement(window));
        }
        Assert.True(reached.Contains(list), $"Focusable {list.Focusable}, tab stop {KeyboardNavigation.GetIsTabStop(list)}: {string.Join(", ", reached)}");
        Assert.NotEqual("", System.Windows.Automation.AutomationProperties.GetName(list));
        window.Close();
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Choosing_limits_keeps_the_choices_that_are_not_listed(bool paused) => OnWindowThread(async () =>
    {
        var model = await Demo();
        var its = MiniLimits.Choices(model).First(c => c.Account == "Claude work").Limit;
        model.MiniLimits = [its];
        var row = model.Rows.Single(r => MainModel.Key(r.Account) == its.Account);
        if (paused) Assert.Null(await model.DescribeAsync(row, "", "", true, null));
        else model.Show(Provider.Claude, false);
        var dialog = new MiniLimitsDialog(model);
        var lines = ((ItemsControl)dialog.FindName("List")).Items.Cast<MiniChoice>().ToList();
        Assert.DoesNotContain(lines, l => l.Shown || l.Limit.Account == its.Account);
        lines[0].Shown = true;
        Assert.Equal([its, lines[0].Limit], model.MiniLimits);
        lines[0].Shown = false;
        Assert.Equal([its], model.MiniLimits);
        dialog.Close();
    });

    /// Its entry is another one's then, under which it can be taken off.
    [Fact]
    public void A_choice_of_an_account_that_is_listed_once_can_be_taken_off() => OnWindowThread(async () =>
    {
        var model = await Demo();
        model.ListOnce = false;
        var laptop = MiniLimits.Choices(model).First(c => c.Account == "ChatGPT laptop").Limit;
        model.MiniLimits = [laptop];
        model.ListOnce = true;
        var dialog = new MiniLimitsDialog(model);
        var line = ((ItemsControl)dialog.FindName("List")).Items.Cast<MiniChoice>().Single(l => l.Shown);
        Assert.NotEqual(laptop.Account, line.Limit.Account);
        line.Shown = false;
        Assert.Empty(model.MiniLimits);
        dialog.Close();
    });

    [Theory]
    [InlineData(1, 230)]
    [InlineData(1, 300)]
    [InlineData(1, 460)]
    [InlineData(2.25, 230)]
    [InlineData(2.25, 460)]
    public void What_the_small_window_shows_fits(double scale, double width) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var model = await Demo();
            model.MiniLimits = MiniLimits.Choices(model).Select(c => c.Limit).ToList();
            var window = new MiniWindow(model) { Left = -20_000, Top = 0, Width = width * scale };
            window.Show();
            await Settle(window);
            Assert.Equal(width >= 400, window.IsWide);
            var content = (FrameworkElement)((ScrollViewer)window.FindName("Scroller")).Content;
            var texts = Inside<TextBlock>(content).Where(t => t.IsVisible && t.ActualWidth > 0).ToList();
            Assert.True(texts.Count > 5);
            // The square of each account has the colour of its app.
            Assert.Equal(MiniLimits.Of(model).Select(a => (a.Provider, a.Letter)), Inside<AccountMark>(content).Select(m => (((MiniAccount)m.DataContext).Provider, m.Sign)));
            foreach (var text in texts) Assert.InRange(text.TransformToAncestor(content).TransformBounds(new(0, 0, text.ActualWidth, 1)).Right, 1, content.ActualWidth + 0.5);
            foreach (var bar in Inside<ProgressBar>(content)) Assert.True(bar.ActualWidth >= 29, $"{bar.ActualWidth}");
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    /// The scroll bar takes room too, on a small screen above all.
    [Theory]
    [InlineData(1, 230)]
    [InlineData(1, 300)]
    [InlineData(1, 460)]
    [InlineData(2.25, 230)]
    [InlineData(2.25, 460)]
    public void A_long_name_of_a_limit_leaves_room_for_what_is_left(double scale, double width) => OnWindowThread(() => WithText(scale, async () =>
    {
        var model = await Demo();
        model.SaveLimitChoices(model.LimitChoices().Select(c => c with { Label = "Everything I use in a whole week" }));
        model.MiniLimits = MiniLimits.Choices(model).Select(c => c.Limit).ToList();
        var window = new MiniWindow(model) { Left = -20_000, Top = 0, Width = width * scale, MaxHeight = 200 * scale };
        window.Show();
        await Settle(window);
        var scroller = (ScrollViewer)window.FindName("Scroller");
        Assert.Equal(Visibility.Visible, scroller.ComputedVerticalScrollBarVisibility);
        var content = (FrameworkElement)scroller.Content;
        var texts = Inside<TextBlock>(content).Where(t => t.IsVisible && t.DataContext is LimitRow && t.ActualWidth > 0).ToList();
        Assert.Contains(texts, t => t.Text.StartsWith("Everything"));
        foreach (var text in texts) Assert.InRange(text.TransformToAncestor(content).TransformBounds(new(0, 0, text.ActualWidth, 1)).Right, 1, content.ActualWidth + 0.5);
        foreach (var bar in Inside<ProgressBar>(content)) Assert.True(bar.ActualWidth >= 29, $"{bar.ActualWidth}");
        // Enough of it to tell it from others.
        Assert.All(texts.Where(t => t.Text.StartsWith("Everything")), t => Assert.True(t.ActualWidth >= 45, $"{t.ActualWidth}"));
        window.Close();
    }));

    [Fact]
    public void The_small_window_opens_and_closes_with_its_choice() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var quitting = false;
        List<MiniWindow> Open() => HwndSource.CurrentSources.Cast<PresentationSource>().Select(s => s.RootVisual).OfType<MiniWindow>().Where(w => w.IsVisible).ToList();
        MiniWindow.Follow(model, () => quitting);
        Assert.Empty(Open());
        model.ShowMini = true;
        var window = Assert.Single(Open());
        ((ToggleButton)window.FindName("PinButton")).IsChecked = false;
        Assert.Equal((false, false), (model.Settings.MiniOnTop, window.Topmost));
        model.ShowMini = false;
        Assert.Empty(Open());
        // Closed on its own, it stays away.
        model.ShowMini = true;
        Assert.Single(Open()).Close();
        Assert.False(model.ShowMini);
        // With OmniGraft, it comes back the next time.
        model.ShowMini = true;
        quitting = true;
        Assert.Single(Open()).Close();
        Assert.True(model.ShowMini);
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2.25)]
    public void The_shortcut_box_takes_a_combination_and_lets_the_keyboard_out(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var model = await Demo();
            model.UsageKey.Start(k => k?.Key == 'K' ? $"Another program already uses {k}." : null);
            var window = new PageWindow(new SettingsPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
            window.Show();
            await Settle(window);
            var box = (UsageKeyBox)window.FindName("UsageKeyBox");
            var (text, state, off) = ((TextBox)box.FindName("KeyBox"), (TextBlock)box.FindName("StateText"), (Button)box.FindName("OffButton"));
            Assert.Equal(("None", false), (text.Text, off.IsEnabled));
            foreach (var key in new[] { Key.Tab, Key.Escape, Key.Enter, Key.LeftCtrl, Key.RightAlt }) Assert.False(box.Take(key, ModifierKeys.Shift));
            Assert.False(box.Take(Key.F4, ModifierKeys.Alt));
            var read = 0;
            void Heard(UIElement what) { if (what == state) read++; }
            MainWindow.Announced += Heard;
            Assert.True(box.Take(Key.U, ModifierKeys.Control | ModifierKeys.Shift));
            await Settle(window);
            Assert.Equal(("Ctrl+Shift+U", true, 1), (text.Text, off.IsEnabled, read));
            // The longest one there is.
            Assert.True(box.Take(Key.PageDown, ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift));
            await Settle(window);
            Assert.Equal("Ctrl+Alt+Shift+Page Down", text.Text);
            Assert.True(text.ExtentWidth <= text.ViewportWidth, $"{text.ExtentWidth} in {text.ViewportWidth}");
            Assert.True(box.Take(Key.U, ModifierKeys.Control | ModifierKeys.Shift));
            Assert.True(box.Take(Key.K, ModifierKeys.Control | ModifierKeys.Shift));
            await Settle(window);
            Assert.StartsWith("Another program already uses Ctrl+Shift+K.", state.Text);
            Assert.Equal("Ctrl+Shift+U", text.Text);
            // Beside its name or below it, never over it.
            var label = Inside<Label>(box).Single();
            Assert.Equal(("Shortcut key for usage", text), (System.Windows.Automation.AutomationProperties.GetName(text), label.Target));
            Rect In(FrameworkElement part) => part.TransformToAncestor(box).TransformBounds(new(part.RenderSize));
            Assert.False(Rect.Inflate(In(label), -1, -1).IntersectsWith(In(text)));
            foreach (var part in new FrameworkElement[] { text, off, state }) Assert.InRange(In(part).Right, 1, box.ActualWidth + 0.5);
            off.RaiseEvent(new(ButtonBase.ClickEvent));
            await Settle(window);
            Assert.Equal(("None", "", 5), (text.Text, model.Settings.UsageKey, read));
            MainWindow.Announced -= Heard;
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    /// With a combination no keyboard has, as the PC may be in use.
    [Fact]
    public void Windows_says_when_a_combination_is_taken() => OnWindowThread(async () =>
    {
        var (key, pressed) = (new KeyCombination(true, true, true, 0x87), 0);
        using var one = new HotKey(() => pressed++);
        using var other = new HotKey(() => { });
        Assert.Null(one.Take(key));
        Assert.Equal("Another program already uses Ctrl+Alt+Shift+F24.", other.Take(key));
        var source = Assert.Single(HwndSource.CurrentSources.Cast<HwndSource>(), s => s.Handle == one.Window);
        SendMessage(source.Handle, 0x0312, 2, 0);
        Assert.Equal(0, pressed);
        SendMessage(source.Handle, 0x0312, 1, 0);
        Assert.Equal(1, pressed);
        one.Take(null);
        SendMessage(source.Handle, 0x0312, 1, 0);
        Assert.Equal(1, pressed);
        Assert.Null(other.Take(key));
        await Task.CompletedTask;
    });
}
