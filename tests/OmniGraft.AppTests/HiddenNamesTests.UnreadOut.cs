using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using OmniGraft.App;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;
using Settings = OmniGraft.App.Settings;

namespace OmniGraft.AppTests;

/// A page in a window of its own while the person's settings couldn't be read at the start.
public sealed partial class HiddenNamesTests
{
    [Theory]
    [InlineData("""{ "HideNames": false, "OutPages": ["Agents"], "PagePlaces": { "Agents": { "Left": 5, "Top": 6, "Width": 700, "Height": 500 } } }""", "Agents")]
    [InlineData("""{ "Rings": true }""", "")]
    public void Pages_that_are_out_hide_names_and_are_not_remembered_when_the_settings_could_not_be_read(string text, string saved) => OnWindowThread(() => WithUnread(text, async (model, folder) =>
    {
        var file = Path.Combine(folder, "settings.json");
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        window.Show();
        window.ComeBackTo("");
        await Settle(window);
        // Which pages were out isn't known, so none opens.
        Assert.Empty(window.Outs);
        // The accounts are read as soon as the settings can be, and what was told about them is saved. That isn't what this looks at.
        await Until(window, () => !model.Refreshing && Settings.Load(folder).Alerted.Count > 0, "What was told");
        Window own;
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            own = window.OpenOut(Place.Usage)!;
            await Settle(own);
            // Nothing is saved, so nothing is said about it.
            Assert.Equal("", model.Message);
        }
        await Until(own, () => Words(((OutWindow)own).Page).Any(w => w.Contains("Claude 1")), "The accounts");
        Assert.Empty(Leaks([.. Words(((OutWindow)own).Page)]));
        // The accounts are read as soon as the settings can be, and only what was told about them is kept.
        var kept = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        kept.Remove(nameof(Settings.Alerted));
        Assert.Equal(JsonNode.Parse(text)!.ToJsonString(), kept.ToJsonString());
        // A choice of the person is saved, and nothing of the pages with it.
        for (var i = 0; i < 2; i++)
        {
            model.ShowCountdown = i == 0;
            var now = Settings.Load(folder);
            Assert.Equal((saved, saved, i == 0), (string.Join(",", now.OutPages), string.Join(",", now.PagePlaces.Keys), now.ShowCountdown));
        }
        window.Close();
        model.Quit();
        Assert.Equal(saved, string.Join(",", Settings.Load(folder).OutPages));
    }));
}
