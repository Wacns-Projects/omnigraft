using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// The window for a messaging service.
public sealed partial class TokensWindowTests
{
    [Fact]
    public void Service_dialog_tests_and_saves_what_is_typed_and_never_shows_it_again() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var model = new MainModel(backend);
        await model.LoadAsync();
        MessageServiceDialog Open()
        {
            var made = new MessageServiceDialog(null, model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
            made.Show();
            return made;
        }
        var dialog = Open();
        T Its<T>(string name) => (T)dialog.FindName(name);
        void Press(string name) => Its<Button>(name).RaiseEvent(new(ButtonBase.ClickEvent));
        await Settle(dialog);
        Assert.Equal((false, MessageService.Ntfy, "https://ntfy.sh"), (Its<CheckBox>("Switch").IsChecked, Its<ComboBox>("ServiceBox").SelectedValue, Its<TextBox>("ServerBox").Text));
        Assert.Equal((true, false, false), (Its<SettingLine>("ServerLine").IsVisible, Its<SettingLine>("ChatLine").IsVisible, Its<Button>("RemoveButton").IsVisible));
        Assert.StartsWith("It goes to ntfy.sh", Its<TextBlock>("Destination").Text);
        // Without a topic there is nothing to test, and it says where that is missing.
        Press("TestButton");
        Assert.Equal((true, 0), (Its<TextBlock>("SecretProblem").IsVisible, backend.SentToService.Count));
        Its<PasswordBox>("SecretBox").Password = "made-up-topic";
        Assert.False(Its<TextBlock>("SecretProblem").IsVisible);
        Press("TestButton");
        await Until(dialog, () => Its<TextBlock>("State").Text.StartsWith("Sent to ntfy.sh"));
        Assert.Equal("made-up-topic", Assert.Single(backend.SentToService).Target.Secret);
        // A test saves nothing.
        Assert.Equal((false, ""), (model.Settings.SendsMessages, model.Settings.MessageSecret));
        Its<CheckBox>("Switch").IsChecked = true;
        Press("Accept");
        Assert.True(model.Settings.SendsMessages);
        var hidden = model.Settings.MessageSecret;

        dialog = Open();
        await Settle(dialog);
        Assert.Equal(("", true), (Its<PasswordBox>("SecretBox").Password, Its<Button>("RemoveButton").IsVisible));
        Assert.DoesNotContain(Inside<TextBlock>(dialog), t => t.Text.Contains("made-up-topic"));
        // It isn't sent to another server.
        Its<TextBox>("ServerBox").Text = "https://other.example.com";
        Press("Accept");
        Assert.True(dialog.IsVisible && Its<TextBlock>("SecretProblem").IsVisible);
        Its<TextBox>("ServerBox").Text = "https://ntfy.sh";
        Press("Accept");
        Assert.False(dialog.IsVisible);
        Assert.Equal("made-up-topic", model.SavedMessages!.Secret);
        Assert.NotEmpty(hidden);

        dialog = Open();
        await Settle(dialog);
        Its<ComboBox>("ServiceBox").SelectedValue = MessageService.Telegram;
        await Settle(dialog);
        Assert.Equal((false, true), (Its<SettingLine>("ServerLine").IsVisible, Its<SettingLine>("ChatLine").IsVisible));
        Assert.StartsWith("It goes to api.telegram.org", Its<TextBlock>("Destination").Text);
        Press("RemoveButton");
        Press("Accept");
        Assert.Equal((false, "", false), (model.Settings.SendsMessages, model.Settings.MessageSecret, dialog.IsVisible));
    });
}
