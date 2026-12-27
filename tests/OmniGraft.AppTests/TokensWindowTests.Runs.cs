using System.IO;
using System.Windows;
using System.Windows.Controls;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// How OmniGraft runs: with Windows, without its icon, and how it connects.
public sealed partial class TokensWindowTests
{
    [Fact]
    public void Offline_the_test_is_off_and_every_choice_that_waits_says_so() => OnWindowThread(async () =>
    {
        var (window, page, model) = await SettingsOf(new FakeBackend(), p => p.WindowsAndUpdates);
        var box = page.InternetPart;
        Assert.False(box.OwnLine.IsVisible);
        box.OfflineSwitch.IsChecked = true;
        await Idle(window);
        Assert.True(model.Settings.Offline);
        Assert.False(box.TestButton.IsEnabled);
        // The switch is on this very page, so nothing sends the person to it.
        var note = Assert.Single(Inside<TextBlock>(page.WindowsAndUpdates), t => t.IsVisible && t.Text.StartsWith("Paused now", StringComparison.Ordinal)).Text;
        Assert.Contains("Stay offline", note);
        Assert.DoesNotContain("Windows and updates", note);
        page.Choose(page.Limits);
        await Idle(window);
        Assert.Equal(2, Inside<TextBlock>(page.Limits).Count(t => t.IsVisible && t.Text == model.OfflineNote));
        page.Choose(page.WindowsAndUpdates);
        box.OfflineSwitch.IsChecked = false;
        box.ProxyChoice.SelectedValue = ProxyUse.Own;
        await Idle(window);
        Assert.True(box.OwnLine.IsVisible && box.TestButton.IsEnabled);
        window.Close();
    });

    /// The palette can have no key, and the bar takes no keyboard.
    [Fact]
    public void Without_the_icon_the_dictated_words_can_be_copied_in_the_settings() => OnWindowThread(async () =>
    {
        var (window, page, model) = await SettingsOf(new FakeBackend(), p => p.Dictating);
        var desk = new FakeDesk();
        var speech = Directory.CreateTempSubdirectory("og-speech-").FullName;
        model.Dictation.Start(desk, new FakeMicrophone(), new FakeRecogniser(), new(speech));
        await model.Dictation.Tidied;
        Directory.Delete(speech, true);
        Button? Copies() => Inside<Button>(page.DictationPart).SingleOrDefault(b => b.IsVisible && System.Windows.Automation.AutomationProperties.GetName(b) == "Copy dictated words");
        await Idle(window);
        Assert.Null(Copies());
        model.ShowsTrayIcon = false;
        model.Dictation.Example("Send me the notes.");
        await Idle(window);
        Assert.EndsWith("choose Copy dictated words in its settings, under Dictation.", model.Dictation.Spoken);
        desk.ClipboardBusy = true;
        List<string> told = [];
        void Hear(UIElement text) => told.Add(((TextBlock)text).Text);
        MainWindow.Announced += Hear;
        Press(Copies()!);
        desk.ClipboardBusy = false;
        Press(Copies()!);
        MainWindow.Announced -= Hear;
        Assert.Equal("Send me the notes.", desk.Clipboard);
        Assert.Equal(["Another program is using the clipboard. Try again.", "The words are on the clipboard."], told);
        Assert.True(Copies()!.Focus());
        model.Dictation.Close();
        await Idle(window);
        Assert.Null(Copies());
        Assert.True(page.DictationPart.OnBox.IsKeyboardFocused || page.DictationPart.OnBox.IsFocused);
        window.Close();
    });

    [Fact]
    public void The_test_of_the_connection_is_read_out_and_stands_below_its_line() => OnWindowThread(async () =>
    {
        var (window, page, _) = await SettingsOf(new FakeBackend(), p => p.WindowsAndUpdates);
        List<string> told = [];
        void Hear(UIElement text) => told.Add(((TextBlock)text).Text);
        MainWindow.Announced += Hear;
        Press(page.InternetPart.TestButton);
        await Wait(() => told.Count > 0);
        MainWindow.Announced -= Hear;
        Assert.Equal("The internet connection works. a.example answered.", Assert.Single(told));
        Assert.True(page.InternetPart.TestText.IsVisible);
        window.Close();
    });

    [Fact]
    public void A_saved_password_is_never_shown_and_never_goes_to_another_proxy() => OnWindowThread(async () =>
    {
        var model = new MainModel(new FakeBackend());
        await model.LoadAsync();
        ProxyDialog Open() { var made = new ProxyDialog(null, model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual }; made.Show(); return made; }
        var dialog = Open();
        Press(dialog.Accept);
        Assert.True(dialog.AddressProblem.IsVisible && !dialog.IsSaved);
        (dialog.AddressBox.Text, dialog.UserBox.Text, dialog.PasswordBox.Password) = ("proxy.example.com:8080", "sam", "hunter");
        Assert.False(dialog.AddressProblem.IsVisible);
        Press(dialog.Accept);
        Assert.True(dialog.IsSaved);
        var saved = model.Settings.ProxyPassword;
        Assert.NotEqual("", saved);

        dialog = Open();
        Assert.Equal(("http://proxy.example.com:8080", ""), (dialog.AddressBox.Text, dialog.PasswordBox.Password));
        Assert.True(dialog.RemoveButton.IsVisible);
        dialog.ExceptBox.Text = "inside.example";
        Press(dialog.Accept);
        Assert.Equal((true, saved, "inside.example"), (dialog.IsSaved, model.Settings.ProxyPassword, model.Settings.ProxyExcept));

        dialog = Open();
        dialog.AddressBox.Text = "other.example.com:8080";
        Press(dialog.Accept);
        Assert.True(dialog.PasswordProblem.IsVisible && !dialog.IsSaved);
        Assert.Equal("http://proxy.example.com:8080", model.Settings.ProxyAddress);
        Press(dialog.RemoveButton);
        Press(dialog.Accept);
        Assert.Equal(("http://other.example.com:8080", ""), (model.Settings.ProxyAddress, model.Settings.ProxyPassword));

        dialog = Open();
        (dialog.UserBox.Text, dialog.PasswordBox.Password) = ("", "hunter");
        Press(dialog.Accept);
        Assert.True(dialog.PasswordProblem.IsVisible);
        dialog.Close();
    });

    /// After the undo of a restore, or for another person on this PC.
    [Fact]
    public void A_saved_password_that_can_not_be_read_has_to_be_typed_again() => OnWindowThread(async () =>
    {
        var model = new MainModel(new FakeBackend());
        await model.LoadAsync();
        model.SaveProxy(OwnProxy.Read("proxy.example.com:8080").Its!, "", "sam", "hunter");
        model.Settings.ProxyPassword = "-";
        ProxyDialog Open() { var made = new ProxyDialog(null, model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual }; made.Show(); return made; }
        var dialog = Open();
        Assert.DoesNotContain("Leave the box empty", dialog.PasswordLine.Note);
        Assert.Contains("can’t be read", dialog.PasswordLine.Note);
        Press(dialog.Accept);
        Assert.True(dialog.PasswordProblem.IsVisible && !dialog.IsSaved);
        dialog.PasswordBox.Password = "hunter";
        Press(dialog.Accept);
        Assert.True(dialog.IsSaved);
        Assert.Null((model.Settings.Internet with { Proxy = ProxyUse.Own }).Refusal);

        // Whoever needs none any more can say so.
        model.Settings.ProxyPassword = "-";
        dialog = Open();
        Press(dialog.RemoveButton);
        Press(dialog.Accept);
        Assert.Equal((true, "", "sam"), (dialog.IsSaved, model.Settings.ProxyPassword, model.Settings.ProxyUser));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_stands_about_the_icon_fits_what_closing_the_window_does(bool shown) => OnWindowThread(async () =>
    {
        var model = new MainModel(new FakeBackend());
        await model.LoadAsync();
        model.ShowsTrayIcon = shown;
        Assert.Contains("stays in the taskbar", model.TrayIconNote);
        model.QuitOnClose = true;
        Assert.DoesNotContain("taskbar", model.TrayIconNote);
        Assert.Contains("closing the window quits OmniGraft", model.TrayIconNote, StringComparison.OrdinalIgnoreCase);
    });

    [Fact]
    public void Whoever_opens_it_beside_one_that_runs_as_administrator_reads_a_way_to_quit_that_there_is()
    {
        Assert.Contains("icon by the clock", Program.RunsAsAdministrator(hidesIcon: false));
        Assert.DoesNotContain("icon", Program.RunsAsAdministrator(hidesIcon: true));
        Assert.Contains("Windows and updates", Program.RunsAsAdministrator(hidesIcon: true));
    }

    [Fact]
    public void The_conversation_on_screen_is_named_only_where_it_can_be_seen() => OnWindowThread(async () =>
    {
        var (window, page, model) = await SettingsOf(new FakeBackend(), p => p.Agents);
        var line = Inside<SettingLine>(page.Agents).Single(l => l.Text.StartsWith("Name the conversation on screen"));
        Assert.Equal((true, ""), (line.IsEnabled, line.Note));
        model.ShowsTrayIcon = false;
        await Idle(window);
        Assert.False(line.IsEnabled);
        Assert.Contains("icon by the clock is hidden", line.Note);
        // The panel comes with its key then.
        model.UsageKey.Start(_ => null);
        model.UsageKey.Choose(KeyCombination.Parse("Ctrl+Shift+U")!);
        await Idle(window);
        Assert.True(line.IsEnabled);
        Assert.Contains("Ctrl+Shift+U", line.Note);
        model.UsageKey.TurnOff();
        await Idle(window);
        Assert.False(line.IsEnabled);
        window.Close();
    });

    [Fact]
    public void The_health_check_does_not_announce_questions_that_it_will_not_ask() => OnWindowThread(async () =>
    {
        var (window, page, model) = await SettingsOf(new FakeBackend(), p => p.Help);
        string Says() => string.Join("\n", Inside<TextBlock>(page.HelpPart.HealthPart).Where(t => t.IsVisible).Select(t => t.Text));
        Assert.Contains("To test the internet it asks", Says());
        model.StaysOffline = true;
        await Idle(window);
        Assert.DoesNotContain("To test the internet it asks", Says());
        Assert.Contains("The internet isn’t tested. OmniGraft is set to stay offline.", Says());
        model.StaysOffline = false;
        await Idle(window);
        Assert.Contains("To test the internet it asks", Says());
        window.Close();
    });

    [Fact]
    public void Dictation_offers_to_start_with_Windows_as_soon_as_it_is_on() => OnWindowThread(async () =>
    {
        var (window, page, model) = await SettingsOf(new FakeBackend(), p => p.Dictating);
        var box = Inside<StartOfferBox>(page.Dictating).Single();
        var turns = Inside<DictationBox>(page.Dictating).Single().OnBox;
        for (var i = 0; i < 2; i++)
        {
            Assert.False(box.StartButton.IsVisible);
            turns.IsChecked = true;
            await Idle(window);
            Assert.True(model.Dictation.On && box.StartButton.IsVisible);
            turns.IsChecked = false;
            await Idle(window);
        }
        Assert.False(box.StartButton.IsVisible);
        window.Close();
    });

    [Fact]
    public void A_hidden_icon_comes_only_while_a_notification_is_shown() => OnWindowThread(async () =>
    {
        var model = new MainModel(new FakeBackend());
        await model.LoadAsync();
        List<TaskCompletionSource> waits = [];
        using var tray = new Tray(model, () => { }, new TrayPanel(model, () => { }), () => { })
        {
            Pop = (_, _, _) => { }, Wait = (_, cancel) => { var wait = new TaskCompletionSource(); cancel.Register(() => wait.TrySetCanceled()); waits.Add(wait); return wait.Task; },
        };
        Assert.True(tray.IsShown);
        tray.Tell("A", "a", "");
        Assert.Empty(waits);
        model.ShowsTrayIcon = false;
        Assert.False(tray.IsShown);
        tray.Tell("B", "b", "");
        Assert.True(tray.IsShown);
        // What is read meanwhile takes it away as little as the end of the one before.
        tray.Update();
        Assert.True(tray.IsShown);
        tray.Tell("C", "c", "");
        await Task.Delay(50);
        Assert.Equal((true, 2, true), (tray.IsShown, waits.Count, waits[0].Task.IsCanceled));
        waits[1].SetResult();
        await Wait(() => !tray.IsShown);
        model.ShowsTrayIcon = true;
        Assert.True(tray.IsShown);
    });

    [Fact]
    public void Without_the_icon_the_window_waits_in_the_taskbar_and_every_text_says_so() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var keeper = new WindowKeeper(window, model) { HasIcon = () => model.ShowsTrayIcon };
        model.OutOfTaskbar = true;
        model.ShowsTrayIcon = false;
        // As after a start by Windows.
        keeper.StandBy();
        await Settle(window);
        Assert.Equal((WindowState.Minimized, true, true), (window.WindowState, window.IsVisible, window.ShowInTaskbar));
        keeper.Show();
        await Settle(window);
        Assert.Equal(WindowState.Normal, window.WindowState);
        Assert.True(keeper.Close());
        await Settle(window);
        Assert.Equal((WindowState.Minimized, true, true), (window.WindowState, window.IsVisible, window.ShowInTaskbar));
        Assert.All(new[] { model.CloseNote, model.StartNote }, n => Assert.Contains("taskbar", n));
        Assert.All(new[] { model.MiniNote, model.NamesNote, model.InstallNote }, n => Assert.DoesNotContain("icon by the clock", n));
        Assert.EndsWith("in the taskbar, as before.", model.ComesBackText);
        window.Close();
    });

    [Fact]
    public void Choices_about_a_hidden_icon_are_off_and_say_where_it_can_be_shown() => OnWindowThread(async () =>
    {
        var (window, page, model) = await SettingsOf(new FakeBackend(), p => p.WindowsAndUpdates);
        page.IconChoice.IsChecked = false;
        Assert.True(model.Settings.HideTrayIcon);
        await Idle(window);
        Assert.False(page.ClickChoice.IsEnabled);
        page.Choose(page.Look);
        await Idle(window);
        Assert.False(page.TrayChoice.IsEnabled || page.PanelBox.MenuButton.IsEnabled);
        Assert.Contains(Inside<TextBlock>(page.Look), t => t.IsVisible && t.Text.StartsWith("The icon is hidden now."));
        window.Close();
    });

    [Fact]
    public void Starting_with_Windows_is_offered_beside_a_feature_until_it_is_answered() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        backend.LoadSettings().AlertBelow = 0;
        var (window, page, model) = await SettingsOf(backend, p => p.Notifications);
        StartOfferBox Box(StartFeature feature) => Inside<StartOfferBox>(page.Category).Single(b => b.DataContext == (feature == StartFeature.Limits ? model.StartForLimits : model.StartForAgents));
        Assert.False(Box(StartFeature.Limits).StartButton.IsVisible);
        page.AlertChoice.SelectedValue = 20;
        await Idle(window);
        var box = Box(StartFeature.Limits);
        Assert.True(box.StartButton.IsVisible);
        Press(box.NoButton);
        await Idle(window);
        Assert.False(backend.StartsWithWindows || box.StartButton.IsVisible);
        Assert.StartsWith("You won’t be asked here again.", box.AnswerText.Text);
        page.AlertChoice.SelectedValue = 0;
        page.AlertChoice.SelectedValue = 20;
        Assert.False(model.StartForLimits.IsOffered);
        Assert.Equal(["Limits"], model.Settings.StartAnswered);
        // For good: also when the page is opened again, and after a new start.
        model.ForgetStartAnswers();
        await Idle(window);
        Assert.False(box.StartButton.IsVisible || box.AnswerText.IsVisible);
        var next = new MainModel(new FakeBackend());
        next.Settings.AlertBelow = 20;
        Assert.True(next.StartForLimits.IsOffered);
        next.Settings.StartAnswered = System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(model.Settings))!.StartAnswered;
        Assert.False(next.StartForLimits.IsOffered);

        // Another feature asks for itself.
        page.Choose(page.Agents);
        model.AlertWhenAgentIsDone = true;
        await Idle(window);
        box = Box(StartFeature.Agents);
        Press(box.StartButton);
        await Idle(window);
        Assert.True(backend.StartsWithWindows);
        Assert.StartsWith("OmniGraft now starts with Windows.", box.AnswerText.Text);
        // Turned off by hand: whoever does that knows it.
        model.StartsWithWindows = false;
        Assert.Contains("Agents", model.Settings.StartAnswered);
        Assert.False(model.StartForAgents.IsOffered);
        window.Close();
    });

    [Fact]
    public void Where_Windows_blocks_the_start_the_answer_says_so() => OnWindowThread(async () =>
    {
        var model = new MainModel(new FakeBackend { StartIsBlocked = true });
        await model.LoadAsync();
        model.StartForLimits.Accept();
        Assert.Contains("Windows blocks it", model.StartForLimits.Answer);
        model.ForgetStartAnswers();
        Assert.Equal("", model.StartForLimits.Answer);
    });
}
