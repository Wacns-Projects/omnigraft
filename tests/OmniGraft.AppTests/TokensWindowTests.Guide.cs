using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// The setup guide, the pages of help and the demo that is opened from them.
public sealed partial class TokensWindowTests
{
    private static async Task<MainModel> GuideOf(IBackend backend)
    {
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        await Task.WhenAll(model.PollAsync(), model.RefreshAsync());
        return model;
    }

    [Fact]
    public void Guide_shows_by_itself_only_on_a_first_start()
    {
        var root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            Assert.True(App.Settings.Load(Path.Combine(root, "not there")).ShowsGuide);
            Assert.True(App.Settings.Load(root).ShowsGuide);
            // What is left after everything was erased.
            File.WriteAllText(Path.Combine(root, ".lock"), "");
            File.WriteAllText(Path.Combine(root, ".opening.lock"), "");
            var backups = Directory.CreateDirectory(Path.Combine(root, "backups")).FullName;
            Assert.True(App.Settings.Load(root).ShowsGuide);
            File.WriteAllText(Path.Combine(backups, "one.zip"), "");
            Assert.False(App.Settings.Load(root).ShowsGuide);
            File.Delete(Path.Combine(backups, "one.zip"));
            // Any trace of earlier use, also when the settings are lost.
            File.WriteAllText(Path.Combine(root, "accounts.json"), "[]");
            Assert.False(App.Settings.Load(root).ShowsGuide);
            File.WriteAllText(App.Settings.PathIn(root), """{ "NewsSeen": "0.3.0" }""");
            Assert.False(App.Settings.Load(root).ShowsGuide);
            File.WriteAllText(App.Settings.PathIn(root), "{ broken");
            Assert.False(App.Settings.Load(root).ShowsGuide);
            // It stays until it is closed.
            new App.Settings { ShowsGuide = true }.Save(root);
            Assert.True(App.Settings.Load(root).ShowsGuide);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Guide_names_what_is_missing_and_never_an_account()
    {
        var backend = new FakeBackend { HasChatGpt = true, SignedOut = true, Email = "somebody@example.com" };
        backend.LoadSettings().ShowsGuide = true;
        var model = await GuideOf(backend);
        var steps = model.GuideSteps();
        Assert.Equal(["Find your apps", "Sign in to Claude", "Sign in to ChatGPT", "Add another account"], steps.Select(s => s.Name));
        Assert.Contains("Claude and ChatGPT are on this PC.", steps[0].Note);
        Assert.Contains("without Antigravity", steps[0].Note);
        Assert.Equal((GuideState.Missing, "Open Claude", true), (steps[1].State, steps[1].Action, steps[1].IsNext));
        Assert.Single(steps, s => s.IsNext);
        Assert.Equal("2 of 4 steps done", MainModel.GuideProgress(steps));
        Assert.All(steps, s => Assert.DoesNotContain("somebody", s.ToString()));

        backend.SignedOut = false;
        backend.EveryoneSignedIn = true;
        await model.RefreshAsync(asked: true);
        steps = model.GuideSteps();
        Assert.Equal("You are ready.", MainModel.GuideProgress(steps));
        Assert.All(steps, s => Assert.DoesNotContain("somebody", s.ToString()));
    }

    [Fact]
    public async Task Guide_without_any_app_says_what_to_install()
    {
        var model = await GuideOf(DemoScenes.Backend(DemoScenes.Of("no-apps")!));
        var steps = model.GuideSteps();
        // There is nothing to add an account to yet.
        Assert.Equal(["Install an app"], steps.Select(s => s.Name));
        Assert.Equal(("Look again", true), (steps[0].Action, steps[0].IsNext));
        Assert.Equal("1 step to do", MainModel.GuideProgress(steps));
    }

    [Fact]
    public void ADemoPictureShowsTheChosenScene()
    {
        foreach (var scene in DemoScenes.All)
            Assert.Equal(scene.Key, Screenshot.DemoOf(Options.Parse(["--demo", "--scene", scene.Key, "--screenshot", "a.png"])).Scene?.Key);
        Assert.Equal(DemoScenes.All[0].Key, Screenshot.DemoOf(Options.Parse(["--demo"])).Scene?.Key);
        Assert.Null(Screenshot.DemoOf(Options.Parse(["--demo", "--screenshot", "a.png"])).Scene);
    }

    [Fact]
    public void GuideSaysThatStillNoAppWasFound() => OnWindowThread(async () =>
    {
        var (_, window) = await OpenFrame(DemoScenes.Backend(DemoScenes.Of("no-apps")!));
        var guide = window.Accounts.GuidePart;
        List<string> told = [];
        void Hears(string text) => told.Add(text);
        MainWindow.Told += Hears;
        var look = Inside<Button>(guide).Single(b => b.IsVisible && Equals(b.Content, "Look again"));
        Assert.True(look.Focus());
        Assert.DoesNotContain(Inside<TextBlock>(guide), t => t.IsVisible && t.Text.Contains("Still none found"));
        look.RaiseEvent(new(ButtonBase.ClickEvent));
        for (var i = 0; told.Count == 0; i++) { Assert.True(i < 200); await Task.Delay(20); }
        await Settle(window);
        Assert.StartsWith("Still none found at ", Assert.Single(told));
        Assert.Single(Inside<TextBlock>(guide), t => t.IsVisible && t.Text == told[0]);
        MainWindow.Told -= Hears;
        Assert.Equal("Look again", (FocusManager.GetFocusedElement(window) as Button)?.Content);
        window.Close();
    });

    [Fact]
    public void TheDemoOpensNoBrowser() => OnWindowThread(async () =>
    {
        var backend = DemoScenes.Backend(DemoScenes.Of("update")!);
        var (model, window) = await OpenFrame(backend);
        for (var i = 0; model.NewsPage is null; i++) { Assert.True(i < 200); await model.CheckForUpdateAsync(asked: true); await Task.Delay(20); }
        window.ShowNews(window, new());
        for (var i = 0; !model.UpdateStatus.Contains("opens no browser"); i++) { Assert.True(i < 200, model.UpdateStatus); await Task.Delay(20); }
        window.Close();
    });

    [Fact]
    public void Guide_can_be_left_and_opened_again() => OnWindowThread(async () =>
    {
        var backend = new DemoBackend(antigravity: false) { IsFirst = true };
        var (model, window) = await OpenFrame(backend);
        var guide = window.Accounts.GuidePart;
        Assert.True(guide.IsVisible);
        Assert.DoesNotContain(Inside<TextBlock>(window.Accounts), t => t.IsVisible && t.Text.StartsWith("Add an account to use a second"));
        // What other tools have is offered in its last step, and not once more below.
        Assert.NotEqual("", model.ImportOffer);
        Assert.DoesNotContain(Inside<Button>(window.Accounts), b => b.IsVisible && Equals(b.Content, "Not now"));
        Assert.Single(Inside<Button>(guide), b => b.IsVisible && Equals(b.Content, "Import…"));

        // It follows by itself, and looking again at the same doesn't take the keyboard.
        var open = Inside<Button>(guide).Single(b => b.IsVisible && Equals(b.Content, "Open ChatGPT"));
        Assert.True(open.Focus());
        await model.PollAsync();
        await Settle(window);
        Assert.Same(open, FocusManager.GetFocusedElement(window));
        open.RaiseEvent(new(ButtonBase.ClickEvent));
        for (var i = 0; guide.ProgressText.Text != "You are ready."; i++) { Assert.True(i < 100, guide.ProgressText.Text); await Task.Delay(100); await model.PollAsync(); await Settle(window); }
        Assert.True(guide.IsKeyboardFocusWithin && guide.HelpButton.IsVisible);

        guide.CloseButton.RaiseEvent(new(ButtonBase.ClickEvent));
        await Settle(window);
        Assert.False(guide.IsVisible || backend.LoadSettings().ShowsGuide);
        Assert.Contains(Inside<Button>(window.Accounts), b => b.IsVisible && Equals(b.Content, "Not now"));

        window.ShowHelp(null);
        await Settle(window);
        ((SettingsPage)window.Page).HowToPart.GuideButton.RaiseEvent(new(ButtonBase.ClickEvent));
        await Settle(window);
        Assert.Equal((nameof(Place.Accounts), true), (window.PageNow, guide.IsVisible));
        Assert.True(guide.IsKeyboardFocusWithin);
        window.Close();
    });

    [Fact]
    public async Task Guide_says_when_only_Claude_Code_is_signed_in()
    {
        var backend = new FakeBackend { EveryoneSignedIn = true, OutOfApp = true };
        backend.LoadSettings().ShowsGuide = true;
        var at = AppTests.Now;
        var model = new MainModel(backend, () => at);
        await model.LoadAsync();
        await Task.WhenAll(model.PollAsync(), model.RefreshAsync());
        GuideStep Claude() => model.GuideSteps().Single(s => s.Name == "Sign in to Claude");
        Assert.Equal((GuideState.Missing, "Open Claude", true), (Claude().State, Claude().Action, Claude().IsNext));
        Assert.Contains("Claude Code is signed in", Claude().Note);
        Assert.NotEqual(MainModel.Ready, MainModel.GuideProgress(model.GuideSteps()));

        // It follows by itself while the app is open, without asking the service each time.
        backend.Open.Add("default");
        at = at.AddMinutes(30);
        var reads = backend.Reads.Count;
        await model.PollAsync();
        backend.OutOfApp = false;
        for (var i = 0; Claude().State != GuideState.Done; i++) { Assert.True(i < 50, Claude().Note); await model.PollAsync(); await Task.Delay(20); }
        Assert.Equal(reads, backend.Reads.Count);
    }

    /// The guide looks at the sign-in every few seconds. That is no try to read the usage, or the account would never be due.
    [Theory]
    [InlineData(10, false)]
    [InlineData(10, true)]
    [InlineData(0, false)]
    public async Task Guide_that_waits_for_the_app_leaves_the_refresh_as_it_is(int every, bool hasFailed)
    {
        var backend = new FakeBackend { EveryoneSignedIn = true, OutOfApp = true };
        (backend.LoadSettings().ShowsGuide, backend.LoadSettings().RefreshEvery) = (true, every);
        backend.Open.Add("default");
        var at = AppTests.Now;
        var model = new MainModel(backend, () => at);
        await model.LoadAsync();
        var row = model.Rows.Single(r => r.Account is { Provider: Provider.Claude, IsDefault: true });
        if (hasFailed) backend.UsageProblem = new GraftException("No connection.");
        await model.PollAsync();
        await model.RefreshDueAsync();
        backend.UsageProblem = null;
        Assert.True(model.ShowsGuide && row.IsOpen == true && row.SignIn is { OutOfApp: true });
        Assert.Equal((at, hasFailed), (row.LastTried, row.UsageFailed));
        int Reads() => backend.Reads.Count(n => n == "default");
        var (first, tried, note) = (Reads(), 0, row.UsageNote);
        // As the app does it: a look every 5 seconds, and once a minute whatever is due.
        for (var minute = 1; minute <= 12; minute++)
        {
            for (var i = 0; i < 12; i++)
            {
                at = at.AddSeconds(5);
                await model.PollAsync();
                for (var waited = 0; row.Reading; waited++) { Assert.True(waited < 500, "It never ended."); await Task.Delay(10); }
            }
            var (reads, last) = (Reads(), row.LastTried);
            await model.RefreshDueAsync();
            Assert.InRange(Reads() - reads, 0, 1);
            // At once again, nothing is due.
            reads = Reads();
            await model.RefreshDueAsync();
            Assert.Equal(reads, Reads());
            if (row.LastTried != last) tried++;
        }
        // Without a refresh by time, only the sign-in is looked at, and that not every minute.
        if (every == 0) { Assert.Equal(first, Reads()); Assert.InRange(tried, 1, 11); Assert.Equal(note, row.UsageNote); return; }
        Assert.InRange(Reads() - first, 1, 11);
        Assert.False(row.UsageFailed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Guide_hides_the_offer_to_import_only_while_a_step_has_it(bool hasNoApps) => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(new DemoBackend(antigravity: false) { IsFirst = true, HasNoApps = hasNoApps });
        bool Offers() => Inside<Button>(window.Accounts).Any(b => b.IsVisible && Equals(b.Content, "Not now"));
        Assert.True(window.Accounts.GuidePart.IsVisible);
        Assert.NotEqual("", model.ImportOffer);
        Assert.Equal(hasNoApps, Offers());
        await model.AddOnlyAsync(Provider.Claude, "second");
        await Settle(window);
        Assert.DoesNotContain(Inside<Button>(window.Accounts.GuidePart), b => b.IsVisible && Equals(b.Content, "Import…"));
        Assert.True(Offers());
        window.Close();
    });

    [Theory]
    [InlineData("Add account…")]
    [InlineData("Import…")]
    public void Guide_keeps_the_keyboard_where_it_is_when_a_step_changes(string name) => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(new DemoBackend(antigravity: false) { IsFirst = true });
        var guide = window.Accounts.GuidePart;
        Assert.True(Inside<Button>(guide).Single(b => b.IsVisible && Equals(b.Content, name)).Focus());
        // The button before it stays, and would take the keyboard.
        model.Show(Provider.Claude, false);
        await Settle(window);
        Assert.DoesNotContain(model.GuideSteps(), s => s.App == Provider.Claude);
        Assert.Contains(Inside<Button>(guide), b => b.IsVisible && Equals(b.Content, "Open ChatGPT"));
        Assert.Equal(name, Assert.IsAssignableFrom<Button>(Keyboard.FocusedElement).Content);
        window.Close();
    });

    [Fact]
    public void HelpPage_about_conversations_is_gone_while_they_are_off() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        window.ShowHelp(null);
        await Settle(window);
        var page = (SettingsPage)window.Page;
        var lines = new PaletteLines(window, model);
        string[] titles = ["Find an old conversation", "Continue a conversation"];
        // From another page, as the palette is.
        window.Go(Place.Accounts);
        await Settle(window);
        foreach (var on in new[] { true, false, true })
        {
            model.ShowConversations = on;
            foreach (var title in titles)
            {
                Assert.Equal((title, on), (title, page.Find(title).Any(f => f.Setting.Name == title)));
                Assert.Equal((title, on), (title, lines.For(title).Lines.Any(l => l.Name == title)));
            }
            Assert.Contains(page.Find("Answer an agent without its window"), f => f.Setting.Name == "Answer an agent without its window");
            window.ShowHelp(null);
            await Settle(window);
            Assert.Equal(on ? 2 : 0, Inside<SettingLine>(page.HowTo).Count(l => l.IsVisible && titles.Contains(l.Text)));
            window.Go(Place.Accounts);
            await Settle(window);
        }
        window.Close();
    });

    [Theory]
    [InlineData(1180, 1)]
    [InlineData(450, 1)]
    [InlineData(450, 2.25)]
    public void Guide_fits_in_a_narrow_window(double width, double scale) => OnWindowThread(() => WithText(scale, async () =>
    {
        var (_, window) = await OpenFrame(new DemoBackend(antigravity: false) { IsFirst = true }, width * scale);
        var guide = window.Accounts.GuidePart;
        Assert.Contains(Inside<Button>(guide), b => b.IsVisible);
        Assert.All(Inside<FrameworkElement>(guide).Where(p => p.IsVisible && p is Button or TextBlock), p =>
            Assert.InRange(p.TranslatePoint(new(p.ActualWidth, 0), guide).X, 0, guide.ActualWidth + 0.5));
        window.Close();
    }));

    [Theory]
    [InlineData("Accounts", "Use a second account")]
    [InlineData("Usage", "See what your use would cost")]
    [InlineData("Conversations", "Find an old conversation")]
    [InlineData("Agents", "Answer an agent without its window")]
    public void HelpPage_about_the_page_opens_with_the_key(string place, string title) => OnWindowThread(async () =>
    {
        var (_, window) = await OpenFrame();
        window.Go(Enum.Parse<Place>(place));
        await Settle(window);
        await Type(window, Key.F1);
        await Settle(window);
        var page = Assert.IsType<SettingsPage>(window.Page);
        Assert.Same(page.HowTo, page.Category);
        var open = Assert.Single(Inside<Unfold>(page.HowTo), u => u.IsChecked == true);
        Assert.Equal(title, AutomationProperties.GetName(open));
        Assert.True(open.IsKeyboardFocused);
        window.Close();
    });

    [Fact]
    public void HelpPage_opens_from_the_box_to_type_what_to_do() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var lines = new PaletteLines(window, model);
        var line = lines.For("help").Lines.First(l => l.Name == "How to use OmniGraft");
        Assert.Equal(model.Keys.Text(KeyAction.Help), line.Keys);
        line.Go();
        await Settle(window);
        Assert.Same(((SettingsPage)window.Page).HowTo, ((SettingsPage)window.Page).Category);
        // The pages of help, the guide and the demo are found like any setting.
        foreach (var name in HowTos.All.Select(h => h.Title).Append("Setup guide").Append("Try the demo")) Assert.Contains(lines.For(name).Lines, l => l.Name == name);
        window.Close();
    });

    [Fact]
    public void HelpPage_leads_to_a_place_that_is_there() => OnWindowThread(async () =>
    {
        var (_, window) = await OpenFrame();
        foreach (var its in HowTos.All)
        {
            window.ShowHelp(its);
            await Settle(window);
            var page = (SettingsPage)window.Page;
            var button = Assert.Single(Inside<Button>(page.HowTo), b => b.IsVisible && Equals(b.Content, its.Button) && AutomationProperties.GetHelpText(b) == its.Title);
            button.RaiseEvent(new(ButtonBase.ClickEvent));
            await Settle(window);
            if (its.Setting is null) { Assert.Equal(its.Place.ToString(), window.PageNow); continue; }
            Assert.NotSame(page.HowTo, page.Category);
            Assert.Equal(its.Setting, Assert.Single(Inside<SettingLine>(page.Categories), l => l.IsFound).Text.Replace("_", ""));
        }
        window.Close();
    });

    [Fact]
    public void HelpPage_opens_and_closes_like_what_it_is() => OnWindowThread(async () =>
    {
        var (window, page, _) = await SettingsOf(new DemoBackend(), p => p.HowTo);
        var line = Inside<SettingLine>(page.HowTo).First(l => l.Text == "Use a second account");
        var more = Assert.IsType<Unfold>(line.Named);
        var steps = Assert.IsType<StackPanel>(line.Below);
        Assert.False(steps.IsVisible);
        // A screen reader says that it is closed, and not that it is off.
        var peer = UIElementAutomationPeer.CreatePeerForElement(more);
        Assert.Null(peer.GetPattern(PatternInterface.Toggle));
        var its = Assert.IsAssignableFrom<IExpandCollapseProvider>(peer.GetPattern(PatternInterface.ExpandCollapse));
        Assert.Equal(ExpandCollapseState.Collapsed, its.ExpandCollapseState);
        its.Expand();
        await Idle(window);
        Assert.Equal((ExpandCollapseState.Expanded, true), (its.ExpandCollapseState, steps.IsVisible));
        Assert.Contains(Inside<CautionText>(steps), c => c.Text.EndsWith(SignIn.Caution(Provider.Claude)![1..]));
        // The words beside it do the same.
        line.Toggle();
        await Idle(window);
        Assert.False(steps.IsVisible);
        window.Close();
    });

    [Fact]
    public void HelpPage_button_beside_a_setting_explains_it_and_changes_nothing() => OnWindowThread(async () =>
    {
        var (window, page, model) = await SettingsOf(new DemoBackend(), p => p.Limits);
        var line = Inside<SettingLine>(page.Limits).First(l => l.Text == "Sho_w the pace");
        var info = Assert.Single(Inside<ToggleButton>(line), b => b.Name == "InfoButton" && b.IsVisible);
        Assert.Equal("What does “Show the pace” mean?", AutomationProperties.GetName(info));
        bool Says() => Inside<TextBlock>(line).Any(t => t.IsVisible && t.Text == line.Info);
        Assert.False(Says());
        var before = model.ShowPace;
        ((IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(info).GetPattern(PatternInterface.Toggle)).Toggle();
        await Idle(window);
        Assert.True(Says());
        Assert.Equal(before, model.ShowPace);
        // Most settings need none.
        Assert.DoesNotContain(Inside<ToggleButton>(Inside<SettingLine>(page.Limits).First(l => l.Text == "Show _limits as")), b => b.Name == "InfoButton" && b.IsVisible);
        Assert.Contains("Show the pace", page.Find("evenly").Select(f => f.Setting.Name));
        window.Close();
    });

    [Fact]
    public void HelpPage_warnings_stand_where_something_risky_is_done() => OnWindowThread(async () =>
    {
        var model = await GuideOf(new DemoBackend());
        foreach (var (window, words) in new (Window, string)[] { (new CommandDialog(model), "with your rights"), (new AnswersDialog(model), "with the rights the session has") })
        {
            (window.Left, window.Top, window.WindowStartupLocation, window.ShowInTaskbar) = (-20_000, 0, WindowStartupLocation.Manual, false);
            window.Show();
            await Idle(window);
            var risk = Assert.Single(Inside<CautionText>(window), c => c.IsVisible && c.Text.Contains(words));
            Assert.Contains(Inside<TextBlock>(risk), t => AutomationProperties.GetName(t) == "Caution");
            window.Close();
        }
    });

    [Fact]
    public void DemoScene_options_are_checked()
    {
        foreach (var scene in DemoScenes.All)
        {
            var read = Options.Parse([.. DemoScenes.Options(scene, Theme.Dark, 1.5)]);
            Assert.Equal((true, scene, "dark", 1.5), (read.Demo, read.Scene, read.Theme, read.TextScale));
        }
        Assert.Null(Options.Parse([.. DemoScenes.Options(DemoScenes.All[0], Theme.System, 0.8)]).Theme);
        Assert.Throws<GraftException>(() => Options.Parse(["--demo", "--scene", "nothing"]));
        // Never the real app by mistake.
        Assert.Throws<GraftException>(() => Options.Parse(["--scene", "first"]));
        Assert.Equal(DemoScenes.All.Count, DemoScenes.All.Select(s => s.Key).Distinct().Count());
    }

    [Fact]
    public void DemoScene_opens_from_Settings_and_says_so_beside_the_button() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var (window, page, model) = await SettingsOf(backend, p => p.HowTo);
        var part = page.HowToPart;
        part.SceneChoice.SelectedItem = DemoScenes.Of("used-up");
        Assert.Equal(DemoScenes.Of("used-up")!.Note, part.SceneNote.Text);
        part.DemoButton.RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(window, () => part.DemoText.Text.Length > 0);
        Assert.StartsWith("--demo --scene used-up", Assert.Single(backend.DemosOpened));
        Assert.Equal("The demo is open in a window of its own.", part.DemoText.Text);
        backend.DemoProblem = new GraftException("It is broken.");
        part.DemoButton.RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(window, () => part.DemoText.Text == "It is broken.");
        Assert.True(part.DemoButton.IsEnabled);
        model.CloseDemo();
        Assert.Equal(1, backend.DemosClosed);
        window.Close();
    });

    [Fact]
    public void DemoScene_is_marked_on_every_page_and_opens_no_other() => OnWindowThread(async () =>
    {
        var (_, window) = await OpenFrame(DemoScenes.Backend(DemoScenes.Of("everyday")!));
        Assert.Equal("OmniGraft demo", window.Title);
        foreach (var place in Enum.GetValues<Place>())
        {
            window.Go(place);
            await Settle(window);
            Assert.True(window.DemoPart.IsVisible);
        }
        Assert.Contains("made up", window.DemoPart.Words.Text);
        window.ShowHelp(null);
        await Settle(window);
        Assert.False(((SettingsPage)window.Page).HowToPart.DemoButton.IsEnabled);
        window.Close();
        // The one for the pictures and the real one have no strip.
        var (_, usual) = await OpenFrame();
        Assert.Equal(("OmniGraft", false), (usual.Title, usual.DemoPart.IsVisible));
        usual.Close();
    });

    [Fact]
    public async Task DemoScene_shows_what_its_name_says()
    {
        async Task<MainModel> Of(string key)
        {
            var model = await GuideOf(DemoScenes.Backend(DemoScenes.Of(key)!));
            model.Scene!.Then?.Invoke(model);
            return model;
        }
        Assert.False((await Of("everyday")).ShowsGuide);
        Assert.True((await Of("first")).ShowsGuide);
        Assert.All((await Of("no-apps")).Groups, g => Assert.False(g.Installed));
        var bare = DemoScenes.Backend(DemoScenes.Of("no-apps")!);
        Assert.Empty(bare.Agents(new DemoBackend().Accounts(), default));
        Assert.True((await Of("many")).AllRows.Count() > 12);
        Assert.Contains((await Of("used-up")).AllRows.SelectMany(r => r.RawLimits), l => l.Remaining == 0);
        Assert.NotEqual("", (await Of("claude-closed")).ClaudeUpdates.Text);
        var fault = await Of("fault");
        await fault.Faults.LookAsync();
        Assert.Contains(fault.Groups, g => g.Fault.Length > 0);
        Assert.NotEqual("", (await Of("list-lost")).LoadError);
        Assert.True((await Of("settings-lost")).HideNames);
        var update = await Of("update");
        await update.CheckForUpdateAsync(asked: true);
        Assert.Equal("Restart now", update.UpdateAction);
    }

    /// The real program, so only on a PC of GitHub.
    [Fact]
    public async Task DemoScene_runs_as_a_program_of_its_own_and_leaves_nothing_behind()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") is null) return;
        var root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "OmniGraft.exe")) { UseShellExecute = false };
        start.Environment["OMNIGRAFT_HOME"] = root;
        foreach (var option in DemoScenes.Options(DemoScenes.Of("first")!, Theme.Light, 1)) start.ArgumentList.Add(option);
        using var demo = Process.Start(start)!;
        try
        {
            for (var i = 0; demo.MainWindowHandle == 0; i++) { Assert.False(demo.HasExited || i > 300, "No window came."); await Task.Delay(100); demo.Refresh(); }
            Assert.Equal("OmniGraft demo", demo.MainWindowTitle);
            // Closing it ends it, and it doesn't go on by the clock.
            Assert.True(demo.CloseMainWindow());
            Assert.True(demo.WaitForExit(20_000));
            Assert.Empty(Directory.EnumerateFileSystemEntries(root));
        }
        finally { if (!demo.HasExited) demo.Kill(); Directory.Delete(root, true); }
    }
}
