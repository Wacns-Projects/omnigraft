using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// Somebody with the Kimi app open must not read that Kimi isn't installed.
public sealed partial class TokensWindowTests
{
    [Theory, InlineData(true), InlineData(false)]
    public async Task What_is_missing_of_Kimi_and_Grok_is_named_as_their_command(bool hasApp)
    {
        var backend = new FakeBackend { KimiApp = hasApp, NewerOnes = { (Provider.Kimi, "moon"), (Provider.Grok, "side") } };
        var model = await GuideOf(backend);
        AppGroup Of(Provider app) => model.Groups.Single(g => g.Provider == app);
        Assert.Equal(["Claude", "ChatGPT (not installed)", "Antigravity (not installed)", "Kimi Code (command not found)", "Grok Build (command not found)"], model.Groups.Select(g => g.LabelAndState));
        Assert.Equal(hasApp, Of(Provider.Kimi).Missing.StartsWith("The Kimi app for Windows was found, but OmniGraft can’t open it as an account yet. Accounts here are of Kimi Code in a terminal, which has its own sign-in."));
        Assert.Contains("Its command kimi wasn’t found on this PC.", Of(Provider.Kimi).Missing);
        Assert.StartsWith("Accounts here are of Grok Build in a terminal.", Of(Provider.Grok).Missing);
        using var menu = new System.Windows.Forms.ContextMenuStrip();
        Tray.Fill(menu.Items, model, () => { }, () => { });
        var items = menu.Items.Cast<System.Windows.Forms.ToolStripItem>().Select(i => i.Text!.Trim()).ToList();
        Assert.Contains("Kimi Code (command not found)", items);
        Assert.DoesNotContain(items, i => i.Contains("not installed"));

        backend.KimiGrok = true;
        await model.LoadAsync();
        Assert.Equal(("Kimi", "", "Grok", ""), (Of(Provider.Kimi).LabelAndState, Of(Provider.Kimi).Missing, Of(Provider.Grok).LabelAndState, Of(Provider.Grok).Missing));
    }

    [Fact]
    public void Adding_an_account_leads_to_what_installs_the_command() => OnWindowThread(async () =>
    {
        var model = await GuideOf(new FakeBackend { KimiApp = true });
        var dialog = NameDialog.AddTo(Provider.Kimi, model);
        (dialog.Left, dialog.WindowStartupLocation) = (-20_000, WindowStartupLocation.Manual);
        dialog.Show();
        try
        {
            var (how, hint, choice) = ((Button)dialog.FindName("HowToInstall"), (TextBlock)dialog.FindName("Hint"), (ComboBox)dialog.FindName("AppChoice"));
            Assert.Equal("Kimi Code (command not found)", ((ComboBoxItem)choice.SelectedItem).Content);
            Assert.StartsWith("The Kimi app for Windows was found", hint.Text);
            Assert.EndsWith("You can add the account now and sign in once the command is installed.", hint.Text);
            Assert.Equal((Visibility.Visible, "Show how to install Kimi Code"), (how.Visibility, AutomationProperties.GetName(how)));
            // It comes first there, with why the app isn't enough.
            _ = dialog.Dispatcher.BeginInvoke(() => how.RaiseEvent(new(ButtonBase.ClickEvent)));
            await Comes(() => dialog.OwnedWindows.Count == 1);
            var commands = Assert.IsType<CommandsDialog>(dialog.OwnedWindows[0]);
            var part = ((ItemsControl)commands.FindName("List")).Items.Cast<CommandPart>().First();
            await Comes(() => part.IsMissing);
            Assert.Equal("Kimi Code (kimi)", part.Title);
            Assert.Equal("The command wasn’t found. The Kimi app for Windows is another program, which OmniGraft can’t open as an account yet.", part.State);
            commands.Close();
            Assert.True(dialog.IsVisible);
            // An app that Windows has is got as usual.
            choice.SelectedItem = choice.Items.Cast<ComboBoxItem>().Single(i => (string)i.Content == "Antigravity (not installed)");
            Assert.Equal(Visibility.Collapsed, how.Visibility);
            // On a small screen with large text, what is above the buttons scrolls.
            choice.SelectedIndex = 3;
            dialog.MaxHeight = 200;
            await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal(200, dialog.ActualHeight, 1.0);
            var accept = (Button)dialog.FindName("Accept");
            Assert.InRange(accept.TranslatePoint(new(0, accept.ActualHeight), dialog).Y, 1, 200 - 24.0);
        }
        finally { dialog.Close(); }
    });
}
