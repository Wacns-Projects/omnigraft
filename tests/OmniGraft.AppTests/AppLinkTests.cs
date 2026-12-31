using Microsoft.Win32;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class AppLinkTests
{
    private const string Answer = "claude://login/google-auth?code=made-up", Plain = "claude://claude.ai/new";
    private static readonly Account Usual = Account.Default(Provider.Claude), Work = new() { Provider = Provider.Claude, Name = "work", DataDir = @"C:\made up\work", HomeDir = @"C:\made up\work" };
    private static readonly IReadOnlyList<AppLinks.Waiting> OneOpen = [new(Work, 7)];

    [Fact]
    public void A_link_stands_alone_in_the_command_line()
    {
        Assert.Equal(Answer, AppLinkStart.LinkIn([AppLinkStart.OptionOf(Provider.Claude), Answer]));
        foreach (var bad in new string[][] { [AppLinkStart.OptionOf(Provider.Claude)], [AppLinkStart.OptionOf(Provider.Claude), "claude://x", "--veloapp-uninstall"], ["--demo", AppLinkStart.OptionOf(Provider.Claude), Answer], [AppLinkStart.OptionOf(Provider.Claude), "omnigraft://x"], [AppLinkStart.OptionOf(Provider.Claude), "claude://a b"] })
        {
            Assert.True(AppLinkStart.IsAsked(bad));
            Assert.Null(AppLinkStart.LinkIn(bad));
        }
        Assert.False(AppLinkStart.IsAsked(["--link", "omnigraft://x"]));
    }

    [Fact]
    public void Only_an_answer_that_could_be_for_another_window_is_asked_about()
    {
        List<(Account, string?)> opened = [];
        var asked = 0;
        Account? next = Work;
        bool Pass(string link, Func<IReadOnlyList<AppLinks.Waiting>> look) => AppLinkStart.PassOn(Provider.Claude, link, look, _ => { asked++; return next; }, (a, l) => opened.Add((a, l)));

        Assert.True(Pass(Plain, () => throw new InvalidOperationException("Not needed.")));
        // Nobody else is open, or it can't be told.
        Assert.True(Pass(Answer, () => []));
        Assert.True(Pass(Answer, () => throw new GraftException("Windows doesn’t say.")));
        Assert.Equal(0, asked);
        Assert.Equal([(Usual, Plain), (Usual, Answer), (Usual, Answer)], opened);
        opened.Clear();
        Assert.True(Pass(Answer, () => OneOpen));
        next = Usual;
        Assert.True(Pass(Answer, () => OneOpen));
        Assert.Equal([(Work, Answer), (Usual, Answer)], opened);
        // Giving up passes nothing on.
        next = null;
        Assert.False(Pass(Answer, () => OneOpen));
        Assert.Equal((3, 2), (asked, opened.Count));
    }

    [Fact]
    public void A_window_that_was_opened_anew_gets_no_answer_it_didnt_ask_for()
    {
        var looks = 0;
        var gone = Assert.Throws<GraftException>(() => AppLinkStart.PassOn(Provider.Claude, Answer, () => ++looks == 1 ? OneOpen : [new(Work, 8)], _ => Work, (_, _) => Assert.Fail("It was passed on.")));
        Assert.Contains("closed meanwhile", gone.Message);
        Assert.DoesNotContain("made-up", gone.Message);
    }

    [Fact]
    public void Windows_is_only_offered_a_choice_and_all_of_it_goes_again()
    {
        var root = @"Software\OmniGraftTests\" + Guid.NewGuid().ToString("N");
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        string? Value(string key, string name = "") { using var its = Registry.CurrentUser.OpenSubKey($@"{root}\{key}"); return its?.GetValue(name) as string; }
        try
        {
            var (mine, other) = (Path.Combine(folder, "OmniGraft.exe"), Path.Combine(folder, "Other.exe"));
            File.WriteAllText(other, "");
            // What Claude and others have written.
            using (var claude = Registry.CurrentUser.CreateSubKey(root + @"\Classes\claude\shell\open\command")) claude.SetValue("", "Claude’s own");
            using (var list = Registry.CurrentUser.CreateSubKey(root + @"\RegisteredApplications")) list.SetValue("Another", "stays");
            Assert.False(AppLinkType.Claude.IsOffered(mine, root));

            AppLinkType.Claude.Offer(mine, root);
            Assert.True(AppLinkType.Claude.IsOffered(mine, root));
            Assert.Equal($"\"{mine}\" --claude-link \"%1\"", Value($@"Classes\{AppLinkType.Claude.Id}\shell\open\command"));
            Assert.Equal(AppLinkType.Claude.Id, Value(@"OmniGraft\Capabilities\URLAssociations", "claude"));
            Assert.Equal(root + @"\OmniGraft\Capabilities", Value("RegisteredApplications", "OmniGraft"));
            Assert.Equal("Claude’s own", Value(@"Classes\claude\shell\open\command"));

            // A copy elsewhere neither takes it over nor removes it.
            File.WriteAllText(mine, "");
            Assert.Throws<GraftException>(() => AppLinkType.Claude.Offer(other, root));
            AppLinkType.Claude.Remove(other, root);
            Assert.True(AppLinkType.Claude.IsOffered(mine, root));

            // Windows' own notes about what it has shown: only the one about OmniGraft goes.
            const string Notes = @"Microsoft\Windows\CurrentVersion\ApplicationAssociationToasts";
            AppLinkType.Claude.BeNew(root);
            using (var notes = Registry.CurrentUser.CreateSubKey($@"{root}\{Notes}")) { notes.SetValue("Another_claude", 0); notes.SetValue(AppLinkType.Claude.Id + "_claude", 0); }
            AppLinkType.Claude.BeNew(root);
            using (var notes = Registry.CurrentUser.OpenSubKey($@"{root}\{Notes}")) Assert.Equal(["Another_claude"], notes!.GetValueNames());
            Registry.CurrentUser.DeleteSubKeyTree(root + @"\Microsoft");

            AppLinkType.Claude.Remove(mine, root);
            using (var all = Registry.CurrentUser.OpenSubKey(root)) Assert.Equal(["Classes", "RegisteredApplications"], all!.GetSubKeyNames().Order());
            using (var types = Registry.CurrentUser.OpenSubKey(root + @"\Classes")) Assert.Equal(["claude"], types!.GetSubKeyNames());
            using (var list = Registry.CurrentUser.OpenSubKey(root + @"\RegisteredApplications")) Assert.Equal(["Another"], list!.GetValueNames());
            // Of a copy that is gone it may.
            AppLinkType.Claude.Offer(mine, root);
            File.Delete(mine);
            AppLinkType.Claude.Offer(other, root);
            Assert.True(AppLinkType.Claude.IsOffered(other, root));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false);
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void The_links_of_the_apps_are_offered_and_taken_back_apart()
    {
        var root = @"Software\OmniGraftTests\" + Guid.NewGuid().ToString("N");
        const string Mine = @"C:\made up\OmniGraft.exe";
        string[] Offered() { using var its = Registry.CurrentUser.OpenSubKey(root + @"\OmniGraft\Capabilities\URLAssociations"); return [.. (its?.GetValueNames() ?? []).Order()]; }
        try
        {
            AppLinkType.Claude.Offer(Mine, root);
            AppLinkType.Antigravity.Offer(Mine, root);
            AppLinkType.ChatGpt.Offer(Mine, root);
            Assert.Equal(["antigravity", "claude", "codex"], Offered());
            using (var command = Registry.CurrentUser.OpenSubKey(root + @"\Classes\OmniGraft.ChatGPTLink\shell\open\command")) Assert.Equal($"\"{Mine}\" --codex-link \"%1\"", command!.GetValue(""));
            AppLinkType.ChatGpt.Remove(Mine, root);
            Assert.Equal(["antigravity", "claude"], Offered());
            using (var command = Registry.CurrentUser.OpenSubKey(root + @"\Classes\OmniGraft.AntigravityLink\shell\open\command")) Assert.Equal($"\"{Mine}\" --antigravity-link \"%1\"", command!.GetValue(""));
            AppLinkType.Claude.Remove(Mine, root);
            Assert.Equal((false, true), (AppLinkType.Claude.IsOffered(Mine, root), AppLinkType.Antigravity.IsOffered(Mine, root)));
            Assert.Equal(["antigravity"], Offered());
            using (var list = Registry.CurrentUser.OpenSubKey(root + @"\RegisteredApplications")) Assert.Equal(["OmniGraft"], list!.GetValueNames());
            AppLinkType.Antigravity.Remove(Mine, root);
            using (var list = Registry.CurrentUser.OpenSubKey(root + @"\RegisteredApplications")) Assert.Empty(list!.GetValueNames());
            using var own = Registry.CurrentUser.OpenSubKey(root + @"\OmniGraft");
            Assert.Null(own);
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false); }
    }

    [Theory]
    [InlineData(Provider.Antigravity, "antigravity://open?prompt=made%20up", "antigravity://oauth-success")]
    [InlineData(Provider.ChatGpt, "codex://threads/new?prompt=made%20up", "codex://settings/connections")]
    public void Every_link_of_the_others_is_asked_about_while_another_account_is_open(Provider app, string prompt, string done)
    {
        var option = AppLinkStart.OptionOf(app);
        Assert.Equal(prompt, AppLinkStart.LinkIn([option, prompt]));
        // The option and the link belong together.
        Assert.Null(AppLinkStart.LinkIn([option, Answer]));
        Assert.Null(AppLinkStart.LinkIn([AppLinkStart.OptionOf(Provider.Claude), prompt]));
        Assert.True(AppLinkStart.IsAsked([option]));
        var (usual, other) = (Account.Default(app), Work with { Provider = app });
        List<(Account, string?)> opened = [];
        foreach (var link in new[] { prompt, done })
        {
            Assert.True(AppLinkStart.PassOn(app, link, () => [new(other, 7)], _ => other, (a, l) => opened.Add((a, l))));
            Assert.True(AppLinkStart.PassOn(app, link, () => [], _ => throw new InvalidOperationException("Not needed."), (a, l) => opened.Add((a, l))));
        }
        Assert.Equal([(other, prompt), (usual, prompt), (other, done), (usual, done)], opened);
        var looks = 0;
        Assert.Contains($"{Providers.Label(app)} was closed", Assert.Throws<GraftException>(() => AppLinkStart.PassOn(app, prompt, () => ++looks == 1 ? [new(other, 7)] : [], _ => other, (_, _) => Assert.Fail("It was passed on."))).Message);
    }

    [Fact]
    public void The_question_to_Windows_goes_nowhere()
    {
        Assert.Equal(AppLinkKind.Ordinary, AppLinks.KindOf(AppLinkType.Claude.Question));
        foreach (var its in new[] { AppLinkType.Claude.Question, "CLAUDE://omnigraft/chosen/" }) { Assert.True(AppLinkType.Claude.IsQuestion(its)); Assert.Equal(0, AppLinkStart.Run([AppLinkStart.OptionOf(Provider.Claude), its])); }
        foreach (var other in new[] { Plain, Answer, AppLinkType.Claude.Question + "?code=made-up" }) Assert.False(AppLinkType.Claude.IsQuestion(other));
    }

    /// This test's PC has no OmniGraft chosen. It is only read.
    [Fact]
    public void What_Windows_uses_now_can_be_asked() => Assert.All(AppLinkType.All, t => Assert.NotEqual(true, t.IsChosen()));
}

public sealed partial class TokensWindowTests
{
    [Fact]
    public void The_switch_for_claude_links_says_which_step_is_left() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var (window, page, model) = await SettingsOf(backend, p => p.AccountsAndFiles);
        Assert.Equal((false, false, false), (page.LinkSwitch.IsChecked, page.LinkPart.LinkState.IsVisible, page.LinkPart.DefaultAppsButton.IsVisible));
        page.LinkSwitch.IsChecked = true;
        await Idle(window);
        Assert.True(backend.TakesLinks(Provider.Claude) && page.LinkPart.DefaultAppsButton.IsVisible);
        Assert.StartsWith("One step is left", page.LinkPart.LinkState.Text);
        // Windows asks at once, and again with the button.
        async Task Until(params string[] shown) { for (var i = 0; backend.Shown.Count < shown.Length; i++) { Assert.True(i < 500); await Task.Delay(10); } Assert.Equal(shown, backend.Shown); }
        await Until("question");
        Press(page.LinkPart.AskWindowsButton);
        await Until("question", "question");
        Press(page.LinkPart.DefaultAppsButton);
        await Until("question", "question", "default apps");
        // Chosen there meanwhile.
        backend.LinksChosen.Add(Provider.Claude);
        model.LookAtLinks();
        Assert.StartsWith("On.", page.LinkPart.LinkState.Text);
        await Idle(window);
        Assert.False(page.LinkPart.AskWindowsButton.IsVisible);
        page.LinkSwitch.IsChecked = false;
        await Idle(window);
        Assert.False(backend.TakesLinks(Provider.Claude));
        Assert.Contains("Choose Claude then", page.LinkPart.LinkState.Text);
        Assert.True(page.LinkPart.DefaultAppsButton.IsVisible);
        // What didn't work is said, and the switch stays true to Windows.
        backend.ShowProblem = new GraftException("Not now.");
        page.LinkSwitch.IsChecked = true;
        await Idle(window);
        Assert.Contains("Not now.", page.LinkPart.LinkAnswer.Text);
        Assert.False(page.LinkSwitch.IsChecked);
        (backend.ShowProblem, backend.CanTakeLinks) = (null, false);
        model.LookAtLinks();
        Assert.False(page.LinkSwitch.IsEnabled);
        window.Close();
    });

    [Fact]
    public void Links_of_Claude_are_offered_once_there_is_a_second_Claude() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var model = new MainModel(backend);
        await model.LoadAsync();
        // Claude Graft does it already.
        Assert.Equal("", model.ClaudeLinks.Card);
        backend.MayOffer.Add(Provider.Claude);
        var window = Placed(new MainWindow(model));
        window.Show();
        var accounts = (AccountsPage)window.Go(Place.Accounts);
        var box = accounts.LinkBox;
        accounts.LookAtLinks();
        await Idle(window);
        Assert.True(box.SetUpButton.IsVisible && box.NoButton.IsVisible && !box.AgainButton.IsVisible && !box.CloseButton.IsVisible);
        Press(box.SetUpButton);
        await Idle(window);
        for (var i = 0; backend.Shown.Count == 0; i++) { Assert.True(i < 500); await Task.Delay(10); }
        Assert.Equal(["question"], backend.Shown);
        Assert.True(backend.TakesLinks(Provider.Claude) && box.AgainButton.IsVisible && box.AppsButton.IsVisible && !box.SetUpButton.IsVisible);
        Assert.StartsWith("One step is left", box.CardText.Text);
        // Chosen in the window of Windows.
        backend.LinksChosen.Add(Provider.Claude);
        accounts.LookAtLinks();
        await Idle(window);
        Assert.StartsWith("Done.", box.CardText.Text);
        Assert.True(box.CloseButton.IsVisible && !box.NoButton.IsVisible && !box.AgainButton.IsVisible);
        Press(box.CloseButton);
        await Idle(window);
        Assert.False(box.CardText.IsVisible);
        Assert.True(backend.TakesLinks(Provider.Claude));
        // Chosen otherwise later, it doesn't ask again.
        backend.LinksChosen.Remove(Provider.Claude);
        accounts.LookAtLinks();
        Assert.Equal("", model.ClaudeLinks.Card);
        window.Close();
    });

    [Fact]
    public void Links_of_the_apps_are_offered_one_after_another_and_have_a_switch_each() => OnWindowThread(async () =>
    {
        // Nobody without a second Antigravity is asked.
        var alone = new MainModel(new FakeBackend { MayOffer = { Provider.Claude, Provider.Antigravity } });
        await alone.LoadAsync();
        alone.ClaudeLinks.Refuse();
        Assert.Equal("", alone.AntigravityLinks.Card);
        var backend = new FakeBackend { Antigravity = true, HasChatGpt = true, MayOffer = { Provider.Claude, Provider.ChatGpt, Provider.Antigravity } };
        backend.ChatGpts["codex"] = "a|YOU";
        var (window, page, model) = await SettingsOf(backend, p => p.AccountsAndFiles);
        // One at a time.
        Assert.Equal([true, false, false], model.AllLinks.Select(l => l.Card.Length > 0));
        model.ClaudeLinks.Refuse();
        Assert.Contains("your usual ChatGPT", model.ChatGptLinks.Card);
        Assert.Equal("", model.AntigravityLinks.Card);
        page.ChatGptLinkSwitch.IsChecked = true;
        await Idle(window);
        Assert.Equal([Provider.ChatGpt], backend.LinksTaken);
        Assert.Contains("go to ChatGPT as before", page.ChatGptLinkPart.LinkState.Text);
        page.ChatGptLinkSwitch.IsChecked = false;
        await Idle(window);
        Assert.True(backend.LoadSettings().ChatGptLinksAnswered);
        Assert.Contains("your usual Antigravity", model.AntigravityLinks.Card);
        for (var i = 0; backend.Shown.Count == 0; i++) { Assert.True(i < 500); await Task.Delay(10); }
        Assert.Equal(["question about ChatGpt"], backend.Shown);
        backend.Shown.Clear();
        page.AntigravityLinkSwitch.IsChecked = true;
        await Idle(window);
        Assert.Equal([Provider.Antigravity], backend.LinksTaken);
        Assert.Contains("go to Antigravity as before", page.AntigravityLinkPart.LinkState.Text);
        Assert.False(page.LinkSwitch.IsChecked);
        for (var i = 0; backend.Shown.Count == 0; i++) { Assert.True(i < 500); await Task.Delay(10); }
        Assert.Equal(["question about Antigravity"], backend.Shown);
        backend.LinksChosen.Add(Provider.Antigravity);
        model.LookAgainAtLinks();
        Assert.StartsWith("On.", page.AntigravityLinkPart.LinkState.Text);
        page.AntigravityLinkSwitch.IsChecked = false;
        await Idle(window);
        Assert.Contains("Choose Antigravity then", page.AntigravityLinkPart.LinkState.Text);
        Assert.Equal((true, ""), (backend.LoadSettings().AntigravityLinksAnswered, model.AntigravityLinks.Card));
        window.Close();
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_links_of_Claude_are_not_called_done_once_they_go_elsewhere(bool bySwitch) => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { MayOffer = { Provider.Claude } };
        var model = new MainModel(backend);
        await model.LoadAsync();
        model.ClaudeLinks.Accept();
        backend.LinksChosen.Add(Provider.Claude);
        model.LookAgainAtLinks();
        Assert.True(model.ClaudeLinks.IsDone);
        // In Settings here, or in those of Windows.
        if (bySwitch) model.ClaudeLinks.IsTaken = false; else backend.LinksChosen.Remove(Provider.Claude);
        model.LookAgainAtLinks();
        Assert.Equal((false, ""), (model.ClaudeLinks.IsDone, model.ClaudeLinks.Card));
        // Changed back, it isn't news any more.
        if (bySwitch) model.ClaudeLinks.IsTaken = true; else backend.LinksChosen.Add(Provider.Claude);
        model.LookAgainAtLinks();
        Assert.Equal((false, ""), (model.ClaudeLinks.IsDone, model.ClaudeLinks.Card));
    });

    [Fact]
    public void No_to_the_links_of_Claude_leaves_nothing_behind() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { MayOffer = { Provider.Claude }, ShowProblem = new GraftException("Not now.") };
        var model = new MainModel(backend);
        await model.LoadAsync();
        model.ClaudeLinks.Accept();
        Assert.Contains("Not now.", model.ClaudeLinks.Answer);
        Assert.True(model.ClaudeLinks.Offers && model.ClaudeLinks.Card.Length > 0);
        backend.ShowProblem = null;
        model.ClaudeLinks.Accept();
        Assert.True(backend.TakesLinks(Provider.Claude) && !model.ClaudeLinks.Offers);
        model.ClaudeLinks.Refuse();
        Assert.Equal((false, ""), (backend.TakesLinks(Provider.Claude), model.ClaudeLinks.Card));
        Assert.True(backend.LoadSettings().LinksAnswered);
        var next = new MainModel(backend);
        await next.LoadAsync();
        Assert.Equal("", next.ClaudeLinks.Card);
    });
}
