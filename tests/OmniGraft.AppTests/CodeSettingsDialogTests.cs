using System.Windows;
using System.Windows.Controls;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// In the same class as the other windows, as they all set the text size.
public sealed partial class TokensWindowTests
{
    private static async Task<(FakeBackend Backend, MainModel Model, CodeSettingsDialog Dialog)> OpenCodeSettings(Provider app, Action<FakeBackend>? before = null)
    {
        var backend = new FakeBackend();
        before?.Invoke(backend);
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var dialog = new CodeSettingsDialog(null, model, model.AllRows.First(r => r.Provider == app && CodeSettings.Has(r.Account))) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Show();
        await Settle(dialog);
        await dialog.Ready;
        return (backend, model, dialog);
    }

    private static Control FieldOf(CodeSettingsDialog dialog, Provider app, string key)
    {
        var words = CodeSettings.All(app).Single(s => s.Key == key).Words;
        return (Control)LineOf(dialog, words).Content;
    }
    private static SettingLine LineOf(CodeSettingsDialog dialog, string words) => new[] { dialog.AnswersCard, dialog.WorkCard, dialog.LookCard }.SelectMany(c => c.Items.OfType<SettingLine>()).Single(l => l.Text == words);

    [Fact]
    public void Only_changed_settings_are_saved_and_what_the_window_doesnt_know_stays() => OnWindowThread(async () =>
    {
        var (backend, _, dialog) = await OpenCodeSettings(Provider.Claude, b => { b.CodeValues["permissions.defaultMode"] = "bypassPermissions"; b.CodeValues["model"] = "opus"; b.CodeRules = new(["Bash(ls)"], [], []); });
        Assert.Equal("bypassPermissions", ((ComboBox)FieldOf(dialog, Provider.Claude, "permissions.defaultMode")).SelectedValue);
        await dialog.SaveAsync();
        Assert.Null(backend.CodeSaved);
        ((TextBox)FieldOf(dialog, Provider.Claude, "model")).Text = " ";
        dialog.PresetBox.SelectedIndex = 0;
        Assert.False(dialog.LooserText.IsVisible);
        dialog.AllowBox.Text += "\r\nWebFetch";
        Assert.Contains("Without asking", dialog.LooserText.Text);
        dialog.AllowBox.Text = "Bash(ls)";
        Assert.Equal("", dialog.LooserText.Text);
        await dialog.SaveAsync();
        Assert.Equal(("model", ""), (Assert.Single(backend.CodeSaved!).Key, backend.CodeSaved!["model"]));
        Assert.Contains("Read(**/.env)", backend.CodeRules.Deny);
        Assert.Equal("Bash(ls)", Assert.Single(backend.CodeRules.Allow));
        backend.CodeProblem = new GraftException("It is open.");
        dialog.AskBox.Text = "WebFetch\r\n\r\nWebFetch";
        await dialog.SaveAsync();
        Assert.Equal(("It is open.", "WebFetch\r\n\r\nWebFetch"), (dialog.Status.Text, dialog.AskBox.Text));
        dialog.Close();
    });

    [Fact]
    public void A_set_fills_the_fields_and_a_project_says_what_counts() => OnWindowThread(async () =>
    {
        var (backend, _, dialog) = await OpenCodeSettings(Provider.Claude, b => { b.CodeValues["language"] = "french"; b.CodeValues["permissions.defaultMode"] = "bypassPermissions"; b.CodeAbove["language"] = new("german", "the project"); });
        dialog.SetNameBox.Text = "Mine";
        await dialog.KeepSetAsync();
        // A mode that never asks isn't handed to other accounts, and stays where it was.
        Assert.False(Assert.Single(backend.SettingSets().Sets).Values.ContainsKey("permissions.defaultMode"));
        var language = (TextBox)FieldOf(dialog, Provider.Claude, "language");
        language.Text = "x";
        dialog.SetBox.SelectedItem = null;
        dialog.SetBox.SelectedIndex = 0;
        Assert.Equal(("french", true), (language.Text, dialog.SetText.Text.Contains("Mine")));
        Assert.Equal("bypassPermissions", ((ComboBox)FieldOf(dialog, Provider.Claude, "permissions.defaultMode")).SelectedValue);
        language.Text = "typed";
        await dialog.LookIntoAsync(@"C:\shop");
        Assert.Contains("german", LineOf(dialog, "Language of the answers").Note);
        Assert.Equal("typed", language.Text);
        await dialog.DropSetAsync();
        Assert.Empty(backend.SettingSets().Sets);
        Assert.Equal("Mine", dialog.SetNameBox.Text);
        dialog.Close();
    });

    [Fact]
    public void What_can_only_be_read_has_no_save() => OnWindowThread(async () =>
    {
        var (backend, _, dialog) = await OpenCodeSettings(Provider.ChatGpt, b => { b.ChatGpts["codex"] = "a|YOU"; b.CodeWhyNot = "Only read."; });
        Assert.Equal((false, false, "Only read."), (dialog.Accept.IsVisible, dialog.RulesCard.IsVisible, dialog.WhyNotText.Text));
        Assert.All(dialog.AnswersCard.Items.OfType<SettingLine>(), l => Assert.IsType<TextBlock>(l.Content));
        await dialog.SaveAsync();
        Assert.Null(backend.CodeSaved);
        dialog.Close();
    });
}
