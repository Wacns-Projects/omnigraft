using System.Windows.Automation;
using System.Windows.Controls;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

/// Whose the sign-ins of Claude are, and the question which of them a link is for.
public sealed partial class HiddenNamesTests
{
    [Fact]
    public async Task Hidden_emails_and_names_are_in_none_of_it()
    {
        var backend = new FakeBackend { EveryoneSignedIn = true };
        backend.Sources["work"] = LimitSource.App;
        backend.Both["work"] = new(SavedLogin.Works, SavedLogin.Works) { AppWho = "me", AppOrganisation = "mine", Owner = new("boss@work.example", "Studio") { Who = "boss" } };
        backend.Both["default"] = new(SavedLogin.None, SavedLogin.Works) { Owner = new("me@example.com", "Of someone@example.com") { Who = "me", OrganisationMark = "mine" } };
        var model = new MainModel(backend);
        await model.LoadAsync();
        await model.RefreshAsync();
        var work = model.Rows.Single(r => r.RealName == "work" && r.Provider == Provider.Claude);
        HiddenNames.Follow(model);
        string All() => string.Join("\n", work.SignInStates, work.FirstTitle, work.SecondTitle, work.SecondNote);
        Assert.Contains("me@example.com", All());
        Assert.Contains("boss@work.example", All());
        model.Hiding = OmniGraft.App.Hiding.Emails;
        Assert.DoesNotContain("@", All());
        Assert.Contains("Studio", All());
        model.HideNames = true;
        Assert.DoesNotContain("@", All());
        Assert.DoesNotContain("Studio", All());
    }

    [Fact]
    public void The_question_about_a_claude_link_has_no_answer_until_somebody_gives_one() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        HiddenNames.Follow(model);
        Account[] open = [new() { Provider = Provider.Claude, Name = "work", DataDir = @"C:\made up\work" }];
        var dialog = new AppLinkDialog(model, Provider.Claude, open) { Left = -20_000, Top = 0, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, ShowActivated = false };
        dialog.Show();
        await Settle(dialog);
        var choices = Inside<RadioButton>(dialog.Choices).ToList();
        Assert.Equal(["work", "Default"], choices.Select(AutomationProperties.GetName));
        Assert.True(choices.All(c => c.IsChecked == false) && !dialog.PassButton.IsEnabled && dialog.Chosen is null);
        choices[0].IsChecked = true;
        Assert.True(dialog.PassButton.IsEnabled && dialog.Chosen == open[0]);
        dialog.Close();

        model.HideNames = true;
        dialog = new(model, Provider.Claude, open) { Left = -20_000, Top = 0, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, ShowActivated = false };
        dialog.Show();
        await Settle(dialog);
        Assert.True(dialog.HiddenPart.IsVisible && !dialog.Choices.IsVisible && !dialog.PassButton.IsEnabled);
        Press(dialog.ShowButton);
        await Settle(dialog);
        Assert.Equal(2, Inside<RadioButton>(dialog.Choices).Count());
        dialog.Close();
    });
}
