using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// What is around the windows of pages: messages, dialogs, and who is asked whether OmniGraft is in use.
public sealed partial class TokensWindowTests
{
    /// The text in that window which has these words and can be seen.
    private static TextBlock? Showing(Window window, string words) => Inside<TextBlock>(window).FirstOrDefault(t => t.IsVisible && t.Text.Contains(words) && System.Windows.Automation.AutomationProperties.GetLiveSetting(t) != System.Windows.Automation.AutomationLiveSetting.Off);

    private static Window Plain(Window owner) => new() { Owner = owner, Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, Width = 200, Height = 100 };

    /// Opens the dialog as a click does, and goes on once it is there.
    private static async Task Asking(Window dialog)
    {
        _ = dialog.Dispatcher.BeginInvoke(() => dialog.ShowDialog());
        await Until(dialog, () => dialog.IsVisible);
        await Settle(dialog);
    }

    /// The first is above the second, whichever of our windows are between them.
    private static bool IsAbove(Window one, Window other)
    {
        for (var at = GetWindow(WindowFamily.Handle(other), 3); at != 0; at = GetWindow(at, 3)) if (at == WindowFamily.Handle(one)) return true;
        return false;
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint which);

    [Fact]
    public void What_a_notification_left_out_is_told_in_the_window_of_its_page() => OnWindowThread(async () =>
    {
        var came = 0;
        var model = await Demo();
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ComeForward = () => came++ };
        window.Show();
        await Settle(window);
        var own = window.OpenOut(Place.Usage)!;
        await Settle(own);
        model.Withhold("Budget", "80% of your budget is used.");
        var heard = await Heard(async () => { window.ShowPage(Place.Usage); model.SayWithheld(); await Settle(own); });
        var text = Showing(own, "80% of your budget");
        Assert.NotNull(text);
        // Read out once, and there.
        Assert.Contains(text, heard);
        Assert.DoesNotContain(window.MessageText, heard);
        Assert.True(own.Page.ActualHeight > 100 && own.Page.IsVisible);
        // The other window has it too, and one Dismiss is enough.
        Assert.Contains("80% of your budget", window.MessageText.Text);
        Press(Inside<Button>(own).Single(b => b.IsVisible && System.Windows.Automation.AutomationProperties.GetName(b) == "Dismiss message"));
        await Settle(own);
        Assert.Equal("", model.Message);
        Assert.Null(Showing(own, "budget"));

        // About something in the main window: only there.
        model.Withhold("Claude usage is low", "work: 4% left.");
        heard = await Heard(async () => { window.ShowPage(Place.Accounts); model.SayWithheld(); await Settle(window); });
        Assert.Contains(window.MessageText, heard);
        Assert.Null(Showing(own, "4% left"));
        Assert.Equal(0, came);

        // What stands in a place of its own in the main window is shown by that window, wherever the click has led.
        model.Say("");
        model.ClaudeUpdates.Show(DemoBackend.Newest, [], [model.AllRows.First(r => r is { Provider: Provider.Claude, IsExtra: true }).Account], null);
        model.Withhold(Undetailed.Title, model.ClaudeUpdates.Text);
        window.ShowPage(Place.Usage);
        model.SayWithheld();
        await Settle(window);
        Assert.Equal(1, came);
        window.Close();
    });

    [Fact]
    public void A_message_is_told_where_the_person_is_and_as_a_notification_only_when_no_window_shows_it() => OnWindowThread(async () =>
    {
        var model = await Demo();
        nint front = 0;
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, InFront = () => front };
        window.Show();
        await Settle(window);
        var own = window.OpenOut(Place.Agents)!;
        await Settle(own);
        // In use beside the main window.
        front = WindowFamily.Handle(own);
        var heard = await Heard(async () => { model.Say("The first."); await Settle(own); });
        Assert.Contains(Showing(own, "The first."), heard);
        Assert.DoesNotContain(window.MessageText, heard);
        front = WindowFamily.Handle(window);
        heard = await Heard(async () => { model.Say("The second."); await Settle(own); });
        Assert.Contains(window.MessageText, heard);
        Assert.Null(Showing(own, "The second."));
        Assert.True(window.ShowsMessages);
        // Another program is in front, and only the page can be seen.
        front = 0;
        window.Hide();
        heard = await Heard(async () => { model.Say("The third."); await Settle(own); });
        Assert.Contains(Showing(own, "The third."), heard);
        Assert.True(window.ShowsMessages);
        own.WindowState = WindowState.Minimized;
        Assert.False(window.ShowsMessages);
        window.Close();
    });

    [Fact]
    public void Windows_of_pages_and_their_dialogs_count_as_OmniGraft_in_use() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var (panel, other) = (new TrayPanel(model, () => { }), new Window { Left = -20_000, ShowActivated = false, ShowInTaskbar = false });
        new System.Windows.Interop.WindowInteropHelper(panel).EnsureHandle();
        other.Show();
        var own = window.OpenOut(Place.Usage)!;
        List<Window> dialogs = [Plain(window), Plain(own)];
        foreach (var dialog in dialogs) dialog.Show();
        dialogs.Add(Plain(dialogs[1]));
        dialogs[2].Show();
        bool Uses(Window one) => Session.IsInUse(WindowFamily.Handle(one), window, panel);
        Assert.All([window, own, .. dialogs, panel], one => Assert.True(Uses(one), one.ToString()));
        Assert.False(Uses(other));
        Assert.False(Session.IsInUse(0, window, panel));
        // Closed, it is nobody's any more.
        var gone = WindowFamily.Handle(own);
        own.Close();
        Assert.False(Session.IsInUse(gone, window, panel));
        other.Close();
        window.Close();
    });

    /// A click on a notification about the budget, while something is asked over the main window.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_dialog_comes_before_the_window_of_a_page_that_it_blocks(bool isMinimized) => OnWindowThread(async () =>
    {
        var (_, window) = await OpenFrame();
        window.Go(Place.Settings);
        var own = window.OpenOut(Place.Usage)!;
        await Settle(own);
        var dialog = Plain(window);
        await Asking(dialog);
        if (isMinimized) own.WindowState = WindowState.Minimized;
        // From Ctrl+K, a key, the menu or a link.
        window.GoTo(Place.Usage);
        await Settle(own);
        Assert.Equal((WindowState.Normal, true, false), (own.WindowState, dialog.IsActive, own.IsActive));
        Assert.True(IsAbove(dialog, own));
        // From a notification, the page comes once the dialog is answered.
        window.ShowPage(Place.Usage);
        window.ShowPage(Place.Usage);
        await Settle(own);
        Assert.True(dialog.IsActive);
        dialog.Close();
        await Until(own, () => own.IsActive);
        // The page in the main window never went elsewhere.
        Assert.IsType<SettingsPage>(window.Page);
        window.Close();
    });

    /// The limits were clicked while the list of Ctrl+K was open.
    [Theory]
    [InlineData("subscriptions", typeof(SubscriptionsPage))]
    [InlineData("", typeof(AccountsPage))]
    [InlineData("mini window", typeof(AccountsPage))] // It leads to no page, so the notification still does.
    public void What_is_chosen_in_the_palette_goes_before_a_notification_that_was_clicked_meanwhile(string chooses, Type page) => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        window.Go(Place.Agents);
        Exception? problem = null;
        _ = window.Dispatcher.BeginInvoke(DispatcherPriority.Background, async () =>
        {
            var palette = window.OwnedWindows.OfType<PaletteWindow>().Single();
            try
            {
                await Settle(palette);
                window.ShowPage(Place.Accounts);
                if (chooses.Length == 0) return;
                palette.Box.Text = chooses;
                await Settle(palette);
                await Enter(palette);
            }
            catch (Exception e) { problem = e; }
            finally { if (palette.IsVisible) palette.Close(); }
        });
        await Type(window, Key.K, ctrl: true);
        await Settle(window);
        await Settle(window);
        Assert.Null(problem);
        Assert.Equal(chooses == "mini window", model.ShowMini);
        Assert.Equal(page, window.Page.GetType());
        window.Close();
    });

    /// The newest way counts, also one that doesn't wait, such as a link.
    [Fact]
    public void A_later_way_to_a_page_goes_before_one_that_waits_for_a_dialog() => OnWindowThread(async () =>
    {
        var (_, window) = await OpenFrame();
        var dialog = Plain(window);
        await Asking(dialog);
        window.ShowPage(Place.Usage);
        window.GoTo(Place.Subscriptions);
        dialog.Close();
        await Settle(window);
        await Settle(window);
        Assert.IsType<SubscriptionsPage>(window.Page);
        window.Close();
    });

    [Fact]
    public void A_dialog_that_went_away_with_the_main_window_comes_back_for_the_page_that_it_blocks() => OnWindowThread(async () =>
    {
        var model = await Demo();
        WindowKeeper? keeper = null;
        var window = new MainWindow(model) { ComeForward = () => keeper!.Show() };
        nint front = 0;
        keeper = new(window, model) { InFront = () => front };
        keeper.Show();
        await Settle(window);
        var own = window.OpenOut(Place.Usage)!;
        await Settle(own);
        var dialog = new KeysDialog(model) { Owner = window };
        await Asking(dialog);
        front = WindowFamily.Handle(window);
        keeper.Toggle();
        await Settle(window);
        Assert.Equal(WindowState.Minimized, window.WindowState);
        window.ShowPage(Place.Usage);
        await Settle(window);
        await Until(dialog, () => dialog.IsActive);
        Assert.Equal(WindowState.Normal, window.WindowState);
        dialog.Close();
        await Settle(window);

        // And the other way round: the page is in the taskbar with its dialog, and the main window is asked for.
        dialog = new KeysDialog(model) { Owner = own };
        await Asking(dialog);
        own.WindowState = WindowState.Minimized;
        await Settle(window);
        keeper.Show();
        await Until(dialog, () => dialog.IsActive);
        Assert.Equal(WindowState.Normal, own.WindowState);
        dialog.Close();
        window.Close();
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Closing_the_window_of_a_page_leaves_the_keyboard_on_the_page_and_not_on_a_button_that_is_gone(bool inStandIn) => OnWindowThread(async () =>
    {
        var (_, window) = await OpenFrame();
        window.GoTo(Place.Usage);
        await Settle(window);
        var own = window.OpenOut(Place.Usage)!;
        await Settle(own);
        if (inStandIn) StandInOf(window).TakeKeyboard(); else window.Menu.Focus();
        var held = HeldIn(window);
        own.Close();
        await Settle(window);
        SetActiveWindow(WindowFamily.Handle(window));
        await Settle(window);
        await Settle(window);
        if (inStandIn) Assert.True(IsIn(window.Page, HeldIn(window)) && ((UIElement)HeldIn(window)!).IsVisible, $"{HeldIn(window)}");
        // Somebody who went on elsewhere stays there.
        else Assert.Same(held, HeldIn(window));
        window.Close();
    });

    [Fact]
    public void Only_pages_that_are_there_are_read_as_pages_in_windows()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        File.WriteAllText(Path.Combine(folder, "settings.json"), """{ "OutPages": ["99", "1", " Usage", "Agents", "Nothing"], "PagePlaces": { "99": { "Left": 0, "Top": 0, "Width": 400, "Height": 400 }, "Agents": { "Left": 0, "Top": 0, "Width": 400, "Height": 400 } } }""");
        var read = OmniGraft.App.Settings.Load(folder);
        Assert.Equal(("Agents", "Agents"), (Assert.Single(read.OutPages), Assert.Single(read.PagePlaces).Key));
        Directory.Delete(folder, true);
    }

    [Fact]
    public void A_page_that_is_hidden_from_the_menu_and_out_says_both() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        window.Go(Place.Usage);
        var own = window.OpenOut(Place.Usage)!;
        model.ShowPage(Place.Usage, false);
        await Settle(window);
        Assert.Equal("Usage and cost. In the menu only while it is open. In its own window", LineOf(window, Place.Usage).Hint);
        own.Close();
        Assert.Equal("Usage and cost. In the menu only while it is open", LineOf(window, Place.Usage).Hint);
        window.Close();
    });

    [Fact]
    public void A_chosen_screen_that_is_the_main_one_now_is_its_own_choice()
    {
        var (main, right) = (Made(0, 0, 1920, 1080) with { Id = "a" }, Made(1920, 0, 2560, 1440) with { Id = "b" });
        var spot = EdgePlace.SpotOf(right);
        ScreenNow[] screens = [right, main];
        // Chosen by its name, so choosing “The main screen” is something else, and can be saved.
        Assert.Equal((spot, "Chosen screen, now main"), (WindowScreens.Chosen(screens, spot).Key, WindowScreens.Chosen(screens, spot).Value));
        Assert.Contains(WindowScreens.Choices(screens, spot), c => c.Key == WindowScreens.Main);
        Assert.Equal(WindowScreens.Main, WindowScreens.Chosen(screens, WindowScreens.Main).Key);
        Assert.DoesNotContain(WindowScreens.Choices(screens, WindowScreens.Main), c => c.Value.StartsWith("Chosen"));
    }

    [Fact]
    public void Hiding_names_from_the_palette_is_told_in_the_window_it_was_opened_from() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var own = window.OpenOut(Place.Usage)!;
        var told = new List<UIElement>();
        void Hear(UIElement about, string text) { if (text.StartsWith("Names")) told.Add(about); }
        MainWindow.ToldAbout += Hear;
        try
        {
            var lines = new PaletteLines(window, model, own);
            lines.For("hide names").Lines[0].Go();
            lines.SwitchNames();
            new PaletteLines(window, model).SwitchNames();
            window.SwitchNames();
        }
        finally { MainWindow.ToldAbout -= Hear; }
        Assert.Equal([own, own, window, window], told);
        window.Close();
    });
}
