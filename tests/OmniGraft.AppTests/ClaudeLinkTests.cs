using Microsoft.Win32;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class ClaudeLinkTests
{
    private const string Answer = "claude://login/google-auth?code=made-up", Plain = "claude://claude.ai/new";
    private static readonly Account Usual = Account.Default(Provider.Claude), Work = new() { Provider = Provider.Claude, Name = "work", DataDir = @"C:\made up\work", HomeDir = @"C:\made up\work" };
    private static readonly IReadOnlyList<ClaudeLinks.Waiting> OneOpen = [new(Work, 7)];

    [Fact]
    public void A_link_stands_alone_in_the_command_line()
    {
        Assert.Equal(Answer, ClaudeLinkStart.LinkIn([ClaudeLinkStart.Option, Answer]));
        foreach (var bad in new string[][] { [ClaudeLinkStart.Option], [ClaudeLinkStart.Option, "claude://x", "--veloapp-uninstall"], ["--demo", ClaudeLinkStart.Option, Answer], [ClaudeLinkStart.Option, "omnigraft://x"], [ClaudeLinkStart.Option, "claude://a b"] })
        {
            Assert.True(ClaudeLinkStart.IsAsked(bad));
            Assert.Null(ClaudeLinkStart.LinkIn(bad));
        }
        Assert.False(ClaudeLinkStart.IsAsked(["--link", "omnigraft://x"]));
    }

    [Fact]
    public void Only_an_answer_that_could_be_for_another_window_is_asked_about()
    {
        List<(Account, string?)> opened = [];
        var asked = 0;
        Account? next = Work;
        bool Pass(string link, Func<IReadOnlyList<ClaudeLinks.Waiting>> look) => ClaudeLinkStart.PassOn(link, look, _ => { asked++; return next; }, (a, l) => opened.Add((a, l)));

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
        var gone = Assert.Throws<GraftException>(() => ClaudeLinkStart.PassOn(Answer, () => ++looks == 1 ? OneOpen : [new(Work, 8)], _ => Work, (_, _) => Assert.Fail("It was passed on.")));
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
            Assert.False(ClaudeLinkType.IsOffered(mine, root));

            ClaudeLinkType.Offer(mine, root);
            Assert.True(ClaudeLinkType.IsOffered(mine, root));
            Assert.Equal($"\"{mine}\" --claude-link \"%1\"", Value($@"Classes\{ClaudeLinkType.Id}\shell\open\command"));
            Assert.Equal(ClaudeLinkType.Id, Value(@"OmniGraft\Capabilities\URLAssociations", "claude"));
            Assert.Equal(root + @"\OmniGraft\Capabilities", Value("RegisteredApplications", "OmniGraft"));
            Assert.Equal("Claude’s own", Value(@"Classes\claude\shell\open\command"));

            // A copy elsewhere neither takes it over nor removes it.
            File.WriteAllText(mine, "");
            Assert.Throws<GraftException>(() => ClaudeLinkType.Offer(other, root));
            ClaudeLinkType.Remove(other, root);
            Assert.True(ClaudeLinkType.IsOffered(mine, root));

            // Windows' own notes about what it has shown: only the one about OmniGraft goes.
            const string Notes = @"Microsoft\Windows\CurrentVersion\ApplicationAssociationToasts";
            ClaudeLinkType.BeNew(root);
            using (var notes = Registry.CurrentUser.CreateSubKey($@"{root}\{Notes}")) { notes.SetValue("Another_claude", 0); notes.SetValue(ClaudeLinkType.Id + "_claude", 0); }
            ClaudeLinkType.BeNew(root);
            using (var notes = Registry.CurrentUser.OpenSubKey($@"{root}\{Notes}")) Assert.Equal(["Another_claude"], notes!.GetValueNames());
            Registry.CurrentUser.DeleteSubKeyTree(root + @"\Microsoft");

            ClaudeLinkType.Remove(mine, root);
            using (var all = Registry.CurrentUser.OpenSubKey(root)) Assert.Equal(["Classes", "RegisteredApplications"], all!.GetSubKeyNames().Order());
            using (var types = Registry.CurrentUser.OpenSubKey(root + @"\Classes")) Assert.Equal(["claude"], types!.GetSubKeyNames());
            using (var list = Registry.CurrentUser.OpenSubKey(root + @"\RegisteredApplications")) Assert.Equal(["Another"], list!.GetValueNames());
            // Of a copy that is gone it may.
            ClaudeLinkType.Offer(mine, root);
            File.Delete(mine);
            ClaudeLinkType.Offer(other, root);
            Assert.True(ClaudeLinkType.IsOffered(other, root));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false);
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void The_question_to_Windows_goes_nowhere()
    {
        Assert.Equal(ClaudeLinkKind.Ordinary, ClaudeLinks.KindOf(ClaudeLinkType.Question));
        foreach (var its in new[] { ClaudeLinkType.Question, "CLAUDE://omnigraft/chosen/" }) { Assert.True(ClaudeLinkType.IsQuestion(its)); Assert.Equal(0, ClaudeLinkStart.Run([ClaudeLinkStart.Option, its])); }
        foreach (var other in new[] { Plain, Answer, ClaudeLinkType.Question + "?code=made-up" }) Assert.False(ClaudeLinkType.IsQuestion(other));
    }

    /// This test's PC has no OmniGraft chosen. It is only read.
    [Fact]
    public void What_Windows_uses_now_can_be_asked() => Assert.NotEqual(true, ClaudeLinkType.IsChosen());
}

public sealed partial class TokensWindowTests
{
    [Fact]
    public void The_switch_for_claude_links_says_which_step_is_left() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var (window, page, model) = await SettingsOf(backend, p => p.AccountsAndFiles);
        Assert.Equal((false, false, false), (page.LinkSwitch.IsChecked, page.LinkState.IsVisible, page.DefaultAppsButton.IsVisible));
        page.LinkSwitch.IsChecked = true;
        await Idle(window);
        Assert.True(backend.TakesClaudeLinks && page.DefaultAppsButton.IsVisible);
        Assert.StartsWith("One step is left", page.LinkState.Text);
        // Windows asks at once, and again with the button.
        async Task Until(params string[] shown) { for (var i = 0; backend.Shown.Count < shown.Length; i++) { Assert.True(i < 500); await Task.Delay(10); } Assert.Equal(shown, backend.Shown); }
        await Until("question");
        Press(page.AskWindowsButton);
        await Until("question", "question");
        Press(page.DefaultAppsButton);
        await Until("question", "question", "default apps");
        // Chosen there meanwhile.
        backend.HasClaudeLinks = true;
        model.LookAtClaudeLinks();
        Assert.StartsWith("On.", page.LinkState.Text);
        await Idle(window);
        Assert.False(page.AskWindowsButton.IsVisible);
        page.LinkSwitch.IsChecked = false;
        await Idle(window);
        Assert.False(backend.TakesClaudeLinks);
        Assert.Contains("Choose Claude then", page.LinkState.Text);
        Assert.True(page.DefaultAppsButton.IsVisible);
        // What didn't work is said, and the switch stays true to Windows.
        backend.ShowProblem = new GraftException("Not now.");
        page.LinkSwitch.IsChecked = true;
        await Idle(window);
        Assert.Contains("Not now.", page.LinkAnswer.Text);
        Assert.False(page.LinkSwitch.IsChecked);
        (backend.ShowProblem, backend.CanTakeClaudeLinks) = (null, false);
        model.LookAtClaudeLinks();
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
        Assert.Equal("", model.LinkCard);
        backend.MayOfferClaudeLinks = true;
        var window = Placed(new MainWindow(model));
        window.Show();
        var box = ((AccountsPage)window.Go(Place.Accounts)).LinkBox;
        box.Look();
        await Idle(window);
        Assert.True(box.SetUpButton.IsVisible && box.NoButton.IsVisible && !box.AgainButton.IsVisible && !box.CloseButton.IsVisible);
        Press(box.SetUpButton);
        await Idle(window);
        for (var i = 0; backend.Shown.Count == 0; i++) { Assert.True(i < 500); await Task.Delay(10); }
        Assert.Equal(["question"], backend.Shown);
        Assert.True(backend.TakesClaudeLinks && box.AgainButton.IsVisible && box.AppsButton.IsVisible && !box.SetUpButton.IsVisible);
        Assert.StartsWith("One step is left", box.CardText.Text);
        // Chosen in the window of Windows.
        backend.HasClaudeLinks = true;
        box.Look();
        await Idle(window);
        Assert.StartsWith("Done.", box.CardText.Text);
        Assert.True(box.CloseButton.IsVisible && !box.NoButton.IsVisible && !box.AgainButton.IsVisible);
        Press(box.CloseButton);
        await Idle(window);
        Assert.False(box.CardText.IsVisible);
        Assert.True(backend.TakesClaudeLinks);
        // Chosen otherwise later, it doesn't ask again.
        backend.HasClaudeLinks = false;
        box.Look();
        Assert.Equal("", model.LinkCard);
        window.Close();
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_links_of_Claude_are_not_called_done_once_they_go_elsewhere(bool bySwitch) => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { MayOfferClaudeLinks = true };
        var model = new MainModel(backend);
        await model.LoadAsync();
        model.AcceptLinks();
        backend.HasClaudeLinks = true;
        model.LookAgainAtClaudeLinks();
        Assert.True(model.LinksAreDone);
        // In Settings here, or in those of Windows.
        if (bySwitch) model.TakesClaudeLinks = false; else backend.HasClaudeLinks = false;
        model.LookAgainAtClaudeLinks();
        Assert.Equal((false, ""), (model.LinksAreDone, model.LinkCard));
        // Changed back, it isn't news any more.
        if (bySwitch) model.TakesClaudeLinks = true; else backend.HasClaudeLinks = true;
        model.LookAgainAtClaudeLinks();
        Assert.Equal((false, ""), (model.LinksAreDone, model.LinkCard));
    });

    [Fact]
    public void No_to_the_links_of_Claude_leaves_nothing_behind() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { MayOfferClaudeLinks = true, ShowProblem = new GraftException("Not now.") };
        var model = new MainModel(backend);
        await model.LoadAsync();
        model.AcceptLinks();
        Assert.Contains("Not now.", model.ClaudeLinkAnswer);
        Assert.True(model.OffersLinks && model.LinkCard.Length > 0);
        backend.ShowProblem = null;
        model.AcceptLinks();
        Assert.True(backend.TakesClaudeLinks && !model.OffersLinks);
        model.RefuseLinks();
        Assert.Equal((false, ""), (backend.TakesClaudeLinks, model.LinkCard));
        Assert.True(backend.LoadSettings().LinksAnswered);
        var next = new MainModel(backend);
        await next.LoadAsync();
        Assert.Equal("", next.LinkCard);
    });
}
