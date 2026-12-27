using System.Windows;
using System.Windows.Controls;
using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

/// What an update that installs itself takes for an open window, and the switches in Settings.
public sealed partial class TokensWindowTests
{
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    public void After_an_update_that_nobody_saw_there_is_no_window(bool byWindows, bool noWindow, bool chosen)
    {
        var shows = WindowKeeper.ShowsAtStart(byWindows, new() { ShowAtSignIn = chosen }, noWindow);
        Assert.Equal(!noWindow, shows);
        var options = Options.Parse(["--no-window"]);
        Assert.Equal((true, true), (options.NoWindow, options.Background));
        Assert.False(Options.Parse(["--background"]).NoWindow);
        Assert.False(options.Minimized);
        options = Options.Parse(["--minimized"]);
        Assert.Equal((true, true, true), (options.Minimized, options.NoWindow, options.Background));
    }

    [Fact]
    public void Every_window_that_a_restart_would_take_away_counts_as_open() => OnWindowThread(() =>
    {
        static Window Made() => new() { Left = -20_000, Top = 0, Width = 200, Height = 100, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
        var (main, panel, other) = (Made(), Made(), Made());
        bool Open() => WindowFamily.AnyOpen(main, panel);
        Assert.False(Open());
        main.Show();
        Assert.True(Open());
        // An update that was asked for in a terminal goes on with the main window open, but not with anything else.
        bool OpenButMain() => WindowFamily.AnyOpen(main, panel, butMain: true);
        Assert.False(OpenButMain());
        var own = Made();
        own.Owner = main;
        own.Show();
        Assert.True(OpenButMain());
        own.Hide();
        Assert.True(OpenButMain());
        own.Close();
        Assert.False(OpenButMain());
        // Minimized to the taskbar it comes back so. What was put away with it still counts.
        main.WindowState = WindowState.Minimized;
        Assert.False(Open());
        var page = Made();
        page.Owner = main;
        page.Show();
        Assert.True(Open());
        page.Close();
        main.WindowState = WindowState.Normal;
        Assert.True(Open());
        main.WindowState = WindowState.Minimized;
        // Minimized to the clock.
        main.Hide();
        Assert.False(Open());
        // Put away with a dialog on it.
        var dialog = Made();
        dialog.Owner = main;
        dialog.Show();
        dialog.Hide();
        Assert.True(Open());
        dialog.Close();
        Assert.False(Open());
        main.WindowState = WindowState.Normal;
        (panel.WindowStyle, other.WindowStyle) = (WindowStyle.None, WindowStyle.None);
        panel.Show();
        Assert.True(Open());
        panel.Hide();
        other.Show();
        Assert.True(Open());
        other.Hide();
        Assert.True(Open());
        other.Close();
        Assert.False(Open());
        main.Close();
        panel.Close();
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Limits_that_stay_on_screen_come_back_so_they_do_not_count(bool atEdge) => OnWindowThread(async () =>
    {
        var model = await Demo();
        Window limits = atEdge ? new EdgeWindow(model) : new MiniWindow(model);
        if (limits is MiniWindow mini) mini.Open(); else ((EdgeWindow)limits).Open();
        await Settle(limits);
        var (main, panel) = (new Window(), new Window());
        Assert.True(limits.IsVisible);
        Assert.False(WindowFamily.AnyOpen(main, panel));
        limits.Close();
    });

    [Fact]
    public void The_bar_of_a_dictation_counts_only_while_it_is_there() => OnWindowThread(() =>
    {
        using var made = new Dictation(new() { On = true }, () => { });
        DictationBar.Follow(made);
        var (main, panel) = (new Window(), new Window());
        void Goes(DictationStage stage) => typeof(Dictation).GetMethod("Show", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, [typeof(DictationStage), typeof(string), typeof(string), typeof(bool)])!
            .Invoke(made, [stage, "", "", false]);
        Goes(DictationStage.Listening);
        Assert.True(WindowFamily.AnyOpen(main, panel));
        // It is kept for the next time.
        Goes(DictationStage.Idle);
        Assert.False(WindowFamily.AnyOpen(main, panel));
        return Task.CompletedTask;
    });

    /// Files are chosen in dialogs of Windows, and the shortcut key hides them with the window.
    [Fact]
    public void A_question_of_Windows_counts_also_while_it_is_put_away() => OnWindowThread(async () =>
    {
        var main = new Window { Left = -20_000, Top = 0, Width = 200, Height = 100, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
        main.Show();
        bool? shown = null, hidden = null;
        async Task Close()
        {
            nint question;
            while ((question = WindowFamily.Others(WindowFamily.Handle(main)).SingleOrDefault()) == 0) await Task.Delay(50);
            main.Hide();
            shown = WindowFamily.AnyOpen(main, new Window());
            WindowFamily.Hide(question);
            hidden = WindowFamily.AnyOpen(main, new Window());
            WindowFamily.ShowAgain(question);
            SendMessage(question, 0x10, 0, 0);
        }
        var closes = Close();
        MessageBox.Show(main, "Which file?", "OmniGraft");
        await closes;
        Assert.Equal((true, true), (shown, hidden));
        Assert.False(WindowFamily.AnyOpen(main, new Window()));
        main.Close();
    });

    [Fact]
    public void The_switch_for_omnigraft_adds_it_takes_it_away_and_says_so() => OnWindowThread(async () =>
    {
        var (backend, model, _) = await WithTerminals();
        var page = new SettingsPage(model);
        var window = new PageWindow(page) { Left = -20_000, Top = 0, Width = 1000, Height = 700, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        page.Choose(page.WindowsAndUpdates);
        await page.LookForOmniGraftAsync();
        Assert.Equal((false, true, Visibility.Collapsed), (page.WordSwitch.IsChecked, page.WordSwitch.IsEnabled, page.WordState.Visibility));
        // The folder is named before anything is changed.
        Assert.Contains(@"C:\made up\short-commands", page.WordLine.Note);
        await page.ChangeWordAsync(true);
        Assert.Equal((true, true, true), (page.WordSwitch.IsChecked, backend.HasItself, backend.IsInPath));
        Assert.Contains("Open a new terminal", page.WordState.Text);
        Assert.False(page.TabState.IsVisible);
        await page.ChangeWordAsync(false);
        Assert.Equal((false, false), (page.WordSwitch.IsChecked, backend.HasItself));
        Assert.StartsWith("Done.", page.WordState.Text);
        Assert.Contains("Turn on “Type omnigraft in every terminal”", page.TabState.Text);

        backend.ShortProblem = new OmniGraft.Core.GraftException("The disk is full.");
        await page.ChangeWordAsync(true);
        Assert.Equal((false, true, "The disk is full."), (page.WordSwitch.IsChecked, page.WordSwitch.IsEnabled, page.WordState.Text));
        // Another one is left as it is.
        (backend.ShortProblem, backend.IsInPath, backend.ItselfElsewhere) = (null, false, @"C:\made up\other\omnigraft.exe");
        await page.LookForOmniGraftAsync();
        Assert.False(page.WordSwitch.IsEnabled);
        Assert.Contains(@"C:\made up\other\omnigraft.exe", page.WordState.Text);
        (backend.ItselfElsewhere, backend.CanAddToPath) = (null, false);
        await page.LookForOmniGraftAsync();
        Assert.False(page.WordSwitch.IsEnabled);
        Assert.Contains("leaves your PATH alone", page.WordLine.Note);
        // The folder that has the command in it, which the one for short commands need not have.
        Assert.EndsWith(": " + System.IO.Path.GetDirectoryName(backend.HookProgram), page.WordLine.Note);
        // Done as it says. It is no other one then.
        backend.ItselfElsewhere = backend.HookProgram;
        await page.LookForOmniGraftAsync();
        Assert.Equal("Terminals find this omnigraft.", page.WordState.Text);
        Assert.False(page.TabState.IsVisible);
        window.Close();
    });

    [Fact]
    public void The_window_in_front_shows_the_update() => OnWindowThread(async () =>
    {
        var model = new MainModel(new FakeBackend { NewVersion = "9.0.0" });
        await model.LoadAsync();
        var window = Unshown(model);
        window.Show();
        await Settle(window);
        var its = WindowFamily.Handle(window);
        Assert.False(window.ShowsUpdate(its));
        await model.CheckForUpdateAsync();
        Assert.Equal((true, false), (window.ShowsUpdate(its), window.ShowsUpdate(0)));
        window.WindowState = WindowState.Minimized;
        Assert.False(window.ShowsUpdate(its));
        window.Hide();
        window.WindowState = WindowState.Normal;
        Assert.False(window.ShowsUpdate(its));
        window.Close();
    });

    [Fact]
    public async Task What_the_installer_did_is_said_once()
    {
        var backend = new FakeBackend { HasShortNews = true };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.TellOfCommandAsync();
        Assert.StartsWith("You can type omnigraft", model.Message);
        Assert.DoesNotContain("profile", model.Message);
        model.Say("");
        await model.TellOfCommandAsync();
        Assert.Equal("", model.Message);
        backend.SetTab(true);
        backend.HasShortNews = true;
        await model.TellOfCommandAsync();
        Assert.Contains("one line to your PowerShell profile", model.Message);
        // The person had put it there before.
        (backend.TabIs, backend.HasShortNews) = (backend.TabIs with { IsOurs = false }, true);
        await model.TellOfCommandAsync();
        Assert.DoesNotContain("profile", model.Message);
    }

    [Fact]
    public void Installing_by_itself_can_only_be_chosen_with_checks_and_downloads() => OnWindowThread(async () =>
    {
        var (_, model, _) = await WithTerminals();
        var page = new SettingsPage(model);
        var window = new PageWindow(page) { Left = -20_000, Top = 0, Width = 1000, Height = 700, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        page.Choose(page.WindowsAndUpdates);
        window.UpdateLayout();
        var box = (CheckBox)page.InstallLine.Content;
        Assert.Equal((false, true), (box.IsChecked, box.IsEnabled));
        model.InstallsUpdates = true;
        Assert.True(box.IsChecked);
        model.DownloadsUpdates = false;
        Assert.Equal((false, false), (box.IsChecked, box.IsEnabled));
        window.Close();
    });
}
