using System.Windows.Controls;
using OmniGraft.App;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

/// Nobody can recognise the names in what a person says, so all of it goes.
public sealed partial class HiddenNamesTests
{
    [Fact]
    public void Own_words_and_past_dictations_go_out_of_sight() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        HiddenNames.Follow(model);
        model.Dictation.ExampleWords();
        var page = SettingsPage.AtDictation(model);
        var window = Placed(new PageWindow(page));
        await Settle(window);
        var part = page.DictationPart;
        Assert.Equal((true, true, true), (part.NamesBox.IsVisible, part.ShortcutsBox.IsVisible, part.TryBox.IsVisible));
        Assert.Equal("Typed as: I opened OmniGraft at 12 Example Street, Springfield.", part.TryText.Text);
        var before = part.NamesBox.Text;
        Assert.StartsWith("OmniGraft", before);
        var dialog = Placed(new DictationsDialog(model.Dictation) { Owner = window });
        await dialog.Ready;
        model.HideNames = true;
        await Settle(window);
        Assert.False(dialog.IsVisible);
        Assert.Equal((false, false, false, ""), (part.NamesBox.IsVisible, part.ShortcutsBox.IsVisible, part.TryBox.IsVisible, part.TryBox.Text));
        Assert.Contains(Inside<SettingLine>(part), l => l.IsVisible && l.Text == "Your lists are out of sight");
        // No text says any of them, also none that is only read out.
        Assert.DoesNotContain(Inside<TextBlock>(part).Where(t => t.IsVisible), t => t.Text.Contains("Springfield") || t.Text.Contains("Jane"));
        model.HideNames = false;
        await Settle(window);
        Assert.Equal((true, before), (part.NamesBox.IsVisible, part.NamesBox.Text));
        window.Close();
    });
}
