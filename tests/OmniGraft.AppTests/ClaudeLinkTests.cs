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
        Press(page.DefaultAppsButton);
        for (var i = 0; backend.Shown.Count == 0; i++) { Assert.True(i < 500); await Task.Delay(10); }
        Assert.Equal(["default apps"], backend.Shown);
        // Chosen there meanwhile.
        backend.HasClaudeLinks = true;
        model.LookAtClaudeLinks();
        Assert.StartsWith("On.", page.LinkState.Text);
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
}
